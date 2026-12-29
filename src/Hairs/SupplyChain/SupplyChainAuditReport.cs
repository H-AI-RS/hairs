// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0
//
// HAIRS Code Assurance
// --------------------
// Relevant units:   13
// Annotated:        0/13
// Exempt:           1
// Human-reviewed:   0/13
// IP risk:          not assessed
// Security risk:    not assessed
// Criteria:         0/0
// Resource impact:  not assessed
// Unverified:       13
//
// GENERATED - DO NOT EDIT MANUALLY

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Hairs.SupplyChain;

/// <summary>
/// Summary and detailed inventory of a repository's supply chain integrity audit.
/// </summary>
public sealed record SupplyChainAuditReport
{
    public required IReadOnlyList<SupplyChainAsset> Assets { get; init; }

    public int TotalAssets => Assets.Count;

    public int VerifiedCount => Assets.Count(a => a.IsVerified);

    public int StaleCount => Assets.Count(a => a.IsStale);

    /// <summary>Assets without a finished review, including those still in review.</summary>
    public int UnreviewedCount => Assets.Count(a => a.Status is ReviewStatus.Unreviewed or ReviewStatus.InReview && !a.IsUnreadable);

    public int FlaggedCount => Assets.Count(a => a.Status is ReviewStatus.Question or ReviewStatus.NeedsChange && !a.IsUnreadable);

    /// <summary>Assets whose content could not be read. They are in no other count but the total.</summary>
    public int UnreadableCount => Assets.Count(a => a.IsUnreadable);

    public double CoveragePercent => TotalAssets == 0 ? 100.0 : Math.Round(VerifiedCount * 100.0 / TotalAssets, 2);

    /// <summary>
    /// Whether every asset is verified. It asks for that instead of the absence of known problems,
    /// so that a state nobody thought of fails the gate.
    /// </summary>
    public bool IsCompliant => VerifiedCount == TotalAssets;

    public IReadOnlyDictionary<SupplyChainAssetType, int> BreakdownByType =>
        Assets.GroupBy(a => a.AssetType).ToDictionary(g => g.Key, g => g.Count());

    public string ToMarkdown()
    {
        var sb = new StringBuilder();
        sb.AppendLine("## Supply Chain Integrity Audit");
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"**{CoveragePercent.ToString("0.0", CultureInfo.InvariantCulture)} %** of {TotalAssets} supply chain assets are verified against their current content.");
        sb.AppendLine();
        sb.AppendLine("| Status | Assets | Share |");
        sb.AppendLine("| --- | ---: | ---: |");
        sb.AppendLine(CultureInfo.InvariantCulture, $"| Verified & Fresh | {VerifiedCount} | {FormatPercent(VerifiedCount)} |");
        sb.AppendLine(CultureInfo.InvariantCulture, $"| Stale (Modified since review) | {StaleCount} | {FormatPercent(StaleCount)} |");
        sb.AppendLine(CultureInfo.InvariantCulture, $"| Flagged / Needs Change | {FlaggedCount} | {FormatPercent(FlaggedCount)} |");
        sb.AppendLine(CultureInfo.InvariantCulture, $"| Unreviewed | {UnreviewedCount} | {FormatPercent(UnreviewedCount)} |");
        sb.AppendLine(CultureInfo.InvariantCulture, $"| Unreadable | {UnreadableCount} | {FormatPercent(UnreadableCount)} |");
        sb.AppendLine();
        sb.AppendLine("### Assets Inventory");
        sb.AppendLine();
        sb.AppendLine("| Type | Path | Reviewer | Status | Fresh? |");
        sb.AppendLine("| --- | --- | --- | --- | --- |");

        foreach (SupplyChainAsset asset in Assets.OrderBy(a => a.AssetType).ThenBy(a => a.Path, StringComparer.Ordinal))
        {
            string fresh = asset.IsUnreadable ? "**UNREADABLE**" : asset.IsFresh ? "Yes" : "**STALE**";
            string reviewer = string.IsNullOrWhiteSpace(asset.Reviewer) ? "-" : asset.Reviewer;
            sb.AppendLine(CultureInfo.InvariantCulture, $"| {asset.AssetType} | `{asset.Path}` | {reviewer} | {asset.Status} | {fresh} |");
        }

        return sb.ToString();
    }

    public string ToJson()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("totalAssets", TotalAssets);
            writer.WriteNumber("verified", VerifiedCount);
            writer.WriteNumber("stale", StaleCount);
            writer.WriteNumber("flagged", FlaggedCount);
            writer.WriteNumber("unreviewed", UnreviewedCount);
            writer.WriteNumber("unreadable", UnreadableCount);
            writer.WriteNumber("coveragePercent", CoveragePercent);
            writer.WriteBoolean("isCompliant", IsCompliant);

            writer.WriteStartArray("assets");
            foreach (SupplyChainAsset a in Assets)
            {
                writer.WriteStartObject();
                writer.WriteString("path", a.Path);
                writer.WriteString("type", a.AssetType.ToString());
                writer.WriteString("description", a.Description);
                writer.WriteString("status", a.Status.ToString());
                writer.WriteBoolean("isFresh", a.IsFresh);
                writer.WriteString("reviewer", a.Reviewer);
                if (a.ReviewedAt.HasValue)
                    writer.WriteString("reviewedAt", a.ReviewedAt.Value.ToString("O", CultureInfo.InvariantCulture));
                if (a.ContentHash is not null)
                    writer.WriteString("contentHash", a.ContentHash);
                if (a.ReadFailure is not null)
                    writer.WriteString("readFailure", a.ReadFailure.Kind.ToString());
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private string FormatPercent(int count) =>
        TotalAssets == 0 ? "0.0 %" : (count * 100.0 / TotalAssets).ToString("0.0", CultureInfo.InvariantCulture) + " %";
}
