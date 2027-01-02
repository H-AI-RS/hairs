// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Hairs.Assurance;
using Hairs.Language.CSharp;
using Microsoft.CodeAnalysis.CSharp;

namespace Hairs.Cli.Assurance;

/// <summary>
/// What the Git history says about signatures: which version of a declaration somebody signed, and which commit wrote
/// the signature.
/// </summary>
internal sealed class SignatureHistory
{
    /// <summary>Any human line that does not read PENDING, with the marker of HAIRS or the older one of Broiler.</summary>
    private const string Signed =
        "(Hairs|Broiler)-Human:[[:space:]]*([^P[:space:]]|P([^E]|$)|PE([^N]|$)|PEN([^D]|$)|PEND([^I]|$)|PENDI([^N]|$)|PENDIN([^G]|$)|PENDING[^[:space:]])";

    private const string CommitMark = "commit:";

    private readonly CSharpAssuranceFileScanner _scanner;
    private readonly CSharpParseOptions _parseOptions;
    private readonly Dictionary<string, Signature[]> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Reviewer, string Short), HashSet<string>> _versions = [];
    private readonly Dictionary<(string Statement, string Fingerprint), List<string>> _commits = [];

    private SignatureHistory(CSharpAssuranceFileScanner scanner, CSharpParseOptions parseOptions) =>
        (_scanner, _parseOptions) = (scanner, parseOptions);

    /// <param name="Statement">The human line without a fingerprint: the alias, and what the reviewer assessed.</param>
    /// <param name="Fingerprint">The whole fingerprint of the version that the line approves.</param>
    /// <param name="Written">The fingerprint as the line states it, or null if it leaves it to the machine line.</param>
    /// <param name="IsWhole">False for a signature of an older version, with six characters.</param>
    internal readonly record struct Signature(string Reviewer, string Statement, string Fingerprint, string? Written, bool IsWhole);

    /// <summary>
    /// The whole fingerprints of all versions that <paramref name="reviewer"/> signed with these six characters. More
    /// than one means that somebody exchanged the code below a signature, or a coincidence. Both need a person.
    /// </summary>
    internal IReadOnlyCollection<string> VersionsOf(string reviewer, string signed) =>
        _versions.TryGetValue((reviewer, signed), out HashSet<string>? versions) ? versions : [];

    /// <summary>
    /// The commits that wrote this signature, oldest first. Completing a fingerprint and moving a declaration do not
    /// count, because they repeat what somebody has stated before.
    /// </summary>
    internal IReadOnlyList<string> CommitsOf(Signature signature) =>
        _commits.TryGetValue((signature.Statement, signature.Fingerprint), out List<string>? commits) ? commits : [];

    /// <summary>
    /// What a human line approves, or null if it approves nothing. Six characters stand for the code that is there,
    /// if they fit, and the caller has to know that this alone proves nothing.
    /// </summary>
    internal static Signature? SignatureOf(AssuranceAnnotation? annotation, string current)
    {
        if (annotation?.Reviewer is not { } reviewer)
            return null;

        string? written = annotation.HumanFingerprint is AssuranceVocabulary.ToBeFilled ? null : annotation.HumanFingerprint;
        string? value = written ?? annotation.RecordedFingerprint;
        string? fingerprint = AssuranceVocabulary.IsWellFormedFingerprint(value) ? value
            : AssuranceVocabulary.IsShortFormOf(value, current) ? current
            : null;
        return fingerprint is null ? null
            : new Signature(reviewer, string.Join("; ", [reviewer, .. annotation.HumanAssessment]), fingerprint, written, value == fingerprint);
    }

    /// <summary>
    /// Reads every version of a source file in which somebody added or changed a signature, in the whole repository and
    /// up to the current commit. It fails if the history is not complete, because its first commit then looks as if all
    /// signatures came with it.
    /// </summary>
    internal static SignatureHistory? Read(
        string root, CSharpAssuranceFileScanner scanner, CSharpParseOptions parseOptions, out string? problem)
    {
        if (Git.Run(root, out problem, "rev-parse", "--is-shallow-repository") is not { } shallow)
            return null;

        if (Git.Text(shallow).Trim() != "false")
        {
            problem = "this clone is shallow. Run 'git fetch --unshallow', or set 'fetch-depth: 0' in a workflow";
            return null;
        }

        // A merge is compared with each of its parents, because it can contain changes of its own.
        if (Git.Run(root, out problem, "log", "--reverse", "--topo-order", "-m", "--no-ext-diff", "--no-textconv", "--no-renames",
                "--no-color", "--text", $"--format={CommitMark}%H %P", "--name-only", "-z", $"-G{Signed}", "HEAD", "--", ":(top)*.cs") is not { } log)
        {
            return null;
        }

        var changes = new List<(string Commit, string[] Parents, List<string> Files)>();
        foreach (string part in Git.Text(log).Split('\0').Select(static part => part.TrimStart('\n')).Where(static part => part.Length > 0))
        {
            if (!part.StartsWith(CommitMark, StringComparison.Ordinal) || part.EndsWith(".cs", StringComparison.Ordinal))
            {
                changes[^1].Files.Add(part);
                continue;
            }

            string[] ids = part[CommitMark.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (changes.Count == 0 || changes[^1].Commit != ids[0])
                changes.Add((ids[0], ids[1..], []));
        }

        var history = new SignatureHistory(scanner, parseOptions);
        using var objects = new Git.Objects(root);
        foreach ((string commit, string[] parents, List<string> files) in changes)
        {
            string[] changed = [.. files.Distinct(StringComparer.Ordinal)];
            HashSet<Signature> before = [.. parents.SelectMany(parent => history.SignaturesIn(objects, parent, changed))];
            foreach (Signature signature in history.SignaturesIn(objects, commit, changed).Distinct())
                history.Add(signature, commit, isNew: !before.Contains(signature) &&
                    (signature.Written is null || !before.Contains(signature with { Written = null })));
        }

        problem = objects.Problem;
        return problem is null ? history : null;
    }

    private void Add(Signature signature, string commit, bool isNew)
    {
        (string, string) version = (signature.Reviewer, signature.Fingerprint[..AssuranceVocabulary.ShortFingerprintWidth]);
        if (!_versions.TryGetValue(version, out HashSet<string>? versions))
            _versions[version] = versions = new HashSet<string>(StringComparer.Ordinal);

        versions.Add(signature.Fingerprint);
        if (!isNew)
            return;

        (string, string) statement = (signature.Statement, signature.Fingerprint);
        if (!_commits.TryGetValue(statement, out List<string>? commits))
            _commits[statement] = commits = [];

        if (commits.Count == 0 || commits[^1] != commit)
            commits.Add(commit);
    }

    private IEnumerable<Signature> SignaturesIn(Git.Objects objects, string commit, string[] files)
    {
        foreach (string file in files)
        {
            if (objects.Read($"{commit}:{file}", out string id) is not { } bytes)
                continue;

            if (!_files.TryGetValue(id, out Signature[]? signatures))
                _files[id] = signatures = SignaturesIn(bytes, file);

            foreach (Signature signature in signatures)
                yield return signature;
        }
    }

    private Signature[] SignaturesIn(byte[] bytes, string file)
    {
        if (!AssuranceSourceText.TryDecode(bytes, out AssuranceSourceText? source, out _))
            return [];

        string text = AssuranceCommand.WithHairsMarkers(source!.Text, _parseOptions);
        return [.. AssuranceCandidates.Classify(new AssuranceLines(text), _scanner.ScanFile(text, file))
            .Select(static candidate => SignatureOf(candidate.Annotation, candidate.Unit.Fingerprint))
            .OfType<Signature>()];
    }
}
