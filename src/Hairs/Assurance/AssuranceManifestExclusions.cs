// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Hairs.Assurance;

/// <summary>A file that the configuration leaves out of the review, with a hash of its content.</summary>
public sealed record AssuranceManifestExclusion(string File, string Content);

/// <summary>
/// The <c>excluded</c> array of the manifest. No rule reads an excluded file, so a change to one would go
/// unnoticed. Its hash moves with it, which shows in a diff and fails the check until the manifest is
/// regenerated. A manifest without excluded files has no such array.
/// </summary>
internal static class AssuranceManifestExclusions
{
    internal const string Property = "excluded";

    /// <summary>What the manifest records: the excluded files whose content is known, ordered by path.</summary>
    internal static IReadOnlyList<AssuranceManifestExclusion> Of(IEnumerable<AssuranceExcludedSource> excluded) =>
        [.. excluded.Where(static file => file.Content is not null)
            .Select(static file => new AssuranceManifestExclusion(file.RelativePath, file.Content!))
            .OrderBy(static file => file.File, StringComparer.Ordinal)];

    /// <summary>The array as it follows the others, or nothing.</summary>
    internal static string Render(IReadOnlyList<AssuranceManifestExclusion> excluded)
    {
        if (excluded.Count == 0)
            return string.Empty;

        var json = new StringBuilder(",\n  \"").Append(Property).Append("\": [\n");
        for (int index = 0; index < excluded.Count; index++)
        {
            json.Append("    { \"file\": \"").Append(AssuranceManifest.Escape(excluded[index].File)).Append("\", \"content\": \"")
                .Append(AssuranceManifest.Escape(excluded[index].Content)).Append("\" }")
                .Append(index == excluded.Count - 1 ? "\n" : ",\n");
        }

        return json.Append("  ]").ToString();
    }

    /// <summary>Every disagreement between the array and the excluded files, each with the file it is about, if it exists.</summary>
    internal static IEnumerable<(string? File, string Message)> Violations(
        string manifestPath, IReadOnlyList<AssuranceManifestExclusion> excluded, string manifestText)
    {
        var recorded = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string file, string content) in Read(manifestText))
        {
            if (file.Length == 0)
                yield return (null, $"{manifestPath} carries an '{Property}' entry that names no file");
            else if (!recorded.TryAdd(file, content))
                yield return (null, $"{manifestPath} carries more than one '{Property}' entry for {file}");
        }

        foreach ((string file, string content) in excluded)
        {
            if (!recorded.Remove(file, out string? known))
            {
                yield return (file, $"{file} is excluded from the review, and {manifestPath} does not record its content, " +
                    "so nothing would notice a change to it.");
            }
            else if (!string.Equals(known, content, StringComparison.Ordinal))
            {
                yield return (file, $"{file} is excluded from the review, and its content differs from what {manifestPath} records. " +
                    "Look at the change, because no other rule covers this file.");
            }
        }

        foreach (string file in recorded.Keys.Order(StringComparer.Ordinal))
            yield return (null, $"{manifestPath} records the content of {file}, which is not an excluded file.");
    }

    private static List<AssuranceManifestExclusion> Read(string manifestText)
    {
        using JsonDocument document = JsonDocument.Parse(manifestText);
        return document.RootElement.TryGetProperty(Property, out JsonElement array) && array.ValueKind == JsonValueKind.Array
            ? [.. array.EnumerateArray().Select(static entry => new AssuranceManifestExclusion(Text(entry, "file"), Text(entry, "content")))]
            : [];
    }

    private static string Text(JsonElement entry, string name) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(name, out JsonElement value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;
}
