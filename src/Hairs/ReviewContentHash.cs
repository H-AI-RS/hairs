// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0
//
// HAIRS Code Assurance
// --------------------
// Relevant units:   12
// Annotated:        0/12
// Exempt:           0
// Human-reviewed:   0/12
// IP risk:          not assessed
// Security risk:    not assessed
// Criteria:         0/0
// Resource impact:  not assessed
// Unverified:       12
//
// GENERATED - DO NOT EDIT MANUALLY

using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Unicode;

namespace Hairs;

/// <summary>
/// Normalization and hashing for review content verification.
/// UTF-8 text is hashed with line endings normalized to LF and one leading BOM stripped, so
/// that Windows and Linux checkouts agree. Everything else is hashed byte for byte, and so is
/// text in which normalizing could hide a change. The prefix of a hash says which was used.
/// </summary>
public static class ReviewContentHash
{
    /// <summary>Prefix of a hash over normalized UTF-8 text.</summary>
    public const string Algorithm = "sha256-nlf";

    /// <summary>Prefix of a hash over raw bytes.</summary>
    public const string RawAlgorithm = "sha256-raw";

    private const char ByteOrderMark = (char)0xFEFF;

    private static readonly string[] Shells = ["sh", "ash", "bash", "csh", "dash", "ksh", "mksh", "tcsh", "zsh"];

    /// <summary>
    /// Hashes a file's bytes: as normalized text when they are valid UTF-8 and normalizing hides
    /// nothing, and exactly as they are otherwise. Decoding invalid UTF-8 would turn every invalid
    /// byte into the same U+FFFD, so different files would share a hash. The file's
    /// <paramref name="path"/> can be what shows that it is a shell script.
    /// </summary>
    public static string Compute(byte[] content, string path)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(path);

        if (!Utf8.IsValid(content) || NormalizingCouldHideAChange(content, path))
            return Hash(RawAlgorithm, content);

        int start = content.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
        string text = Encoding.UTF8.GetString(content, start, content.Length - start);
        return Hash(Algorithm, Encoding.UTF8.GetBytes(Normalize(text)));
    }

    /// <summary>
    /// Whether a recorded hash still identifies a file's bytes. A normalized hash never matches
    /// bytes that <see cref="Compute"/> hashes as they are, even if it was computed from text
    /// decoded out of them.
    /// </summary>
    public static bool Matches(string? recorded, byte[] content, string path) =>
        IsKnownAlgorithm(recorded) && string.Equals(recorded, Compute(content, path), StringComparison.OrdinalIgnoreCase);

    public static bool IsKnownAlgorithm(string? recorded) =>
        recorded is not null &&
        (recorded.StartsWith(Algorithm + ":", StringComparison.Ordinal) ||
         recorded.StartsWith(RawAlgorithm + ":", StringComparison.Ordinal));

    public static string Normalize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.Length > 0 && text[0] == ByteOrderMark)
            text = text[1..];

        if (text.IndexOf('\r') < 0)
            return text;

        var builder = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c != '\r')
            {
                builder.Append(c);
                continue;
            }

            builder.Append('\n');
            if (i + 1 < text.Length && text[i + 1] == '\n')
                i++;
        }

        return builder.ToString();
    }

    /// <summary>
    /// Whether the text has a carriage return or BOM that can change what the file does.
    /// </summary>
    private static bool NormalizingCouldHideAChange(ReadOnlySpan<byte> content, string path)
    {
        int carriageReturns = content.Count((byte)'\r');
        int lineFeeds = content.Count((byte)'\n');
        int pairs = content.Count("\r\n"u8);

        // The most a checkout does is turn every LF into CRLF. Any other carriage return is an
        // edit. Behind a comment, one without a line feed makes the next line part of that comment.
        if (carriageReturns > pairs || (pairs > 0 && lineFeeds > pairs))
            return true;

        // A shell reads a BOM or carriage return as part of the command there, so that even
        // converting a whole script can disable its "set -e" and leave everything else working.
        return (carriageReturns > 0 || content.StartsWith(Encoding.UTF8.Preamble)) && IsShellScript(content, path);
    }

    /// <summary>Whether a Unix shell runs the file, going by its extension or its "#!" line.</summary>
    private static bool IsShellScript(ReadOnlySpan<byte> content, string path)
    {
        if (Shells.Contains(Path.GetExtension(path).TrimStart('.'), StringComparer.OrdinalIgnoreCase))
            return true;

        int end = content.IndexOfAny((byte)'\r', (byte)'\n');
        string firstLine = Encoding.UTF8.GetString(end < 0 ? content : content[..end]).TrimStart(ByteOrderMark);
        return firstLine.StartsWith("#!", StringComparison.Ordinal) &&
               firstLine.Split('/', ' ', '\t').Intersect(Shells).Any();
    }

    private static string Hash(string algorithm, byte[] bytes) =>
        string.Concat(algorithm, ":", Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
}
