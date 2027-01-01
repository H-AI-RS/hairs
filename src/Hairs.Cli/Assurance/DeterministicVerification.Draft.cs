// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Hairs.Assurance;
using Hairs.Language.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Hairs.Cli.Assurance;

/// <summary>
/// Drafts the entries of a catalog for Windows metadata. A draft counts for nothing. A person has to go through it
/// and to pin it in the policy, as with a catalog that is written by hand.
/// </summary>
internal sealed partial class DeterministicVerification
{
    /// <summary>The package that contains the metadata of the Windows SDK. Microsoft derives it from the headers.</summary>
    private const string MetadataPackage = "Microsoft.Windows.SDK.Win32Metadata";

    /// <summary>A catalog with new entries, as it would be written.</summary>
    /// <param name="Kept">How many entries it had before.</param>
    /// <param name="Added">How many are new.</param>
    /// <param name="Comparison">What the new entries would give.</param>
    /// <param name="Choices">The declarations whose name stands for different things in Windows, with the places of those.</param>
    /// <param name="Unfit">The declarations whose name Windows has, although an entry would not make sense, and why.</param>
    /// <param name="Unknown">The declarations whose name Windows does not have.</param>
    /// <param name="Unrelated">How many declarations are left out because a person has decided so.</param>
    /// <param name="Before">The content that the file had, or null if it does not exist yet.</param>
    internal sealed record Draft(byte[] Content, int Kept, int Added, DeterministicVerification Comparison,
        IReadOnlyList<(Unreferenced Declaration, string Places)> Choices,
        IReadOnlyList<(Unreferenced Declaration, string Reason)> Unfit, IReadOnlyList<Unreferenced> Unknown, int Unrelated, byte[]? Before);

    /// <param name="path">The catalog, relative to the root. It is extended if it exists.</param>
    /// <param name="metadata">The file and the version of the metadata. Only a new catalog needs them.</param>
    /// <param name="policyPath">The policy of the component, if it has one. What its catalogs mention gets no other entry.</param>
    /// <param name="selects">Whether a source file is part of the draft.</param>
    internal static Draft DraftCatalog(string root, string path, (string? File, string? Version) metadata, string? policyPath,
        Func<string, bool> selects, AssurancePlan plan, ComponentSourceSet sources, IReadOnlyList<string>? symbols, Win32PInvoke.BuildSelection build)
    {
        const int few = 4;
        try
        {
            byte[]? before = File.Exists(CatalogPath(root, path)) ? ReadInput(root, path) : null;
            Catalog? existing = before is null ? null : Complete(Read<Catalog>(path, before));
            Win32PInvoke.Snapshot source = existing is null ? NewSource(root, path, metadata) : SourceOf(root, path, existing, metadata);
            Catalog[] catalogs = [.. existing is null ? [] : new[] { existing }, .. OtherCatalogs(root, policyPath, path)];
            var listed = Subjects(catalog => catalog.Entries);
            var unrelated = Subjects(catalog => catalog.Unrelated);
            int leftOut = 0;

            var added = new List<Entry>();
            var choices = new List<(Unreferenced, string)>();
            var unfit = new List<(Unreferenced, string)>();
            var unknown = new List<Unreferenced>();
            using var win32 = new Win32PInvoke(root);
            ProjectSet projects = ProjectsOf(root, plan, sources, build);
            foreach (var (file, declaration, unit, kind) in NamedDeclarations(plan, symbols))
            {
                var found = new Unreferenced(file.Source.RelativePath, file.Source.Assembly, unit.Name, kind, unit.DeclarationLine + 1);
                if (!selects(found.File) || listed.Contains((found.File, found.Assembly, found.Subject)))
                    continue;
                if (unrelated.Contains((found.File, found.Assembly, found.Subject)))
                {
                    leftOut++;
                    continue;
                }

                string? criterion = file.Before.FirstOrDefault(known => known.Name == unit.Name)?.Annotation?.Criterion;
                var (scope, place, problem) = Find(declaration, found.File, criterion, kind == "plain");
                if (place.Reference is { } reference)
                {
                    added.Add(new(found.File, found.Assembly, found.Subject, scope,
                        (reference.Member ?? reference.EntryPoint) is { } member ? $"{reference.MetadataType}.{member}" : reference.MetadataType, null, reference));
                }
                else if (place.Choices.Count != 0)
                {
                    choices.Add((found, string.Join(", ", place.Choices.Take(few)) +
                        (place.Choices.Count > few ? FormattableString.Invariant($" and {place.Choices.Count - few} more") : "")));
                }
                else if (place.Unfit is { } other)
                {
                    unfit.Add((found, problem ?? other));
                }
                else if (kind is not ("unreadable" or "plain"))
                {
                    unknown.Add(found);
                }
            }

            byte[] content = before is null ? NewCatalog(source, added) : Extend(before, existing!, added);
            Catalog result = Complete(Read<Catalog>(path, content));
            int kept = existing?.Entries?.Length ?? 0;
            if (added.Count != 0 && (Unusable(path, result) ?? (result.Entries!.Length == kept + added.Count ? null : $"{path} cannot be extended.")) is { } unusable)
                throw new AssuranceInputException(unusable);

            var comparison = new DeterministicVerification(path);
            comparison.Compare(plan, [(path, result with { Entries = [.. added] })], projects, win32);
            return new(content, kept, added.Count, comparison, choices, unfit, unknown, leftOut, before);

            (string Scope, Win32PInvoke.NamedPlace Place, string? Problem) Find(MemberDeclarationSyntax declaration, string file, string? criterion, bool isPlain)
            {
                if (declaration is MethodDeclarationSyntax method)
                    return (Win32, win32.FindFunction(source, method, projects.ByFile.GetValueOrDefault(file), file), null);
                if (declaration is InterfaceDeclarationSyntax type)
                    return (Win32Interface, win32.FindInterface(source, type), null);
                if (declaration is DelegateDeclarationSyntax function)
                    return (Win32Delegate, win32.FindDelegate(source, function, criterion, isPlain), null);
                if (declaration is TypeDeclarationSyntax structure)
                    return (Win32Struct, win32.FindStruct(source, structure, criterion, isPlain), null);
                NamedValue value = NamedValue.Read(declaration);
                return (Win32Constant, win32.FindPlace(source, value, declaration.GetLeadingTrivia().ToFullString() + declaration.GetTrailingTrivia().ToFullString()), value.Problem);
            }

            HashSet<(string?, string?, string?)> Subjects(Func<Catalog, Entry[]?> entries) =>
                [.. catalogs.SelectMany(catalog => entries(catalog) ?? []).OfType<Entry>().Select(entry => (entry.File, entry.Assembly, entry.Subject))];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException or BadImageFormatException)
        {
            throw new AssuranceInputException(exception.Message);
        }
    }

    /// <summary>The full path of a catalog, which may not exist yet. The same paths are allowed as for every other input.</summary>
    internal static string CatalogPath(string root, string path)
    {
        try
        {
            return LocalSnapshot(root, path);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return Path.Combine([root, .. path.Split('/')]);
        }
        catch (Exception exception) when (exception is ArgumentException or IOException)
        {
            throw new IOException($"'{path}' cannot be a catalog. {exception.Message}");
        }
    }

    private static Win32PInvoke.Snapshot NewSource(string root, string path, (string? File, string? Version) metadata) =>
        string.IsNullOrWhiteSpace(metadata.File) || string.IsNullOrWhiteSpace(metadata.Version)
            ? throw new AssuranceInputException($"{path} does not exist yet. A new catalog needs --metadata and --metadata-version.")
            : new(metadata.File, metadata.Version, Pins(ReadInput(root, metadata.File))[0]);

    // A catalog has one source for all its entries, and what it pins has to be what is there.
    private static Win32PInvoke.Snapshot SourceOf(string root, string path, Catalog catalog, (string? File, string? Version) metadata)
    {
        if (catalog.Entries is { Length: > 0 } && Unusable(path, catalog) is { } problem)
            throw new AssuranceInputException(problem);
        var pinned = (catalog.Entries ?? []).Select(entry => entry.Win32?.Metadata).ToHashSet();
        if (catalog.Metadata is not null)
            pinned.Add(catalog.Metadata);
        if (pinned.Count != 1 || pinned.Single() is not { File: { } file } source)
            throw new AssuranceInputException($"{path} is not a catalog for a single metadata file. Use another file for the draft.");
        if (metadata.File is { } wanted && wanted != file || metadata.Version is { } version && version != source.Version)
            throw new AssuranceInputException($"{path} pins {file} in version {source.Version}. Use another file for another source.");
        string[] fingerprints = Pins(ReadInput(root, file));
        return fingerprints.Contains(source.Fingerprint) ? source : throw new AssuranceInputException(
            $"'{file}' differs from what {path} pins. Its fingerprint is {fingerprints[0]}, and the pin is {source.Fingerprint}.");
    }

    // The catalogs of the policy, whether they are approved or not. The check says what is wrong with them.
    private static IEnumerable<Catalog> OtherCatalogs(string root, string? policyPath, string except)
    {
        if (policyPath is null || !File.Exists(CatalogPath(root, policyPath)))
            return [];

        Policy policy = Read<Policy>(policyPath, ReadInput(root, policyPath));
        return [.. (policy.References ?? []).Select(pin => pin?.File).Append(policy.ReferenceFile)
            .Where(file => !string.IsNullOrWhiteSpace(file) && file != except && File.Exists(CatalogPath(root, file))).Distinct()
            .Select(file => Read<Catalog>(file!, ReadInput(root, file)))];
    }

    private static byte[] NewCatalog(Win32PInvoke.Snapshot source, IReadOnlyCollection<Entry> entries) => Encoding.UTF8.GetBytes(
        $$"""
        {
          "schema": 1,
          "reference": {{Quoted(MetadataPackage)}},
          "version": {{Quoted(source.Version!)}},
          "tier": 2,
          "metadata": {{Text(source)}},
          "entries": [
        """.ReplaceLineEndings("\n") + string.Concat(entries.Select((entry, index) => (index == 0 ? "\n" : ",\n") + Text(entry, null))) + "\n  ]\n}\n");

    // Adds entries after the last one. Everything else stays as it is, byte for byte.
    private static byte[] Extend(byte[] before, Catalog catalog, IReadOnlyCollection<Entry> entries)
    {
        if (entries.Count == 0)
            return before;

        int start = before.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0, end = -1;
        bool isFirst = true;
        var reader = new Utf8JsonReader(before.AsSpan(start));
        while (end < 0 && reader.Read())
        {
            // A catalog is read strictly, so nothing else in it is a list with this name.
            if (reader.TokenType != JsonTokenType.PropertyName || !reader.ValueTextEquals("entries"u8) ||
                !reader.Read() || reader.TokenType != JsonTokenType.StartArray)
                continue;
            end = start + (int)reader.BytesConsumed;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                reader.Skip();
                end = start + (int)reader.BytesConsumed;
                isFirst = false;
            }
        }

        if (end < 0)
            throw new AssuranceInputException("The catalog has no list of entries.");
        string text = string.Concat(entries.Select((entry, index) => (isFirst && index == 0 ? "\n" : ",\n") +
            Text(entry, catalog.Metadata is null ? entry.Win32!.Metadata : null))) + (isFirst ? "\n  " : "");
        if (before.AsSpan().IndexOf("\r\n"u8) >= 0)
            text = text.ReplaceLineEndings("\r\n");
        return [.. before.AsSpan(0, end), .. Encoding.UTF8.GetBytes(text), .. before.AsSpan(end)];
    }

    // A few lines for each entry, with the name in C# above the one in Windows, so that a person can go through hundreds.
    private static string Text(Entry entry, Win32PInvoke.Snapshot? metadata)
    {
        const int few = 4;
        Win32PInvoke.Reference place = entry.Win32!;
        var parts = new List<string>();
        if (metadata is not null)
            parts.Add($"\"metadata\": {Text(metadata)}");
        parts.Add($"\"metadataType\": {Quoted(place.MetadataType!)}");
        if (place.Member is { } member)
            parts.Add($"\"member\": {Quoted(member)}");
        if (place.EntryPoint is { } function)
            parts.Add($"\"entryPoint\": {Quoted(function)}");
        if (place.Members is { } members)
        {
            string separator = members.Count > few ? ",\n          " : ", ", around = members.Count > few ? "\n          " : " ";
            parts.Add($"\"members\": {{{around}{string.Join(separator, members.Select(pair => $"{Quoted(pair.Key)}: {Quoted(pair.Value)}"))}{around.Replace("    ", "  ", StringComparison.Ordinal)}}}");
        }

        return $"    {{\n      \"file\": {Quoted(entry.File!)}, \"assembly\": {Quoted(entry.Assembly!)},\n      \"subject\": {Quoted(entry.Subject!)},\n" +
            $"      \"locator\": {Quoted(entry.Locator!)},\n      \"scope\": {Quoted(entry.Scope!)}, \"win32\": {{ {string.Join(", ", parts)} }}\n    }}";
    }

    private static string Text(Win32PInvoke.Snapshot source) =>
        $"{{ \"file\": {Quoted(source.File!)}, \"version\": {Quoted(source.Version!)}, \"fingerprint\": {Quoted(source.Fingerprint!)} }}";

    private static string Quoted(string text) => JsonSerializer.Serialize(text, Relaxed);

    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
}
