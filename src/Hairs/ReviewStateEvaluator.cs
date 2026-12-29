// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0
//
// HAIRS Code Assurance
// --------------------
// Relevant units:   6
// Annotated:        0/6
// Exempt:           0
// Human-reviewed:   0/6
// IP risk:          not assessed
// Security risk:    not assessed
// Criteria:         0/0
// Resource impact:  not assessed
// Unverified:       6
//
// GENERATED - DO NOT EDIT MANUALLY

using System.Text;
using Hairs.Storage;

namespace Hairs;

/// <summary>
/// Evaluates a review record against current disk content to compute review state.
/// </summary>
public static class ReviewStateEvaluator
{
    /// <summary>Evaluates a review against text held in memory, such as an editor buffer.</summary>
    public static ReviewState Evaluate(FileReview? review, string? content) =>
        StateOf(review, content is null ? null : Matches(review, Encoding.UTF8.GetBytes(content)));

    /// <summary>
    /// Evaluates a review against a file as read from storage. The freshness of a file that
    /// could not be read is unknown.
    /// </summary>
    public static ReviewState Evaluate(FileReview? review, StorageResult<byte[]> read) =>
        StateOf(review, read.Succeeded && read.Value is not null ? Matches(review, read.Value) : null);

    private static bool Matches(FileReview? review, byte[] content) =>
        review is not null && ReviewContentHash.Matches(review.ReviewedContentHash, content, review.Path);

    private static ReviewState StateOf(FileReview? review, bool? matches)
    {
        if (review is null || review.Status == ReviewStatus.Unreviewed)
        {
            int pending = review?.OpenNoteCount ?? 0;
            return new ReviewState(ReviewStatus.Unreviewed, ReviewFreshness.NotReviewed, pending);
        }

        return new ReviewState(review.Status, FreshnessOf(review, matches), review.OpenNoteCount);
    }

    private static ReviewFreshness FreshnessOf(FileReview review, bool? matches)
    {
        if (matches is null)
            return ReviewFreshness.Unknown;

        if (!ReviewContentHash.IsKnownAlgorithm(review.ReviewedContentHash))
            return ReviewFreshness.Unknown;

        return matches.Value
            ? ReviewFreshness.Current
            : ReviewFreshness.Stale;
    }
}
