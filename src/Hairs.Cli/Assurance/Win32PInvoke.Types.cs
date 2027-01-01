// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Hairs.Cli.Assurance;

/// <summary>
/// Structs and delegates on their own, because not all of them are part of an import or an interface. Code can read a struct
/// from a buffer. And a delegate can stand for a function that Windows calls, for a method of an object that the code finds by
/// its slot, or for a function that it looks up while it runs.
/// </summary>
internal sealed partial class Win32PInvoke
{
    /// <param name="declaration">A struct, or a class that .NET hands over as one.</param>
    /// <param name="missing">Why there is no <paramref name="declaration"/>, if there is none.</param>
    internal Evidence CheckStruct(TypeDeclarationSyntax? declaration, Reference reference, LayoutProject? project, string missing) =>
        CheckType(declaration, reference, project, missing, CompareStruct);

    /// <param name="missing">Why there is no <paramref name="declaration"/>, if there is none.</param>
    internal Evidence CheckDelegate(DelegateDeclarationSyntax? declaration, Reference reference, LayoutProject? project, string missing) =>
        CheckType(declaration, reference, project, missing, CompareDelegate);

    /// <summary>
    /// Whether a declaration is a struct or a delegate for other code than C#: "struct" or "delegate" if it says so, and "plain"
    /// if only its name can. Null for anything else.
    /// </summary>
    internal static string? KindOfType(MemberDeclarationSyntax node)
    {
        string[] attributes = [.. node.AttributeLists.SelectMany(list => list.Attributes).Select(DeclarationFacts.AttributeName).OfType<string>()];
        // Windows gets what the marshaller makes of a type, and it has no generic ones.
        return attributes.Contains("NativeMarshalling") || node is TypeDeclarationSyntax { TypeParameterList: not null } or DelegateDeclarationSyntax { TypeParameterList: not null } ? null : node switch
        {
            DelegateDeclarationSyntax => attributes.Contains("UnmanagedFunctionPointer") ? "delegate" : "plain",
            // With Auto, .NET orders the fields by itself.
            TypeDeclarationSyntax type and not InterfaceDeclarationSyntax when node.AttributeLists.SelectMany(list => list.Attributes)
                .FirstOrDefault(attribute => DeclarationFacts.AttributeName(attribute) == "StructLayout") is { } layout =>
                layout.ArgumentList?.Arguments.FirstOrDefault()?.Expression.ToString().Split('.')[^1] == "Auto" ? null : "struct",
            TypeDeclarationSyntax type and (StructDeclarationSyntax or RecordDeclarationSyntax { ClassOrStructKeyword.RawKind: (int)SyntaxKind.StructKeyword }) => type.Members.OfType<FieldDeclarationSyntax>().Any(field => field.Modifiers.Any(SyntaxKind.FixedKeyword) ||
                field.AttributeLists.SelectMany(list => list.Attributes).Any(attribute => DeclarationFacts.AttributeName(attribute) == "MarshalAs")) ? "struct" : "plain",
            _ => null,
        };
    }

    /// <param name="compare">Adds the results to the list, or returns why it cannot compare the type.</param>
    private Evidence CheckType(MemberDeclarationSyntax? declaration, Reference reference, LayoutProject? project, string missing,
        Func<MetadataImage, Reference, INamedTypeSymbol, Platform, List<Property>, string?> compare)
    {
        var properties = new List<Property>();
        LayoutInputs? inputs = null;
        try
        {
            if (reference.Metadata is not { } metadata || string.IsNullOrWhiteSpace(reference.MetadataType))
                return Incomplete("The entry has to name the metadata and a type in it.");
            if (reference.Documentation is { } documentation && (documentation.SetLastError is null || string.IsNullOrWhiteSpace(documentation.Locator)))
                return Incomplete("An entry with documentation has to name the place there, and what it says about SetLastError.");
            MetadataImage image = Open(metadata);
            if (reference.Documentation is { } pinned)
                ReadSnapshot(pinned.File, pinned.Version, pinned.Fingerprint);
            if (!image.TypesNamed(reference.MetadataType).Any())
                return Incomplete($"The metadata does not have the type {reference.MetadataType}.");
            if (declaration is null || project is null)
                return Incomplete(missing);

            ManagedLayout? compiled = Compile(project, out string? problem);
            inputs = CaptureLayoutInputs(project, ReferencesFor(project.References.Build.TargetFramework).Pack);
            if (compiled?.Compilation.GetSemanticModel(declaration.SyntaxTree).GetDeclaredSymbol(declaration) is not INamedTypeSymbol symbol)
                return Incomplete(problem ?? missing);
            if (symbol.GetAttributes().Concat(symbol.DelegateInvokeMethod is { } invoke ? invoke.GetReturnTypeAttributes().Concat(invoke.Parameters.SelectMany(parameter => parameter.GetAttributes())) : [])
                .Select(MissingName).FirstOrDefault(name => name is "UnmanagedFunctionPointer" or "MarshalAs" or "In" or "Out" or "StructLayout" or "InlineArray") is { } lost)
                return Incomplete($"HAIRS does not find the attribute {lost}, so it cannot tell what .NET does. {OnlySources}");
            if ((DoubtAbout(project, [], [], symbol) ?? project.RulesDoubt) is { } doubt)
                return Incomplete(doubt);
            return compare(image, reference, symbol, PlatformOf(project), properties) is { } open ? Incomplete(open)
                : new Evidence(Overall(properties), reference, properties, MissingFor(compiled, properties), inputs);
        }
        catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException or ArgumentException or BadImageFormatException)
        {
            return Incomplete(exception.Message);
        }

        Evidence Incomplete(string problem) => new("incomplete", reference, properties, problem, inputs);
    }

    private string? CompareStruct(MetadataImage image, Reference reference, INamedTypeSymbol symbol, Platform platform, List<Property> properties)
    {
        string name = SimpleName(reference.MetadataType!);
        if (!image.TypesNamed(reference.MetadataType!).All(type => IsBasedOn(image.Reader, type, "ValueType")))
            return $"{name} is no struct in the metadata.";
        Abi native = new NativeTypes(image, platform.Processors).Merge(name, image.TypesNamed(reference.MetadataType!));
        if (native is AbiUnknown unknown)
            return unknown.Reason;
        if (InteropAttribute(symbol.GetAttributes(), "Marshalling.NativeMarshallingAttribute") is not null)
            return $"{symbol.Name} has a marshaller of its own, so Windows gets another struct.";
        if (symbol.IsGenericType)
            return $"{symbol.Name} is generic, so its layout depends on how the code uses it.";
        compared.Clear();
        // An entry names the struct for one kind of text, so there is no doubt which one is meant.
        isAnsi = IsForAnsi(image, name, "ValueType");

        // .NET converts the fields of a struct that it copies, and nobody does so behind a pointer. Most structs are the same
        // either way. A struct with text or objects is only for .NET, and so is one that says with MarshalAs what .NET has to do,
        // unless the project has switched that off for imports.
        bool isOff = IsMarshallingDisabled(symbol.ContainingAssembly);
        Abi converted = ManagedType(symbol, [], new Marshalling("PSTR", Rules.Function)) switch { AbiPointer { Target: { } target } => target, var type => type };
        Abi asItIs = symbol.IsUnmanagedType ? ManagedType(symbol, [], Untouched) : converted;
        if (converted is not AbiStruct first || asItIs is not AbiStruct second)
            return (converted as AbiUnknown ?? asItIs as AbiUnknown)?.Reason ?? $"HAIRS cannot tell the layout of {symbol.Name}.";
        int[] sizes = PointerSizes(platform.PointerSize);
        // What the runtime cannot convert, such as text in a fixed buffer, can only be used as it is.
        if (sizes.All(size => first.Layout(size) is null))
            first = second;
        List<Property> results = Compare(first);
        if (sizes.Any(size => first.Layout(size)?.Description != second.Layout(size)?.Description) && (isOff || !HasMarshalAs(symbol, 0)) &&
            Compare(second) is var others && (Overall(results), Overall(others)) is var (one, two) && one != two)
        {
            bool isFirst = two == "failed" || one == "passed";
            List<Property> better = isFirst ? results : others, worse = isFirst ? others : results;
            string result = Overall(worse);
            results = [better[0] with { Result = "incomplete", Reason = Sentences(OnlyOne(isFirst, isOff), worse.First(property => property.Result == result).Reason, better[0].Reason) }, .. better.Skip(1)];
        }

        properties.AddRange(results);
        return null;

        List<Property> Compare(AbiStruct managed)
        {
            if (native is AbiStruct structure)
                return CompareStructs(image, "layout", structure, managed, platform.PointerSize, new AbiPointer(managed), isInput: true, null);
            // A handle is a struct only in the metadata.
            Comparison comparison = this.Compare(image, native, managed, platform.PointerSize, isInput: true);
            return [new("layout", comparison.Result, CodeOf(native), managed.Layout(sizes[^1])?.Description, comparison.Reason)];
        }

        static bool HasMarshalAs(ITypeSymbol type, int depth) => depth < DeepestLayout && type.DeclaringSyntaxReferences.Length != 0 && type.GetMembers().OfType<IFieldSymbol>()
            .Where(field => !field.IsStatic).Any(field => InteropAttribute(field.GetAttributes(), "MarshalAsAttribute") is not null || field.Type.TypeKind is TypeKind.Struct && HasMarshalAs(field.Type, depth + 1));
    }

    private static string OnlyOne(bool isConverted, bool isOff)
    {
        string converting = isOff ? "Marshal.PtrToStructure" : "DllImport or Marshal.PtrToStructure", plain = isOff ? "with DllImport or behind a pointer" : "behind a pointer";
        return isConverted ? $"This is so if .NET converts the struct, as with {converting}. As it is in memory, for example {plain}, it differs."
            : $"This is so for the struct as it is in memory, for example {plain}. If .NET converts it, as with {converting}, it differs.";
    }

    private string? CompareDelegate(MetadataImage image, Reference reference, INamedTypeSymbol symbol, Platform platform, List<Property> properties)
    {
        IMethodSymbol invoke = symbol.DelegateInvokeMethod!;
        var (convention, marshalling, savesError) = ReadDelegate(symbol);
        MetadataReader reader = image.Reader;
        if (reference.EntryPoint is { } export)
        {
            if (FunctionNamed(image, reference.MetadataType!, export, platform, out string? problem) is not var (function, _))
                return problem;
            AddConvention(ConventionOf(function.GetImport().Attributes));
            properties.Add(CompareLastError(reader, function, reference.Documentation, new("", symbol.Name, [], false, convention, savesError, marshalling)));
            return CompareCalls("signature", function, hasObject: false);
        }

        if (savesError && marshalling.IsOff)
            properties.Add(new("setLastError", "failed", BooleanText(false), BooleanText(true), $"{WithoutMarshalling} refuses SetLastError."));
        if (reference.Member is { } member)
        {
            if (MethodNamed(image, reference.MetadataType!, member, out string? problem) is not var (slot, method))
                return problem;
            AddConvention("StdCall");
            return CompareCalls(FormattableString.Invariant($"slot[{slot}].{reader.GetString(method.Name)}"), method, hasObject: true);
        }

        TypeDefinition[] types = [.. image.TypesNamed(reference.MetadataType!).Where(type => (ProcessorsOf(reader, type) & platform.Processors) != 0)];
        string name = SimpleName(reference.MetadataType!);
        if (types.Length > 1)
            return $"{name} is not the same on every processor. Select one with --platform.";
        if (types is not [var type] || !IsBasedOn(reader, type, "MulticastDelegate"))
            return types.Length == 0 ? $"The metadata does not define {name} for {ProcessorNames(platform.Processors)}." : $"{name} is no function in the metadata. For a method or an export, the entry also needs member or entryPoint.";
        if (IsAnyFunction(name))
            return $"{name} stands for any function, so there is nothing to compare.";
        if (ReadCallback(image, type, platform.Processors) is not { } wanted)
            return $"HAIRS cannot read the function {name} of the metadata.";
        if (ReadCallback(invoke) is not { } found)
            return $"{symbol.Name} returns a reference. HAIRS cannot tell what Windows gets for that.";
        compared.Clear();
        isAnsi = IsForAnsi(image, name, "MulticastDelegate");
        AddConvention(wanted.Convention);
        if (!IsGeneric())
            CompareCalled(image, wanted, found, platform.PointerSize, properties);
        return null;

        string? CompareCalls(string place, MethodDefinition native, bool hasObject)
        {
            if (!IsGeneric())
                CompareTypes(image, place, native, invoke, marshalling, null, platform, properties, hasObject);
            return null;
        }

        void AddConvention(string? expected) => properties.Add(new("callingConvention", expected is null || convention is null ? "incomplete" : expected == convention ? "passed" : "failed",
            expected, convention, convention is null ? "HAIRS does not know this calling convention." : null));

        bool IsGeneric()
        {
            if (symbol.IsGenericType)
                properties.Add(new("signature", "failed", SimpleName(reference.MetadataType!), symbol.Name, $".NET makes no function of a generic delegate, and {symbol.Name} is one."));
            return symbol.IsGenericType;
        }
    }

    // What an entry compares for a function that Windows calls. Code can also get such a function and call it itself.
    private void CompareCalled(MetadataImage image, Callback<NativeParameter> wanted, Callback<ManagedParameter> found, int pointerSize, List<Property> properties)
    {
        if (wanted.Parameters.Count != found.Parameters.Count)
        {
            properties.Add(new("signature.parameterCount", "failed", FormattableString.Invariant($"{wanted.Parameters.Count}"), FormattableString.Invariant($"{found.Parameters.Count}")));
            return;
        }

        foreach (CalledPart part in PartsOf(wanted, found))
        {
            string name = $"signature.{part.Name}";
            if (part.Aspect is { } aspect)
            {
                properties.Add(new($"{name}.{aspect}", part.Comparison!.Result, part.Expected, part.Actual, part.Comparison.Reason));
                continue;
            }

            Comparison comparison = part.Comparison ?? (HasHandle(part.Managed) ? Undecided("If Windows calls the function, .NET cannot make or return an object for a handle there. That works only if the code calls it.")
                : Compare(image, part.Native, part.Managed, pointerSize, part.IsInput));
            properties.Add(new(name, comparison.Result, part.Native.Name, part.Managed.Name, comparison.Result == "passed" ? null : Sentences(comparison.Reason, HintOf(part.Managed))));
            if (comparison.Structs is var (one, other))
                properties.AddRange(CompareStructs(image, name + ".layout", one, other, pointerSize, comparison.Pointer, part.IsInput, HintOf(part.Managed)));
        }
    }

    // The method of an interface and its slot. Several can have the same name. Then an entry names the slot, as the output does.
    private (int Slot, MethodDefinition Method)? MethodNamed(MetadataImage image, string type, string member, out string? problem)
    {
        problem = null;
        if (InterfaceNamed(image, type) is not { } found)
        {
            problem = $"The metadata does not have the interface {type} with all of its bases.";
            return null;
        }

        int[] slots = SlotName.Match(member) is { Success: true } stated
            ? [.. Enumerable.Range(0, found.Table.Count).Where(slot => FormattableString.Invariant($"{slot}") == stated.Groups[1].Value)]
            : [.. Enumerable.Range(0, found.Table.Count).Where(slot => image.Reader.StringComparer.Equals(found.Table[slot].Name, member))];
        // An interface can have a method of its own with the name of one in its base.
        int first = found.Bases.FirstOrDefault()?.Table.Count ?? 0;
        if (slots.Any(slot => slot >= first))
            slots = [.. slots.Where(slot => slot >= first)];
        if (slots is [var only])
            return (only, found.Table[only]);
        problem = slots.Length == 0 ? $"{found.Name} has no method {member}."
            : $"{found.Name} has several methods with the name {member}. Name one of them by its slot: {string.Join(" or ", slots.Select(slot => FormattableString.Invariant($"slot[{slot}]")))}.";
        return null;
    }

    private static readonly Regex SlotName = new(@"^slot\[([0-9]{1,4})\]$", RegexOptions.CultureInvariant);
}
