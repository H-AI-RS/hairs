// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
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
        return [found[0] with { Result = "incomplete", Reason = Sentences(DoubtAboutText(native, wide, isWide), found[0].Reason) }, .. found.Skip(1)];

        List<Property> Compare(AbiStruct native) =>
        [
            CompareLayouts(name, native, managed, pointerSize, pointer, hint),
            // A union can have several fields in one place.
            .. CompareFields(image, native, managed, pointerSize, isInput).GroupBy(field => field.Offset).Select(fields => fields.MaxBy(field => Severity(field.Comparison)))
                .Select(field => new Property(FormattableString.Invariant($"{name}[{field.Offset}]"), field.Comparison.Result, field.Native.Name, field.Managed.Name,
                    Sentences(field.Comparison.Reason, HintOf(field.Managed)))),
        ];
    }

    // The metadata does not say which of the two structs a function without a letter takes.
    private static string DoubtAboutText(AbiStruct native, AbiStruct wide, bool isWide) =>
        $"The metadata has {native.Name} here, and the code fits {(isWide ? wide.Name : "only that one")}. The metadata often names the struct for ANSI text, also where Windows takes {wide.Name}.";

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
            result = Undecided(Sentences(DoubtAboutText(one, wide, isWide), (isWide ? better : result).Reason)!);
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

            return worst;
        }
    }

    // What the fields lead to does not show in the layout: text, functions, objects and other structs. Returns only the differences.
    private IEnumerable<(long Offset, Abi Native, Abi Managed, Comparison Comparison)> CompareFields(MetadataImage image, AbiStruct native, AbiStruct managed, int pointerSize, bool isInput)
    {
        int size = PointerSizes(pointerSize)[^1];
        if (managed.IsBuiltIn || native.Layout(size) is not { } expected || managed.Layout(size) is not { } actual)
            yield break;

        ILookup<long, Abi> places = expected.Types.ToLookup(field => field.Offset, field => field.Type);
        foreach (var (offset, type) in actual.Types)
        {
            Abi[] alternatives = [.. places[offset]];
            // A plain number claims nothing. But in a union, a character can be meant for the other half of Windows.
            if (type is AbiNumber)
            {
                if (type.Name == SingleByte && alternatives.Any(one => one.Name == SingleByte) && alternatives.FirstOrDefault(one => one.Name == WideCharacter) is { } wide)
                    yield return (offset, wide, type, Undecided("Windows has characters of two bytes and of a single byte in this place."));
                continue;
            }

            if (alternatives.Length == 0 || type is AbiPointer { Target: null })
                continue;
            // In a union, one of the alternatives has to fit.
            var (closest, comparison) = alternatives.Select(one => (one, CompareField(image, one, type, pointerSize, isInput))).MinBy(found => (Severity(found.Item2), found.one.GetType() != type.GetType()));
            if (comparison.Result != "passed")
                yield return (offset, closest, type, comparison);
        }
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
        if (isTarget && expected.List is var (start, element) && expected.Size != actual.Size)
        {
            var before = expected with { Fields = [.. expected.Fields.Where(field => field.Offset < start)] };
            if (actual.Size < expected.Size && CompareStorage(before with { Size = Align(start, expected.Alignment) }, actual) == "passed")
                return Undecided($"The struct leaves out the list at the end of {native.Name}. That is fine as long as Windows does not need it here.");
            if (actual.Size > expected.Size && Repeat(element, (int)Math.Min(int.MaxValue, (actual.Size - start) / element.Size)) is { } list)
            {
                expected = before with
                {
                    Size = Align(start + list.Size, expected.Alignment), Fields = [.. before.Fields, .. list.Fields.Select(field => field with { Offset = start + field.Offset })],
                };
            }
        }

        // A struct can have a field for its size, so that code for an older version still works. And behind a plain pointer, there
        // can be more than the struct. Nobody reads the unused bytes after its last field.
        if (isTarget && actual.Size < expected.Size && (native.SizeField is not null || !pointer!.IsVariable) && actual.Fields.Count != 0 &&
            actual.Fields.Max(field => field.Offset + field.Size) is var end &&
            CompareStorage(expected with { Size = actual.Size, Fields = [.. expected.Fields.Where(field => field.Offset < end)] }, actual) == "passed")
        {
            return Undecided(FormattableString.Invariant($"The struct begins like the one in Windows, but has only {actual.Size} of {expected.Size} bytes. ") + (native.SizeField is { } field
                ? $"That is fine as long as the code says so in {field}." : "That is fine as long as the memory behind it belongs to it as well."));
        }

        // Behind a pointer, more bytes than Windows knows do no harm.
        bool isLonger = isTarget && actual.Size > expected.Size && expected.Fields.ToHashSet().IsSubsetOf(actual.Fields);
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
            return Sentences(wanted == found ? FormattableString.Invariant($"At byte {offset}, the code has {found}, and Windows has one at byte {native?.Offset}.")
                : FormattableString.Invariant($"At byte {offset}, Windows has {wanted}, and the code has {found}."),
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
            string name = $"{type.Name}.{(field.AssociatedSymbol ?? field).Name}";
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

    private static AttributeData? LayoutOf(ITypeSymbol type) => InteropAttribute(type.GetAttributes(), "StructLayoutAttribute");

    private static AttributeData? InlineLength(ITypeSymbol type) =>
        type.GetAttributes().FirstOrDefault(attribute => attribute.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.InlineArrayAttribute");

    // What a field becomes. The runtime can convert it, and then the CharSet of the struct counts. Anybody else takes it as it is.
    private static Abi FieldOf(ITypeSymbol type, IFieldSymbol field, Marshalling marshalling)
    {
        bool isUnicode = IsUnicode(NumberOf(LayoutOf(type), "CharSet") ?? DefaultCharSet(type.ContainingModule));
        Marshalling within = (marshalling.IsBuiltIn ? new Marshalling(isUnicode ? "PWSTR" : "PSTR", Rules.Field) : marshalling.IsDisabled ? Disabled : Untouched) with { Depth = marshalling.Depth + 1 };
        if (!field.IsFixedSizeBuffer && InlineLength(type) is null)
            return ManagedType(field.Type, field.GetAttributes(), within);

        // The runtime cannot convert the elements of a fixed buffer. It leaves them alone only if there is nothing to convert.
        ITypeSymbol item = field is { IsFixedSizeBuffer: true, Type: IPointerTypeSymbol { PointedAtType: var element } } ? element : field.Type;
        if (marshalling.IsBuiltIn && (item.SpecialType is SpecialType.System_Boolean || item.SpecialType is SpecialType.System_Char && !isUnicode))
            return new AbiUnknown(item.Name, "The runtime cannot convert the elements of a fixed buffer.");
        Abi one = ManagedType(item, [], within with { Text = null, Rules = Rules.None });
        return field.IsFixedSizeBuffer ? new AbiArray(one, field.FixedSize) : one;
    }

    /// <summary>The layout of a C# type, or null if HAIRS cannot tell it.</summary>
    /// <param name="marshalling">Who hands it over.</param>
    private static LayoutStorage? Layout(ITypeSymbol type, int pointerSize, Marshalling marshalling)
    {
        // A struct of the framework comes without its private fields, and fields in several parts of a type have no order.
        if (marshalling.Depth >= DeepestLayout || type is not INamedTypeSymbol { TypeKind: TypeKind.Struct or TypeKind.Class, IsGenericType: false, IsRefLikeType: false } ||
            type.TypeKind is TypeKind.Class && type.BaseType?.SpecialType is not SpecialType.System_Object || type.DeclaringSyntaxReferences.Length == 0 ||
            type.DeclaringSyntaxReferences.Length > 1 && type.GetMembers().OfType<IFieldSymbol>().Where(field => !field.IsStatic).Select(PartOf).Distinct().Count() > 1 ||
            type.GetMembers().OfType<IEventSymbol>().Any(member => !member.IsStatic) ||
            type.GetMembers().OfType<IFieldSymbol>().SelectMany(field => field.GetAttributes()).Concat(type.GetAttributes()).Select(MissingName)
                .Any(name => name is "StructLayout" or "FieldOffset" or "MarshalAs" or "InlineArray"))
            return null;

        const int sequential = 0, explicitly = 2;
        AttributeData? layout = LayoutOf(type), inline = InlineLength(type);
        int? kind = layout is null && type.TypeKind is TypeKind.Struct ? sequential : layout is null ? null : layout.ConstructorArguments is [var value] ? NumberOf(value) : null;
        if (kind is not (sequential or explicitly))
            return null;

        var fields = new List<(long? Offset, LayoutStorage Storage)>();
        foreach (IFieldSymbol field in type.GetMembers().OfType<IFieldSymbol>().Where(field => !field.IsStatic))
        {
            int? offset = kind == explicitly && InteropAttribute(field.GetAttributes(), "FieldOffsetAttribute")?.ConstructorArguments is [var position] ? NumberOf(position) : null;
            if (kind == explicitly && offset is null || StorageOf(FieldOf(type, field, marshalling), pointerSize) is not { } storage)
                return null;
            fields.Add((offset, storage));
        }

        if (kind == explicitly && MisplacedObject(type, pointerSize) is not null)
            return null;
        if (inline is not null)
            return fields is [var (_, item)] && inline.ConstructorArguments is [var length] && NumberOf(length) is { } count ? Repeat(item, count) : null;
        return Layout(kind == explicitly, NumberOf(layout, "Pack") ?? 0, NumberOf(layout, "Size") ?? 0, fields, pointerSize);

        // A property or a parameter can stand for the field.
        static SyntaxNode? PartOf(IFieldSymbol field) => (field.AssociatedSymbol ?? field).DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax().FirstAncestorOrSelf<TypeDeclarationSyntax>();
    }

    private static LayoutStorage? StorageOf(string[] fields, int pointerSize) =>
        Layout(false, 0, 0, [.. fields.Select(code => ((long?)null, StorageOf(new AbiNumber(code, code), pointerSize)!))], pointerSize);

    // What a field takes up, or null if HAIRS cannot tell it.
    private static LayoutStorage? StorageOf(Abi abi, int pointerSize) => abi switch
    {
        AbiUnknown or AbiNumber { Code: "void" } => null,
        AbiNumber { Code: not ("intptr" or "uintptr") } number => NumberStorage(number.Code) with { Types = number.Hint is null && number.Name is not (SingleByte or WideCharacter) ? [] : [(0, number)] },
        AbiStruct value => value.Layout(pointerSize),
        AbiArray array => StorageOf(array.Element, pointerSize) is { } element ? Repeat(element, array.Count) : null,
        _ => PointerStorage(pointerSize) with { Types = [(0, abi)] },
    };

    // An array in a struct takes up what its elements do, one after the other.
    private static LayoutStorage? Repeat(LayoutStorage element, int count)
    {
        const long most = 4096;
        if (count <= 0 || element.Fields.Count * (long)count > most)
            return null;
        long[] starts = [.. Enumerable.Range(0, count).Select(index => index * element.Size)];
        // One of several characters says as much as all of them.
        var types = element.Types.ToLookup(field => field.Type is AbiNumber);
        return new(FormattableString.Invariant($"{element.Description}[{count}]"), element.Size * count, element.Alignment,
            [.. starts.SelectMany(start => element.Fields.Select(field => field with { Offset = start + field.Offset }))])
        {
            Stated = [.. starts.SelectMany(start => element.Stated.Select(part => (start + part.Offset, part.Size)))],
            Types = [.. types[true], .. starts.SelectMany(start => types[false].Select(field => (start + field.Offset, field.Type)))],
        };
    }
}
