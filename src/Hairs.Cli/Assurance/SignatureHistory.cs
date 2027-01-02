// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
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

    /// <summary>
    /// Larger or more deeply nested code can cost the parser minutes, or more stack than a thread can have. Somebody
    /// could put such a file into the history once, and no later commit gets it out again. So it counts as unreadable.
    /// </summary>
    private const int MostBytes = 2 << 20, MostNesting = 500, StackSize = 1500 << 20;

    /// <summary>What Git writes as the mode of a submodule.</summary>
    private const string Submodule = "160000";

    /// <summary>Stands for a file that does not exist before or after a commit.</summary>
    private const string Nothing = "";

    private static readonly Regex Line = new(
        @"(?:Hairs|Broiler)-(?<kind>AI|Human):(?<body>[^\r\n]*)", RegexOptions.CultureInvariant);

    private static readonly Regex MachineValue = new(@"(?:^|;)\s*Fingerprint=(?<value>[^;\s]+)", RegexOptions.CultureInvariant);

    private readonly string _root;
    private readonly CSharpAssuranceFileScanner _scanner;
    private readonly CSharpParseOptions _parseOptions;
    private readonly Git.Objects _objects;
    private readonly Dictionary<string, FileVersion> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Reviewer, string Short), List<Version>> _versions = [];
    private readonly Dictionary<Meaning, List<Origin>> _origins = [];
    private readonly Dictionary<Meaning, List<string>> _withdrawals = [];
    private readonly HashSet<Meaning> _seen = [];
    private readonly Dictionary<string, HashSet<string>> _declared = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<Meaning>> _inParent = new(StringComparer.Ordinal);

    private SignatureHistory(string root, CSharpAssuranceFileScanner scanner, CSharpParseOptions parseOptions, Git.Objects objects) =>
        (_root, _scanner, _parseOptions, _objects) = (root, scanner, parseOptions, objects);

    /// <summary>What a human line says: who approves which version, and what they assess.</summary>
    /// <param name="Statement">The alias, and the reviewer's own assessment if there is one.</param>
    /// <param name="Value">The fingerprint of the version, as somebody has written it.</param>
    internal readonly record struct Meaning(string Statement, string Value);

    /// <param name="IsAlone">The human line has no fingerprint, so the one of the machine line above it counts.</param>
    /// <param name="Version">The whole fingerprint of the code below the line, or null if the line is for other code.</param>
    internal readonly record struct Signature(string Reviewer, Meaning Meaning, bool IsAlone, string? Version)
    {
        /// <summary>False for a signature of an older version of HAIRS, with six characters.</summary>
        internal bool IsWhole => AssuranceVocabulary.IsWellFormedFingerprint(Meaning.Value);
    }

    /// <summary>A version of a declaration that had a signature.</summary>
    /// <param name="Fingerprint">Its whole fingerprint, or null if nobody can tell, for example because the file cannot be read.</param>
    internal sealed record Version(string? Fingerprint, string Commit, string Author);

    /// <summary>Why a commit does not show what the reviewer approves, although it wrote the signature.</summary>
    internal enum Doubt
    {
        None,

        /// <summary>Git can put a signature from one branch above code from another one, without a conflict.</summary>
        Merge,

        /// <summary>An alias does not say what it is for. A merge or a rebase can put it above other code.</summary>
        AliasAlone,

        /// <summary>The code below it was another one in this commit, or nobody can read it.</summary>
        NoCode,

        /// <summary>Somebody else made the change, and the committer has only taken it over.</summary>
        OtherAuthor,
    }

    /// <summary>A commit that wrote a signature.</summary>
    /// <param name="Position">Its place in the history. A later commit has a higher one.</param>
    /// <param name="CanBeCarried">
    /// Whether the code came with the same commit, so that the line could have been in another file before.
    /// </param>
    internal sealed record Origin(string Commit, string? Parent, int Position, Doubt Doubt, bool CanBeCarried);

    /// <param name="Signatures">Those above a declaration.</param>
    /// <param name="Unread">All others. Nobody can tell which code they are for.</param>
    private sealed record FileVersion(IReadOnlyList<Signature> Signatures, IReadOnlyList<Signature> Unread, bool IsReadable)
    {
        internal IEnumerable<Signature> All => Signatures.Concat(Unread);

        internal HashSet<Meaning> Meanings { get; } = [.. Signatures.Concat(Unread).Select(static signature => signature.Meaning)];
    }

    private sealed record FileChange(string Before, string After);

    /// <param name="ByParent">
    /// The changed files, once for each parent. If there are fewer entries than parents, the merge has the human lines
    /// of one of its parents, so it has written none of them.
    /// </param>
    private sealed record Change(string Commit, string[] Parents, bool HasOtherAuthor, string Author, List<List<FileChange>> ByParent)
    {
        internal IEnumerable<FileChange> Files => ByParent.SelectMany(static files => files);

        internal bool IsMerge => Parents.Length > 1;

        internal bool DiffersFromAllParents => ByParent.Count >= Parents.Length;
    }

    /// <summary>
    /// The first two versions that <paramref name="reviewer"/> signed with these six characters, each with its first
    /// commit. Two mean that somebody exchanged the code below a signature, or a coincidence. Both need a person.
    /// </summary>
    internal IReadOnlyList<Version> VersionsOf(string reviewer, string signed) =>
        _versions.TryGetValue((reviewer, signed), out List<Version>? versions) ? versions : [];

    /// <summary>
    /// The commits that wrote this signature, oldest first. Completing a fingerprint and moving a declaration do not
    /// count, because they repeat what somebody has stated before.
    /// </summary>
    internal IReadOnlyList<Origin> OriginsOf(Meaning meaning) =>
        _origins.TryGetValue(meaning, out List<Origin>? origins) ? origins : [];

    /// <summary>
    /// The commit that took this signature back after <paramref name="origin"/> had written it, or null. It removed the
    /// signature and left the code, so whoever writes the same line again later cannot rely on the older commit.
    /// </summary>
    internal string? WithdrawalAfter(Meaning meaning, Origin origin) =>
        _withdrawals.TryGetValue(meaning, out List<string>? commits)
            ? commits.LastOrDefault(commit => Git.Run(_root, out _, "merge-base", "--is-ancestor", origin.Commit, commit) is not null)
            : null;

    /// <summary>
    /// Whether the same line was already in the parent commit, in any file. A commit that copies or renames a file only
    /// carries such a line along.
    /// </summary>
    internal bool IsCarried(Meaning meaning, Origin origin)
    {
        if (!origin.CanBeCarried || origin.Parent is not { } parent)
            return false;

        if (!_inParent.TryGetValue(parent, out HashSet<Meaning>? lines))
        {
            lines = [.. Git.Text(Git.Find(_root, parent, "-Human:")).Split('\n')
                .Select(static line => TryText(Encoding.Latin1.GetBytes(line), out string text) ? text : line)
                .SelectMany(SignaturesInText)
                .Select(static signature => signature.Meaning)];
            _inParent[parent] = lines;
        }

        return lines.Contains(meaning);
    }

    /// <summary>What a human line approves, or null if it approves nothing.</summary>
    /// <param name="current">The whole fingerprint of the code below the line.</param>
    internal static Signature? SignatureOf(AssuranceAnnotation? annotation, string current) =>
        annotation?.Reviewer is not { } reviewer ? null
        : SignatureOf(reviewer, annotation.HumanAssessment, annotation.HumanFingerprint, annotation.RecordedFingerprint) is not { } signature ? null
        : signature with
        {
            Version = signature.Meaning.Value == current || AssuranceVocabulary.IsShortFormOf(signature.Meaning.Value, current) ? current : null,
        };

    private static Signature? SignatureOf(string reviewer, IEnumerable<string> assessment, string? written, string? recorded)
    {
        bool isAlone = written is null or AssuranceVocabulary.ToBeFilled;
        string? value = isAlone ? recorded : written;
        return AssuranceVocabulary.IsWellFormedFingerprint(value) || AssuranceVocabulary.IsShortFingerprint(value)
            ? new Signature(reviewer, new Meaning(string.Join("; ", [reviewer, .. assessment]), value!), isAlone, Version: null)
            : null;
    }

    /// <summary>
    /// Reads every version of a source file in which somebody added or changed a signature, in the whole repository and
    /// up to the current commit. It fails if the history is not complete, because its first commit then looks as if all
    /// signatures came with it.
    /// </summary>
    internal static SignatureHistory? Read(
        string root, CSharpAssuranceFileScanner scanner, CSharpParseOptions parseOptions, out string? problem)
    {
        if (ChangesOf(root, out problem, "--text", $"-G{Signed}", "HEAD", "--", ":(top,icase)*.cs") is not { } changes)
            return null;

        using var objects = new Git.Objects(root);
        var history = new SignatureHistory(root, scanner, parseOptions, objects);
        WithLargeStack(() =>
        {
            for (int position = 0; position < changes.Count; position++)
                history.Add(changes[position], position);
        });
        problem = objects.Problem;
        return problem is null ? history : null;
    }

    /// <summary>
    /// The commits that wrote the current content of a file, oldest first, and none if it is not committed. A commit
    /// that only moves the file, or changes its mode, has not written it.
    /// </summary>
    internal static IReadOnlyList<Origin>? OriginsOfFile(string root, string path, out string? problem)
    {
        if (Git.Run(root, out problem, "hash-object", "--", path) is not { } here)
            return null;

        string id = Git.Text(here).Trim();
        if (ChangesOf(root, out problem, $"--find-object={id}", "HEAD") is not { } changes)
            return null;

        bool isCommitted = Git.Run(root, out _, "rev-parse", "--verify", "--quiet", $"HEAD:./{path}") is { } there && Git.Text(there).Trim() == id;
        return !isCommitted ? [] : [.. changes
            .Select(static (change, position) => (change, position))
            .Where(entry => entry.change.DiffersFromAllParents && entry.change.ByParent.TrueForAll(files =>
                files.Count(file => file.After == id) > files.Count(file => file.Before == id)))
            .Select(static entry => new Origin(entry.change.Commit, entry.change.Parents.FirstOrDefault(), entry.position,
                entry.change.IsMerge ? Doubt.Merge : entry.change.HasOtherAuthor ? Doubt.OtherAuthor : Doubt.None, CanBeCarried: false))];
    }

    /// <summary>
    /// The commits with a change that <paramref name="filter"/> selects, oldest first, or null and the reason. It fails if
    /// the history is not complete.
    /// </summary>
    private static List<Change>? ChangesOf(string root, out string? problem, params string[] filter)
    {
        if (Git.Run(root, out problem, "rev-parse", "--is-shallow-repository") is not { } shallow)
            return null;

        if (Git.Text(shallow).Trim() != "false")
        {
            problem = "this clone is shallow. Run 'git fetch --unshallow', or set 'fetch-depth: 0' in a workflow";
            return null;
        }

        // A merge is compared with each of its parents, because it can contain changes of its own.
        if (Git.Run(root, out problem, ["log", "--full-history", "--reverse", "--topo-order", "-m", "--no-ext-diff", "--no-textconv",
                "--no-renames", "--no-color", "--raw", "--no-abbrev", "-z", "--format=%x01%H%x00%P%x00%ae%x00%ce%x00%an", .. filter]) is not { } log)
        {
            return null;
        }

        string[] parts = Git.Text(log).Split('\0');
        var changes = new List<Change>();
        for (int at = 0; at + 4 < parts.Length;)
        {
            string commit = parts[at].TrimStart('\n', '\x01');
            string[] parents = parts[at + 1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            bool hasOtherAuthor = !string.Equals(parts[at + 2], parts[at + 3], StringComparison.OrdinalIgnoreCase);
            if (changes.Count == 0 || changes[^1].Commit != commit)
                changes.Add(new Change(commit, parents, hasOtherAuthor, parts[at + 4], []));

            changes[^1].ByParent.Add([]);

            // Behind each of these comes a name, which can have any character. A submodule has the ID of a commit that
            // this repository does not have.
            for (at += 5; at + 1 < parts.Length && parts[at].TrimStart('\n').StartsWith(':'); at += 2)
            {
                string[] entry = parts[at].TrimStart('\n', ':').Split(' ');
                changes[^1].ByParent[^1].Add(new FileChange(IdOf(entry[0], entry[2]), IdOf(entry[1], entry[3])));
            }
        }

        return changes;

        static string IdOf(string mode, string id) => mode is Submodule or "000000" ? Nothing : id;
    }

    private static void WithLargeStack(Action action)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = ExceptionDispatchInfo.Capture(exception);
            }
        }, StackSize);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }

    private void Add(Change change, int position)
    {
        FileVersion[] before = [.. change.Files.Select(static file => file.Before).Distinct(StringComparer.Ordinal).Select(VersionOf)];
        foreach (Signature signature in before.SelectMany(static version => version.All))
        {
            // Git does not list the commit before this one if the file was in UTF-16 there.
            AddVersion(signature, change.Parents[0], change.Author);
            _seen.Add(signature.Meaning);
        }

        string[] files = [.. change.Files.Select(static file => file.After).Distinct(StringComparer.Ordinal)];
        foreach (string file in files)
        {
            bool isInAParent = !change.DiffersFromAllParents || change.ByParent.Exists(changed => !changed.Exists(one => one.After == file));
            string[] old = [.. change.Files.Where(one => one.After == file).Select(static one => one.Before)];
            foreach (Signature signature in VersionOf(file).All)
            {
                AddVersion(signature, change.Commit, change.Author);
                if (!signature.IsWhole || isInAParent || Array.Exists(before, version => version.Meanings.Contains(signature.Meaning)))
                    continue;

                // A line that is new in every file that HAIRS can read can still come from one that it cannot.
                bool canBeCarried = (old.Contains(Nothing) || _seen.Contains(signature.Meaning)) &&
                    !Array.Exists(old, id => Declares(id, signature.Meaning.Value) == true);
                AddTo(_origins, signature.Meaning, new Origin(
                    change.Commit, change.Parents.FirstOrDefault(), position, DoubtAbout(signature, change), canBeCarried));
            }
        }

        HashSet<Meaning> after = [.. files.SelectMany(file => VersionOf(file).Meanings)];
        _seen.UnionWith(after);
        foreach (Meaning meaning in before.SelectMany(static version => version.Meanings).Distinct())
        {
            if (!after.Contains(meaning) && Array.Exists(files, file => Declares(file, meaning.Value) != false))
                AddTo(_withdrawals, meaning, change.Commit);
        }
    }

    private static Doubt DoubtAbout(Signature signature, Change change) =>
        change.IsMerge ? Doubt.Merge
        : signature.IsAlone ? Doubt.AliasAlone
        : signature.Version is null ? Doubt.NoCode
        : change.HasOtherAuthor ? Doubt.OtherAuthor
        : Doubt.None;

    private void AddVersion(Signature signature, string commit, string author)
    {
        string? fingerprint = signature.IsWhole ? signature.Meaning.Value : signature.Version;
        (string, string) key = (signature.Reviewer, signature.Meaning.Value[..AssuranceVocabulary.ShortFingerprintWidth]);

        // With two of them, it is already clear that a person has to look.
        if (!_versions.TryGetValue(key, out List<Version>? versions) || versions.Count == 1 && versions[0].Fingerprint != fingerprint)
            AddTo(_versions, key, new Version(fingerprint, commit, Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(author))));
    }

    private static void AddTo<TKey, T>(Dictionary<TKey, List<T>> lists, TKey key, T value)
        where TKey : notnull
    {
        if (!lists.TryGetValue(key, out List<T>? values))
            lists[key] = values = [];

        if (values.Count == 0 || !values[^1]!.Equals(value))
            values.Add(value);
    }

    private FileVersion VersionOf(string id)
    {
        if (_files.TryGetValue(id, out FileVersion? version))
            return version;

        byte[] bytes = id == Nothing ? [] : _objects.Read(id) ?? [];
        bool isReadable = TryText(bytes, out string text) && IsReadable(bytes);
        Signature[] written = [.. SignaturesInText(text)];
        var read = new List<Signature>();
        if (isReadable && written.Length > 0)
        {
            read.AddRange(SignaturesInCode(text, id));
            if (text.Contains("Broiler-", StringComparison.Ordinal))
                read.AddRange(SignaturesInCode(AssuranceCommand.WithHairsMarkers(text, _parseOptions), id));
        }

        HashSet<(Meaning, bool)> known = [.. read.Select(static signature => (signature.Meaning, signature.IsAlone))];
        return _files[id] = new FileVersion(
            [.. read.Distinct()], [.. written.Where(line => !known.Contains((line.Meaning, line.IsAlone)))], isReadable);
    }

    private IEnumerable<Signature> SignaturesInCode(string text, string id) =>
        AssuranceCandidates.Classify(new AssuranceLines(text), _scanner.ScanFile(text, id))
            .Select(static candidate => SignatureOf(candidate.Annotation, candidate.Unit.Fingerprint))
            .OfType<Signature>();

    /// <summary>Whether a file has this version of a declaration, or null if HAIRS cannot read the file.</summary>
    private bool? Declares(string id, string fingerprint)
    {
        if (id == Nothing)
            return false;

        if (!VersionOf(id).IsReadable)
            return null;

        if (!_declared.TryGetValue(id, out HashSet<string>? fingerprints))
        {
            TryText(_objects.Read(id) ?? [], out string text);
            _declared[id] = fingerprints = [.. _scanner.ScanFile(text, id).Units.Select(static unit => unit.Unit.Fingerprint)];
        }

        return fingerprints.Contains(fingerprint);
    }

    /// <summary>
    /// The signatures in a text, wherever they stand: in code that HAIRS cannot read, in a region that a directive
    /// disables, or in a file of another kind.
    /// </summary>
    private static IEnumerable<Signature> SignaturesInText(string text)
    {
        string? machine = null;
        foreach (Match match in Line.Matches(text))
        {
            string body = match.Groups["body"].Value;
            if (match.Groups["kind"].Value == "AI")
            {
                machine = MachineValue.Match(body) is { Success: true } value ? value.Groups["value"].Value : null;
                continue;
            }

            string[] parts = body.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            const string field = AssuranceVocabulary.FingerprintField + "=";
            if (parts.Length == 0 || !AssuranceVocabulary.IsAlias(parts[0]))
                continue;

            string? written = parts.FirstOrDefault(static part => part.StartsWith(field, StringComparison.Ordinal))?[field.Length..];
            Signature? signature = SignatureOf(parts[0], parts.Skip(1).Where(static part => !part.StartsWith(field, StringComparison.Ordinal)), written, machine);
            machine = null;
            if (signature is { } found)
                yield return found;
        }
    }

    private static bool IsReadable(byte[] bytes)
    {
        if (bytes.Length > MostBytes)
            return false;

        int nesting = 0;
        foreach (byte value in bytes)
        {
            if (value is (byte)'(' or (byte)'[' or (byte)'{')
                nesting++;
            else if (nesting > 0 && value is (byte)')' or (byte)']' or (byte)'}')
                nesting--;

            if (nesting > MostNesting)
                return false;
        }

        return true;
    }

    /// <summary>
    /// The text of a file, and whether HAIRS can read it. If not, at least the markers show. That is also so for UTF-16,
    /// where each of their letters has a zero beside it.
    /// </summary>
    private static bool TryText(byte[] bytes, out string text)
    {
        bool isText = AssuranceSourceText.TryDecode(bytes, out AssuranceSourceText? source, out _);
        text = isText ? source!.Text : Encoding.Latin1.GetString(bytes).Replace("\0", string.Empty, StringComparison.Ordinal);
        return isText;
    }
}
