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
    private readonly string _root;
    private readonly Dictionary<string, FileVersion> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Reviewer, string Short), HashSet<string>> _versions = [];
    private readonly Dictionary<(string Statement, string Fingerprint), List<Origin>> _origins = [];
    private readonly Dictionary<(string Statement, string Fingerprint), List<string>> _withdrawals = [];

    private SignatureHistory(string root, CSharpAssuranceFileScanner scanner, CSharpParseOptions parseOptions) =>
        (_root, _scanner, _parseOptions) = (root, scanner, parseOptions);

    /// <param name="Statement">The human line without a fingerprint: the alias, and what the reviewer assessed.</param>
    /// <param name="Fingerprint">The whole fingerprint of the version that the line approves.</param>
    /// <param name="Written">The fingerprint as the line states it, or null if it leaves it to the machine line.</param>
    /// <param name="IsWhole">False for a signature of an older version, with six characters.</param>
    internal readonly record struct Signature(string Reviewer, string Statement, string Fingerprint, string? Written, bool IsWhole)
    {
        /// <summary>What the line says, however it is written.</summary>
        internal (string Statement, string Fingerprint) Meaning => (Statement, Fingerprint);
    }

    /// <summary>One version of a file: its signatures, and the fingerprints of all its declarations.</summary>
    private sealed record FileVersion(Signature[] Signatures, string[] Declarations);

    /// <summary>A commit that wrote a signature.</summary>
    /// <param name="IsMerge">
    /// Git can put a signature from one branch above code from another one, without a conflict. So a merge says nothing
    /// about what the person who made it approves.
    /// </param>
    /// <param name="Position">Its place in the history. A later commit has a higher one.</param>
    internal readonly record struct Origin(string Commit, bool IsMerge, int Position);

    /// <summary>
    /// The whole fingerprints of all versions that <paramref name="reviewer"/> signed with these six characters. More
    /// than one means that somebody exchanged the code below a signature, or a coincidence. Both need a person.
    /// </summary>
    internal IReadOnlyCollection<string> VersionsOf(string reviewer, string signed) =>
        _versions.TryGetValue((reviewer, signed), out HashSet<string>? versions) ? versions : [];

    /// <summary>
    /// The commits that wrote this signature, oldest first. Completing a fingerprint and moving a declaration do not
    /// count, because they repeat what somebody has stated before. Six characters do not either, because they do not
    /// say for which code they are.
    /// </summary>
    internal IReadOnlyList<Origin> OriginsOf(Signature signature) =>
        _origins.TryGetValue(signature.Meaning, out List<Origin>? origins) ? origins : [];

    /// <summary>
    /// The commit that took this signature back after <paramref name="origin"/> had written it, or null. It removed the
    /// signature and left the code, so whoever writes the same line again later cannot rely on the older commit.
    /// </summary>
    internal string? WithdrawalAfter(Signature signature, Origin origin) =>
        _withdrawals.TryGetValue(signature.Meaning, out List<string>? commits)
            ? commits.LastOrDefault(commit => Git.Run(_root, out _, "merge-base", "--is-ancestor", origin.Commit, commit) is not null)
            : null;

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
        if (Git.Run(root, out problem, "log", "--full-history", "--reverse", "--topo-order", "-m", "--no-ext-diff", "--no-textconv", "--no-renames",
                "--no-color", "--text", $"--format={CommitMark}%H %P", "--name-only", "-z", $"-G{Signed}", "HEAD", "--", ":(top,icase)*.cs") is not { } log)
        {
            return null;
        }

        var changes = new List<(string Commit, string[] Parents, List<string> Files)>();
        foreach (string part in Git.Text(log).Split('\0').Select(static part => part.TrimStart('\n')).Where(static part => part.Length > 0))
        {
            if (!part.StartsWith(CommitMark, StringComparison.Ordinal) || part.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                changes[^1].Files.Add(part);
                continue;
            }

            string[] ids = part[CommitMark.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (changes.Count == 0 || changes[^1].Commit != ids[0])
                changes.Add((ids[0], ids[1..], []));
        }

        var history = new SignatureHistory(root, scanner, parseOptions);
        using var objects = new Git.Objects(root);
        for (int position = 0; position < changes.Count; position++)
        {
            (string commit, string[] parents, List<string> files) = changes[position];
            string[] changed = [.. files.Distinct(StringComparer.Ordinal)];
            HashSet<Signature> before = [.. parents.SelectMany(parent => history.VersionsIn(objects, parent, changed)).SelectMany(static file => file.Signatures)];
            FileVersion[] now = [.. history.VersionsIn(objects, commit, changed)];
            foreach ((string Statement, string Fingerprint) meaning in before.Select(static signature => signature.Meaning).Distinct()
                .Except(now.SelectMany(static file => file.Signatures).Select(static signature => signature.Meaning))
                .Where(meaning => now.Any(file => file.Declarations.Contains(meaning.Fingerprint, StringComparer.Ordinal))))
            {
                Add(history._withdrawals, meaning, commit);
            }

            foreach (Signature signature in now.SelectMany(static file => file.Signatures).Distinct())
            {
                history.AddVersion(signature);
                if (signature.IsWhole && !before.Contains(signature) &&
                    (signature.Written is null || !before.Contains(signature with { Written = null })))
                {
                    Add(history._origins, signature.Meaning, new Origin(commit, parents.Length > 1, position));
                }
            }
        }

        problem = objects.Problem;
        return problem is null ? history : null;
    }

    private void AddVersion(Signature signature)
    {
        (string, string) version = (signature.Reviewer, signature.Fingerprint[..AssuranceVocabulary.ShortFingerprintWidth]);
        if (!_versions.TryGetValue(version, out HashSet<string>? versions))
            _versions[version] = versions = new HashSet<string>(StringComparer.Ordinal);

        versions.Add(signature.Fingerprint);
    }

    private static void Add<T>(Dictionary<(string, string), List<T>> commits, (string, string) meaning, T commit)
    {
        if (!commits.TryGetValue(meaning, out List<T>? known))
            commits[meaning] = known = [];

        if (known.Count == 0 || !known[^1]!.Equals(commit))
            known.Add(commit);
    }

    private IEnumerable<FileVersion> VersionsIn(Git.Objects objects, string commit, string[] files)
    {
        foreach (string file in files)
        {
            if (objects.Read($"{commit}:{file}", out string id) is not { } bytes)
                continue;

            if (!_files.TryGetValue(id, out FileVersion? version))
                _files[id] = version = VersionOf(bytes, file);

            yield return version;
        }
    }

    private FileVersion VersionOf(byte[] bytes, string file)
    {
        if (!AssuranceSourceText.TryDecode(bytes, out AssuranceSourceText? source, out _))
            return new FileVersion([], []);

        string text = AssuranceCommand.WithHairsMarkers(source!.Text, _parseOptions);
        IReadOnlyList<AssuranceCandidate> candidates = AssuranceCandidates.Classify(new AssuranceLines(text), _scanner.ScanFile(text, file));
        return new FileVersion(
            [.. candidates.Select(static candidate => SignatureOf(candidate.Annotation, candidate.Unit.Fingerprint)).OfType<Signature>()],
            [.. candidates.Select(static candidate => candidate.Unit.Fingerprint)]);
    }
}
