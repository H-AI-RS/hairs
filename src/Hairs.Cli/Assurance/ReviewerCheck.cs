// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Hairs.Assurance;
using Hairs.Language.CSharp;
using Microsoft.CodeAnalysis.CSharp;
using static Hairs.Cli.Assurance.SignatureHistory;

namespace Hairs.Cli.Assurance;

/// <summary>
/// Whether each signature comes from its reviewer (J13). A human line is only text, and anybody can write a name
/// there. So the commit that wrote it has to be signed with a key of the GitHub account that the configuration names.
/// </summary>
/// <param name="Results">One for each signature that the component has for its current code.</param>
internal sealed record ReviewerCheck(IReadOnlyList<ReviewerCheck.Result> Results, IReadOnlyList<AssuranceViolation> Violations)
{
    private const string Rule = "J13";

    /// <param name="Commit">The commit that proves it or, if there is a problem, the one that wrote the line last.</param>
    /// <param name="Problem">Why it does not come from the reviewer, as far as anybody can tell. Null if it does.</param>
    internal sealed record Result(string File, int Line, string Unit, string Reviewer, string? Commit, string? Problem);

    /// <param name="Unit">The signed declaration, or null for the verification policy.</param>
    /// <param name="Meaning">What the signature says. A policy says it with its content.</param>
    private sealed record Claim(AssuranceCorpusUnit? Unit, string Alias, Meaning Meaning, Trace Trace);

    internal int Confirmed => Results.Count(static result => result.Problem is null);

    /// <summary>The signatures for the current code. Everything else does not count for a release anyway.</summary>
    internal static IReadOnlyList<(AssuranceCorpusUnit Unit, Signature Signature)> SignaturesOf(AssurancePlan plan) =>
        [.. plan.UnitsBefore
            .Where(static unit => unit.IsRelevant)
            .Select(static unit => (Unit: unit, Signature: SignatureOf(unit.Annotation, unit.Fingerprint)))
            .Where(static pair => pair.Signature is { IsWhole: true, Version: not null })
            .Select(static pair => (pair.Unit, pair.Signature!.Value))];

    internal static ReviewerCheck Run(
        string root, AssuranceComponentConfig config, AssurancePlan plan, string? policyReviewer, CommitLookup lookup)
    {
        IReadOnlyList<(AssuranceCorpusUnit Unit, Signature Signature)> signed = SignaturesOf(plan);
        string? policy = policyReviewer is null ? null : config.VerificationPolicy;
        if (signed.Count == 0 && policy is null)
            return new ReviewerCheck([], []);

        CSharpParseOptions parseOptions = CSharpAssuranceScanner.OptionsFor(
            config.PreprocessorSymbols ?? CSharpAssuranceScanner.DefaultPreprocessorSymbols);
        HashSet<Meaning> asked = [.. signed.Select(static pair => pair.Signature.Meaning)];
        using SignatureHistory? history = Open(
            root, AssuranceCommand.ScannerFor(config), parseOptions, signature => asked.Contains(signature.Meaning), out string? closed);
        if (history is null)
            return Unknown(config, signed, closed!);

        List<Claim> claims = [.. signed.Select(pair => new Claim(
            pair.Unit, pair.Signature.Reviewer, pair.Signature.Meaning, history.TraceOf(pair.Signature.Meaning)))];
        if (policy is not null)
            claims.Add(new Claim(null, policyReviewer!, default, history.TraceOfFile(policy)));

        Dictionary<string, string> accounts = config.Reviewers.ToDictionary(static reviewer => reviewer.Alias, static reviewer => reviewer.GitHub, StringComparer.Ordinal);
        string[] commits = [.. claims
            .Where(claim => accounts.ContainsKey(claim.Alias))
            .SelectMany(static claim => claim.Trace.Origins)
            .Where(static origin => origin.Doubt is Doubt.None or Doubt.OtherAuthor)
            .OrderByDescending(static origin => origin.Position)
            .Select(static origin => origin.Commit)
            .Distinct(StringComparer.Ordinal)];
        if (history.Problem is { } incomplete)
            return Unknown(config, signed, incomplete);

        if (lookup(root, commits, out string? failure) is not { } answers)
            return Unknown(config, signed, failure!);

        List<(Claim Claim, string? Commit, string? Problem)> judged = [.. claims.Select(claim =>
        {
            (string? commit, string? problem) = Judge(history, claim, accounts.GetValueOrDefault(claim.Alias), answers);
            return (claim, commit, problem);
        })];
        return history.Problem is { } unread ? Unknown(config, signed, unread) : new ReviewerCheck(
            [.. judged.Where(static one => one.Claim.Unit is not null).Select(static one => ResultFor(one.Claim.Unit!, one.Claim.Alias, one.Commit, one.Problem))],
            [.. judged.Where(static one => one.Problem is not null)
                .GroupBy(static one => (IsUnit: one.Claim.Unit is not null, one.Problem))
                .Select(group => Violation(config, [.. group.Select(static one => one.Claim.Unit)], group.Key.Problem!))]);
    }

    private static ReviewerCheck Unknown(
        AssuranceComponentConfig config, IReadOnlyList<(AssuranceCorpusUnit Unit, Signature Signature)> signed, string problem)
    {
        string what = signed.Count > 0 ? $"wrote {Count(signed.Count, "signature")}" : $"approved {config.VerificationPolicy}";
        return new(
            [.. signed.Select(pair => ResultFor(pair.Unit, pair.Signature.Reviewer, null, problem))],
            [new AssuranceViolation(Rule, null, null, $"Nobody can tell who {what}, because {problem}.")]);
    }

    private static Result ResultFor(AssuranceCorpusUnit unit, string reviewer, string? commit, string? problem) =>
        new(unit.File, unit.Line, unit.Name, reviewer, commit, problem);

    /// <summary>The commit that decides, and why it is not enough, or null if it is.</summary>
    private static (string? Commit, string? Problem) Judge(
        SignatureHistory history, Claim claim, string? account, IReadOnlyDictionary<string, CommitSignature> answers)
    {
        List<Origin> origins = claim.Trace.Origins;
        (string alias, string what) = (claim.Alias, claim.Unit is null ? "the approval" : "the signature");
        if (account is null)
        {
            // Letters of another alphabet can look the same.
            string visible = DeterministicVerification.Visible(alias);
            return (null, $"{alias}{(visible == alias ? string.Empty : $" ({visible})")} is not one of the reviewers in {AssuranceComponentConfig.FileName}.");
        }

        if (origins.Count == 0)
            return (null, $"no commit has {what} of {alias} for what is there now. It is not committed yet, or somebody else changed what {alias} approved.");

        string? withdrawal = null;
        string? objection = null;
        foreach (Origin origin in Enumerable.Reverse(origins))
        {
            if (Objection(origin) is { } reason)
            {
                objection ??= reason;
                continue;
            }

            if (history.WithdrawalAfter(claim.Trace, origin, removal => claim.Unit is null || history.IsTakenBack(removal, claim.Meaning)) is not { } later)
                return (origin.Commit, null);

            withdrawal ??= later;
        }

        string remedy = claim.Unit is null
            ? $"{alias} has to write it again in a signed commit."
            : $"Write PENDING there and commit it. Then {alias} has to sign again, in a signed commit.";
        string decides = withdrawal ?? origins[^1].Commit;
        return (decides, withdrawal is null
            ? $"commit {decides[..7]} wrote {what} of {alias}, but {objection} {remedy}"
            : $"commit {decides[..7]} took {what} of {alias} back, and no signed commit of {alias} has it since. {remedy}");

        string? Objection(Origin origin) => origin.Doubt switch
        {
            Doubt.Merge => "that is a merge, which can combine what different people wrote.",
            Doubt.AliasAlone => "only as an alias, which does not say for which code it is.",
            _ when Against(answers[origin.Commit], account) is { } reason => reason,
            Doubt.OtherAuthor => "its author and its committer have different mail addresses.",
            _ when claim.Unit is null => null,
            _ when !history.HasCode(origin, claim.Meaning) => "the code below it was another one in that commit, or HAIRS cannot read it.",
            _ => history.IsCarried(claim.Trace, origin, claim.Meaning) ? "the same line was there before, in another file or in an older commit." : null,
        };
    }

    private static string? Against(CommitSignature signature, string account) =>
        string.Equals(signature.Account, GitHub.Itself, StringComparison.OrdinalIgnoreCase)
            ? "GitHub itself signed that commit. That happens with an edit on the website, and if a merge squashes commits."
            : !signature.IsVerified
                ? signature.Reason == "unsigned" ? "nobody signed that commit." : $"GitHub cannot verify the signature of that commit ({signature.Reason})."
                : !string.Equals(signature.Account, account, StringComparison.OrdinalIgnoreCase)
                    ? $"the GitHub account {signature.Account} signed that commit, and not {account}."
                    : null;

    // One cause can concern many declarations, and one line for each of them would hide the others. The report has them all.
    private static AssuranceViolation Violation(AssuranceComponentConfig config, AssuranceCorpusUnit?[] units, string why) =>
        units[0] is not { } first ? new(Rule, config.VerificationPolicy, null, $"{config.VerificationPolicy}: {why}")
        : new(Rule, first.File, first.Line, $"{first.Where}{(units.Length == 1 ? string.Empty : $" and {Count(units.Length - 1, "other")}")}: {why}");

    private static string Count(int count, string noun) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} {noun}{(count == 1 ? string.Empty : "s")}");
}
