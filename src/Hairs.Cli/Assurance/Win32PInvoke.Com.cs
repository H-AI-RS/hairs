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
    /// <param name="Called">Why Windows can call the methods in C#, or null if it only is the other way around.</param>
    private sealed record ManagedInterface(IReadOnlyList<(int Slot, IMethodSymbol Method)> Methods, int End, Marshalling Marshalling, Called? Called);

    /// <param name="IsCertain">Whether the code makes a class for Windows. Any other one can also be for C# only, or HAIRS cannot
    /// tell whether it has the interface.</param>
    /// <param name="Reason">How HAIRS knows it, or null if there is nothing to add.</param>
    private sealed record Called(bool IsCertain, string? Reason);

    /// <summary>The slot of a method in the table of its interface.</summary>
    /// <param name="Subject">The name under which HAIRS reviews the method.</param>
    internal sealed record MethodSlot(string Subject, int Slot);

    /// <summary>Whether .NET passes objects of this C# interface to and from Windows.</summary>
    internal static bool IsComInterface(MemberDeclarationSyntax node) => node is InterfaceDeclarationSyntax type &&
        type.AttributeLists.SelectMany(list => list.Attributes).Any(attribute => DeclarationFacts.AttributeName(attribute) is "GeneratedComInterface" or "ComImport");

    private static bool IsComInterface(ITypeSymbol type) => IsImported(type) || IsGenerated(type);

    private static bool IsImported(ITypeSymbol type) => type is INamedTypeSymbol { TypeKind: TypeKind.Interface, IsComImport: var isImported } && (isImported || IsFromComTypes(type));

    private static bool IsGenerated(ITypeSymbol type) => InteropAttribute(type.GetAttributes(), "Marshalling.GeneratedComInterfaceAttribute") is not null;

    /// <summary>
    /// Whether .NET itself made this type for COM, such as <c>ComTypes.IStream</c>. The reference assemblies of .NET have
    /// neither the ID of such an interface nor the fields of such a struct in their order.
    /// </summary>
    private static bool IsFromComTypes(ITypeSymbol type) =>
        type.DeclaringSyntaxReferences.Length == 0 && type.ContainingNamespace?.ToDisplayString() == InteropName + "ComTypes";

    private static Guid? IdOf(ITypeSymbol type) =>
        IsFromComTypes(type) ? Type.GetType($"{type.ToDisplayString()}, System.Runtime.InteropServices")?.GUID
        : InteropAttribute(type.GetAttributes(), "GuidAttribute")?.ConstructorArguments is [{ Value: string text }] && Guid.TryParse(text, out Guid id) ? id : null;

    /// <param name="missing">Why there is no <paramref name="declaration"/>, if there is none.</param>
    /// <param name="projects">All projects, because any of them can have a class with the interface.</param>
    internal Evidence CheckInterface(InterfaceDeclarationSyntax? declaration, Reference reference, LayoutProject? project, string missing,
        IReadOnlyList<LayoutProject> projects)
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

            ManagedLayout? compiled = Compile(project, out string? problem);
            inputs = CaptureLayoutInputs(project, ReferencesFor(project.References.Build.TargetFramework).Pack);
            if (compiled?.Compilation.GetSemanticModel(declaration.SyntaxTree).GetDeclaredSymbol(declaration) is not { } symbol)
                return Incomplete(problem ?? missing);
            if (LostIn(symbol.AllInterfaces.Prepend(symbol).SelectMany(type => type.GetMembers().OfType<IMethodSymbol>().SelectMany(method => method.GetAttributes().Concat(method.GetReturnTypeAttributes())
                .Concat(method.Parameters.SelectMany(parameter => parameter.GetAttributes()))).Concat(type.GetAttributes())),
                "GeneratedComInterface", "ComImport", "Guid", "InterfaceType", "PreserveSig", "MarshalAs", "MarshalUsing", "In", "Out", "LCIDConversion") is { } lost)
                return Incomplete(lost);
            if (IsGenerated(symbol) == symbol.IsComImport)
                return Incomplete("Only an interface with either GeneratedComInterface or ComImport can be compared.");

            Guid? id = IdOf(symbol);
            string[] owners = id is { } own && own != native.Id ? [.. image.InterfacesById[own].Order(StringComparer.Ordinal)] : [];
            properties.Add(new("id", native.Id is null || id is null ? "incomplete" : native.Id == id ? "passed" : "failed", native.Id?.ToString(), id?.ToString(),
                native.Id is null ? $"The metadata has no ID for {native.Name}." : id is null ? WithoutId(symbol, "The interface")
                : owners.Length != 0 ? $"This is the ID of {string.Join(" and ", owners)}." : null));
            foreach (INamedTypeSymbol parent in symbol.Interfaces.Where(parent => IsComInterface(parent) || parent.TypeKind is TypeKind.Error))
                properties.Add(CompareBase(native, symbol, parent));

            if (ReadInterface(symbol, declaration, CalledBy(declaration, project, projects), out problem) is not { } managed)
                return Incomplete(problem!);
            if (DoubtAbout(project, [.. managed.Methods.Select(method => method.Method)], symbol.AllInterfaces) is { } doubt)
                return Incomplete(doubt);
            CompareMethods(image, native, managed, reference, PlatformOf(project), properties);
            CompareEnd(native, managed, properties);
            return new Evidence(Overall(properties), reference, properties, MissingFor(compiled, properties), inputs)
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

    private static string WithoutId(INamedTypeSymbol symbol, string name) => InteropAttribute(symbol.GetAttributes(), "GuidAttribute") is { } attribute && LostValue(attribute) is { } value
        ? $"HAIRS does not find {value} in the attribute Guid. {OnlySources}" : $"{name} has no Guid attribute.";

    private static Property CompareBase(NativeInterface native, INamedTypeSymbol symbol, INamedTypeSymbol parent)
    {
        Guid? id = IdOf(parent);
        // An interface for a class has the ID of its base, and no methods.
        bool isBase = id is not null && (native.Bases.Any(other => other.Id == id) || symbol.IsComImport && id == native.Id);
        string? open = isBase ? null
            : parent.TypeKind is TypeKind.Error ? $"HAIRS does not find the type {parent.Name}. {OnlySources}"
            : id is null ? WithoutId(parent, parent.Name)
            : native.Bases.FirstOrDefault(other => other.Id is null) is { } unnamed ? $"The metadata has no ID for {unnamed.Name}."
            // The slots do not depend on it.
            : symbol.IsComImport ? "With ComImport, a base only says that the object has this interface as well, and the metadata does not say so." : null;
        return new("base", isBase ? "passed" : open is null ? "failed" : "incomplete", native.Bases.FirstOrDefault()?.Name, parent.Name, open);
    }

    // A part of the code that is not there can only leave a type open that HAIRS does not find, or whose fields or base it lacks.
    private static string? MissingFor(ManagedLayout compiled, List<Property> properties) => Overall(properties) == "incomplete" &&
        properties.Any(property => property is { Result: "incomplete", Reason: { } reason } && IsLost.IsMatch(reason)) ? compiled.Missing : null;

    private static readonly Regex IsLost = new("\\bHAIRS (?:does not find|finds no|cannot tell)\\b", RegexOptions.CultureInvariant);

    private const string OnlySources = "It reads the source files of the project, but no packages and no generated code.";

    // An attribute that the compiler does not find changes what .NET does, and so does a value in one. Nothing else would show that.
    // For an ID and for MarshalAs, only a part of the comparison is open then.
    private static string? LostIn(IEnumerable<AttributeData> attributes, params string[] names)
    {
        foreach (AttributeData attribute in attributes)
        {
            string? missing = MissingName(attribute);
            if (missing is not null && names.Contains(missing))
                return $"HAIRS does not find the attribute {missing}, so it cannot tell what .NET does. {OnlySources}";
            if (names.FirstOrDefault(name => attribute.AttributeClass?.Name == name + "Attribute") is { } known and not ("Guid" or "MarshalAs") && LostValue(attribute) is { } value)
                return $"HAIRS does not find {value} in the attribute {known}, so it cannot tell what .NET does. {OnlySources}";
        }

        return null;
    }

    // What the code writes for a value that the compiler does not find, or null. The compiler only leaves it out.
    private static string? LostValue(AttributeData attribute)
    {
        if (attribute.ApplicationSyntaxReference?.GetSyntax() is not AttributeSyntax { ArgumentList.Arguments: var arguments })
            return null;
        bool isLost = attribute.ConstructorArguments.Length == 0 || attribute.ConstructorArguments.Any(known => known.Kind is TypedConstantKind.Error);
        return arguments.FirstOrDefault(argument => argument.NameEquals is { Name.Identifier.ValueText: var name }
            ? !attribute.NamedArguments.Any(known => known.Key == name && known.Value.Kind is not TypedConstantKind.Error) : isLost)?.Expression.ToString();
    }

    // The name of an attribute without a type, as the code writes it, or null.
    private static string? MissingName(AttributeData attribute) => attribute.AttributeClass is { TypeKind: TypeKind.Error, Name: var name }
        ? name.EndsWith("Attribute", StringComparison.Ordinal) ? name[..^"Attribute".Length] : name : null;

    /// <summary>
    /// Whether Windows can call a C# class through an interface, in any project. Null if no class has it. What HAIRS cannot tell
    /// counts as well, because otherwise nobody would hear of it.
    /// </summary>
    private Called? CalledBy(InterfaceDeclarationSyntax declaration, LayoutProject project, IReadOnlyList<LayoutProject> projects)
    {
        typeNames ??= ReadTypeNames(projects);

        // A class can also have the interface from another interface or from a class.
        var names = new HashSet<string>(StringComparer.Ordinal) { declaration.Identifier.ValueText };
        var classes = new List<DerivedType>();
        for (var open = new Queue<string>(names); open.TryDequeue(out string? name);)
        {
            foreach (DerivedType derived in typeNames.Derived[name])
            {
                if (derived.Type is not (null or InterfaceDeclarationSyntax))
                    classes.Add(derived);
                if (names.Add(derived.Name))
                    open.Enqueue(derived.Name);
            }
        }

        // Several projects can have an interface of this name. What HAIRS cannot tell about a class is about one that it can see.
        LayoutProject[] others = [.. typeNames.Interfaces[declaration.Identifier.ValueText].Where(other => other.Path != project.Path)];
        return classes.Select(type => (Type: type, IsNear: type.Project.Sees(project)))
            .Select(item => (item.IsNear, Called: CalledThrough(item.Type, names, (declaration.SyntaxTree.FilePath, declaration.SpanStart),
                isOther: !item.IsNear && others.Any(item.Type.Project.Sees), isShared: projects.Count(other => other.Folder == item.Type.Project.Folder) > 1)))
            .Where(item => item.Called is not null).OrderByDescending(item => item.Called!.IsCertain).ThenByDescending(item => item.IsNear)
            .ThenBy(item => item.Called!.Reason, StringComparer.Ordinal).FirstOrDefault().Called;
    }

    /// <param name="Derived">The types with a base list and the aliases, by the names of what they are derived from.</param>
    /// <param name="Interfaces">The projects that declare an interface, by its name.</param>
    private sealed record TypeNames(ILookup<string, DerivedType> Derived, ILookup<string, LayoutProject> Interfaces);

    /// <param name="Type">As the file has it in any build, or null for an alias.</param>
    private sealed record DerivedType(LayoutProject Project, string File, TypeDeclarationSyntax? Type, string Name);

    private TypeNames? typeNames;

    private static TypeNames ReadTypeNames(IEnumerable<LayoutProject> projects)
    {
        var derived = new List<(string Base, DerivedType Type)>();
        var interfaces = new List<(string Name, LayoutProject Project)>();
        foreach (LayoutProject project in projects)
        {
            foreach (string file in project.Paths)
            {
                foreach (SyntaxNode node in project.EveryBranch(file)?.GetRoot().DescendantNodes() ?? [])
                {
                    if (node is UsingDirectiveSyntax { Alias: { } alias } directive)
                        derived.Add((NameOf(directive.NamespaceOrType), new(project, file, null, alias.Name.Identifier.ValueText)));
                    if (node is not TypeDeclarationSyntax type)
                        continue;
                    derived.AddRange((type.BaseList?.Types ?? default).Select(parent => (NameOf(parent.Type), new DerivedType(project, file, type, type.Identifier.ValueText))));
                    if (type is InterfaceDeclarationSyntax)
                        interfaces.Add((type.Identifier.ValueText, project));
                }
            }
        }

        return new(derived.ToLookup(item => item.Base, item => item.Type, StringComparer.Ordinal), interfaces.ToLookup(item => item.Name, item => item.Project, StringComparer.Ordinal));

        static string NameOf(TypeSyntax type) => type switch
        {
            SimpleNameSyntax simple => simple.Identifier.ValueText,
            QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
            AliasQualifiedNameSyntax qualified => qualified.Name.Identifier.ValueText,
            _ => "",
        };
    }

    /// <param name="names">The interface and everything that is derived from a type with its name.</param>
    /// <param name="place">Where the interface is declared.</param>
    /// <param name="isOther">Whether the class can only be about another interface with this name.</param>
    /// <param name="isShared">Whether several projects are in one folder.</param>
    private Called? CalledThrough(DerivedType found, IReadOnlySet<string> names, (string File, int Position) place, bool isOther, bool isShared)
    {
        var (project, file, type, name) = found;
        if (Compile(project, out string? problem) is not { } layout)
            return Unknown(problem);
        if (project.TreeFor(file) is not { } tree)
        {
            // HAIRS reads every file as part of a single project. Another one in the same folder can compile it as well.
            return isShared ? Unknown($"It reads the file as part of {project.Path}, which leaves it out.") : null;
        }

        int position = type!.Identifier.SpanStart;
        if (LayoutProject.TypeAt(tree, position) is { } node && layout.Compilation.GetSemanticModel(tree).GetDeclaredSymbol(node) is { } symbol)
        {
            var bases = new List<INamedTypeSymbol>(symbol.AllInterfaces);
            for (INamedTypeSymbol? current = symbol; current is not null; current = current.BaseType)
                bases.Add(current);
            // Windows implements a class with ComImport, and what is derived from it gets the methods from there.
            if (bases.Any(item => item is { IsComImport: true, TypeKind: TypeKind.Class }))
                return null;
            if (bases.FirstOrDefault(item => item.DeclaringSyntaxReferences.Any(reference => (reference.SyntaxTree.FilePath, reference.Span.Start) == place)) is { } own)
            {
                if (own.IsComImport)
                    return new(false, $"{symbol.ToDisplayString()} implements the interface. If Windows gets such an object, it can call every method.");
                // The source generator makes a table for a class only if both have the attributes for it.
                const int managedObjectWrapper = 1;
                if (((NumberOf(InteropAttribute(own.GetAttributes(), "Marshalling.GeneratedComInterfaceAttribute"), "Options") ?? managedObjectWrapper) & managedObjectWrapper) == 0)
                    return null;
                if (InteropAttribute(symbol.GetAttributes(), "Marshalling.GeneratedComClassAttribute") is not null)
                    return new(true, $"{symbol.ToDisplayString()} implements the interface, so Windows can call every method.");
                if (symbol.GetAttributes().Any(attribute => MissingName(attribute) == "GeneratedComClass"))
                    return Unknown("It does not find the attribute GeneratedComClass there.");
            }
            else if (bases.FirstOrDefault(item => item.TypeKind is TypeKind.Error && names.Contains(item.Name)) is { } lost)
            {
                return Unknown($"It does not find the type {lost.Name} there.");
            }
        }

        return !isOther && project.DoubtAboutBases(file, position) is { } doubt ? new(false, doubt) : null;

        Called? Unknown(string? reason) => isOther ? null : new(false, $"HAIRS cannot tell whether {name} in {file} implements the interface. {reason}");
    }

    // Whether an interface with this ID is derived from another one.
    private bool HasBase(MetadataImage image, Guid id, Guid parent) =>
        image.InterfacesById[id].Any(name => InterfaceNamed(image, name)?.Bases.Any(other => other.Id == parent) == true);

    private static ManagedInterface? ReadInterface(INamedTypeSymbol symbol, InterfaceDeclarationSyntax declaration, Called? called, out string? problem)
    {
        bool isGenerated = IsGenerated(symbol);
        // The numbers of System.Runtime.InteropServices.ComInterfaceType.
        const int dual = 0, unknown = 1;
        AttributeData? type = InteropAttribute(symbol.GetAttributes(), "InterfaceTypeAttribute");
        int? kind = type is null ? isGenerated ? unknown : dual : type.ConstructorArguments is [var value] ? NumberOf(value) : null;
        if (kind is not (dual or unknown) || isGenerated && kind != unknown)
            return Unsupported("HAIRS compares only the methods of InterfaceIsIUnknown and InterfaceIsDual.", out problem);

        // The source generator puts the methods of the base in front. With ComImport, an interface has to repeat them.
        if (isGenerated && symbol.AllInterfaces.Prepend(symbol).SelectMany(type => type.Interfaces).FirstOrDefault(parent => parent.TypeKind is TypeKind.Error) is { } lost)
            return Unsupported($"HAIRS does not find the base {lost.Name}, so it cannot tell the slots. {OnlySources}", out problem);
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
        return new(methods, slot, isGenerated ? GeneratedRules(InteropAttribute(symbol.GetAttributes(), "Marshalling.GeneratedComInterfaceAttribute")!, symbol.ContainingAssembly) : new("BSTR", Rules.Com), called);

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

    private void CompareMethods(MetadataImage image, NativeInterface native, ManagedInterface managed, Reference reference, Platform platform, List<Property> properties)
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
                CompareSignature(image, $"{property}.{method.Name}", native.Table[slot], method, managed, platform, properties);
                continue;
            }

            // The slots where a method with this name is missing. If there is none, the name is one of its own.
            int[] elsewhere = [.. Enumerable.Range(0, table.Length).Where(other => IsSameMethod(table[other], name) &&
                !managed.Methods.Any(there => there.Slot == other && NameOf(there.Method) == name))];
            if (expected is null || elsewhere.Length != 0)
            {
                properties.Add(new(property, "failed", expected, method.Name, elsewhere.Length != 0 ? $"Windows has {name} in slot {string.Join(" and ", elsewhere)}."
                    : FormattableString.Invariant($"{native.Name} ends with slot {table.Length - 1}.")));
                continue;
            }

            var signature = new List<Property>();
            CompareTypes(image, property, native.Table[slot], method, managed.Marshalling, managed.Called, platform, signature);
            bool fits = Overall(signature) != "failed";
            properties.Add(new(property, fits || managed.Called is not { IsCertain: true } ? "incomplete" : "failed", expected, method.Name,
                name != method.Name ? $"The entry names {name}, but Windows has no such method."
                : fits ? $"Windows does not know this name. If {expected} is meant, name it in members."
                : $"Windows does not know this name, and {expected} has another signature. {managed.Called?.Reason ?? OnlyFillsSlot}"));
        }

        string NameOf(IMethodSymbol method) => reference.Members?.GetValueOrDefault(method.Name) ?? method.Name;
    }

    private const string OnlyFillsSlot = "A method that only fills the slot is fine, as long as nobody calls it.";

    // GetCount and get_Count have the same words. In C#, put_ and putref_ are both a set, unless the code writes them as they are.
    private static bool IsSameMethod(string native, string managed)
    {
        return Words(native) == Words(managed) &&
            (!managed.StartsWith("put", StringComparison.Ordinal) || native.StartsWith(managed[..(managed.IndexOf('_', StringComparison.Ordinal) + 1)], StringComparison.Ordinal));

        static string Words(string name) => Plain(name.StartsWith("put_", StringComparison.Ordinal) ? "set" + name[3..]
            : name.StartsWith("putref_", StringComparison.Ordinal) ? "set" + name[6..] : name);
    }

    private void CompareSignature(MetadataImage image, string name, MethodDefinition native, IMethodSymbol method, ManagedInterface managed,
        Platform platform, List<Property> properties)
    {
        int first = properties.Count;
        CompareTypes(image, name, native, method, managed.Marshalling, managed.Called, platform, properties);

        // Many interfaces have nothing but the name of a method that they do not use.
        bool isOnlyName = method.Parameters.Length == 0 && method.ReturnType.SpecialType is SpecialType.System_Void or SpecialType.System_Int32;
        MethodSignature<Abi> signature = native.DecodeSignature(new NativeTypes(image, platform.Processors), null);
        if (!isOnlyName || signature.ParameterTypes.Length == 0 && signature.ReturnType is not AbiStruct || managed.Called is { IsCertain: true })
            return;
        for (int index = first; index < properties.Count; index++)
        {
            if (properties[index] is { Result: "failed" } failed)
                properties[index] = failed with { Result = "incomplete", Reason = Sentences(failed.Reason, managed.Called?.Reason ?? OnlyFillsSlot) };
        }
    }

    // A method of an object returns a struct through a pointer, and a number of the same size without one. Generated code does so
    // as well. But for ComImport, .NET calls a method like any other function, and gets a small struct like a number.
    private Comparison CompareResult(MetadataImage image, Abi native, Abi managed, int pointerSize, bool isBuiltIn, bool isInput) => (native, managed) switch
    {
        (AbiStruct, AbiStruct) when isBuiltIn => Undecided("With ComImport, .NET does not get a struct that a method returns. Declare it as the first parameter, with out."),
        (AbiStruct, not (AbiStruct or AbiUnknown)) => new("failed", "Windows returns a struct through a pointer. Declare it as the first parameter, with out."),
        (not (AbiStruct or AbiUnknown), AbiStruct) when !isBuiltIn => new("failed", $"Generated code gets {managed.Name} through a pointer, because it is a struct. Windows returns {native.Name} without one."),
        _ => Compare(image, native, managed, pointerSize, isInput),
    };

    // An interface may leave out methods at the end. But Windows can call all of them if a class implements the interface.
    private static void CompareEnd(NativeInterface native, ManagedInterface managed, List<Property> properties)
    {
        // What comes after the last slot has failed already.
        int expected = native.Table.Count - 1, actual = managed.End - 1;
        if (actual > expected)
            return;
        bool isShorter = actual < expected;
        properties.Add(new("lastSlot", !isShorter || managed.Called is null ? "passed" : managed.Called.IsCertain ? "failed" : "incomplete",
            expected.ToString(CultureInfo.InvariantCulture), actual.ToString(CultureInfo.InvariantCulture), !isShorter ? null : managed.Called?.Reason ??
                FormattableString.Invariant($"The code ends with slot {actual}, and Windows has methods up to slot {expected}. That is fine as long as no C# class implements the interface.")));
    }

    /// <summary>
    /// Whether a method or a type that matches is called differently, so that a person can see whether it means the same.
    /// Most code has an int for an HRESULT, and DeviceState is C# for DEVICE_STATE.
    /// </summary>
    internal static bool HasOtherName(Property property) => property is { Expected: { } expected, Actual: { } actual } &&
        new[] { "slot[", "signature." }.Any(start => property.Name.StartsWith(start, StringComparison.Ordinal)) && !property.Name.EndsWith(".layout", StringComparison.Ordinal) &&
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
