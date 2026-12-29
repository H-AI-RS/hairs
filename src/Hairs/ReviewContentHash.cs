// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0
//
// HAIRS Code Assurance
// --------------------
// Relevant units:   11
// Annotated:        0/11
// Exempt:           0
// Human-reviewed:   0/11
// IP risk:          not assessed
// Security risk:    not assessed
// Criteria:         0/0
// Resource impact:  not assessed
// Unverified:       11
//
// GENERATED - DO NOT EDIT MANUALLY

using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Unicode;

namespace Hairs;

/// <summary>
/// Normalization and hashing for review content verification.
/// UTF-8 text is hashed with line endings normalized to LF and one leading BOM stripped.
/// Everything else is hashed byte for byte. The prefix of a hash says which was used.
/// </summary>
public static class ReviewContentHash
{
    /// <summary>Prefix of a hash over normalized UTF-8 text.</summary>
    public const string Algorithm = "sha256-nlf";

    /// <summary>Prefix of a hash over the raw bytes of content that is not valid UTF-8.</summary>
    public const string RawAlgorithm = "sha256-raw";

    private const char ByteOrderMark = (char)0xFEFF;

    /// <summary>Hashes text. For a file, pass its bytes instead, since decoding can lose content.</summary>
    public static string Compute(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Hash(Algorithm, Encoding.UTF8.GetBytes(Normalize(text)));
    }

    /// <summary>
    /// Hashes a file's bytes: as normalized text when they are valid UTF-8, and exactly as they
    /// are when they are not. Decoding the latter would turn every invalid byte into the same
    /// U+FFFD, so different files would share a hash.
    /// </summary>
    public static string Compute(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (!Utf8.IsValid(content))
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
    /// bytes that are not valid UTF-8, even if it was computed from text decoded out of them.
    /// </summary>
    public static bool Matches(string? recorded, byte[] content) =>
        IsKnownAlgorithm(recorded) && string.Equals(recorded, Compute(content), StringComparison.OrdinalIgnoreCase);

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

    private static string Hash(string algorithm, byte[] bytes) =>
        string.Concat(algorithm, ":", Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
}
