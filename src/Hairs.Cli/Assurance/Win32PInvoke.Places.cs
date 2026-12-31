// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Metadata;

namespace Hairs.Cli.Assurance;

/// <summary>
/// Finds the place in the metadata that a C# declaration is named after. Its value plays no part, so a wrong one
/// contradicts the place later, instead of leading to another constant that happens to have it. If the name can stand
/// for constants with different values, a person has to choose.
/// </summary>
internal sealed partial class Win32PInvoke
{
    /// <summary>Where the metadata has the name of a declaration.</summary>
    /// <param name="Reference">The place, as an entry names it. Null if there is none, or if a person has to choose.</param>
    /// <param name="Choices">The places with different values between which a person has to choose, the closest names first.</param>
    /// <param name="Unfit">A place that has the name, although no entry can use it: it is of another kind, or HAIRS cannot read
    /// the declaration.</param>
    internal sealed record NamedPlace(Reference? Reference, IReadOnlyList<string> Choices, string? Unfit = null);

    private static readonly NamedPlace Nowhere = new(null, []);

    /// <summary>One place that has the name.</summary>
    /// <param name="Member">The constant in the type, or null for the ID of the type itself.</param>
    /// <param name="Declared">The type that the metadata declares, as C# writes it.</param>
    private sealed record Place(string Type, string? Member, object Value, string? Declared)
    {
        internal string Name => Member is null ? Type : Type + "." + Member;
    }

    internal NamedPlace FindPlace(Snapshot metadata, NamedValue value)
    {
        MetadataImage image = Open(metadata);
        if (value.Holds == "enum")
            return FindEnum(image, metadata, value.Names[0], value.Members?.Select(member => member.Name).ToArray());

        var whole = Named(name => value.Enclosing + name);
        var alone = Named(name => name);
        // The class completes a single word, so VK.DELETE is not DELETE. Several words can be complete without it, as in
        // Key.MOD_SHIFT or Key.ModShift, although Windows also has a KEYMOD_SHIFT.
        Place[] places = IsComplete(image, value.Name) ? [.. whole[true], .. alone[true]] : whole[true].Any() ? [.. whole[true]]
            : [.. alone[true], .. LongerNames(image, value, [.. alone[true]])];
        return places.Length != 0 ? Choose(metadata, places, value)
            : whole[false].Concat(alone[false]).FirstOrDefault() is { } unfit ? new(null, [], unfit.Name) : Nowhere;

        ILookup<bool, Place> Named(Func<string, string> read) => value.Names.SelectMany(name => PlacesNamed(image, read(name), value))
            .Distinct().ToLookup(found => found.Fits, found => found.Place);
    }

    private static NamedPlace Choose(Snapshot metadata, Place[] places, NamedValue value)
    {
        // The exact name decides within a type. It decides everywhere if it has an underscore, because then it is copied from
        // Windows. Without one, ErrorResourceNotFound can be C# for ERROR_RESOURCE_NOT_FOUND, although an enum has the same.
        Place[] exact = [.. places.Where(place => place.Member is { } member && IsSpelled(member, value.Name, value.Enclosing))];
        if (exact.Any(place => HasSeveralWords(place.Member!)))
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

    /// <summary>
    /// The places with another value whose names can be meant as well. One word is often short for a longer name: XBUTTON1
    /// for VK_XBUTTON1, or FileNotFound for ERROR_FILE_NOT_FOUND. Two words, as in WmClose or WM_CLOSE, are complete.
    /// </summary>
    /// <param name="places">The places that have exactly this word.</param>
    private static IEnumerable<Place> LongerNames(MetadataImage image, NamedValue value, Place[] places)
    {
        // The word for an ID says what is meant, in CLSID_HomeGroup as well as in CLSID.HomeGroup.
        bool isId = places.Any(place => place.Value is Guid);
        return isId && (value.IsForInterface is not null || WithoutIdWords(value.Name).Any()) ? [] : LongerNames(image, value.Name, places);
    }

    private static IEnumerable<Place> LongerNames(MetadataImage image, string name, Place[] places) =>
        places.Length == 0 || IsComplete(image, name) ? []
            : image.ConstantsEndingWith(Plain(name)).Select(found => PlaceOf(image, found.Type, found.Field)).OfType<Place>()
                .Where(place => AreOfOneKind(place.Value, places[0].Value) && StartOf(place.Member!, name) is > 0 and var start &&
                    !LeavesNegationOut(place.Member![..start]) && CompareValues(places[0].Value, place.Value) != "passed");

    /// <summary>
    /// Whether a C# name has all words of a Windows name: MOD_SHIFT is copied, and ModShift has the same words in C# style.
    /// Others only look alike without case and underscores, as Isnormal and IS_NORMAL, or NOT_READY and NotReady.
    /// </summary>
    private static bool IsComplete(MetadataImage image, string name) => image.ConstantsByName[Plain(name)].Select(found => image.Reader.GetString(found.Field.Name))
        .Any(native => HasSeveralWords(native) && (native == name || name.Any(char.IsLower) && Words(native).SequenceEqual(Words(name), StringComparer.OrdinalIgnoreCase)));

    // Whether an underscore separates words, and does not only stand at the start, as in _2D.
    private static bool HasSeveralWords(string name) => name.Trim('_').Contains('_');

    // Every place that has the name, and whether it can be compared with the value. A number is no text, and neither is an ID.
    // More than that, the search does not know about the value.
    private IEnumerable<(Place Place, bool Fits)> PlacesNamed(MetadataImage image, string name, NamedValue value)
    {
        // Text is also an ID if a digit is missing or if its name says so.
        bool isId = value.Holds == "Guid" || value.Value is string text && (Guid.TryParse(text, out _) || LooksLikeId(text)) ||
            value.Holds == "string" && (IsForInterface(name) is not null || Plain(name).StartsWith("GUID", StringComparison.Ordinal));
        foreach (string plain in isId ? IdNames(name) : [Plain(name)])
        {
            foreach (var (type, field) in image.ConstantsByName[plain])
            {
                if (PlaceOf(image, type, field) is not { } place)
                    continue;
                bool areIds = isId && place.Value is Guid;
                // Without the word for an ID, a number has another name.
                if (areIds || plain == Plain(name))
                    yield return (place, value.Value is not null && (areIds ? CanMeanTheSame(value.IsForInterface, IsForInterface(place.Member!))
                        : AreOfOneKind(ReadValue(image.Reader, field)!, value.Value)));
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

    // Text with an ID is one. Null if HAIRS cannot read the value.
    private static Place? PlaceOf(MetadataImage image, string type, FieldDefinition field) => ReadValue(image.Reader, field) is not { } value ? null
        : new(type, image.Reader.GetString(field.Name), Guid.TryParse(value as string, out Guid id) ? id : value, DeclaredType(image, field));

    private static bool AreOfOneKind(object one, object other) => one is string == other is string && one is Guid == other is Guid;

    /// <summary>What a Windows enum has for the members of a C# enum.</summary>
    /// <param name="Names">The counterparts by member.</param>
    /// <param name="Unclear">The members with several counterparts, of which none is clear.</param>
    private sealed record Counterparts(string Type, SortedDictionary<string, string> Names, IReadOnlyCollection<string> Unclear)
    {
        internal int Found => Names.Count + Unclear.Count;
    }

    /// <param name="members">The names of the members, or null if HAIRS cannot read them.</param>
    private NamedPlace FindEnum(MetadataImage image, Snapshot metadata, string name, string[]? members)
    {
        string[] types = [.. image.TypesByName[Plain(name)].Where(IsEnum)];
        if (members is null)
            return new(null, [], types.FirstOrDefault());

        Counterparts[] all = [.. types.Select(type => CounterpartsOf(image, type, members))];
        // Windows has thousands of enums, so a name can be the same by accident. Then no member has a counterpart.
        if (all.All(type => type.Found == 0))
            return FindGroup(image, metadata, name, members);

        Counterparts[] best = [.. all.Where(type => type.Found == all.Max(other => other.Found)).OrderBy(type => type.Type, StringComparer.Ordinal)];
        // As with single words, TcpState can also be short for MIB_TCP_STATE. In capitals, the name is copied from Windows.
        if (name.Any(char.IsLower) && !HasSeveralWords(name))
        {
            best = [.. best, .. image.TypesByName.Where(group => group.Key.EndsWith(Plain(name), StringComparison.Ordinal)).SelectMany(group => group)
                .Where(type => StartOf(SimpleName(type), name) > 0 && IsEnum(type)).Select(type => CounterpartsOf(image, type, members))
                .Where(longer => longer.Found >= best[0].Found && members.Any(member => Differ(best[0], longer, member)))
                .OrderBy(longer => SimpleName(longer.Type).Length).ThenBy(longer => longer.Type, StringComparer.Ordinal)];
        }

        if (best is not [var only])
            return new(null, [.. best.Select(type => type.Type)]);
        // Windows can have some members beside its enum, as SECPKG_ATTR_CIPHER_INFO for SECPKG_ATTR.
        foreach (string member in members.Where(member => !only.Names.ContainsKey(member) && !only.Unclear.Contains(member)))
        {
            Place[] beside = [.. NumbersNamed(image, name + member)];
            if (beside.Length != 0 && beside.All(place => CompareValues(beside[0].Value, place.Value) == "passed"))
                only.Names.Add(member, beside[0].Name);
        }

        return Entry(image, metadata, only);

        bool IsEnum(string type) => DefinitionsOf(image, type).Any(definition => definition.Storage is not null);
        bool Differ(Counterparts one, Counterparts other, string member) => ValueOf(one, member) is { } first && ValueOf(other, member) is { } second && CompareValues(first, second) != "passed";
        object? ValueOf(Counterparts counterparts, string member) => counterparts.Names.TryGetValue(member, out string? native) &&
            Find(image.Reader, DefinitionsOf(image, counterparts.Type), counterparts.Type, native, out object? value) is null ? value : null;
    }

    // An entry names only the members that the check does not find by itself.
    private NamedPlace Entry(MetadataImage image, Snapshot metadata, Counterparts counterparts)
    {
        Definition[] definitions = DefinitionsOf(image, counterparts.Type);
        var named = new SortedDictionary<string, string>(counterparts.Names.Where(member => MatchOf(image.Reader, definitions, counterparts.Type, member.Key) != member.Value)
            .ToDictionary(), StringComparer.Ordinal);
        return new(new(metadata, counterparts.Type, null, null, null, named.Count == 0 ? null : named), []);
    }

    // The check finds a member by its name, without the words that all members share. Any other Windows name has to end with
    // the C# name.
    private Counterparts CounterpartsOf(MetadataImage image, string type, string[] members)
    {
        Definition[] definitions = DefinitionsOf(image, type);
        ILookup<string, (string Name, int Start)> endings = definitions.SelectMany(definition => definition.Constants.Keys).Distinct(StringComparer.Ordinal)
            .SelectMany(native => StartsOf(native).Where(start => !LeavesNegationOut(native[..start])).Select(start => (Name: native, Start: start)))
            .ToLookup(native => Plain(native.Name[native.Start..]), StringComparer.Ordinal);
        var names = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var fitting = new List<(string Member, (string Name, int Start)[] Natives)>();
        foreach (string member in members)
        {
            if (MatchOf(image.Reader, definitions, type, member) is { } match)
                names.Add(member, match);
            else if (endings[Plain(member)].DistinctBy(native => native.Name).ToArray() is { Length: > 0 } natives)
                fitting.Add((member, natives));
        }

        // Cs fits WHvX64RegisterCs and WHvX64RegisterSysenterCs. Then the start counts that most other members leave out.
        string? usual = fitting.Where(member => member.Natives.Length == 1).GroupBy(member => member.Natives[0].Name[..member.Natives[0].Start])
            .OrderByDescending(group => group.Count()).ThenBy(group => group.Key, StringComparer.Ordinal).FirstOrDefault()?.Key;
        foreach (var (member, natives) in fitting)
        {
            if ((natives.Length == 1 ? natives : [.. natives.Where(native => native.Name[..native.Start] == usual)]) is [var native])
                names.Add(member, native.Name);
        }

        return new(type, names, [.. fitting.Select(member => member.Member).Where(member => !names.ContainsKey(member))]);
    }

    // Windows has many groups of constants that are an enum only in C#, such as WM with a member CLOSE for WM_CLOSE. The place
    // with most of the members counts. If another one has as many with other values, a person has to choose.
    private NamedPlace FindGroup(MetadataImage image, Snapshot metadata, string name, string[] members)
    {
        var found = members.Where(member => !member.Equals("None", StringComparison.OrdinalIgnoreCase)).Select(PlacesOf).ToArray();
        // A few names can be the same by accident.
        int known = found.Count(member => member.Places.Length != 0);
        if (known < 2 || known * 2 <= found.Length)
            return Nowhere;

        var types = found.SelectMany(member => member.Places.Concat(member.Others).Select(place => (member.Member, place.Type)).Distinct())
            .GroupBy(place => place.Type).ToDictionary(type => type.Key, type => type.Count());
        string main = found.SelectMany(member => member.Places).Select(place => place.Type).Distinct()
            .OrderByDescending(type => types[type]).ThenBy(type => type, StringComparer.Ordinal).First();
        string[] rivals = [.. types.Keys.Where(type => types[type] >= types[main] && found.Any(member => member.Places.Any(place => place.Type == main &&
            member.Places.Concat(member.Others).Any(other => other.Type == type && CompareValues(place.Value, other.Value) != "passed")))).Where(type => type != main)];
        if (rivals.Length != 0)
            return new(null, [main, .. rivals.Order(StringComparer.Ordinal)]);

        var names = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (member, everywhere, others) in found)
        {
            bool isHere = everywhere.Any(place => place.Type == main);
            Place[] places = isHere ? [.. everywhere.Where(place => place.Type == main)] : others.Length == 0 ? everywhere : [];
            // With several values, a person has to name the right one.
            if (places.Length != 0 && places.All(place => CompareValues(places[0].Value, place.Value) == "passed"))
                names.Add(member, isHere ? places[0].Member! : places[0].Name);
        }

        return Entry(image, metadata, new(main, names, []));

        // Where a member can be, and other places with another value that can be meant as well. The rules are those for a single
        // constant, but without the name of the enum, one word has to be written exactly as in Windows, in capitals.
        (string Member, Place[] Places, Place[] Others) PlacesOf(string member)
        {
            Place[] whole = [.. NumbersNamed(image, name + member)], alone = [.. NumbersNamed(image, member)];
            Place[] exact = [.. whole.Where(place => IsSpelled(place.Member!, member, name))], copied = [.. alone.Where(place => place.Member == member)];
            if (HasSeveralWords(member) && copied.Length != 0)
                return (member, [.. exact, .. copied], []);
            if (whole.Length != 0)
            {
                Place[] places = exact.Length != 0 ? exact : whole;
                return (member, places, IsComplete(image, member) ? [.. alone.Where(place => CompareValues(places[0].Value, place.Value) != "passed")] : []);
            }

            return member.Any(char.IsLower) ? (member, [], []) : (member, copied, [.. LongerNames(image, member, copied)]);
        }
    }

    private static IEnumerable<Place> NumbersNamed(MetadataImage image, string name) => image.ConstantsByName[Plain(name)]
        .Select(found => PlaceOf(image, found.Type, found.Field)).OfType<Place>().Where(place => place.Value is not (Guid or string))
        .OrderBy(place => place.Name, StringComparer.Ordinal);
}
