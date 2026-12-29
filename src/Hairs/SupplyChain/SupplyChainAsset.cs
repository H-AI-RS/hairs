// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0
//
// HAIRS Code Assurance
// --------------------
// Relevant units:   5
// Annotated:        0/5
// Exempt:           0
// Human-reviewed:   0/5
// IP risk:          not assessed
// Security risk:    not assessed
// Criteria:         0/0
// Resource impact:  not assessed
// Unverified:       5
//
// GENERATED - DO NOT EDIT MANUALLY

using System;
using Hairs.Storage;

namespace Hairs.SupplyChain;

/// <summary>
/// Represents a supply-chain critical asset and its current review integrity state.
/// </summary>
public sealed record SupplyChainAsset(
    string Path,
    SupplyChainAssetType AssetType,
    string Description,
    ReviewStatus Status,
    bool IsFresh,
    string Reviewer = "",
    DateTimeOffset? ReviewedAt = null,
    string? ContentHash = null,
    StorageFailure? ReadFailure = null)
{
    /// <summary>
    /// The content could not be read. That outranks the recorded status, because no review can
    /// be confirmed or found stale against content nobody has seen.
    /// </summary>
    public bool IsUnreadable => ReadFailure is not null;

    public bool IsVerified => Status is ReviewStatus.Reviewed && IsFresh && !IsUnreadable;

    public bool IsStale => Status is ReviewStatus.Reviewed && !IsFresh && !IsUnreadable;

    public bool NeedsReview => IsUnreadable || Status is ReviewStatus.Unreviewed || IsStale || Status is ReviewStatus.NeedsChange or ReviewStatus.Question;
}
