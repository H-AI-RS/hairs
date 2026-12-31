// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Unicode;
using System.Threading;
using System.Threading.Tasks;
using Hairs.Assurance;
using Hairs.Storage;

namespace Hairs.SupplyChain;

/// <summary>
/// The files that a component's deterministic verification trusts: its policy, the reference catalogs the
/// policy names, and the sources those catalogs pin. Whoever changes one of them changes what the code is
/// compared with.
/// </summary>
internal static class VerificationInputs
{
    private static readonly string[] Configurations = [AssuranceComponentConfig.FileName, "assurance.config.json"];

    private static readonly JsonDocumentOptions Lenient = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>Whether a file can name a verification policy.</summary>
    internal static bool IsConfiguration(string path) =>
        Configurations.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The inputs that the configuration at <paramref name="configuration"/> leads to, each with what it is.
    /// A file that cannot be followed ends its branch here, because <c>assurance check</c> reports why.
    /// </summary>
    internal static async ValueTask<IReadOnlyList<(string Path, string Description)>> FindAsync(
        IHairsStorage storage, string configuration, CancellationToken cancellationToken)
    {
        var found = new List<(string Path, string Description)>();
        string component = configuration[..(configuration.LastIndexOf('/') + 1)];
        if (Follow(PolicyOf(await ReadAsync(configuration).ConfigureAwait(false)), "Deterministic verification policy") is not { } policyPath)
            return found;

        using JsonDocument? policy = Parse(await ReadAsync(policyPath).ConfigureAwait(false));
        foreach (string? named in Items(policy?.RootElement, "references").Select(reference => Text(reference, "file"))
            .Append(Text(policy?.RootElement, "referenceFile")))
        {
            if (Follow(named, "Reference catalog of a verification policy") is not { } catalogPath)
                continue;

            const string pinned = "Pinned source of a reference catalog";
            using JsonDocument? catalog = Parse(await ReadAsync(catalogPath).ConfigureAwait(false));
            Follow(Text(Property(catalog?.RootElement, "metadata"), "file"), pinned);
            foreach (JsonElement? pins in Items(catalog?.RootElement, "entries").Select(entry => Property(entry, "win32")))
            {
                foreach (string source in new[] { "metadata", "documentation" })
                    Follow(Text(Property(pins, source), "file"), pinned);
            }
        }

        return found;

        // The check reads nothing outside the component, so nothing outside it is an input.
        string? Follow(string? relative, string description)
        {
            if (string.IsNullOrWhiteSpace(relative) || relative.Any(char.IsControl) || relative.Contains('\\') || relative.Contains(':') ||
                relative.Split('/').Any(static part => part is "" or "." or ".."))
                return null;

            string path = component + relative;
            if (found.All(input => input.Path != path))
                found.Add((path, description));
            return path;
        }

        async ValueTask<byte[]?> ReadAsync(string path)
        {
            StorageResult<byte[]> read = await storage.ReadBytesAsync(path, cancellationToken).ConfigureAwait(false);
            return read.Succeeded ? read.Value : null;
        }
    }

    private static string? PolicyOf(byte[]? configuration)
    {
        try
        {
            return configuration is null ? null : AssuranceComponentConfig.Read(configuration).VerificationPolicy;
        }
        catch (Exception exception) when (exception is AssuranceConfigException or InvalidOperationException)
        {
            // The check does not start with such a configuration.
            return null;
        }
    }

    // The check reads a policy and a catalog only as UTF-8, and says so if it cannot.
    private static JsonDocument? Parse(byte[]? bytes)
    {
        if (bytes is null || !Utf8.IsValid(bytes))
            return null;

        try
        {
            int start = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
            return JsonDocument.Parse(bytes.AsMemory(start), Lenient);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonElement? Property(JsonElement? element, string name) =>
        element is { ValueKind: JsonValueKind.Object } value && value.TryGetProperty(name, out JsonElement property) ? property : null;

    private static string? Text(JsonElement? element, string name)
    {
        try
        {
            return Property(element, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
        }
        catch (InvalidOperationException)
        {
            // Half of a surrogate pair is valid JSON, but no text.
            return null;
        }
    }

    private static IEnumerable<JsonElement> Items(JsonElement? element, string name) =>
        Property(element, name) is { ValueKind: JsonValueKind.Array } value ? value.EnumerateArray() : [];
}
