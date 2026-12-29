// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0
//
// HAIRS Code Assurance
// --------------------
// Relevant units:   8
// Annotated:        0/8
// Exempt:           0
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
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Hairs.Storage;

namespace Hairs.Cli;

/// <summary>
/// Evaluates every source file in a repository against its review record.
/// </summary>
public static class ReviewReport
{
    /// <summary>Evaluates <paramref name="files"/> against the records under <paramref name="root"/>.</summary>
    public static async ValueTask<IReadOnlyList<ReviewedFile>> EvaluateAsync(
        string root,
        IReadOnlyList<string> files,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(files);

        var storage = new FileSystemHairsStorage(root);
        var store = new ReviewStore(storage);
        ReviewStore.ReviewRecordSet all =
            await store.ReadAllAsync(cancellationToken).ConfigureAwait(false);

        foreach (StorageFailure failure in all.Unreadable)
            Console.Error.WriteLine($"::warning::{failure.Message}");

        IReadOnlyDictionary<string, FileReview> records = all.Reviews;

        var byIdentity = new Dictionary<string, FileReview>(StringComparer.OrdinalIgnoreCase);
        foreach ((string path, FileReview record) in records)
            byIdentity.TryAdd(SourceInventory.IdentityOf(path), record);

        var evaluated = new List<ReviewedFile>(files.Count);
        foreach (string file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!records.TryGetValue(file, out FileReview? review) &&
                !byIdentity.TryGetValue(SourceInventory.IdentityOf(file), out review))
            {
                evaluated.Add(new ReviewedFile(file, ReviewCoverage.ComponentOf(file), ReviewState.None));
                continue;
            }

            StorageResult<byte[]> read = await storage
                .ReadBytesAsync(file, cancellationToken).ConfigureAwait(false);

            ReviewState state = ReviewStateEvaluator.Evaluate(review, read);

            evaluated.Add(new ReviewedFile(
                file, ReviewCoverage.ComponentOf(file), state, review.Reviewer, review.ReviewedAt, read.Failure));
        }

        return evaluated;
    }

    /// <summary>
    /// Renders the report as Markdown, for a job summary or a pull-request comment.
    /// </summary>
    public static string ToMarkdown(IReadOnlyList<ReviewedFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        ReviewCoverageTotals overall = ReviewCoverage.Overall(files);
        var text = new StringBuilder();

        text.AppendLine("## Human review coverage");
        text.AppendLine();
        text.AppendLine(Invariant($"**{overall.FormatPercent(overall.VerifiedPercent)}** of {overall.Total} source files are human reviewed against their current content."));
        text.AppendLine();
        text.AppendLine("| | Files | Share |");
        text.AppendLine("| --- | ---: | ---: |");
        text.AppendLine(Invariant($"| Human reviewed | {overall.Verified} | {overall.FormatPercent(overall.VerifiedPercent)} |"));
        text.AppendLine(Invariant($"| Modified since review | {overall.StaleApprovals} | {overall.FormatPercent(overall.StalePercent)} |"));
        text.AppendLine(Invariant($"| Question or needs change | {overall.Flagged} | {overall.FormatPercent(overall.FlaggedPercent)} |"));
        text.AppendLine(Invariant($"| Needs review | {overall.Unreviewed} | {overall.FormatPercent(overall.UnreviewedPercent)} |"));
        text.AppendLine();

        if (overall.OpenNotes > 0)
        {
            text.AppendLine(Invariant($"{overall.OpenNotes} review notes are still open."));
            text.AppendLine();
        }

        text.AppendLine("### By component");
        text.AppendLine();
        text.AppendLine("| Component | Reviewed | Stale | Needs review | Total | Coverage |");
        text.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: |");

        foreach (ReviewCoverageTotals component in ReviewCoverage.ByComponent(files))
        {
            text.AppendLine(Invariant(
                $"| {component.Name} | {component.Verified} | {component.StaleApprovals} | {component.Unreviewed} | {component.Total} | {component.FormatPercent(component.VerifiedPercent)} |"));
        }

        text.AppendLine();
        text.AppendLine(
            "Stale approvals are counted separately and are **not** included in the coverage " +
            "percentage: a review of content that has since changed has not been confirmed by anyone.");

        return text.ToString();
    }

    /// <summary>
    /// Renders the report as JSON.
    /// </summary>
    public static string ToJson(IReadOnlyList<ReviewedFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        ReviewCoverageTotals overall = ReviewCoverage.Overall(files);
        var buffer = new MemoryStream();
        using (var writer = new System.Text.Json.Utf8JsonWriter(
            buffer, new System.Text.Json.JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            WriteTotals(writer, "overall", overall);

            writer.WriteStartArray("components");
            foreach (ReviewCoverageTotals component in ReviewCoverage.ByComponent(files))
            {
                writer.WriteStartObject();
                WriteTotalsBody(writer, component);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray()) + "\n";
    }

    /// <summary>
    /// The files a run should complain about: an approval that the content does not
    /// confirm, and a file somebody said needs a change.
    /// </summary>
    public static IReadOnlyList<ReviewedFile> Regressions(IReadOnlyList<ReviewedFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        var found = new List<ReviewedFile>();
        foreach (ReviewedFile file in files)
        {
            bool isUnconfirmed = file.State.Status == ReviewStatus.Reviewed && !file.State.IsVerified;
            if (isUnconfirmed || file.State.Status == ReviewStatus.NeedsChange)
                found.Add(file);
        }

        return found;
    }

    private static void WriteTotals(
        System.Text.Json.Utf8JsonWriter writer, string name, ReviewCoverageTotals totals)
    {
        writer.WriteStartObject(name);
        WriteTotalsBody(writer, totals);
        writer.WriteEndObject();
    }

    private static void WriteTotalsBody(
        System.Text.Json.Utf8JsonWriter writer, ReviewCoverageTotals totals)
    {
        writer.WriteString("name", totals.Name);
        writer.WriteNumber("total", totals.Total);
        writer.WriteNumber("verified", totals.Verified);
        writer.WriteNumber("staleApprovals", totals.StaleApprovals);
        writer.WriteNumber("flagged", totals.Flagged);
        writer.WriteNumber("unreviewed", totals.Unreviewed);
        writer.WriteNumber("openNotes", totals.OpenNotes);
        writer.WriteNumber("verifiedPercent", Math.Round(totals.VerifiedPercent, 2));
    }

    private static string Invariant(FormattableString text) =>
        text.ToString(CultureInfo.InvariantCulture);
}
