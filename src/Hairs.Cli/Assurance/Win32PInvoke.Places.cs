// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;

namespace Hairs.Cli.Assurance;

/// <summary>
/// Finds the place in the metadata that a C# declaration is named after. Its value plays no part, so a wrong one
/// contradicts the place later, instead of leading to another constant that happens to have it.
/// </summary>
internal sealed partial class Win32PInvoke
{
    /// <summary>Where the metadata has the name of a declaration.</summary>
    /// <param name="Reference">The place, as an entry names it. Null if there is none, or if a person has to choose.</param>
    /// <param name="Choices">The places with different values between which a person has to choose.</param>
    /// <param name="OtherKind">A place that has the name for another kind of value, such as a number instead of text.</param>
    internal sealed record NamedPlace(Reference? Reference, IReadOnlyList<string> Choices, string? OtherKind = null);

    private static readonly NamedPlace Nowhere = new(null, []);

    /// <summary>One place that has the name.</summary>
    /// <param name="Member">The constant in the type, or null for the ID of the type itself.</param>
    private sealed record Place(string Type, string? Member, object Value, string? Declared)
    {
        internal string Name => Member is null ? Type : Type + "." + Member;
    }

    /// <param name="enclosing">The name of the type that contains the declaration. WM.CLOSE stands for WM_CLOSE.</param>
    internal NamedPlace FindPlace(Snapshot metadata, NamedValue value, string? enclosing)
    {
        MetadataImage image = Open(metadata);
        if (value.Problem is not null)
            return Nowhere;
        if (value.Members is { } members)
            return FindEnum(image, metadata, value.Name, members);

        Place[] places = [];
        foreach (string name in NamesOf(value, enclosing))
        {
            places = [.. PlacesNamed(image, name, value)];
            if (places.Length != 0)
                break;
        }

        // The exact name decides within a type. It decides everywhere if it has an underscore, because then it is copied from
        // Windows. Without one, ErrorResourceNotFound can be C# for ERROR_RESOURCE_NOT_FOUND, although an enum has the same.
        string[] exact = [.. places.Where(place => place.Member == value.Name).Select(place => place.Type)];
        if (exact.Length != 0)
            places = [.. places.Where(place => place.Member == value.Name || !value.Name.Contains('_') && !exact.Contains(place.Type))];
        if (places.Length == 0)
        {
            return image.ConstantsByName[Plain(value.Name)].Select(place => $"{place.Type}.{image.Reader.GetString(place.Field.Name)}")
                .Order(StringComparer.Ordinal).FirstOrDefault() is { } other ? new(null, [], other) : Nowhere;
        }

        if (places.Any(place => CompareValues(places[0].Value, place.Value) != "passed"))
            return new(null, [.. places.Select(place => place.Name).Distinct().Order(StringComparer.Ordinal)]);

        // Only a place with the same type can count for a release.
        Place chosen = places.OrderBy(place => place.Declared == value.Type ? 0 : 1).ThenBy(place => place.Name, StringComparer.Ordinal).First();
        return new(new(metadata, chosen.Type, null, null, chosen.Member), []);
    }

    /// <summary>Whether the metadata has a constant, an enum or an ID with one of these names, whatever it is.</summary>
    internal bool HasName(Snapshot metadata, IEnumerable<string> names) =>
        Open(metadata) is var image && names.Select(Plain).Any(name => image.ConstantsByName.Contains(name) || image.TypesByName.Contains(name));

    // The names to look for, the best one first.
    private static IEnumerable<string> NamesOf(NamedValue value, string? enclosing)
    {
        yield return value.Name;
        if (IsId(value.Value))
        {
            foreach (string rest in WithoutIdWords(value.Name).Where(rest => rest.Length != 0))
            {
                yield return rest;
                foreach (string word in IdWords)
                    yield return word + rest;
            }
        }

        if (enclosing is not null)
            yield return enclosing + value.Name;
    }

    private IEnumerable<Place> PlacesNamed(MetadataImage image, string name, NamedValue value)
    {
        MetadataReader reader = image.Reader;
        bool isId = IsId(value.Value);
        bool? forInterface = isId ? IsForInterface(value.Name) : null;
        foreach (var (type, field) in image.ConstantsByName[Plain(name)])
        {
            string member = reader.GetString(field.Name);
            // A number is no text, and neither is an ID. More than that, the search does not know about the value.
            if (ReadValue(reader, field) is { } native && value.Value is not null &&
                (isId && IsId(native) ? CanMeanTheSame(forInterface, IsForInterface(member))
                    : native is string == value.Value is string && native is Guid == value.Value is Guid))
                yield return new(type, member, native is string text && Guid.TryParse(text, out Guid id) ? id : native, DeclaredType(image, field));
        }

        if (!isId)
            yield break;
        foreach (string type in image.TypesByName[Plain(name)])
        {
            foreach (TypeDefinition definition in image.TypesNamed(type))
            {
                if (ReadGuid(reader, definition.GetCustomAttributes()) is { } id &&
                    CanMeanTheSame(forInterface, definition.Attributes.HasFlag(TypeAttributes.Interface)))
                    yield return new(type, null, id, null);
            }
        }
    }

    private static bool IsId(object? value) => value is Guid || Guid.TryParse(value as string, out _);

    private NamedPlace FindEnum(MetadataImage image, Snapshot metadata, string name, IReadOnlyList<(string Name, object? Value)> members)
    {
        string[] names = [.. members.Select(member => member.Name)];
        var enums = image.TypesByName[Plain(name)].Where(type => DefinitionsOf(image, type).Any(definition => definition.Storage is not null))
            .Select(type => (Type: type, Found: NameMembers(image, type, names, out var named), Named: named)).ToArray();
        // Windows has thousands of enums, so a name can be the same by accident. Then no member has a counterpart.
        if (enums.All(candidate => candidate.Found == 0))
            return FindConstantsOf(image, metadata, name, members);
        enums = [.. enums.Where(candidate => candidate.Found == enums.Max(other => other.Found))];
        return enums is [var only] ? new(new(metadata, only.Type, null, null, null, only.Named.Count == 0 ? null : only.Named), [])
            : new(null, [.. enums.Select(candidate => candidate.Type).Order(StringComparer.Ordinal)]);
    }

    // How many members have a counterpart, and the names of those that the check does not find by itself. Such a Windows name
    // has to end with the C# name.
    private int NameMembers(MetadataImage image, string type, string[] members, out SortedDictionary<string, string> named)
    {
        Definition[] definitions = DefinitionsOf(image, type);
        string[] constants = [.. definitions.SelectMany(definition => definition.Constants.Keys).Distinct(StringComparer.Ordinal)];
        var fitting = members.Where(member => MatchOf(image.Reader, definitions, type, member) is null)
            .Select(member => (Member: member, Natives: constants.Select(native => (Name: native, Start: StartOf(native, member)))
                .Where(native => native.Start >= 0 && !LeavesNegationOut(native.Name[..native.Start])).ToArray())).ToArray();
        // Cs fits WHvX64RegisterCs and WHvX64RegisterSysenterCs. Then the start counts that most other members leave out.
        string? usual = fitting.Where(member => member.Natives.Length == 1).GroupBy(member => member.Natives[0].Name[..member.Natives[0].Start])
            .OrderByDescending(group => group.Count()).ThenBy(group => group.Key, StringComparer.Ordinal).FirstOrDefault()?.Key;
        named = new(StringComparer.Ordinal);
        foreach (var (member, natives) in fitting)
        {
            if ((natives.Length == 1 ? natives : [.. natives.Where(native => native.Name[..native.Start] == usual)]) is [var native])
                named.Add(member, native.Name);
        }

        return members.Length - fitting.Count(member => member.Natives.Length == 0);
    }

    // Windows has many groups of constants that are an enum only in C#, such as WM with a member CLOSE for WM_CLOSE. The type
    // has to have all of them.
    private NamedPlace FindConstantsOf(MetadataImage image, Snapshot metadata, string name, IReadOnlyList<(string Name, object? Value)> members)
    {
        MetadataReader reader = image.Reader;
        var found = members.Where(member => !member.Name.Equals("None", StringComparison.OrdinalIgnoreCase)).Select(member => (member.Name,
            Places: new[] { name + member.Name, member.Name }.Select(wanted => image.ConstantsByName[Plain(wanted)]
                    .Where(place => ReadValue(reader, place.Field) is { } native and not Guid and not string)
                    .Select(place => (place.Type, Native: reader.GetString(place.Field.Name))).Distinct().ToArray())
                .FirstOrDefault(places => places.Length != 0) ?? [])).ToArray();
        // A single name can be the same by accident.
        if (found.Length < 2)
            return Nowhere;

        string[] types = [.. found.Select(member => member.Places.Select(place => place.Type)).Aggregate((left, right) => left.Intersect(right)).Order(StringComparer.Ordinal)];
        return types switch
        {
            [] => Nowhere,
            [var type] => new(new(metadata, type, null, null, null, new SortedDictionary<string, string>(found.ToDictionary(member => member.Name,
                member => member.Places.Where(place => place.Type == type).Select(place => place.Native).OrderBy(native => native == member.Name ? 0 : 1).First()),
                StringComparer.Ordinal)), []),
            _ => new(null, types),
        };
    }
}
