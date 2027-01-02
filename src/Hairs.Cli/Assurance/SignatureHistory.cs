// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Hairs.Assurance;
using Hairs.Language.CSharp;
using Microsoft.CodeAnalysis.CSharp;

namespace Hairs.Cli.Assurance;

/// <summary>
/// Which version of a declaration somebody signed, for the signatures of older HAIRS versions. Those hold only six
/// characters of the fingerprint, and other code with the same six is easy to find. The Git history still has the
/// code that was signed.
/// </summary>
internal sealed class SignatureHistory
{
    /// <summary>Any human line that does not read PENDING, with the marker of HAIRS or the older one of Broiler.</summary>
    private const string Signed =
        "(Hairs|Broiler)-Human:[[:space:]]*([^P[:space:]]|P([^E]|$)|PE([^N]|$)|PEN([^D]|$)|PEND([^I]|$)|PENDI([^N]|$)|PENDIN([^G]|$))";

    private const string CommitMark = "commit:";

    private readonly Dictionary<(string Reviewer, string Signed), HashSet<string>> _versions = [];

    private SignatureHistory()
    {
    }

    /// <summary>
    /// The whole fingerprints of all versions that <paramref name="reviewer"/> signed with these six characters. More
    /// than one means that somebody exchanged the code below a signature, or a coincidence. Both need a person.
    /// </summary>
    internal IReadOnlyCollection<string> VersionsOf(string reviewer, string signed) =>
        _versions.TryGetValue((reviewer, signed), out HashSet<string>? versions) ? versions : [];

    /// <summary>The value that a signature refers to: its own, or that of the machine line if it only states an alias.</summary>
    internal static string? SignedValue(AssuranceAnnotation annotation) =>
        annotation.Reviewer is null ? null
        : annotation.HumanFingerprint is null or AssuranceVocabulary.ToBeFilled ? annotation.RecordedFingerprint
        : annotation.HumanFingerprint;

    /// <summary>
    /// Reads every version of a source file in which somebody added or changed a signature, in the whole repository and
    /// up to the current commit. It fails if the history is not complete, because its first commit then looks as if all
    /// signatures came with it.
    /// </summary>
    internal static SignatureHistory? Read(
        string root, CSharpAssuranceFileScanner scanner, CSharpParseOptions parseOptions, out string? problem)
    {
        if (Git(root, out problem, "rev-parse", "--is-shallow-repository") is not { } shallow)
            return null;

        if (Encoding.UTF8.GetString(shallow).Trim() != "false")
        {
            problem = "this clone is shallow. Run 'git fetch --unshallow', or set 'fetch-depth: 0' in a workflow";
            return null;
        }

        // A merge is compared with each of its parents, because it can contain changes of its own.
        if (Git(root, out problem, "log", "-m", "--no-ext-diff", "--no-textconv", "--no-renames", "--no-color", "--text",
                "--diff-filter=d", $"--format={CommitMark}%H", "--name-only", "-z", $"-G{Signed}", "HEAD", "--", ":(top)*.cs") is not { } log)
        {
            return null;
        }

        var history = new SignatureHistory();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string commit = string.Empty;
        foreach (string part in Encoding.UTF8.GetString(log).Split('\0').Select(static part => part.TrimStart('\n')))
        {
            if (part.Length == 0)
                continue;

            if (part.StartsWith(CommitMark, StringComparison.Ordinal) && !part.EndsWith(".cs", StringComparison.Ordinal))
            {
                commit = part[CommitMark.Length..];
                continue;
            }

            string version = $"{commit}:{part}";
            if (!seen.Add(version))
                continue;

            if (Git(root, out problem, "cat-file", "blob", version) is not { } bytes)
                return null;

            if (AssuranceSourceText.TryDecode(bytes, out AssuranceSourceText? source, out _))
                history.Add(AssuranceCommand.WithHairsMarkers(source!.Text, parseOptions), part, scanner);
        }

        return history;
    }

    private void Add(string text, string path, CSharpAssuranceFileScanner scanner)
    {
        foreach (AssuranceCandidate candidate in AssuranceCandidates.Classify(new AssuranceLines(text), scanner.ScanFile(text, path)))
        {
            if (candidate.Annotation is not { Reviewer: { } reviewer } annotation || SignedValue(annotation) is not { } signed)
                continue;

            // A whole signature says which version it is for, even if somebody has shortened it since.
            string? version = AssuranceVocabulary.IsWellFormedFingerprint(signed) ? signed
                : AssuranceVocabulary.IsShortFormOf(signed, candidate.Unit.Fingerprint) ? candidate.Unit.Fingerprint
                : null;
            if (version is null)
                continue;

            (string, string) key = (reviewer, version[..AssuranceVocabulary.ShortFingerprintWidth]);
            if (!_versions.TryGetValue(key, out HashSet<string>? versions))
                _versions[key] = versions = new HashSet<string>(StringComparer.Ordinal);

            versions.Add(version);
        }
    }

    private static byte[]? Git(string directory, out string? problem, params string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        // The settings of a user must not change what the output says.
        string[] settings = ["log.diffMerges=separate", "log.showSignature=false", "diff.relative=false"];
        foreach (string argument in (string[])["--no-replace-objects", .. settings.SelectMany(static setting => new[] { "-c", setting }), .. arguments])
            start.ArgumentList.Add(argument);

        try
        {
            using Process process = Process.Start(start)!;
            Task<string> messages = process.StandardError.ReadToEndAsync();
            using var content = new MemoryStream();
            process.StandardOutput.BaseStream.CopyTo(content);
            process.WaitForExit();
            problem = process.ExitCode == 0 ? null : $"Git says: {messages.Result.Trim().Split('\n')[0].Trim()}";
            return process.ExitCode == 0 ? content.ToArray() : null;
        }
        catch (Win32Exception exception)
        {
            problem = $"Git cannot be started: {exception.Message}";
            return null;
        }
    }
}
