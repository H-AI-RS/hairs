// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0
//
// HAIRS Code Assurance
// --------------------
// Relevant units:   8
// Annotated:        0/8
// Exempt:           2
// Human-reviewed:   0/8
// IP risk:          not assessed
// Security risk:    not assessed
// Criteria:         0/0
// Resource impact:  not assessed
// Unverified:       8
//
// GENERATED - DO NOT EDIT MANUALLY

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Hairs.Storage;

/// <summary>
/// Asynchronous, capability-based access to granted storage roots.
/// </summary>
public interface IHairsStorage
{
    StorageCapabilities Capabilities { get; }

    IReadOnlyList<string> GrantedRoots { get; }

    /// <summary>
    /// Reads a file as UTF-8 text. Bytes that are not valid UTF-8 come back as U+FFFD, so the
    /// text does not identify the file: hash <see cref="ReadBytesAsync"/> instead.
    /// </summary>
    ValueTask<StorageResult<StorageTextContent>> ReadTextAsync(
        string relativePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads a file's bytes exactly as stored, which is what a review is bound to. This default
    /// lets a storage that only reads text keep serving UTF-8 files. It fails for any other
    /// encoding, and when the text holds U+FFFD, because the bytes behind it are then unknown.
    /// </summary>
    async ValueTask<StorageResult<byte[]>> ReadBytesAsync(
        string relativePath, CancellationToken cancellationToken = default)
    {
        StorageResult<StorageTextContent> read = await ReadTextAsync(relativePath, cancellationToken)
            .ConfigureAwait(false);

        if (!read.Succeeded || read.Value is not { } content)
            return new StorageResult<byte[]>(false, null, read.Failure);

        bool isUtf8 = content.Encoding.WebName.Equals("utf-8", StringComparison.OrdinalIgnoreCase);
        return isUtf8 && !content.Text.Contains('\uFFFD')
            ? StorageResult<byte[]>.Ok(Encoding.UTF8.GetBytes(content.Text))
            : StorageResult<byte[]>.Fail(
                StorageFailureKind.Unsupported,
                $"'{relativePath}' may not be valid UTF-8, and this storage cannot return its bytes.");
    }

    ValueTask<StorageResult<string>> WriteTextAsync(
        string relativePath,
        string text,
        TextEncodingInfo encoding,
        string? expectedRevision,
        CancellationToken cancellationToken = default);

    ValueTask<StorageResult<IReadOnlyList<StorageEntry>>> ListAsync(
        string relativeDirectory, CancellationToken cancellationToken = default);

    ValueTask<StorageResult<StorageEntry>> StatAsync(
        string relativePath, CancellationToken cancellationToken = default);

    ValueTask<StorageResult<bool>> DeleteAsync(
        string relativePath, CancellationToken cancellationToken = default);

    ValueTask<StorageResult<StorageEntry>> RenameAsync(
        string fromRelativePath, string toRelativePath, CancellationToken cancellationToken = default);
}
