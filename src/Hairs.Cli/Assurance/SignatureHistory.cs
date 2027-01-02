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
    private const int MostBytes = 2 << 20, MostNesting = 500;

    /// <summary>
    /// Without brackets, as in a long sum, code can nest as deep as the file is long. Each byte needs up to 500 bytes of
    /// stack then. Most files are small enough for the usual stack.
    /// </summary>
    private const int StackPerByte = 750, UsualStack = 64 << 20;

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
    private readonly Func<Signature, bool> _matters;
    private readonly Git.Objects _objects;
    private readonly Dictionary<string, FileVersion> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Reviewer, string Short), List<Version>> _versions = [];
    private readonly Dictionary<Meaning, Trace> _traces = [];
    private readonly HashSet<Meaning> _seen = [];
    private readonly Dictionary<string, HashSet<string>> _declared = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<Meaning>> _inParent = new(StringComparer.Ordinal);

    private SignatureHistory(
        string root, CSharpAssuranceFileScanner scanner, CSharpParseOptions parseOptions, Func<Signature, bool> matters, Git.Objects objects) =>
        (_root, _scanner, _parseOptions, _matters, _objects) = (root, scanner, parseOptions, matters, objects);

    /// <summary>Why an answer of this object cannot be used, for example because this clone does not have all files.</summary>
    internal string? Problem { get; private set; }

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

    /// <summary>What became of a signature, or of the content of a file.</summary>
    /// <param name="Origins">The commits that wrote it, oldest first.</param>
    /// <param name="Withdrawals">The commits that took it back, oldest first.</param>
    internal sealed record Trace(List<Origin> Origins, List<string> Withdrawals);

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
    /// Completing a fingerprint and moving a declaration do not write a signature, because they repeat what somebody has
    /// stated before. Removing it while the code stays takes it back.
    /// </summary>
    internal Trace TraceOf(Meaning meaning) => _traces.GetValueOrDefault(meaning) ?? new Trace([], []);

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
            byte[]? found = Git.Ask(_root, out _, out string? problem, "grep", "-a", "-h", "-F", "--no-color", "--no-recurse-submodules", "-e", "-Human:", parent, "--", ":(top)");
            Problem ??= problem;
            lines = [.. Git.Text(found ?? []).Split('\n')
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
    /// <param name="matters">
    /// Selects the signatures that somebody asks about. The others are left out, because one commit can bring millions.
    /// </param>
    internal static SignatureHistory? Read(
        string root, CSharpAssuranceFileScanner scanner, CSharpParseOptions parseOptions, Func<Signature, bool> matters, out string? problem)
    {
        if (ChangesOf(root, out problem, "--text", $"-G{Signed}", "HEAD", "--", ":(top,icase)*.cs") is not { } changes)
            return null;

        using var objects = new Git.Objects(root);
        var history = new SignatureHistory(root, scanner, parseOptions, matters, objects);
        OnThread(UsualStack, () =>
        {
            for (int position = 0; position < changes.Count; position++)
                history.Add(changes[position], position);
        });
        problem = objects.Problem;
        return problem is null ? history : null;
    }

    /// <summary>
    /// What became of the current content of a file, or null and the reason. A commit that only moves the file, or
    /// changes its mode, neither writes the content nor takes it back.
    /// </summary>
    internal static Trace? TraceOfFile(string root, string path, out string? problem)
    {
        if (Git.Run(root, out problem, "hash-object", "--", path) is not { } hash)
            return null;

        string id = Git.Text(hash).Trim();
        if (ChangesOf(root, out problem, $"--find-object={id}", "HEAD") is not { } changes)
            return null;

        var trace = new Trace([], []);
        for (int position = 0; position < changes.Count; position++)
        {
            Change change = changes[position];
            int[] more = [.. change.ByParent.Select(files => files.Count(file => file.After == id) - files.Count(file => file.Before == id))];
            if (change.DiffersFromAllParents && Array.TrueForAll(more, static count => count > 0))
                trace.Origins.Add(new Origin(change.Commit, change.Parents.FirstOrDefault(), position,
                    change.IsMerge ? Doubt.Merge : change.HasOtherAuthor ? Doubt.OtherAuthor : Doubt.None, CanBeCarried: false));
            else if (Array.Exists(more, static count => count < 0))
                trace.Withdrawals.Add(change.Commit);
        }

        return trace;
    }

    /// <summary>
    /// The commit that took something back after <paramref name="origin"/> had written it, or null. Whoever writes the
    /// same again later cannot rely on the older commit.
    /// </summary>
    internal static string? WithdrawalAfter(string root, Trace trace, Origin origin, ref string? problem)
    {
        foreach (string commit in Enumerable.Reverse(trace.Withdrawals))
        {
            Git.Ask(root, out bool isOlder, out string? failure, "merge-base", "--is-ancestor", origin.Commit, commit);
            problem ??= failure;
            if (isOlder)
                return commit;
        }

        return null;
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

    private static void WithStackFor(byte[] bytes, Action action)
    {
        if (bytes.Length * StackPerByte <= UsualStack)
            action();
        else
            OnThread(bytes.Length * StackPerByte, action);
    }

    private static void OnThread(int stack, Action action)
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
        }, stack);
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
                if (isInAParent || Array.Exists(before, version => version.Meanings.Contains(signature.Meaning)))
                    continue;

                // A line that is new in every file that HAIRS can read can still come from one that it cannot.
                bool canBeCarried = (old.Contains(Nothing) || _seen.Contains(signature.Meaning)) &&
                    !Array.Exists(old, id => Declares(id, signature.Meaning.Value) == true);
                AddOrigin(signature.Meaning, new Origin(
                    change.Commit, change.Parents.FirstOrDefault(), position, DoubtAbout(signature, change), canBeCarried));
            }
        }

        HashSet<Meaning> after = [.. files.SelectMany(file => VersionOf(file).Meanings)];
        _seen.UnionWith(after);
        foreach (Meaning meaning in before.SelectMany(static version => version.Meanings).Distinct())
        {
            if (_traces.TryGetValue(meaning, out Trace? trace) && !after.Contains(meaning) && Array.Exists(files, file => Declares(file, meaning.Value) != false))
                trace.Withdrawals.Add(change.Commit);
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

        if (!_versions.TryGetValue(key, out List<Version>? versions))
            _versions[key] = versions = [];

        // With two of them, it is already clear that a person has to look.
        if (versions.Count == 0 || versions.Count == 1 && versions[0].Fingerprint != fingerprint)
            versions.Add(new Version(fingerprint, commit, Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(author))));
    }

    private void AddOrigin(Meaning meaning, Origin origin)
    {
        if (!_traces.TryGetValue(meaning, out Trace? trace))
            _traces[meaning] = trace = new Trace([], []);

        // The same line can stand in many places of one commit.
        if (trace.Origins.Count == 0 || trace.Origins[^1] != origin)
            trace.Origins.Add(origin);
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
            WithStackFor(bytes, () =>
            {
                read.AddRange(SignaturesInCode(text, id));
                if (text.Contains("Broiler-", StringComparison.Ordinal))
                    read.AddRange(SignaturesInCode(AssuranceCommand.WithHairsMarkers(text, _parseOptions), id));
            });
        }

        HashSet<(Meaning, bool)> known = [.. read.Select(static signature => (signature.Meaning, signature.IsAlone))];
        return _files[id] = new FileVersion(
            [.. read.Distinct()], [.. written.Where(line => !known.Contains((line.Meaning, line.IsAlone)))], isReadable);
    }

    private IEnumerable<Signature> SignaturesInCode(string text, string id) =>
        AssuranceCandidates.Classify(new AssuranceLines(text), _scanner.ScanFile(text, id))
            .Select(static candidate => SignatureOf(candidate.Annotation, candidate.Unit.Fingerprint))
            .OfType<Signature>()
            .Where(_matters);

    /// <summary>Whether a file has this version of a declaration, or null if HAIRS cannot read the file.</summary>
    private bool? Declares(string id, string fingerprint)
    {
        if (id == Nothing)
            return false;

        if (!VersionOf(id).IsReadable)
            return null;

        if (!_declared.TryGetValue(id, out HashSet<string>? fingerprints))
        {
            byte[] bytes = _objects.Read(id) ?? [];
            TryText(bytes, out string text);
            _declared[id] = fingerprints = [];
            WithStackFor(bytes, () => fingerprints.UnionWith(_scanner.ScanFile(text, id).Units.Select(static unit => unit.Unit.Fingerprint)));
        }

        return fingerprints.Contains(fingerprint);
    }

    /// <summary>
    /// The signatures in a text, wherever they stand: in code that HAIRS cannot read, in a region that a directive
    /// disables, or in a file of another kind.
    /// </summary>
    private IEnumerable<Signature> SignaturesInText(string text)
    {
        string? machine = null;
        for (Match match = Line.Match(text); match.Success; match = match.NextMatch())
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
            if (signature is { } found && _matters(found))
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
