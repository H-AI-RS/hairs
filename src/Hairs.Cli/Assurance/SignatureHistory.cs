// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using System.Threading;
using Hairs.Assurance;
using Hairs.Language.CSharp;
using Microsoft.CodeAnalysis.CSharp;

namespace Hairs.Cli.Assurance;

/// <summary>
/// What the Git history says about signatures: which version of a declaration somebody signed, and which commit wrote
/// the signature.
/// </summary>
/// <remarks>
/// It looks at old files as text first. It reads the code of one only if an answer depends on it, because a commit stays
/// in the history for good, also one with a small file that keeps the parser busy for hours.
/// </remarks>
internal sealed class SignatureHistory : IDisposable
{
    /// <summary>Any human line that does not read PENDING, with the marker of HAIRS or the older one of Broiler.</summary>
    private const string Signed =
        "(Hairs|Broiler)-Human:[[:space:]]*([^P[:space:]]|P([^E]|$)|PE([^N]|$)|PEN([^D]|$)|PEND([^I]|$)|PENDI([^N]|$)|PENDIN([^G]|$)|PENDING[^[:space:]])";

    /// <summary>
    /// Code can nest as deep as the file is long. Each byte needs up to 500 bytes of stack then, and a thread cannot have
    /// more than 2 GB. Larger files count as unreadable.
    /// </summary>
    private const int MostBytes = 2 << 20, StackPerByte = 750, LeastStack = 16 << 20;

    /// <summary>What Git writes as the mode of a submodule.</summary>
    private const string Submodule = "160000";

    /// <summary>Stands for a file that does not exist before or after a commit.</summary>
    private const string Nothing = "";

    // C# has more line breaks than the two that everybody knows.
    private static readonly Regex Marker = new(
        @"(?:Hairs|Broiler)-(?<kind>AI|Human):(?<body>[^\r\n\u0085\u2028\u2029]*)", RegexOptions.CultureInvariant);

    private readonly string _root;
    private readonly CSharpAssuranceFileScanner _scanner;
    private readonly CSharpParseOptions _parseOptions;
    private readonly Func<Signature, bool> _matters;
    private readonly Git.Objects _objects;
    private readonly Dictionary<string, IReadOnlyList<Line>> _lines = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Code?> _code = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<Meaning>> _anywhere = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ILookup<Meaning, string>> _sources = new(StringComparer.Ordinal);
    private readonly Dictionary<(string, string), bool> _isAncestor = [];
    private Dictionary<Meaning, Trace>? _traces;
    private Dictionary<Meaning, Version>? _first;
    private readonly Dictionary<(string Reviewer, string Short), List<Version>> _versions = [];

    /// <summary>How long a file may keep the parser busy. Each one that takes longer leaves less for the next.</summary>
    private TimeSpan _patience = TimeSpan.FromSeconds(10);

    private SignatureHistory(
        string root, CSharpAssuranceFileScanner scanner, CSharpParseOptions parseOptions, Func<Signature, bool> matters) =>
        (_root, _scanner, _parseOptions, _matters, _objects) = (root, scanner, parseOptions, matters, new Git.Objects(root));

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

        /// <summary>Somebody else may have made the change, and the committer has only taken it over.</summary>
        OtherAuthor,
    }

    /// <param name="Before">The ID of the content before the commit.</param>
    internal sealed record FileChange(string Path, string Before, string After);

    /// <param name="ByParent">
    /// The changed files, once for each parent. If there are fewer entries than parents, the merge has the human lines
    /// of one of its parents, so it has written none of them.
    /// </param>
    internal sealed record Change(string Commit, string[] Parents, bool HasOtherAuthor, string Author, List<List<FileChange>> ByParent)
    {
        internal IEnumerable<FileChange> Files => ByParent.SelectMany(static files => files);

        internal bool DiffersFromAllParents => ByParent.Count >= Parents.Length;

        internal Doubt DoubtAbout(bool isAlone) =>
            Parents.Length > 1 ? Doubt.Merge : isAlone ? Doubt.AliasAlone : HasOtherAuthor ? Doubt.OtherAuthor : Doubt.None;
    }

    /// <summary>A commit that wrote something.</summary>
    /// <param name="Position">Its place in the history. A commit comes behind all those that it builds on.</param>
    /// <param name="Files">Where.</param>
    internal sealed record Origin(Change Change, int Position, Doubt Doubt, IReadOnlyList<FileChange> Files)
    {
        internal string Commit => Change.Commit;
    }

    /// <summary>A commit that removed something. That alone does not take it back: the code can be gone as well.</summary>
    internal sealed record Removal(Change Change, int Position, IReadOnlyList<FileChange> Files);

    /// <summary>What became of a signature, or of the content of a file, oldest first.</summary>
    internal sealed record Trace(List<Origin> Origins, List<Removal> Removals);

    /// <summary>A signature as it stands in a text.</summary>
    /// <param name="Stands">
    /// Whether it has a comment of its own, as HAIRS writes it, and is not a part of a string or of another comment. In a
    /// file that HAIRS cannot read, nobody can tell, so every one counts.
    /// </param>
    private readonly record struct Line(Signature Signature, bool Stands);

    /// <param name="Declared">The fingerprints of all declarations.</param>
    /// <param name="Signatures">The signatures above them.</param>
    private sealed record Code(HashSet<string> Declared, IReadOnlyCollection<Signature> Signatures);

    /// <summary>Why the answers of this object cannot be used, for example because this clone does not have all files.</summary>
    internal string? Problem
    {
        get => field ?? _objects.Problem;
        private set => field ??= value;
    }

    /// <summary>
    /// Opens the history of the whole repository up to the current commit, or returns null and the reason. It has to be
    /// complete, because the first commit of an incomplete one looks as if all signatures came with it.
    /// </summary>
    /// <param name="matters">
    /// Selects the signatures that somebody asks about. The others are left out, because one commit can bring millions.
    /// </param>
    internal static SignatureHistory? Open(
        string root, CSharpAssuranceFileScanner scanner, CSharpParseOptions parseOptions, Func<Signature, bool> matters, out string? problem)
    {
        if (Git.Run(root, out problem, "rev-parse", "--is-shallow-repository") is not { } shallow)
            return null;

        if (Git.Text(shallow).Trim() == "false")
            return new SignatureHistory(root, scanner, parseOptions, matters);

        problem = "this clone is shallow. Run 'git fetch --unshallow', or set 'fetch-depth: 0' in a workflow";
        return null;
    }

    public void Dispose() => _objects.Dispose();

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
    /// What the history knows of a signature with six characters: the first commit that has exactly this one, and another
    /// version that its reviewer signed with the same six. The other one means that somebody exchanged the code below the
    /// signature, or a coincidence, or that nobody can tell. Each of them needs a person.
    /// </summary>
    internal (Version? Since, Version? Other) VersionsOf(Signature signature)
    {
        if (_first is null)
        {
            _first = [];
            foreach (Change change in SignatureChanges())
            {
                // Git does not list the commit before this one if it cannot search the file there, as in UTF-16.
                foreach (string id in change.Files.Select(static file => file.Before).Where(static id => id != Nothing).Distinct(StringComparer.Ordinal))
                    AddVersions(id, change.Parents[0], change.Author);

                foreach (string id in change.Files.Select(static file => file.After).Distinct(StringComparer.Ordinal))
                {
                    foreach (Line line in LinesOf(id).Where(static line => line.Stands))
                        _first.TryAdd(line.Signature.Meaning, new Version(null, change.Commit, change.Author));

                    AddVersions(id, change.Commit, change.Author);
                }
            }
        }

        return (_first.GetValueOrDefault(signature.Meaning),
            _versions.GetValueOrDefault(KeyOf(signature))?.Find(version => version.Fingerprint != signature.Version));
    }

    private static (string, string) KeyOf(Signature signature) =>
        (signature.Reviewer, signature.Meaning.Value[..AssuranceVocabulary.ShortFingerprintWidth]);

    private void AddVersions(string id, string commit, string author)
    {
        foreach (IGrouping<Signature, Line> group in LinesOf(id).Where(static line => line.Stands).GroupBy(static line => line.Signature))
        {
            if (!_versions.TryGetValue(KeyOf(group.Key), out List<Version>? versions))
                _versions[KeyOf(group.Key)] = versions = [];

            // With two of them, it is already clear that a person has to look.
            if (versions.Count > 1)
                continue;

            string?[] signed = group.Key.IsWhole ? [group.Key.Meaning.Value]
                : CodeOf(id) is { } code ? [.. code.Signatures.Where(signature => signature.Meaning == group.Key.Meaning && signature.IsAlone == group.Key.IsAlone).Select(static signature => signature.Version)]
                : [null];
            if (!group.Key.IsWhole && signed.Length < group.Count())
                signed = [.. signed, null];

            foreach (string? fingerprint in signed.Where(fingerprint => versions.TrueForAll(version => version.Fingerprint != fingerprint)).Distinct())
                versions.Add(new Version(fingerprint, commit, author));
        }
    }

    /// <summary>
    /// The commits that wrote a signature, and those that removed it. Completing a fingerprint and moving a declaration
    /// write none, because they repeat what somebody has stated before.
    /// </summary>
    internal Trace TraceOf(Meaning meaning)
    {
        if (_traces is null)
        {
            _traces = [];
            IReadOnlyList<Change> changes = SignatureChanges();
            for (int position = 0; position < changes.Count; position++)
                AddTraces(_traces, changes[position], position);
        }

        return _traces.GetValueOrDefault(meaning) ?? new Trace([], []);
    }

    private void AddTraces(Dictionary<Meaning, Trace> traces, Change change, int position)
    {
        (ILookup<Meaning, FileChange> Before, ILookup<Meaning, FileChange> After)[] byParent =
            [.. change.ByParent.Select(files => (Standing(files, static file => file.Before), Standing(files, static file => file.After)))];
        HashSet<Meaning> whole = [.. change.Files.Select(static file => file.After).Distinct(StringComparer.Ordinal).SelectMany(LinesOf)
            .Where(static line => line.Stands && !line.Signature.IsAlone).Select(static line => line.Signature.Meaning)];
        foreach (Meaning meaning in byParent.SelectMany(static parent => parent.Before.Concat(parent.After)).Select(static lines => lines.Key).Distinct())
        {
            if (!traces.TryGetValue(meaning, out Trace? trace))
                traces[meaning] = trace = new Trace([], []);

            if (change.DiffersFromAllParents && Array.TrueForAll(byParent, parent => parent.After.Contains(meaning) && !parent.Before.Contains(meaning)))
                trace.Origins.Add(new Origin(change, position, change.DoubtAbout(isAlone: !whole.Contains(meaning)), [.. byParent[0].After[meaning].Distinct()]));
            else if (Array.Find(byParent, parent => parent.Before[meaning].Count() > parent.After[meaning].Count()) is { Before: { } before })
                trace.Removals.Add(new Removal(change, position, [.. before[meaning].Distinct()]));
        }

        ILookup<Meaning, FileChange> Standing(List<FileChange> files, Func<FileChange, string> side) => files
            .SelectMany(file => LinesOf(side(file)).Where(static line => line.Stands).Select(line => (line.Signature.Meaning, file)))
            .ToLookup(static entry => entry.Meaning, static entry => entry.file);
    }

    /// <summary>Whether the signature stood above the code that it names, and named it itself.</summary>
    internal bool HasCode(Origin origin, Meaning meaning) => origin.Files.Any(file => CodeOf(file.After) is { } code &&
        code.Signatures.Any(signature => signature.Meaning == meaning && signature is { IsAlone: false, Version: not null }));

    /// <summary>
    /// Whether the commit brought the code along with its signature, from another place or from an older commit. A copy
    /// and a revert do that. If the code was there before, somebody has signed it.
    /// </summary>
    internal bool IsCarried(Trace trace, Origin origin, Meaning meaning)
    {
        if (origin.Change.Parents is not [{ } parent, ..] || origin.Files.Any(file => CodeOf(file.Before)?.Declared.Contains(meaning.Value) == true))
            return false;

        if (trace.Origins[0] != origin || trace.Removals.Exists(removal => removal.Position < origin.Position))
            return true;

        if (!_anywhere.TryGetValue(parent, out HashSet<Meaning>? lines))
        {
            byte[]? found = Git.Ask(_root, out _, out string? problem,
                "grep", "-a", "-h", "-F", "--no-color", "--no-recurse-submodules", "-e", "-AI:", "-e", "-Human:", parent, "--", ":(top)");
            Problem = problem;
            _anywhere[parent] = lines = [.. LinesIn(TextOf(found ?? [], out _), isReadable: true).Select(static line => line.Signature.Meaning)];
        }

        return lines.Contains(meaning);
    }

    /// <summary>
    /// Whether a commit took a signature back: it removed the line and left the code. Another declaration with the same
    /// text can have the same signature. As long as it stands there, it is valid.
    /// </summary>
    internal bool IsTakenBack(Removal removal, Meaning meaning) =>
        !StandsIn(removal.Change.Commit, meaning) &&
        removal.Files.Concat(removal.Change.Files).Any(file => CodeOf(file.After) is not { } code || code.Declared.Contains(meaning.Value));

    private bool StandsIn(string commit, Meaning meaning)
    {
        if (!_sources.TryGetValue(commit, out ILookup<Meaning, string>? sources))
        {
            byte[]? found = Git.Ask(_root, out _, out string? problem,
                "grep", "-a", "-l", "-z", "-F", "--full-name", "--no-color", "--no-recurse-submodules", "-e", "-Human:", commit, "--", ":(top,icase)*.cs");
            Problem = problem;
            Dictionary<string, string> files = FilesOf(commit);
            _sources[commit] = sources = Git.Text(found ?? []).Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Select(name => files.GetValueOrDefault(name[(commit.Length + 1)..], Nothing))
                .Distinct(StringComparer.Ordinal)
                .SelectMany(id => LinesOf(id).Where(static line => line.Stands).Select(line => (line.Signature.Meaning, id)))
                .ToLookup(static entry => entry.Meaning, static entry => entry.id);
        }

        return sources[meaning].Distinct(StringComparer.Ordinal).Any(id => CodeOf(id)?.Signatures.Any(signature => signature.Meaning == meaning) == true);
    }

    /// <summary>
    /// What became of the current content of a file. A commit that moves or copies the file, or changes its mode, does not
    /// write the content. It is taken back when no file has it any more.
    /// </summary>
    internal Trace TraceOfFile(string path)
    {
        var trace = new Trace([], []);
        byte[]? hash = Git.Run(_root, out string? problem, "hash-object", "--", path);
        Problem = problem;
        string id = Git.Text(hash ?? []).Trim();
        IReadOnlyList<Change> changes = hash is null ? [] : ChangesOf($"--find-object={id}", "HEAD");
        for (int position = 0; position < changes.Count; position++)
        {
            Change change = changes[position];
            bool isThere = FilesOf(change.Commit).ContainsValue(id);
            bool wasThere = Array.Exists(change.Parents, parent => FilesOf(parent).ContainsValue(id));
            if (isThere && !wasThere)
                trace.Origins.Add(new Origin(change, position, change.DoubtAbout(isAlone: false), []));
            else if (wasThere && !isThere)
                trace.Removals.Add(new Removal(change, position, []));
        }

        return trace;
    }

    /// <summary>
    /// The commit that took something back after <paramref name="origin"/> had written it, or null. Whoever writes the
    /// same again later cannot rely on the older commit.
    /// </summary>
    internal string? WithdrawalAfter(Trace trace, Origin origin, Func<Removal, bool> isTakenBack) => Enumerable.Reverse(trace.Removals)
        .TakeWhile(removal => removal.Position > origin.Position)
        .FirstOrDefault(removal => IsAncestor(origin.Commit, removal.Change.Commit) && isTakenBack(removal))?.Change.Commit;

    private bool IsAncestor(string older, string newer)
    {
        if (!_isAncestor.TryGetValue((older, newer), out bool answer))
        {
            Git.Ask(_root, out answer, out string? problem, "merge-base", "--is-ancestor", older, newer);
            Problem = problem;
            _isAncestor[(older, newer)] = answer;
        }

        return answer;
    }

    /// <summary>The IDs of all files in a commit, by their path.</summary>
    private Dictionary<string, string> FilesOf(string commit)
    {
        byte[]? tree = Git.Run(_root, out string? problem, "ls-tree", "-r", "-z", "--full-tree", commit);
        Problem = problem;
        return Git.Text(tree ?? []).Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(static entry => entry.Split('\t', 2))
            .ToDictionary(static entry => entry[1], static entry => entry[0].Split(' ')[2], StringComparer.Ordinal);
    }

    /// <summary>
    /// The commits with a source file in which somebody added, changed or removed a signature, oldest first. Each of them
    /// has all its source files, because the code can move to one without a signature.
    /// </summary>
    private IReadOnlyList<Change> SignatureChanges() =>
        ChangesOf("--text", $"-G{Signed}", "--pickaxe-all", "HEAD", "--", ":(top,icase)*.cs");

    private IReadOnlyList<Change> ChangesOf(params string[] filter)
    {
        // A merge is compared with each of its parents, because it can contain changes of its own.
        byte[]? log = Git.Run(_root, out string? problem, ["log", "--full-history", "--reverse", "--topo-order", "-m", "--no-ext-diff",
            "--no-textconv", "--no-renames", "--no-color", "--raw", "--no-abbrev", "-z", "--format=%x01%H%x00%P%x00%ae%x00%ce%x00%an", .. filter]);
        Problem = problem;
        string[] parts = Git.Text(log ?? []).Split('\0');
        var changes = new List<Change>();
        for (int at = 0; at + 4 < parts.Length;)
        {
            string commit = parts[at].TrimStart('\n', '\x01');
            if (changes.Count == 0 || changes[^1].Commit != commit)
            {
                changes.Add(new Change(commit, parts[at + 1].Split(' ', StringSplitOptions.RemoveEmptyEntries),
                    !string.Equals(parts[at + 2], parts[at + 3], StringComparison.OrdinalIgnoreCase),
                    Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(parts[at + 4])), []));
            }

            changes[^1].ByParent.Add([]);

            // Behind each of these comes a path, which can have any character. A submodule has the ID of a commit that
            // this repository does not have.
            for (at += 5; at + 1 < parts.Length && parts[at].TrimStart('\n').StartsWith(':'); at += 2)
            {
                string[] entry = parts[at].TrimStart('\n', ':').Split(' ');
                changes[^1].ByParent[^1].Add(new FileChange(parts[at + 1], IdOf(entry[0], entry[2]), IdOf(entry[1], entry[3])));
            }
        }

        return changes;

        static string IdOf(string mode, string id) => mode is Submodule or "000000" ? Nothing : id;
    }

    private byte[] BytesOf(string id) => id == Nothing ? [] : _objects.Read(id) ?? [];

    private IReadOnlyList<Line> LinesOf(string id)
    {
        if (!_lines.TryGetValue(id, out IReadOnlyList<Line>? lines))
        {
            byte[] bytes = BytesOf(id);
            string text = TextOf(bytes, out bool isText);
            _lines[id] = lines = [.. LinesIn(text, isReadable: isText && bytes.Length <= MostBytes)];
        }

        return lines;
    }

    /// <summary>The signatures in a text, wherever they stand: also in a string, in a region that a directive disables, or in a file of another kind.</summary>
    private IEnumerable<Line> LinesIn(string text, bool isReadable)
    {
        const string Field = AssuranceVocabulary.FingerprintField + "=";
        string? machine = null;
        for (Match match = Marker.Match(text); match.Success; match = match.NextMatch())
        {
            string[] parts = match.Groups["body"].Value.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            string? value = Array.Find(parts, static part => part.StartsWith(Field, StringComparison.Ordinal))?[Field.Length..];

            // In a string, more text can follow without a break.
            int digits = value?.AsSpan().IndexOfAnyExcept("0123456789ABCDEF") ?? -1;
            if (digits is AssuranceVocabulary.FingerprintWidth or AssuranceVocabulary.ShortFingerprintWidth)
                value = value![..digits];

            string? above = machine;
            machine = match.Groups["kind"].Value == "AI" ? value : null;
            if (match.Groups["kind"].Value == "Human" && parts.Length > 0 && AssuranceVocabulary.IsAlias(parts[0]) &&
                SignatureOf(parts[0], parts.Skip(1).Where(static part => !part.StartsWith(Field, StringComparison.Ordinal)), value, above) is { } signature &&
                _matters(signature))
            {
                yield return new Line(signature, !isReadable || HasItsOwnComment(text, match.Index));
            }
        }
    }

    private static bool HasItsOwnComment(string text, int marker)
    {
        int at = marker - 3;
        if (at < 0 || string.CompareOrdinal(text, at, "// ", 0, 3) != 0)
            return false;

        while (at > 0 && text[at - 1] is not ('\r' or '\n'))
        {
            if (!char.IsWhiteSpace(text[--at]))
                return false;
        }

        return true;
    }

    /// <summary>The text of a file, and whether it is one for HAIRS. If not, its lines are still good enough to find a signature.</summary>
    private static string TextOf(byte[] bytes, out bool isText)
    {
        isText = AssuranceSourceText.TryDecode(bytes, out AssuranceSourceText? source, out _);
        if (isText)
            return source!.Text;

        if (bytes is [0xFF, 0xFE, ..])
            return Encoding.Unicode.GetString(bytes);

        if (bytes is [0xFE, 0xFF, ..])
            return Encoding.BigEndianUnicode.GetString(bytes);

        // One wrong byte must not hide the others, so each line counts for itself.
        var text = new StringBuilder(bytes.Length);
        foreach (Range range in bytes.AsSpan().Split((byte)'\n'))
        {
            ReadOnlySpan<byte> line = bytes.AsSpan(range);
            text.Append((Utf8.IsValid(line) ? Encoding.UTF8 : Encoding.Latin1).GetString(line)).Append('\n');
        }

        return text.ToString();
    }

    /// <summary>What a version of a file declares, or null if HAIRS cannot read it.</summary>
    private Code? CodeOf(string id)
    {
        if (!_code.TryGetValue(id, out Code? code))
        {
            byte[] bytes = BytesOf(id);
            _code[id] = code = bytes.Length <= MostBytes && AssuranceSourceText.TryDecode(bytes, out AssuranceSourceText? source, out _)
                ? InTime(bytes.Length * StackPerByte, () => CodeIn(source!.Text))
                : null;
        }

        return code;
    }

    private Code CodeIn(string text)
    {
        var signatures = new Dictionary<int, Signature>();
        HashSet<string> declared = Read(text);
        if (text.Contains("Broiler-", StringComparison.Ordinal))
            Read(AssuranceCommand.WithHairsMarkers(text, _parseOptions));

        return new Code(declared, signatures.Values);

        HashSet<string> Read(string version)
        {
            AssuranceScannedFile file = _scanner.ScanFile(version, string.Empty);
            foreach (AssuranceCandidate candidate in AssuranceCandidates.Classify(new AssuranceLines(version), file))
            {
                if (SignatureOf(candidate.Annotation, candidate.Unit.Fingerprint) is { } signature && _matters(signature))
                    signatures.TryAdd(candidate.Annotation!.HumanLine, signature);
            }

            return [.. file.Units.Select(static unit => unit.Unit.Fingerprint)];
        }
    }

    /// <summary>
    /// Runs something with enough stack, and returns null if it fails or takes too long. Nothing can stop the parser, so
    /// its thread goes on then until the program ends.
    /// </summary>
    private T? InTime<T>(int stack, Func<T> read)
        where T : class
    {
        T? result = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = read();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // Somebody has committed this. Whatever is wrong with it, HAIRS cannot read it.
            }
        }, Math.Max(stack, LeastStack)) { IsBackground = true };
        thread.Start();
        if (thread.Join(_patience))
            return result;

        _patience = TimeSpan.FromSeconds(Math.Max(_patience.TotalSeconds / 2, 0.5));
        return null;
    }
}
