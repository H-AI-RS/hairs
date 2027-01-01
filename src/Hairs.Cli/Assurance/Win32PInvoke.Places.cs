// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Hairs.Cli.Assurance;

/// <summary>
/// Finds the place in the metadata that a C# declaration is named after. Its value plays no part, so a wrong one
/// contradicts the place later, instead of leading to another constant that happens to have it. If the name can stand
/// for different things, a person has to choose.
/// </summary>
internal sealed partial class Win32PInvoke
{
    /// <summary>Where the metadata has the name of a declaration.</summary>
    /// <param name="Reference">The place, as an entry names it. Null if there is none, or if a person has to choose.</param>
    /// <param name="Choices">The places between which a person has to choose, the closest names first.</param>
    /// <param name="Unfit">Why no entry can use a place that has the name.</param>
    internal sealed record NamedPlace(Reference? Reference, IReadOnlyList<string> Choices, string? Unfit = null);

    private static readonly NamedPlace Nowhere = new(null, []);

    /// <summary>One place that has the name.</summary>
    /// <param name="Member">The constant in the type, or null for the ID of the type itself.</param>
    /// <param name="Declared">The type that the metadata declares, as C# writes it.</param>
    private sealed record Place(string Type, string? Member, object Value, string? Declared)
    {
        internal string Name => Member is null ? Type : Type + "." + Member;
    }

    /// <param name="comment">The comments of the declaration. For the slot of a method, they often name it.</param>
    /// <param name="heading">The comment above the group that the declaration belongs to.</param>
    internal NamedPlace FindPlace(Snapshot metadata, NamedValue value, string comment = "", string heading = "")
    {
        MetadataImage image = Open(metadata);
        // E_FAIL is a constant of Windows, also next to slots. But Clear can be both, and is a slot in RenderTargetVtbl.
        bool isCopied = value.Names.Any(name => HasSeveralWords(name) && image.ConstantsByName[Plain(name)].Any(found => image.Reader.StringComparer.Equals(found.Field.Name, name)));
        return (isCopied ? null : FindSlot(image, metadata, value, comment, heading)) ??
            (value.Holds == "enum" ? FindEnum(image, metadata, value.Names[0], value.Members?.Select(member => member.Name).Distinct().ToArray()) : FindConstant(image, metadata, value));
    }

    private NamedPlace FindConstant(MetadataImage image, Snapshot metadata, NamedValue value)
    {
        var whole = Named(name => value.Enclosing + name);
        var alone = Named(name => name);
        // The class completes a single word, so VK.DELETE is not DELETE. Several words can be complete without it, as in
        // Key.MOD_SHIFT or Key.ModShift, although Windows also has a KEYMOD_SHIFT.
        Place[] places = IsComplete(image, value.Name) ? [.. whole[true], .. alone[true]] : whole[true].Any() ? [.. whole[true]]
            : [.. alone[true], .. LongerNames(image, value.Name, [.. alone[true]])];
        return places.Length != 0 ? Choose(metadata, places, value)
            : whole[false].Concat(alone[false]).FirstOrDefault() is { } unfit ? new(null, [], $"{unfit.Name} is of another kind.") : Nowhere;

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
    private static IEnumerable<Place> LongerNames(MetadataImage image, string name, Place[] places) =>
        places.Length == 0 || IsComplete(image, name) ? []
            : image.ConstantsEndingWith(Plain(name)).Select(found => PlaceOf(image, found.Type, found.Field)).OfType<Place>()
                .Where(place => AreOfOneKind(place.Value, places[0].Value) && StartOf(place.Member!, name) is > 0 and var start &&
                    !LeavesNegationOut(place.Member![..start]) && CompareValues(places[0].Value, place.Value) != "passed");

    /// <summary>
    /// Whether a C# name has all words of a Windows name: MOD_SHIFT is copied, ModShift has the same words in C# style, and
    /// WmKeyDown splits one of WM_KEYDOWN. Others only look alike, as Isnormal and IS_NORMAL, or NOT_READY and NotReady.
    /// </summary>
    private static bool IsComplete(MetadataImage image, string name) => image.ConstantsByName[Plain(name)].Select(found => image.Reader.GetString(found.Field.Name))
        .Any(native => HasSeveralWords(native) && (native == name || name.Any(char.IsLower) && !WordStarts(native).Except(WordStarts(name)).Any()));

    // Where the words of a name start, without counting underscores.
    private static IEnumerable<int> WordStarts(string name) => Enumerable.Range(0, name.Length).Where(index => IsWordStart(name, index)).Select(index => Plain(name[..index]).Length);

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
            return new(null, [], types.FirstOrDefault() is { } type ? $"{type} is of another kind." : null);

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

    /// <summary>
    /// Finds the struct that a C# type is named after. Windows has structs with text twice, and the one for UTF-16 is meant unless
    /// the code says something else.
    /// </summary>
    /// <param name="criterion">The falsification criterion of the type, which often names what the header has.</param>
    /// <param name="isPlain">Whether nothing but the name can say that the type is for Windows.</param>
    internal NamedPlace FindStruct(Snapshot metadata, TypeDeclarationSyntax declaration, string? criterion, bool isPlain)
    {
        MetadataImage image = Open(metadata);
        var layout = declaration.AttributeLists.SelectMany(list => list.Attributes).FirstOrDefault(attribute => DeclarationFacts.AttributeName(attribute) == "StructLayout");
        // A struct such as Section inside of another one is a part of that one, and seldom the SECTION of Windows.
        bool isPart = IsWord(declaration.Identifier.ValueText) && declaration.Parent is TypeDeclarationSyntax around && IsStruct(around);
        return FindType(image, metadata, declaration.Identifier.ValueText, layout, "ValueType", criterion, isPlain, isPart) ?? (isPlain ? Nowhere : Choose(metadata, TypesIn(image, criterion, "ValueType")));
    }

    /// <summary>
    /// Finds what a delegate is named after: a function type, a method of an interface, or an export. Many interfaces have a method
    /// of the same name, and the criterion often says which one is meant.
    /// </summary>
    internal NamedPlace FindDelegate(Snapshot metadata, DelegateDeclarationSyntax declaration, string? criterion, bool isPlain)
    {
        MetadataImage image = Open(metadata);
        string name = declaration.Identifier.ValueText, own = Suffix.Replace(name, "");
        int count = declaration.ParameterList.Parameters.Count;
        var attribute = declaration.AttributeLists.SelectMany(list => list.Attributes).FirstOrDefault(attribute => DeclarationFacts.AttributeName(attribute) == "UnmanagedFunctionPointer");
        foreach (string candidate in new[] { name, own }.Distinct())
        {
            if (FindType(image, metadata, candidate, attribute, "MulticastDelegate", criterion, isPlain) is { } type)
                return type;
        }

        // SetConsoleCtrlHandler is a function by itself. But EnumWindowsProc is what EnumWindows calls, and not that function.
        string[] exports = Exports(name), callbacks = [];
        // Somebody calls back what has such a name, unless the criterion says something else.
        bool isCalledBack = exports.Length == 0 && (name.EndsWith("Callback", StringComparison.Ordinal) || name.EndsWith("Handler", StringComparison.Ordinal));
        if (exports.Length == 0)
        {
            exports = Exports(own);
            callbacks = !CallbackName.IsMatch(name) ? [] : [.. exports.SelectMany(export => CallbacksOf(image, export)).Distinct()];
            if (callbacks.Length == 1 || callbacks.Length != 0 && !exports.Any(IsCalled))
                return Choose(metadata, callbacks);
        }

        if (isPlain)
            return Nowhere;

        // The interfaces that the criterion names can have a method from their base as well. A method gets its object first.
        var tables = WordsOf(criterion).SelectMany(word => TypesCalled(image, word, null)).Select(owner => (Owner: owner, Interface: InterfaceNamed(image, owner)))
            .Where(item => item.Interface is not null).SelectMany(item => item.Interface!.Table.Select(method => (item.Owner, Method: image.Reader.GetString(method.Name)))).Distinct().ToArray();
        bool hasObject = declaration.ParameterList.Parameters.FirstOrDefault()?.Type is PointerTypeSyntax or IdentifierNameSyntax { Identifier.ValueText: "IntPtr" or "UIntPtr" or "nint" or "nuint" };
        (string Owner, string Name)[] methods = !hasObject ? [] :
            [.. new[] { tables.Where(method => Plain(method.Method) == Plain(name)), tables.Where(method => Plain(method.Method) == Plain(own)), tables.Where(method => IsCalled(method.Method)) }.FirstOrDefault(found => found.Any()) ?? []];
        (string Owner, string Name)[] functions = methods.Length != 0 ? [] : FunctionsIn(exports.Where(IsCalled));
        if (methods.Length + functions.Length != 0)
            return ChooseMember(methods, functions);
        if (TypesIn(image, criterion, "MulticastDelegate") is { Length: > 0 } stated)
            return Choose(metadata, stated);

        // Without the criterion, only the name says what is meant. So at least the number of parameters has to fit. Nothing in COM has
        // the convention of C.
        bool isC = attribute?.ArgumentList?.Arguments.FirstOrDefault()?.Expression.ToString().Split('.')[^1] == "Cdecl";
        methods = !hasObject || isC ? [] : image.MethodsByName[Plain(name)].Any() ? [.. image.MethodsByName[Plain(name)]] : isCalledBack ? [] : [.. image.MethodsByName[Plain(own)]];
        functions = callbacks.Length != 0 || isCalledBack ? [] : FunctionsIn(exports);
        var all = methods.Select(method => (method.Owner, method.Name, Fits: IsFittingMethod(method))).Concat(functions.Select(function => (function.Owner, function.Name, Fits: IsFittingFunction(function)))).ToArray();
        return all switch
        {
            [var single] when !single.Fits => new(null, [], $"{single.Owner}.{single.Name} has the name, but another number of parameters. Add an entry if it is meant."),
            [] or [_] => ChooseMember(methods, functions),
            _ => new(null, [.. all.OrderByDescending(found => found.Fits).ThenBy(found => found.Owner, StringComparer.Ordinal).Select(found => $"{found.Owner}.{found.Name}")]),
        };

        string[] Exports(string export) => [.. new[] { export, export + (CharSetOf(attribute) == "Ansi" ? "A" : "W") }.Where(one => image.FunctionsByName[one].Any())];
        (string, string)[] FunctionsIn(IEnumerable<string> names) => [.. names.SelectMany(export => image.FunctionsByName[export].Select(function => (function.Type, export))).Distinct()];
        // Whether the criterion has the declaration of a function in C, such as HRESULT Open(ID2D1GeometrySink **geometrySink).
        bool IsCalled(string function) => criterion is not null && Regex.IsMatch(criterion, $@"\b{Regex.Escape(function)}\(", RegexOptions.CultureInvariant);
        // A struct that a method returns is one more parameter.
        bool IsFittingMethod((string Owner, string Name) method) => InterfaceNamed(image, method.Owner)?.Table.Any(native => image.Reader.StringComparer.Equals(native.Name, method.Name) &&
            native.DecodeSignature(new NativeTypes(image, EveryProcessor), null) is var signature && signature.ParameterTypes.Length + (signature.ReturnType is AbiStruct ? 2 : 1) == count) == true;
        bool IsFittingFunction((string Owner, string Name) function) => image.FunctionsByName[function.Name].Any(found => found.Type == function.Owner &&
            found.Function.DecodeSignature(new NativeTypes(image, EveryProcessor), null).ParameterTypes.Length == count);
        NamedPlace ChooseMember((string Owner, string Name)[] methods, (string Owner, string Name)[] functions) => (methods, functions) switch
        {
            ([], []) => Nowhere,
            ([var method], []) => new(new(metadata, method.Owner, null, null, method.Name), []),
            ([], [var function]) => new(new(metadata, function.Owner, function.Name, null), []),
            _ => new(null, [.. methods.Concat(functions).Select(found => $"{found.Owner}.{found.Name}").Order(StringComparer.Ordinal)]),
        };
    }

    // What the name of a delegate has in addition to the function.
    private static readonly Regex Suffix = new("(?<=.)(?:Proc|Delegate|Callback|Function|Func|Fn|Handler|Method)$", RegexOptions.CultureInvariant);

    private static readonly Regex CallbackName = new("(?:Proc|Callback|Handler)$", RegexOptions.CultureInvariant);

    // The function types that an export takes.
    private static IEnumerable<string> CallbacksOf(MetadataImage image, string export) => image.FunctionsByName[export]
        .SelectMany(function => function.Function.DecodeSignature(new NativeTypes(image, EveryProcessor), null).ParameterTypes).OfType<AbiCallback>()
        .SelectMany(type => TypesCalled(image, type.Name, "MulticastDelegate"));

    // The types of one kind that a criterion names as Windows writes them. BOOL and HWND are no structs in C, so a criterion names
    // them only for a field.
    private static string[] TypesIn(MetadataImage image, string? criterion, string kind) => [.. WordsOf(criterion).Where(IsCopied).SelectMany(word => TypesCalled(image, word, kind))
        .Where(type => !image.TypesNamed(type).Any(definition => IsTypedef(image.Reader, definition)))];

    private static string? CharSetOf(AttributeSyntax? attribute) =>
        attribute?.ArgumentList?.Arguments.FirstOrDefault(argument => argument.NameEquals?.Name.Identifier.ValueText == "CharSet")?.Expression.ToString().Split('.')[^1];

    // The type with the name of a C# type, or null if there is none. Windows has many types with text twice, and sometimes the one
    // for ANSI text has no letter.
    private static NamedPlace? FindType(MetadataImage image, Snapshot metadata, string name, AttributeSyntax? attribute, string kind, string? criterion, bool isPlain, bool isPart = false)
    {
        if (isPlain && !IsCopied(name))
            return null;
        string? text = CharSetOf(attribute);
        string[] same = Named(name), wide = Named(name + "W");
        string[] types = text == "Ansi" ? same.Length != 0 ? same : Named(name + "A")
            : text is "Unicode" or "Auto" ? wide.Length != 0 ? wide : same
            : same.Length != 0 && wide.Length != 0 ? [.. same, .. wide] : same.Length != 0 ? same : wide;
        // RECT is not the Rect of GDI+ if the code copies the name. Otherwise, the criterion can say which one is meant.
        foreach (string[] better in new[] { types.Where(type => WordsOf(criterion).Contains(SimpleName(type))), IsCopied(name) ? types.Where(type => SimpleName(type).StartsWith(name, StringComparison.Ordinal)) : [] }.Select(found => found.ToArray()))
        {
            if (types.Length > 1 && better.Length != 0)
                types = better;
        }

        if (types.Length == 0)
            return null;
        bool isNamed = types.Any(type => WordsOf(criterion).Contains(SimpleName(type))), isExact = IsCopied(name) && types.Any(type => SimpleName(type).StartsWith(name, StringComparison.Ordinal));
        // Another type in the criterion counts as much as one whose name is only similar.
        string[] others = isNamed || isExact ? [] : TypesIn(image, criterion, kind);
        // GDI+ has classes such as Matrix and Image, and code can use such a word for anything.
        if (!isNamed && types is [var only] && (isPart || IsWord(SimpleName(only))))
            return others.Length != 0 ? Choose(metadata, others) : new(null, [], $"{only} has the name, but a single word can also mean something else. Add an entry if it is meant.");
        return others.Length != 0 ? new(null, [.. others, .. types]) : Choose(metadata, types);

        string[] Named(string candidate) => [.. image.TypesByName[Plain(candidate)].Where(type => IsOfKind(image, type, kind) && (!isPlain || IsCopied(SimpleName(type))))];
    }

    private static NamedPlace Choose(Snapshot metadata, string[] types) => types.Length == 0 ? Nowhere
        : types is [var only] ? new(new(metadata, only, null, null), []) : new(null, [.. types.Order(StringComparer.Ordinal)]);

    /// <param name="kind">The base of the type, or null for an interface.</param>
    private static IEnumerable<string> TypesCalled(MetadataImage image, string name, string? kind) =>
        image.TypesByName[Plain(name)].Where(type => SimpleName(type) == name && IsOfKind(image, type, kind));

    // WNDCLASSA is for ANSI text, because there is WNDCLASSW as well. CLIPDATA only ends with the same letter.
    private static bool IsForAnsi(MetadataImage image, string name, string kind) => name.EndsWith('A') && TypesCalled(image, name[..^1] + "W", kind).Any();

    private static bool IsOfKind(MetadataImage image, string type, string? kind) => image.TypesNamed(type)
        .Any(definition => kind is null ? definition.Attributes.HasFlag(TypeAttributes.Interface) : IsBasedOn(image.Reader, definition, kind) &&
            // The metadata has a struct without fields for the ID of each class.
            (kind != "ValueType" || definition.GetFields().Any(field => !image.Reader.GetFieldDefinition(field).Attributes.HasFlag(FieldAttributes.Static))));

    private static bool IsStruct(TypeDeclarationSyntax type) => type is StructDeclarationSyntax or RecordDeclarationSyntax { ClassOrStructKeyword.RawKind: (int)Microsoft.CodeAnalysis.CSharp.SyntaxKind.StructKeyword };

    private static bool IsWord(string name) => name.Any(char.IsLower) && name.Count(char.IsUpper) <= 1 && !name.Contains('_');

    // Names in C# have small letters and no underscores.
    private static bool IsCopied(string name) => HasSeveralWords(name) || !name.Any(char.IsLower);

    private static IEnumerable<string> WordsOf(string? text) => Word.Matches(text ?? "").Select(match => match.Value).Distinct();

    private static readonly Regex Word = new("[A-Za-z_][A-Za-z0-9_]*", RegexOptions.CultureInvariant);
}
