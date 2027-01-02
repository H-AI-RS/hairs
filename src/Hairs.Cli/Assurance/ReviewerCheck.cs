// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Hairs.Assurance;
using Hairs.Language.CSharp;
using Microsoft.CodeAnalysis.CSharp;
using static Hairs.Cli.Assurance.SignatureHistory;

namespace Hairs.Cli.Assurance;

/// <summary>
/// Whether each signature comes from its reviewer (J13). A human line is only text, and anybody can write a name
/// there. So the commit that wrote it has to be signed with a key of the GitHub account that the configuration names.
/// </summary>
/// <param name="Signatures">How many signatures the component has for its current code.</param>
/// <param name="Confirmed">How many of them come from a commit that the reviewer signed.</param>
internal sealed record ReviewerCheck(int Signatures, int Confirmed, IReadOnlyList<AssuranceViolation> Violations)
{
    private const string Rule = "J13";

    /// <summary>The signatures for the current code. Everything else does not count for a release anyway.</summary>
    internal static IReadOnlyList<(AssuranceCorpusUnit Unit, Signature Signature)> SignaturesOf(AssurancePlan plan) =>
        [.. plan.UnitsBefore
            .Where(static unit => unit.IsRelevant)
            .Select(static unit => (Unit: unit, Signature: SignatureOf(unit.Annotation, unit.Fingerprint)))
            .Where(static pair => pair.Signature is { IsWhole: true } signature && signature.Fingerprint == pair.Unit.Fingerprint)
            .Select(static pair => (pair.Unit, pair.Signature!.Value))];

    internal static ReviewerCheck Run(
        string root, AssuranceComponentConfig config, AssurancePlan plan, string? policyReviewer, CommitLookup lookup)
    {
        IReadOnlyList<(AssuranceCorpusUnit Unit, Signature Signature)> signed = SignaturesOf(plan);
        var findings = new List<(AssuranceCorpusUnit? Unit, string Why)>();
        var written = new List<(AssuranceCorpusUnit? Unit, string Alias, IReadOnlyList<string> Commits)>();

        AssuranceViolation Unknown(string problem) => new(Rule, null, null,
            $"Nobody can tell who wrote {Count(signed.Count, "signature")}, because {problem}.");

        if (signed.Count > 0)
        {
            CSharpParseOptions parseOptions = CSharpAssuranceScanner.OptionsFor(
                config.PreprocessorSymbols ?? CSharpAssuranceScanner.DefaultPreprocessorSymbols);
            if (Read(root, AssuranceCommand.ScannerFor(config), parseOptions, out string? problem) is not { } history)
                return new ReviewerCheck(signed.Count, 0, [Unknown(problem!)]);

            written.AddRange(signed.Select(pair =>
                ((AssuranceCorpusUnit?)pair.Unit, pair.Signature.Reviewer, history.CommitsOf(pair.Signature))));
        }

        if (config.VerificationPolicy is { } policy && policyReviewer is not null)
        {
            if (LastChange(root, policy, out string? problem) is not { } commits)
                return new ReviewerCheck(signed.Count, 0, [Unknown(problem!)]);

            written.Add((null, policyReviewer, commits));
        }

        Dictionary<string, string> accounts = config.Reviewers.ToDictionary(static reviewer => reviewer.Alias, static reviewer => reviewer.GitHub, StringComparer.Ordinal);
        string[] asked = [.. written.Where(entry => accounts.ContainsKey(entry.Alias)).SelectMany(static entry => entry.Commits).Distinct(StringComparer.Ordinal)];
        var answers = new ConcurrentDictionary<string, CommitSignature>(StringComparer.Ordinal);
        string? failure = null;
        Parallel.ForEach(asked, new ParallelOptions { MaxDegreeOfParallelism = 8 }, (commit, state) =>
        {
            if (lookup(root, commit, out string? problem) is { } answer)
            {
                answers[commit] = answer;
                return;
            }

            failure = problem;
            state.Stop();
        });
        if (failure is not null)
            return new ReviewerCheck(signed.Count, 0, [Unknown(failure)]);

        foreach ((AssuranceCorpusUnit? unit, string alias, IReadOnlyList<string> commits) in written)
        {
            string what = unit is null ? "the approval" : "the signature";
            if (!accounts.TryGetValue(alias, out string? account))
                findings.Add((unit, $"{alias} is not one of the reviewers in {AssuranceComponentConfig.FileName}."));
            else if (commits.Count == 0)
                findings.Add((unit, $"no commit has {what} of {alias} for what is there now. It is not committed yet, or somebody else changed what {alias} approved."));
            else if (!commits.Any(commit => answers[commit] is { IsVerified: true } answer && string.Equals(answer.Account, account, StringComparison.OrdinalIgnoreCase)))
                findings.Add((unit, $"commit {commits[^1][..7]} wrote {what} of {alias}, but {Objection(answers[commits[^1]], account)} {alias} has to write it again in a signed commit."));
        }

        int refused = findings.Count(static finding => finding.Unit is not null);
        return new ReviewerCheck(signed.Count, signed.Count - refused,
            [.. findings.GroupBy(static finding => (IsUnit: finding.Unit is not null, finding.Why)).Select(group => Violation(config, [.. group.Select(static finding => finding.Unit)], group.Key.Why))]);
    }

    private static string Objection(CommitSignature signature, string account) =>
        string.Equals(signature.Account, GitHub.Itself, StringComparison.OrdinalIgnoreCase)
            ? "GitHub itself signed that commit. That happens with an edit on the website, and if a merge squashes or rebases commits."
            : !signature.IsVerified
                ? signature.Reason == "unsigned" ? "nobody signed that commit." : $"GitHub cannot verify the signature of that commit ({signature.Reason})."
                : $"the GitHub account {signature.Account} signed that commit, and not {account}.";

    // One cause can concern many declarations, and one line for each of them would hide the others.
    private static AssuranceViolation Violation(AssuranceComponentConfig config, AssuranceCorpusUnit?[] units, string why) =>
        units[0] is not { } first ? new(Rule, config.VerificationPolicy, null, $"{config.VerificationPolicy}: {why}")
        : new(Rule, first.File, first.Line, $"{first.Where}{(units.Length == 1 ? string.Empty : $" and {Count(units.Length - 1, "other")}")}: {why}");

    private static string Count(int count, string noun) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} {noun}{(count == 1 ? string.Empty : "s")}");

    /// <summary>The commit with the current content of a file, or none if it is not committed yet.</summary>
    private static IReadOnlyList<string>? LastChange(string root, string path, out string? problem)
    {
        if (Git.Run(root, out problem, "diff", "--name-only", "--no-ext-diff", "HEAD", "--", path) is not { } changed ||
            Git.Run(root, out problem, "log", "-1", "--format=%H", "HEAD", "--", path) is not { } commit)
        {
            return null;
        }

        return changed.Length > 0 || commit.Length == 0 ? [] : [Git.Text(commit).Trim()];
    }
}
