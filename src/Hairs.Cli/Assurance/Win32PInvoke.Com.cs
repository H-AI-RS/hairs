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
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Hairs.Cli.Assurance;

/// <summary>
/// COM interfaces, compared with those in the metadata. Windows finds a method only by its place in a table, which .NET calls
/// a slot. So a method that is missing or moved leads to a call of another one.
/// </summary>
internal sealed partial class Win32PInvoke
{
    // Every table begins with QueryInterface, AddRef and Release. An interface for IDispatch goes on with four more.
    private const int UnknownSlots = 3, DispatchSlots = 7;

    private readonly Dictionary<(MetadataImage Image, string Type), NativeInterface?> interfaces = [];

    /// <param name="Table">All methods in their order. Those of the base come first.</param>
    /// <param name="Bases">The interfaces from which it is derived, the nearest first.</param>
    private sealed record NativeInterface(string Name, Guid? Id, IReadOnlyList<MethodDefinition> Table, IReadOnlyList<NativeInterface> Bases);

    /// <param name="Methods">The methods that the interface declares itself.</param>
    /// <param name="End">The slot after the last method.</param>
    private sealed record ManagedInterface(IReadOnlyList<(int Slot, IMethodSymbol Method)> Methods, int End, Marshalling Marshalling);

    /// <summary>The slot of a method in the table of its interface.</summary>
    /// <param name="Subject">The name under which HAIRS reviews the method.</param>
    internal sealed record MethodSlot(string Subject, int Slot);

    /// <summary>Whether .NET passes objects of this C# interface to and from Windows.</summary>
    internal static bool IsComInterface(MemberDeclarationSyntax node) => node is InterfaceDeclarationSyntax type &&
        type.AttributeLists.SelectMany(list => list.Attributes).Any(attribute => DeclarationFacts.AttributeName(attribute) is "GeneratedComInterface" or "ComImport");

    private static bool IsComInterface(ITypeSymbol type) => type is INamedTypeSymbol { TypeKind: TypeKind.Interface, IsComImport: true } || IsGenerated(type);

    private static bool IsGenerated(ITypeSymbol type) => InteropAttribute(type.GetAttributes(), "Marshalling.GeneratedComInterfaceAttribute") is not null;

    private static Guid? IdOf(ITypeSymbol type) =>
        InteropAttribute(type.GetAttributes(), "GuidAttribute")?.ConstructorArguments is [{ Value: string text }] && Guid.TryParse(text, out Guid id) ? id : null;

    /// <param name="missing">Why there is no <paramref name="declaration"/>, if there is none.</param>
    internal Evidence CheckInterface(InterfaceDeclarationSyntax? declaration, Reference reference, LayoutProject? project, string missing)
    {
        var properties = new List<Property>();
        LayoutInputs? inputs = null;
        try
        {
            if (reference.Metadata is not { } metadata || string.IsNullOrWhiteSpace(reference.MetadataType))
                return Incomplete("The entry has to name the metadata and an interface in it.");
            MetadataImage image = Open(metadata);
            if (InterfaceNamed(image, reference.MetadataType) is not { } native)
                return Incomplete($"The metadata does not have the interface {reference.MetadataType} with all of its bases.");
            if (declaration is null || project is null)
                return Incomplete(missing);

            ManagedLayout? compiled = Compile(project, emits: false, out string? problem);
            inputs = CaptureLayoutInputs(project, ReferencesFor(project.References.Build.TargetFramework).Pack);
            if (compiled?.Compilation.GetSemanticModel(declaration.SyntaxTree).GetDeclaredSymbol(declaration) is not { } symbol)
                return Incomplete(problem ?? missing);
            if (IsGenerated(symbol) == symbol.IsComImport)
                return Incomplete("Only an interface with either GeneratedComInterface or ComImport can be compared.");

            Guid? id = IdOf(symbol);
            properties.Add(new("id", native.Id is null || id is null ? "incomplete" : native.Id == id ? "passed" : "failed", native.Id?.ToString(), id?.ToString(),
                native.Id is null ? $"The metadata has no ID for {native.Name}." : id is null ? "The interface has no Guid attribute." : null));
            foreach (INamedTypeSymbol parent in symbol.Interfaces.Where(IsComInterface))
            {
                bool isBase = native.Bases.Any(other => other.Id is not null && other.Id == IdOf(parent));
                properties.Add(new("base", isBase ? "passed" : IdOf(parent) is null || native.Bases.Any(other => other.Id is null) ? "incomplete" : "failed",
                    native.Bases.FirstOrDefault()?.Name, parent.Name));
            }

            if (ReadInterface(symbol, declaration, out problem) is not { } managed)
                return Incomplete(problem!);
            if (DoubtAbout(project, symbol, managed) is { } doubt)
                return Incomplete(doubt);
            CompareMethods(image, native, managed, reference, PointerSize(project), properties);
            CompareLength(native, managed, compiled.Compilation, symbol, properties);
            return new Evidence(Overall(properties), reference, properties, null, inputs)
            {
                Slots = [.. from method in managed.Methods
                    let member = DeclarationOf(method.Method)!.AncestorsAndSelf().OfType<MemberDeclarationSyntax>().First()
                    from unit in project.UnitsOf(declaration.SyntaxTree).SelectMany(named => named)
                    where unit.Declaration == member
                    select new MethodSlot(unit.Unit.Name, method.Slot)],
            };
        }
        catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException or ArgumentException or BadImageFormatException)
        {
            return Incomplete(exception.Message);
        }

        // A wrong ID contradicts Windows, whatever the methods are.
        Evidence Incomplete(string problem) => new(Overall(properties) == "failed" ? "failed" : "incomplete", reference, properties, problem, inputs);
    }

    // Null if the metadata lacks the interface or one of its bases, because then the slots are open.
    private NativeInterface? InterfaceNamed(MetadataImage image, string name, int depth = 0)
    {
        if (interfaces.TryGetValue((image, name), out NativeInterface? found))
            return found;

        MetadataReader reader = image.Reader;
        if (depth < DeepestLayout && image.FindType(name) is { } type && type.Attributes.HasFlag(TypeAttributes.Interface))
        {
            NativeInterface?[] parents = [.. type.GetInterfaceImplementations().Select(handle => reader.GetInterfaceImplementation(handle).Interface)
                .Select(parent => image.ResolveLocalType(parent) is { } definition ? InterfaceNamed(image, FullName(reader, definition), depth + 1) : null)];
            // Windows names only the nearest base. A compiler can name the others as well.
            NativeInterface? parent = parents.FirstOrDefault(nearest => parents.All(other => other is not null && (other == nearest || nearest?.Bases.Contains(other) == true)));
            if (parents.Length == 0 || parent is not null)
            {
                found = new(SimpleName(name), ReadGuid(reader, type.GetCustomAttributes()),
                    [.. parent?.Table ?? [], .. type.GetMethods().Select(reader.GetMethodDefinition)], parent is null ? [] : [parent, .. parent.Bases]);
            }
        }

        interfaces[(image, name)] = found;
        return found;
    }

    // Whether an interface with this ID is derived from another one.
    private bool HasBase(MetadataImage image, Guid id, Guid parent) =>
        image.InterfacesById[id].Any(name => InterfaceNamed(image, name)?.Bases.Any(other => other.Id == parent) == true);

    private static ManagedInterface? ReadInterface(INamedTypeSymbol symbol, InterfaceDeclarationSyntax declaration, out string? problem)
    {
        bool isGenerated = IsGenerated(symbol);
        // The numbers of System.Runtime.InteropServices.ComInterfaceType.
        const int dual = 0, unknown = 1;
        AttributeData? type = InteropAttribute(symbol.GetAttributes(), "InterfaceTypeAttribute");
        int? kind = type is null ? isGenerated ? unknown : dual : type.ConstructorArguments is [var value] ? NumberOf(value) : null;
        if (kind is not (dual or unknown) || isGenerated && kind != unknown)
            return Unsupported("HAIRS compares only the methods of InterfaceIsIUnknown and InterfaceIsDual.", out problem);

        // The source generator puts the methods of the base in front. With ComImport, an interface has to repeat them.
        int slot = isGenerated ? FirstSlot(symbol) : kind == dual ? DispatchSlots : UnknownSlots;
        if (slot < 0)
            return Unsupported("The interface is derived from several others.", out problem);

        var methods = new List<(int, IMethodSymbol)>();
        foreach (IMethodSymbol method in MethodsOf(symbol))
        {
            if (DeclarationOf(method)?.Ancestors().Contains(declaration) != true)
                return Unsupported("The methods are in several parts of the interface, so their order is open.", out problem);
            if (!isGenerated && Gap.Match(method.Name) is { Success: true } gap)
            {
                slot += gap.Groups[1].Success ? int.Parse(gap.Groups[1].Value, CultureInfo.InvariantCulture) : 1;
                continue;
            }

            methods.Add((slot++, method));
        }

        problem = null;
        AttributeData? generated = InteropAttribute(symbol.GetAttributes(), "Marshalling.GeneratedComInterfaceAttribute");
        return new(methods, slot, new(!isGenerated ? "BSTR" : NumberOf(generated, "StringMarshalling") switch { 1 => "PSTR", 2 => "PWSTR", _ => null }, IsBuiltIn: !isGenerated));

        static ManagedInterface? Unsupported(string reason, out string? problem)
        {
            problem = reason;
            return null;
        }
    }

    // Where the own methods of a generated interface begin, or -1 if it has several bases.
    private static int FirstSlot(INamedTypeSymbol symbol) => symbol.Interfaces.Where(IsGenerated).ToArray() switch
    {
        [] => UnknownSlots,
        [var parent] when FirstSlot(parent) is >= 0 and var first => first + MethodsOf(parent).Count(),
        _ => -1,
    };

    // A static or a sealed method has no slot, and neither has one that implements another.
    private static IEnumerable<IMethodSymbol> MethodsOf(INamedTypeSymbol symbol) => symbol.GetMembers().OfType<IMethodSymbol>()
        .Where(method => !method.IsStatic && (method.IsAbstract || method.IsVirtual) && method.MethodKind != MethodKind.ExplicitInterfaceImplementation);

    private static SyntaxNode? DeclarationOf(IMethodSymbol method) => (method.AssociatedSymbol ?? method).DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();

    // A method with this name stands for one or more slots that ComImport leaves out.
    private static readonly Regex Gap = new("^_VtblGap[0-9]*(?:_([0-9]{1,4}))?$", RegexOptions.CultureInvariant);

    // Why another build can see other types in the signatures than the selected one, or null.
    private static string? DoubtAbout(LayoutProject project, INamedTypeSymbol symbol, ManagedInterface managed)
    {
        INamedTypeSymbol[] types = [.. managed.Methods.SelectMany(method => method.Method.Parameters.Select(parameter => parameter.Type).Prepend(method.Method.ReturnType))
            .Select(TargetOf).OfType<INamedTypeSymbol>().Concat(symbol.Interfaces).Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default)];
        return types.Where(type => type.TypeKind is not TypeKind.Struct).Select(project.DoubtAbout).FirstOrDefault(doubt => doubt is not null) ??
            // The framework is the same for every build.
            (types.Any(type => type.TypeKind is TypeKind.Struct && type.DeclaringSyntaxReferences.Length != 0) ? project.LayoutDoubt : null);

        static ITypeSymbol TargetOf(ITypeSymbol type) => type switch
        {
            IPointerTypeSymbol pointer => TargetOf(pointer.PointedAtType),
            IArrayTypeSymbol array => TargetOf(array.ElementType),
            _ => type,
        };
    }

    private void CompareMethods(MetadataImage image, NativeInterface native, ManagedInterface managed, Reference reference, int pointerSize, List<Property> properties)
    {
        string[] table = [.. native.Table.Select(method => image.Reader.GetString(method.Name))];
        foreach (string name in (reference.Members ?? new Dictionary<string, string>()).Keys.Where(name => managed.Methods.All(method => method.Method.Name != name)))
            properties.Add(new("member." + name, "incomplete", reference.Members![name], null, "The interface has no method with this name."));

        foreach (var (slot, method) in managed.Methods)
        {
            string property = FormattableString.Invariant($"slot[{slot}]"), name = NameOf(method);
            string? expected = slot < table.Length ? table[slot] : null;
            if (expected is not null && IsSameMethod(expected, name))
            {
                properties.Add(new(property, "passed", expected, method.Name));
                CompareSignature(image, $"{property}.{method.Name}", native.Table[slot], method, managed.Marshalling, pointerSize, properties);
                continue;
            }

            // The slots where a method with this name is missing. If there is none, the name is one of its own.
            int[] elsewhere = [.. Enumerable.Range(0, table.Length).Where(other => IsSameMethod(table[other], name) &&
                !managed.Methods.Any(there => there.Slot == other && NameOf(there.Method) == name))];
            if (expected is null || elsewhere.Length != 0)
            {
                properties.Add(new(property, "failed", expected, method.Name, elsewhere.Length == 0 ? null
                    : $"Windows has {name} in slot {string.Join(" and ", elsewhere)}."));
                continue;
            }

            var signature = new List<Property>();
            CompareSignature(image, property, native.Table[slot], method, managed.Marshalling, pointerSize, signature);
            bool fits = signature.All(found => found.Result != "failed" && !found.Name.EndsWith(".parameterCount", StringComparison.Ordinal));
            properties.Add(new(property, "incomplete", expected, method.Name, name != method.Name ? $"The entry names {name}, but Windows has no such method."
                : !fits ? $"Windows does not know this name, and {expected} has another signature. {OnlyFillsSlot}"
                : $"Windows does not know this name. If {expected} is meant, name it in members."));
        }

        string NameOf(IMethodSymbol method) => reference.Members?.GetValueOrDefault(method.Name) ?? method.Name;
    }

    private const string OnlyFillsSlot = "A method that only fills the slot is fine, as long as nobody calls it.";

    // GetCount and get_Count have the same words, and C# has a set for a put.
    private static bool IsSameMethod(string native, string managed)
    {
        return Words(native) == Words(managed);

        static string Words(string name) => Plain(name.StartsWith("put_", StringComparison.Ordinal) ? "set" + name[3..]
            : name.StartsWith("putref_", StringComparison.Ordinal) ? "set" + name[6..] : name);
    }

    private void CompareSignature(MetadataImage image, string name, MethodDefinition native, IMethodSymbol managed, Marshalling marshalling,
        int pointerSize, List<Property> properties)
    {
        MethodSignature<Abi> signature = native.DecodeSignature(new NativeTypes(image), null);
        var directions = native.GetParameters().Select(image.Reader.GetParameter).ToDictionary(parameter => parameter.SequenceNumber, parameter => parameter.Attributes);
        var wanted = signature.ParameterTypes.Select((type, index) => (Type: type, Direction: directions.GetValueOrDefault(index + 1))).ToList();
        Abi result = signature.ReturnType;
        Abi returned = managed.ReturnsByRef || managed.ReturnsByRefReadonly ? new AbiUnknown("ref", "HAIRS does not know how .NET gets a reference from Windows.")
            : ManagedType(managed.ReturnType, managed.GetReturnTypeAttributes(), marshalling);
        var parameters = managed.Parameters.Select(parameter => ParameterOf(parameter, marshalling)).ToList();
        if (!managed.MethodImplementationFlags.HasFlag(MethodImplAttributes.PreserveSig))
        {
            // .NET checks the HRESULT by itself. What the C# method returns is the last parameter in Windows.
            if (returned is not AbiNumber { Code: "void" })
                parameters.Add((new AbiPointer(returned), false, true));
            returned = new AbiNumber("HRESULT", "i4") { IsConverted = true };
        }

        // .NET adds a number for the language in front of this parameter.
        if (InteropAttribute(managed.GetAttributes(), "LCIDConversionAttribute")?.ConstructorArguments is [var position] && NumberOf(position) is { } language && language >= 0 && language <= parameters.Count)
            parameters.Insert(language, (new AbiNumber("uint", "u4"), null, null));

        // A method of Windows writes a struct that it returns to a pointer in front of the parameters. C# can declare it there.
        if (result is AbiStruct && returned is not AbiStruct && parameters.Count == wanted.Count + 1)
        {
            wanted.Insert(0, (new AbiPointer(result), ParameterAttributes.Out));
            result = returned is AbiNumber { Code: "void" } ? returned : wanted[0].Type;
        }

        Add(name + ".return", result, returned, CompareResult(image, result, returned, pointerSize, marshalling.IsBuiltIn));
        if (wanted.Count != parameters.Count)
        {
            // Many interfaces leave out the parameters of a method that they do not use.
            bool isUnused = parameters.Count == 0 && managed.ReturnType.SpecialType is SpecialType.System_Void or SpecialType.System_Int32;
            properties.Add(new(name + ".parameterCount", isUnused ? "incomplete" : "failed", wanted.Count.ToString(CultureInfo.InvariantCulture),
                parameters.Count.ToString(CultureInfo.InvariantCulture), isUnused ? OnlyFillsSlot : null));
            return;
        }

        for (int index = 0; index < parameters.Count; index++)
        {
            string parameter = FormattableString.Invariant($"{name}.parameter[{index}]");
            var (type, isRead, isWritten) = parameters[index];
            var (expected, direction) = wanted[index];
            Add(parameter, expected, type, Compare(image, expected, type, pointerSize, isInput: !direction.HasFlag(ParameterAttributes.Out) && isWritten != true));
            bool reads = direction.HasFlag(ParameterAttributes.In), writes = direction.HasFlag(ParameterAttributes.Out);
            if (reads && isRead == false || writes && isWritten == false)
            {
                properties.Add(new(parameter + ".direction", "incomplete", Direction(reads, writes), Direction(isRead == true, isWritten == true),
                    writes && isWritten == false ? "Windows writes here, but C# does not take over what it writes." : "Windows reads here, but C# does not hand over a value."));
            }
        }

        void Add(string part, Abi expected, Abi actual, Comparison comparison)
        {
            properties.Add(new(part, comparison.Result, expected.Name, actual.Name, comparison.Reason));
            if (comparison.Structs is var (one, other))
                properties.Add(CompareLayouts(part + ".layout", one, other, pointerSize));
        }

        static string Direction(bool reads, bool writes) => reads && writes ? "in and out" : writes ? "out" : "in";
    }

    // A method of an object returns a struct through a pointer, and a number of the same size without one. Generated code does so
    // as well. But for ComImport, .NET calls a method like any other function, and gets a small struct like a number.
    private Comparison CompareResult(MetadataImage image, Abi native, Abi managed, int pointerSize, bool isBuiltIn) => (native, managed) switch
    {
        (AbiStruct, AbiStruct) when isBuiltIn => Undecided("With ComImport, .NET does not get a struct that a method returns. Declare it as the first parameter, with out."),
        (AbiStruct, not (AbiStruct or AbiUnknown)) => new("failed", "Windows returns a struct through a pointer. Declare it as the first parameter, with out."),
        (not (AbiStruct or AbiUnknown), AbiStruct) when !isBuiltIn => new("failed", $"Generated code gets {managed.Name} through a pointer, because it is a struct. Windows returns {native.Name} without one."),
        _ => Compare(image, native, managed, pointerSize, isInput: false),
    };

    // What a parameter becomes, and whether C# hands a value over and takes one back. Null if a plain pointer leaves that open.
    private static (Abi Type, bool? IsRead, bool? IsWritten) ParameterOf(IParameterSymbol parameter, Marshalling marshalling)
    {
        var attributes = parameter.GetAttributes();
        Abi type = ManagedType(parameter.Type, attributes, marshalling);
        bool isIn = InteropAttribute(attributes, "InAttribute") is not null, isOut = InteropAttribute(attributes, "OutAttribute") is not null;
        return parameter.RefKind switch
        {
            RefKind.None => parameter.Type switch
            {
                { SpecialType: SpecialType.System_String } => (type, true, false),
                IArrayTypeSymbol => (type, isIn || !isOut, isOut),
                { TypeKind: TypeKind.Class } when type is AbiText => (type, isIn || !isOut, isOut || !isIn),
                _ => (type, null, null),
            },
            RefKind.Ref => (new AbiPointer(type), isIn || !isOut, isOut || !isIn),
            RefKind.Out => (new AbiPointer(type), false, true),
            _ => (new AbiPointer(type), true, false),
        };
    }

    // An interface may leave out methods at the end. But Windows can call all of them if a class implements the interface.
    private static void CompareLength(NativeInterface native, ManagedInterface managed, Compilation compilation, INamedTypeSymbol symbol, List<Property> properties)
    {
        int expected = native.Table.Count - UnknownSlots, actual = managed.End - UnknownSlots;
        string? implementer = actual < expected ? TypesOf(compilation.Assembly.GlobalNamespace)
            .Where(type => type.TypeKind is TypeKind.Class or TypeKind.Struct && type.AllInterfaces.Contains(symbol, SymbolEqualityComparer.Default))
            .Select(type => type.ToDisplayString()).Order(StringComparer.Ordinal).FirstOrDefault() : null;
        if (actual <= expected)
        {
            properties.Add(new("methods", implementer is null ? "passed" : "failed", expected.ToString(CultureInfo.InvariantCulture), actual.ToString(CultureInfo.InvariantCulture),
                implementer is not null ? $"{implementer} implements the interface, so Windows can call the methods that are missing."
                : actual < expected ? FormattableString.Invariant($"The code declares only {actual} of {expected}. That is fine as long as no C# class implements the interface.") : null));
        }

        static IEnumerable<INamedTypeSymbol> TypesOf(INamespaceOrTypeSymbol container) => container.GetMembers().OfType<INamespaceOrTypeSymbol>()
            .SelectMany(member => TypesOf(member).Concat(member is INamedTypeSymbol type ? [type] : []));
    }

    /// <summary>
    /// Whether a method or a type that matches is called differently, so that a person can see whether it means the same.
    /// Every method with PreserveSig has an int for its HRESULT, and DeviceState is C# for DEVICE_STATE.
    /// </summary>
    internal static bool HasOtherName(Property property) => property is { Expected: { } expected, Actual: { } actual } &&
        property.Name.StartsWith("slot[", StringComparison.Ordinal) && !property.Name.EndsWith(".layout", StringComparison.Ordinal) &&
        (expected, actual) is not ("HRESULT", "int") && !IsSameMethod(expected, actual);

    /// <summary>
    /// Finds the Windows interface with the name of a C# interface, so that a wrong ID contradicts it. An interface with a name
    /// of its own is found by its ID.
    /// </summary>
    internal NamedPlace FindInterface(Snapshot metadata, InterfaceDeclarationSyntax declaration)
    {
        MetadataImage image = Open(metadata);
        var guid = declaration.AttributeLists.SelectMany(list => list.Attributes).FirstOrDefault(attribute => DeclarationFacts.AttributeName(attribute) == "Guid");
        string[] same = guid?.ArgumentList?.Arguments is [{ Expression: LiteralExpressionSyntax text }] && Guid.TryParse(text.Token.ValueText, out Guid id)
            ? [.. image.InterfacesById[id]] : [];
        string[] named = [.. image.TypesByName[Plain(declaration.Identifier.ValueText)].Where(type => DefinitionsOf(image, type).Any(definition => definition.IsInterface))];
        string[] places = named.Length == 0 ? same : named.Intersect(same).ToArray() is { Length: > 0 } both ? both : named;
        return places.Length == 0 ? Nowhere : places is [var only] ? new(new(metadata, only, null, null), []) : new(null, [.. places.Order(StringComparer.Ordinal)]);
    }
}
