// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;

namespace Hairs.Cli.Assurance;

/// <summary>
/// Compares what a function or a method of an interface gets and returns in C# with what it does in Windows.
/// </summary>
internal sealed partial class Win32PInvoke
{
    /// <param name="IsKept">Whether Windows marks it as const, so that nobody else may change or release it.</param>
    /// <param name="Count">The parameter with the number of elements or of bytes, or null if the metadata names none.</param>
    private sealed record NativeParameter(Abi Type, ParameterAttributes Direction, string? Name, bool IsKept, (int Parameter, bool IsBytes)? Count);

    /// <param name="IsRead">Whether C# hands a value over. Null if a plain pointer leaves that open.</param>
    /// <param name="IsWritten">Whether C# takes a value back. Null if a plain pointer leaves that open.</param>
    /// <param name="Name">Null for a parameter that only .NET adds.</param>
    private sealed record ManagedParameter(Abi Type, bool? IsRead, bool? IsWritten, string? Name = null)
    {
        /// <summary>Whether the code has Out for a plain value, where it changes nothing.</summary>
        internal bool HasUselessOut { get; init; }

        /// <summary>For an array, whether the code says how long it is, and which parameter has the length.</summary>
        internal (bool IsStated, int? Count)? Length { get; init; }

        /// <summary>Whether .NET makes a new value of what comes back.</summary>
        internal bool IsReturned { get; init; }

        /// <summary>Whether it is an array or an object, which .NET copies only where it has to, in the direction that the code names.</summary>
        internal bool IsCopied { get; init; }
    }

    /// <param name="method">A method of an interface, or an import, which is static.</param>
    /// <param name="called">Why Windows can call the method in C#, or null if it only is the other way around.</param>
    private void CompareTypes(MetadataImage image, string name, MethodDefinition native, IMethodSymbol method, Marshalling marshalling, Called? called,
        Platform platform, List<Property> properties)
    {
        int pointerSize = platform.PointerSize;
        MetadataReader reader = image.Reader;
        MethodSignature<Abi> signature = native.DecodeSignature(new NativeTypes(image, platform.Processors), null);
        var declared = native.GetParameters().Select(reader.GetParameter).ToDictionary(parameter => parameter.SequenceNumber);
        List<NativeParameter> wanted = [.. signature.ParameterTypes.Select((type, index) => !declared.TryGetValue(index + 1, out Parameter parameter)
            ? new NativeParameter(type, default, null, false, null)
            : new(type, parameter.Attributes, reader.GetString(parameter.Name) is var text && Numbered.IsMatch(text) ? null : text, IsKept(reader, parameter), CountOf(reader, parameter)))];
        Abi result = signature.ReturnType;

        bool isFunction = method.IsStatic;
        Abi returned = method.ReturnsByRef || method.ReturnsByRefReadonly ? new AbiUnknown("ref", "HAIRS does not know how .NET gets a reference from Windows.")
            : ManagedType(method.ReturnType, method.GetReturnTypeAttributes(), marshalling);
        var parameters = method.Parameters.Select(parameter => ParameterOf(parameter, marshalling, called is not null)).ToList();
        if (isFunction && marshalling == Untouched && method.Parameters.FirstOrDefault(parameter => parameter.RefKind is not RefKind.None) is { } reference)
            parameters[reference.Ordinal] = new(new AbiUnknown("ref", $"{WithoutMarshalling} cannot hand over a reference.") { IsRefused = true }, null, null);
        // Only DllImport has an option for it. LibraryImport always returns what Windows does.
        bool isPreserved = isFunction && method.GetDllImportData() is null || method.MethodImplementationFlags.HasFlag(MethodImplAttributes.PreserveSig);
        bool returnsValue = returned is not AbiNumber { Code: "void" };
        if (!isPreserved)
        {
            // .NET checks the HRESULT by itself. What the C# method returns is the last parameter in Windows.
            if (returnsValue)
                parameters.Add(new(new AbiPointer(returned) { Hint = AddsResult }, false, true));
            returned = new AbiNumber("HRESULT", "i4") { IsConverted = true };
        }

        // .NET adds a number for the language in front of this parameter.
        if (InteropAttribute(method.GetAttributes(), "LCIDConversionAttribute")?.ConstructorArguments is [var position] && NumberOf(position) is { } language && language >= 0 && language <= parameters.Count)
            parameters.Insert(language, new(new AbiNumber("uint", "u4"), null, null));

        // A method of Windows writes a struct that it returns to a pointer in front of the parameters. C# can declare it there.
        if (!isFunction && result is AbiStruct && returned is not AbiStruct && parameters.Count == wanted.Count + 1)
        {
            wanted = [new(new AbiPointer(result), ParameterAttributes.Out, null, false, null), .. wanted.Select(parameter => parameter with { Count = parameter.Count is var (count, isBytes) ? (count + 1, isBytes) : null })];
            result = returned is AbiNumber { Code: "void" } ? returned : wanted[0].Type;
        }

        if (isFunction && returnsValue && result is AbiNumber { Code: "void" })
            properties.Add(new(name + ".return", "failed", "void", returned.Name, "Windows returns nothing here, so the code gets a value without a meaning."));
        else Add(name + ".return", result, returned, isInput: false,
            isInput => isFunction ? Compare(image, result, returned, pointerSize, isInput) : CompareResult(image, result, returned, pointerSize, marshalling.IsBuiltIn, isInput),
            !isPreserved && AttributeValue(reader, native.GetCustomAttributes(), Annotations, "CanReturnMultipleSuccessValuesAttribute") is not null
                ? "Windows has several codes for success here. Without PreserveSig, the code does not see which one it was."
            : returned is not AbiText ? null : isFunction ? ReleasesText : declared.TryGetValue(0, out Parameter value) && IsKept(reader, value) ? StaysInWindows : null);
        bool isOpen = signature.Header.CallingConvention is SignatureCallingConvention.VarArgs && parameters.Count > wanted.Count;
        if (wanted.Count != parameters.Count)
        {
            properties.Add(new(name + ".parameterCount", isOpen ? "incomplete" : "failed", wanted.Count.ToString(CultureInfo.InvariantCulture), parameters.Count.ToString(CultureInfo.InvariantCulture),
                isOpen ? "Windows takes any number of further parameters, and HAIRS cannot tell whether these are right."
                : !isPreserved && returnsValue && parameters.Count == wanted.Count + 1
                    ? AddsResult + (method.ReturnType.SpecialType is SpecialType.System_Int32 ? " If the int is the HRESULT, the method needs PreserveSig." : "") : null));
            if (!isOpen)
                return;
        }

        for (int index = 0; index < wanted.Count; index++)
        {
            string part = FormattableString.Invariant($"{name}.parameter[{index}]");
            NativeParameter expected = wanted[index];
            ManagedParameter actual = parameters[index];
            bool reads = expected.Direction.HasFlag(ParameterAttributes.In), writes = expected.Direction.HasFlag(ParameterAttributes.Out);
            Add(part, expected.Type, actual.Type, !writes && actual.IsWritten != true, isInput => Compare(image, expected.Type, actual.Type, pointerSize, isInput),
                expected.IsKept && writes && actual.Type is AbiPointer { Target: AbiText } ? StaysInWindows : null);

            // Only the names can tell two parameters of the same type apart. Two that are exchanged are no coincidence.
            if (actual.Name is { } own && !IsNamed(expected, own) && wanted.FindIndex(other => IsNamed(other, own)) is >= 0 and var place)
            {
                bool isExchanged = parameters[place].Name is { } there && IsNamed(expected, there);
                properties.Add(new(part + ".name", isExchanged ? "failed" : "incomplete", expected.Name, own, FormattableString.Invariant($"Windows has {own} as parameter[{place}].")));
            }

            string? direction = writes && actual.IsWritten == false ? actual.IsCopied ? "Windows writes here. Without [Out], .NET may not copy that back." : "Windows writes here, but C# does not take over what it writes."
                : reads && actual.IsRead == false ? actual.IsCopied ? "Windows reads here. With [Out] alone, .NET may not hand over what is there." : "Windows reads here, but C# does not hand over a value."
                : actual.HasUselessOut && expected.Type is AbiPointer { Target: AbiNumber { IsRaw: false } or AbiObject or AbiText or AbiPointer }
                    ? "For a plain value, [Out] changes nothing. If it is for what Windows writes, use out." : null;
            if (direction is not null)
                properties.Add(new(part + ".direction", "incomplete", Direction(reads, writes), Direction(actual.IsRead == true, actual.IsWritten == true), direction));
            if (CompareLength(expected, actual, wanted, called) is { } length)
                properties.Add(new(part + ".length", length.Result, ParameterAt(expected.Count?.Parameter), ParameterAt(actual.Length?.Count), length.Reason));
        }

        // Compares what goes in as such. If a class has the interface, Windows calls the method, and everything goes the other way as well.
        void Add(string part, Abi expected, Abi actual, bool isInput, Func<bool, Comparison> compare, string? doubt)
        {
            Comparison comparison = compare(isInput);
            if (called is not null && compare(!isInput) is var other && Severity(other) > Severity(comparison))
                comparison = other with { Result = called.IsCertain ? other.Result : "incomplete", Reason = Sentences(other.Reason, called.Reason) };
            properties.Add(comparison.Result != "passed" ? new(part, comparison.Result, expected.Name, actual.Name, Sentences(comparison.Reason, HintOf(actual)))
                : new(part, doubt is null ? "passed" : "incomplete", expected.Name, actual.Name, doubt));
            if (comparison.Structs is var (one, another))
                properties.Add(CompareLayouts(part + ".layout", one, another, pointerSize, comparison.Pointer, HintOf(actual)));
        }

        static string Direction(bool reads, bool writes) => reads && writes ? "in and out" : writes ? "out" : "in";
        static string? ParameterAt(int? index) => index is null ? null : FormattableString.Invariant($"parameter[{index}]");
        static bool IsNamed(NativeParameter parameter, string name) => parameter.Name is { } other && Plain(other) == Plain(name);
    }

    // The array of a caller is as long as it is. Only for one from Windows, .NET needs the length. But whoever needs it, two
    // parameters cannot both have it.
    private static Comparison? CompareLength(NativeParameter native, ManagedParameter managed, IReadOnlyList<NativeParameter> parameters, Called? called)
    {
        if (managed.Length is not var (isStated, count))
            return null;
        bool isNeeded = managed.IsReturned || called is not null;
        string? because = managed.IsReturned ? null : called?.Reason;
        if (!isStated)
            return isNeeded ? Undecided(Sentences("MarshalAs does not say how many elements there are, so C# gets only the first one.", because)!) : null;
        if (count is not { } stated || native.Count is not var (wanted, isBytes))
            return null;
        if (stated != wanted)
        {
            // Another parameter can have the number of elements that Windows has written.
            bool isWritten = native.Direction.HasFlag(ParameterAttributes.Out) && stated >= 0 && stated < parameters.Count && parameters[stated].Direction.HasFlag(ParameterAttributes.Out);
            return isWritten && !isNeeded ? null : new(isWritten ? "incomplete" : "failed",
                Sentences(FormattableString.Invariant($"Windows counts in parameter[{wanted}], but the code names parameter[{stated}]."), because));
        }

        return isNeeded && isBytes && managed.Type is AbiPointer { Target: not AbiNumber { Code: "i1" or "u1" } }
            ? Undecided(Sentences(FormattableString.Invariant($"Windows counts bytes in parameter[{stated}], and .NET counts elements."), because)!) : null;
    }

    // What the metadata has for a parameter that Windows gives no name.
    private static readonly Regex Numbered = new("^param[0-9]+$", RegexOptions.CultureInvariant);

    private const string AddsResult = "Without PreserveSig, .NET adds what the C# method returns as a last parameter.";
    private const string StaysInWindows = "Windows marks this text as const, so it can be one that Windows keeps. But .NET releases every string that it gets. An IntPtr leaves it alone.";
    private const string ReleasesText = ".NET releases every string that it gets, as if it came from CoTaskMemAlloc. The text that a function returns rarely does. An IntPtr leaves it alone.";

    private static string? Sentences(params string?[] sentences) => string.Join(' ', sentences.OfType<string>()) is { Length: > 0 } text ? text : null;

    private static bool IsKept(MetadataReader reader, Parameter parameter) => AttributeValue(reader, parameter.GetCustomAttributes(), Annotations, "ConstAttribute") is not null;

    // The parameter with the number of elements or of bytes, as the metadata names it, or null.
    private static (int Parameter, bool IsBytes)? CountOf(MetadataReader reader, Parameter parameter)
    {
        foreach (var (attribute, name) in new[] { ("NativeArrayInfoAttribute", "CountParamIndex"), ("MemorySizeAttribute", "BytesParamIndex") })
        {
            if (AttributeValue(reader, parameter.GetCustomAttributes(), Annotations, attribute) is not { } value)
                continue;
            for (int count = value.ReadUInt16(); count > 0; count--)
            {
                value.ReadByte();
                SerializationTypeCode type = value.ReadSerializationTypeCode();
                bool isWanted = value.ReadSerializedString() == name;
                if (type is SerializationTypeCode.String)
                    value.ReadSerializedString();
                else if (type is not (SerializationTypeCode.Int16 or SerializationTypeCode.Int32))
                    return null;
                else if ((type is SerializationTypeCode.Int16 ? value.ReadInt16() : value.ReadInt32()) is var number && isWanted)
                    return (number, name == "BytesParamIndex");
            }
        }

        return null;
    }

    /// <param name="isCalled">Whether Windows calls the method in C#.</param>
    private static ManagedParameter ParameterOf(IParameterSymbol parameter, Marshalling marshalling, bool isCalled = false)
    {
        var attributes = parameter.GetAttributes();
        Abi type = ManagedType(parameter.Type, attributes, marshalling);
        bool isIn = InteropAttribute(attributes, "InAttribute") is not null, isOut = InteropAttribute(attributes, "OutAttribute") is not null;
        (bool? IsRead, bool? IsWritten) direction = parameter.RefKind switch
        {
            RefKind.Ref => (isIn || !isOut, isOut || !isIn),
            RefKind.Out => (false, true),
            not RefKind.None => (true, false),
            _ => parameter.Type switch
            {
                { SpecialType: SpecialType.System_String } => (true, false),
                INamedTypeSymbol { Name: "ReadOnlySpan" } when type is AbiPointer => (true, false),
                INamedTypeSymbol { Name: "Span" } when type is AbiPointer => (true, null),
                IArrayTypeSymbol { ElementType: var item } => (isIn || !isOut, isOut ? true : !isCalled && IsPinned(item) ? null : false),
                { TypeKind: TypeKind.Class } when type is AbiText => (isIn || !isOut, isOut || !isIn),
                { TypeKind: TypeKind.Class } when type is AbiPointer { Target: AbiStruct } => (isIn || !isOut, isOut ? true : IsPinned(parameter.Type) ? null : false),
                _ => (null, null),
            },
        };
        return new(parameter.RefKind is RefKind.None ? type : new AbiPointer(type) { IsVariable = true, IsOut = parameter.RefKind is RefKind.Out }, direction.IsRead, direction.IsWritten, parameter.Name)
        {
            HasUselessOut = isOut && parameter.RefKind is RefKind.None && type is AbiNumber,
            IsReturned = parameter.RefKind is RefKind.Ref or RefKind.Out,
            IsCopied = parameter.RefKind is RefKind.None && parameter.Type.TypeKind is TypeKind.Array or TypeKind.Class && parameter.Type.SpecialType is not SpecialType.System_String,
            Length = type is AbiPointer { IsArray: true } ? LengthOf(parameter, attributes, marshalling.IsBuiltIn) : null,
        };

        // .NET hands over an object in its own place if it has nothing to convert there, so C# sees what Windows writes. But the
        // runtime copies every array of structs.
        bool IsPinned(ITypeSymbol item) => NumberOf(InteropAttribute(attributes, "MarshalAsAttribute"), "ArraySubType") is null && ManagedType(item, [], marshalling) switch
        {
            AbiNumber number => !number.IsConverted && number.Name != SingleByte,
            AbiStruct => !marshalling.IsBuiltIn,
            AbiPointer { Target: AbiStruct } when item.TypeKind is TypeKind.Class =>
                Layout(item, 8, marshalling) is { Texts.Count: 0 } converted && converted.Description == Layout(item, 8, Untouched)?.Description,
            AbiPointer => true,
            _ => false,
        };
    }

    // What the attributes of an array say about its length. The source generator does not accept an array from Windows without it.
    private static (bool IsStated, int? Count)? LengthOf(IParameterSymbol parameter, IEnumerable<AttributeData> attributes, bool isBuiltIn)
    {
        AttributeData? marshalAs = InteropAttribute(attributes, "MarshalAsAttribute"), marshalUsing = isBuiltIn ? null : MarshalUsing(attributes, 0);
        int? count = NumberOf(marshalAs, "SizeParamIndex");
        if (marshalUsing?.NamedArguments.FirstOrDefault(argument => argument.Key == "CountElementName").Value.Value is string name)
            count = ((IMethodSymbol)parameter.ContainingSymbol).Parameters.FirstOrDefault(other => other.Name == name)?.Ordinal;
        bool isStated = count is not null || NumberOf(marshalAs, "SizeConst") is not null;
        return isStated || isBuiltIn ? (isStated, count) : null;
    }

    // What an attribute for generated code says about text.
    private static Marshalling GeneratedRules(AttributeData generated, IAssemblySymbol assembly)
    {
        var marshaller = generated.NamedArguments.FirstOrDefault(argument => argument.Key == "StringMarshallingCustomType").Value.Value as ITypeSymbol;
        string? text = NumberOf(generated, "StringMarshalling") switch { 1 => "PSTR", 2 => "PWSTR", _ => TextOf(marshaller) };
        return new(text, Rules.Generated, IsCustom: text is null && marshaller is not null) { IsDisabled = IsMarshallingDisabled(assembly) };
    }

    // Why another build can see other types in the signatures than the selected one, or null.
    private static string? DoubtAbout(LayoutProject project, IEnumerable<IMethodSymbol> methods, IEnumerable<INamedTypeSymbol> others)
    {
        var types = new HashSet<INamedTypeSymbol>(others, SymbolEqualityComparer.Default);
        foreach (IMethodSymbol method in methods)
            VisitMethod(method);
        return types.Where(type => type.TypeKind is not TypeKind.Struct).Select(project.DoubtAbout).FirstOrDefault(doubt => doubt is not null) ??
            // The framework is the same for every build.
            (types.Any(type => type.TypeKind is TypeKind.Struct && type.DeclaringSyntaxReferences.Length != 0) ? project.LayoutDoubt : null);

        void VisitMethod(IMethodSymbol method)
        {
            foreach (ITypeSymbol type in method.Parameters.Select(parameter => parameter.Type).Prepend(method.ReturnType))
                Visit(type);
        }

        void Visit(ITypeSymbol type)
        {
            switch (type)
            {
                case IPointerTypeSymbol pointer:
                    Visit(pointer.PointedAtType);
                    break;
                case IArrayTypeSymbol array:
                    Visit(array.ElementType);
                    break;
                case IFunctionPointerTypeSymbol function:
                    VisitMethod(function.Signature);
                    break;
                case INamedTypeSymbol named when types.Add(named):
                    foreach (ITypeSymbol argument in named.TypeArguments)
                        Visit(argument);
                    if (named.DelegateInvokeMethod is { } invoke)
                        VisitMethod(invoke);
                    break;
            }
        }
    }
}
