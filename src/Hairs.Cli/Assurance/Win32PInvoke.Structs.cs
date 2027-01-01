// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Hairs.Cli.Assurance;

/// <summary>
/// Compares structs: how long they are, where their fields are, and what these lead to. .NET converts the fields of some
/// structs, so what counts is the struct that Windows gets.
/// </summary>
internal sealed partial class Win32PInvoke
{
    // The structs behind pointers that are compared for one function. A struct can lead to itself, and several fields to the same one.
    private readonly Dictionary<(object Native, object Managed, bool? IsVariable, bool IsInCallback), Comparison> compared = [];

    // Whether the function is for ANSI text, so that the metadata has the right struct for it.
    private bool isAnsi;

    /// <param name="name">The name of the property for the layout. What the field at byte 8 leads to has this name with [8].</param>
    private List<Property> CompareStructs(MetadataImage image, string name, AbiStruct native, AbiStruct managed, int pointerSize, AbiPointer? pointer, bool isInput, string? hint)
    {
        List<Property> found = Compare(native);
        if (isAnsi || native.Wide?.Invoke() is not { } wide || Compare(wide) is not { } other || (Overall(found), Overall(other)) is var (one, two) && one == two)
            return found;
        bool isWide = one == "failed" || two == "passed";
        found = isWide ? other : found;
        return [found[0] with { Result = "incomplete", Reason = Sentences(DoubtAboutText(native.Name, wide.Name, isWide), found[0].Reason) }, .. found.Skip(1)];

        List<Property> Compare(AbiStruct native)
        {
            Property layout = CompareLayouts(name, native, managed, pointerSize, pointer, hint);
            return
            [
                layout,
                // A union can have several fields in one place.
                .. CompareFields(image, native, managed, pointerSize, isInput).GroupBy(field => field.Offset).Select(fields => fields.MaxBy(field => Severity(field.Comparison)))
                    .Select(field => new Property(FormattableString.Invariant($"{name}[{field.Offset}]"), field.Comparison.Result, field.Native.Name, field.Managed.Name,
                        Sentences(field.Comparison.Reason, HintOf(field.Managed)))),
                .. (layout.Result == "failed" ? [] : MovedFields(native, managed, pointerSize))
                    .Select(field => new Property(FormattableString.Invariant($"{name}[{field.Offset}].name"), field.Result, field.Native, field.Managed, field.Reason)),
            ];
        }
    }

    // The metadata does not say which of the two structs a function without a letter takes.
    private static string DoubtAboutText(string native, string wide, bool isWide) =>
        $"The metadata has {native} here, and the code fits {(isWide ? wide : "only that one")}. The metadata often names the one for ANSI text, also where Windows takes {wide}.";

    // The same for a field, a callback or another struct, where only the worst difference counts.
    private Comparison CompareField(MetadataImage image, Abi native, Abi managed, int pointerSize, bool isInput)
    {
        Comparison comparison = Compare(image, native, managed, pointerSize, isInput);
        if (comparison.Structs is not var (one, other))
            return comparison;
        var key = (one.Origin ?? one, other.Origin ?? other, comparison.Pointer?.IsVariable, isInCallback);
        if (compared.TryGetValue(key, out Comparison? known))
            return known;

        compared[key] = Same;
        Comparison result = Worst(one);
        if (!isAnsi && one.Wide?.Invoke() is { } wide && Worst(wide) is var better && better.Result != result.Result)
        {
            bool isWide = Severity(better) < Severity(result);
            result = Undecided(Sentences(DoubtAboutText(one.Name, wide.Name, isWide), (isWide ? better : result).Reason)!);
        }

        return compared[key] = result;

        Comparison Worst(AbiStruct native)
        {
            Property layout = CompareLayouts("", native, other, pointerSize, comparison.Pointer, null);
            Comparison worst = new(layout.Result, layout.Reason);
            foreach (var (offset, wanted, found, difference) in CompareFields(image, native, other, pointerSize, isInput))
            {
                if (Severity(difference) > Severity(worst))
                    worst = new(difference.Result, Sentences(FormattableString.Invariant($"At byte {offset}, Windows has {wanted.Name}, and the code has {found.Name}."), difference.Reason, HintOf(found)));
            }

            foreach (var (offset, expected, actual, result, reason) in worst.Result == "failed" ? [] : MovedFields(native, other, pointerSize))
            {
                Comparison moved = new(result, Sentences(FormattableString.Invariant($"At byte {offset}, Windows has {expected ?? "no field"}, and the code has {actual}."), reason));
                if (Severity(moved) > Severity(worst))
                    worst = moved;
            }

            return worst;
        }
    }

    // Two fields of the same size can change places, and the bytes do not show it. Only their names do. A single name can be the same
    // by accident. But it is no coincidence if several have changed places among each other, or have moved by the same distance.
    private static IEnumerable<(long Offset, string? Native, string Managed, string Result, string Reason)> MovedFields(AbiStruct native, AbiStruct managed, int pointerSize)
    {
        int size = PointerSizes(pointerSize)[^1];
        if (managed.IsBuiltIn || native.Layout(size) is not { } expected || managed.Layout(size) is not { } actual)
            return [];

        HashSet<string> stated = PlainNames(actual);
        var names = expected.Names.Where(field => !Invented.IsMatch(field.Name.Full)).ToLookup(field => (field.Offset, field.Size));
        var own = actual.Names.ToLookup(field => (field.Offset, field.Size), field => field.Name);
        var moved = new Dictionary<(long Offset, long Size), (FieldName Name, NamedField[] Places)>();
        foreach (var field in actual.Names.Where(field => !Reserved.IsMatch(field.Name.Plain)))
        {
            // A name that the code also has in the right place has not moved from there.
            var places = names.Where(place => place.Key.Size == field.Size).SelectMany(place => place).Where(other => IsSameField(other.Name, field.Name, stated) && !IsRight(other))
                .ToLookup(other => other.Name.Plain == field.Name.Plain);
            if (places.Count != 0 && !names[(field.Offset, field.Size)].Any(other => IsSameField(other.Name, field.Name, stated)))
                moved.TryAdd((field.Offset, field.Size), (field.Name, [.. places[places.Contains(true)]]));
        }

        ILookup<long, NamedField> distances = moved.SelectMany(field => field.Value.Places, (field, place) => (Distance: place.Offset - field.Key.Offset, Place: place)).ToLookup(field => field.Distance, field => field.Place);
        return moved.Select(field =>
        {
            var ((offset, length), (name, places)) = field;
            // X can be short for tiltX, also if Windows has x somewhere else.
            bool isShort = names[(offset, length)].Any(other => other.Name.Plain.EndsWith(name.Plain, StringComparison.Ordinal));
            long? sure = LeadsBack(offset, length) ?? (isShort ? null : places.FirstOrDefault(place => IsCertain(place.Offset - offset))?.Offset);
            return (offset, names[(offset, length)].FirstOrDefault()?.Name.Full, name.Full, sure is null ? "incomplete" : "failed", FormattableString.Invariant($"Windows has {name.Full} at byte {sure ?? places[0].Offset}."));
        });

        bool IsRight(NamedField native) => own[(native.Offset, native.Size)].Any(mine => IsSameField(native.Name, mine, stated));

        // Two names are enough. But those inside of a struct such as POINT or RECT go together, and many structs have them. Without
        // a third one, they count like a single name.
        bool IsCertain(long distance) => distances[distance].GroupBy(place => place.Group, place => place.Name.Plain)
            .Sum(group => group.Distinct().Count() is var count && group.Key is null ? count : count > 2 ? 2 : 1) > 1;

        // The next place on the way from name to name that ends where it has begun, or null if there is no such way.
        long? LeadsBack(long start, long length)
        {
            foreach (long first in moved[(start, length)].Places.Select(place => place.Offset))
            {
                var seen = new HashSet<long>();
                var open = new Stack<long>([first]);
                while (open.TryPop(out long place))
                {
                    if (place == start)
                        return first;
                    if (seen.Add(place) && moved.TryGetValue((place, length), out var next))
                    {
                        foreach (NamedField other in next.Places)
                            open.Push(other.Offset);
                    }
                }
            }

            return null;
        }
    }

    // The metadata gives a name to a union or to a group of bits that has none.
    private static readonly Regex Invented = new("^(?:Anonymous|_bitfield)[0-9]*$", RegexOptions.CultureInvariant);

    // What nobody uses can have any name.
    private static readonly Regex Reserved = new("^.{0,4}(?:RESERVED|PADDING|PAD|UNUSED|SPARE|FILLER|DUMMY)[0-9]*$", RegexOptions.CultureInvariant);

    // C# often leaves out the small letters at the start of a name, so dwFlags is Flags there. But it means another field if the
    // code also has dwFlags.
    private static bool IsSameField(FieldName native, FieldName managed, HashSet<string> stated) => native.Plain == managed.Plain ||
        !stated.Contains(native.Plain) && (native.Short == managed.Plain || native.Plain == managed.Short);

    private static HashSet<string> PlainNames(LayoutStorage layout) => [.. layout.Names.Select(field => field.Name.Plain)];

    // Code can also have such letters where Windows has none. Some of them stand for a pointer, an array or a count of something else,
    // as in lpsz, rgdw and cch. But sizeX and dstX begin with a word, and mean another field than x.
    private static readonly Regex TypeLetters = new("^(?:_+|m_)?(?:(?:lp|pp?|rgp?|prg|c)?(?:[bdq]?w|by?|w?ch|c[bh]|cch|[nileh]|u[bcils]?|u?l[il]|ull|fl?|flt|dbl|grf|fdw|hr|hwnd|hdc|hkey|hbm|hbr|[ct]?w?sz|[bw]?str|wz|var|fn|guid|uuid|clsid|iid|ptl?|rcl?|szl|[fs]t|clr|cr|idl|unk)|" +
        "(?:l?p|pp)v?|p?rg|rgb|c[xy]?)(?=[A-Z])", RegexOptions.CultureInvariant);

    // What the fields lead to does not show in the layout: text, functions, objects and other structs. Returns only the differences.
    private IEnumerable<(long Offset, Abi Native, Abi Managed, Comparison Comparison)> CompareFields(MetadataImage image, AbiStruct native, AbiStruct managed, int pointerSize, bool isInput)
    {
        int size = PointerSizes(pointerSize)[^1];
        if (managed.IsBuiltIn || native.Layout(size) is not { } expected || managed.Layout(size) is not { } actual)
            yield break;

        HashSet<string> stated = PlainNames(actual);
        var places = expected.Types.ToLookup(field => field.Offset, field => (field.Type, field.Name));
        foreach (var (offset, type, name) in actual.Types)
        {
            Abi[] alternatives = [.. places[offset].Select(field => field.Type)];
            // A plain number claims nothing. But in a union, a character can be meant for the other half of Windows.
            if (type is AbiNumber)
            {
                if (type.Name == SingleByte && alternatives.Any(one => one.Name == SingleByte) && alternatives.FirstOrDefault(one => one.Name == WideCharacter) is { } wide)
                    yield return (offset, wide, type, Undecided("Windows has characters of two bytes and of a single byte in this place."));
                continue;
            }

            if (alternatives.Length == 0 || type is AbiPointer { Target: null })
                continue;
            // In a union, one of the alternatives has to fit. If one of them has the same name, it is the one that is meant.
            var (closest, comparison) = Closest(alternatives, type);
            if (comparison.Result == "passed" && name is not null && places[offset].Where(field => field.Name is not null && IsSameField(field.Name, name, stated)).Select(field => field.Type).ToArray() is { Length: > 0 } named &&
                Closest(named, type) is var (meant, difference) && difference.Result != "passed")
                (closest, comparison) = (meant, Undecided(Sentences(OnlyAnother(name.Full), difference.Reason)!));
            if (comparison.Result != "passed")
                yield return (offset, closest, type, comparison);
        }

        // The layout shows a wrong number, unless there is another field in the same place.
        foreach (var (offset, length, name, code, _) in actual.Names.Where(field => field.Code is not null))
        {
            if (expected.Names.Where(other => other.Offset == offset && IsSameField(other.Name, name, stated)).ToArray() is [var wanted, ..] named &&
                named.All(other => other.Code is not null && !IsSameNumber(other.Code, other.Size, code!, length)) &&
                actual.Fields.Where(field => offset <= field.Offset && field.Offset < offset + length).All(field => expected.Fields.Contains(field) || actual.Fields.Any(other => other != field && other.Overlaps(field))))
                yield return (offset, new AbiNumber(InCSharp(wanted.Code!), wanted.Code!), new AbiNumber(InCSharp(code!), code!), Undecided(OnlyAnother(name.Full)));
        }

        (Abi Native, Comparison Comparison) Closest(Abi[] alternatives, Abi type) =>
            alternatives.Select(one => (one, CompareField(image, one, type, pointerSize, isInput))).MinBy(found => (Severity(found.Item2), found.one.GetType() != type.GetType()));
        static string OnlyAnother(string name) => $"Windows has {name} here with another type. The layout does not show that, because there are several fields in this place.";
        // The code can also name only the first element of an array.
        static bool IsSameNumber(string native, long size, string managed, long length) =>
            size == length && (native[0] == 'r') == (managed[0] == 'r') || WithoutSign(native).StartsWith(WithoutSign(managed) + "[", StringComparison.Ordinal);
        static string WithoutSign(string code) => code[0] == 'i' ? "u" + code[1..] : code;
    }

    // Compares the layouts of two structs, for each size of pointers that is possible.
    private static Property CompareLayouts(string name, AbiStruct native, AbiStruct managed, int pointerSize, AbiPointer? pointer, string? hint)
    {
        if (managed.IsBuiltIn)
        {
            bool isSame = native.Name == managed.Name || managed.Name == "ComVariant" && native.Name is "VARIANT" or "PROPVARIANT";
            bool isClose = (native.Name, managed.Name) is ("PROPVARIANT", "VARIANT");
            return new(name, isSame ? "passed" : managed.IsConverted && !isClose ? "failed" : "incomplete", native.Name, managed.Name, isSame ? null
                : isClose ? "A PROPVARIANT can have a type that .NET does not convert, such as VT_LPWSTR. Then the call throws an exception."
                : Sentences(managed.IsConverted ? null : $"HAIRS knows {managed.Name} only by its name.", hint));
        }

        // The two sizes of pointers can have different results.
        var results = PointerSizes(pointerSize).Select(size => (Size: size, Expected: native.Layout(size), Actual: managed.Layout(size)))
            .Select(item => (item.Size, item.Expected, item.Actual, Comparison: CompareLayouts(native, managed, item.Expected, item.Actual, item.Size, pointer))).ToArray();
        var (shown, expected, actual, comparison) = results.MaxBy(item => Severity(item.Comparison));
        return new(name, comparison.Result, expected?.Description, actual?.Description, Sentences(comparison.Reason,
            comparison.Reason is null || results.All(item => item.Comparison.Result == comparison.Result) ? null
                : $"This is so for pointers of {(shown == 4 ? "four" : "eight")} bytes. If the code is not for them, select a platform with --platform."));
    }

    private static Comparison CompareLayouts(AbiStruct native, AbiStruct managed, LayoutStorage? expected, LayoutStorage? actual, int pointerSize, AbiPointer? pointer)
    {
        if (expected is null)
            return Undecided(native.Doubt ?? $"HAIRS cannot read the layout of {native.Name} in the metadata yet.");
        if (actual is null)
            return OpenLayout(managed, pointerSize, "layout");

        // Windows ends some structs with a list of any length, and declares only its first element.
        bool isTarget = pointer is { IsArray: false };
        if (isTarget && expected.List is var (start, element))
        {
            LayoutStorage before = expected.Until(start);
            if (actual.Size < expected.Size && CompareStorage(before with { Size = Align(start, expected.Alignment) }, actual) == "passed")
                return Undecided($"The struct leaves out the list at the end of {native.Name}. That is fine as long as Windows does not need it here.");
            // The last bytes can be there only because the size has to be even.
            long last = actual.Fields.Select(field => field.Offset + field.Size).DefaultIfEmpty().Max();
            long count = ((Align(last, expected.Alignment) == actual.Size ? last : actual.Size) - start) / element.Size;
            if (count > 1 && Repeat(element, (int)Math.Min(int.MaxValue, count)) is { } list)
            {
                expected = before with
                {
                    Size = Align(start + list.Size, expected.Alignment), Fields = [.. before.Fields, .. list.Fields.Select(field => field with { Offset = start + field.Offset })],
                };
            }
        }

        // An element in the code can stand for several in Windows, such as a RECT for two points, or the other way around.
        if (pointer is { IsArray: true } && expected.Size != actual.Size && (expected.Size < actual.Size ? (expected, actual) : (actual, expected)) is var (less, more) && more.Size % less.Size == 0 &&
            Repeat(less, (int)Math.Min(int.MaxValue, more.Size / less.Size)) is { } several && (less == expected ? CompareStorage(several, actual) : CompareStorage(expected, several)) == "passed")
            return Undecided(FormattableString.Invariant($"An element has {actual.Size} bytes in the code, and {expected.Size} in Windows. That is fine as long as the code counts those of Windows."));

        // A struct can have a field for its size, so that code for an older version still works. Then Windows also finds the next
        // one in an array. And behind a plain pointer, there can be more than the struct. Nobody reads the unused bytes after its
        // last field.
        bool canVary = isTarget || pointer is not null && native.SizeField is not null;
        if (canVary && actual.Size < expected.Size && (native.SizeField is not null || !pointer!.IsVariable) && actual.Fields.Count != 0 &&
            actual.Fields.Max(field => field.Offset + field.Size) is var end &&
            CompareStorage(expected.Until(end) with { Size = actual.Size }, actual) == "passed")
        {
            return Undecided(FormattableString.Invariant($"The struct begins like the one in Windows, but has only {actual.Size} of {expected.Size} bytes. ") + (native.SizeField is { } field
                ? $"That is fine as long as the code says so in {field}." : "That is fine as long as the memory behind it belongs to it as well."));
        }

        // Behind a pointer, more bytes than Windows knows do no harm.
        bool isLonger = canVary && actual.Size > expected.Size && expected.Fields.ToHashSet().IsSubsetOf(actual.Fields);
        string result = isLonger ? "incomplete" : CompareStorage(expected, actual);
        return new(result, result == "passed" ? expected.Fields.Any(field => !actual.Fields.Any(field.Overlaps)) ? "The code does not name every field that Windows has." : null
            : isLonger ? FormattableString.Invariant($"The struct begins like the one in Windows, but has {actual.Size} bytes instead of {expected.Size}. Some methods take a longer struct as well.")
            : expected.Size != actual.Size ? FormattableString.Invariant($"The struct has {actual.Size} bytes in the code, and {expected.Size} in Windows.")
            : Difference(expected, actual));

        // The first place where the two contradict each other, or where they only differ.
        static string? Difference(LayoutStorage expected, LayoutStorage actual)
        {
            LayoutField[] cuts = [.. Cuts(expected, actual)];
            var (offset, native, managed) = (cuts.Length != 0 ? cuts : actual.Fields.Except(expected.Fields)).Select(field => (field.Offset, Native: At(expected, field.Offset), Managed: (LayoutField?)field))
                .Concat(cuts.Length != 0 ? [] : LeftOut(expected, actual).Select(field => (field.Offset, Native: (LayoutField?)field, Managed: At(actual, field.Offset)))).MinBy(place => place.Offset);
            string wanted = Name(native), found = Name(managed);
            bool readsMore = native is not null && managed is { } field && !BytesOf(expected.Fields).IsSupersetOf(BytesOf([field]));
            return Sentences(wanted == found ? FormattableString.Invariant($"At byte {offset}, the code has {found}, and Windows has one at byte {native?.Offset}.")
                : FormattableString.Invariant($"At byte {offset}, Windows has {wanted}, and the code has {found}."), readsMore ? "Some of these bytes are unused in Windows, so they can have any content." : null,
                actual.Types.Where(field => field.Offset == offset).Select(field => field.Type.Hint).FirstOrDefault());

            static LayoutField? At(LayoutStorage layout, long offset) => layout.Fields.Where(field => field.Offset <= offset && offset < field.Offset + field.Size).Cast<LayoutField?>().FirstOrDefault();

            static string Name(LayoutField? field) => field switch
            {
                null => "no field",
                { Kind: LayoutKind.Pointer } => "a pointer",
                { Kind: LayoutKind.Float, Size: 4 } => "a float",
                { Kind: LayoutKind.Float } => "a double",
                { Size: 1 } => "a single byte",
                { Size: var size } => FormattableString.Invariant($"a number of {size} bytes"),
            };
        }
    }

    // Why HAIRS cannot tell the layout of a C# struct. If the runtime refuses a field, the call never works.
    private static Comparison OpenLayout(AbiStruct structure, int pointerSize, string what) => structure.Doubt is { } doubt ? Undecided(doubt)
        : structure.Problem?.Invoke(pointerSize) is not var (field, type) ? Undecided($"HAIRS cannot tell the {what} of {structure.Name}." +
            (what == "layout" ? " It reads only structs of the project whose fields are numbers, pointers, text, arrays of a fixed length or such structs." : ""))
        : type.IsRefused ? new("failed", $".NET cannot hand over {structure.Name} because of its field {field}. {type.Reason}")
        : Undecided($"HAIRS cannot tell the {what} of {structure.Name} because of its field {field}. {type.Reason}");

    // The first field that leaves the layout of a struct open. It can be in a struct inside of this one.
    private static (string Field, AbiUnknown Type)? ProblemOf(ITypeSymbol type, int pointerSize, Marshalling marshalling)
    {
        if (marshalling.Depth >= DeepestLayout || type.DeclaringSyntaxReferences.Length == 0)
            return null;
        if (MisplacedObject(type, pointerSize) is var (misplaced, reason))
            return ($"{type.Name}.{misplaced.Name}", new(type.Name, reason) { IsRefused = true });
        foreach (IFieldSymbol field in type.GetMembers().OfType<IFieldSymbol>().Where(field => !field.IsStatic))
        {
            Abi read = FieldOf(type, field, marshalling);
            string name = $"{type.Name}.{NameOf(field)}";
            if ((read is AbiArray { Element: var element } ? element : read) is var single && single is AbiUnknown unknown)
                return (name, unknown);
            if (single is AbiStruct inner && inner.Layout(pointerSize) is null)
                return inner.Doubt is { } doubt ? (name, new(inner.Name, doubt)) : inner.Problem?.Invoke(pointerSize) ?? (name, new(inner.Name, $"HAIRS cannot tell the layout of {inner.Name}."));
        }

        return null;
    }

    // An object needs a place of its own, where a pointer can be. Otherwise, .NET does not even load the type.
    private static (IFieldSymbol Field, string Reason)? MisplacedObject(ITypeSymbol type, int pointerSize)
    {
        var places = PlacesOf(type, pointerSize, isInner: false).ToArray();
        foreach (var (field, offset, size, _) in places.Where(place => place.IsObject))
        {
            if (offset % pointerSize != 0)
                return (field, FormattableString.Invariant($"An object cannot be at byte {offset}, because that is no multiple of {pointerSize}."));
            if (places.FirstOrDefault(other => !other.IsObject && other.Offset < offset + size && offset < other.Offset + other.Size).Field is { } other)
                return (field, $"An object cannot share its place with a number, as it does with {other.Name}.");
        }

        return null;
    }

    // Where a type has objects and numbers in the memory of .NET. Without offsets, the objects come first there, and structs with
    // objects last. A type that HAIRS does not find can be anything.
    private static IEnumerable<(IFieldSymbol Field, long Offset, long Size, bool IsObject)> PlacesOf(ITypeSymbol type, int pointerSize, bool isInner)
    {
        long next = 0;
        foreach (IFieldSymbol field in type.GetMembers().OfType<IFieldSymbol>().Where(field => !field.IsStatic).OrderByDescending(field => field.Type.IsReferenceType))
        {
            if (field.Type is { TypeKind: TypeKind.Error } or INamedTypeSymbol { TypeArguments: [{ TypeKind: TypeKind.Error }] })
                continue;
            int? stated = InteropAttribute(field.GetAttributes(), "FieldOffsetAttribute")?.ConstructorArguments is [var position] ? NumberOf(position) : null;
            if (field.Type is { IsReferenceType: false, IsUnmanagedType: false })
            {
                foreach (var (_, offset, room, isObject) in isInner || stated is null ? [] : PlacesOf(field.Type, pointerSize, isInner: true))
                    yield return (field, stated!.Value + offset, room, isObject);
                continue;
            }

            long size = field.Type.IsReferenceType ? pointerSize : StorageOf(FieldOf(type, field, Untouched), pointerSize)?.Size ?? 0;
            yield return (field, stated ?? next, size, field.Type.IsReferenceType);
            next += size;
        }
    }

    // The compiler makes the field of a property, and of a parameter that a method uses. The latter comes first in the struct.
    private static string NameOf(IFieldSymbol field) => (field.AssociatedSymbol ?? field).Name is var name && name.StartsWith('<') && name.IndexOf('>') is > 1 and var end ? name[1..end] : field.AssociatedSymbol?.Name ?? name;

    private static string? LostInStruct(ITypeSymbol type) =>
        LostIn(type.GetMembers().OfType<IFieldSymbol>().SelectMany(field => field.GetAttributes()).Concat(type.GetAttributes()), "StructLayout", "FieldOffset", "MarshalAs", "InlineArray");

    // .NET orders the fields of a tuple by itself, and those of a struct that asks for it.
    private static bool IsAuto(ITypeSymbol type) => type.IsTupleType || type.TypeKind is TypeKind.Struct && LayoutOf(type)?.ConstructorArguments is [var kind] && NumberOf(kind) == 3;

    private static AttributeData? LayoutOf(ITypeSymbol type) => InteropAttribute(type.GetAttributes(), "StructLayoutAttribute");

    private static AttributeData? InlineLength(ITypeSymbol type) =>
        type.GetAttributes().FirstOrDefault(attribute => attribute.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.InlineArrayAttribute");

    // What a field becomes. The runtime can convert it, and then the CharSet of the struct counts. Anybody else takes it as it is.
    private static Abi FieldOf(ITypeSymbol type, IFieldSymbol field, Marshalling marshalling)
    {
        bool isUnicode = IsUnicode(NumberOf(LayoutOf(type), "CharSet") ?? DefaultCharSet(type.ContainingModule));
        Marshalling within = (marshalling.IsBuiltIn ? new Marshalling(isUnicode ? "PWSTR" : "PSTR", Rules.Field) : marshalling.IsDisabled ? Disabled : Untouched) with { Depth = marshalling.Depth + 1 };
        if (field is not { IsFixedSizeBuffer: true, Type: IPointerTypeSymbol { PointedAtType: var item } })
            return ManagedType(field.Type, field.GetAttributes(), within);

        // The runtime converts only the first element of a fixed buffer. It leaves all of them alone if there is nothing to convert.
        if (marshalling.IsBuiltIn && (item.SpecialType is SpecialType.System_Boolean || item.SpecialType is SpecialType.System_Char && !isUnicode))
            return new AbiUnknown(item.Name, "The runtime cannot convert the elements of a fixed buffer.");
        return new AbiArray(ManagedType(item, [], within with { Text = null, Rules = Rules.None }), field.FixedSize);
    }

    // .NET has buffers for 2 to 16 elements, such as InlineArray16 with bytes in it.
    private static (ITypeSymbol Item, int Count)? BufferOf(ITypeSymbol type) =>
        type is INamedTypeSymbol { TypeArguments: [var item], DeclaringSyntaxReferences.Length: 0 } && type.ContainingNamespace?.ToDisplayString() == "System.Runtime.CompilerServices" &&
        type.Name.StartsWith("InlineArray", StringComparison.Ordinal) && int.TryParse(type.Name["InlineArray".Length..], NumberStyles.None, CultureInfo.InvariantCulture, out int count) ? (item, count) : null;

    /// <summary>The layout of a C# type, or null if HAIRS cannot tell it.</summary>
    /// <param name="marshalling">Who hands it over.</param>
    private static LayoutStorage? Layout(ITypeSymbol type, int pointerSize, Marshalling marshalling)
    {
        // A struct of the framework comes without its private fields, and fields in several parts of a type have no order.
        if (marshalling.Depth >= DeepestLayout || type is not INamedTypeSymbol { TypeKind: TypeKind.Struct or TypeKind.Class, IsRefLikeType: false } named || named.TypeArguments.Any(argument => argument.TypeKind is TypeKind.TypeParameter) ||
            type.TypeKind is TypeKind.Class && type.BaseType?.SpecialType is not SpecialType.System_Object || type.DeclaringSyntaxReferences.Length == 0 ||
            type.DeclaringSyntaxReferences.Length > 1 && type.GetMembers().OfType<IFieldSymbol>().Where(field => !field.IsStatic).Select(PartOf).Distinct().Count() > 1 ||
            type.GetMembers().OfType<IEventSymbol>().Any(member => !member.IsStatic) || LostInStruct(type) is not null)
            return null;

        if (IsAuto(type))
            return null;
        const int sequential = 0, explicitly = 2;
        AttributeData? layout = LayoutOf(type), inline = InlineLength(type);
        int? kind = layout is null && type.TypeKind is TypeKind.Struct ? sequential : layout is null ? null : layout.ConstructorArguments is [var value] ? NumberOf(value) : null;
        if (kind is not (sequential or explicitly))
            return null;

        var fields = new List<(long? Offset, LayoutStorage Storage, FieldName? Name)>();
        foreach (IFieldSymbol field in type.GetMembers().OfType<IFieldSymbol>().Where(field => !field.IsStatic))
        {
            int? offset = kind == explicitly && InteropAttribute(field.GetAttributes(), "FieldOffsetAttribute")?.ConstructorArguments is [var position] ? NumberOf(position) : null;
            if (kind == explicitly && offset is null || StorageOf(FieldOf(type, field, marshalling), pointerSize) is not { } storage)
                return null;
            string name = NameOf(field);
            fields.Add((offset, storage, new(name, Plain(TypeLetters.Replace(name, "")))));
        }

        if (kind == explicitly && MisplacedObject(type, pointerSize) is not null)
            return null;
        // What a handle or a number calls its only field says nothing about the place where it is used.
        if (kind != explicitly && fields is [var wrapped])
            fields = [wrapped with { Name = null }];
        if (inline is not null)
            return fields is [var (_, item, _)] && inline.ConstructorArguments is [var length] && NumberOf(length) is { } count ? Repeat(item, count) : null;
        return Layout(kind == explicitly, NumberOf(layout, "Pack") ?? 0, NumberOf(layout, "Size") ?? 0, fields, pointerSize);

        // A property or a parameter can stand for the field.
        static SyntaxNode? PartOf(IFieldSymbol field) => (field.AssociatedSymbol ?? field).DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax().FirstAncestorOrSelf<TypeDeclarationSyntax>();
    }

    private static LayoutStorage? StorageOf(string[] fields, int pointerSize) =>
        Layout(false, 0, 0, [.. fields.Select(code => ((long?)null, StorageOf(new AbiNumber(code, code), pointerSize)!, (FieldName?)null))], pointerSize);

    // What a field takes up, or null if HAIRS cannot tell it.
    private static LayoutStorage? StorageOf(Abi abi, int pointerSize) => abi switch
    {
        AbiUnknown or AbiNumber { Code: "void" } => null,
        AbiNumber { Code: not ("intptr" or "uintptr") } number => NumberStorage(number.Code) with { Types = number.Hint is null && number.Name is not (SingleByte or WideCharacter) ? [] : [(0, number, null)] },
        AbiStruct value => value.Layout(pointerSize),
        AbiArray array => StorageOf(array.Element, pointerSize) is { } element ? Repeat(element, array.Count) : null,
        _ => PointerStorage(pointerSize) with { Types = [(0, abi, null)] },
    };

    // An array in a struct takes up what its elements do, one after the other.
    private static LayoutStorage? Repeat(LayoutStorage element, int count)
    {
        const long most = 4096;
        // The names in the first elements say as much as those in all of them.
        const int named = 8;
        if (count <= 0 || element.Fields.Count * (long)count > most)
            return null;
        long[] starts = [.. Enumerable.Range(0, count).Select(index => index * element.Size)];
        // One of several characters says as much as all of them.
        var types = element.Types.ToLookup(field => field.Type is AbiNumber);
        return new(FormattableString.Invariant($"{element.Description}[{count}]"), element.Size * count, element.Alignment,
            [.. starts.SelectMany(start => element.Fields.Select(field => field with { Offset = start + field.Offset }))])
        {
            Stated = [.. starts.SelectMany(start => element.Stated.Select(part => (start + part.Offset, part.Size)))],
            Types = [.. types[true], .. starts.SelectMany(start => types[false].Select(field => field with { Offset = start + field.Offset }))],
            Names = [.. starts.Take(named).SelectMany(start => element.Names.Select(field => field with { Offset = start + field.Offset }))],
        };
    }
}
