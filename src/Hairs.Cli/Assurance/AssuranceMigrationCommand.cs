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
        var documents = new List<MigrationDocument>();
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
            documents.Add(new MigrationDocument(file, source, changes.Count, renamed,
                [.. AssuranceCandidates.Classify(new AssuranceLines(renamed), scanner.ScanFile(renamed, file.RelativePath))]));
        }

        using var signatures = new SignatureMigration(root, scanner, parseOptions, documents.SelectMany(static document => document.Candidates));
        foreach (MigrationDocument document in documents)
        {
            string desired = signatures.Complete(document, output, error, out Action count);
            if (string.Equals(desired, document.Source.Text, StringComparison.Ordinal))
            {
                count();
                continue;
            }

            if (!dryRun && !document.Source.TryWrite(document.File.FullPath, desired, out string? problem, atomic: true))
            {
                error.WriteLine($"{document.File.RelativePath}: {problem}");
                failures++;
                continue;
            }

            count();
            tags += document.Tags;
            files += document.Tags == 0 ? 0 : 1;
        }

        string verb = dryRun ? "Would migrate" : "Migrated";
        output.WriteLine(Invariant($"{verb} {tags} tags in {files} files. {failures} files failed."));
        signatures.Report(output, error, dryRun);
        return failures == 0 && signatures.Open == 0 ? Done : Refused;
    }

    /// <param name="Tags">How many markers of Broiler the file has.</param>
    /// <param name="Text">The file with those markers renamed.</param>
    private sealed record MigrationDocument(
        ComponentSourceFile File, AssuranceSourceText Source, int Tags, string Text, IReadOnlyList<AssuranceCandidate> Candidates);

    /// <summary>
    /// Replaces the six characters in the signatures of older versions by the whole fingerprint, if the Git history
    /// shows that the code is the one that was signed. Otherwise nobody knows what the reviewer approved.
    /// </summary>
    /// <param name="candidates">All declarations of the component.</param>
    private sealed class SignatureMigration(
        string root, CSharpAssuranceFileScanner scanner, CSharpParseOptions parseOptions, IEnumerable<AssuranceCandidate> candidates) : IDisposable
    {
        private readonly HashSet<(string Reviewer, string Signed)> _asked =
            [.. candidates.Select(ShortSignatureOf).OfType<SignatureHistory.Signature>().Select(static signature => (signature.Reviewer, signature.Meaning.Value))];
        private SignatureHistory? _history;
        private string? _closed;
        private int _completed;
        private int _outrun;
        private int _unknown;

        /// <summary>Why the history cannot be used.</summary>
        private string? Problem => _closed ?? _history?.Problem;

        /// <summary>How many signatures a person still has to look at.</summary>
        internal int Open => _outrun + _unknown;

        private static SignatureHistory.Signature? ShortSignatureOf(AssuranceCandidate candidate) =>
            SignatureHistory.SignatureOf(candidate.Annotation, candidate.Unit.Fingerprint) is { IsWhole: false, Version: not null } signature ? signature : null;

        internal string Complete(MigrationDocument document, TextWriter output, TextWriter error, out Action count)
        {
            var lines = new AssuranceLines(document.Text);
            int completed = 0;
            int outrun = 0;
            int unknown = 0;
            foreach (AssuranceCandidate candidate in document.Candidates)
            {
                if (ShortSignatureOf(candidate) is not { } signature)
                    continue;

                int line = candidate.Annotation!.HumanLine;
                string fingerprint = candidate.Unit.Fingerprint;
                string reviewer = signature.Reviewer;
                string signed = signature.Meaning.Value;
                string where = Invariant($"{document.File.RelativePath}({candidate.Unit.DeclarationLine + 1}): {candidate.Unit.Name}");
                (SignatureHistory.Version? since, SignatureHistory.Version? other) = History()?.VersionsOf(signature) ?? default;
                if (since is null || Problem is not null)
                {
                    unknown++;
                    if (Problem is null)
                        error.WriteLine($"{where}: no commit has this signature of {reviewer}. Commit it, and run this again.");
                    continue;
                }

                string body = $"{signature.Meaning.Statement}; {AssuranceVocabulary.FingerprintField}={fingerprint}";
                if (other is not null)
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
                    output.WriteLine($"  {where}: {signature.Meaning.Statement}, since commit {since.Commit[..7]} by " +
                        DeterministicVerification.Visible(since.Author));
                }

                lines.Replace(line, AssuranceAnnotation.RenderHumanLine(AssuranceLines.IndentOf(lines[line]), body));
            }

            count = () =>
            {
                _completed += completed;
                _outrun += outrun;
                _unknown += unknown;
            };
            return completed + outrun == 0 ? document.Text : lines.Render();
        }

        internal void Report(TextWriter output, TextWriter error, bool dryRun)
        {
            if (_completed + Open == 0)
                return;

            if (Problem is not null)
            {
                error.WriteLine($"hairs assurance: {Plural(_unknown, "signature")} with six characters cannot be completed. " +
                    $"Only the whole Git history shows what was signed, but {Problem}.");
                return;
            }

            output.WriteLine(Invariant($"{(dryRun ? "Would complete" : "Completed")} {Plural(_completed, "signature")} with the Git history. ") +
                Invariant($"To review again: {_outrun}. Not committed yet: {_unknown}."));
        }

        private SignatureHistory? History()
        {
            if (_history is null && _closed is null)
                _history = SignatureHistory.Open(root, scanner, parseOptions, signature => _asked.Contains(
                    (signature.Reviewer, signature.Meaning.Value[..AssuranceVocabulary.ShortFingerprintWidth])), out _closed);

            return _history;
        }

        public void Dispose() => _history?.Dispose();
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
