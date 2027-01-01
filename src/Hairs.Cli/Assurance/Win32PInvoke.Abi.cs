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

        /// <summary>The field that tells Windows how long the struct is, because there are several versions of it.</summary>
        internal string? SizeField { get; init; }
    }

    /// <summary>A pointer to a function.</summary>
    /// <param name="Read">Reads what the function gets and returns. Null if HAIRS does not look at it.</param>
    private sealed record AbiCallback(string Name, Func<Callback?>? Read = null) : Abi(Name);

    /// <param name="Convention">The calling convention, or null if HAIRS does not know it.</param>
    private sealed record Callback(string? Convention, Abi Result, IReadOnlyList<Abi> Parameters);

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
        public Abi GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode == PrimitiveTypeCode.Char ? new AbiNumber("wchar_t", "u2")
            : Scalar((SignatureTypeCode)typeCode) is { } scalar ? new AbiNumber(InCSharp(scalar), scalar) : Unknown(typeCode.ToString());

        public Abi GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => Read(reader.GetTypeDefinition(handle));

        public Abi GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            string name = reader.GetString(reader.GetTypeReference(handle).Name);
            if (image.IsGuid(handle))
                return new AbiStruct(name, static _ => GuidStorage);
            (int Processors, Abi Type)[] found = [.. image.Resolve(handle, around).Select(type => (ProcessorsOf(reader, type.GetCustomAttributes()), Read(type)))
                .Where(type => (type.Item1 & processors) != 0)];
            return found switch
            {
                [] => new AbiUnknown(name, $"The metadata does not define {name}{(processors == EveryProcessor ? "" : $" for {ProcessorNames(processors)}")}."),
                [var (_, only)] => only,
                [(_, AbiNumber first), ..] when found.All(type => type.Type == first) => first,
                _ when found.All(type => type.Type is AbiStruct) => new AbiStruct(name, LayoutFor) { Doubt = Differs(name), SizeField = ((AbiStruct)found[0].Type).SizeField },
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
                return new AbiCallback(name, () => ReadCallback(image, type, processors));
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

            return new AbiStruct(name, size => Layout(image, type, size, processors, depth)) { SizeField = SizeFieldOf(reader, type) };
        }

        private static AbiUnknown Unknown(string name) => new(name, $"HAIRS cannot read the type {name} of the metadata.");

        // The field comes first, and has a name such as cbSize, dwLength or SizeOfStruct. The metadata marks only those with the name cbSize.
        private static string? SizeFieldOf(MetadataReader reader, TypeDefinition type) =>
            type.GetFields().Select(field => reader.GetString(reader.GetFieldDefinition(field).Name)).FirstOrDefault() is { } first && SizeName.IsMatch(first) ? first : null;

        private static readonly Regex SizeName = new("^(?:cb|(?:[a-z]{1,4}_?)?(?:[Ss]ize|[Ll]ength|[A-Za-z]*(?:Struct|Info|Total)Size|Struct(?:ure)?|[Ss]ize[Oo]f(?:This)?[Ss]truct))$",
            RegexOptions.CultureInvariant);
    }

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

        /// <summary>Whether the project has no runtime marshalling. Then generated code takes a char as it is.</summary>
        internal bool IsDisabled { get; init; }

        /// <summary>Whether it is for a delegate, which Windows calls.</summary>
        internal bool IsDelegate { get; init; }

        /// <summary>How many structs are around the type.</summary>
        internal int Depth { get; init; }
    }

    private static readonly Marshalling Untouched = new(null, Rules.None);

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
        string name = type is INamedTypeSymbol { SpecialType: SpecialType.None } ? type.Name : type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
        if (type.TypeKind == TypeKind.Error)
            return new AbiUnknown(name, $"HAIRS does not find the type {name}. {OnlySources}");

        Rules rules = marshalling.Rules;
        bool isBuiltIn = marshalling.IsBuiltIn, isGenerated = rules is Rules.Generated;
        // Nothing but the type counts if nobody converts it.
        AttributeData? marshalAs = depth == 0 && rules is not Rules.None ? InteropAttribute(attributes, "MarshalAsAttribute") : null;
        Form? form = element ?? (marshalAs is null ? null : FormOf(marshalAs));
        if (marshalAs is not null && form is null)
            return Custom();
        if (isGenerated && MarshalUsing(attributes, depth) is { ConstructorArguments: [var marshaller] })
            return type.SpecialType is SpecialType.System_String && TextOf(marshaller.Value as ITypeSymbol) is { } encoded ? new AbiText(encoded) : Custom();
        if (isGenerated && SpanItem(type) is null && InteropAttribute(type.GetAttributes(), "Marshalling.NativeMarshallingAttribute") is not null)
            return Custom();

        Abi abi = Read();
        return form is null && abi is not AbiUnknown && rules is Rules.Com or Rules.Function &&
            (type.SpecialType is SpecialType.System_Boolean or SpecialType.System_Char or SpecialType.System_String or SpecialType.System_Object ||
                (rules is Rules.Com ? type is IArrayTypeSymbol : abi is AbiText))
            ? abi with
            {
                Hint = rules is Rules.Com ? $"With ComImport, {name} becomes {abi.Name} unless MarshalAs says otherwise."
                    : $"{(marshalling.IsDelegate ? "In a delegate" : "With DllImport")}, {name} becomes {abi.Name} unless {(abi is AbiText or AbiNumber { IsConverted: false } ? "CharSet or " : "")}MarshalAs says otherwise.",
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
                        Form.U2 or Form.I2 => new AbiNumber("wchar_t", "u2"),
                        Form.U1 or Form.I1 when isBuiltIn => new AbiNumber(SingleByte, "u1"),
                        null when rules is Rules.None or Rules.Com || marshalling.Text == "PWSTR" || marshalling is { IsDisabled: true, Text: null, IsCustom: false } => new AbiNumber("wchar_t", "u2"),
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
                            new AbiArray(marshalling.Text == "PWSTR" ? new AbiNumber("wchar_t", "u2") : new AbiNumber(SingleByte, "u1"), length),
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
                case { SpecialType: SpecialType.System_IntPtr or SpecialType.System_UIntPtr }:
                    return form is null or Form.SysInt or Form.SysUInt ? new AbiNumber(name, "intptr") : Open();
                case INamedTypeSymbol { EnumUnderlyingType.SpecialType: var underlying } when Storage(underlying) is { } code:
                    return form is null || IsDefault(code, form.Value) ? new AbiNumber(name, code) : Open();
                case { SpecialType: var special } when Storage(special) is { } code:
                    return form is null || IsDefault(code, form.Value) ? new AbiNumber(name, code) : Open();
                case IPointerTypeSymbol { PointedAtType: var target } when form is null:
                    return new AbiPointer(target.SpecialType == SpecialType.System_Void ? null : ManagedType(target, [], Untouched));
                case IFunctionPointerTypeSymbol { Signature: var signature } when form is null or Form.FunctionPtr:
                    return new AbiCallback(name, () => ReadCallback(signature));
                case INamedTypeSymbol { DelegateInvokeMethod: { } invoke } when form is Form.FunctionPtr || form is null && rules is not (Rules.Com or Rules.None):
                    return new AbiCallback(name, () => ReadCallback(invoke));
                // In an array, the runtime makes every object a pointer to its interface, whatever ArraySubType says.
                case IArrayTypeSymbol { Rank: 1, ElementType: { TypeKind: TypeKind.Class, SpecialType: SpecialType.None } item }
                    when isBuiltIn && (form is Form.LPArray || form is null && rules is Rules.Function):
                    return new AbiPointer(new AbiUnknown(item.Name, $"HAIRS cannot tell yet what Windows gets for a {item.Name} in an array.")) { IsArray = true };
                case IArrayTypeSymbol { Rank: 1, ElementType: var item } when form is Form.LPArray && rules is not Rules.Field || form is null && rules is Rules.Generated or Rules.Function:
                    return new AbiPointer(ElementOf(item)) { IsArray = true };
                case IArrayTypeSymbol { Rank: 1, ElementType: var item } when form is Form.ByValArray && rules is Rules.Field && NumberOf(marshalAs, "SizeConst") is > 0 and var count:
                    return new AbiArray(ElementOf(item), count);
                case IArrayTypeSymbol when form is Form.SafeArray || form is null && rules is Rules.Com or Rules.Field:
                    return new AbiPointer(Converted("SAFEARRAY"));
                case INamedTypeSymbol when form is null && isGenerated && SpanItem(type) is { } item:
                    return new AbiPointer(ElementOf(item)) { IsArray = true };
                // Neither of the two ways to use COM knows the interfaces of the other one.
                case { TypeKind: TypeKind.Interface } when form is null or Form.Interface && (isBuiltIn ? IsImported(type) : IsGenerated(type)):
                    return new AbiObject(name, IdOf(type));
                case { TypeKind: TypeKind.Struct } when KnownFields(type) is not null:
                    var known = new AbiStruct(name, size => StorageOf(KnownFields(type)!, size));
                    return form is null or Form.Struct ? known : form is Form.LPStruct && isBuiltIn && type.ToDisplayString() == GuidName ? new AbiPointer(known) : Open();
                case { TypeKind: TypeKind.Struct } when form is null or Form.Struct && (IsFromComTypes(type) || type.ToDisplayString() == InteropName + "Marshalling.ComVariant"):
                    return new AbiStruct(name, static _ => null) { IsBuiltIn = true };
                case { TypeKind: TypeKind.Struct } when form is null && isBuiltIn && type.ToDisplayString() == InteropName + "HandleRef":
                    return new AbiNumber(name, "intptr");
                // This is how generated code gets an HRESULT that is a struct in C#.
                case { TypeKind: TypeKind.Struct } when form is Form.Error && isGenerated && Layout(type, 8, Untouched) is { Size: 4 }:
                    return new AbiNumber(name, "i4");
                case { TypeKind: TypeKind.Struct } when form is null or Form.Struct:
                    return new AbiStruct(name, size => Layout(type, size, marshalling))
                    {
                        Doubt = IsPartial(type) && !type.GetMembers().OfType<IFieldSymbol>().Any(field => !field.IsStatic)
                            ? $"HAIRS finds no fields in {name}. They may be in generated code, which HAIRS does not read." : null,
                    };
                case { TypeKind: TypeKind.Class } when form is null && IsHandle(type):
                    return new AbiNumber(name, "intptr");
                case { TypeKind: TypeKind.Class } when isBuiltIn && type.ToDisplayString() == "System.Text.StringBuilder":
                    return form switch
                    {
                        Form.LPWStr => new AbiText("PWSTR"),
                        Form.LPTStr when rules is Rules.Function => new AbiText("PWSTR"),
                        Form.LPStr or Form.LPUTF8Str when rules is Rules.Function => new AbiText("PSTR"),
                        null => new AbiText(rules is Rules.Function ? marshalling.Text! : "PWSTR"),
                        _ => Open(),
                    };
                // The runtime hands over a class with a layout as a pointer to its fields, and puts it into another struct as it is.
                case { TypeKind: TypeKind.Class } when isBuiltIn && (form ?? Form.LPStruct) is Form.LPStruct or Form.Struct && InteropAttribute(type.GetAttributes(), "StructLayoutAttribute") is not null:
                    var fields = new AbiStruct(name, size => Layout(type, size, marshalling));
                    return rules is Rules.Field ? fields : new AbiPointer(fields) { IsVariable = true };
                default:
                    return Open();
            }
        }

        Abi ElementOf(ITypeSymbol item)
        {
            int subtype = isBuiltIn && item.TypeKind is TypeKind.Interface ? 0 : NumberOf(marshalAs, "ArraySubType") ?? 0;
            return ManagedType(item, attributes, marshalling, subtype == 0 ? null : (Form)subtype, depth + 1);
        }

        static AbiNumber Truth(string native, string code) => new(native, code) { IsConverted = true };
        static AbiStruct Converted(string native) => new(native, static _ => null) { IsBuiltIn = true, IsConverted = true };
        AbiUnknown Custom() => new(name, $"{name} is converted in a way of its own here, so HAIRS cannot tell what Windows gets.");
        AbiUnknown Open() => form is null && isGenerated && type.SpecialType is SpecialType.System_Boolean or SpecialType.System_Char or SpecialType.System_String
                ? new(name, $"The code does not say what Windows gets for this {name}.")
            : rules is Rules.None ? new(name, $"{WithoutMarshalling} cannot hand over this {name}.") { IsRefused = true }
            : form is not null && Storage((type as INamedTypeSymbol)?.EnumUnderlyingType?.SpecialType ?? type.SpecialType) is not null
                ? new(name, $".NET does not accept UnmanagedType.{form} for {name}.") { IsRefused = true }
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
        "System.Drawing.Point" or "System.Drawing.Size" => ["i4", "i4"],
        "System.Drawing.PointF" or "System.Drawing.SizeF" => ["r4", "r4"],
        InteropName + "ComTypes.FILETIME" => ["i4", "i4"],
        _ => null,
    };

    private const string WithoutMarshalling = "The project uses DisableRuntimeMarshalling, so .NET";

    // The name of a character in the code page of the system.
    private const string SingleByte = "CHAR";

    // What a Span or a ReadOnlySpan is for, or null if the type is none of them.
    private static ITypeSymbol? SpanItem(ITypeSymbol type) => type is INamedTypeSymbol { Name: "Span" or "ReadOnlySpan", TypeArguments: [var item] } &&
        type.ContainingNamespace?.ToDisplayString() == "System" ? item : null;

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
        if ((native as AbiUnknown ?? managed as AbiUnknown) is { } unknown)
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

        string bytes = CompareStorage(CodeOf(native), CodeOf(managed), pointerSize);
        if (bytes != "passed")
        {
            // An IntPtr can hold a number, but a reference cannot stand for one.
            return bytes == "failed" || native is AbiNumber && managed is not (AbiNumber or AbiPointer { Target: null }) ? Differing(native, managed, pointerSize)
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
            (AbiNumber { IsRaw: true }, not AbiNumber { Code: "i1" or "u1" }) or (not AbiNumber { Code: "i1" or "u1" }, AbiNumber { IsRaw: true }) =>
                Undecided($"One pointer leads to bytes, and those can be anything, also {(native is AbiNumber { IsRaw: true } ? managed : native).Name}."),
            (not AbiStruct, AbiStruct { IsConverted: true }) => Contradiction,
            // Several numbers can stand for the fields of a struct.
            (AbiStruct value, AbiNumber) when PointerSizes(pointerSize)[0] is var smallest && value.Layout(smallest)?.Size is { } needed && SizeOf(managed, smallest) is { } room && needed > room =>
                new(isOut ? "failed" : "incomplete", FormattableString.Invariant($"{native.Name} has {needed} bytes, and {managed.Name} only {room}.") + (isOut ? "" : " That is fine only if the pointer leads to several of them.")),
            (AbiStruct, AbiNumber) or (AbiNumber, AbiStruct) when CompareWithStruct(native, managed, pointerSize) != Same => Undecided($"Only one of {native.Name} and {managed.Name} is a struct."),
            _ => Compare(image, native, managed, pointerSize, isInput),
        };
        return comparison.Sizes is var (expected, actual) ? new("failed", $"Behind the pointer, Windows has {expected}, and the code has {actual}.") : comparison;
    }

    private bool isInCallback;

    // Windows calls the function. So its parameters come from Windows, and its result goes there.
    private Comparison CompareCallbacks(MetadataImage image, AbiCallback native, AbiCallback managed, int pointerSize)
    {
        // These names stand for any function.
        if (native.Name is "FARPROC" or "NEARPROC" or "PROC")
            return Same;
        if (isInCallback || native.Read is null || managed.Read is null)
            return Undecided("HAIRS does not compare a function that another function gets.");
        if (native.Read() is not { Convention: { } convention } wanted)
            return Undecided($"HAIRS cannot read the function {native.Name} of the metadata.");
        if (managed.Read() is not { Convention: { } stated } found)
            return Undecided($"HAIRS cannot tell how .NET makes a function of {managed.Name}.");
        if (convention != stated)
            return new("failed", $"Windows calls the function with {convention}, and the code says {stated}.");
        if (wanted.Parameters.Count != found.Parameters.Count)
            return new("failed", FormattableString.Invariant($"Windows calls the function with {wanted.Parameters.Count} parameter{(wanted.Parameters.Count == 1 ? "" : "s")}, and the code has {found.Parameters.Count}."));

        isInCallback = true;
        Comparison worst = Same;
        try
        {
            var parts = wanted.Parameters.Zip(found.Parameters, (one, other) => (Native: one, Managed: other, IsInput: false)).Append((wanted.Result, found.Result, true)).ToArray();
            for (int index = 0; index < parts.Length; index++)
            {
                var (one, other, isInput) = parts[index];
                Comparison comparison = Compare(image, one, other, pointerSize, isInput);
                if (comparison.Structs is var (structure, another))
                    comparison = CompareLayouts("", structure, another, pointerSize, comparison.Pointer, null) is var layout ? new(layout.Result, layout.Reason) : Same;
                if (Severity(comparison) <= Severity(worst))
                    continue;
                string part = isInput ? "its result" : FormattableString.Invariant($"its parameter[{index}]");
                worst = new(comparison.Result, Sentences($"In the function, {part} is {other.Name}, and Windows has {one.Name}.", comparison.Reason, HintOf(other)));
            }
        }
        finally
        {
            isInCallback = false;
        }

        return worst;
    }

    private static int Severity(Comparison comparison) => comparison.Result switch { "passed" => 0, "incomplete" => 1, _ => 2 };

    private static Callback? ReadCallback(MetadataImage image, TypeDefinition type, int processors)
    {
        MetadataReader reader = image.Reader;
        MethodDefinition[] methods = [.. type.GetMethods().Select(reader.GetMethodDefinition).Where(method => reader.StringComparer.Equals(method.Name, "Invoke"))];
        if (methods is not [var invoke] || AttributeValue(reader, type.GetCustomAttributes(), "System.Runtime.InteropServices", "UnmanagedFunctionPointerAttribute") is not { } attribute)
            return null;
        MethodSignature<Abi> signature = invoke.DecodeSignature(new NativeTypes(image, processors), null);
        return new(ConventionOf(attribute.ReadInt32()), signature.ReturnType, signature.ParameterTypes);
    }

    /// <param name="function">What a function pointer leads to, or the method of a delegate.</param>
    private static Callback? ReadCallback(IMethodSymbol function)
    {
        if (function.ReturnsByRef || function.ReturnsByRefReadonly)
            return null;
        if (function.MethodKind is MethodKind.FunctionPointerSignature)
        {
            // Such a function gets exactly what Windows hands over.
            return new(function.CallingConvention switch
            {
                SignatureCallingConvention.CDecl => "Cdecl",
                SignatureCallingConvention.StdCall => "StdCall",
                SignatureCallingConvention.ThisCall => "ThisCall",
                SignatureCallingConvention.FastCall => "FastCall",
                SignatureCallingConvention.Unmanaged => ConventionOf(function.UnmanagedCallingConventionTypes),
                _ => "the convention of C#",
            }, ManagedType(function.ReturnType, [], Untouched), [.. function.Parameters.Select(parameter => ParameterOf(parameter, Untouched).Type)]);
        }

        // The runtime makes no function of a generic delegate.
        if (function.ContainingType.IsGenericType)
            return null;
        AttributeData? attribute = InteropAttribute(function.ContainingType.GetAttributes(), "UnmanagedFunctionPointerAttribute");
        Marshalling marshalling = FunctionRules(function.ContainingAssembly, NumberOf(attribute, "CharSet") ?? DefaultCharSet(function.ContainingModule)) with { IsDelegate = true };
        return new(attribute?.ConstructorArguments is [var convention] ? ConventionOf(NumberOf(convention)) : "StdCall",
            ManagedType(function.ReturnType, function.GetReturnTypeAttributes(), marshalling), [.. function.Parameters.Select(parameter => ParameterOf(parameter, marshalling).Type)]);
    }

    // What the runtime does for a function in this assembly. Without runtime marshalling, it hands everything over as it is.
    private static Marshalling FunctionRules(IAssemblySymbol assembly, int? charSet) =>
        IsMarshallingDisabled(assembly) ? Untouched : new(IsUnicode(charSet) ? "PWSTR" : "PSTR", Rules.Function);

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
            return Undecided((unknown as AbiStruct)?.Doubt ?? $"HAIRS cannot tell the size of {unknown.Name}.");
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
        // C# can see a number as several parts, as with the colors in a COLORREF. But if Windows has the struct, somebody has to put
        // its parts together. And nobody says what a pointer in it leads to, so the C# code should not claim it.
        bool isView = managed is AbiStruct && native is AbiNumber { Code: not ("r4" or "r8") } &&
            fields.All(field => field.Kind is not LayoutKind.Float) && BytesOf(fields).Count == sizes[^1].Managed;
        return sizes.All(size => size.Native == size.Managed) && (isView || isWrapper && (isUntyped || managed is AbiStruct))
            ? Same : Undecided($"{managed.Name} can have the size of {native.Name}, but only one of them is a struct.");
    }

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
            .Select(item => (item.Size, item.Expected, item.Actual, Comparison: CompareLayouts(native, managed, item.Expected, item.Actual, pointer))).ToArray();
        var (shown, expected, actual, comparison) = results.MaxBy(item => Severity(item.Comparison));
        return new(name, comparison.Result, expected?.Description, actual?.Description, Sentences(comparison.Reason,
            comparison.Reason is null || results.All(item => item.Comparison.Result == comparison.Result) ? null
                : $"This is so for pointers of {(shown == 4 ? "four" : "eight")} bytes. If the code is not for them, select a platform with --platform."));
    }

    private static Comparison CompareLayouts(AbiStruct native, AbiStruct managed, LayoutStorage? expected, LayoutStorage? actual, AbiPointer? pointer)
    {
        if (expected is null)
            return Undecided(native.Doubt ?? $"HAIRS cannot read the layout of {native.Name} in the metadata yet.");
        if (actual is null)
            return Undecided(managed.Doubt ?? $"HAIRS cannot tell the layout of {managed.Name}. It reads only structs of the project whose fields are numbers, pointers, text, arrays of a fixed length or such structs.");

        // Windows ends some structs with a list of any length, and declares only its first element.
        bool isTarget = pointer is { IsArray: false };
        if (isTarget && expected.List is var (start, element) && expected.Size != actual.Size)
        {
            var before = expected with { Fields = [.. expected.Fields.Where(field => field.Offset < start)], Texts = [.. expected.Texts.Where(text => text.Offset < start)] };
            if (actual.Size < expected.Size && CompareStorage(before with { Size = Align(start, expected.Alignment) }, actual) == "passed")
                return Undecided($"The struct leaves out the list at the end of {native.Name}. That is fine as long as Windows does not need it here.");
            if (actual.Size > expected.Size && Repeat(element, (int)Math.Min(int.MaxValue, (actual.Size - start) / element.Size)) is { } list)
            {
                expected = before with
                {
                    Size = Align(start + list.Size, expected.Alignment), Fields = [.. before.Fields, .. list.Fields.Select(field => field with { Offset = start + field.Offset })],
                    Texts = [.. before.Texts, .. list.Texts.Select(text => (start + text.Offset, text.Name))],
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

        // A string in a struct can have the right place and still be of the wrong kind.
        var text = expected.Texts.Join(actual.Texts, one => one.Offset, other => other.Offset, (one, other) => (one.Offset, Native: one.Name, Managed: other.Name))
            .Select(pair => (pair.Offset, pair.Native, pair.Managed, CompareTexts(new(pair.Native), new(pair.Managed), isInput: true).Result)).OrderBy(pair => pair.Result == "failed" ? 0 : 1)
            .FirstOrDefault(pair => pair.Result != "passed");
        // Behind a pointer, more bytes than Windows knows do no harm.
        bool isLonger = isTarget && actual.Size > expected.Size && expected.Fields.ToHashSet().IsSubsetOf(actual.Fields);
        string result = isLonger ? "incomplete" : CompareStorage(expected, actual);
        if (text.Result == "failed" && result != "failed" || text.Result is not null && result == "passed")
        {
            return new(text.Result, FormattableString.Invariant($"At byte {text.Offset}, Windows has {text.Native}, and the code has {text.Managed}.") +
                (text.Managed == "PSTR" ? " A string in a struct becomes PSTR unless its StructLayout or MarshalAs says otherwise." : ""));
        }

        return new(result, result == "passed" ? expected.Fields.Any(field => !IsCovered(field, actual)) ? "The code does not name every field that Windows has." : null
            : isLonger ? FormattableString.Invariant($"The struct begins like the one in Windows, but has {actual.Size} bytes instead of {expected.Size}. Some methods take a longer struct as well.")
            : expected.Size != actual.Size ? FormattableString.Invariant($"The struct has {actual.Size} bytes in the code, and {expected.Size} in Windows.")
            : Difference(expected, actual));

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

    /// <summary>The layout of a C# type, or null if HAIRS cannot tell it.</summary>
    /// <param name="marshalling">Who hands it over. The runtime can convert its fields. Anybody else takes them as they are.</param>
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
        AttributeData? layout = InteropAttribute(type.GetAttributes(), "StructLayoutAttribute");
        int? kind = layout is null && type.TypeKind is TypeKind.Struct ? sequential : layout is null ? null : layout.ConstructorArguments is [var value] ? NumberOf(value) : null;
        if (kind is not (sequential or explicitly))
            return null;

        bool isUnicode = IsUnicode(NumberOf(layout, "CharSet") ?? DefaultCharSet(type.ContainingModule));
        Marshalling within = (marshalling.IsBuiltIn ? new Marshalling(isUnicode ? "PWSTR" : "PSTR", Rules.Field) : Untouched) with { Depth = marshalling.Depth + 1 };
        AttributeData? inline = type.GetAttributes().FirstOrDefault(attribute => attribute.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.InlineArrayAttribute");
        var fields = new List<(long? Offset, LayoutStorage Storage)>();
        foreach (IFieldSymbol field in type.GetMembers().OfType<IFieldSymbol>().Where(field => !field.IsStatic))
        {
            int? offset = kind == explicitly && InteropAttribute(field.GetAttributes(), "FieldOffsetAttribute")?.ConstructorArguments is [var position] ? NumberOf(position) : null;
            if (kind == explicitly && offset is null || StorageOf(ReadField(field), pointerSize) is not { } storage)
                return null;
            fields.Add((offset, storage));
        }

        if (inline is not null)
            return fields is [var (_, item)] && inline.ConstructorArguments is [var length] && NumberOf(length) is { } count ? Repeat(item, count) : null;
        return Layout(kind == explicitly, NumberOf(layout, "Pack") ?? 0, NumberOf(layout, "Size") ?? 0, fields, pointerSize);

        // A property or a parameter can stand for the field.
        static SyntaxNode? PartOf(IFieldSymbol field) => (field.AssociatedSymbol ?? field).DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax().FirstAncestorOrSelf<TypeDeclarationSyntax>();

        Abi ReadField(IFieldSymbol field)
        {
            if (!field.IsFixedSizeBuffer && inline is null)
                return ManagedType(field.Type, field.GetAttributes(), within);
            // The runtime cannot convert the elements of a fixed buffer. It leaves them alone only if there is nothing to convert.
            ITypeSymbol item = field is { IsFixedSizeBuffer: true, Type: IPointerTypeSymbol { PointedAtType: var element } } ? element : field.Type;
            if (marshalling.IsBuiltIn && (item.SpecialType is SpecialType.System_Boolean || item.SpecialType is SpecialType.System_Char && !isUnicode))
                return new AbiUnknown(item.Name, "The runtime cannot convert it.");
            Abi one = ManagedType(item, [], within with { Text = null, Rules = Rules.None });
            return field.IsFixedSizeBuffer ? new AbiArray(one, field.FixedSize) : one;
        }
    }

    private static LayoutStorage? StorageOf(string[] fields, int pointerSize) =>
        Layout(false, 0, 0, [.. fields.Select(code => ((long?)null, StorageOf(new AbiNumber(code, code), pointerSize)!))], pointerSize);

    // What a field takes up, or null if HAIRS cannot tell it.
    private static LayoutStorage? StorageOf(Abi abi, int pointerSize) => abi switch
    {
        AbiUnknown or AbiNumber { Code: "void" } => null,
        AbiNumber { Code: not ("intptr" or "uintptr") } number => NumberStorage(number.Code),
        AbiStruct value => value.Layout(pointerSize),
        AbiArray array => StorageOf(array.Element, pointerSize) is { } element ? Repeat(element, array.Count) : null,
        AbiText text => PointerStorage(pointerSize) with { Texts = [(0, text.Name)] },
        _ => PointerStorage(pointerSize),
    };

    // An array in a struct takes up what its elements do, one after the other.
    private static LayoutStorage? Repeat(LayoutStorage element, int count)
    {
        const long most = 4096;
        if (count <= 0 || element.Fields.Count * (long)count > most)
            return null;
        long[] starts = [.. Enumerable.Range(0, count).Select(index => index * element.Size)];
        return new(FormattableString.Invariant($"{element.Description}[{count}]"), element.Size * count, element.Alignment,
            [.. starts.SelectMany(start => element.Fields.Select(field => field with { Offset = start + field.Offset }))])
        {
            Stated = [.. starts.SelectMany(start => element.Stated.Select(part => (start + part.Offset, part.Size)))],
            Texts = [.. starts.SelectMany(start => element.Texts.Select(text => (start + text.Offset, text.Name)))],
        };
    }
}
