// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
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
    /// <param name="Unfit">A place that has the name, although no entry can use it: it is of another kind, or HAIRS cannot read
    /// the declaration.</param>
    internal sealed record NamedPlace(Reference? Reference, IReadOnlyList<string> Choices, string? Unfit = null);

    private static readonly NamedPlace Nowhere = new(null, []);

    /// <summary>One place that has the name.</summary>
    /// <param name="Member">The constant in the type, or null for the ID of the type itself.</param>
    private sealed record Place(string Type, string? Member, object Value, string? Declared)
    {
        internal string Name => Member is null ? Type : Type + "." + Member;
    }

    internal NamedPlace FindPlace(Snapshot metadata, NamedValue value)
    {
        MetadataImage image = Open(metadata);
        if (value.Holds == "enum")
            return FindEnum(image, metadata, value.Names[0], value.Members?.Select(member => member.Name).ToArray());

        // A class can complete the name, as WM does for CLOSE. That name comes first, because the rest can mean something else.
        Place? unfit = null;
        foreach (string name in value.Names.SelectMany(name => value.Enclosing is { } enclosing ? [enclosing + name, name] : new[] { name }))
        {
            var found = PlacesNamed(image, name, value).ToLookup(found => found.Fits, found => found.Place);
            Place[] places = [.. found[true]];
            if (places.Length != 0)
                return Choose(metadata, [.. places, .. LongerNames(image, name, places)], value);
            unfit ??= found[false].FirstOrDefault();
        }

        return unfit is null ? Nowhere : new(null, [], unfit.Name);
    }

    private static NamedPlace Choose(Snapshot metadata, Place[] places, NamedValue value)
    {
        // The exact name decides within a type. It decides everywhere if it has an underscore, because then it is copied from
        // Windows. Without one, ErrorResourceNotFound can be C# for ERROR_RESOURCE_NOT_FOUND, although an enum has the same.
        Place[] exact = [.. places.Where(place => place.Member is { } member && IsSpelled(member, value.Name, value.Enclosing))];
        if (exact.Any(place => place.Member!.Contains('_')))
            places = exact;
        else
            places = [.. places.Where(place => exact.Contains(place) || exact.All(other => other.Type != place.Type))];

        // The closest names come first. One place can have a value for each processor. Between those, --platform decides.
        string[] names = [.. places.OrderBy(place => place.Member?.Length).ThenBy(place => place.Name, StringComparer.Ordinal).Select(place => place.Name).Distinct()];
        if (names.Length > 1 && places.Any(place => CompareValues(places[0].Value, place.Value) != "passed"))
            return new(null, names);

        // Only a place with the same type can count for a release.
        Place chosen = places.OrderBy(place => place.Declared == value.Type ? 0 : 1).ThenBy(place => place.Name, StringComparer.Ordinal).First();
        return new(new(metadata, chosen.Type, null, null, chosen.Member), []);
    }

    // FileNotFound is a member of an unrelated enum, but in C# it is just as well short for ERROR_FILE_NOT_FOUND. A name in
    // capitals or with an underscore is copied from Windows, so it leaves no such doubt. Only another value matters here.
    private static IEnumerable<Place> LongerNames(MetadataImage image, string name, Place[] places)
    {
        string plain = Plain(name);
        return !name.Any(char.IsLower) || places.Any(place => place.Member is null || place.Member.Contains('_')) ? []
            : image.ConstantsByName.Where(group => group.Key.EndsWith(plain, StringComparison.Ordinal)).SelectMany(group => group)
                .Select(found => new Place(found.Type, image.Reader.GetString(found.Field.Name), ReadValue(image.Reader, found.Field)!, null))
                .Where(place => place.Value is not null && AreOfOneKind(place.Value, places[0].Value) &&
                    StartOf(place.Member!, name) is > 0 and var start && !LeavesNegationOut(place.Member![..start]) &&
                    CompareValues(places[0].Value, place.Value) != "passed");
    }

    // Every place that has the name, and whether it can be compared with the value. A number is no text, and neither is an ID.
    // More than that, the search does not know about the value.
    private IEnumerable<(Place Place, bool Fits)> PlacesNamed(MetadataImage image, string name, NamedValue value)
    {
        MetadataReader reader = image.Reader;
        // Text can be a mistyped ID. Then its name says so.
        bool isId = value.Holds == "Guid" || IsId(value.Value) ||
            value.Holds == "string" && (IsForInterface(name) is not null || Plain(name).StartsWith("GUID", StringComparison.Ordinal));
        foreach (string plain in isId ? IdNames(name) : [Plain(name)])
        {
            foreach (var (type, field) in image.ConstantsByName[plain])
            {
                object? native = ReadValue(reader, field);
                bool areIds = isId && IsId(native);
                // Without the word for an ID, a number has another name.
                if (native is null || !areIds && plain != Plain(name))
                    continue;

                string member = reader.GetString(field.Name);
                yield return (new(type, member, native is string text && Guid.TryParse(text, out Guid id) ? id : native, DeclaredType(image, field)),
                    value.Value is not null && (areIds ? CanMeanTheSame(value.IsForInterface, IsForInterface(member))
                        : AreOfOneKind(native, value.Value)));
            }

            foreach (string type in isId ? image.TypesByName[plain] : [])
            {
                foreach (Definition definition in DefinitionsOf(image, type))
                {
                    if (definition.Id is { } id)
                        yield return (new(type, null, id, null), value.Value is not null && CanMeanTheSame(value.IsForInterface, definition.IsInterface));
                }
            }
        }
    }

    // The names that Windows can have for an ID: with another word for it, or without one.
    private static IEnumerable<string> IdNames(string name) => new[] { Plain(name) }
        .Concat(WithoutIdWords(name).Where(rest => rest.Length != 0).SelectMany(rest => IdWords.Select(word => word + rest).Prepend(rest))).Distinct();

    private static bool IsId(object? value) => value is Guid || Guid.TryParse(value as string, out _);

    private static bool AreOfOneKind(object one, object other) => one is string == other is string && one is Guid == other is Guid;

    /// <param name="members">The names of the members, or null if HAIRS cannot read them.</param>
    private NamedPlace FindEnum(MetadataImage image, Snapshot metadata, string name, string[]? members)
    {
        string[] types = [.. image.TypesByName[Plain(name)].Where(type => DefinitionsOf(image, type).Any(definition => definition.Storage is not null))];
        if (members is null)
            return new(null, [], types.FirstOrDefault());

        var enums = types.Select(type => (Type: type, Found: NameMembers(image, type, members, out var named), Named: named)).ToArray();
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
        ILookup<string, (string Name, int Start)> endings = definitions.SelectMany(definition => definition.Constants.Keys).Distinct(StringComparer.Ordinal)
            .SelectMany(native => StartsOf(native).Where(start => !LeavesNegationOut(native[..start])).Select(start => (Name: native, Start: start)))
            .ToLookup(native => Plain(native.Name[native.Start..]), StringComparer.Ordinal);
        var fitting = members.Where(member => MatchOf(image.Reader, definitions, type, member) is null)
            .Select(member => (Member: member, Natives: endings[Plain(member)].DistinctBy(native => native.Name).ToArray())).ToArray();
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

    // Windows has many groups of constants that are an enum only in C#, such as WM with a member CLOSE for WM_CLOSE. A group can
    // be in several places, so an entry names the place of each member that is not where most of them are.
    private NamedPlace FindConstantsOf(MetadataImage image, Snapshot metadata, string name, string[] members)
    {
        var found = members.Where(member => !member.Equals("None", StringComparison.OrdinalIgnoreCase))
            .Select(member => (Member: member, Places: NumbersNamed(name + member).ToArray() is { Length: > 0 } whole ? whole
                // Without the name of the enum, one word is too little.
                : [.. NumbersNamed(member).Where(place => place.Member!.Contains('_'))])).ToArray();
        // A few names can be the same by accident.
        int known = found.Count(member => member.Places.Length != 0);
        if (known < 2 || known * 2 <= found.Length)
            return Nowhere;

        string main = found.SelectMany(member => member.Places.Select(place => place.Type).Distinct()).GroupBy(type => type)
            .OrderByDescending(group => group.Count()).ThenBy(group => group.Key, StringComparer.Ordinal).First().Key;
        var named = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (member, everywhere) in found)
        {
            Place[] places = everywhere.Any(place => place.Type == main) ? [.. everywhere.Where(place => place.Type == main)] : everywhere;
            if (places.Any(place => IsSpelled(place.Member!, member, name)))
                places = [.. places.Where(place => IsSpelled(place.Member!, member, name))];
            // With several values, a person has to name the right one.
            if (places.Length != 0 && places.All(place => CompareValues(places[0].Value, place.Value) == "passed"))
                named.Add(member, places[0].Type == main ? places[0].Member! : places[0].Name);
        }

        return new(new(metadata, main, null, null, null, named), []);

        IEnumerable<Place> NumbersNamed(string wanted) => image.ConstantsByName[Plain(wanted)]
            .Select(place => new Place(place.Type, image.Reader.GetString(place.Field.Name), ReadValue(image.Reader, place.Field)!, null))
            .Where(place => place.Value is not (null or Guid or string)).OrderBy(place => place.Name, StringComparer.Ordinal);
    }
}
