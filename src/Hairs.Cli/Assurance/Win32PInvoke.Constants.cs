// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;

namespace Hairs.Cli.Assurance;

/// <summary>Constants, enums, GUIDs and handles, compared with the place in the metadata that an entry names.</summary>
internal sealed partial class Win32PInvoke
{
    private const string Annotations = "Windows.Win32.Foundation.Metadata";
    private const int EveryProcessor = 7;

    private readonly Dictionary<(MetadataImage Image, string Type), Definition[]> definitions = [];

    /// <summary>One definition of a metadata type. Some types have one for each processor, with other values.</summary>
    /// <param name="Processors">1 for x86, 2 for x64 and 4 for ARM64, added up.</param>
    /// <param name="Id">The GUID of an interface or a class.</param>
    /// <param name="Storage">The type of an enum's members, or null if this is no enum.</param>
    private sealed record Definition(int Processors, Guid? Id, string? Storage, IReadOnlyDictionary<string, FieldDefinition> Constants)
    {
        /// <summary>The words at the start of a name that all constants share. An enum can leave them out in C#.</summary>
        internal string Shared => shared ??= SharedWords([.. Constants.Keys]);
        private string? shared;
    }

    /// <summary>
    /// Compares a value with the metadata. The names have to fit as well, because a third of all constants share
    /// their value with another one.
    /// </summary>
    internal Evidence CheckConstant(NamedValue value, Reference reference, LayoutProject? project)
    {
        var properties = new List<Property>();
        try
        {
            if (reference.Metadata is not { } metadata || string.IsNullOrWhiteSpace(reference.MetadataType))
                return Incomplete("The entry has to name the metadata and a type in it.");

            MetadataImage image = Open(metadata);
            if (value.Problem is { } problem)
                return Incomplete(problem);

            string? platform = project?.References.Build.Platform;
            int processors = platform?.ToUpperInvariant() switch { "X86" => 1, "X64" => 2, "ARM64" => 4, _ => EveryProcessor };
            Definition[] candidates = [.. DefinitionsOf(image, reference.MetadataType).Where(definition => (definition.Processors & processors) != 0)];
            if (candidates.Length == 0)
                return Incomplete($"The metadata has no type {reference.MetadataType}{(processors == EveryProcessor ? "" : " for " + platform)}.");

            string? doubt = value.Members is { } members
                ? CompareMembers(image.Reader, members, value.Type!, reference, candidates, properties)
                : CompareValue(image.Reader, value, reference, candidates, properties);
            string result = Overall(properties);
            return result == "incomplete" || properties.Count == 0 ? Incomplete(doubt ?? "HAIRS cannot judge every difference.")
                : new Evidence(result, reference, properties, null) { DependsOnProcessor = candidates.Any(candidate => candidate.Processors != EveryProcessor) };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or BadImageFormatException)
        {
            return Incomplete(exception.Message);
        }

        Evidence Incomplete(string problem) => new("incomplete", reference, properties, problem);
    }

    // Adds the name, the value and the type, and returns what a person has to look at.
    private static string? CompareValue(MetadataReader reader, NamedValue value, Reference reference, Definition[] candidates, List<Property> properties)
    {
        if (reference.Members is not null)
            return "The entry names members, but the declaration is no enum.";

        object? expected;
        string name;
        if (reference.Member is { } member)
        {
            if (Find(reader, candidates, reference.MetadataType!, member, out expected) is { } problem)
                return problem;
            name = member;
        }
        else
        {
            expected = candidates.Select(candidate => candidate.Id).Distinct().ToArray() is [{ } id] ? id : null;
            if (expected is null)
                return $"The metadata type {reference.MetadataType} has no ID, so the entry has to name one of its constants in member.";
            name = SimpleName(reference.MetadataType!);
        }

        bool fits = IsSameName(name, value.Name) || expected is Guid && WithoutIdWords(value.Name).Any(rest => IsSameName(name, rest));
        properties.Add(new Property("name", fits ? "passed" : "incomplete", name, value.Name));
        // An ID can also be written as text, for an attribute.
        object? actual = expected is Guid && Guid.TryParse(value.Value as string, out Guid parsed) ? parsed : value.Value;
        properties.Add(new Property("value", CompareNumbers(expected!, actual), Shown(expected), Shown(actual)));
        if (expected is not Guid)
        {
            string type = TypeOf(expected!);
            // A #define has no type, so any integer can hold it.
            bool sameKind = type == value.Type || NamedValue.IsInteger(expected!) && value.Value is { } held && NamedValue.IsInteger(held);
            properties.Add(new Property("type", sameKind ? "passed" : "incomplete", type, value.Type));
        }

        return fits ? null : OtherName(value.Name, name);
    }

    // Adds the storage and every member, and returns what a person has to look at.
    private static string? CompareMembers(MetadataReader reader, IReadOnlyList<(string Name, object? Value)> members, string storage,
        Reference reference, Definition[] candidates, List<Property> properties)
    {
        if (reference.Member is not null)
            return "The entry names one constant, but an enum is compared as a whole. Leave member out.";

        string? doubt = null;
        foreach (var (name, target) in (reference.Members ?? new Dictionary<string, string>()).Where(pair => members.All(member => member.Name != pair.Key)))
        {
            doubt ??= $"The entry names {name} in members, but the enum has no such member.";
            properties.Add(new Property("member." + name, "incomplete", target, null));
        }

        string? expected = candidates.Select(candidate => candidate.Storage).Distinct().ToArray() is [{ } single] ? single : null;
        bool sameSize = expected is not null && SizeOf(expected) == SizeOf(storage);
        if (expected is not null)
            properties.Add(new Property("storage", sameSize ? "passed" : "incomplete", expected, storage));

        var unknown = new List<string>();
        foreach (var (name, value) in members)
        {
            string? shown = value is null ? null : Shown(value);
            string? named = reference.Members?.GetValueOrDefault(name);
            if ((named ?? MatchOf(reader, candidates, reference.MetadataType!, name)) is not { } target)
            {
                // .NET asks for a zero in a set of flags, and Windows often has none.
                if (name.Equals("None", StringComparison.OrdinalIgnoreCase) && IsZero(value) && !candidates.Any(HasZero))
                    continue;
                unknown.Add(name);
                properties.Add(new Property("member." + name, "incomplete", null, shown));
                continue;
            }

            string? problem = Find(reader, candidates, reference.MetadataType!, target, out object? native)
                ?? (value is null ? $"The value of {name} uses something outside the enum." : null);
            string result = problem is not null ? "incomplete" : CompareNumbers(native!, value);
            // The members have the storage of their enum, where a sign is only another way to read the same bits.
            if (result == "incomplete" && problem is null && sameSize && NamedValue.IsSameNumber(native, value))
                result = "passed";
            if (result == "passed" && named is not null && !IsSameName(named, name))
                (result, problem) = ("incomplete", OtherName(name, named));
            doubt ??= problem;
            properties.Add(new Property("member." + name, result, native is null ? null : $"{Shown(native)} ({target})", shown));
        }

        const int limit = 5;
        return unknown.Count == 0 ? doubt : doubt ??
            $"The metadata has no counterpart for {string.Join(", ", unknown.Take(limit))}{(unknown.Count > limit ? FormattableString.Invariant($" and {unknown.Count - limit} more") : "")}. " +
            $"Name {(unknown.Count == 1 ? "it" : "them")} in members.";

        bool HasZero(Definition candidate) => candidate.Storage is not null && candidate.Constants.Values.Any(constant => IsZero(ReadValue(reader, constant)));
        static bool IsZero(object? value) => value is not null && NamedValue.IsInteger(value) && Whole(value) == 0;
    }

    private static string OtherName(string managed, string native) => $"The names {managed} and {native} differ. Check that both mean the same.";

    // The one Windows member that a C# member stands for, or null. Some Windows names differ only in an underscore. Then the
    // exact one counts, or any of them if they have the same value.
    private static string? MatchOf(MetadataReader reader, Definition[] candidates, string type, string name)
    {
        string[] matches = [.. candidates.SelectMany(candidate => MatchesOf(candidate, type, name)).Distinct(StringComparer.Ordinal)];
        if (matches.Contains(name, StringComparer.Ordinal))
            return name;
        return matches.Length == 1 || matches.Select(match => Find(reader, candidates, type, match, out object? value) is null ? value : match).Distinct().Count() == 1
            ? matches[0] : null;
    }

    // The same number is a match, whatever its type. The same bytes with another sign are not certain.
    private static string CompareNumbers(object expected, object? actual)
    {
        if (actual is null)
            return "incomplete";
        if (expected is Guid || expected is string && actual is string || expected.GetType() == actual.GetType())
            return expected.Equals(actual) ? "passed" : expected is Guid && actual is not Guid ? "incomplete" : "failed";
        if (NamedValue.IsInteger(expected) && NamedValue.IsInteger(actual) && Whole(expected) == Whole(actual))
            return "passed";
        // Windows has no bool, so its 1 can be a true.
        return expected is bool || actual is bool || NamedValue.IsSameNumber(expected, actual) ? "incomplete" : "failed";
    }

    private static decimal Whole(object value) => Convert.ToDecimal(value is char character ? (int)character : value, CultureInfo.InvariantCulture);

    // Looks a constant up in every definition that is left, and returns why there is no single value.
    private static string? Find(MetadataReader reader, Definition[] candidates, string type, string member, out object? value)
    {
        value = null;
        object?[] values = [.. candidates.Where(candidate => candidate.Constants.ContainsKey(member))
            .Select(candidate => ReadValue(reader, candidate.Constants[member])).Distinct()];
        if (values.Length > 1)
            return $"The metadata has several values for {member}, one for each processor. Select one with --platform.";
        if (values.Length == 0)
            return $"The metadata type {type} has no constant {member}.";
        value = values[0];
        return value is null ? $"The metadata stores {member} in a form that HAIRS cannot read yet." : null;
    }

    private Definition[] DefinitionsOf(MetadataImage image, string type)
    {
        if (!definitions.TryGetValue((image, type), out Definition[]? found))
        {
            MetadataReader reader = image.Reader;
            found = [.. image.TypesNamed(type).Select(definition => new Definition(
                AttributeValue(reader, definition.GetCustomAttributes(), Annotations, "SupportedArchitectureAttribute")?.ReadInt32() ?? EveryProcessor,
                ReadGuid(reader, definition.GetCustomAttributes()),
                IsBasedOn(reader, definition, "Enum") && EnumStorage(reader, definition) is { } storage ? InCSharp(storage) : null,
                definition.GetFields().Select(reader.GetFieldDefinition).Where(field => field.Attributes.HasFlag(FieldAttributes.Static))
                    .ToDictionary(field => reader.GetString(field.Name), StringComparer.Ordinal)))];
            definitions.Add((image, type), found);
        }

        return found;
    }

    // A number or text from the constant table, or a GUID from its attribute. Anything else is null.
    private static object? ReadValue(MetadataReader reader, FieldDefinition field)
    {
        if (field.GetDefaultValue() is { IsNil: false } handle)
        {
            Constant constant = reader.GetConstant(handle);
            return reader.GetBlobReader(constant.Value).ReadConstant(constant.TypeCode);
        }

        return ReadGuid(reader, field.GetCustomAttributes());
    }

    private static Guid? ReadGuid(MetadataReader reader, CustomAttributeHandleCollection attributes) =>
        AttributeValue(reader, attributes, Annotations, "GuidAttribute") is { RemainingBytes: 18 } value
            ? new Guid(value.ReadUInt32(), value.ReadUInt16(), value.ReadUInt16(), value.ReadByte(), value.ReadByte(), value.ReadByte(),
                value.ReadByte(), value.ReadByte(), value.ReadByte(), value.ReadByte(), value.ReadByte())
            : null;

    private static string Shown(object? value) => value is Guid id ? id.ToString() : DeclarationFacts.Primitive(value);

    private static string TypeOf(object value) => value switch
    {
        sbyte => "sbyte", byte => "byte", short => "short", ushort => "ushort", int => "int", uint => "uint", long => "long", ulong => "ulong",
        float => "float", double => "double", string => "string", char => "char", _ => "bool",
    };

    private static int SizeOf(string type) => type switch
    {
        "sbyte" or "byte" => 1,
        "short" or "ushort" => 2,
        "int" or "uint" => 4,
        _ => 8,
    };

    // The members whose name is the C# name, after some of the words that all members share, or after the name of the enum.
    private static IEnumerable<string> MatchesOf(Definition candidate, string type, string name)
    {
        if (candidate.Storage is null)
            return [];

        string wanted = Plain(name), whole = Plain(SimpleName(type)) + wanted;
        return candidate.Constants.Keys.Where(key => Plain(key) == whole ||
            Enumerable.Range(0, candidate.Shared.Length + 1).Any(start => IsWordStart(key, start) && Plain(key[start..]) == wanted));
    }

    /// <summary>
    /// Whether the Windows name is the C# name, or ends with it after an underscore. Case and underscores do not count.
    /// Only a name without an underscore, such as eRender, is split at its capitals.
    /// </summary>
    private static bool IsSameName(string native, string managed)
    {
        string wanted = Plain(managed);
        bool underscores = native.Contains('_');
        return wanted.Length != 0 && Enumerable.Range(0, native.Length).Any(start =>
            (start == 0 || (underscores ? native[start - 1] == '_' : IsWordStart(native, start))) && Plain(native[start..]) == wanted);
    }

    // IidIStream and MMDeviceEnumeratorClassId without the word that says what the GUID is for.
    private static IEnumerable<string> WithoutIdWords(string name)
    {
        string plain = Plain(name);
        foreach (string word in new[] { "IID", "CLSID", "GUID", "CLASSID", "INTERFACEID" })
        {
            if (plain.StartsWith(word, StringComparison.Ordinal))
                yield return plain[word.Length..];
            if (plain.EndsWith(word, StringComparison.Ordinal))
                yield return plain[..^word.Length];
        }
    }

    private static string SharedWords(string[] names)
    {
        if (names.Length == 0)
            return "";
        string shared = names[0];
        foreach (string name in names)
            shared = shared[..shared.AsSpan().CommonPrefixLength(name)];
        int end = shared.Length;
        while (end > 0 && !names.All(name => end < name.Length && IsWordStart(name, end)))
            end--;
        return shared[..end];
    }

    // WM_CLOSE, WHvCapabilityCode and D3D_FEATURE_LEVEL_9_1: after an underscore, at a capital and between a letter and a digit.
    private static bool IsWordStart(string name, int index) => index < name.Length && (index == 0 || name[index - 1] == '_' ||
        name[index] != '_' && (char.IsUpper(name[index]) && !char.IsUpper(name[index - 1]) || char.IsDigit(name[index]) != char.IsDigit(name[index - 1])));

    private static string SimpleName(string type) => type[(type.LastIndexOf('.') + 1)..];

    private static string Plain(string name) => name.Replace("_", "", StringComparison.Ordinal).ToUpperInvariant();
}
