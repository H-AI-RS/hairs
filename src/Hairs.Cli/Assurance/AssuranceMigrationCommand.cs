// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        CSharpAssuranceFileScanner scanner = ScannerFor(config);
        bool dryRun = options.Has("--dry-run");
        int tags = 0;
        int files = 0;
        int failures = 0;
        var signatures = new SignatureMigration(root, scanner, parseOptions);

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
            string renamed = changes.Count == 0 ? source.Text : text.WithChanges(changes).ToString();
            string desired = signatures.Complete(renamed, file.RelativePath, output, error, out Action count);
            if (string.Equals(desired, source.Text, StringComparison.Ordinal))
            {
                count();
                continue;
            }

            if (!dryRun && !source.TryWrite(file.FullPath, desired, out problem, atomic: true))
            {
                error.WriteLine($"{file.RelativePath}: {problem}");
                failures++;
                continue;
            }

            count();
            tags += changes.Count;
            files += changes.Count == 0 ? 0 : 1;
        }

        string verb = dryRun ? "Would migrate" : "Migrated";
        output.WriteLine(Invariant($"{verb} {tags} tags in {files} files. {failures} files failed."));
        signatures.Report(output, error, dryRun);
        return failures == 0 && signatures.Open == 0 ? Done : Refused;
    }

    /// <summary>
    /// Replaces the six characters in the signatures of older versions by the whole fingerprint, if the Git history
    /// shows that the code is the one that was signed. Otherwise nobody knows what the reviewer approved.
    /// </summary>
    private sealed class SignatureMigration(string root, CSharpAssuranceFileScanner scanner, CSharpParseOptions parseOptions)
    {
        private SignatureHistory? _history;
        private string? _problem;
        private bool _read;
        private int _completed;
        private int _outrun;
        private int _unknown;

        /// <summary>How many signatures a person still has to look at.</summary>
        internal int Open => _outrun + _unknown;

        internal string Complete(string text, string path, TextWriter output, TextWriter error, out Action count)
        {
            var lines = new AssuranceLines(text);
            int completed = 0;
            int outrun = 0;
            int unknown = 0;
            foreach (AssuranceCandidate candidate in AssuranceCandidates.Classify(lines, scanner.ScanFile(text, path)))
            {
                string fingerprint = candidate.Unit.Fingerprint;
                if (candidate.Annotation is not { } annotation ||
                    SignatureHistory.SignatureOf(annotation, fingerprint) is not { IsWhole: false, Version: not null } signature)
                {
                    continue;
                }

                string reviewer = signature.Reviewer;
                string signed = signature.Meaning.Value;
                string where = Invariant($"{path}({candidate.Unit.DeclarationLine + 1}): {candidate.Unit.Name}");
                IReadOnlyList<SignatureHistory.Version> versions = History()?.VersionsOf(reviewer, signed) ?? [];
                if (versions.Count == 0)
                {
                    unknown++;
                    if (_history is not null)
                        error.WriteLine($"{where}: no commit has this signature of {reviewer}. Commit it, and run this again.");
                    continue;
                }

                string body = $"{signature.Meaning.Statement}; {AssuranceVocabulary.FingerprintField}={fingerprint}";
                if (versions.FirstOrDefault(version => version.Fingerprint != fingerprint) is { } other)
                {
                    outrun++;
                    error.WriteLine(other.Fingerprint is null
                        ? $"{where}: nobody can tell which code {reviewer} signed in commit {other.Commit[..7]}. It needs a new review."
                        : $"{where}: {reviewer} signed other code with the same six characters in commit {other.Commit[..7]}. It needs a new review.");
                    body = $"{AssuranceVocabulary.Stale}; Previous={reviewer}@{signed}";
                }
                else
                {
                    completed++;
                    output.WriteLine($"  {where}: {signature.Meaning.Statement}, since commit {versions[0].Commit[..7]} by " +
                        DeterministicVerification.Visible(versions[0].Author));
                }

                lines.Replace(annotation.HumanLine,
                    AssuranceAnnotation.RenderHumanLine(AssuranceLines.IndentOf(lines[annotation.HumanLine]), body));
            }

            count = () =>
            {
                _completed += completed;
                _outrun += outrun;
                _unknown += unknown;
            };
            return completed + outrun == 0 ? text : lines.Render();
        }

        internal void Report(TextWriter output, TextWriter error, bool dryRun)
        {
            if (_completed + Open == 0)
                return;

            if (_problem is not null)
            {
                error.WriteLine($"hairs assurance: {Plural(_unknown, "signature")} with six characters cannot be completed. " +
                    $"Only the whole Git history shows what was signed, but {_problem}.");
                return;
            }

            output.WriteLine(Invariant($"{(dryRun ? "Would complete" : "Completed")} {Plural(_completed, "signature")} with the Git history. ") +
                Invariant($"To review again: {_outrun}. Not committed yet: {_unknown}."));
        }

        private SignatureHistory? History()
        {
            if (!_read)
                _history = SignatureHistory.Read(root, scanner, parseOptions, out _problem);

            _read = true;
            return _history;
        }
    }

    /// <summary>A source text with the markers of Broiler renamed.</summary>
    internal static string WithHairsMarkers(string text, CSharpParseOptions parseOptions)
    {
        SourceText source = SourceText.From(text);
        List<TextChange> changes = BroilerMarkerChanges(source, parseOptions);
        return changes.Count == 0 ? text : source.WithChanges(changes).ToString();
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
