// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Hairs.Assurance;

namespace Hairs.Cli.Assurance;

internal static partial class AssuranceCommand
{
    private const string WizardUsage =
        "Usage: hairs review wizard (--preview | --prepare | --review | --finalize) [--root <dir>]\n" +
        "  --assessments <file>  Assessment input for preview or preparation.\n" +
        "  --configuration <name>, --platform <name>, --target-framework <tfm>\n" +
        "                        Build to compare with references during review and finalization.\n" +
        "  --editor <program>    Editor executable for interactive review.\n" +
        "  --revisit             Reopen findings, questions, and deferred items during review.";

    private const string WizardSessionPath = ".hairs-wizard/session.json";

    /// <summary>Version 2 has whole fingerprints, and version 1 had six characters of them.</summary>
    private const int WizardSchema = 2;

    private sealed record WizardQueueEntry(string File, string Unit, int Line, string Fingerprint, string State)
    {
        public WizardDecision? Decision { get; init; }
    }

    private sealed record WizardSession(
        int Schema, string Component, string ConfigurationHash, IReadOnlyList<WizardQueueEntry> Queue);

    internal static int RunWizard(string[] args, TextReader input, TextWriter output, TextWriter error,
        Func<string?, string, TextWriter, bool>? openEditor = null)
    {
        if (args is ["--help"] or ["-h"] or ["help"])
        {
            output.WriteLine(WizardUsage);
            return Done;
        }

        try
        {
            string[] modes = ["--preview", "--prepare", "--review", "--finalize"];
            Options options = Parse(["wizard", .. args], ["--root", "--assessments", "--editor", .. BuildOptions], [.. modes, "--revisit"]);
            if (modes.Count(options.Has) != 1)
                throw new UsageException("specify exactly one wizard mode");
            if ((options.Has("--preview") || options.Has("--prepare")) && BuildOptions.Any(option => options.Value(option) is not null))
                throw new UsageException($"{string.Join(", ", BuildOptions)} require --review or --finalize");
            if (options.Has("--review"))
            {
                if (options.Value("--assessments") is not null)
                    throw new UsageException("--assessments applies to preparation and preview");
                return ReviewWizard(options, input, output, openEditor ?? OpenWizardEditor);
            }
            if (options.Value("--editor") is not null || options.Has("--revisit"))
                throw new UsageException("--editor and --revisit require --review");
            if (options.Has("--finalize"))
            {
                if (options.Value("--assessments") is not null)
                    throw new UsageException("--assessments applies to preparation and preview");
                return FinalizeWizard(options, output, error);
            }
            return PrepareWizard(options, output, error);
        }
        catch (Exception exception) when (exception is UsageException or AssuranceConfigException
            or ComponentSourceException or AssuranceInputException or IOException or UnauthorizedAccessException or JsonException)
        {
            error.WriteLine($"hairs review wizard: {exception.Message}");
            error.WriteLine(WizardUsage);
            return UsageError;
        }
    }

    private static int PrepareWizard(Options options, TextWriter output, TextWriter error)
    {
        string root = RootOf(options);
        AssuranceComponentConfig config = OwnedConfig(root, "review wizard");
        RequireSpdx(config);
        if (new[] { config.Artefacts.Report, config.Artefacts.HumanReview, config.Artefacts.Manifest }.Any(path =>
                path.Equals(".hairs-wizard", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(".hairs-wizard/", StringComparison.OrdinalIgnoreCase)))
            throw new UsageException("configured artifact paths must be outside .hairs-wizard");

        bool preview = options.Has("--preview");
        string sessionPath = Path.Combine(root, WizardSessionPath);
        string? assessments = options.Value("--assessments");
        using var sessionLock = preview ? null : LockWizardSession(root, sessionPath, requireSession: false);
        if (!preview)
        {
            if (Directory.Exists(sessionPath))
                throw new UsageException($"{WizardSessionPath} is a directory");
            if (File.Exists(sessionPath))
            {
                LoadWizardSession(root, sessionPath, config);
                if (assessments is not null)
                    throw new UsageException("a session already exists; use assurance insert to add assessments, then resume review");
                output.WriteLine($"Session already prepared at {WizardSessionPath}. Run --review to resume.");
                return Done;
            }
        }

        ComponentCorpus loaded = ComponentCorpus.Load(root, config);
        AssurancePlan plan = AssuranceGenerator.Plan(loaded.Corpus, ScannerFor(config), config, bindPendingApprovals: false);
        IReadOnlyList<AssuranceCorpusUnit> units = plan.UnitsBefore;
        AssuranceCorpusUnit[] queue = WizardQueue(units);

        output.WriteLine($"{ComponentName(root, config)} review preview");
        foreach (string project in config.Projects)
            output.WriteLine($"  Project: {project}");
        output.WriteLine($"  Artifacts: {config.Artefacts.Report}, {config.Artefacts.HumanReview}, {config.Artefacts.Manifest}");
        int watched = config.NamedValues == AssuranceNamedValues.Watched
            ? units.Count(unit => unit.IsExempt && unit.Exemption == AssuranceVocabulary.NamedValue)
            : 0;
        output.WriteLine($"  {queue.Length} queued, {watched} watched, {units.Count(unit => unit.IsExempt) - watched} other exempt");

        foreach (AssuranceCorpusUnit unit in queue)
            output.WriteLine($"  {unit.Where} [{AssuranceStateMachine.Name(unit.State)}]");

        var proposedSources = new Dictionary<string, string>(StringComparer.Ordinal);
        if (assessments is not null)
        {
            output.WriteLine("Assessment insertion plan");
            int result = Insert(Parse(["insert", "--root", root, "--assessments", assessments, "--dry-run"],
                InsertOptions, InsertFlags), output, error, proposedSources, loaded);
            if (result != Done)
                return result;
        }

        if (proposedSources.Count > 0)
        {
            AssuranceCorpus proposed = loaded.Corpus with
            {
                Files = [.. loaded.Corpus.Files.Select(source => proposedSources.TryGetValue(source.RelativePath, out string? text)
                    ? source with { Text = text }
                    : source)],
            };
            plan = AssuranceGenerator.Plan(proposed, ScannerFor(config), config, bindPendingApprovals: false);
        }

        List<AssuranceArtefact> changes = [.. plan.Changes.Where(change => change.Kind != AssuranceArtefactKind.Source)];
        foreach (AssurancePlannedFile file in plan.Files)
        {
            string path = file.Source.RelativePath;
            string current = loaded.Sources[path].Text.Text;
            if (current != file.Desired)
                changes.Add(new AssuranceArtefact(path, AssuranceArtefactKind.Source, true, current, file.Desired));
        }

        int generation = ApplyGeneration(loaded, plan, changes, ComponentName(root, config),
            preview, adopt: false, atomic: true, output, error);
        if (preview || generation != Done)
            return generation;

        ComponentCorpus prepared = ComponentCorpus.Load(root, config);
        AssurancePlan baseline = AssuranceGenerator.Plan(prepared.Corpus, ScannerFor(config), config, bindPendingApprovals: false);
        if (prepared.Problems.Count > 0 || baseline.Problems.Count > 0 || baseline.Changes.Any())
        {
            error.WriteLine("hairs review wizard: the prepared tree could not be verified; inspect the tree and retry");
            return Refused;
        }

        queue = WizardQueue(baseline.UnitsBefore);
        var session = new WizardSession(WizardSchema, ComponentName(root, config), WizardConfigurationHash(config),
            [.. queue.Select(WizardEntry)]);
        SaveWizardSession(root, sessionPath, session);
        output.WriteLine($"Saved {queue.Length} queued declarations to {WizardSessionPath}.");
        foreach (AssuranceCorpusUnit gap in queue.Where(unit => unit.Annotation is null))
            output.WriteLine($"  Missing assessment: {gap.Where}");
        return Done;
    }

    private static AssuranceCorpusUnit[] WizardQueue(IReadOnlyList<AssuranceCorpusUnit> units) =>
        [.. units.Where(unit => unit.IsRelevant && unit.State != AssuranceUnitState.Verified)
            .OrderBy(unit => unit.File, StringComparer.Ordinal)
            .ThenBy(unit => unit.Line)
            .ThenBy(unit => unit.Name, StringComparer.Ordinal)];

    private static string WizardConfigurationHash(AssuranceComponentConfig config) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(config)));

    private static WizardQueueEntry WizardEntry(AssuranceCorpusUnit unit) =>
        new(unit.File, unit.Name, unit.Line, unit.Fingerprint, AssuranceStateMachine.Name(unit.State));

    private static void SaveWizardSession(string root, string path, WizardSession session, bool replace = false)
    {
        ComponentCorpus.CheckWritable(root, WizardSessionPath, path);
        string directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, Path.GetRandomFileName());
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write);
        try
        {
            using (stream)
            {
                JsonSerializer.Serialize(stream, session, new JsonSerializerOptions { WriteIndented = true });
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: replace);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
