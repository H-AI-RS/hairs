// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hairs.Assurance;

namespace Hairs.Cli.Assurance;

/// <summary>
/// <c>draft-catalog</c>: writes the entries of a catalog that somebody would otherwise have to write by hand.
/// </summary>
internal static partial class AssuranceCommand
{
    // BuildOptions is in another file, and the compiler decides which one it reads first.
    private static string[] DraftOptions => ["--root", "--catalog", "--metadata", "--metadata-version", "--path", .. BuildOptions];

    private static int DraftCatalog(Options options, TextWriter output, TextWriter error)
    {
        string root = RootOf(options);
        string path = options.Value("--catalog") ?? throw new UsageException("draft-catalog needs --catalog <file>");
        Win32PInvoke.BuildSelection build = BuildSelectionOf(options);
        AssuranceComponentConfig config = LoadConfig(root)
            ?? throw new AssuranceConfigException($"{Path.Combine(root, AssuranceComponentConfig.FileName)} does not exist; draft-catalog needs it.");
        RequireSpdx(config);

        ComponentCorpus loaded = ComponentCorpus.Load(root, config);
        AssurancePlan plan = AssuranceGenerator.Plan(loaded.Corpus, ScannerFor(config), config);
        string? below = options.Value("--path")?.Replace('\\', '/').TrimEnd('/');
        bool Selects(string file) => below is null || file == below || file.StartsWith(below + "/", StringComparison.Ordinal);
        if (!plan.Files.Any(file => Selects(file.Source.RelativePath)))
            throw new UsageException($"--path: '{below}' contains no covered file. The path is relative to the root.");

        DeterministicVerification.Draft draft = DeterministicVerification.DraftCatalog(root, path,
            (options.Value("--metadata"), options.Value("--metadata-version")), config.VerificationPolicy, Selects, plan, loaded.Set, config.PreprocessorSymbols, build);
        bool writes = draft.Added != 0 && !options.Has("--dry-run");
        if (writes)
        {
            try
            {
                string full = DeterministicVerification.CatalogPath(root, path);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                AssuranceSourceText.WriteAtomically(full, draft.Content, draft.Before);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                error.WriteLine($"hairs assurance: could not write {path}: {exception.Message}");
                return Refused;
            }
        }

        WriteDraft(draft, output);
        WriteLine(output, draft.Added == 0 ? $"Nothing to add to {path}."
            : !writes ? $"Dry run: nothing was written. {Plural(draft.Added, "entry", "entries")} would be added to {path}."
            : $"Wrote {Plural(draft.Added, "entry", "entries")} to {path}" + (draft.Kept == 0 ? "." : $", after the {draft.Kept} that it had.") +
                $" They count only after a person has gone through them and pinned the file in the policy: {DeterministicVerification.Pins(draft.Content)[0]}");
        return Done;
    }

    // What needs a decision comes first.
    private static void WriteDraft(DeterministicVerification.Draft draft, TextWriter output)
    {
        ILookup<string, DeterministicVerification.Evidence> results = draft.Comparison.Results.ToLookup(evidence => evidence.Result);
        Write("The code contradicts Windows. Correct it. If the name means something else here, move the entry to the list \"unrelated\":", results["failed"]);
        Write("HAIRS cannot judge these. Complete the entry, or check the declaration yourself:", results["incomplete"].Concat(results["ambiguous"]));

        List("No entry, because Windows has the name for different things. Add the one that is meant:", draft.Choices);
        List("No entry, although Windows has the name:", draft.Unfit);
        List("No entry, because Windows does not have the name:", draft.Unknown.Select(declaration => (declaration, "")));
        if (draft.Unrelated != 0)
            WriteLine(output, $"Left out, because a catalog lists them as unrelated: {Plural(draft.Unrelated, "declaration")}");
        if (draft.Added != 0)
            WriteLine(output, $"Results of the new entries: {ResultCounts(draft.Comparison)}");

        void List(string title, IEnumerable<(DeterministicVerification.Unreferenced Declaration, string Detail)> declarations)
        {
            foreach (var ((file, _, subject, _, line), detail) in declarations)
            {
                if (title.Length != 0)
                    WriteLine(output, title);
                title = "";
                WriteLine(output, Invariant($"  {file}({line}): {subject}"));
                if (detail.Length != 0)
                    WriteLine(output, "    " + detail);
            }
        }

        void Write(string title, IEnumerable<DeterministicVerification.Evidence> evidences)
        {
            DeterministicVerification.Evidence[] all = [.. evidences];
            if (all.Length != 0)
                WriteLine(output, title);
            foreach (DeterministicVerification.Evidence evidence in all)
            {
                WriteLine(output, Invariant($"  {evidence.File}({evidence.Line}): {evidence.Subject}, compared with {evidence.Locator}"));
                WriteDetails(evidence, "    ", output);
            }
        }
    }

    private static string Plural(int count, string one, string several) => Invariant($"{count} {(count == 1 ? one : several)}");
}
