// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Hairs.Cli.Assurance;

/// <summary>
/// Functions that C# imports, compared with those in the metadata. Nobody else checks such a declaration. If it is wrong, it
/// still compiles, and the call reads or writes memory in the wrong place.
/// </summary>
internal sealed partial class Win32PInvoke
{
    /// <param name="Name">The name in the code.</param>
    /// <param name="Names">The names under which .NET looks for the function, in this order.</param>
    /// <param name="IsUnicode">Whether the letter of a function with UTF-16 would fit better than the other one.</param>
    /// <param name="Convention">The calling convention, or null if HAIRS does not know it.</param>
    private sealed record ManagedFunction(string Library, string Name, IReadOnlyList<string> Names, bool IsUnicode, string? Convention, bool SavesError, Marshalling Marshalling);

    /// <param name="missing">Why there is no <paramref name="method"/>, if there is none.</param>
    internal Evidence Check(MethodDeclarationSyntax? method, Reference reference, LayoutProject? project, string missing)
    {
        var properties = new List<Property>();
        LayoutInputs? inputs = null;
        try
        {
            if (reference.Metadata is not { } metadata || string.IsNullOrWhiteSpace(reference.MetadataType) || string.IsNullOrWhiteSpace(reference.EntryPoint))
                return Incomplete("The entry has to name the metadata, a type in it and the function.");
            if (reference.Documentation is { } documentation && (documentation.SetLastError is null || string.IsNullOrWhiteSpace(documentation.Locator)))
                return Incomplete("An entry with documentation has to name the place there, and what it says about SetLastError.");

            MetadataImage image = Open(metadata);
            if (reference.Documentation is { } pinned)
                ReadSnapshot(pinned.File, pinned.Version, pinned.Fingerprint);
            MetadataReader reader = image.Reader;
            Platform platform = project is null ? default : PlatformOf(project);
            if (FunctionNamed(image, reference.MetadataType, reference.EntryPoint, platform, out string? lost) is not var (native, isThere))
                return Incomplete(lost!);

            if (method is null || project is null)
                return Incomplete(missing);
            ManagedLayout? compiled = Compile(project, out string? problem);
            inputs = CaptureLayoutInputs(project, ReferencesFor(project.References.Build.TargetFramework).Pack);
            if (compiled?.Compilation.GetSemanticModel(method.SyntaxTree).GetDeclaredSymbol(method) is not { } symbol)
                return Incomplete(problem ?? missing);
            if (ReadFunction(symbol, out problem) is not { } managed)
                return Incomplete(Sentences(problem, compiled.Missing)!);
            string? doubt = DoubtAbout(project, [symbol], []) ?? ConstantsIn(method, compiled.Compilation).Select(project.DoubtAbout).FirstOrDefault(doubt => doubt is not null) ?? project.RulesDoubt;
            if (doubt is not null)
                return Incomplete(doubt);

            MethodImport import = native.GetImport();
            string module = reader.GetString(reader.GetModuleReference(import.Module).Name), export = reader.GetString(import.Name);
            if (ProcessorsOf(reader, native.GetCustomAttributes()) is not EveryProcessor and var processors && (!isThere || platform.Name is null))
                properties.Add(new("platform", "incomplete", ProcessorNames(processors), platform.Name ?? "any", $"Windows has the function only for {ProcessorNames(processors)}. Code for another processor must not call it."));
            properties.Add(CompareLibrary(module, managed.Library));
            properties.Add(CompareEntryPoint(image, module, export, managed, symbol));
            string? convention = ConventionOf(import.Attributes);
            properties.Add(new("callingConvention", convention is null || managed.Convention is null ? "incomplete" : convention == managed.Convention ? "passed" : "failed",
                convention, managed.Convention, managed.Convention is null ? "HAIRS does not know this calling convention." : null));
            properties.Add(CompareLastError(reader, native, reference.Documentation, managed));
            CompareTypes(image, "signature", native, symbol, managed.Marshalling, null, platform, properties);
            if (reference.Documentation?.ReleaseMethod is { } release)
                CompareRelease(reader, native, symbol, release, project, compiled.Compilation, properties);
            return new Evidence(Overall(properties), reference, properties, MissingFor(compiled, properties), inputs);
        }
        catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException or ArgumentException or BadImageFormatException)
        {
            return Incomplete(exception.Message);
        }

        Evidence Incomplete(string problem) => new("incomplete", reference, properties, problem, inputs);
    }

    // A function of the metadata, and whether the selected processor has it. A few are not the same on all of them.
    private static (MethodDefinition Function, bool IsThere)? FunctionNamed(MetadataImage image, string type, string export, Platform platform, out string? problem)
    {
        MethodDefinition[] all = [.. image.FunctionsByName[export].Where(function => function.Type == type).Select(function => function.Function)],
            found = [.. all.Where(function => (ProcessorsOf(image.Reader, function.GetCustomAttributes()) & platform.Processors) != 0)];
        problem = all.Length == 0 ? $"The metadata type {type} has no function {export}."
            : found.Length <= 1 ? null
            : platform.Name is null ? $"The metadata has {export} once for each processor. Select one with --platform." : $"The metadata has {export} several times.";
        return problem is not null ? null : found.Length == 0 ? (all[0], false) : (found[0], true);
    }

    private static string? ConventionOf(MethodImportAttributes attributes) => (attributes & MethodImportAttributes.CallingConventionMask) switch
    {
        MethodImportAttributes.CallingConventionWinApi or MethodImportAttributes.CallingConventionStdCall => "StdCall",
        MethodImportAttributes.CallingConventionCDecl => "Cdecl",
        MethodImportAttributes.CallingConventionThisCall => "ThisCall",
        MethodImportAttributes.CallingConventionFastCall => "FastCall",
        _ => null,
    };

    private static int ProcessorsOf(MetadataReader reader, CustomAttributeHandleCollection attributes) =>
        AttributeValue(reader, attributes, Annotations, "SupportedArchitectureAttribute")?.ReadInt32() ?? EveryProcessor;

    // A type inside of another one exists only where that one does.
    private static int ProcessorsOf(MetadataReader reader, TypeDefinition type) => ProcessorsOf(reader, type.GetCustomAttributes()) &
        (type.IsNested ? ProcessorsOf(reader, reader.GetTypeDefinition(type.GetDeclaringType())) : EveryProcessor);

    private static string ProcessorNames(int processors) => string.Join(" and ", new[] { "x86", "x64", "ARM64" }.Where((_, index) => (processors & 1 << index) != 0));

    /// <summary>What an import says to .NET, or null if HAIRS cannot tell it.</summary>
    private static ManagedFunction? ReadFunction(IMethodSymbol method, out string? problem)
    {
        var attributes = method.GetAttributes();
        if (attributes.Concat(method.GetReturnTypeAttributes()).Concat(method.Parameters.SelectMany(parameter => parameter.GetAttributes())).Concat(method.ContainingAssembly.GetAttributes())
            .Select(MissingName).FirstOrDefault(name => name is "DllImport" or "LibraryImport" or "UnmanagedCallConv" or "PreserveSig" or "LCIDConversion" or "MarshalAs" or "MarshalUsing"
                or "In" or "Out" or "DisableRuntimeMarshalling") is { } lost)
            return Unsupported($"HAIRS does not find the attribute {lost}, so it cannot tell what .NET does. {OnlySources}", out problem);

        AttributeData? convention = InteropAttribute(attributes, "UnmanagedCallConvAttribute");
        string? stated = ConventionOf(convention?.NamedArguments.FirstOrDefault(argument => argument.Key == "CallConvs").Value is { Kind: TypedConstantKind.Array } types
            ? types.Values.Select(type => type.Value).OfType<ITypeSymbol>() : []);
        if (InteropAttribute(attributes, "LibraryImportAttribute") is { } generated)
        {
            if (!method.IsStatic || method.PartialImplementationPart is not null || !method.IsPartialDefinition)
                return Unsupported("With LibraryImport, only a static partial method without a body can be compared.", out problem);
            string? name = generated.NamedArguments.FirstOrDefault(argument => argument.Key == "EntryPoint") is { Key: not null } entry ? entry.Value.Value as string : method.Name;
            if (generated.ConstructorArguments is not [{ Value: string library }] || name is null)
                return Unsupported("HAIRS cannot read the name of the library or of the function.", out problem);
            problem = null;
            return new(library, name, [name], IsUnicode: true, stated, generated.NamedArguments.Any(argument => argument is { Key: "SetLastError", Value.Value: true }), GeneratedRules(generated, method.ContainingAssembly));
        }

        // The compiler gives this only for a static extern method whose attribute it can read.
        if (method.GetDllImportData() is not { ModuleName: { } module } import)
            return Unsupported("Only a static method with LibraryImport or DllImport can be compared.", out problem);
        string function = import.EntryPointName ?? method.Name;
        bool isUnicode = IsUnicode((int)import.CharacterSet);
        problem = null;
        return new(module, function, import.ExactSpelling ? [function] : isUnicode ? [function + "W", function] : [function, function + "A"], isUnicode,
            import.CallingConvention is CallingConvention.Winapi ? stated : ConventionOf((int)import.CallingConvention), import.SetLastError, FunctionRules(method.ContainingAssembly, (int)import.CharacterSet));

        static ManagedFunction? Unsupported(string reason, out string? problem)
        {
            problem = reason;
            return null;
        }
    }

    // The constants in the attributes of a method, and those that they use themselves.
    private static IEnumerable<ISymbol> ConstantsIn(MethodDeclarationSyntax method, Compilation compilation)
    {
        var seen = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        for (var open = new Queue<SyntaxNode>([.. method.AttributeLists, .. method.ParameterList.Parameters.SelectMany(parameter => parameter.AttributeLists)]); open.TryDequeue(out SyntaxNode? node);)
        {
            SemanticModel model = compilation.GetSemanticModel(node.SyntaxTree);
            foreach (ISymbol constant in node.DescendantNodes().OfType<IdentifierNameSyntax>().Select(name => model.GetSymbolInfo(name).Symbol).OfType<IFieldSymbol>().Where(field => field.IsConst && seen.Add(field)))
            {
                yield return constant;
                foreach (SyntaxReference place in constant.DeclaringSyntaxReferences.Where(place => compilation.ContainsSyntaxTree(place.SyntaxTree)))
                    open.Enqueue(place.GetSyntax());
            }
        }
    }

    private static Property CompareLibrary(string module, string library)
    {
        if (module == "FORCEINLINE")
            return new("library", "failed", "none", library, "Windows has this function only in its headers, so no library exports it.");
        // Several libraries can have a function, and the metadata names only one of them.
        bool isSame = IsLibrary(module, library);
        return new("library", isSame ? "passed" : "incomplete", module, library, isSame ? null
            : IsApiSet(module) || IsApiSet(library) ? "An API set stands for a library of Windows, and HAIRS cannot tell whether it is this one."
            : $"Windows documents the function for {module}. HAIRS cannot tell whether {library} has it as well.");
    }

    private static bool IsApiSet(string library) =>
        library.StartsWith("api-ms-", StringComparison.OrdinalIgnoreCase) || library.StartsWith("ext-ms-", StringComparison.OrdinalIgnoreCase);

    private Property CompareEntryPoint(MetadataImage image, string module, string export, ManagedFunction managed, IMethodSymbol method)
    {
        // .NET takes the first name that the library has.
        string? called = managed.Names.FirstOrDefault(name => name == export || image.FunctionsByName[name].Any(other => IsSameLibrary(image.Reader, other.Function, module)));
        string actual = called ?? managed.Names[0];
        string who = method.GetDllImportData() is null ? "LibraryImport" : "With ExactSpelling, .NET";
        // A few libraries have the name without its letter as well, for ANSI text.
        if (called is null && managed.Names.Count == 1 && export == actual + "A")
            return new("entryPoint", "incomplete", export, actual, $"{who} looks only for {actual}. Some libraries have this name for the same function, and HAIRS cannot tell whether {module} does.");
        return new("entryPoint", called == export ? "passed" : actual.StartsWith('#') ? "incomplete" : "failed", export, actual,
            called == export ? null : actual.StartsWith('#') ? "The metadata does not say which function has this number."
            : managed.Names.Count > 1 ? called is null ? null : $"Without ExactSpelling, .NET looks for {string.Join(" and then for ", managed.Names)}."
            : export.StartsWith(actual, StringComparison.Ordinal) && export.Length == actual.Length + 1
                ? $"{who} looks only for {actual}." : null);
    }

    private static bool IsSameLibrary(MetadataReader reader, MethodDefinition function, string module) =>
        string.Equals(reader.GetString(reader.GetModuleReference(function.GetImport().Module).Name), module, StringComparison.OrdinalIgnoreCase);

    /// <param name="documentation">What a person has read, or null if nobody has. Then the metadata counts, which has it from the
    /// documentation as well.</param>
    private static Property CompareLastError(MetadataReader reader, MethodDefinition native, Documentation? documentation, ManagedFunction managed)
    {
        bool isSet = native.GetImport().Attributes.HasFlag(MethodImportAttributes.SetLastError), isSaved = managed.SavesError;
        if (isSaved && managed.Marshalling.IsOff)
            return new("setLastError", "failed", BooleanText(documentation?.SetLastError ?? isSet), BooleanText(isSaved), $"{WithoutMarshalling} refuses SetLastError.");
        if (documentation?.SetLastError is { } documented)
        {
            return documented != isSet
                ? new("setLastError", "incomplete", BooleanText(documented), BooleanText(isSaved), $"The entry says {BooleanText(documented)}, and the metadata says {BooleanText(isSet)}.")
                : new("setLastError", documented == isSaved ? "passed" : "failed", BooleanText(documented), BooleanText(isSaved));
        }

        string page = AttributeValue(reader, native.GetCustomAttributes(), Annotations, "DocumentationAttribute")?.ReadSerializedString() is { } link ? $" See {link}." : "";
        return new("setLastError", isSet == isSaved ? "passed" : "incomplete", BooleanText(isSet), BooleanText(isSaved), isSet == isSaved ? null
            : isSet ? "Windows sets an error code here, and without SetLastError, .NET does not keep it. That is fine as long as no code reads it." + page
            : "Windows documents no error code for this function. What .NET keeps here says nothing, so no code should read it." + page);
    }

    // Who releases a handle is known only if the import returns a class for it.
    private void CompareRelease(MetadataReader reader, MethodDefinition native, IMethodSymbol method, string release, LayoutProject project, Compilation compilation, List<Property> properties)
    {
        string? expected = ReadReleaseMethod(reader, native.GetParameters().Select(reader.GetParameter).Where(parameter => parameter.SequenceNumber == 0));
        string? actual = method.ReturnType is INamedTypeSymbol { TypeKind: TypeKind.Class } handle ? ReadSafeHandleRelease(project, handle, compilation, out string? problem) : Raw(out problem);
        properties.Add(expected != release ? new("ownership.release", "incomplete", release, actual, $"The entry says {release}, and the metadata says {expected ?? "nothing"}.")
            : new("ownership.release", actual is null ? "incomplete" : actual == release ? "passed" : "failed", release, actual ?? method.ReturnType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat), problem));

        static string? Raw(out string? problem)
        {
            problem = "A raw handle does not say who releases it.";
            return null;
        }
    }

    /// <summary>
    /// Finds the function that an import is named after, so that a wrong library or a missing letter at the end contradicts it.
    /// </summary>
    /// <param name="project">The project that compiles the file, or null if there is none.</param>
    internal NamedPlace FindFunction(Snapshot metadata, MethodDeclarationSyntax method, LayoutProject? project, string file)
    {
        MetadataImage image = Open(metadata);
        if (ReadName(method, project, file) is not var (library, name, isUnicode, isLetterFirst))
            return new(null, [], "HAIRS cannot read the name of the function.");

        // The name can lack the letter for the kind of text. Then .NET finds the function only with DllImport, and not always.
        string letter = isUnicode ? "W" : "A", other = isUnicode ? "A" : "W";
        string[] names = isLetterFirst ? [name + letter, name, name + other] : [name, name + letter, name + other];
        var all = names.Select(candidate => image.FunctionsByName[candidate].ToArray()).FirstOrDefault(functions => functions.Length != 0) ?? [];
        var here = library is null ? all : [.. all.Where(function => IsLibrary(ModuleOf(function.Function), library) || IsApiSet(ModuleOf(function.Function)) || IsApiSet(library))];
        // A function of another system can have the same name, as connect has in libc.
        if (here.Length == 0 && all.Length != 0 && !library!.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && !image.Libraries.Contains(WithExtension(library)))
            return new(null, [], $"Windows has {image.Reader.GetString(all[0].Function.GetImport().Name)} in {ModuleOf(all[0].Function)}, and the code names {library}.");
        string[] types = [.. (here.Length == 0 ? all : here).Select(function => function.Type).Distinct().Order(StringComparer.Ordinal)];
        return types switch
        {
            [] => Nowhere,
            [var type] => new(new(metadata, type, image.Reader.GetString(all[0].Function.GetImport().Name), null), []),
            _ => new(null, types),
        };

        string ModuleOf(MethodDefinition function) => image.Reader.GetString(image.Reader.GetModuleReference(function.GetImport().Module).Name);
    }

    // What the code calls, as the compiler reads it. Where it cannot, for example without the attribute, the text has to do. The
    // library is null if only the compiler could tell it.
    private (string? Library, string Name, bool IsUnicode, bool IsLetterFirst)? ReadName(MethodDeclarationSyntax method, LayoutProject? project, string file)
    {
        if (project?.TreeFor(file)?.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().FirstOrDefault(one => one.Identifier.SpanStart == method.Identifier.SpanStart) is { } declared &&
            Compile(project, out _)?.Compilation.GetSemanticModel(declared.SyntaxTree).GetDeclaredSymbol(declared) is { } symbol && ReadFunction(symbol, out _) is { } managed)
            return (managed.Library, managed.Name, managed.IsUnicode, managed.Names[0] != managed.Name);

        // An alias can hide the name of the attribute. Then only the name of the method counts.
        AttributeSyntax? attribute = method.AttributeLists.SelectMany(list => list.Attributes).FirstOrDefault(attribute => DeclarationFacts.AttributeName(attribute) is "LibraryImport" or "DllImport");
        var arguments = (attribute?.ArgumentList?.Arguments ?? default).ToLookup(argument => argument.NameEquals?.Name.Identifier.ValueText ?? "");
        string? name = arguments["EntryPoint"].FirstOrDefault() is { } entry ? TextOf(entry.Expression) : method.Identifier.ValueText;
        string? library = arguments[""].FirstOrDefault()?.Expression is { } stated ? TextOf(stated) : null;
        bool isImport = method.Modifiers.Any(SyntaxKind.ExternKeyword), isUnicode = !isImport || arguments["CharSet"].FirstOrDefault()?.Expression.ToString().Split('.')[^1] is "Unicode" or "Auto";
        bool isExact = arguments["ExactSpelling"].Any(argument => argument.Expression.IsKind(SyntaxKind.TrueLiteralExpression));
        return name is null ? null : (library, name, isUnicode, isImport && isUnicode && !isExact);

        static string? TextOf(ExpressionSyntax value) => value is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression) ? literal.Token.ValueText : null;
    }

    // Windows adds the extension to a name that has none.
    private static string WithExtension(string library) => library.Contains('.') ? library : library + ".dll";

    private static bool IsLibrary(string expected, string actual) => string.Equals(expected, WithExtension(actual), StringComparison.OrdinalIgnoreCase);
}
