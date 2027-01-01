// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Hairs.Assurance;
using Hairs.Language.CSharp;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Hairs.Cli.Assurance;

internal sealed partial class Win32PInvoke
{
    private const string SecurityAttributesPointer = "Windows.Win32.Security.SECURITY_ATTRIBUTES*";
    private const string OverlappedPointer = "Windows.Win32.System.IO.OVERLAPPED*";
    private readonly Dictionary<(LayoutProject Project, bool Emits), (ManagedLayout? Layout, string? Problem)> managedLayouts = [];

    /// <param name="Image">The compiled project, or null if only its symbols are needed.</param>
    private sealed record ManagedLayout(string Project, CSharpCompilation Compilation, MetadataImage? Image,
        IReadOnlyList<ManagedLayout> Dependencies)
    {
        internal string Name => Compilation.AssemblyName!;
    }

    internal sealed record LayoutSource(string File, string Fingerprint);

    /// <summary>A file time that a project condition has read. It differs between machines.</summary>
    internal sealed record LayoutFileTime(string File, string Metadata, string Value);

    internal readonly record struct BuildSelection(string? Configuration, string? Platform, string? TargetFramework,
        string? GlobalProperties = null, string? RemovedProperties = null);

    internal sealed record LayoutInputs(string Project, IReadOnlyList<LayoutSource> Sources, string Culture,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ProjectFingerprint = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<LayoutInputs>? ProjectReferences = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Configuration = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Platform = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TargetFramework = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FrameworkPackEvidence? FrameworkPack = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? PreprocessorSymbols = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<LayoutSource>? SymbolImports = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? GlobalPropertiesFingerprint = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? RemovedGlobalProperties = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<LayoutFileTime>? FileTimes = null);

    internal sealed record LayoutReferences(string? ProjectFingerprint, IReadOnlyList<LayoutProject> Projects, bool Supported,
        BuildSelection Build = default, IReadOnlyList<string>? Symbols = null, string? SymbolProblem = null,
        IReadOnlyList<LayoutSource>? SymbolImports = null, IReadOnlySet<string>? CompileFiles = null,
        string? CompileProblem = null, string? ReferenceProblem = null)
    {
        internal string Culture { get; init; } = "";
        internal IReadOnlyList<LayoutFileTime>? FileTimes { get; init; }
        internal bool DisablesMarshalling { get; init; }
        internal IReadOnlyList<GlobalUsing> Usings { get; init; } = [];
        internal string? PlatformTarget { get; init; }
        internal string? RuntimeIdentifier { get; init; }
        internal IReadOnlyList<OtherBuild> OtherBuilds { get; init; } = [];
        internal UnknownSymbols? UnknownSymbols { get; init; }
        internal string? Problem => SymbolProblem ?? CompileProblem ?? ReferenceProblem;
    }

    internal sealed class LayoutProject(string path, IEnumerable<(string Path, string? Text, bool Usable)> files)
    {
        private readonly Dictionary<string, (string? Text, bool Usable)> sources = files
            .OrderBy(file => file.Path, StringComparer.Ordinal)
            .ToDictionary(file => file.Path, file => (file.Text, file.Usable), StringComparer.Ordinal);
        private readonly Dictionary<string, SyntaxTree> trees = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<(SyntaxTree? Tree, string Reason)>> otherTrees = new(StringComparer.Ordinal);
        private readonly Dictionary<SyntaxTree, ILookup<string, ScannedDeclaration>> units = [];
        private LayoutInputs? inputs;
        private LayoutReferences? references;

        internal string Path => path;
        internal string Folder => path[..(path.LastIndexOf('/') + 1)];
        internal IEnumerable<string> Paths => sources.Keys;
        internal LayoutProject NewInstance() => new(path,
            sources.Select(item => (item.Key, item.Value.Text, item.Value.Usable)));
        internal Func<LayoutReferences>? ResolveReferences { private get; set; }
        internal LayoutReferences References => references ??= EvaluateReferences();

        /// <summary>
        /// Why the project may pass text and bool in another way than usual, or null. A module can have another default
        /// than <c>CharSet.Ansi</c>. Without runtime marshalling, a bool is one byte, whatever <c>MarshalAs</c> says.
        /// </summary>
        internal string? MarshallingDoubt => (changesMarshalling ??= References.DisablesMarshalling || sources.Values.Any(source =>
            source.Text is { } text && (text.Contains("DefaultCharSet", StringComparison.Ordinal) || text.Contains("DisableRuntimeMarshalling", StringComparison.Ordinal))))
            ? "The project uses DefaultCharSet or DisableRuntimeMarshalling, which change how .NET passes text and bool." : null;

        private bool? changesMarshalling;

        private LayoutReferences EvaluateReferences()
        {
            string culture = CultureInfo.CurrentCulture.Name;
            LayoutReferences evaluated = ResolveReferences?.Invoke() ?? new(null, [], true);
            return evaluated with { Culture = culture };
        }
        private IEnumerable<string> SelectedPaths => Paths.Where(IsSelected);

        internal LayoutInputs Inputs => inputs ??= new(path,
            [.. SelectedPaths.Where(file => sources[file].Text is not null).Select(file => new LayoutSource(file,
                DeterministicVerification.Fingerprint(Encoding.UTF8.GetBytes(sources[file].Text!))))],
            References.Culture, References.ProjectFingerprint, Configuration: References.Build.Configuration, Platform: References.Build.Platform,
            TargetFramework: References.Build.TargetFramework, PreprocessorSymbols: References.Symbols,
            SymbolImports: References.SymbolImports,
            GlobalPropertiesFingerprint: References.Build.GlobalProperties is { } globals
                ? DeterministicVerification.Fingerprint(Encoding.UTF8.GetBytes(globals)) : null,
            RemovedGlobalProperties: References.Build.RemovedProperties?.Split(';'),
            FileTimes: References.FileTimes);

        internal SyntaxTree? TreeFor(string file)
        {
            if (!sources.TryGetValue(file, out var source) || source.Text is null ||
                References.SymbolProblem is not null || !IsSelected(file))
                return null;

            if (!trees.TryGetValue(file, out SyntaxTree? tree))
            {
                tree = CSharpSyntaxTree.ParseText(source.Text, CSharpAssuranceScanner.OptionsFor(References.Symbols ?? []), path: file);
                trees.Add(file, tree);
            }

            return tree;
        }

        /// <summary>The declarations of a tree of this project by their names.</summary>
        internal ILookup<string, ScannedDeclaration> UnitsOf(SyntaxTree tree)
        {
            if (!units.TryGetValue(tree, out var found))
            {
                found = CSharpAssuranceScanner.Units(tree, AssuranceExemptionPredicate.Strict, AssuranceNamedValues.Reviewed)
                    .ToLookup(unit => unit.Unit.Name, StringComparer.Ordinal);
                units.Add(tree, found);
            }

            return found;
        }

        /// <summary>
        /// Why HAIRS cannot tell how the selected build reads a declaration, or null. A build that does not have it changes nothing.
        /// </summary>
        internal string? DoubtAbout(string file, string name) => Differs(file, tree =>
            UnitsOf(tree)[name].Select(unit => Text(unit.Declaration)).ToArray() is { Length: > 0 } found ? string.Join('\n', found) : null);

        /// <summary>The same for each place that declares a symbol, in this project or one that it uses.</summary>
        internal string? DoubtAbout(ISymbol symbol) =>
            (from reference in symbol.DeclaringSyntaxReferences
             from project in WithReferences()
             where project.TreeFor(reference.SyntaxTree.FilePath) == reference.SyntaxTree
             from unit in project.UnitsOf(reference.SyntaxTree).SelectMany(named => named)
             where unit.Declaration == reference.GetSyntax()
             select project.DoubtAbout(reference.SyntaxTree.FilePath, unit.Unit.Name)).FirstOrDefault(doubt => doubt is not null);

        /// <summary>Whether the code of this project can use the types of another one, or both are the same.</summary>
        internal bool Sees(LayoutProject other) => WithReferences().Any(reference => reference.Path == other.Path);

        /// <summary>
        /// A file with all branches of its conditions at once, so that no type in it can be overlooked. Every token is where it is
        /// in the file, but the whole does not have to make sense.
        /// </summary>
        internal SyntaxTree? EveryBranch(string file) => sources[file].Text is not { } text ? null
            : CSharpSyntaxTree.ParseText(Conditional.Replace(text, line => new string(' ', line.Length)), CSharpAssuranceScanner.OptionsFor([]), path: file);

        private static readonly Regex Conditional = new(@"^[ \t]*#[ \t]*(?:if|elif|else|endif)\b[^\r\n]*", RegexOptions.CultureInvariant | RegexOptions.Multiline);

        /// <summary>Why another build can have a type at this place with other bases than the selected one, or null.</summary>
        /// <param name="position">Where its name is.</param>
        internal string? DoubtAboutBases(string file, int position) => Differs(file, tree => TypeAt(tree, position)?.BaseList is { } bases ? Text(bases) : null);

        internal static TypeDeclarationSyntax? TypeAt(SyntaxTree tree, int position) =>
            tree.GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>().FirstOrDefault(type => type.Identifier.SpanStart == position);

        /// <summary>
        /// Why HAIRS cannot tell how the selected build lays out structs, in this project or in one that it uses, or null.
        /// Any struct, enum, alias or number can play a part, but no method.
        /// </summary>
        internal string? LayoutDoubt => (layoutDoubt ??= new(WithReferences()
            .SelectMany(project => project.SelectedPaths.Select(file => project.Differs(file, tree => string.Join('\n',
                tree.GetRoot().DescendantNodes().Where(CanShapeStructs).Select(node =>
                    string.Join('.', node.Ancestors().Select(NameOf)) + ": " + Text(node, inner => inner is not BaseMethodDeclarationSyntax))))))
            .FirstOrDefault(doubt => doubt is not null))).Value;

        private StrongBox<string?>? layoutDoubt;

        private static bool CanShapeStructs(SyntaxNode node) => node is UsingDirectiveSyntax { Alias: not null } or
            StructDeclarationSyntax or EnumDeclarationSyntax or RecordDeclarationSyntax { ClassOrStructKeyword.RawKind: (int)SyntaxKind.StructKeyword } ||
            node is FieldDeclarationSyntax { Declaration.Type: PredefinedTypeSyntax type } field && field.Modifiers.Any(SyntaxKind.ConstKeyword) &&
                !type.Keyword.IsKind(SyntaxKind.BoolKeyword) && !type.Keyword.IsKind(SyntaxKind.StringKeyword);

        private static string? NameOf(SyntaxNode node) => node switch
        {
            BaseNamespaceDeclarationSyntax space => space.Name.ToString(),
            BaseTypeDeclarationSyntax type => type.Identifier.ValueText,
            _ => null,
        };

        private static string Text(SyntaxNode node, Func<SyntaxNode, bool>? descend = null) =>
            string.Join(' ', node.DescendantTokens(descend).Select(token => token.Text));

        private IEnumerable<LayoutProject> WithReferences()
        {
            var seen = new HashSet<LayoutProject>();
            var open = new Stack<LayoutProject>([this]);
            while (open.TryPop(out LayoutProject? next))
            {
                if (!seen.Add(next))
                    continue;
                yield return next;
                foreach (LayoutProject reference in next.References.Projects)
                    open.Push(reference);
            }
        }

        // Reads a file as each build does that is possible, and returns the reason for the first difference.
        private string? Differs(string file, Func<SyntaxTree, string?> read)
        {
            if (TreeFor(file) is not { } tree || OtherTrees(file, tree) is not { Count: > 0 } others)
                return null;

            string? expected = read(tree);
            return others.FirstOrDefault(other => other.Tree is null || read(other.Tree) is { } found && found != expected).Reason;
        }

        // A file as the other builds read it that are possible, once for each difference in its conditions. The tree is null
        // if there are too many of them.
        private List<(SyntaxTree? Tree, string Reason)> OtherTrees(string file, SyntaxTree tree)
        {
            if (otherTrees.TryGetValue(file, out var found))
                return found;

            otherTrees.Add(file, found = []);
            if (References.OtherBuilds.Count == 0 && References.UnknownSymbols is null)
                return found;

            var used = new HashSet<string>(StringComparer.Ordinal);
            for (DirectiveTriviaSyntax? directive = tree.GetCompilationUnitRoot().GetFirstDirective(); directive is not null; directive = directive.GetNextDirective())
            {
                if (directive is ConditionalDirectiveTriviaSyntax conditional)
                    used.UnionWith(conditional.Condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Select(name => name.Identifier.ValueText));
            }

            const int limit = 4;
            string[] unknown = References.UnknownSymbols is null ? [] : [.. used.Where(References.UnknownSymbols.Include).Except(References.Symbols!)];
            if (unknown.Length > limit)
            {
                found.Add((null, References.UnknownSymbols!.Reason));
                return found;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal) { Key(References.Symbols!) };
            foreach (OtherBuild build in References.OtherBuilds.Prepend(new(References.Symbols!, References.UnknownSymbols?.Reason ?? "")))
            {
                for (int chosen = 0; chosen < 1 << unknown.Length; chosen++)
                {
                    string[] symbols = [.. build.Symbols, .. unknown.Where((_, index) => (chosen & 1 << index) != 0)];
                    if (seen.Add(Key(symbols)))
                        found.Add((CSharpSyntaxTree.ParseText(sources[file].Text!, CSharpAssuranceScanner.OptionsFor(symbols), path: file), build.Reason));
                }
            }

            return found;

            string Key(IReadOnlyCollection<string> symbols) => string.Join(' ', used.Where(symbols.Contains));
        }

        internal IEnumerable<SyntaxTree>? CompilationTrees() => References.SymbolProblem is null &&
            References.CompileProblem is null && SelectedPaths.All(file => sources[file] is { Text: not null, Usable: true })
            ? SelectedPaths.Select(file => TreeFor(file)!)
            : null;

        private bool IsSelected(string file) => References.CompileProblem is null &&
            (References.CompileFiles is null || References.CompileFiles.Contains(file));
    }

    internal sealed class LayoutProjectGraph(string root, IReadOnlyDictionary<string, LayoutProject> projects)
    {
        private readonly Dictionary<(string Path, BuildSelection Build, bool CheckFramework), LayoutProject> instances = [];

        internal LayoutProject? Resolve(string path, BuildSelection build, bool checkFramework = false)
        {
            if (!projects.TryGetValue(path, out LayoutProject? template))
                return null;

            var key = (template.Path, build, checkFramework);
            if (!instances.TryGetValue(key, out LayoutProject? instance))
            {
                instance = template.NewInstance();
                instance.ResolveReferences = () => ReadLayoutReferences(root, instance, this, build, checkFramework);
                instances.Add(key, instance);
            }

            return instance;
        }
    }

    private static LayoutReferences ReadLayoutReferences(string root, LayoutProject project,
        LayoutProjectGraph graph, BuildSelection build, bool checkFramework)
    {
        var references = new List<LayoutProject>();
        string? fingerprint = null;
        IReadOnlyList<string>? symbols = null;
        string? symbolProblem = null;
        IReadOnlySet<string>? compileFiles = null;
        string? compileProblem = null;
        string? referenceProblem = null;
        BuildSelection effectiveBuild = build;
        IReadOnlyList<LayoutFileTime>? fileTimes = null;
        bool disablesMarshalling = false;
        IReadOnlyList<GlobalUsing> usings = [];
        string? platformTarget = null, runtimeIdentifier = null;
        IReadOnlyList<OtherBuild> otherBuilds = [];
        UnknownSymbols? unknownSymbols = null;
        var symbolImports = new List<LayoutSource>();
        try
        {
            string full = Path.GetFullPath(DeterministicVerification.LocalSnapshot(root, project.Path));
            byte[] bytes = File.ReadAllBytes(full);
            fingerprint = DeterministicVerification.Fingerprint(bytes);
            using var stream = new MemoryStream(bytes, writable: false);
            XDocument document = XDocument.Load(stream);
            ProjectInputs? inputs = ReadProjectInputs(document, root, full, build, symbolImports, project.Paths, checkFramework, out string? inputProblem);
            if (inputs is null)
            {
                symbolProblem = inputProblem ?? $"The supported preprocessor properties in '{project.Path}' could not be evaluated." +
                    (build is { Configuration: not null, Platform: not null, TargetFramework: not null } ? ""
                        : " Its conditions may need --configuration, --platform or --target-framework.");
                return Result(false);
            }

            symbols = inputs.Symbols;
            effectiveBuild = inputs.EffectiveBuild;
            compileFiles = inputs.CompileFiles;
            compileProblem = inputs.CompileProblem;
            referenceProblem = inputs.ReferenceProblem;
            fileTimes = inputs.FileTimes.Count == 0 ? null : inputs.FileTimes;
            disablesMarshalling = inputs.DisablesMarshalling;
            usings = inputs.Usings;
            platformTarget = inputs.PlatformTarget;
            runtimeIdentifier = inputs.RuntimeIdentifier;
            otherBuilds = inputs.OtherBuilds;
            unknownSymbols = inputs.UnknownSymbols;
            if (inputs.ProjectReferences is null)
                return Result(false);
            var pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            if (inputs.ProjectReferences.GroupBy(reference => reference.Path, pathComparer)
                .FirstOrDefault(group => group.Count(reference => !reference.CheckFramework) > 1) is { } conflict)
            {
                referenceProblem = $"ProjectReference in '{project.Path}' selects conflicting builds of '{conflict.Key}'.";
                return Result(false);
            }
            foreach (LayoutReference reference in inputs.ProjectReferences)
            {
                if (graph.Resolve(reference.Path, reference.Build, reference.CheckFramework) is not { } dependency)
                {
                    referenceProblem = $"ProjectReference in '{project.Path}' selects '{reference.Path}', an uncaptured project.";
                    return Result(false);
                }
                references.Add(dependency);
            }

            return Result(true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or XmlException)
        {
            symbolProblem = $"The preprocessor properties in '{project.Path}' could not be read.";
            return Result(false);
        }

        LayoutReferences Result(bool supported) => new(fingerprint, references, supported, effectiveBuild, symbols, symbolProblem,
            symbolImports.Count == 0 ? null : symbolImports, compileFiles, compileProblem, referenceProblem)
            { FileTimes = fileTimes, DisablesMarshalling = disablesMarshalling, Usings = usings, PlatformTarget = platformTarget, RuntimeIdentifier = runtimeIdentifier, OtherBuilds = otherBuilds, UnknownSymbols = unknownSymbols };
    }

    internal static bool IsBuildSelectionName(string value) =>
        value.Length != 0 && value == value.Trim() &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || character is ' ' or '-' or '_' or '.');

    private LayoutInputs CaptureLayoutInputs(LayoutProject project, FrameworkPackEvidence? pack)
    {
        var visited = new HashSet<LayoutProject> { project };
        var activePaths = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var dependencies = new List<LayoutInputs>();
        Visit(project);
        return project.Inputs with { ProjectReferences = dependencies.Count == 0 ? null : dependencies, FrameworkPack = pack };

        void Visit(LayoutProject current)
        {
            if (!activePaths.Add(current.Path))
                return;

            foreach (LayoutProject reference in current.References.Projects)
            {
                if (!visited.Add(reference))
                    continue;
                dependencies.Add(reference.Inputs with
                {
                    FrameworkPack = ReferencesFor(reference.References.Build.TargetFramework).Pack,
                });
                Visit(reference);
            }
            activePaths.Remove(current.Path);
        }
    }

    // Returns why the layouts could not be compared, or null.
    private string? CompareLayouts(MetadataImage native, string nativeType, TypeSyntax managedType,
        LayoutProject? project, string name, out Property property)
    {
        string? problem = project?.References.Problem;
        // The importing project's platform determines the process ABI for
        // both sides, even when a reference uses a different build platform.
        int pointerSize = PointerSize(project);
        Func<int, LayoutStorage?> expected = native.FindType(nativeType) is { } definition
            ? size => Layout(native, definition, size) : static _ => null;
        Func<int, LayoutStorage?> actual = static _ => null;
        SyntaxTree tree = managedType.SyntaxTree;
        if (project is not null && project.TreeFor(tree.FilePath) == tree)
        {
            ManagedLayout? managed = Compile(project, emits: true, out problem);
            if (managed?.Compilation.GetSemanticModel(tree).GetTypeInfo(managedType).Type is INamedTypeSymbol symbol)
            {
                MetadataImage? owner = symbol.ContainingAssembly?.Name == managed.Name ? managed.Image
                    : managed.Dependencies.FirstOrDefault(dependency => dependency.Name == symbol.ContainingAssembly?.Name)?.Image;
                problem ??= project.LayoutDoubt;
                if (problem is null && owner?.FindType(MetadataName(symbol)) is { } definitionInOwner)
                    actual = size => Layout(owner, definitionInOwner, size);
                else
                    problem ??= $"The covered sources do not declare {managedType.WithoutTrivia()}, so its layout cannot be compared.";
            }

            if (expected(pointerSize) is null || actual(pointerSize) is null)
                problem ??= $"The layout of {(actual(pointerSize) is null ? managedType.WithoutTrivia().ToString() : nativeType)} cannot be compared. " +
                    "HAIRS reads only structs whose fields are numbers, pointers or such structs.";
        }

        // Without a platform, the layouts have to agree for both pointer sizes.
        string[] results = [.. (pointerSize == 0 ? new[] { 4, 8 } : [pointerSize]).Select(size => CompareStorage(expected(size), actual(size)))];
        string result = results.Contains("failed") ? "failed" : results.Contains("incomplete") ? "incomplete" : "passed";
        if (result == "incomplete")
            problem ??= $"{managedType.WithoutTrivia()} covers the same bytes as {nativeType}, but with other fields.";
        property = new Property(name, result, expected(pointerSize)?.Description, actual(pointerSize)?.Description);
        return problem;
    }

    // Only the bytes count. A structure may write a number with the other sign, nest its fields in another
    // way, or leave out an alternative of a union, as .NET's own NativeOverlapped does.
    private static string CompareStorage(LayoutStorage? expected, LayoutStorage? actual)
    {
        if (expected is null || actual is null)
            return "incomplete";
        HashSet<long> native = Bytes(expected.Fields), managed = Bytes(actual.Fields);
        // A field contradicts Windows if it covers only a part of a number, or more than that.
        if (expected.Size != actual.Size || actual.Fields.Except(expected.Fields).Any(IsCut))
            return "failed";
        // A structure may leave a field out where it states its size or its offsets. Otherwise, somebody may have forgotten it.
        return actual.Fields.All(expected.Fields.Contains) && native.Except(managed).All(place => actual.Stated.Any(part => part.Offset <= place && place < part.Offset + part.Size))
            ? "passed" : "incomplete";

        bool IsCut(LayoutField field)
        {
            LayoutField[] covered = [.. expected.Fields.Where(field.Overlaps)];
            // In a union, nobody says which alternative a field is for.
            bool isUnion = covered.Where((one, index) => covered[(index + 1)..].Any(one.Overlaps)).Any();
            return covered.Length != 0 && (!native.IsSupersetOf(Bytes([field])) || !isUnion && covered.All(other => !managed.IsSupersetOf(Bytes([other]))));
        }

        static HashSet<long> Bytes(IEnumerable<LayoutField> fields) =>
            [.. fields.SelectMany(field => Enumerable.Range(0, field.Size).Select(index => field.Offset + index))];
    }

    /// <param name="emits">Whether an image is needed. The compiler makes one only if the project has no error, but it knows
    /// the symbols in any case.</param>
    private ManagedLayout? Compile(LayoutProject project, bool emits, out string? problem) => CompileLayout(project, emits,
        new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal), out problem);

    // Emit only captured sources from this project. Do not load the assembly, execute
    // source generators, or run the component's build.
    private ManagedLayout? CompileLayout(LayoutProject project, bool emits, HashSet<string> activePaths, out string? problem)
    {
        if (activePaths.Contains(project.Path))
        {
            problem = $"ProjectReference cycle reaches '{project.Path}'.";
            return null;
        }
        if (managedLayouts.TryGetValue((project, emits), out var cached))
        {
            problem = cached.Problem;
            return cached.Layout;
        }

        activePaths.Add(project.Path);
        try
        {
            ManagedLayout? layout = CompileProject(project, emits, activePaths, out problem);
            managedLayouts[(project, emits)] = (layout, problem);
            return layout;
        }
        finally
        {
            activePaths.Remove(project.Path);
        }
    }

    private ManagedLayout? CompileProject(LayoutProject project, bool emits, HashSet<string> activePaths, out string? problem)
    {
        problem = project.References.Problem;
        if (!project.References.Supported || project.CompilationTrees() is not { } trees)
        {
            problem ??= $"HAIRS cannot read all source files of {project.Path}.";
            return null;
        }

        var dependencies = new List<ManagedLayout>();
        foreach (LayoutProject reference in project.References.Projects)
        {
            if (CompileLayout(reference, emits, activePaths, out problem) is not { } dependency)
                return null;
            dependencies.Add(dependency);
            dependencies.AddRange(dependency.Dependencies);
        }

        ManagedLayout[] distinct = [.. dependencies.DistinctBy(dependency => dependency.Name)];
        if (distinct.GroupBy(dependency => dependency.Project, StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1) is { } conflict)
        {
            problem = $"ProjectReference graph for '{project.Path}' selects conflicting builds of '{conflict.Key}'.";
            return null;
        }

        string identity = JsonSerializer.Serialize(new { project.Path, project.References.Build });
        string name = "HairsLayout_" + DeterministicVerification.Fingerprint(Encoding.UTF8.GetBytes(identity))[7..];
        FrameworkReferences framework = ReferencesFor(project.References.Build.TargetFramework);
        if (framework.Assemblies is null)
        {
            problem = $"Project '{project.Path}': {framework.Problem}";
            return null;
        }

        var compilation = CSharpCompilation.Create(name, trees,
            [.. framework.Assemblies,
                .. distinct.Select(dependency => dependency.Compilation.ToMetadataReference())],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        if (project.References.Usings.Count != 0)
        {
            // Without a selected framework, only a part of it is there, and packages never are.
            var found = project.References.Usings.Where(item => compilation.GetTypeByMetadataName(item.Name) is not null ||
                item.Name.Split('.').Aggregate((INamespaceSymbol?)compilation.GlobalNamespace,
                    (parent, part) => parent?.GetNamespaceMembers().FirstOrDefault(member => member.Name == part)) is not null);
            compilation = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(string.Concat(found.Select(item =>
                $"global using {(item.Alias is { } alias ? alias + " = " : item.IsStatic ? "static " : "")}global::{item.Name};\n")), CSharpAssuranceScanner.OptionsFor([])));
        }

        if (!emits)
            return new ManagedLayout(project.Path, compilation, null, distinct);

        using var buffer = new MemoryStream();
        var emitted = compilation.Emit(buffer);
        if (!emitted.Success)
        {
            problem = DescribeErrors(project, emitted.Diagnostics);
            return null;
        }

        var image = new MetadataImage(buffer.ToArray(), distinct.ToDictionary(dependency => dependency.Name,
            dependency => dependency.Image!, StringComparer.Ordinal));
        return new ManagedLayout(project.Path, compilation, image, distinct);
    }

    /// <summary>A using that the project file adds to every source file.</summary>
    internal sealed record GlobalUsing(string Name, bool IsStatic = false, string? Alias = null);

    // What the SDK adds to the files of a project with ImplicitUsings.
    private static readonly string[] ImplicitUsings =
        ["System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Net.Http", "System.Threading", "System.Threading.Tasks"];

    // In source order and in English, so that every machine reports the same text.
    private static string DescribeErrors(LayoutProject project, IEnumerable<Diagnostic> diagnostics)
    {
        string[] errors = [.. diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(diagnostic => (diagnostic, span: diagnostic.Location.GetLineSpan()))
            .OrderBy(error => error.span.Path, StringComparer.Ordinal).ThenBy(error => error.span.StartLinePosition)
            .ThenBy(error => error.diagnostic.Id, StringComparer.Ordinal)
            .Select(error => (error.span.IsValid && error.span.Path.Length != 0
                    ? FormattableString.Invariant($"{error.span.Path}({error.span.StartLinePosition.Line + 1},{error.span.StartLinePosition.Character + 1}): ") : "") +
                $"{error.diagnostic.Id} {error.diagnostic.GetMessage(CultureInfo.InvariantCulture)}")];
        const int shown = 3;
        return $"HAIRS cannot compile {project.Path}. It uses only the source files of the project, without packages and source generators. " +
            FormattableString.Invariant($"{errors.Length} error{(errors.Length == 1 ? "" : "s")}: ") +
            string.Join("; ", errors.Take(shown)) + (errors.Length > shown ? "; …" : "");
    }

    private static string MetadataName(INamedTypeSymbol type) =>
        type.ContainingType is { } enclosing ? MetadataName(enclosing) + "+" + type.MetadataName
        : type.ContainingNamespace.IsGlobalNamespace ? type.MetadataName
        : type.ContainingNamespace.ToDisplayString() + "." + type.MetadataName;

    // The description shows the ordering, packing, explicit offsets and declared sizes. The fields
    // are the numbers and pointers in it, wherever they are nested, and are known for one pointer size.
    private sealed record LayoutStorage(string Description, long Size, int Alignment, IReadOnlyList<LayoutField> Fields)
    {
        /// <summary>The parts that state their size or their offsets, so that nobody expects them to name every field.</summary>
        internal IReadOnlyList<(long Offset, long Size)> Stated { get; init; } = [];
    }

    private enum LayoutKind { Integer, Pointer, Float }

    private readonly record struct LayoutField(long Offset, int Size, LayoutKind Kind)
    {
        internal bool Overlaps(LayoutField other) => Offset < other.Offset + other.Size && other.Offset < Offset + Size;
    }

    private const int DeepestLayout = 16;

    private static LayoutStorage? Layout(MetadataImage image, TypeDefinition type, int pointerSize, int depth = 0)
    {
        MetadataReader reader = image.Reader;
        TypeAttributes kind = type.Attributes & TypeAttributes.LayoutMask;
        if (depth >= DeepestLayout || !IsBasedOn(reader, type, "ValueType") || type.GetGenericParameters().Count != 0 ||
            kind is not (TypeAttributes.SequentialLayout or TypeAttributes.ExplicitLayout) ||
            // An inline array or a fixed buffer declares one field and takes up the space of many.
            AttributeValue(reader, type.GetCustomAttributes(), "System.Runtime.CompilerServices", "InlineArrayAttribute") is not null ||
            AttributeValue(reader, type.GetCustomAttributes(), "System.Runtime.CompilerServices", "UnsafeValueTypeAttribute") is not null)
            return null;

        bool isExplicit = kind == TypeAttributes.ExplicitLayout;
        var fields = new List<(long? Offset, LayoutStorage Storage)>();
        foreach (FieldDefinitionHandle handle in type.GetFields())
        {
            FieldDefinition field = reader.GetFieldDefinition(handle);
            if (field.Attributes.HasFlag(FieldAttributes.Static))
                continue;

            if (!field.GetMarshallingDescriptor().IsNil)
                return null;

            BlobReader signature = reader.GetBlobReader(field.Signature);
            if (signature.ReadSignatureHeader().Kind != SignatureKind.Field)
                return null;

            LayoutStorage? storage = FieldStorage(image, ref signature, pointerSize, depth);
            if (storage is null || signature.RemainingBytes != 0)
                return null;
            fields.Add((isExplicit ? field.GetOffset() : null, storage));
        }

        TypeLayout layout = type.GetLayout();
        return Layout(isExplicit, layout.PackingSize, layout.Size, fields, pointerSize);
    }

    // The rules of C, which .NET follows as well. A field without an offset comes after the one before it.
    private static LayoutStorage? Layout(bool isExplicit, int packing, int declaredSize, IReadOnlyList<(long? Offset, LayoutStorage Storage)> fields, int pointerSize)
    {
        if (fields.Count == 0)
            return null;
        // HANDLE, BOOL and HRESULT are structs around one field, and take up what the field does.
        if (!isExplicit && packing == 0 && declaredSize == 0 && fields.Count == 1)
            return fields[0].Storage;

        int pack = packing == 0 ? 8 : packing;
        var descriptions = new List<string>();
        var storages = new List<LayoutField>();
        var stated = new List<(long Offset, long Size)>();
        long extent = 0;
        int alignment = 1;
        foreach (var (position, storage) in fields)
        {
            int fieldAlignment = Math.Min(pack, storage.Alignment);
            long offset = position ?? Align(extent, fieldAlignment);
            if (offset < 0)
                return null;

            alignment = Math.Max(alignment, fieldAlignment);
            extent = Math.Max(extent, offset + storage.Size);
            storages.AddRange(storage.Fields.Select(inner => inner with { Offset = offset + inner.Offset }));
            stated.AddRange(storage.Stated.Select(inner => (offset + inner.Offset, inner.Size)));
            descriptions.Add(isExplicit || pointerSize != 0
                ? FormattableString.Invariant($"{offset}:{storage.Description}") : storage.Description);
        }

        if (isExplicit)
            descriptions.Sort(StringComparer.Ordinal);

        string layoutName = isExplicit ? "explicit" : "sequential";
        long size = declaredSize == 0 ? Align(extent, alignment) : Math.Max(declaredSize, extent);
        string dimensions = pointerSize == 0 ? "" : FormattableString.Invariant($", bytes={size}, align={alignment}");
        string description = FormattableString.Invariant(
            $"{layoutName}(pack={pack}, size={declaredSize}{dimensions})[{string.Join(", ", descriptions)}]");
        return new LayoutStorage(description, size, alignment, storages) { Stated = isExplicit || declaredSize != 0 ? [(0, size)] : stated };
    }

    private static long Align(long offset, int alignment) => (offset + alignment - 1) / alignment * alignment;

    private static LayoutStorage PointerStorage(int pointerSize) =>
        new("pointer-sized", pointerSize, Math.Max(1, pointerSize), [new(0, pointerSize, LayoutKind.Pointer)]);

    private static LayoutStorage? FieldStorage(MetadataImage image, ref BlobReader signature, int pointerSize, int depth)
    {
        SignatureTypeCode code = signature.ReadSignatureTypeCode();
        if (code is SignatureTypeCode.Pointer or SignatureTypeCode.FunctionPointer)
        {
            // It takes up the same space, whatever it leads to.
            signature.Offset = signature.Length;
            return PointerStorage(pointerSize);
        }

        if (code is SignatureTypeCode.IntPtr or SignatureTypeCode.UIntPtr)
            return PointerStorage(pointerSize);

        if (code == SignatureTypeCode.TypeHandle)
        {
            EntityHandle handle = signature.ReadTypeHandle();
            if (image.ResolveLayoutType(handle) is not var (owner, type))
                return image.IsGuid(handle) ? GuidStorage : null;
            if (IsBasedOn(owner.Reader, type, "Enum"))
                return EnumStorage(owner.Reader, type) is { } storage ? NumberStorage(storage) : null;
            // The metadata has a pointer to an object or a function. In C#, .NET converts such a field.
            return image.IsWindows && (type.Attributes.HasFlag(TypeAttributes.Interface) || IsBasedOn(owner.Reader, type, "MulticastDelegate"))
                ? PointerStorage(pointerSize) : Layout(owner, type, pointerSize, depth + 1);
        }

        // In C#, .NET can convert a char to a single byte.
        return code == SignatureTypeCode.Char && image.IsWindows ? NumberStorage("u2") : Scalar(code) is { } scalar and not "void" ? NumberStorage(scalar) : null;
    }

    private static LayoutStorage NumberStorage(string code)
    {
        int size = code[1] - '0';
        return new(code, size, size, [new(0, size, code[0] == 'r' ? LayoutKind.Float : LayoutKind.Integer)]);
    }

    // A number of four bytes, two of two bytes, and eight single ones.
    private static readonly LayoutStorage GuidStorage = new("Guid", 16, 4,
        [new(0, 4, LayoutKind.Integer), new(4, 2, LayoutKind.Integer), new(6, 2, LayoutKind.Integer), .. Enumerable.Range(8, 8).Select(offset => new LayoutField(offset, 1, LayoutKind.Integer))]);
}
