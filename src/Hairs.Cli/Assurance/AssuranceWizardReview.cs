// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Hairs.Assurance;

namespace Hairs.Cli.Assurance;

internal static partial class AssuranceCommand
{
    private enum WizardOutcome { Approve, Finding, Question, Defer }

    private sealed record WizardDecision(string Reviewer, WizardOutcome Outcome, string Notes, string Fingerprint);

    private static int ReviewWizard(Options options, TextReader input, TextWriter output,
        Func<string?, string, TextWriter, bool> openEditor)
    {
        string root = RootOf(options);
        Win32PInvoke.BuildSelection build = BuildSelectionOf(options);
        AssuranceComponentConfig config = OwnedConfig(root, "review wizard");
        string path = Path.Combine(root, WizardSessionPath);
        using var sessionLock = LockWizardSession(root, path);
        WizardSession session = LoadWizardSession(root, path, config, allowConfigurationChange: true);
        string configurationHash = WizardConfigurationHash(config);
        bool configurationChanged = session.ConfigurationHash != configurationHash;

        string? reviewer = null;
        var visited = new HashSet<(string File, string Unit, string Fingerprint)>();
        while (true)
        {
            ComponentCorpus corpus = ComponentCorpus.Load(root, config);
            AssurancePlan plan = AssuranceGenerator.Plan(corpus.Corpus, ScannerFor(config), config, bindPendingApprovals: false);
            if (corpus.Problems.Count > 0 || plan.Problems.Count > 0)
                throw new UsageException("the component could not be scanned; run assurance check for details");

            AssuranceCorpusUnit[] units = WizardQueue(plan.UnitsBefore);
            var previous = session.Queue.ToLookup(entry => (entry.File, entry.Unit));
            var current = units.ToLookup(unit => (unit.File, unit.Name));
            var queue = units.Select(unit =>
            {
                var key = (unit.File, unit.Name);
                WizardDecision? decision = previous[key].Count() == 1 && current[key].Count() == 1
                    ? previous[key].Single().Decision
                    : null;
                bool stillApplies = !configurationChanged && decision?.Fingerprint == unit.Fingerprint &&
                    (decision.Outcome != WizardOutcome.Approve ||
                        (unit.Annotation is not null && previous[key].Single().State == AssuranceStateMachine.Name(unit.State)));
                return WizardEntry(unit) with { Decision = stillApplies ? decision : null };
            }).ToArray();

            foreach (WizardQueueEntry entry in session.Queue.Where(entry => entry.Decision is not null))
            {
                WizardDecision decision = entry.Decision!;
                bool signed = decision.Outcome == WizardOutcome.Approve && plan.UnitsBefore.Any(unit =>
                    unit.File == entry.File && unit.Name == entry.Unit && HasWizardSignature(unit, decision));
                if (!signed && !queue.Any(item => item.File == entry.File && item.Unit == entry.Unit && item.Decision == decision))
                {
                    output.WriteLine($"Decision invalidated: {entry.File} {entry.Unit} ({decision.Outcome}) {decision.Notes}");
                }
            }

            if (configurationChanged)
                output.WriteLine("Component configuration changed. The review queue was rebuilt against the current scope.");
            session = session with { ConfigurationHash = configurationHash, Queue = queue };
            SaveWizardSession(root, path, session, replace: true);
            configurationChanged = false;

            DeterministicVerification? verification = VerificationOf(root, config, plan, corpus, build);
            if (verification is not null)
                WriteVerificationOverview(verification, output);

            bool refresh = false;
            for (int index = 0; index < queue.Length; index++)
            {
                WizardQueueEntry entry = queue[index];
                var visit = (entry.File, entry.Unit, entry.Fingerprint);
                if (entry.Decision is not null &&
                    (!options.Has("--revisit") || entry.Decision.Outcome == WizardOutcome.Approve || visited.Contains(visit)))
                    continue;
                AssuranceCorpusUnit unit = units[index];
                if (current[(entry.File, entry.Unit)].Count() != 1)
                {
                    output.WriteLine($"Ambiguous declaration: {unit.Where}");
                    continue;
                }

                var source = corpus.Sources[entry.File];
                var lines = new AssuranceLines(source.Text.Text);
                output.WriteLine($"[{index + 1}/{queue.Length}] {unit.Where} [{entry.State}, {AssuranceVocabulary.Shown(entry.Fingerprint)}]");
                if (entry.Decision is { } prior)
                    output.WriteLine($"Previous decision: {prior.Outcome} by {prior.Reviewer}. {prior.Notes}");
                if (unit.Annotation is { } annotation)
                    output.WriteLine(lines[annotation.AiLine]);
                int first = Math.Max(0, unit.Candidate.Unit.DeclarationLine - 2);
                int last = Math.Min(lines.Count - 1, unit.Candidate.Unit.EndLine + 2);
                for (int line = first; line <= last; line++)
                    output.WriteLine($"{line + 1,5} {lines[line]}");
                if (verification is not null)
                    WriteReferenceChecks(unit, verification, output);

                while (true)
                {
                    output.WriteLine("[a]pprove, [f]inding, [q]uestion, [d]efer, [e]ditor, [x] save and exit");
                    string? action = input.ReadLine()?.Trim().ToLowerInvariant();
                    if (action is null or "x")
                        return WizardReviewSummary(queue, output);
                    if (action == "e")
                    {
                        if (!openEditor(options.Value("--editor"), source.File.FullPath, output))
                            continue;
                        refresh = true;
                        break;
                    }

                    WizardOutcome? outcome = action switch
                    {
                        "a" when unit.Annotation is not null => WizardOutcome.Approve,
                        "f" => WizardOutcome.Finding,
                        "q" => WizardOutcome.Question,
                        "d" => WizardOutcome.Defer,
                        _ => null,
                    };
                    if (outcome is null)
                    {
                        output.WriteLine(action == "a" ? "An assessment is required before approval." : "Choose a listed action.");
                        continue;
                    }

                    if (reviewer is null)
                    {
                        output.WriteLine("Reviewer alias:");
                        reviewer = input.ReadLine()?.Trim();
                        if (reviewer is null)
                            return WizardReviewSummary(queue, output);
                        if (reviewer.Length == 0 || reviewer.Contains(';') ||
                            !AssuranceHumanLine.IsDefined($"{reviewer}; Fingerprint={entry.Fingerprint}") ||
                            reviewer is AssuranceVocabulary.Pending or AssuranceVocabulary.Stale)
                        {
                            output.WriteLine("Enter a valid reviewer alias.");
                            reviewer = null;
                            continue;
                        }
                    }

                    output.WriteLine("Notes:");
                    string? notes = input.ReadLine()?.Trim();
                    if (notes is null)
                        return WizardReviewSummary(queue, output);
                    if (notes.Length == 0 && outcome is WizardOutcome.Finding or WizardOutcome.Question)
                    {
                        output.WriteLine("A finding or question requires notes.");
                        continue;
                    }

                    queue[index] = entry with { Decision = new WizardDecision(reviewer, outcome.Value, notes, entry.Fingerprint) };
                    SaveWizardSession(root, path, session, replace: true);
                    visited.Add(visit);
                    break;
                }

                if (refresh)
                    break;
            }

            if (!refresh)
                return WizardReviewSummary(queue, output);
        }
    }

    private static FileStream LockWizardSession(string root, string path, bool requireSession = true)
    {
        ComponentCorpus.CheckWritable(root, WizardSessionPath, path);
        if (requireSession && !File.Exists(path))
            throw new UsageException("prepare a session with --prepare before starting review");

        const string lockPath = ".hairs-wizard/session.lock";
        string fullLockPath = Path.Combine(root, lockPath);
        ComponentCorpus.CheckWritable(root, lockPath, fullLockPath);
        if (!requireSession)
            Directory.CreateDirectory(Path.GetDirectoryName(fullLockPath)!);
        return new FileStream(fullLockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    private static WizardSession LoadWizardSession(
        string root, string path, AssuranceComponentConfig config, bool allowConfigurationChange = false)
    {
        WizardSession session = JsonSerializer.Deserialize<WizardSession>(File.ReadAllText(path))
            ?? throw new UsageException("the review session is empty");
        if (session.Schema == 1)
        {
            throw new UsageException("an older version of HAIRS prepared this session, with fingerprints of six characters; " +
                "finalize it with that version, or move the session aside and prepare again");
        }
        if (session.Schema != WizardSchema || session.Queue is null)
            throw new UsageException("unsupported review session format; move the session aside and prepare again");
        if (session.Component != ComponentName(root, config))
            throw new UsageException("this session belongs to another component; move it aside and prepare again");
        if (!allowConfigurationChange && session.ConfigurationHash != WizardConfigurationHash(config))
            throw new UsageException("component configuration changed; run --review to rebuild the queue");
        return session;
    }

    private static bool OpenWizardEditor(string? editor, string path, TextWriter output)
    {
        if (string.IsNullOrWhiteSpace(editor))
        {
            output.WriteLine("Pass --editor <program> to open files from the review.");
            return false;
        }

        try
        {
            var start = new ProcessStartInfo(editor) { UseShellExecute = false };
            start.ArgumentList.Add(path);
            using Process process = Process.Start(start)!;
            process.WaitForExit();
            return true;
        }
        catch (Win32Exception exception)
        {
            output.WriteLine($"Could not open editor: {exception.Message}");
            return false;
        }
    }

    private static int WizardReviewSummary(WizardQueueEntry[] queue, TextWriter output)
    {
        output.WriteLine($"Saved review progress. {queue.Count(entry => entry.Decision is null)} awaiting a decision.");
        foreach (WizardOutcome outcome in Enum.GetValues<WizardOutcome>())
            output.WriteLine($"  {outcome}: {queue.Count(entry => entry.Decision?.Outcome == outcome)}");
        foreach (WizardQueueEntry entry in queue.Where(entry => entry.Decision is { Outcome: not WizardOutcome.Approve }))
            output.WriteLine($"  {entry.File}({entry.Line}) {entry.Unit} [{entry.Decision!.Outcome}] {entry.Decision.Notes}");
        return Done;
    }
}
