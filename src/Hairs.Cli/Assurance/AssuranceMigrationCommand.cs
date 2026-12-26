// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using Hairs.Assurance;
using Hairs.Language.CSharp;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Hairs.Cli.Assurance;

internal static partial class AssuranceCommand
{
    private static int Migrate(Options options, TextWriter output, TextWriter error)
    {
        string root = RootOf(options);
        AssuranceComponentConfig config = OwnedConfig(root, "migrate");
        ComponentSourceSet sources = ComponentSources.Discover(root, config);
        CSharpParseOptions parseOptions = CSharpAssuranceScanner.OptionsFor(
            config.PreprocessorSymbols ?? CSharpAssuranceScanner.DefaultPreprocessorSymbols);
        bool dryRun = options.Has("--dry-run");
        int tags = 0;
        int files = 0;
        int failures = 0;

        foreach (ComponentSourceFile file in sources.Files)
        {
            if (!AssuranceSourceText.TryRead(file.FullPath, out AssuranceSourceText? source, out string? problem))
            {
                error.WriteLine($"{file.RelativePath}: {problem}");
                failures++;
                continue;
            }

            SourceText text = SourceText.From(source!.Text);
            List<TextChange> changes = BroilerMarkerChanges(text, parseOptions);
            if (changes.Count == 0)
                continue;

            if (!dryRun && !source.TryWrite(file.FullPath, text.WithChanges(changes).ToString(), out problem, atomic: true))
            {
                error.WriteLine($"{file.RelativePath}: {problem}");
                failures++;
                continue;
            }

            tags += changes.Count;
            files++;
        }

        string verb = dryRun ? "Would migrate" : "Migrated";
        output.WriteLine(Invariant($"{verb} {tags} tags in {files} files. {failures} files failed."));
        return failures == 0 ? Done : Refused;
    }

    private static List<TextChange> BroilerMarkerChanges(SourceText text, CSharpParseOptions parseOptions)
    {
        var changes = new List<TextChange>();
        foreach (SyntaxTrivia trivia in CSharpSyntaxTree.ParseText(text, parseOptions).GetRoot().DescendantTrivia())
        {
            if (!trivia.IsKind(SyntaxKind.SingleLineCommentTrivia))
                continue;

            string comment = trivia.ToString();
            string? marker = comment switch
            {
                _ when comment.StartsWith("// Broiler-AI:", StringComparison.Ordinal) => AssuranceVocabulary.AiMarker,
                _ when comment.StartsWith("// Broiler-Human:", StringComparison.Ordinal) => AssuranceVocabulary.HumanMarker,
                _ when comment.StartsWith("// Broiler-Falsified-If:", StringComparison.Ordinal) => AssuranceVocabulary.FalsifiedIfMarker,
                _ => null,
            };
            if (marker is null)
                continue;

            int start = trivia.SpanStart;
            int lineStart = text.Lines.GetLineFromPosition(start).Start;
            if (!string.IsNullOrWhiteSpace(text.ToString(TextSpan.FromBounds(lineStart, start))))
                continue;

            int markerLength = comment.IndexOf(':') + 1;
            changes.Add(new TextChange(new TextSpan(start, markerLength), marker));
        }

        return changes;
    }
}
