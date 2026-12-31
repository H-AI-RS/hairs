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

    // Whoever leaves one of these words out says the opposite, as ERROR does for NO_ERROR.
    private static readonly string[] Negations =
        ["NO", "NOT", "NON", "NEVER", "DONT", "WITHOUT", "INVALID", "DISABLE", "DENY", "EXCLUDE", "IGNORE", "SKIP", "SUPPRESS"];

    private readonly Dictionary<(MetadataImage Image, string Type), Definition[]> definitions = [];

    /// <summary>One definition of a metadata type. Some types have one for each processor, with other values.</summary>
    /// <param name="Processors">1 for x86, 2 for x64 and 4 for ARM64, added up.</param>
    /// <param name="Id">The GUID of an interface or a class.</param>
    /// <param name="IsInterface">Whether the GUID is that of an interface.</param>
    /// <param name="Storage">The type of an enum's members, or null if this is no enum.</param>
    private sealed record Definition(int Processors, Guid? Id, bool IsInterface, string? Storage, IReadOnlyDictionary<string, FieldDefinition> Constants)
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

            bool isExact = false;
            string? doubt = value.Members is { } members
                ? CompareMembers(image, members, value.Type!, reference, candidates, properties)
                : CompareValue(image, value, reference, candidates, properties, out isExact);
            string result = Overall(properties);
            if (result == "incomplete" || properties.Count == 0)
                return Incomplete(doubt ?? "HAIRS cannot judge every difference.");
            return new Evidence(result, reference, properties, null)
            {
                // The metadata describes 64-bit Windows. It does not say which of its constants have another value on x86.
                IsExact = isExact && processors != 1 && candidates.All(candidate => candidate.Processors == EveryProcessor),
            };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or BadImageFormatException)
        {
            return Incomplete(exception.Message);
        }

        Evidence Incomplete(string problem) => new("incomplete", reference, properties, problem);
    }

    // Adds the name, the value and the type, and returns what a person has to look at. A match is exact if the type is
    // the same, the C# name leaves nothing out, and Windows has no other value for it.
    private static string? CompareValue(MetadataImage image, NamedValue value, Reference reference, Definition[] candidates,
        List<Property> properties, out bool isExact)
    {
        isExact = false;
        if (reference.Members is not null)
            return "The entry names members, but the declaration is no enum.";

        object? expected;
        string name;
        if (reference.Member is { } member && !string.IsNullOrWhiteSpace(member))
        {
            if (Find(image.Reader, candidates, reference.MetadataType!, member, out expected) is { } problem)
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

        // An ID can also be text, on either side. Two texts stay what they are, because braces can matter.
        object? actual = value.Value;
        if (expected is Guid && Guid.TryParse(actual as string, out Guid parsed))
            actual = parsed;
        else if (actual is Guid && Guid.TryParse(expected as string, out parsed))
            expected = parsed;

        // The name of an ID can say that it is for a class or for an interface.
        bool canMeanTheSame = expected is not Guid || CanMeanTheSame(IsForInterface(value.Name), reference.Member is null ? candidates[0].IsInterface : IsForInterface(name));
        string? doubt = canMeanTheSame ? NameDoubt(image, value.Name, name, expected!, candidates, reference.MetadataType!, everywhere: true) : OtherName(value.Name, name);
        properties.Add(new Property("name", doubt is null ? "passed" : "incomplete", name, value.Name));
        properties.Add(new Property("value", CompareValues(expected!, actual), Shown(expected), Shown(actual)));
        if (expected is not Guid)
        {
            string type = DeclaredType(image, candidates.First(candidate => candidate.Constants.ContainsKey(name)).Constants[name]) ?? TypeOf(expected!);
            // A #define has no type, so any integer can hold it.
            bool sameKind = type == value.Type || NamedValue.IsInteger(expected!) && actual is not null && NamedValue.IsInteger(actual);
            properties.Add(new Property("type", sameKind ? "passed" : "incomplete", type, value.Type));
            isExact = type == value.Type && Plain(name) == Plain(value.Name) &&
                Namesake(image, name, expected!, candidates, reference.MetadataType!, everywhere: true) is null;
        }

        return doubt;
    }

    // Adds the storage and every member, and returns what a person has to look at.
    private string? CompareMembers(MetadataImage image, IReadOnlyList<(string Name, object? Value)> members, string storage,
        Reference reference, Definition[] candidates, List<Property> properties)
    {
        if (reference.Member is not null)
            return "The entry names one constant, but an enum is compared as a whole. Leave member out.";

        MetadataReader reader = image.Reader;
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

            // Windows has some members beside the enum, as DEVICE_STATEMASK_ALL for DEVICE_STATE. Only an entry can name them.
            var (place, definitions) = (reference.MetadataType!, candidates);
            if (named is not null && !candidates.Any(candidate => candidate.Constants.ContainsKey(named)) && Beside(image, place, named) is { } beside)
                (place, definitions) = beside;
            string? problem = Find(reader, definitions, place, target, out object? native)
                ?? (value is null ? $"The value of {name} uses something outside the enum." : null);
            string result = problem is not null ? "incomplete" : CompareValues(native!, value);
            // The members have the storage of their enum, where a sign is only another way to read the same bits.
            if (result == "incomplete" && problem is null && sameSize && NamedValue.IsSameNumber(native, value))
                result = "passed";
            if (result == "passed" && named is not null && NameDoubt(image, name, named, native!, definitions, place, everywhere: false) is { } other)
                (result, problem) = ("incomplete", other);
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

    // The class with the constants of the same namespace, if it has this one.
    private (string Place, Definition[] Definitions)? Beside(MetadataImage image, string type, string member)
    {
        string place = type[..(type.LastIndexOf('.') + 1)] + "Apis";
        Definition[] definitions = DefinitionsOf(image, place);
        return definitions.Any(definition => definition.Constants.ContainsKey(member)) ? (place, definitions) : null;
    }

    /// <summary>Returns why a C# name may mean something else than the Windows constant that the entry names, or null.</summary>
    /// <param name="everywhere">Whether the name must not be that of any other constant. The members of an enum are named for
    /// their enum, so only that one counts.</param>
    private static string? NameDoubt(MetadataImage image, string managed, string native, object expected,
        Definition[] candidates, string type, bool everywhere)
    {
        if (managed == native)
            return null;

        string? fitting = managed;
        int start = StartOf(native, managed);
        if (start < 0 && expected is Guid)
        {
            fitting = WithoutIdWords(managed).FirstOrDefault(rest => StartOf(native, rest) >= 0);
            start = fitting is null ? -1 : StartOf(native, fitting);
        }

        if (start < 0 || LeavesNegationOut(native[..start]))
            return OtherName(managed, native);
        return Namesake(image, fitting!, expected, candidates, type, everywhere) is { } other
            ? $"Windows also has {other}, with another value. Check which one is meant." : null;
    }

    private static string OtherName(string managed, string native) => $"The names {managed} and {native} differ. Check that both mean the same.";

    private static bool LeavesNegationOut(string left) => Words(left).Any(word => Negations.Contains(word, StringComparer.OrdinalIgnoreCase));

    // Another constant of this name, in any spelling, that has another value. One of another kind cannot be meant.
    private static string? Namesake(MetadataImage image, string name, object expected, Definition[] candidates, string type, bool everywhere)
    {
        MetadataReader reader = image.Reader;
        foreach (var (place, field) in image.ConstantsByName[Plain(name)])
        {
            // The type of the entry can have one definition for each processor, of which only the selected ones count.
            string other = reader.GetString(field.Name);
            var fields = place == type ? candidates.Where(candidate => candidate.Constants.ContainsKey(other)).Select(candidate => candidate.Constants[other])
                : everywhere ? [field] : [];
            if (fields.Select(constant => ReadValue(reader, constant)).Any(value => value is not null &&
                value is Guid == expected is Guid && value is string == expected is string && CompareValues(expected, value) != "passed"))
                return $"{other} in {place}";
        }

        return null;
    }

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

    // The same number is a match, whatever its type. The same bytes with another sign are not certain, and neither is
    // text that differs only in its case, in a closing zero or in how it writes an ID.
    private static string CompareValues(object expected, object? actual)
    {
        if (actual is null)
            return "incomplete";
        if (expected is string wanted && actual is string found && wanted != found)
        {
            return wanted.TrimEnd('\0').Equals(found.TrimEnd('\0'), StringComparison.OrdinalIgnoreCase) ||
                Guid.TryParse(wanted, out Guid one) && Guid.TryParse(found, out Guid other) && one == other ? "incomplete" : "failed";
        }
        if (expected is Guid || expected.GetType() == actual.GetType())
            return expected.Equals(actual) ? "passed" : expected is Guid && actual is not Guid ? "incomplete" : "failed";
        if (NamedValue.IsInteger(expected) && NamedValue.IsInteger(actual) && Whole(expected) == Whole(actual))
            return "passed";
        // The metadata stores a char in C, which has a sign, as a byte.
        if (expected is byte sign && NamedValue.IsInteger(actual) && Whole(actual) == unchecked((sbyte)sign))
            return "incomplete";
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
                ReadGuid(reader, definition.GetCustomAttributes()), definition.Attributes.HasFlag(TypeAttributes.Interface),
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

    // The type that the metadata declares, as C# writes what it takes up. A handle and a pointer are stored as an int or
    // a uint, but they are an nint. Null if HAIRS does not know the type.
    private static string? DeclaredType(MetadataImage image, FieldDefinition field)
    {
        MetadataReader reader = image.Reader;
        const int nested = 4;
        for (int depth = 0; depth < nested; depth++)
        {
            BlobReader signature = reader.GetBlobReader(field.Signature);
            if (signature.ReadSignatureHeader().Kind != SignatureKind.Field)
                return null;
            SignatureTypeCode code = signature.ReadSignatureTypeCode();
            if (code != SignatureTypeCode.TypeHandle)
            {
                return code is SignatureTypeCode.Pointer ? "nint" : code is SignatureTypeCode.String ? "string"
                    : Scalar(code) is { } scalar ? InCSharp(scalar) : null;
            }

            if (image.ResolveLocalType(signature.ReadTypeHandle()) is not { } type)
                return null;
            if (IsBasedOn(reader, type, "Enum"))
                return EnumStorage(reader, type) is { } storage ? InCSharp(storage) : null;
            // HANDLE, HRESULT and PWSTR are structs around one field.
            FieldDefinition[] fields = [.. type.GetFields().Select(reader.GetFieldDefinition)
                .Where(inner => !inner.Attributes.HasFlag(FieldAttributes.Static)).Take(2)];
            if (!IsBasedOn(reader, type, "ValueType") || fields.Length != 1)
                return null;
            field = fields[0];
        }

        return null;
    }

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
    /// Where the C# name starts in the Windows name, which has to end with it: at 0 if they are equal, or after an
    /// underscore. Case and underscores do not count. Only a name without an underscore, such as eRender, is split at
    /// its capitals. Returns -1 if the C# name is not part of the Windows name.
    /// </summary>
    private static int StartOf(string native, string managed)
    {
        string wanted = Plain(managed);
        bool underscores = native.Contains('_');
        return wanted.Length == 0 ? -1 : Enumerable.Range(0, native.Length).Where(start =>
            (start == 0 || (underscores ? native[start - 1] == '_' : IsWordStart(native, start))) && Plain(native[start..]) == wanted)
            .FirstOrDefault(-1);
    }

    private static IEnumerable<string> Words(string name)
    {
        for (int start = 0, end = 1; start < name.Length; start = end++)
        {
            while (end < name.Length && !IsWordStart(name, end))
                end++;
            yield return name[start..end].Trim('_');
        }
    }

    private static readonly string[] IdWords = ["IID", "CLSID", "GUID", "CLASSID", "INTERFACEID", "ID"];

    // IidIStream, IAudioClientId and MMDeviceEnumeratorClassId without the word that says what the GUID is for. After
    // IID, a name can also leave out the letter that every interface starts with.
    private static IEnumerable<string> WithoutIdWords(string name)
    {
        string plain = Plain(name);
        foreach (string word in IdWords)
        {
            if (plain.EndsWith(word, StringComparison.Ordinal))
                yield return plain[..^word.Length];
            if (!plain.StartsWith(word, StringComparison.Ordinal))
                continue;
            yield return plain[word.Length..];
            if (word is "IID" or "INTERFACEID")
                yield return "I" + plain[word.Length..];
        }
    }

    // What the name of an ID says about it: IID is for an interface, and CLSID for a class. Null if it does not say.
    private static bool? IsForInterface(string name)
    {
        string plain = Plain(name);
        return Has("IID") || Has("INTERFACEID") ? true : Has("CLSID") || Has("CLASSID") ? false : null;

        bool Has(string word) => plain.StartsWith(word, StringComparison.Ordinal) || plain.EndsWith(word, StringComparison.Ordinal);
    }

    private static bool CanMeanTheSame(bool? one, bool? other) => one is null || other is null || one == other;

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
