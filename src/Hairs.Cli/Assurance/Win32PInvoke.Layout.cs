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
    private readonly Dictionary<LayoutProject, (ManagedLayout? Layout, string? Problem)> managedLayouts = [];

    /// <param name="Missing">Why a part of the code is not there, or null if all of it is.</param>
    private sealed record ManagedLayout(string Project, CSharpCompilation Compilation, IReadOnlyList<ManagedLayout> Dependencies, string? Missing)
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
        internal string? MarshallingDoubt => (changesMarshalling ??= References.DisablesMarshalling || sources.Values.Any(source => ChangesMarshalling(source.Text)))
            ? "The project uses DefaultCharSet or DisableRuntimeMarshalling, which change how .NET passes text and bool." : null;

        private bool? changesMarshalling;

        private static bool ChangesMarshalling(string? text) => text is not null &&
            (text.Contains("DefaultCharSet", StringComparison.Ordinal) || text.Contains("DisableRuntimeMarshalling", StringComparison.Ordinal));

        /// <summary>Why HAIRS cannot tell which of these attributes the selected build has, or null.</summary>
        internal string? RulesDoubt => (rulesDoubt ??= new(SelectedPaths.Where(file => ChangesMarshalling(sources[file].Text))
            .Select(file => Differs(file, tree => string.Join('\n', tree.GetCompilationUnitRoot().AttributeLists.Select(list => Text(list)))))
            .FirstOrDefault(doubt => doubt is not null))).Value;

        private StrongBox<string?>? rulesDoubt;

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
             // A field can declare several constants at once.
             where unit.Declaration == (reference.GetSyntax() is VariableDeclaratorSyntax one ? one.FirstAncestorOrSelf<BaseFieldDeclarationSyntax>() : reference.GetSyntax())
             select project.DoubtAbout(reference.SyntaxTree.FilePath, unit.Unit.Name)).FirstOrDefault(doubt => doubt is not null);

        /// <summary>Why a name in a declaration can be an alias for another type in another build, or null.</summary>
        /// <param name="tree">A file of this project or of one that it uses.</param>
        internal string? DoubtAboutNames(SyntaxTree tree, SyntaxNode declaration) => WithReferences().FirstOrDefault(project => project.TreeFor(tree.FilePath) == tree) is not { } owner ? null
            : declaration.DescendantNodes().OfType<IdentifierNameSyntax>().Select(name => name.Identifier.ValueText).Distinct(StringComparer.Ordinal)
                .Select(name => owner.AliasDoubts(tree.FilePath).GetValueOrDefault(name) ?? owner.AliasDoubts(null).GetValueOrDefault(name)).FirstOrDefault(doubt => doubt is not null);

        // The aliases of a file that depend on the build, with the reason, or the global ones of all files. Without the alias, its
        // name means something else.
        private Dictionary<string, string> AliasDoubts(string? file)
        {
            if (aliasDoubts.TryGetValue(file ?? "", out var doubts))
                return doubts;

            aliasDoubts.Add(file ?? "", doubts = new(StringComparer.Ordinal));
            foreach (string path in file is null ? SelectedPaths : [file])
            {
                if (sources[path].Text is not { } text || !Conditional.IsMatch(text) || EveryBranch(path) is not { } all)
                    continue;
                foreach (string name in AliasesOf(all).Select(directive => directive.Alias!.Name.Identifier.ValueText).Distinct(StringComparer.Ordinal))
                {
                    if (Differs(path, tree => string.Join('\n', AliasesOf(tree).Where(directive => directive.Alias!.Name.Identifier.ValueText == name).Select(directive => Text(directive)))) is { } doubt)
                        doubts.TryAdd(name, doubt);
                }
            }

            return doubts;

            IEnumerable<UsingDirectiveSyntax> AliasesOf(SyntaxTree tree) => tree.GetRoot().DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
                .OfType<UsingDirectiveSyntax>().Where(directive => directive.Alias is not null && (file is not null || directive.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword)));
        }

        private readonly Dictionary<string, Dictionary<string, string>> aliasDoubts = new(StringComparer.Ordinal);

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

        /// <summary>The files that the selected build compiles, or null if HAIRS cannot tell which those are.</summary>
        internal IEnumerable<SyntaxTree>? CompilationTrees() => References.SymbolProblem is null && References.CompileProblem is null
            ? SelectedPaths.Where(IsReadable).Select(file => TreeFor(file)!) : null;

        /// <summary>What is missing in these files, or null.</summary>
        internal string? UnreadFile => SelectedPaths.FirstOrDefault(file => !IsReadable(file)) is { } file ? $"HAIRS cannot read {file}." : null;

        private bool IsReadable(string file) => sources[file] is { Text: not null, Usable: true };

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

    // Only the bytes count. A structure may write a number with the other sign, nest its fields in another
    // way, or leave out an alternative of a union, as .NET's own NativeOverlapped does.
    private static string CompareStorage(LayoutStorage? expected, LayoutStorage? actual)
    {
        if (expected is null || actual is null)
            return "incomplete";
        if (expected.Size != actual.Size || Cuts(expected, actual).Any())
            return "failed";
        // The code can name the parts of a number as well, as long as it has all numbers as a whole.
        LayoutField[] others = [.. actual.Fields.Except(expected.Fields)];
        return others.Length == 0 ? LeftOut(expected, actual).Any() ? "incomplete" : "passed"
            : !expected.Fields.Except(actual.Fields).Any() && others.All(part => expected.Fields.Any(field => field.Contains(part))) ? "passed" : "incomplete";
    }

    // The fields that contradict Windows, because they cover only a part of a number. If the code has the same numbers as Windows
    // there as well, such a field is only another view of them. Unused bytes do no harm as long as nobody reads them.
    private static IEnumerable<LayoutField> Cuts(LayoutStorage expected, LayoutStorage actual)
    {
        HashSet<LayoutField> own = [.. actual.Fields];
        HashSet<long> managed = BytesOf(actual.Fields);
        return actual.Fields.Except(expected.Fields).Where(field =>
        {
            // In a union, nobody says which alternative a field is for, so one that fits is enough.
            LayoutField[] covered = [.. expected.Fields.Where(field.Overlaps)];
            bool isUnion = covered.Where((one, index) => covered[(index + 1)..].Any(one.Overlaps)).Any();
            return !covered.All(own.Contains) && (!isUnion && covered.All(other => !managed.IsSupersetOf(BytesOf([other]))) ||
                !covered.Any(other => other.Contains(field)) && (IsInside(field.Offset) || IsInside(field.Offset + field.Size)));

            // Whether a place is in the middle of a number, and nowhere between two.
            bool IsInside(long place) => covered.Any(other => other.Offset < place && place < other.Offset + other.Size) && covered.All(other => other.Offset != place && place != other.Offset + other.Size);
        });
    }

    // The fields of Windows that have no place in the C# struct. In a union, it needs only one of the alternatives. And a struct may
    // leave a field out where it states its size or its offsets. Otherwise, somebody may have forgotten it.
    private static IEnumerable<LayoutField> LeftOut(LayoutStorage expected, LayoutStorage actual)
    {
        HashSet<long> managed = BytesOf(actual.Fields);
        HashSet<LayoutField> covered = [.. expected.Fields.Where(field => managed.IsSupersetOf(BytesOf([field])))], unchosen = [];
        // The code can have exactly one alternative of a union. Then it does not need what another one has in a gap of it.
        foreach (var alternatives in expected.Unions)
        {
            LayoutField[] all = [.. alternatives.SelectMany(alternative => alternative)];
            long start = all.Min(field => field.Offset), end = all.Max(field => field.Offset + field.Size);
            LayoutField[] own = [.. actual.Fields.Where(field => start <= field.Offset && field.Offset < end)];
            foreach (var chosen in alternatives.Where(alternative => alternative.All(field => covered.Contains(field) || unchosen.Contains(field)) && own.All(alternative.Contains)).ToArray())
                unchosen.UnionWith(all.Except(chosen));
        }

        return expected.Fields.Except(covered).Except(unchosen).Where(field => !covered.Any(field.Overlaps) &&
            !BytesOf([field]).Except(managed).All(place => actual.Stated.Any(part => part.Offset <= place && place < part.Offset + part.Size)));
    }

    private static HashSet<long> BytesOf(IEnumerable<LayoutField> fields) => [.. fields.SelectMany(field => Enumerable.Range(0, field.Size).Select(index => field.Offset + index))];

    // Reads the symbols of the captured sources. Nothing runs, neither a source generator nor the build of the component, and an
    // error in one place does not matter for the others.
    private ManagedLayout? Compile(LayoutProject project, out string? problem) => CompileLayout(project,
        new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal), out problem);

    private ManagedLayout? CompileLayout(LayoutProject project, HashSet<string> activePaths, out string? problem)
    {
        if (activePaths.Contains(project.Path))
        {
            problem = $"ProjectReference cycle reaches '{project.Path}'.";
            return null;
        }
        if (managedLayouts.TryGetValue(project, out var cached))
        {
            problem = cached.Problem;
            return cached.Layout;
        }

        activePaths.Add(project.Path);
        try
        {
            ManagedLayout? layout = CompileProject(project, activePaths, out problem);
            managedLayouts[project] = (layout, problem);
            return layout;
        }
        finally
        {
            activePaths.Remove(project.Path);
        }
    }

    private ManagedLayout? CompileProject(LayoutProject project, HashSet<string> activePaths, out string? problem)
    {
        problem = null;
        if (project.CompilationTrees() is not { } trees)
        {
            problem = project.References.Problem;
            return null;
        }

        // Without a file or a referenced project, only its types are missing, as with a package.
        string? missing = project.References.ReferenceProblem ?? project.UnreadFile;
        var dependencies = new List<ManagedLayout>();
        foreach (LayoutProject reference in project.References.Projects)
        {
            ManagedLayout? dependency = CompileLayout(reference, activePaths, out string? lost);
            missing ??= lost ?? dependency?.Missing;
            if (dependency is not null)
                dependencies.AddRange([dependency, .. dependency.Dependencies]);
        }

        ManagedLayout[] distinct = [.. dependencies.DistinctBy(dependency => dependency.Name)];
        foreach (var conflict in distinct.GroupBy(dependency => dependency.Project, StringComparer.Ordinal).Where(group => group.Count() > 1).ToArray())
        {
            missing ??= $"ProjectReference graph for '{project.Path}' selects conflicting builds of '{conflict.Key}'.";
            distinct = [.. distinct.Except(conflict)];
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

        // The SDK writes this attribute if the project file asks for it.
        if (project.References.DisablesMarshalling)
            compilation = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("[assembly: global::System.Runtime.CompilerServices.DisableRuntimeMarshalling]", CSharpAssuranceScanner.OptionsFor([])));
        return new ManagedLayout(project.Path, compilation, distinct, missing);
    }

    /// <summary>A using that the project file adds to every source file.</summary>
    internal sealed record GlobalUsing(string Name, bool IsStatic = false, string? Alias = null);

    // What the SDK adds to the files of a project with ImplicitUsings.
    private static readonly string[] ImplicitUsings =
        ["System", "System.Collections.Generic", "System.IO", "System.Linq", "System.Net.Http", "System.Threading", "System.Threading.Tasks"];

    // The description shows the ordering, packing, explicit offsets and declared sizes. The fields
    // are the numbers and pointers in it, wherever they are nested, and are known for one pointer size.
    private sealed record LayoutStorage(string Description, long Size, int Alignment, IReadOnlyList<LayoutField> Fields)
    {
        /// <summary>The parts that state their size or their offsets, so that nobody expects them to name every field.</summary>
        internal IReadOnlyList<(long Offset, long Size)> Stated { get; init; } = [];

        /// <summary>What the pointers and the handles in it are for, and the characters, because their places do not show that.</summary>
        internal IReadOnlyList<(long Offset, Abi Type, FieldName? Name)> Types { get; init; } = [];

        /// <summary>The names of the fields, also of those inside of others. Two of the same size differ in nothing else.</summary>
        internal IReadOnlyList<NamedField> Names { get; init; } = [];

        /// <summary>The fields of each alternative, for every union in it. Those inside of others come first.</summary>
        internal IReadOnlyList<IReadOnlyList<IReadOnlyList<LayoutField>>> Unions { get; init; } = [];

        /// <summary>Where a list of any length begins, and what each of its elements takes up. It can only be at the end.</summary>
        internal (long Offset, LayoutStorage Element)? List { get; init; }

        /// <summary>The same layout without what begins at a place or after it.</summary>
        internal LayoutStorage Until(long end) => this with
        {
            Fields = [.. Fields.Where(field => field.Offset < end)],
            Unions = [.. Unions.Select(union => union.Select(alternative => alternative.Where(field => field.Offset < end).ToArray()).Where(alternative => alternative.Length != 0).ToArray()).Where(union => union.Length > 1)],
        };
    }

    /// <param name="Short">What is left without the letters for a type or a struct, in the form of <see cref="Plain"/>.</param>
    private sealed record FieldName(string Full, string Short)
    {
        internal string Plain { get; } = Win32PInvoke.Plain(Full);
    }

    /// <param name="Code">What the field is, if it holds one value, or several of one kind.</param>
    /// <param name="Group">Where the struct begins that the field is in, if that one has a name. Such fields go together.</param>
    private sealed record NamedField(long Offset, long Size, FieldName Name, string? Code, long? Group);

    private enum LayoutKind { Integer, Pointer, Float }

    private readonly record struct LayoutField(long Offset, int Size, LayoutKind Kind)
    {
        internal bool Overlaps(LayoutField other) => Offset < other.Offset + other.Size && other.Offset < Offset + Size;

        internal bool Contains(LayoutField other) => Offset <= other.Offset && other.Offset + other.Size <= Offset + Size;
    }

    private const int DeepestLayout = 16;

    private static LayoutStorage? Layout(MetadataImage image, TypeDefinition type, int pointerSize, int processors, int depth)
    {
        TypeAttributes kind = type.Attributes & TypeAttributes.LayoutMask;
        if (depth >= DeepestLayout || kind is not (TypeAttributes.SequentialLayout or TypeAttributes.ExplicitLayout))
            return null;

        bool isExplicit = kind == TypeAttributes.ExplicitLayout;
        var fields = new List<(long? Offset, LayoutStorage Storage, FieldName? Name)>();
        FieldDefinition[] own = [.. type.GetFields().Select(image.Reader.GetFieldDefinition).Where(field => !field.Attributes.HasFlag(FieldAttributes.Static))];
        string start = StartOf([.. own.Select(field => image.Reader.GetString(field.Name)).Where(name => !Invented.IsMatch(name))]);
        foreach (FieldDefinition field in own)
        {
            Abi abi = field.DecodeSignature(new NativeTypes(image, processors, type, depth + 1), null);
            if (!field.GetMarshallingDescriptor().IsNil || StorageOf(abi, pointerSize) is not { } storage)
                return null;
            if (abi is AbiArray { Element: var element } && AttributeValue(image.Reader, field.GetCustomAttributes(), Annotations, "FlexibleArrayAttribute") is not null)
                storage = storage with { List = (0, StorageOf(element, pointerSize)!) };
            string name = image.Reader.GetString(field.Name);
            fields.Add((isExplicit ? field.GetOffset() : null, storage, new(name, Plain(SmallLetters.Replace(name.StartsWith(start, StringComparison.Ordinal) ? name[start.Length..] : name, "")))));
        }

        TypeLayout layout = type.GetLayout();
        return Layout(isExplicit, layout.PackingSize, layout.Size, fields, pointerSize);
    }

    // What all fields of a struct begin with, such as usri1_ for a user, or the c of cx and cy.
    private static string StartOf(string[] names)
    {
        string shortest = names.MinBy(name => name.Length) ?? "";
        string start = string.Concat(shortest.TakeWhile((letter, index) => !char.IsUpper(letter) && names.All(name => name[index] == letter)));
        // Each field keeps a name, and the words behind the first underscore count, as in sv101_version_major.
        return start == shortest ? "" : start[..(start.IndexOf('_') is > 0 and var end ? end : start.Length)];
    }

    // Such as dw in dwFlags, and lb in lbStyle.
    private static readonly Regex SmallLetters = new("^_*[a-z]+(?=[A-Z])", RegexOptions.CultureInvariant);

    // The rules of C, which .NET follows as well. A field without an offset comes after the one before it.
    private static LayoutStorage? Layout(bool isExplicit, int packing, int declaredSize, IReadOnlyList<(long? Offset, LayoutStorage Storage, FieldName? Name)> fields, int pointerSize)
    {
        if (fields.Count == 0)
            return null;
        // HANDLE, BOOL and HRESULT are structs around one field, and take up what the field does.
        if (!isExplicit && packing == 0 && declaredSize == 0 && fields is [var (_, only, called)])
            return called is null ? only : only with { Names = [new(0, only.Size, called, CodeOf(only), null), .. only.Names] };

        int pack = packing == 0 ? 8 : packing;
        var descriptions = new List<string>();
        var storages = new List<LayoutField>();
        var stated = new List<(long Offset, long Size)>();
        var types = new List<(long Offset, Abi Type, FieldName? Name)>();
        var names = new List<NamedField>();
        var unions = new List<IReadOnlyList<IReadOnlyList<LayoutField>>>();
        var parts = new List<(long Start, LayoutField[] Fields)>();
        (long Offset, LayoutStorage Element)? list = null;
        long extent = 0;
        int alignment = 1;
        foreach (var (position, storage, name) in fields)
        {
            int fieldAlignment = Math.Min(pack, storage.Alignment);
            long offset = position ?? Align(extent, fieldAlignment);
            if (offset < 0)
                return null;

            alignment = Math.Max(alignment, fieldAlignment);
            extent = Math.Max(extent, offset + storage.Size);
            LayoutField[] own = [.. storage.Fields.Select(inner => inner with { Offset = offset + inner.Offset })];
            storages.AddRange(own);
            parts.Add((offset, own));
            unions.AddRange(storage.Unions.Select(union => union.Select(alternative => alternative.Select(inner => inner with { Offset = offset + inner.Offset }).ToArray()).ToArray()));
            stated.AddRange(storage.Stated.Select(inner => (offset + inner.Offset, inner.Size)));
            types.AddRange(storage.Types.Select(inner => (offset + inner.Offset, inner.Type, inner.Name ?? name)));
            if (name is not null)
                names.Add(new(offset, storage.Size, name, CodeOf(storage), null));
            // The fields of a struct without a name belong to the one around it.
            names.AddRange(storage.Names.Select(inner => inner with
            {
                Offset = offset + inner.Offset, Group = inner.Group is { } place ? offset + place : name is null || Invented.IsMatch(name.Full) ? null : offset,
            }));
            list = storage.List is var (start, element) ? (offset + start, element) : null;
            descriptions.Add(isExplicit || pointerSize != 0
                ? FormattableString.Invariant($"{offset}:{storage.Description}") : storage.Description);
        }

        if (isExplicit)
            descriptions.Sort(StringComparer.Ordinal);
        // Fields that begin in one place are alternatives.
        unions.AddRange(parts.GroupBy(part => part.Start).Where(group => group.Count() > 1).Select(group => group.Select(part => part.Fields).ToArray()));

        string layoutName = isExplicit ? "explicit" : "sequential";
        long size = declaredSize == 0 ? Align(extent, alignment) : Math.Max(declaredSize, extent);
        string dimensions = pointerSize == 0 ? "" : FormattableString.Invariant($", bytes={size}, align={alignment}");
        string description = FormattableString.Invariant(
            $"{layoutName}(pack={pack}, size={declaredSize}{dimensions})[{string.Join(", ", descriptions)}]");
        return new LayoutStorage(description, size, alignment, storages) { Stated = isExplicit || declaredSize != 0 ? [(0, size)] : stated, Types = types, Names = names, Unions = unions, List = isExplicit ? null : list };

        static string? CodeOf(LayoutStorage storage) => storage.Description.Contains('(') ? null : storage.Description;
    }

    private static long Align(long offset, int alignment) => (offset + alignment - 1) / alignment * alignment;

    private static LayoutStorage PointerStorage(int pointerSize) =>
        new("pointer-sized", pointerSize, Math.Max(1, pointerSize), [new(0, pointerSize, LayoutKind.Pointer)]);

    private static LayoutStorage NumberStorage(string code)
    {
        int size = code[1] - '0';
        return new(code, size, size, [new(0, size, code[0] == 'r' ? LayoutKind.Float : LayoutKind.Integer)]);
    }

    // A number of four bytes, two of two bytes, and eight single ones.
    private static readonly LayoutStorage GuidStorage = new("Guid", 16, 4,
        [new(0, 4, LayoutKind.Integer), new(4, 2, LayoutKind.Integer), new(6, 2, LayoutKind.Integer), .. Enumerable.Range(8, 8).Select(offset => new LayoutField(offset, 1, LayoutKind.Integer))]);
}
