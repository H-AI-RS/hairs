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

    /// <param name="method">A method of an interface, an import, which is static, or the one of a delegate.</param>
    /// <param name="called">Why Windows can call the method in C#, or null if it only is the other way around.</param>
    /// <param name="hasObject">Whether a delegate stands for a method, so that its first parameter is the object.</param>
    private void CompareTypes(MetadataImage image, string name, MethodDefinition native, IMethodSymbol method, Marshalling marshalling, Called? called,
        Platform platform, List<Property> properties, bool hasObject = false)
    {
        compared.Clear();
        int pointerSize = platform.PointerSize;
        MetadataReader reader = image.Reader;
        MethodSignature<Abi> signature = native.DecodeSignature(new NativeTypes(image, platform.Processors), null);
        // An interface has the letter in its own name, such as IShellLinkA. Without a letter, the other parameters can say it.
        isAnsi = reader.GetString(native.Name).EndsWith('A') || reader.GetString(reader.GetTypeDefinition(native.GetDeclaringType()).Name).EndsWith('A') ||
            signature.ParameterTypes.Any(type => type.Name == "PSTR") && signature.ParameterTypes.All(type => type.Name != "PWSTR");
        List<NativeParameter> wanted = ParametersOf(reader, native, signature);
        Abi result = signature.ReturnType;

        bool isFunction = method.IsStatic || method.MethodKind is MethodKind.DelegateInvoke;
        var parameters = method.Parameters.Select(parameter => ParameterOf(parameter, marshalling, called is not null)).ToList();
        // Only DllImport has an option for it. LibraryImport always returns what Windows does.
        bool isPreserved = isFunction && method.GetDllImportData() is null || method.MethodImplementationFlags.HasFlag(MethodImplAttributes.PreserveSig);
        Abi returned = ResultOf(method, marshalling, isPreserved);
        if (isFunction && !isPreserved && marshalling.IsOff)
        {
            properties.Add(new(name + ".return", "failed", result.Name, returned.Name, $"{WithoutMarshalling} refuses PreserveSig = false."));
            return;
        }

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
        if ((!isFunction || hasObject) && result is AbiStruct && returned is not AbiStruct && parameters.Count == wanted.Count + (hasObject ? 2 : 1))
        {
            NativeParameter place = new(new AbiPointer(result), ParameterAttributes.Out, null, false, null);
            wanted = [place, .. Shifted(wanted)];
            result = returned is AbiNumber { Code: "void" } ? returned : place.Type;
        }

        if (hasObject)
            wanted = [new(new AbiPointer(null), ParameterAttributes.In, null, false, null), .. Shifted(wanted)];

        if (isFunction && returnsValue && result is AbiNumber { Code: "void" })
            properties.Add(new(name + ".return", "failed", "void", returned.Name, "Windows returns nothing here, so the code gets a value without a meaning."));
        else Add(name + ".return", result, returned, isInput: false,
            isInput => hasObject && result is AbiStruct ? new("failed", "Windows returns the struct of a method through a pointer. Declare it as the second parameter, with out.")
                : isFunction ? Compare(image, result, returned, pointerSize, isInput) : CompareResult(image, result, returned, pointerSize, marshalling.IsBuiltIn, isInput),
            !isPreserved && AttributeValue(reader, native.GetCustomAttributes(), Annotations, "CanReturnMultipleSuccessValuesAttribute") is not null
                ? "Windows has several codes for success here. Without PreserveSig, the code does not see which one it was."
            : returned is not AbiText ? null : isFunction ? ReleasesText
                : native.GetParameters().Select(reader.GetParameter).Any(parameter => parameter.SequenceNumber == 0 && IsKept(reader, parameter)) ? StaysInWindows : null);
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
                expected.IsKept && writes && actual.Type is AbiPointer { Target: AbiText } ? StaysInWindows : isFunction && writes && actual.IsWritten != false ? DoubtAboutWritten(actual.Type) : null);
            if (CompareName(wanted, parameters, index) is { } exchanged)
                properties.Add(new(part + ".name", exchanged.Result, expected.Name, actual.Name, exchanged.Reason));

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
            if (called is not null && (marshalling.IsBuiltIn && HasHandle(actual) ? new("failed", "Windows calls the method, and there .NET cannot make or return an object for a handle.") : compare(!isInput)) is var other &&
                Severity(other) > Severity(comparison))
                comparison = other with { Result = called.IsCertain ? other.Result : "incomplete", Reason = Sentences(other.Reason, called.Reason) };
            properties.Add(comparison.Result != "passed" ? new(part, comparison.Result, expected.Name, actual.Name, Sentences(comparison.Reason, HintOf(actual)))
                : new(part, doubt is null ? "passed" : "incomplete", expected.Name, actual.Name, doubt));
            if (comparison.Structs is var (one, another))
                properties.AddRange(CompareStructs(image, part + ".layout", one, another, pointerSize, comparison.Pointer, isInput, HintOf(actual)));
        }

        // The same parameters behind another one.
        static IEnumerable<NativeParameter> Shifted(IEnumerable<NativeParameter> parameters) =>
            parameters.Select(parameter => parameter with { Count = parameter.Count is var (count, isBytes) ? (count + 1, isBytes) : null });
    }

    private static string Direction(bool reads, bool writes) => reads && writes ? "in and out" : writes ? "out" : "in";

    private static string? ParameterAt(int? index) => index is null ? null : FormattableString.Invariant($"parameter[{index}]");

    private static List<NativeParameter> ParametersOf(MetadataReader reader, MethodDefinition method, MethodSignature<Abi> signature)
    {
        var declared = method.GetParameters().Select(reader.GetParameter).ToDictionary(parameter => parameter.SequenceNumber);
        return [.. signature.ParameterTypes.Select((type, index) => !declared.TryGetValue(index + 1, out Parameter parameter)
            ? new NativeParameter(type, default, null, false, null)
            : new(type, parameter.Attributes, reader.GetString(parameter.Name) is var text && Numbered.IsMatch(text) ? null : text, IsKept(reader, parameter), CountOf(reader, parameter)))];
    }

    // Only the names can tell two parameters of the same type apart. Two that are exchanged are no coincidence.
    private static Comparison? CompareName(IReadOnlyList<NativeParameter> native, IReadOnlyList<ManagedParameter> managed, int index)
    {
        if (managed[index].Name is not { } own || IsNamed(native[index], own) ||
            Enumerable.Range(0, native.Count).Where(other => IsNamed(native[other], own)).Cast<int?>().FirstOrDefault() is not { } place)
            return null;
        bool isExchanged = managed[place].Name is { } there && IsNamed(native[index], there);
        return new(isExchanged ? "failed" : "incomplete", FormattableString.Invariant($"Windows has {own} as parameter[{place}]."));

        static bool IsNamed(NativeParameter parameter, string name) => parameter.Name is { } other && Plain(other) == Plain(name);
    }

    // .NET reads a struct again that Windows has changed, and not everything in it can come back.
    private static string? DoubtAboutWritten(Abi type)
    {
        if (type is not AbiPointer { Target: AbiStruct { IsBuiltIn: false, Layout: var layout } } || layout(8) is not { Types: var types })
            return null;
        return types.Any(field => field.Type is AbiText)
            ? "Windows writes here. After the call, .NET releases the text in the struct, as if it came from CoTaskMemAlloc. That is fine only if Windows leaves these pointers alone. An IntPtr avoids it."
            : types.Any(field => field.Type is AbiNumber { IsHandle: true }) ? "Windows writes here. If it changes the handle in the struct, .NET throws an exception, because it cannot make an object for it there." : null;
    }

    /// <param name="method">An import, a method of an interface, or the one of a delegate.</param>
    /// <param name="isCalled">Whether Windows calls a delegate. Then it is a contradiction anyway if that returns a class for a handle.</param>
    private static Abi ResultOf(IMethodSymbol method, Marshalling marshalling, bool isPreserved, bool isCalled = false)
    {
        if (method.ReturnsByRef || method.ReturnsByRefReadonly)
            return new AbiUnknown("ref", "HAIRS does not know how .NET gets a reference from Windows.");
        Abi result = ManagedType(method.ReturnType, method.GetReturnTypeAttributes(), marshalling);
        string? refused = marshalling.Rules is not Rules.Function ? null
            : method.ReturnType is IArrayTypeSymbol ? "The runtime cannot return an array."
            : result is AbiNumber { IsHandle: true } && !isCalled ? CannotMake(method.ReturnType)
            : result is AbiStruct { IsConverted: true } && isPreserved ? "The runtime cannot return a VARIANT."
            : result is AbiStruct { IsConverted: false } && !isPreserved ? "Without PreserveSig, the runtime cannot return a struct." : null;
        return refused is null ? result : new AbiUnknown(result.Name, refused) { IsRefused = true };
    }

    // Why the runtime cannot make an object of this class for a handle that it gets, or null.
    private static string? CannotMake(ITypeSymbol type) => IsHandleRef(type) ? $"The runtime cannot make a {type.Name} of a handle that it gets."
        : type.IsAbstract ? $"{type.Name} is abstract, so the runtime cannot make one of a handle that it gets."
        // The reference assemblies of .NET leave out some constructors, and generated code can add one to a partial class.
        : type is INamedTypeSymbol { DeclaringSyntaxReferences.Length: not 0, InstanceConstructors: var constructors } && !IsPartial(type) && constructors.All(constructor => constructor.Parameters.Length != 0)
            ? $"{type.Name} has no constructor without parameters, so the runtime cannot make one of a handle that it gets." : null;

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
        if (parameter.RefKind is not RefKind.None && marshalling.IsOff)
            return new(new AbiUnknown("ref", $"{WithoutMarshalling} cannot hand over a reference.") { IsRefused = true }, null, null);

        var attributes = parameter.GetAttributes();
        Abi type = ManagedType(parameter.Type, attributes, marshalling);
        if (parameter.RefKind is not RefKind.None && marshalling.Rules is Rules.Function or Rules.Com)
        {
            string? refused = type is AbiNumber { IsHandle: true } ? CannotMake(parameter.Type)
                : parameter.RefKind is RefKind.Out && type is AbiStruct { IsBuiltIn: false } && HasHandle(type) ? $"The runtime cannot make an object for the handle that Windows puts into {type.Name}." : null;
            if (refused is not null)
                type = new AbiUnknown(type.Name, refused) { IsRefused = true };
        }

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
        return new(parameter.RefKind is RefKind.None ? type : new AbiPointer(type) { IsVariable = true, IsOut = parameter.RefKind is RefKind.Out }, direction.IsRead, direction.IsWritten, parameter.Name is { Length: > 0 } name ? name : null)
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
                Layout(item, 8, marshalling)?.Description is { } converted && converted == Layout(item, 8, Untouched)?.Description,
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
    /// <param name="others">Types whose own members do not count.</param>
    /// <param name="whole">A struct or a delegate that counts with all of its parts.</param>
    private static string? DoubtAbout(LayoutProject project, IReadOnlyCollection<IMethodSymbol> methods, IEnumerable<INamedTypeSymbol> others, INamedTypeSymbol? whole = null)
    {
        var types = new HashSet<INamedTypeSymbol>(others, SymbolEqualityComparer.Default);
        if (whole is not null)
            Visit(whole);
        foreach (IMethodSymbol method in methods)
            VisitMethod(method);
        return types.Where(type => type.TypeKind is not TypeKind.Struct).Select(project.DoubtAbout).FirstOrDefault(doubt => doubt is not null) ??
            // The framework is the same for every build.
            (types.Any(type => type.TypeKind is TypeKind.Struct && type.DeclaringSyntaxReferences.Length != 0) ? project.LayoutDoubt : null) ??
            methods.Concat<ISymbol>(types.Where(type => type.TypeKind is TypeKind.Delegate)).SelectMany(symbol => symbol.DeclaringSyntaxReferences)
                .Select(place => project.DoubtAboutNames(place.SyntaxTree, place.GetSyntax())).FirstOrDefault(doubt => doubt is not null);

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
                    // A field can have a function or an object, which has a declaration of its own.
                    else if (named.DeclaringSyntaxReferences.Length != 0 && named.TypeKind is TypeKind.Struct or TypeKind.Class)
                    {
                        foreach (IFieldSymbol field in named.GetMembers().OfType<IFieldSymbol>().Where(field => !field.IsStatic))
                            Visit(field.Type);
                    }

                    break;
            }
        }
    }
}
