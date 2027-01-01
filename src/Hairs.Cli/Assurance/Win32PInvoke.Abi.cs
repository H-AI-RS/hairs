// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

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

        /// <summary>Whether it comes from a class for handles. .NET can make one only of what an import hands out.</summary>
        internal bool IsHandle { get; init; }
    }

    /// <summary>A pointer to text: BSTR, PWSTR or PSTR.</summary>
    private sealed record AbiText(string Name) : Abi(Name);

    /// <param name="Target">What the pointer leads to, or null if nobody says.</param>
    private sealed record AbiPointer(Abi? Target) : Abi((Target?.Name ?? "void") + "*")
    {
        internal bool IsArray { get; init; }

        /// <summary>Whether it leads to a variable in C#, as with ref. A plain pointer can also lead to a buffer.</summary>
        internal bool IsVariable { get; init; }

        /// <summary>Whether it is out, so that there is nothing but this variable.</summary>
        internal bool IsOut { get; init; }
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

        /// <summary>Why the layout can be open, if there is more to say about it.</summary>
        internal string? Doubt { get; init; }

        /// <summary>The first field in C# whose type is open, and why, for a size of pointers. Null if there is none.</summary>
        internal Func<int, (string Field, AbiUnknown Type)?>? Problem { get; init; }

        /// <summary>Finds the struct for UTF-16 if the metadata has the one for ANSI text, such as DEVMODEW for DEVMODEA.</summary>
        internal Func<AbiStruct?>? Wide { get; init; }

        /// <summary>The type itself, because two of them can have the same name.</summary>
        internal object? Origin { get; init; }

        /// <summary>The field that tells Windows how long the struct is, because there are several versions of it.</summary>
        internal string? SizeField { get; init; }
    }

    /// <summary>A pointer to a function.</summary>
    /// <param name="Native">Reads what Windows calls. Null if the metadata does not say it.</param>
    /// <param name="Managed">Reads what .NET makes of a delegate or a function pointer.</param>
    private sealed record AbiCallback(string Name, Func<Callback<NativeParameter>?>? Native = null, Func<Callback<ManagedParameter>?>? Managed = null) : Abi(Name);

    /// <summary>Several elements of one type, one after the other. Only a field can have them.</summary>
    private sealed record AbiArray(Abi Element, int Count) : Abi(FormattableString.Invariant($"{Element.Name}[{Count}]"));

    /// <param name="Reason">Why HAIRS cannot tell what is handed over.</param>
    private sealed record AbiUnknown(string Name, string Reason) : Abi(Name)
    {
        /// <summary>Whether .NET itself refuses it, so that the call never works.</summary>
        internal bool IsRefused { get; init; }
    }

    private const string GuidName = "System.Guid";
    private const string InteropName = "System.Runtime.InteropServices.";
    private static readonly Guid IUnknownId = new("00000000-0000-0000-c000-000000000046");
    private static readonly Guid IDispatchId = new("00020400-0000-0000-c000-000000000046");

    /// <summary>Reads the types in the signatures of the metadata.</summary>
    /// <param name="processors">The processors that count.</param>
    /// <param name="around">The struct that has the type in a field, if there is one.</param>
    /// <param name="depth">How many structs are around the type.</param>
    private sealed class NativeTypes(MetadataImage image, int processors, TypeDefinition? around = null, int depth = 0) : ISignatureTypeProvider<Abi, object?>
    {
        public Abi GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode == PrimitiveTypeCode.Char ? new AbiNumber(WideCharacter, "u2")
            : Scalar((SignatureTypeCode)typeCode) is { } scalar ? new AbiNumber(InCSharp(scalar), scalar) : Unknown(typeCode.ToString());

        public Abi GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => Read(reader.GetTypeDefinition(handle));

        public Abi GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            string name = reader.GetString(reader.GetTypeReference(handle).Name);
            return image.IsGuid(handle) ? new AbiStruct(name, static _ => GuidStorage) : Merge(name, image.Resolve(handle, around));
        }

        /// <summary>What all types of this name are for the processors that count, as if a signature had it.</summary>
        /// <param name="name">The name without its namespace.</param>
        internal Abi Merge(string name, IEnumerable<TypeDefinition> types)
        {
            (int Processors, Abi Type)[] found = [.. types.Select(type => (ProcessorsOf(image.Reader, type), Read(type)))
                .Where(type => (type.Item1 & processors) != 0)];
            return found switch
            {
                [] => new AbiUnknown(name, $"The metadata does not define {name}{(processors == EveryProcessor ? "" : $" for {ProcessorNames(processors)}")}."),
                [var (_, only)] => only,
                [(_, AbiNumber first), ..] when found.All(type => type.Type == first) => first,
                _ when found.All(type => type.Type is AbiStruct) => ((AbiStruct)found[0].Type) with { Layout = LayoutFor, Doubt = Differs(name) },
                _ => new AbiUnknown(name, Differs(name)),
            };

            static string Differs(string name) => $"{name} is not the same on every processor. Select one with --platform.";

            // Most of these structs only have another packing on x86.
            LayoutStorage? LayoutFor(int pointerSize)
            {
                LayoutStorage?[] layouts = [.. found.Where(type => (type.Processors & (pointerSize == 4 ? 1 : EveryProcessor - 1)) != 0).Select(type => ((AbiStruct)type.Type).Layout(pointerSize))];
                return layouts.Length != 0 && layouts.All(layout => layout?.Description == layouts[0]?.Description) ? layouts[0] : null;
            }
        }

        // An array begins with its first element.
        public Abi GetPointerType(Abi elementType) => new AbiPointer(elementType switch { AbiNumber { Code: "void" } => null, AbiArray array => array.Element, _ => elementType });

        public Abi GetFunctionPointerType(MethodSignature<Abi> signature) => new AbiCallback("function pointer");
        public Abi GetModifiedType(Abi modifier, Abi unmodifiedType, bool isRequired) => unmodifiedType;
        public Abi GetPinnedType(Abi elementType) => elementType;
        public Abi GetArrayType(Abi elementType, ArrayShape shape) =>
            shape is { Rank: 1, Sizes: [var count] } ? new AbiArray(elementType, count) : Unknown(elementType.Name + "[]");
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
                return new AbiCallback(name, Native: () => ReadCallback(image, type, processors));
            if (!IsBasedOn(reader, type, "ValueType"))
                return Unknown(name);
            if (FullName(reader, type) is "Windows.Win32.Foundation.BSTR" or "Windows.Win32.Foundation.PWSTR" or "Windows.Win32.Foundation.PSTR")
                return new AbiText(name);

            // HRESULT, BOOL and HWND are structs only in the metadata. In C, they are what their field has.
            if (IsTypedef(reader, type) &&
                type.GetFields().Select(reader.GetFieldDefinition).Where(field => !field.Attributes.HasFlag(FieldAttributes.Static)).ToArray() is [var only])
            {
                return only.DecodeSignature(this, null) switch
                {
                    AbiNumber number => number with { Name = name },
                    AbiPointer or AbiObject or AbiText => new AbiNumber(name, "intptr"),
                    _ => Unknown(name),
                };
            }

            return new AbiStruct(name, size => Layout(image, type, size, processors, depth))
            {
                SizeField = SizeFieldOf(reader, type), Origin = type,
                Wide = !name.EndsWith('A') ? null : () => image.TypesNamed(FullName(reader, type)[..^1] + "W").Where(wide => (ProcessorsOf(reader, wide) & processors) != 0).ToArray() is [var only]
                    ? Read(only) as AbiStruct : null,
            };
        }

        private static AbiUnknown Unknown(string name) => new(name, $"HAIRS cannot read the type {name} of the metadata.");

        // The field comes first, and has a name such as cbSize, dwLength or SizeOfStruct. The metadata marks only those with the name cbSize.
        private static string? SizeFieldOf(MetadataReader reader, TypeDefinition type) =>
            type.GetFields().Select(field => reader.GetString(reader.GetFieldDefinition(field).Name)).FirstOrDefault() is { } first && SizeName.IsMatch(first) ? first : null;

        private static readonly Regex SizeName = new("^(?:cb|(?:[a-z]{1,4}_?)?(?:[Ss]ize|[Ll]ength|[A-Za-z]*(?:Struct|Info|Total)Size|Struct(?:ure)?|[Ss]ize[Oo]f(?:This)?[Ss]truct))$",
            RegexOptions.CultureInvariant);
    }

    private static bool IsTypedef(MetadataReader reader, TypeDefinition type) => new[] { "NativeTypedefAttribute", "MetadataTypedefAttribute" }
        .Any(attribute => AttributeValue(reader, type.GetCustomAttributes(), Annotations, attribute) is not null);

    /// <summary>Who turns a C# type into one of Windows. Each of them has defaults of its own.</summary>
    private enum Rules
    {
        /// <summary>The source generators of .NET, for LibraryImport and GeneratedComInterface.</summary>
        Generated,

        /// <summary>The runtime, for ComImport.</summary>
        Com,

        /// <summary>The runtime, for DllImport and for delegates.</summary>
        Function,

        /// <summary>The runtime, for the fields of a struct that it copies.</summary>
        Field,

        /// <summary>Nobody, as behind a pointer of C#.</summary>
        None,
    }

    /// <summary>What .NET does with a type if no attribute says more.</summary>
    /// <param name="Text">What a string becomes: BSTR, PWSTR or PSTR. Null if the code has to say it.</param>
    /// <param name="IsCustom">Whether the code names a marshaller for strings that HAIRS does not know.</param>
    private sealed record Marshalling(string? Text, Rules Rules, bool IsCustom = false)
    {
        /// <summary>Whether the runtime does it, and not code that a source generator writes.</summary>
        internal bool IsBuiltIn => Rules is Rules.Com or Rules.Function or Rules.Field;

        /// <summary>Whether the project has no runtime marshalling. Then generated code takes a char as it is, and the runtime everything.</summary>
        internal bool IsDisabled { get; init; }

        /// <summary>Whether the runtime hands over everything as it is, and refuses what it would have to convert.</summary>
        internal bool IsOff => Rules is Rules.None && IsDisabled;

        /// <summary>Whether it is for a delegate, which has an attribute of its own.</summary>
        internal bool IsDelegate { get; init; }

        /// <summary>How many structs are around the type.</summary>
        internal int Depth { get; init; }
    }

    // Nobody converts anything. In a project without runtime marshalling, this holds for a whole import.
    private static readonly Marshalling Untouched = new(null, Rules.None), Disabled = Untouched with { IsDisabled = true };

    // The numbers of System.Runtime.InteropServices.UnmanagedType.
    private enum Form
    {
        Bool = 2, I1 = 3, U1 = 4, I2 = 5, U2 = 6, I4 = 7, U4 = 8, I8 = 9, U8 = 10, R4 = 11, R8 = 12, BStr = 19, LPStr = 20, LPWStr = 21, LPTStr = 22,
        ByValTStr = 23, IUnknown = 25, IDispatch = 26, Struct = 27, Interface = 28, SafeArray = 29, ByValArray = 30, SysInt = 31, SysUInt = 32, TBStr = 36,
        VariantBool = 37, FunctionPtr = 38, LPArray = 42, LPStruct = 43, Error = 45, LPUTF8Str = 48,
    }

    /// <summary>What a C# type becomes on its way to Windows. The rules for everything but generated code are those of the runtime (mlinfo.cpp).</summary>
    /// <param name="attributes">The attributes of the parameter, of the return value or of the field.</param>
    /// <param name="element">For an element of an array, what MarshalAs says about it.</param>
    /// <param name="depth">0 for the type itself, and 1 for the elements if it is an array.</param>
    private static Abi ManagedType(ITypeSymbol type, ImmutableArray<AttributeData> attributes, Marshalling marshalling, Form? element = null, int depth = 0)
    {
        type = type.WithNullableAnnotation(NullableAnnotation.None);
        // A question mark makes a Nullable only of a struct, and nobody knows whether a missing type is one.
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T, TypeArguments: [{ TypeKind: TypeKind.Error } missing] })
            type = missing;
        string name = type is INamedTypeSymbol { SpecialType: SpecialType.None, IsGenericType: false } ? type.Name : type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
        if (type.TypeKind == TypeKind.Error)
            return new AbiUnknown(name, $"HAIRS does not find the type {name}. {OnlySources}");

        Rules rules = marshalling.Rules;
        bool isBuiltIn = marshalling.IsBuiltIn, isGenerated = rules is Rules.Generated;
        // Nothing but the type counts if nobody converts it.
        AttributeData? marshalAs = depth == 0 && rules is not Rules.None ? InteropAttribute(attributes, "MarshalAsAttribute") : null;
        if (marshalAs is not null && LostValue(marshalAs) is { } lost)
            return new AbiUnknown(name, $"HAIRS does not find {lost} in the attribute MarshalAs. {OnlySources}");
        Form? form = element ?? (marshalAs is null ? null : FormOf(marshalAs));
        if (marshalAs is not null && form is null)
            return Custom();
        if (isGenerated && MarshalUsing(attributes, depth) is { ConstructorArguments: [var marshaller] })
            return type.SpecialType is SpecialType.System_String && TextOf(marshaller.Value as ITypeSymbol) is { } encoded ? new AbiText(encoded) : Custom();
        if (isGenerated && SpanItem(type) is null && InteropAttribute(type.GetAttributes(), "Marshalling.NativeMarshallingAttribute") is not null)
            return Custom();

        Abi abi = Read();
        return form is null && abi is not AbiUnknown && isBuiltIn &&
            (type.SpecialType is SpecialType.System_Boolean or SpecialType.System_Char or SpecialType.System_String or SpecialType.System_Object ||
                (rules is Rules.Com or Rules.Field ? type is IArrayTypeSymbol : abi is AbiText))
            ? abi with
            {
                Hint = $"{(rules is Rules.Com ? "With ComImport" : rules is Rules.Field ? "In a struct" : marshalling.IsDelegate ? "In a delegate" : "With DllImport")}, {name} becomes " +
                    $"{abi.Name} unless {(rules is not Rules.Com && abi is AbiText or AbiNumber { IsConverted: false } ? "CharSet or " : "")}MarshalAs says otherwise.",
            } : abi;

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
                        null when rules is Rules.None => new AbiNumber(name, "u1"),
                        null when rules is Rules.Com => Truth("VARIANT_BOOL", "i2"),
                        null when isBuiltIn => Truth("BOOL", "i4"),
                        _ => Open(),
                    };
                case { SpecialType: SpecialType.System_Char }:
                    return form switch
                    {
                        Form.U2 or Form.I2 => new AbiNumber(WideCharacter, "u2"),
                        Form.U1 or Form.I1 when isBuiltIn => new AbiNumber(SingleByte, "u1"),
                        null when rules is Rules.None or Rules.Com || marshalling.Text == "PWSTR" || marshalling is { IsDisabled: true, Text: null, IsCustom: false } => new AbiNumber(WideCharacter, "u2"),
                        null when isBuiltIn => new AbiNumber(SingleByte, "u1"),
                        _ => Open(),
                    };
                case { SpecialType: SpecialType.System_String }:
                    return form switch
                    {
                        Form.BStr or Form.TBStr => new AbiText("BSTR"),
                        Form.LPWStr => new AbiText("PWSTR"),
                        Form.LPTStr when rules is not Rules.Com => new AbiText("PWSTR"),
                        Form.LPStr or Form.LPUTF8Str => new AbiText("PSTR"),
                        Form.ByValTStr when rules is Rules.Field && NumberOf(marshalAs, "SizeConst") is > 0 and var length =>
                            new AbiArray(marshalling.Text == "PWSTR" ? new AbiNumber(WideCharacter, "u2") : new AbiNumber(SingleByte, "u1"), length),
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
                        null when rules is Rules.Com or Rules.Function => Converted("VARIANT"),
                        null when rules is Rules.Field => new AbiObject("object", null),
                        _ => Open(),
                    };
                case { SpecialType: SpecialType.System_DateTime } when isBuiltIn && form is null or Form.Struct:
                    return new AbiNumber("DATE", "r8") { Hint = ".NET makes a DATE of a DateTime, which is a double." };
                case { SpecialType: SpecialType.System_IntPtr or SpecialType.System_UIntPtr }:
                    return form is null or Form.SysInt or Form.SysUInt ? new AbiNumber(name, "intptr") : Open();
                case INamedTypeSymbol { EnumUnderlyingType.SpecialType: var underlying } when Storage(underlying) is { } code:
                    return form is null || IsDefault(code, form.Value) ? new AbiNumber(name, code) : Open();
                case { SpecialType: var special } when Storage(special) is { } code:
                    return form is null || IsDefault(code, form.Value) ? new AbiNumber(name, code) : Open();
                case IPointerTypeSymbol { PointedAtType: var target } when form is null:
                    return new AbiPointer(target.SpecialType == SpecialType.System_Void ? null : ManagedType(target, [], Untouched));
                case IFunctionPointerTypeSymbol { Signature: var signature } when form is null or Form.FunctionPtr:
                    return new AbiCallback(name, Managed: () => ReadCallback(signature));
                case INamedTypeSymbol { DelegateInvokeMethod: not null, IsGenericType: true } when rules is not (Rules.Com or Rules.None):
                    return Refused($".NET makes no function of a generic delegate, and {name} is one.");
                case INamedTypeSymbol { Name: "Nullable" or "Span" or "ReadOnlySpan", IsGenericType: true, ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } or
                    IArrayTypeSymbol { ElementType.TypeKind: TypeKind.Array } when rules is Rules.Function:
                    return Refused($"The runtime cannot hand over {name}.");
                case IArrayTypeSymbol { ElementType: var item } when isBuiltIn && (IsHandle(item) || IsHandleRef(item)):
                    return Refused($"The runtime cannot hand over an array of {item.Name}.");
                case INamedTypeSymbol { DelegateInvokeMethod: { } invoke } when form is Form.FunctionPtr || form is null && rules is not (Rules.Com or Rules.None):
                    return new AbiCallback(name, Managed: () => ReadCallback(invoke));
                // In an array, the runtime makes every object a pointer to its interface, whatever ArraySubType says.
                case IArrayTypeSymbol { Rank: 1, ElementType: { TypeKind: TypeKind.Class or TypeKind.Delegate, SpecialType: SpecialType.None } item }
                    when isBuiltIn && (form is Form.LPArray || form is null && rules is Rules.Function):
                    return new AbiPointer(new AbiUnknown(item.Name, $"HAIRS cannot tell yet what Windows gets for a {item.Name} in an array.")) { IsArray = true };
                case IArrayTypeSymbol { Rank: 1, ElementType: var item } when form is Form.LPArray && rules is not Rules.Field || form is null && rules is Rules.Generated or Rules.Function:
                    return new AbiPointer(ElementOf(item)) { IsArray = true };
                case IArrayTypeSymbol { ElementType: { TypeKind: TypeKind.Class or TypeKind.Delegate, SpecialType: SpecialType.None } item } when form is Form.ByValArray:
                    return new AbiUnknown(name, $"HAIRS cannot tell yet what Windows gets for a {item.Name} in an array.");
                case IArrayTypeSymbol { Rank: 1, ElementType: var item } when form is Form.ByValArray && rules is Rules.Field && NumberOf(marshalAs, "SizeConst") is > 0 and var count:
                    return new AbiArray(ElementOf(item), count);
                case IArrayTypeSymbol when form is Form.SafeArray || form is null && rules is Rules.Com or Rules.Field:
                    return new AbiPointer(Converted("SAFEARRAY"));
                case INamedTypeSymbol when form is null && isGenerated && SpanItem(type) is { } item:
                    return new AbiPointer(ElementOf(item)) { IsArray = true };
                // Neither of the two ways to use COM knows the interfaces of the other one.
                case { TypeKind: TypeKind.Interface } when rules is not Rules.None && form is null or Form.Interface && (isBuiltIn ? IsImported(type) : IsGenerated(type)):
                    return new AbiObject(name, IdOf(type));
                case { TypeKind: TypeKind.Struct } when KnownFields(type) is not null:
                    var known = new AbiStruct(name, size => StorageOf(KnownFields(type)!, size));
                    return form is null or Form.Struct ? known : form is Form.LPStruct && isBuiltIn && rules is not Rules.Field && type.ToDisplayString() is GuidName or "decimal" ? new AbiPointer(known) : Open();
                case { TypeKind: TypeKind.Struct } when IsAuto(type):
                    return new AbiUnknown(name, $".NET orders the fields of {name} by itself{(isBuiltIn ? ", so it cannot hand over the struct" : "")}.") { IsRefused = isBuiltIn };
                case { TypeKind: TypeKind.Struct } when form is null && BufferOf(type) is var (single, length):
                    Abi one = ManagedType(single, [], (isBuiltIn ? new Marshalling("PSTR", Rules.Field) : marshalling) with { Depth = marshalling.Depth + 1 });
                    return new AbiStruct(name, size => StorageOf(one, size) is { } storage ? Repeat(storage, length) : null) { Problem = _ => one is AbiUnknown unknown ? (name, unknown) : null };
                // As a field, the runtime takes a generic struct like any other.
                case INamedTypeSymbol { TypeKind: TypeKind.Struct, IsGenericType: true } when form is null && rules is Rules.Function or Rules.Com &&
                    Layout(type, 8, marshalling) is { } converted && converted.Description != Layout(type, 8, Untouched)?.Description:
                    return Refused($"The runtime cannot hand over {name}, because the struct is generic and has to be converted.");
                case { TypeKind: TypeKind.Struct } when form is null or Form.Struct && (IsFromComTypes(type) || type.ToDisplayString() == InteropName + "Marshalling.ComVariant"):
                    return new AbiStruct(name, static _ => null) { IsBuiltIn = true };
                case { TypeKind: TypeKind.Struct } when form is null && isBuiltIn && IsHandleRef(type):
                    return rules is Rules.Field ? Refused($"The runtime does not accept a {name} in a struct.") : new AbiNumber(name, "intptr") { IsHandle = true };
                case { TypeKind: TypeKind.Struct } when rules is Rules.None && IsHandleRef(type):
                    return Open();
                // This is how generated code gets an HRESULT that is a struct in C#.
                case { TypeKind: TypeKind.Struct } when form is Form.Error && isGenerated && Layout(type, 8, Untouched) is { Size: 4 }:
                    return new AbiNumber(name, "i4");
                case { TypeKind: TypeKind.Struct } when form is null or Form.Struct:
                    return new AbiStruct(name, size => Layout(type, size, marshalling))
                    {
                        Problem = size => ProblemOf(type, size, marshalling), Origin = (type, rules),
                        Doubt = LostInStruct(type) ?? (IsPartial(type) && !type.GetMembers().OfType<IFieldSymbol>().Any(field => !field.IsStatic)
                            ? $"HAIRS finds no fields in {name}. They may be in generated code, which HAIRS does not read." : null),
                    };
                case { TypeKind: TypeKind.Class } when form is null && rules is not Rules.None && IsHandle(type):
                    return new AbiNumber(name, "intptr") { IsHandle = true };
                case { TypeKind: TypeKind.Class } when isBuiltIn && type.ToDisplayString() == "System.Text.StringBuilder":
                    return rules is Rules.Field ? Refused($"The runtime does not accept a {name} in a struct.") : form switch
                    {
                        Form.LPWStr => new AbiText("PWSTR"),
                        Form.LPTStr when rules is Rules.Function => new AbiText("PWSTR"),
                        Form.LPStr or Form.LPUTF8Str when rules is Rules.Function => new AbiText("PSTR"),
                        null => new AbiText(rules is Rules.Function ? marshalling.Text! : "PWSTR"),
                        _ => Open(),
                    };
                // The runtime hands over a class with a layout as a pointer to its fields, and puts it into another struct as it is.
                case { TypeKind: TypeKind.Class } when isBuiltIn && (form ?? Form.LPStruct) is Form.LPStruct or Form.Struct && InteropAttribute(type.GetAttributes(), "StructLayoutAttribute") is not null:
                    var fields = new AbiStruct(name, size => Layout(type, size, marshalling)) { Problem = size => ProblemOf(type, size, marshalling), Origin = (type, rules) };
                    return rules is Rules.Field ? fields : form is Form.Struct ? Refused($".NET does not accept UnmanagedType.{form} for {name}.") : new AbiPointer(fields) { IsVariable = true };
                default:
                    return Open();
            }
        }

        // The runtime looks at ArraySubType only where there is a choice, and ignores what is none.
        Abi ElementOf(ITypeSymbol item)
        {
            var subtype = (Form)(NumberOf(marshalAs, "ArraySubType") ?? 0);
            bool counts = subtype != 0 && (!isBuiltIn || item.SpecialType switch
            {
                SpecialType.System_Boolean => subtype is Form.Bool or Form.I1 or Form.U1 or Form.VariantBool,
                SpecialType.System_Char => subtype is Form.I1 or Form.U1 or Form.I2 or Form.U2,
                _ => item.SpecialType is SpecialType.System_String or SpecialType.System_Object,
            });
            return ManagedType(item, attributes, marshalling, counts ? subtype : null, depth + 1);
        }

        static AbiNumber Truth(string native, string code) => new(native, code) { IsConverted = true };
        static AbiStruct Converted(string native) => new(native, static _ => null) { IsBuiltIn = true, IsConverted = true };
        AbiUnknown Refused(string reason) => new(name, reason) { IsRefused = true };
        AbiUnknown Custom() => new(name, $"{name} is converted in a way of its own here, so HAIRS cannot tell what Windows gets.");
        AbiUnknown Open() => form is null && isGenerated && type.SpecialType is SpecialType.System_Boolean or SpecialType.System_Char or SpecialType.System_String
                ? new(name, $"The code does not say what Windows gets for this {name}.")
            : marshalling.IsOff ? Refused($"{WithoutMarshalling} cannot hand over this {name}.")
            : form is not null && Storage((type as INamedTypeSymbol)?.EnumUnderlyingType?.SpecialType ?? type.SpecialType) is not null ||
                form is Form.LPStruct && isBuiltIn && type.TypeKind is TypeKind.Struct ? Refused($".NET does not accept UnmanagedType.{form} for {name}.")
            : LostBase(type) is { } lost ? new(name, $"HAIRS does not find the type {lost.Name}, the base of {name}. {OnlySources}")
            : new(name, $"HAIRS cannot tell yet what Windows gets for this {name}." + (type.TypeKind is TypeKind.Class && IsPartial(type) ? " A part of it may be in generated code, which HAIRS does not read." : ""));
    }

    private static bool IsPartial(ITypeSymbol type) => type.DeclaringSyntaxReferences.Any(part => part.GetSyntax() is TypeDeclarationSyntax declaration && declaration.Modifiers.Any(SyntaxKind.PartialKeyword));

    private static INamedTypeSymbol? LostBase(ITypeSymbol type)
    {
        INamedTypeSymbol? parent = type.BaseType;
        while (parent is not (null or { TypeKind: TypeKind.Error }))
            parent = parent.BaseType;
        return parent;
    }

    // The fields of some structs of .NET that code often hands over to Windows. The reference assemblies do not have them, or have
    // them in another order.
    private static string[]? KnownFields(ITypeSymbol type) => type.DeclaringSyntaxReferences.Length != 0 ? null : type.ToDisplayString() switch
    {
        GuidName => ["u4", "u2", "u2", .. Enumerable.Repeat("u1", 8)],
        "System.Threading.NativeOverlapped" => ["intptr", "intptr", "u4", "u4", "intptr"],
        "decimal" => ["u2", "u1", "u1", "u4", "u8"],
        "System.Drawing.Point" or "System.Drawing.Size" => ["i4", "i4"],
        "System.Drawing.PointF" or "System.Drawing.SizeF" => ["r4", "r4"],
        InteropName + "ComTypes.FILETIME" => ["i4", "i4"],
        _ => null,
    };

    private const string WithoutMarshalling = "The project uses DisableRuntimeMarshalling, so .NET";

    // The names of a character in the code page of the system, and of one of UTF-16.
    private const string SingleByte = "CHAR", WideCharacter = "wchar_t";

    // What a Span or a ReadOnlySpan is for, or null if the type is none of them.
    private static ITypeSymbol? SpanItem(ITypeSymbol type) => type is INamedTypeSymbol { Name: "Span" or "ReadOnlySpan", TypeArguments: [var item] } &&
        type.ContainingNamespace?.ToDisplayString() == "System" ? item : null;

    private static bool IsHandleRef(ITypeSymbol type) => type.ToDisplayString() == InteropName + "HandleRef";

    private static bool IsHandle(ITypeSymbol type) => new[] { "SafeHandle", "CriticalHandle" }.Any(name => type.ToDisplayString() == InteropName + name || IsDerivedFrom(type, InteropName + name));

    // One of them can be for a parameter, and another one for the elements of the array in it.
    private static AttributeData? MarshalUsing(IEnumerable<AttributeData> attributes, int depth) => attributes.FirstOrDefault(attribute =>
        attribute.AttributeClass?.ToDisplayString() == InteropName + "Marshalling.MarshalUsingAttribute" && (NumberOf(attribute, "ElementIndirectionDepth") ?? 0) == depth);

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
    /// <param name="Pointer">What leads to the structs in C#, or null if they are handed over by value.</param>
    private sealed record Comparison(string Result, string? Reason = null, (AbiStruct Native, AbiStruct Managed)? Structs = null, AbiPointer? Pointer = null)
    {
        /// <summary>What the two sides have instead of the same size.</summary>
        internal (string Native, string Managed)? Sizes { get; init; }
    }

    private static readonly Comparison Same = new("passed"), Contradiction = new("failed");
    private static Comparison Undecided(string reason) => new("incomplete", reason);

    /// <param name="isInput">Whether Windows takes what C# has, instead of returning something.</param>
    private Comparison Compare(MetadataImage image, Abi native, Abi managed, int pointerSize, bool isInput)
    {
        // What .NET refuses never works, also if it is an element of an array or behind a reference.
        if ((native as AbiUnknown ?? managed as AbiUnknown ?? (managed as AbiPointer)?.Target as AbiUnknown) is { } unknown && (unknown.IsRefused || unknown == native || unknown == managed))
            return unknown.IsRefused ? new("failed", unknown.Reason) : Undecided(unknown.Reason);
        if ((native as AbiArray ?? managed as AbiArray) is { } array)
            return Undecided($"HAIRS compares {array.Name} only in a struct.");
        if (native is AbiStruct wanted && managed is AbiStruct found)
            return new("passed", Structs: (wanted, found));
        // Nothing but a struct can stand for what .NET makes of an array or an object.
        if (managed is AbiStruct { IsConverted: true })
            return Contradiction;
        if (native is AbiStruct || managed is AbiStruct)
            return CompareWithStruct(native, managed, pointerSize);
        if (managed is AbiNumber { Code: "void" } && native is not AbiNumber { Code: "void" })
            return isInput ? new("failed", "Windows reads what the function returns, and the code returns nothing.") : Undecided("The C# method leaves out what Windows returns.");

        // The same is true for a struct that .NET does not take, whatever Windows expects behind the pointer.
        if (native is not AbiPointer { Target: AbiStruct } && managed is AbiPointer { Target: AbiStruct structure } &&
            PointerSizes(pointerSize).Where(size => structure.Layout(size) is null).Select(size => OpenLayout(structure, size, "layout")).FirstOrDefault(open => open.Result == "failed") is { } refused)
            return refused;

        string bytes = CompareStorage(CodeOf(native), CodeOf(managed), pointerSize);
        if (bytes != "passed")
        {
            // An IntPtr can hold a number, but a reference cannot stand for one.
            return bytes == "failed" || native is AbiNumber && managed is not (AbiNumber or AbiPointer { Target: null }) ? Differing(native, managed, pointerSize)
                : OnlyInSomeBuilds(native, managed);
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
            (AbiText { Name: "PSTR" }, AbiPointer { Target: AbiNumber { Code: not ("i1" or "u1" or "i2" or "u2") } unit }) => Undecided($"In C, char* can lead to anything, also to {unit.Name}."),
            (AbiText text, AbiPointer { Target: AbiNumber unit }) => CompareUnits(text, unit),
            (AbiPointer { Target: AbiNumber unit }, AbiText text) => CompareUnits(text, unit),
            (AbiObject expected, AbiObject actual) => CompareObjects(image, expected, actual, isInput),
            // The code can read the table of functions by itself.
            (AbiObject expected, AbiPointer { Target: AbiStruct or AbiPointer or AbiNumber { IsRaw: true } or AbiNumber { Code: "intptr" or "uintptr" } }) =>
                Undecided($"HAIRS cannot tell whether {managed.Name} leads to an object with {expected.Interface}."),
            (AbiPointer { Target: { } expected }, AbiPointer { Target: { } actual } pointer) =>
                CompareTargets(image, expected, actual, pointerSize, isInput, pointer.IsOut) with { Pointer = pointer },
            (AbiPointer { Target: AbiUnknown target }, _) => Undecided(target.Reason),
            (_, AbiPointer { Target: AbiUnknown target }) => Undecided(target.Reason),
            (AbiText { Name: "PSTR" }, AbiPointer { Target: { } target }) => Undecided($"In C, char* can lead to anything, also to {target.Name}."),
            (AbiCallback expected, AbiCallback actual) => CompareCallbacks(image, expected, actual, pointerSize),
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

    private Comparison CompareTargets(MetadataImage image, Abi native, Abi managed, int pointerSize, bool isInput, bool isOut)
    {
        Comparison comparison = (native, managed) switch
        {
            (AbiUnknown, _) or (_, AbiUnknown) or (AbiStruct, AbiStruct) => Compare(image, native, managed, pointerSize, isInput),
            (not AbiStruct, AbiStruct { IsConverted: true }) => Contradiction,
            (AbiNumber { IsRaw: true }, not AbiNumber { Code: "i1" or "u1" }) or (not AbiNumber { Code: "i1" or "u1" }, AbiNumber { IsRaw: true }) =>
                Undecided($"One pointer leads to bytes, and those can be anything, also {(native is AbiNumber { IsRaw: true } ? managed : native).Name}."),
            // Several numbers can stand for the fields of a struct.
            (AbiStruct value, AbiNumber) when PointerSizes(pointerSize)[0] is var smallest && value.Layout(smallest)?.Size is { } needed && SizeOf(managed, smallest) is { } room && needed > room =>
                new(isOut ? "failed" : "incomplete", FormattableString.Invariant($"{native.Name} has {needed} bytes, and {managed.Name} only {room}.") + (isOut ? "" : " That is fine only if the pointer leads to several of them.")),
            (AbiStruct, AbiNumber) or (AbiNumber, AbiStruct) when CompareWithStruct(native, managed, pointerSize) != Same => Undecided($"Only one of {native.Name} and {managed.Name} is a struct."),
            _ => Compare(image, native, managed, pointerSize, isInput),
        };
        return comparison.Sizes is var (expected, actual) ? new("failed", $"Behind the pointer, Windows has {expected}, and the code has {actual}.") : comparison;
    }

    private static int Severity(Comparison comparison) => comparison.Result switch { "passed" => 0, "incomplete" => 1, _ => 2 };

    // What the runtime does for a function in this assembly. Without runtime marshalling, it hands everything over as it is.
    private static Marshalling FunctionRules(IAssemblySymbol assembly, int? charSet) =>
        IsMarshallingDisabled(assembly) ? Disabled : new(IsUnicode(charSet) ? "PWSTR" : "PSTR", Rules.Function);

    private static bool IsMarshallingDisabled(IAssemblySymbol assembly) => assembly.GetAttributes()
        .Any(attribute => attribute.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.DisableRuntimeMarshallingAttribute");

    // The numbers of System.Runtime.InteropServices.CharSet. Auto is Unicode on every Windows that .NET runs on.
    private static bool IsUnicode(int? charSet) => charSet is 3 or 4;

    private static int? DefaultCharSet(IModuleSymbol module) =>
        InteropAttribute(module.GetAttributes(), "DefaultCharSetAttribute")?.ConstructorArguments is [var value] ? NumberOf(value) : null;

    // The numbers of System.Runtime.InteropServices.CallingConvention. Only x86 has more than one, and there, Winapi is StdCall.
    private static string? ConventionOf(int? convention) => convention switch { 1 or 3 => "StdCall", 2 => "Cdecl", 4 => "ThisCall", 5 => "FastCall", _ => null };

    private static string? ConventionOf(IEnumerable<ITypeSymbol> types) => types.Select(type => type.Name).Where(name => name != "CallConvSuppressGCTransition").ToArray() switch
    {
        [] or ["CallConvStdcall"] => "StdCall",
        ["CallConvCdecl"] => "Cdecl",
        ["CallConvThiscall"] => "ThisCall",
        ["CallConvFastcall"] => "FastCall",
        _ => null,
    };

    // A struct in place of a number or a pointer, or the other way around. Around a single field, it takes up what that does.
    private static Comparison CompareWithStruct(Abi native, Abi managed, int pointerSize)
    {
        var sizes = PointerSizes(pointerSize).Select(size => (Native: SizeOf(native, size), Managed: SizeOf(managed, size))).ToArray();
        if (sizes.Any(size => size.Native is null || size.Managed is null))
        {
            Abi unknown = sizes.Any(size => size.Managed is null) ? managed : native;
            return unknown is AbiStruct structure ? OpenLayout(structure, PointerSizes(pointerSize)[^1], "size") : Undecided($"HAIRS cannot tell the size of {unknown.Name}.");
        }

        // A pointer cannot stand for several fields, even if they have the same size.
        var (value, other) = native is AbiStruct wanted ? (wanted, managed) : ((AbiStruct)managed, native);
        IReadOnlyList<LayoutField> fields = value.Layout(PointerSizes(pointerSize)[^1])!.Fields;
        bool isWrapper = fields is [{ Kind: not LayoutKind.Float }], isUntyped = other is AbiNumber or AbiPointer { Target: null };
        // A float has a register of its own, and no struct without one uses it.
        bool isFloat = other is AbiNumber { Code: "r4" or "r8" } && fields.All(field => field.Kind is not LayoutKind.Float);
        // As with numbers, what fits only four-byte pointers is wrong if nobody says that the code is for them.
        if (sizes[^1].Native != sizes[^1].Managed || !isWrapper && !isUntyped || isFloat)
            return Differing(native, managed, pointerSize);
        bool isPointer = CodeOf(other) is "intptr" or "uintptr";
        if (isWrapper && isUntyped && isPointer != fields[0].Kind is LayoutKind.Pointer)
            return OnlyInSomeBuilds(native, managed);
        // C# can see a number as several parts, as with the colors in a COLORREF. But if Windows has the struct, somebody has to put
        // its parts together. And nobody says what a pointer in it leads to, so the C# code should not claim it.
        bool isView = managed is AbiStruct && native is AbiNumber { Code: not ("r4" or "r8") } && !isPointer &&
            fields.All(field => field.Kind is not LayoutKind.Float) && BytesOf(fields).Count == sizes[^1].Managed;
        return sizes.All(size => size.Native == size.Managed) && (isView || isWrapper && (isUntyped || managed is AbiStruct))
            ? Same : Undecided($"{managed.Name} can have the size of {native.Name}, but only one of them is a struct.");
    }

    private static Comparison OnlyInSomeBuilds(Abi native, Abi managed) =>
        Undecided($"{managed.Name} has the size of {(native.Name == managed.Name ? "the one in Windows" : native.Name)} only in some builds.");

    // The names of two types do not always show that their sizes differ. Those of C# do.
    private static Comparison Differing(Abi native, Abi managed, int pointerSize)
    {
        string expected = Size(native), actual = Size(managed);
        return expected == actual || new[] { native, managed }.Any(abi => abi is AbiNumber { Code: "void" }) || IsKeyword(native.Name) && IsKeyword(managed.Name)
            ? Contradiction : new("failed", $"Windows has {expected} here, and the code has {actual}.") { Sizes = (expected, actual) };

        static bool IsKeyword(string name) => name.TrimEnd('*') is "nint" or "nuint" || SyntaxFacts.GetKeywordKind(name.TrimEnd('*')) is not SyntaxKind.None;

        string Size(Abi abi) => PointerSizes(pointerSize).Select(size => SizeOf(abi, size)).Distinct().ToArray() switch
        {
            [1] => "a single byte",
            [var size] => FormattableString.Invariant($"{size} bytes"),
            _ => "as many bytes as a pointer",
        };
    }

    private static long? SizeOf(Abi abi, int pointerSize) => abi switch
    {
        AbiStruct value => value.Layout(pointerSize)?.Size,
        AbiNumber { Code: "void" } => 0,
        AbiNumber { Code: not ("intptr" or "uintptr") } number => number.Code[1] - '0',
        _ => pointerSize,
    };

    // Without a platform, both sizes of pointers have to fit.
    private static int[] PointerSizes(int pointerSize) => pointerSize == 0 ? [4, 8] : [pointerSize];

    // .NET asks an object for the interface that the C# type names, and hands over the pointer that it gets.
    private Comparison CompareObjects(MetadataImage image, AbiObject native, AbiObject managed, bool isInput)
    {
        if (native.Id is not { } wanted)
            return Undecided($"The metadata has no ID for {native.Interface}.");
        // As with structs, the metadata often has only the interface for ANSI text.
        if (!isAnsi && managed.Id is { } stated && native.Interface.EndsWith('A') && native.Interface[..^1] + "W" is var wide &&
            TypesCalled(image, wide, null).Any(type => InterfaceNamed(image, type)?.Id is { } other && (stated == other || stated == wanted)))
            return Undecided(DoubtAboutText(native.Interface, wide, stated != wanted));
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
}
