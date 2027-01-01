// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using Microsoft.CodeAnalysis;

namespace Hairs.Cli.Assurance;

/// <summary>
/// What C# and Windows hand over in one place, read from the symbols of the compiler and from the metadata. First the bytes
/// have to agree, and then what they mean. The two contradict each other only if they cannot both be true.
/// </summary>
internal sealed partial class Win32PInvoke
{
    /// <param name="Name">The type for a person, in the way the metadata writes it.</param>
    private abstract record Abi(string Name)
    {
        /// <summary>What .NET does by itself here, because nobody can see it in the code. Null if there is nothing to say.</summary>
        internal string? Hint { get; init; }
    }

    private static string? HintOf(Abi abi) => abi.Hint ?? (abi is AbiPointer { Target: { } target } ? HintOf(target) : null);

    /// <summary>A number, an enum, a handle or nothing at all.</summary>
    /// <param name="Code">What it takes up, such as u4, intptr or void.</param>
    private sealed record AbiNumber(string Name, string Code) : Abi(Name)
    {
        /// <summary>Whether .NET makes a bool or an exception of it, so that the meaning of the number counts as well.</summary>
        internal bool IsConverted { get; init; }

        /// <summary>Whether it stands for memory of any content.</summary>
        internal bool IsRaw => Name is "byte" or "sbyte";
    }

    /// <summary>A pointer to text: BSTR, PWSTR or PSTR.</summary>
    private sealed record AbiText(string Name) : Abi(Name);

    /// <param name="Target">What the pointer leads to, or null if nobody says.</param>
    private sealed record AbiPointer(Abi? Target) : Abi((Target?.Name ?? "void") + "*")
    {
        internal bool IsArray { get; init; }
    }

    /// <summary>A pointer to a COM object.</summary>
    /// <param name="Id">The interface that the pointer is for, or null if nobody says.</param>
    private sealed record AbiObject(string Interface, Guid? Id) : Abi(Interface + "*");

    /// <param name="Layout">The layout for a size of pointers. It is null if HAIRS cannot tell it.</param>
    private sealed record AbiStruct(string Name, Func<int, LayoutStorage?> Layout) : Abi(Name)
    {
        /// <summary>Whether it comes from .NET, so that its name is enough.</summary>
        internal bool IsBuiltIn { get; init; }

        /// <summary>Whether .NET makes it of an array or of an object.</summary>
        internal bool IsConverted { get; init; }
    }

    /// <summary>A pointer to a function.</summary>
    private sealed record AbiCallback(string Name) : Abi(Name);

    /// <param name="Reason">Why HAIRS cannot tell what is handed over.</param>
    private sealed record AbiUnknown(string Name, string Reason) : Abi(Name);

    private const string GuidName = "System.Guid";
    private const string InteropName = "System.Runtime.InteropServices.";
    private static readonly Guid IUnknownId = new("00000000-0000-0000-c000-000000000046");
    private static readonly Guid IDispatchId = new("00020400-0000-0000-c000-000000000046");

    /// <summary>Reads the types in the signatures of the metadata.</summary>
    private sealed class NativeTypes(MetadataImage image) : ISignatureTypeProvider<Abi, object?>
    {
        public Abi GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode == PrimitiveTypeCode.Char ? new AbiNumber("wchar_t", "u2")
            : Scalar((SignatureTypeCode)typeCode) is { } scalar ? new AbiNumber(InCSharp(scalar), scalar) : Unknown(typeCode.ToString());

        public Abi GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => Read(reader.GetTypeDefinition(handle));

        public Abi GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            if (image.ResolveLocalType(handle) is { } type)
                return Read(type);
            TypeReference reference = reader.GetTypeReference(handle);
            string name = reader.GetString(reference.Name);
            return image.IsGuid(handle) ? new AbiStruct(name, static _ => GuidStorage)
                : new AbiUnknown(name, $"The metadata has no single definition of {reader.GetString(reference.Namespace)}.{name}.");
        }

        public Abi GetPointerType(Abi elementType) => new AbiPointer(elementType is AbiNumber { Code: "void" } ? null : elementType);

        public Abi GetFunctionPointerType(MethodSignature<Abi> signature) => new AbiCallback("function pointer");
        public Abi GetModifiedType(Abi modifier, Abi unmodifiedType, bool isRequired) => unmodifiedType;
        public Abi GetPinnedType(Abi elementType) => elementType;
        public Abi GetArrayType(Abi elementType, ArrayShape shape) => Unknown(elementType.Name + "[]");
        public Abi GetSZArrayType(Abi elementType) => Unknown(elementType.Name + "[]");
        public Abi GetByReferenceType(Abi elementType) => Unknown(elementType.Name + "&");
        public Abi GetGenericInstantiation(Abi genericType, ImmutableArray<Abi> typeArguments) => Unknown(genericType.Name);
        public Abi GetGenericMethodParameter(object? genericContext, int index) => Unknown("generic");
        public Abi GetGenericTypeParameter(object? genericContext, int index) => Unknown("generic");
        public Abi GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) => Unknown("generic");

        private Abi Read(TypeDefinition type)
        {
            MetadataReader reader = image.Reader;
            string name = reader.GetString(type.Name);
            if (type.Attributes.HasFlag(TypeAttributes.Interface))
                return new AbiObject(name, ReadGuid(reader, type.GetCustomAttributes()));
            if (IsBasedOn(reader, type, "Enum"))
                return EnumStorage(reader, type) is { } storage ? new AbiNumber(name, storage) : Unknown(name);
            if (IsBasedOn(reader, type, "MulticastDelegate"))
                return new AbiCallback(name);
            if (!IsBasedOn(reader, type, "ValueType"))
                return Unknown(name);
            if (FullName(reader, type) is "Windows.Win32.Foundation.BSTR" or "Windows.Win32.Foundation.PWSTR" or "Windows.Win32.Foundation.PSTR")
                return new AbiText(name);

            // HRESULT, BOOL and HWND are structs only in the metadata. In C, they are what their field has.
            if (new[] { "NativeTypedefAttribute", "MetadataTypedefAttribute" }.Any(attribute => AttributeValue(reader, type.GetCustomAttributes(), Annotations, attribute) is not null) &&
                type.GetFields().Select(reader.GetFieldDefinition).Where(field => !field.Attributes.HasFlag(FieldAttributes.Static)).ToArray() is [var only])
            {
                return only.DecodeSignature(this, null) switch
                {
                    AbiNumber number => number with { Name = name },
                    AbiPointer or AbiObject or AbiText => new AbiNumber(name, "intptr"),
                    _ => Unknown(name),
                };
            }

            return new AbiStruct(name, size => Layout(image, type, size));
        }

        private static AbiUnknown Unknown(string name) => new(name, $"HAIRS cannot read the type {name} of the metadata.");
    }

    /// <summary>What .NET does with a type if no attribute says more.</summary>
    /// <param name="Text">What a string becomes: BSTR, PWSTR or PSTR. Null if the code has to say it.</param>
    /// <param name="IsBuiltIn">Whether the runtime does it, as for ComImport, and not the source generator.</param>
    /// <param name="IsRaw">Whether nothing is converted, as behind a pointer of C#.</param>
    /// <param name="IsCustom">Whether the code names a marshaller for strings that HAIRS does not know.</param>
    private sealed record Marshalling(string? Text, bool IsBuiltIn = false, bool IsRaw = false, bool IsCustom = false);

    // The numbers of System.Runtime.InteropServices.UnmanagedType.
    private enum Form
    {
        Bool = 2, I1 = 3, U1 = 4, I2 = 5, U2 = 6, I4 = 7, U4 = 8, I8 = 9, U8 = 10, R4 = 11, R8 = 12, BStr = 19, LPStr = 20, LPWStr = 21, LPTStr = 22,
        IUnknown = 25, IDispatch = 26, Struct = 27, Interface = 28, SafeArray = 29, SysInt = 31, SysUInt = 32, TBStr = 36, VariantBool = 37,
        FunctionPtr = 38, LPArray = 42, LPStruct = 43, Error = 45, LPUTF8Str = 48,
    }

    /// <summary>What a C# type becomes on its way to Windows. The rules for ComImport are those of the runtime (mlinfo.cpp).</summary>
    /// <param name="attributes">The attributes of the parameter or of the return value.</param>
    /// <param name="element">For an element of an array, what MarshalAs says about it.</param>
    /// <param name="depth">0 for the type of the parameter itself, and 1 for the elements if it is an array.</param>
    private static Abi ManagedType(ITypeSymbol type, ImmutableArray<AttributeData> attributes, Marshalling marshalling, Form? element = null, int depth = 0)
    {
        string name = type is INamedTypeSymbol { SpecialType: SpecialType.None } ? type.Name : type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
        if (type.TypeKind == TypeKind.Error)
            return new AbiUnknown(name, $"HAIRS does not find the type {name}. {OnlySources}");

        bool isBuiltIn = marshalling.IsBuiltIn;
        AttributeData? marshalAs = depth == 0 ? InteropAttribute(attributes, "MarshalAsAttribute") : null;
        Form? form = element ?? (marshalAs is null ? null : FormOf(marshalAs));
        if (marshalAs is not null && form is null)
            return Custom();
        if (MarshalUsing(attributes, depth, isTyped: true) is { ConstructorArguments: [var marshaller] })
            return !isBuiltIn && type.SpecialType is SpecialType.System_String && TextOf(marshaller.Value as ITypeSymbol) is { } encoded ? new AbiText(encoded) : Custom();
        if (!isBuiltIn && !marshalling.IsRaw && InteropAttribute(type.GetAttributes(), "Marshalling.NativeMarshallingAttribute") is not null)
            return Custom();

        Abi abi = Read();
        return isBuiltIn && form is null && abi is not AbiUnknown &&
            (type is IArrayTypeSymbol || type.SpecialType is SpecialType.System_Boolean or SpecialType.System_String or SpecialType.System_Object)
            ? abi with { Hint = $"With ComImport, {name} becomes {abi.Name} unless MarshalAs says otherwise." } : abi;

        Abi Read()
        {
            switch (type)
            {
                case { SpecialType: SpecialType.System_Boolean }:
                    return form switch
                    {
                        Form.Bool => Truth("BOOL", "i4"),
                        Form.VariantBool => Truth("VARIANT_BOOL", "i2"),
                        Form.I1 or Form.U1 => Truth("BOOLEAN", "u1"),
                        null when marshalling.IsRaw => new AbiNumber(name, "u1"),
                        null when isBuiltIn => Truth("VARIANT_BOOL", "i2"),
                        _ => Open(),
                    };
                case { SpecialType: SpecialType.System_Char }:
                    return form is Form.U2 or Form.I2 || form is null && (isBuiltIn || marshalling.IsRaw || marshalling.Text == "PWSTR") ? new AbiNumber("wchar_t", "u2") : Open();
                case { SpecialType: SpecialType.System_String }:
                    return form switch
                    {
                        Form.BStr or Form.TBStr => new AbiText("BSTR"),
                        Form.LPWStr => new AbiText("PWSTR"),
                        Form.LPTStr when !isBuiltIn => new AbiText("PWSTR"),
                        Form.LPStr or Form.LPUTF8Str => new AbiText("PSTR"),
                        null when marshalling.Text is { } text => new AbiText(text),
                        null when marshalling.IsCustom => Custom(),
                        _ => Open(),
                    };
                case { SpecialType: SpecialType.System_Object }:
                    return form switch
                    {
                        Form.IUnknown => new AbiObject("IUnknown", IUnknownId),
                        Form.IDispatch => new AbiObject("IDispatch", IDispatchId),
                        Form.Interface => new AbiObject("object", null),
                        Form.Struct => Converted("VARIANT"),
                        null when isBuiltIn => Converted("VARIANT"),
                        _ => Open(),
                    };
                case { SpecialType: SpecialType.System_IntPtr or SpecialType.System_UIntPtr }:
                    return form is null or Form.SysInt or Form.SysUInt ? new AbiNumber(name, "intptr") : Open();
                case INamedTypeSymbol { EnumUnderlyingType.SpecialType: var underlying } when Storage(underlying) is { } code:
                    return form is null || IsDefault(code, form.Value) ? new AbiNumber(name, code) : Open();
                case { SpecialType: var special } when Storage(special) is { } code:
                    return form is null || IsDefault(code, form.Value) ? new AbiNumber(name, code) : Open();
                case IPointerTypeSymbol { PointedAtType: var target } when form is null:
                    return new AbiPointer(target.SpecialType == SpecialType.System_Void ? null : ManagedType(target, [], new(null, IsRaw: true)));
                case IFunctionPointerTypeSymbol when form is null or Form.FunctionPtr:
                case { TypeKind: TypeKind.Delegate } when form is Form.FunctionPtr || form is null && !isBuiltIn:
                    return new AbiCallback(name);
                // In an array of ComImport, every object is a pointer to its interface, whatever ArraySubType says.
                case IArrayTypeSymbol { Rank: 1, ElementType: { TypeKind: TypeKind.Class, SpecialType: SpecialType.None } item } when form is Form.LPArray && isBuiltIn:
                    return new AbiPointer(new AbiUnknown(item.Name, $"HAIRS cannot tell yet what Windows gets for a {item.Name} in an array.")) { IsArray = true };
                case IArrayTypeSymbol { Rank: 1, ElementType: var item } when form is Form.LPArray || form is null && !isBuiltIn:
                    int subtype = isBuiltIn && item.TypeKind is TypeKind.Interface ? 0 : NumberOf(marshalAs, "ArraySubType") ?? 0;
                    return new AbiPointer(ManagedType(item, attributes, marshalling, subtype == 0 ? null : (Form)subtype, depth + 1)) { IsArray = true };
                case IArrayTypeSymbol when form is Form.SafeArray || form is null && isBuiltIn:
                    return new AbiPointer(Converted("SAFEARRAY"));
                // Neither of the two ways to use COM knows the interfaces of the other one.
                case { TypeKind: TypeKind.Interface } when form is null or Form.Interface && (isBuiltIn ? IsImported(type) : IsGenerated(type)):
                    return new AbiObject(name, IdOf(type));
                case { TypeKind: TypeKind.Struct } when type.ToDisplayString() == GuidName:
                    return form is Form.LPStruct && isBuiltIn ? new AbiPointer(new AbiStruct(name, static _ => GuidStorage))
                        : form is null or Form.Struct ? new AbiStruct(name, static _ => GuidStorage) : Open();
                case { TypeKind: TypeKind.Struct } when form is null or Form.Struct && (IsFromComTypes(type) || type.ToDisplayString() == InteropName + "Marshalling.ComVariant"):
                    return new AbiStruct(name, static _ => null) { IsBuiltIn = true };
                // This is how generated code gets an HRESULT that is a struct in C#.
                case { TypeKind: TypeKind.Struct } when form is Form.Error && !isBuiltIn && Layout(type, 8) is { Size: 4 }:
                    return new AbiNumber(name, "i4");
                case { TypeKind: TypeKind.Struct } when form is null or Form.Struct:
                    return new AbiStruct(name, size => Layout(type, size));
                case { TypeKind: TypeKind.Class } when form is null && IsDerivedFrom(type, InteropName + "SafeHandle"):
                    return new AbiNumber(name, "intptr");
                case { TypeKind: TypeKind.Class } when form is null or Form.LPWStr && isBuiltIn && type.ToDisplayString() == "System.Text.StringBuilder":
                    return new AbiText("PWSTR");
                // The runtime hands over a class with a layout as a pointer to its fields.
                case { TypeKind: TypeKind.Class } when form is null or Form.LPStruct && isBuiltIn && InteropAttribute(type.GetAttributes(), "StructLayoutAttribute") is not null:
                    return new AbiPointer(new AbiStruct(name, size => Layout(type, size)));
                default:
                    return Open();
            }
        }

        static AbiNumber Truth(string native, string code) => new(native, code) { IsConverted = true };
        static AbiStruct Converted(string native) => new(native, static _ => null) { IsBuiltIn = true, IsConverted = true };
        AbiUnknown Custom() => new(name, $"{name} is converted in a way of its own here, so HAIRS cannot tell what Windows gets.");
        AbiUnknown Open() => new(name, form is null && type.SpecialType is SpecialType.System_Boolean or SpecialType.System_Char or SpecialType.System_String
            ? $"The code does not say what Windows gets for this {name}."
            : form is not null && Storage((type as INamedTypeSymbol)?.EnumUnderlyingType?.SpecialType ?? type.SpecialType) is not null ? $".NET does not accept UnmanagedType.{form} for {name}."
            : $"HAIRS cannot tell yet what Windows gets for this {name}.");
    }

    // The attribute for a parameter or, with the depth, for the elements of an array. Another one can say how long the array is.
    private static AttributeData? MarshalUsing(IEnumerable<AttributeData> attributes, int depth, bool isTyped = false) => attributes.FirstOrDefault(attribute =>
        attribute.AttributeClass?.ToDisplayString() == InteropName + "Marshalling.MarshalUsingAttribute" && (NumberOf(attribute, "ElementIndirectionDepth") ?? 0) == depth &&
        attribute.ConstructorArguments.Length != 0 == isTyped);

    // What the marshallers of .NET for text make, or null for any other one.
    private static string? TextOf(ITypeSymbol? marshaller) => marshaller?.ToDisplayString() switch
    {
        InteropName + "Marshalling.BStrStringMarshaller" => "BSTR",
        InteropName + "Marshalling.Utf16StringMarshaller" => "PWSTR",
        InteropName + "Marshalling.Utf8StringMarshaller" or InteropName + "Marshalling.AnsiStringMarshaller" => "PSTR",
        _ => null,
    };

    private static AttributeData? InteropAttribute(IEnumerable<AttributeData> attributes, string name) =>
        attributes.FirstOrDefault(attribute => attribute.AttributeClass?.ToDisplayString() == InteropName + name);

    // A number or an enum member. Null if it is something else, or if the compiler could not read it.
    private static int? NumberOf(TypedConstant value) => value.Kind is TypedConstantKind.Enum or TypedConstantKind.Primitive && value.Value is { } number and not (string or bool)
        ? Convert.ToInt32(number, CultureInfo.InvariantCulture) : null;

    private static int? NumberOf(AttributeData? attribute, string name) =>
        attribute?.NamedArguments.FirstOrDefault(argument => argument.Key == name) is { Key: not null } named ? NumberOf(named.Value) : null;

    // Null for what HAIRS does not know, such as a marshaller of the project.
    private static Form? FormOf(AttributeData marshalAs) =>
        marshalAs.ConstructorArguments is [var value] && NumberOf(value) is { } number && Enum.IsDefined((Form)number) ? (Form)number : null;

    private static bool IsDerivedFrom(ITypeSymbol type, string name)
    {
        for (INamedTypeSymbol? current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (current.ToDisplayString() == name)
                return true;
        }

        return false;
    }

    private static string? Storage(SpecialType type) => type switch
    {
        SpecialType.System_Void => "void",
        SpecialType.System_SByte => "i1",
        SpecialType.System_Byte => "u1",
        SpecialType.System_Int16 => "i2",
        SpecialType.System_UInt16 => "u2",
        SpecialType.System_Int32 => "i4",
        SpecialType.System_UInt32 => "u4",
        SpecialType.System_Int64 => "i8",
        SpecialType.System_UInt64 => "u8",
        SpecialType.System_Single => "r4",
        SpecialType.System_Double => "r8",
        SpecialType.System_IntPtr => "intptr",
        SpecialType.System_UIntPtr => "uintptr",
        _ => null,
    };

    // Stating what .NET does anyway changes nothing.
    private static bool IsDefault(string code, Form form) => (Unsigned(code), form) is
        ("u1", Form.I1 or Form.U1) or ("u2", Form.I2 or Form.U2) or ("u4", Form.I4 or Form.U4 or Form.Error) or ("u8", Form.I8 or Form.U8) or
        ("r4", Form.R4) or ("r8", Form.R8);

    /// <param name="Structs">Two structs in the same place, whose layouts have to be compared as well.</param>
    /// <param name="IsTarget">Whether a pointer leads to just one such struct.</param>
    private sealed record Comparison(string Result, string? Reason = null, (AbiStruct Native, AbiStruct Managed)? Structs = null, bool IsTarget = false);

    private static readonly Comparison Same = new("passed"), Contradiction = new("failed");
    private static Comparison Undecided(string reason) => new("incomplete", reason);

    /// <param name="isInput">Whether Windows takes what C# has, instead of returning something.</param>
    private Comparison Compare(MetadataImage image, Abi native, Abi managed, int pointerSize, bool isInput)
    {
        if ((native as AbiUnknown ?? managed as AbiUnknown) is { } unknown)
            return Undecided(unknown.Reason);
        if (native is AbiStruct wanted && managed is AbiStruct found)
            return new("passed", Structs: (wanted, found));
        // Nothing but a struct can stand for what .NET makes of an array or an object.
        if (managed is AbiStruct { IsConverted: true })
            return Contradiction;
        if (native is AbiStruct || managed is AbiStruct)
            return CompareWithStruct(native, managed, pointerSize);
        if (managed is AbiNumber { Code: "void" } && native is not AbiNumber { Code: "void" })
            return Undecided("The C# method leaves out what Windows returns.");

        string bytes = CompareStorage(CodeOf(native), CodeOf(managed), pointerSize);
        if (bytes != "passed")
        {
            // An IntPtr can hold a number, but a reference cannot stand for one.
            return bytes == "failed" || native is AbiNumber && managed is not (AbiNumber or AbiPointer { Target: null }) ? Contradiction
                : Undecided($"{managed.Name} has the size of {native.Name} only in some builds.");
        }

        return (native, managed) switch
        {
            (AbiNumber expected, AbiNumber actual) => CompareMeaning(expected, actual),
            (AbiPointer { Target: null }, AbiPointer { Target: AbiStruct { IsConverted: true } } or AbiText { Name: "BSTR" }) =>
                Undecided($"Windows does not say what the pointer leads to, and .NET hands over {managed.Name}."),
            // An IntPtr and a void* can stand for every pointer.
            (_, AbiNumber or AbiPointer { Target: null }) or (AbiPointer { Target: null }, _) => Same,
            (AbiNumber, _) => Undecided($"{native.Name} takes up as much as a pointer, but Windows does not say that it leads to {managed.Name}."),
            (AbiText expected, AbiText actual) => CompareTexts(expected, actual, isInput),
            (AbiText text, AbiPointer { Target: AbiNumber unit }) => CompareUnits(text, unit),
            (AbiPointer { Target: AbiNumber unit }, AbiText text) => CompareUnits(text, unit),
            (AbiObject expected, AbiObject actual) => CompareObjects(image, expected, actual, isInput),
            // The code can read the table of functions by itself.
            (AbiObject expected, AbiPointer { Target: AbiStruct or AbiPointer or AbiNumber { IsRaw: true } or AbiNumber { Code: "intptr" or "uintptr" } }) =>
                Undecided($"HAIRS cannot tell whether {managed.Name} leads to an object with {expected.Interface}."),
            (AbiPointer { Target: { } expected }, AbiPointer { Target: { } actual, IsArray: var isArray }) =>
                CompareTargets(image, expected, actual, pointerSize, isInput) with { IsTarget = !isArray },
            (AbiCallback, AbiCallback) => Undecided("HAIRS does not compare the functions behind function pointers here yet."),
            _ => Contradiction,
        };
    }

    private static string CodeOf(Abi abi) => abi is AbiNumber number ? number.Code : "uintptr";

    // The bytes agree. But .NET throws an exception for an HRESULT, and of a bool it keeps only whether it is zero.
    private static Comparison CompareMeaning(AbiNumber native, AbiNumber managed) =>
        !managed.IsConverted || native.Name == managed.Name ? Same
        : Undecided(managed.Name == "HRESULT" ? $"Without PreserveSig, .NET takes the result for an HRESULT, but Windows returns {native.Name}."
            : $"Windows has {native.Name} here, and a bool says only whether it is zero.");

    // Windows can read a BSTR like any other text. But what .NET gets as a BSTR has to be one, because it reads the length in
    // front of the text, and releases it in another way.
    private static Comparison CompareTexts(AbiText native, AbiText managed, bool isInput) =>
        native.Name == managed.Name ? Same
        : managed.Name != "BSTR" ? Contradiction
        : isInput && native.Name == "PWSTR" ? Undecided("Windows can read a BSTR like any other text, as long as it does not keep or release it.")
        : isInput ? Contradiction : new("failed", "What .NET gets as a BSTR has to be one.");

    private static Comparison CompareUnits(AbiText text, AbiNumber unit) =>
        unit.IsRaw && text.Name != "PSTR" ? Undecided($"Bytes can be anything, also {text.Name}.")
        : Unsigned(unit.Code) != (text.Name == "PSTR" ? "u1" : "u2") ? Contradiction
        : text.Name == "BSTR" ? Undecided("A BSTR has its length in front of the text.") : Same;

    private Comparison CompareTargets(MetadataImage image, Abi native, Abi managed, int pointerSize, bool isInput) =>
        (native, managed) switch
        {
            (AbiUnknown, _) or (_, AbiUnknown) or (AbiStruct, AbiStruct) => Compare(image, native, managed, pointerSize, isInput),
            (AbiNumber { IsRaw: true }, not AbiNumber { Code: "i1" or "u1" }) or (not AbiNumber { Code: "i1" or "u1" }, AbiNumber { IsRaw: true }) =>
                Undecided($"One pointer leads to bytes, and those can be anything, also {(native is AbiNumber { IsRaw: true } ? managed : native).Name}."),
            (not AbiStruct, AbiStruct { IsConverted: true }) => Contradiction,
            // An array of numbers can stand for the fields of a struct.
            (AbiStruct, AbiNumber) or (AbiNumber, AbiStruct) when CompareWithStruct(native, managed, pointerSize) != Same => Undecided($"Only one of {native.Name} and {managed.Name} is a struct."),
            _ => Compare(image, native, managed, pointerSize, isInput),
        };

    // A struct in place of a number or a pointer, or the other way around. Around a single field, it takes up what that does.
    private static Comparison CompareWithStruct(Abi native, Abi managed, int pointerSize)
    {
        var sizes = PointerSizes(pointerSize).Select(size => (Native: SizeOf(native, size), Managed: SizeOf(managed, size))).ToArray();
        if (sizes.Any(size => size.Native is null || size.Managed is null))
            return Undecided($"HAIRS cannot tell the size of {(sizes[0].Managed is null ? managed.Name : native.Name)}.");
        // A pointer cannot stand for several fields, even if they have the same size.
        var (value, other) = native is AbiStruct wanted ? (wanted, managed) : ((AbiStruct)managed, native);
        bool isWrapper = value.Layout(pointerSize)?.Fields is [{ Kind: not LayoutKind.Float }], isUntyped = other is AbiNumber or AbiPointer { Target: null };
        if (sizes.All(size => size.Native != size.Managed) || !isWrapper && !isUntyped)
            return Contradiction;
        // Nobody says what a pointer in the struct leads to. If the struct is from Windows, the C# code should not claim it.
        return sizes.All(size => size.Native == size.Managed) && isWrapper && (isUntyped || managed is AbiStruct)
            ? Same : Undecided($"{managed.Name} can have the size of {native.Name}, but only one of them is a struct.");

        static long? SizeOf(Abi abi, int size) => abi switch
        {
            AbiStruct value => value.Layout(size)?.Size,
            AbiNumber { Code: "void" } => 0,
            AbiNumber { Code: not ("intptr" or "uintptr") } number => number.Code[1] - '0',
            _ => size,
        };
    }

    // Without a platform, both sizes of pointers have to fit.
    private static int[] PointerSizes(int pointerSize) => pointerSize == 0 ? [4, 8] : [pointerSize];

    // .NET asks an object for the interface that the C# type names, and hands over the pointer that it gets.
    private Comparison CompareObjects(MetadataImage image, AbiObject native, AbiObject managed, bool isInput)
    {
        if (native.Id is not { } wanted)
            return Undecided($"The metadata has no ID for {native.Interface}.");
        if (wanted == managed.Id || isInput && wanted == IUnknownId || !isInput && managed.Id is null)
            return Same;
        if (managed.Id is not { } found)
            return Undecided($"The code does not say that the object has {native.Interface}.");

        // An interface can stand for its base, but not the other way around.
        if (isInput ? HasBase(image, found, wanted) : HasBase(image, wanted, found))
            return Same;
        return !image.InterfacesById.Contains(found) ? Undecided($"Windows has no interface with the ID of {managed.Interface}, so HAIRS cannot tell whether the object has {native.Interface}.")
            : !isInput ? Undecided($"Windows hands over an object with {native.Interface}. It may not have {managed.Interface}.")
            : HasBase(image, wanted, found) ? Undecided($"Windows needs {native.Interface}, and the code only says {managed.Interface}.") : Contradiction;
    }

    // Compares the layouts of two structs, for each size of pointers that is possible.
    private static Property CompareLayouts(string name, AbiStruct native, AbiStruct managed, int pointerSize, bool isTarget, string? hint)
    {
        if (managed.IsBuiltIn)
        {
            bool isSame = native.Name == managed.Name || managed.Name == "ComVariant" && native.Name is "VARIANT" or "PROPVARIANT";
            bool isClose = (native.Name, managed.Name) is ("PROPVARIANT", "VARIANT");
            return new(name, isSame ? "passed" : managed.IsConverted && !isClose ? "failed" : "incomplete", native.Name, managed.Name, isSame ? null
                : isClose ? "A PROPVARIANT can have a type that .NET does not convert, such as VT_LPWSTR. Then the call throws an exception."
                : Sentences(managed.IsConverted ? null : $"HAIRS knows {managed.Name} only by its name.", hint));
        }

        var results = PointerSizes(pointerSize).Select(size => (Size: size, Result: ResultFor(native.Layout(size), managed.Layout(size)))).ToArray();
        string result = new[] { "failed", "incomplete", "passed" }.First(result => results.Any(item => item.Result == result));
        int shown = results.First(item => item.Result == result).Size;
        LayoutStorage? expected = native.Layout(shown), actual = managed.Layout(shown);
        string? reason = expected is null ? $"HAIRS cannot read the layout of {native.Name} in the metadata yet."
            : actual is null ? $"HAIRS cannot tell the layout of {managed.Name}. It reads only structs of the project whose fields are numbers, pointers or such structs."
            : result == "passed" ? expected.Fields.Any(field => !IsCovered(field, actual)) ? "The code does not name every field that Windows has." : null
            : IsLonger(expected, actual) ? FormattableString.Invariant($"The struct begins like the one in Windows, but has {actual.Size} bytes instead of {expected.Size}. Some methods take a longer struct as well.")
            : expected.Size != actual.Size ? FormattableString.Invariant($"The struct has {actual.Size} bytes in the code, and {expected.Size} in Windows.")
            : Difference(expected, actual);
        // The two sizes of pointers can have different results.
        return new(name, result, expected?.Description, actual?.Description, Sentences(reason, results.All(item => item.Result == result) || reason is null ? null
            : $"This is so for pointers of {(shown == 4 ? "four" : "eight")} bytes. If the code is not for them, select a platform with --platform."));

        string ResultFor(LayoutStorage? expected, LayoutStorage? actual) => IsLonger(expected, actual) ? "incomplete" : CompareStorage(expected, actual);

        // Behind a pointer, more bytes than Windows knows do no harm.
        bool IsLonger(LayoutStorage? expected, LayoutStorage? actual) => isTarget && expected is not null && actual is not null &&
            actual.Size > expected.Size && expected.Fields.All(actual.Fields.Contains);

        static bool IsCovered(LayoutField field, LayoutStorage by) => by.Fields.Any(other => other.Overlaps(field));

        // The first place where the two differ.
        static string Difference(LayoutStorage expected, LayoutStorage actual)
        {
            long offset = actual.Fields.Except(expected.Fields).Concat(expected.Fields.Where(field => !IsCovered(field, actual))).Min(field => field.Offset);
            return FormattableString.Invariant($"At byte {offset}, Windows has {At(expected)}, and the code has {At(actual)}.");

            string At(LayoutStorage layout) => layout.Fields.Where(field => field.Offset <= offset && offset < field.Offset + field.Size).Cast<LayoutField?>().FirstOrDefault() switch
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

    /// <summary>The layout of a C# type, or null if HAIRS cannot tell it, or if .NET converts it.</summary>
    private static LayoutStorage? Layout(ITypeSymbol type, int pointerSize, int depth = 0)
    {
        if (type is IPointerTypeSymbol or IFunctionPointerTypeSymbol)
            return PointerStorage(pointerSize);
        if (Storage((type is INamedTypeSymbol { EnumUnderlyingType: { } underlying } ? underlying : type).SpecialType) is { } code and not "void")
            return code is "intptr" or "uintptr" ? PointerStorage(pointerSize) : NumberStorage(code);
        if (type.ToDisplayString() == GuidName)
            return GuidStorage;
        // A struct of the framework comes without its private fields, and the fields of one in several parts have no order. A
        // class only counts by itself, because as a field, it is a reference.
        if (depth >= DeepestLayout || type is not INamedTypeSymbol { TypeKind: TypeKind.Struct or TypeKind.Class, IsGenericType: false, IsRefLikeType: false } ||
            type.TypeKind is TypeKind.Class && (depth != 0 || type.BaseType?.SpecialType is not SpecialType.System_Object) ||
            type.DeclaringSyntaxReferences.Length != 1 ||
            type.GetMembers().OfType<IEventSymbol>().Any(member => !member.IsStatic) ||
            type.GetMembers().OfType<IFieldSymbol>().SelectMany(field => field.GetAttributes()).Concat(type.GetAttributes()).Select(MissingName)
                .Any(name => name is "StructLayout" or "FieldOffset" or "MarshalAs" or "InlineArray" or "UnsafeValueType") ||
            type.GetAttributes().Any(attribute => attribute.AttributeClass?.Name is "InlineArrayAttribute" or "UnsafeValueTypeAttribute"))
            return null;

        const int sequential = 0, explicitly = 2;
        AttributeData? layout = InteropAttribute(type.GetAttributes(), "StructLayoutAttribute");
        int? kind = layout is null && type.TypeKind is TypeKind.Struct ? sequential : layout is null ? null : layout.ConstructorArguments is [var value] ? NumberOf(value) : null;
        if (kind is not (sequential or explicitly))
            return null;

        var fields = new List<(long? Offset, LayoutStorage Storage)>();
        foreach (IFieldSymbol field in type.GetMembers().OfType<IFieldSymbol>().Where(field => !field.IsStatic))
        {
            int? offset = kind == explicitly && InteropAttribute(field.GetAttributes(), "FieldOffsetAttribute")?.ConstructorArguments is [var position] ? NumberOf(position) : null;
            if (field.IsFixedSizeBuffer || InteropAttribute(field.GetAttributes(), "MarshalAsAttribute") is not null || kind == explicitly && offset is null ||
                Layout(field.Type, pointerSize, depth + 1) is not { } storage)
                return null;
            fields.Add((offset, storage));
        }

        return Layout(kind == explicitly, NumberOf(layout, "Pack") ?? 0, NumberOf(layout, "Size") ?? 0, fields, pointerSize);
    }
}
