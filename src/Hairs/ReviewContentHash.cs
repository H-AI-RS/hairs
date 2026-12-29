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

    /// <summary>Hashes text. For a file, pass its bytes instead, since decoding can lose content.</summary>
    public static string Compute(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Hash(Algorithm, Encoding.UTF8.GetBytes(Normalize(text)));
    }

    /// <summary>
    /// Hashes a file's bytes: as normalized text when they are valid UTF-8 and normalizing hides
    /// nothing, and exactly as they are otherwise. Decoding invalid UTF-8 would turn every invalid
    /// byte into the same U+FFFD, so different files would share a hash. Pass the file's
    /// <paramref name="path"/>, because its name can be what shows that it is a shell script.
    /// </summary>
    public static string Compute(byte[] content, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (!Utf8.IsValid(content) || NormalizingCouldHideAChange(content, path))
            return Hash(RawAlgorithm, content);

        int start = content.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
        return Compute(Encoding.UTF8.GetString(content, start, content.Length - start));
    }

    public static bool Matches(string? recorded, string text)
    {
        if (string.IsNullOrEmpty(recorded) || !IsKnownAlgorithm(recorded))
            return false;

        return string.Equals(recorded, Compute(text), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether a recorded hash still identifies a file's bytes. A normalized hash never matches
    /// bytes that <see cref="Compute(byte[], string?)"/> hashes as they are, even if it was
    /// computed from text decoded out of them.
    /// </summary>
    public static bool Matches(string? recorded, byte[] content, string? path = null) =>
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
    /// Whether the text has a carriage return or BOM that can change what the file does and that
    /// no checkout puts there. The most a checkout does is turn every LF into CRLF.
    /// </summary>
    private static bool NormalizingCouldHideAChange(ReadOnlySpan<byte> content, string? path)
    {
        int windowsLineEndings = content.Count("\r\n"u8);

        // Alone, a carriage return ends no line for a shell, Git, make or Perl. Behind a comment
        // it turns the next line into part of that comment.
        if (content.Count((byte)'\r') > windowsLineEndings)
            return true;

        bool hasByteOrderMark = content.StartsWith(Encoding.UTF8.Preamble);
        ReadOnlySpan<byte> text = hasByteOrderMark ? content[Encoding.UTF8.Preamble.Length..] : content;
        bool isShellScript = text.StartsWith("#!"u8) ||
                             path?.EndsWith(".sh", StringComparison.OrdinalIgnoreCase) == true;

        // A shell reads a BOM, or the carriage return of a CRLF, as part of the command there. One
        // CRLF line in an LF script can disable "set -e" and leave everything else working.
        return isShellScript &&
               (hasByteOrderMark || (windowsLineEndings > 0 && windowsLineEndings < content.Count((byte)'\n')));
    }

    private static string Hash(string algorithm, byte[] bytes) =>
        string.Concat(algorithm, ":", Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
}
