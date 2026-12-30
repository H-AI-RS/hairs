// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hairs.Assurance;

namespace Hairs.Cli.Assurance;

/// <summary>
/// How <c>check</c>, <c>status</c> and the review wizard run deterministic verification and show its results.
/// </summary>
internal static partial class AssuranceCommand
{
    /// <summary>The build that the options select. It decides which code and which layouts are compared.</summary>
    private static Win32PInvoke.BuildSelection BuildSelectionOf(Options options)
    {
        return new(
            Value("--configuration", "a build configuration name such as Debug or Release"),
            Value("--platform", "a build platform name such as x64 or AnyCPU"),
            Value("--target-framework", "a target framework moniker such as net10.0"));

        string? Value(string option, string expected) => options.Value(option) is not { } value ? null
            : Win32PInvoke.IsBuildSelectionName(value) ? value
            : throw new UsageException($"{option} needs {expected}");
    }

    private static DeterministicVerification? VerificationOf(string root, AssuranceComponentConfig config,
        AssurancePlan plan, ComponentCorpus corpus, Win32PInvoke.BuildSelection build) =>
        config.VerificationPolicy is { } policy
            ? DeterministicVerification.Run(root, policy, plan, corpus.Set, config.PreprocessorSymbols, build)
            : null;

    /// <summary>Everything, as <c>check</c> prints it.</summary>
    private static void WriteVerification(DeterministicVerification verification, TextWriter output)
    {
        output.WriteLine($"Deterministic verification {DeterministicVerification.Ruleset} {DeterministicVerification.RulesetVersion} on {DeterministicVerification.Runtime}");
        output.WriteLine($"  Verifier fingerprint: {verification.VerifierFingerprint ?? "unavailable"}");
        foreach (DeterministicVerification.Source source in verification.References)
            output.WriteLine(Invariant($"  Catalog {source.File}: {source.Fingerprint} ({source.Reference} {source.Version}, tier {source.Tier})"));

        if (verification.Problem is { } problem)
        {
            output.WriteLine($"  Not applied: {problem}");
            return;
        }

        foreach (DeterministicVerification.Evidence evidence in verification.Results)
        {
            output.WriteLine($"  {evidence.File}: {evidence.Subject} [{evidence.Scope}] {evidence.Result}" +
                (!evidence.HumanReviewRequired ? " (deterministic release evidence)"
                    : evidence.Result == "failed" ? " (contradicts its reference)" : " (human review path)"));
            WriteDetails(evidence, "    ", output);
        }

        output.WriteLine($"  Results: {ResultCounts(verification)}");
        output.WriteLine($"  Without a reference: {MissingReferences(verification)}" +
            (verification.WithoutReference.Count == 0 ? string.Empty : " (listed in the JSON report)"));
    }

    /// <summary>What a reviewer has to know before the first question, because no question may mention it.</summary>
    private static void WriteVerificationOverview(DeterministicVerification verification, TextWriter output)
    {
        if (verification.Problem is null)
            output.WriteLine($"Reference checks: {ResultCounts(verification)}. Without a reference: {MissingReferences(verification)}.");
        foreach (AssuranceViolation violation in verification.Violations())
            output.WriteLine((violation.Line is { } line ? Invariant($"{violation.File}({line}): ") : string.Empty) + $"{violation.Rule} {violation.Message}");
    }

    /// <summary>What was compared for one declaration, so that the reviewer knows what is left to look up.</summary>
    private static void WriteReferenceChecks(AssuranceCorpusUnit unit, DeterministicVerification verification, TextWriter output)
    {
        foreach (DeterministicVerification.Evidence evidence in verification.Results.Where(evidence =>
            evidence.File == unit.File && evidence.Assembly == unit.Assembly && evidence.Subject == unit.Name))
        {
            DeterministicVerification.Source source = verification.References.Single(source => source.File == evidence.Catalog);
            output.WriteLine($"Reference check: {evidence.Result} ({source.Reference} {source.Version}, {evidence.Locator})" +
                (evidence.HumanReviewRequired ? string.Empty : ". A release needs no signature here."));

            // Name a group such as the signature once if all of it matches.
            string[] matches = [.. PropertiesOf(evidence).GroupBy(property => property.Name.Split('.')[0], StringComparer.Ordinal)
                .SelectMany(group => group.All(Matches) ? [group.Key] : group.Where(Matches).Select(property => property.Name))];
            if (matches.Length != 0)
                output.WriteLine($"  Matches: {string.Join(", ", matches)}");
            string[] projected = [.. PropertiesOf(evidence).Where(property => Matches(property) &&
                property.Name.StartsWith("signature.", StringComparison.Ordinal) && property.Expected != property.Actual)
                .Select(property => $"{property.Name} ({property.Actual} for {property.Expected})")];
            if (projected.Length != 0)
                output.WriteLine($"  Other type, same storage: {string.Join(", ", projected)}");
            WriteDetails(evidence, "  ", output);
        }

        if (verification.WithoutReference.FirstOrDefault(declaration =>
            declaration.File == unit.File && declaration.Assembly == unit.Assembly && declaration.Subject == unit.Name) is { } missing)
            output.WriteLine($"Reference check: none, because no catalog has an entry for this {missing.Kind}.");
    }

    private static void WriteDetails(DeterministicVerification.Evidence evidence, string indent, TextWriter output)
    {
        if ((evidence.Problem ?? evidence.Win32?.Problem) is { } problem)
            output.WriteLine(indent + problem);
        foreach (Win32PInvoke.Property property in PropertiesOf(evidence).Where(property => !Matches(property)))
        {
            output.WriteLine($"{indent}{property.Name}: {property.Result} " +
                $"(expected {Shown(property.Expected)}, found {Shown(property.Actual)})");
        }

        if (evidence.Win32?.LayoutInputs is { } inputs && FileTimes(inputs).Distinct(StringComparer.Ordinal).ToArray() is { Length: > 0 } files)
            output.WriteLine($"{indent}This result depends on file times, which differ between machines: {string.Join(", ", files)}");

        // A declaration leaves something out. In metadata and next to it, a type can also be unknown to HAIRS.
        string Shown(string? value) => value is not null ? DeterministicVerification.Visible(value)
            : evidence.Win32 is null ? "nothing" : "unsupported";
    }

    private static string ResultCounts(DeterministicVerification verification) =>
        string.Join(", ", new[] { "passed", "failed", "incomplete", "ambiguous" }.Select(result =>
            Invariant($"{verification.Results.Count(evidence => evidence.Result == result)} {result}")));

    private static string MissingReferences(DeterministicVerification verification)
    {
        int imports = verification.WithoutReference.Count(declaration => declaration.Kind == "import");
        return $"{Plural(imports, "import")} and {Plural(verification.WithoutReference.Count - imports, "constant")}";
    }

    private static IReadOnlyList<Win32PInvoke.Property> PropertiesOf(DeterministicVerification.Evidence evidence) =>
        evidence.Win32?.Properties ?? evidence.Properties ?? [];

    private static bool Matches(Win32PInvoke.Property property) => property.Result == "passed";

    private static IEnumerable<string> FileTimes(Win32PInvoke.LayoutInputs inputs) =>
        (inputs.FileTimes ?? []).Select(time => time.File).Concat((inputs.ProjectReferences ?? []).SelectMany(FileTimes));
}
