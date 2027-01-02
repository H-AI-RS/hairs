// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hairs.Assurance;

namespace Hairs.Cli.Assurance;

internal static partial class AssuranceCommand
{
    private static int FinalizeWizard(Options options, TextWriter output, TextWriter error)
    {
        string root = RootOf(options);
        BuildSelectionOf(options);
        AssuranceComponentConfig config = OwnedConfig(root, "review wizard");
        RequireSpdx(config);
        string path = Path.Combine(root, WizardSessionPath);
        using var sessionLock = LockWizardSession(root, path);
        WizardSession session = LoadWizardSession(root, path, config);
        ComponentCorpus corpus = ComponentCorpus.Load(root, config);
        var scanner = ScannerFor(config);
        AssurancePlan plan = AssuranceGenerator.Plan(corpus.Corpus, scanner, config, bindPendingApprovals: false);
        int preflight = Generate(Parse(["generate", "--root", root, "--dry-run"], GenerateOptions, GenerateFlags),
            output, error, bindPendingApprovals: false);
        if (preflight != Done || corpus.Problems.Count > 0 || plan.Problems.Count > 0)
            return Refused;

        var units = plan.UnitsBefore.ToLookup(unit => (unit.File, unit.Name));
        var entries = session.Queue.ToLookup(entry => (entry.File, entry.Unit));
        var approvals = new List<(WizardQueueEntry Entry, AssuranceCorpusUnit Unit)>();
        int invalid = 0;
        int alreadySigned = 0;
        foreach (WizardQueueEntry entry in session.Queue.Where(entry => entry.Decision?.Outcome == WizardOutcome.Approve))
        {
            WizardDecision decision = entry.Decision!;
            var key = (entry.File, entry.Unit);
            AssuranceCorpusUnit? unit = units[key].Count() == 1 ? units[key].Single() : null;
            if (entries[key].Count() != 1 || unit is null || !unit.IsRelevant ||
                unit.Fingerprint != entry.Fingerprint || unit.Fingerprint != decision.Fingerprint ||
                !AssuranceVocabulary.IsAlias(decision.Reviewer) ||
                decision.Reviewer is AssuranceVocabulary.Pending or AssuranceVocabulary.Stale ||
                unit.Annotation is null)
            {
                error.WriteLine($"Review again: {entry.File}({entry.Line}) {entry.Unit} changed or cannot be resolved.");
                invalid++;
                continue;
            }

            if (HasWizardSignature(unit, decision))
            {
                alreadySigned++;
                continue;
            }

            if (AssuranceStateMachine.Name(unit.State) != entry.State ||
                unit.Annotation.Reviewer is { } existingReviewer &&
                unit.State != AssuranceUnitState.Stale && existingReviewer != decision.Reviewer)
            {
                error.WriteLine($"Review state changed or another reviewer owns the signature: {unit.Where}");
                invalid++;
                continue;
            }

            approvals.Add((entry, unit));
        }

        int signed = 0;
        int failed = 0;
        foreach (var group in approvals.GroupBy(approval => approval.Unit.File))
        {
            var (file, source) = corpus.Sources[group.Key];
            var lines = new AssuranceLines(source.Text);
            foreach (var (entry, unit) in group)
            {
                AssuranceAnnotation annotation = unit.Annotation!;
                int line = annotation.HumanLine;
                string indent = AssuranceLines.IndentOf(lines[line]);
                string body = $"{entry.Decision!.Reviewer}; Fingerprint={unit.Fingerprint}";
                lines.Replace(line, AssuranceAnnotation.RenderHumanLine(indent, body));
            }

            string desired = lines.Render();
            var scan = scanner.ScanFile(desired, group.Key);
            var rescanned = AssuranceCandidates.Classify(new AssuranceLines(desired), scan)
                .ToLookup(candidate => candidate.Unit.Name, StringComparer.Ordinal);
            if (scan.FileFingerprint != plan.Files.Single(item => item.Source.RelativePath == group.Key).FileFingerprint ||
                group.Any(approval => rescanned[approval.Unit.Name].Count() != 1 ||
                    !HasWizardSignature(new AssuranceCorpusUnit(group.Key, approval.Unit.Assembly,
                        rescanned[approval.Unit.Name].Single()), approval.Entry.Decision!)))
            {
                error.WriteLine($"Could not verify the planned signatures in {group.Key}.");
                failed++;
                continue;
            }

            if (!source.TryWrite(file.FullPath, desired, out string? problem, atomic: true))
            {
                error.WriteLine($"{group.Key} {problem}");
                failed++;
                continue;
            }

            foreach (var (_, unit) in group)
            {
                output.WriteLine($"Signed {unit.Where} [{AssuranceVocabulary.Shown(unit.Fingerprint)}]");
                signed++;
            }
        }

        int generation = Generate(Parse(["generate", "--root", root], GenerateOptions, GenerateFlags),
            output, error, bindPendingApprovals: false);
        // Who signed them shows only after a commit.
        string[] checkArguments = ["check", "--root", root, "--offline",
            .. BuildOptions.Where(option => options.Value(option) is not null).SelectMany(option => new[] { option, options.Value(option)! })];
        output.WriteLine("Assurance check");
        int check = Check(Parse(checkArguments, CheckOptions, CheckFlags), output, error, GitHub.SignaturesOf);
        output.WriteLine("Release check");
        int release = Check(Parse([.. checkArguments, "--release"], CheckOptions, CheckFlags), output, error, GitHub.SignaturesOf);
        output.WriteLine($"{signed} newly signed, {alreadySigned} already signed, {invalid} to review again, {failed} files failed.");
        if (signed > 0 && config.Reviewers.Count > 0)
            output.WriteLine("Commit the signatures with your own key, for example with 'git commit -S'. The check asks GitHub who signed that commit.");
        WizardReviewSummary([.. session.Queue], output);
        // A constant that matches its reference needs no signature, but somebody may still have found something.
        bool open = session.Queue.Any(entry => entry.Decision?.Outcome is WizardOutcome.Finding or WizardOutcome.Question);
        if (open)
            output.WriteLine("The review is not finished while a finding or question is open. Use --review --revisit to decide it.");
        return invalid == 0 && failed == 0 && !open && generation == Done && check == Done && release == Done ? Done : Refused;
    }

    private static bool HasWizardSignature(AssuranceCorpusUnit unit, WizardDecision decision) =>
        unit.Annotation is { } annotation && annotation.Reviewer == decision.Reviewer &&
        annotation.HumanFingerprint == decision.Fingerprint && unit.Fingerprint == decision.Fingerprint;
}
