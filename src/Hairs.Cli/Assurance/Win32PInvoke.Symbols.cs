// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis.CSharp;

namespace Hairs.Cli.Assurance;

internal sealed partial class Win32PInvoke
{
    private sealed record ProjectInputs(IReadOnlyList<string> Symbols, IReadOnlySet<string>? CompileFiles,
        string? CompileProblem, IReadOnlyList<LayoutReference>? ProjectReferences, string? ReferenceProblem, BuildSelection EffectiveBuild,
        IReadOnlyList<LayoutFileTime> FileTimes, bool DisablesMarshalling, IReadOnlyList<GlobalUsing> Usings, string? PlatformTarget, string? RuntimeIdentifier,
        IReadOnlyList<OtherBuild> OtherBuilds, UnknownSymbols? UnknownSymbols);

    /// <summary>Another build that the options and the project leave possible.</summary>
    /// <param name="Reason">What makes the difference, and which option helps.</param>
    internal sealed record OtherBuild(IReadOnlyList<string> Symbols, string Reason);

    /// <summary>Preprocessor symbols that HAIRS cannot tell, so that every build may have them or not.</summary>
    internal sealed record UnknownSymbols(Func<string, bool> Include, string Reason);

    // NET, NET48, NET8_0_OR_GREATER, NETSTANDARD2_0, WINDOWS and WINDOWS10_0_19041_0_OR_GREATER.
    private static readonly Regex FrameworkSymbol = new(
        @"^(?:NET|NETCOREAPP|NETSTANDARD|NETFRAMEWORK|WINDOWS|ANDROID|IOS|MACCATALYST|MACOS|TVOS|TIZEN|BROWSER)(?:[0-9][0-9_]*(?:_OR_GREATER)?)?$",
        RegexOptions.CultureInvariant);

    private static readonly string[] DesktopVersions =
        ["20", "30", "35", "40", "45", "451", "452", "46", "461", "462", "47", "471", "472", "48", "481"];

    // net10.0-windows10.0.19041.0 is net10.0 with symbols for a platform.
    private static readonly Regex PlatformFramework = new(@"^(net[0-9]+\.[0-9]+)-([a-z]+)[0-9.]*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static string WithoutPlatform(string framework) => PlatformFramework.Match(framework) is { Success: true } found ? found.Groups[1].Value : framework;

    private static ProjectInputs? ReadProjectInputs(XDocument document, string root, string projectFile,
        BuildSelection build, List<LayoutSource> imports, IEnumerable<string> candidates, bool checkFramework, out string? problem)
    {
        problem = null;
        XElement? project = document.Root;
        if (project is null || project.Attribute("Condition") is not null)
            return null;

        string? sdk = project.Attribute("Sdk")?.Value.Split('/')[0];
        bool dotnetSdk = sdk == "Microsoft.NET.Sdk" || sdk?.StartsWith("Microsoft.NET.Sdk.", StringComparison.Ordinal) == true;
        if (dotnetSdk && checkFramework)
        {
            // The SDK queries referenced projects without the importing
            // project's TargetFramework before choosing a compatible build.
            var discoveryImports = new List<LayoutSource>();
            var discovery = new SymbolProperties(root, projectFile, build with { TargetFramework = null },
                discoveryImports, startFramework: "");
            bool evaluated = ReadProperties(discovery, out _);
            imports.AddRange(discoveryImports.Except(imports));
            if (!evaluated || !discovery.TrySelectReferenceFramework(build.TargetFramework, out string? selected))
            {
                problem = discovery.InputProblem;
                return null;
            }

            build = build with { TargetFramework = selected };
        }

        // Nobody has to select a framework if the project names a single one.
        (IReadOnlyList<string> Names, string? Start) own = ([], null);
        if (dotnetSdk && build.TargetFramework is null)
        {
            var discovery = new SymbolProperties(root, projectFile, build, [], startFramework: "");
            if (ReadProperties(discovery, out _))
                own = discovery.Frameworks;
        }

        var evaluator = new SymbolProperties(root, projectFile, build, imports, own.Start);
        if (!ReadProperties(evaluator, out int implicitCompileStart) ||
            evaluator["DefineConstants"] is not { } constants ||
            !evaluator.TrySwitch("DisableImplicitFrameworkDefines", out bool disableFramework) ||
            !evaluator.TrySwitch("DisableImplicitConfigurationDefines", out bool disableConfiguration) ||
            !evaluator.TrySwitch("DisableDiagnosticTracing", out bool disableTracing) ||
            evaluator.EffectiveBuild() is not { } effective)
        {
            problem = evaluator.InputProblem;
            return null;
        }

        IReadOnlySet<string>? compileFiles = evaluator.SelectCompileFiles(candidates, dotnetSdk, implicitCompileStart,
            out string? compileProblem);

        string[] declared = constants.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (declared.Any(symbol => !SyntaxFacts.IsValidIdentifier(symbol) || symbol is "true" or "false"))
            return null;

        // The symbols of each configuration and of each framework that is possible. HAIRS reads the first of them.
        var symbols = new HashSet<string>(declared, StringComparer.Ordinal);
        string[][] configurations = [[]];
        IReadOnlySet<string>[] frameworks = [new HashSet<string>()];
        UnknownSymbols? unknown = null;
        string frameworkReason = "";
        if (dotnetSdk && !evaluator.HasGlobalDefineConstants && !disableConfiguration)
        {
            string? implicitDefine = effective.Configuration?.ToUpperInvariant().Replace('-', '_').Replace('.', '_').Replace(' ', '_');
            configurations = implicitDefine is null ? [[], ["DEBUG"], ["RELEASE"]] : SyntaxFacts.IsValidIdentifier(implicitDefine) ? [[implicitDefine]] : [[]];
        }

        if (dotnetSdk && !evaluator.HasGlobalDefineConstants && !disableFramework)
        {
            if (disableTracing)
                symbols.Remove("TRACE");

            IReadOnlyList<string> names = effective.TargetFramework is { } target ? [target] : own.Names;
            frameworkReason = "The code depends on the target framework, and " + (names is [var single] ? $"HAIRS does not know all symbols of {single}."
                : $"{Path.GetRelativePath(Path.GetFullPath(root), projectFile).Replace('\\', '/')} does not say which one is used. Select one with --target-framework.");
            var known = names.Select(ReadFrameworkSymbols).ToArray();
            string[] platforms = [.. known.Select(framework => framework.Platform).OfType<string>()];
            if (known.Length == 0 || known.Any(framework => framework.Symbols is null))
                unknown = new(FrameworkSymbol.IsMatch, frameworkReason);
            else
                frameworks = [.. known.Select(framework => framework.Symbols!)];
            // The installed SDK decides which versions of a platform have a symbol.
            if (unknown is null && platforms.Length != 0)
                unknown = new(symbol => platforms.Any(platform => symbol.StartsWith(platform, StringComparison.Ordinal) &&
                    symbol.Length > platform.Length && char.IsAsciiDigit(symbol[platform.Length])), frameworkReason);
        }

        // What differs in one respect comes first, because its reason is the right one.
        OtherBuild[] others = [.. from configuration in Enumerable.Range(0, configurations.Length)
            from framework in Enumerable.Range(0, frameworks.Length)
            where configuration + framework != 0
            orderby configuration != 0 && framework != 0
            select new OtherBuild(With(configuration, framework),
                configuration == 0 ? frameworkReason : "The code depends on the configuration. Select one with --configuration.")];

        return new ProjectInputs(With(0, 0), compileFiles, compileProblem,
            evaluator.SelectProjectReferences(), evaluator.ReferenceProblem, effective, evaluator.FileTimes,
            // The SDK turns this property into an attribute. A value that cannot be read may be true.
            DisablesMarshalling: !evaluator.TrySwitch("DisableRuntimeMarshalling", out bool disabled) || disabled,
            Usings: dotnetSdk ? evaluator.SelectUsings() : [], evaluator["PlatformTarget"], dotnetSdk ? evaluator["RuntimeIdentifier"] : null, others, unknown);

        string[] With(int configuration, int framework) =>
            [.. symbols.Union(configurations[configuration]).Union(frameworks[framework]).Order(StringComparer.Ordinal)];

        bool ReadProperties(SymbolProperties properties, out int implicitStart)
        {
            implicitStart = 0;
            if (dotnetSdk)
            {
                if (!properties.ImportDirectoryFile("Directory.Build.props"))
                    return false;
                properties.ApplySdkDefaults();
                implicitStart = properties.CompileItemGroupCount;
            }
            if (!properties.Read(project, projectFile))
                return false;
            // The SDK looks at the framework here. Directory.Build.targets comes too late to change it.
            properties.Frameworks = properties.ReadFrameworks();
            return !dotnetSdk || properties.ImportDirectoryFile("Directory.Build.targets");
        }
    }

    // The symbols that the SDK defines for a framework, or null if HAIRS does not know them, and the platform that has more.
    private static (IReadOnlySet<string>? Symbols, string? Platform) ReadFrameworkSymbols(string framework)
    {
        var symbols = new HashSet<string>(StringComparer.Ordinal);
        Match platform = PlatformFramework.Match(framework);
        if (TryReadCoreFramework(platform.Success ? platform.Groups[1].Value : framework, out Version? version))
        {
            symbols.UnionWith(["NET", "NETCOREAPP",
                FormattableString.Invariant($"NET{version.Major}_{version.Minor}")]);
            AddLegacyCoreCompatibilitySymbols(symbols, version);
            for (int major = 5; major <= version.Major; major++)
                symbols.Add(FormattableString.Invariant($"NET{major}_0_OR_GREATER"));
            symbols.Add(FormattableString.Invariant($"NET{version.Major}_{version.Minor}_OR_GREATER"));
            if (!platform.Success)
                return (symbols, null);

            string name = platform.Groups[2].Value.ToUpperInvariant();
            symbols.Add(name);
            return (symbols, name);
        }

        int desktop = framework.StartsWith("net", StringComparison.OrdinalIgnoreCase) ? Array.IndexOf(DesktopVersions, framework[3..]) : -1;
        if (desktop >= 0)
        {
            symbols.UnionWith(["NETFRAMEWORK", "NET" + DesktopVersions[desktop]]);
            symbols.UnionWith(DesktopVersions.Take(desktop + 1).Select(older => $"NET{older}_OR_GREATER"));
            return (symbols, null);
        }

        if (TryReadLegacyCoreFramework(framework, out Version? legacyVersion))
        {
            symbols.UnionWith(["NETCOREAPP", FormattableString.Invariant($"NETCOREAPP{legacyVersion.Major}_{legacyVersion.Minor}")]);
            AddLegacyCoreCompatibilitySymbols(symbols, legacyVersion);
            return (symbols, null);
        }

        if (TryReadStandardFramework(framework, out Version? standardVersion))
        {
            symbols.UnionWith(["NETSTANDARD", FormattableString.Invariant($"NETSTANDARD{standardVersion.Major}_{standardVersion.Minor}")]);
            for (int major = 1; major <= standardVersion.Major; major++)
            {
                int lastMinor = major == standardVersion.Major ? standardVersion.Minor : 6;
                for (int minor = 0; minor <= lastMinor; minor++)
                    symbols.Add(FormattableString.Invariant($"NETSTANDARD{major}_{minor}_OR_GREATER"));
            }

            return (symbols, null);
        }

        return (null, null);
    }

    private static void AddLegacyCoreCompatibilitySymbols(HashSet<string> symbols, Version framework)
    {
        foreach (Version version in LegacyCoreVersions)
        {
            if (version <= framework)
                symbols.Add(FormattableString.Invariant($"NETCOREAPP{version.Major}_{version.Minor}_OR_GREATER"));
        }
    }

    // Evaluate local XML in import order without executing targets or loading
    // SDK/package imports to obtain project inputs.
    // Without a selected framework, the property TargetFramework has the value startFramework. Null means that it is unknown.
    private sealed partial class SymbolProperties(string root, string projectFile, BuildSelection build, List<LayoutSource> imports, string? startFramework = null)
    {
        private readonly Dictionary<string, string?> properties = InitialProperties(build, startFramework);
        private readonly HashSet<string> globals = ReadGlobals(build.GlobalProperties).Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> removed = SplitAssignments(build.RemovedProperties).ToHashSet(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> visiting = new(PathComparer);
        private readonly HashSet<string> visited = new(PathComparer);
        private readonly string fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

        private string? frameworkDeclarationFile;

        internal bool TrySelectReferenceFramework(string? requested, out string? selected)
        {
            selected = requested;
            string? targets = this["TargetFramework"] == "" && properties.ContainsKey("TargetFrameworks")
                ? this["TargetFrameworks"] : this["TargetFramework"];
            if (targets == "")
                return true;

            string[] declared = SplitAssignments(targets);
            if (declared.Contains(requested, StringComparer.OrdinalIgnoreCase))
                return true;

            if (requested is null)
                return Unsupported("no target framework was requested");
            bool coreConsumer = TryReadCoreFramework(WithoutPlatform(requested), out Version? consumer) ||
                TryReadLegacyCoreFramework(requested, out consumer);
            if (!coreConsumer && !TryReadStandardFramework(requested, out consumer))
                return Unsupported("framework compatibility is outside the supported .NET targets");

            Version standardLimit = !coreConsumer ? consumer! : consumer!.Major switch
            {
                1 => new Version(1, 6),
                2 => new Version(2, 0),
                _ => HighestStandardVersion
            };
            (string Name, Version Version)? nearestCore = null;
            (string Name, Version Version)? nearestStandard = null;
            foreach (string candidate in declared)
            {
                if (TryReadCoreFramework(candidate, out Version? core) || TryReadLegacyCoreFramework(candidate, out core))
                {
                    if (coreConsumer && core <= consumer && (nearestCore is null || core > nearestCore.Value.Version))
                        nearestCore = (candidate, core);
                }
                else if (TryReadStandardFramework(candidate, out Version? standard))
                {
                    if (standard <= standardLimit && (nearestStandard is null || standard > nearestStandard.Value.Version))
                        nearestStandard = (candidate, standard);
                }
                else
                {
                    return Unsupported("framework compatibility is outside the supported .NET targets");
                }
            }

            selected = (nearestCore ?? nearestStandard)?.Name;
            return selected is not null || Unsupported("no compatible target framework was found");

            bool Unsupported(string reason) => InputFailure(frameworkDeclarationFile ?? projectFile,
                "ProjectReference target framework selection",
                $"requested '{requested}', declared '{targets ?? "unresolved"}'. {reason}");
        }

        internal string? InputProblem { get; private set; }

        private string EvaluationProblem(string file, string operation, string? expression) =>
            $"In project '{Path.GetRelativePath(fullRoot, projectFile).Replace('\\', '/')}', " +
            $"'{Path.GetRelativePath(fullRoot, file).Replace('\\', '/')}' could not be evaluated: {operation}" +
            (expression is null ? "." : $" = {expression}.");

        private bool InputFailure(string file, string operation, string? expression)
        {
            InputProblem ??= EvaluationProblem(file, operation, expression);
            return false;
        }

        /// <summary>
        /// The usings of the SDK and those from <c>Using</c> items. HAIRS leaves out what it cannot evaluate, because then a name
        /// is missing in the code, and the comparison says so.
        /// </summary>
        internal IReadOnlyList<GlobalUsing> SelectUsings()
        {
            List<GlobalUsing> selected = this["ImplicitUsings"]?.ToUpperInvariant() is "ENABLE" or "TRUE" ? [.. ImplicitUsings.Select(name => new GlobalUsing(name))] : [];
            foreach (var (group, item, file, _) in referenceItemOperations.Where(operation => operation.Item.Name.LocalName == "Using"))
            {
                if (PropertyCondition(group, file) != true || PropertyCondition(item, file) != true)
                    continue;
                string[] removed = SplitAssignments(Read("Remove"));
                selected.RemoveAll(found => removed.Contains(found.Name, StringComparer.OrdinalIgnoreCase));
                selected.AddRange(SplitAssignments(Read("Include")).Select(name =>
                    new GlobalUsing(name, bool.TryParse(Read("Static"), out bool isStatic) && isStatic, Read("Alias") is { Length: > 0 } alias ? alias : null)));

                string? Read(string name) => (item.Attribute(name)?.Value ?? item.Elements().FirstOrDefault(element => element.Name.LocalName == name)?.Value) is { } value
                    ? Expand(value, file) : null;
            }

            return selected;
        }

        private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        internal string? this[string name] => properties.GetValueOrDefault(name);

        /// <summary>
        /// The frameworks that a project names, and what TargetFramework is when MSBuild starts to read the project:
        /// nothing, or an entry of TargetFrameworks. If there are several, it is unknown.
        /// </summary>
        internal (IReadOnlyList<string> Names, string? Start) Frameworks { get; set; } = ([], null);

        internal (IReadOnlyList<string> Names, string? Start) ReadFrameworks()
        {
            string? single = this["TargetFramework"];
            string[] names = single is { Length: > 0 } ? [single]
                : single == "" && this["TargetFrameworks"] is { } several ? [.. SplitAssignments(several).Distinct(StringComparer.OrdinalIgnoreCase)] : [];
            return !names.All(IsBuildSelectionName) ? ([], null) : (names, single is { Length: > 0 } ? "" : names is [var only] ? only : null);
        }

        internal bool HasGlobalDefineConstants => globals.Contains("DefineConstants");

        private static Dictionary<string, string?> InitialProperties(BuildSelection build, string? startFramework)
        {
            var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["DefineConstants"] = "",
                ["Configuration"] = build.Configuration,
                ["Platform"] = build.Platform,
                ["TargetFramework"] = build.TargetFramework ?? startFramework,
                ["DefaultItemExcludes"] = "",
                ["DefaultExcludesInProjectFolder"] = "",
                ["DefaultItemExcludesInProjectFolder"] = "",
            };
            foreach (var (name, value) in ReadGlobals(build.GlobalProperties))
                result[name] = value;
            foreach (string name in SplitAssignments(build.RemovedProperties))
                result[name] = "";
            return result;
        }

        internal bool TrySwitch(string name, out bool enabled, bool defaultValue = false)
        {
            enabled = defaultValue;
            return !properties.ContainsKey(name) || bool.TryParse(this[name], out enabled);
        }

        internal void ApplySdkDefaults()
        {
            if (removed.Contains("Configuration") && this["Configuration"] == "")
                properties["Configuration"] = "Debug";
            if (removed.Contains("Platform") && this["Platform"] == "")
                properties["Platform"] = "AnyCPU";
            if (!HasGlobalDefineConstants && this["DefineConstants"] is { } constants)
                properties["DefineConstants"] = constants + ";TRACE";
        }

        internal BuildSelection? EffectiveBuild()
        {
            if (!ReadLocal("Configuration", build.Configuration, false, out string? configuration) ||
                !ReadLocal("Platform", build.Platform, false, out string? platform) ||
                !ReadLocal("TargetFramework", build.TargetFramework, true, out string? framework))
                return null;

            return build with { Configuration = configuration, Platform = platform, TargetFramework = framework };

            bool ReadLocal(string name, string? inherited, bool required, out string? value)
            {
                if (!removed.Contains(name))
                {
                    value = inherited;
                    return true;
                }

                value = this[name];
                if (!required && value == "")
                {
                    value = null;
                    return true;
                }

                return value is not null && IsBuildSelectionName(value);
            }
        }

        internal bool ImportDirectoryFile(string name)
        {
            for (string? directory = Path.GetDirectoryName(Path.GetFullPath(projectFile)); directory is not null;
                directory = Path.GetDirectoryName(directory))
            {
                string candidate = Path.Combine(directory, name);
                if (File.Exists(candidate))
                    return ReadImport(candidate);
                if (PathComparer.Equals(directory, fullRoot))
                    break;
            }

            return true;
        }

        internal bool Read(XElement document, string file)
        {
            if (document.Name.LocalName != "Project" || document.Attribute("Condition") is not null)
                return false;

            return ReadElements(document, file);
        }

        private bool ReadElements(XElement container, string file)
        {
            foreach (XElement element in container.Elements())
            {
                switch (element.Name.LocalName)
                {
                    case "ItemGroup":
                        if (element.Elements().Any(item => item.Name.LocalName == "Compile"))
                            compileItemGroups.Add((element, file));
                        int groupStart = referenceItemOperations.Count;
                        foreach (XElement item in element.Elements())
                            referenceItemOperations.Add((element, item, file, groupStart));
                        break;
                    case "ItemDefinitionGroup":
                        referenceItemDefinitionGroups.Add((element, file));
                        break;
                    case "PropertyGroup":
                        ReadProperties(element, file);
                        break;
                    case "Choose":
                        if (!ReadChoose(element, file))
                            return false;
                        break;
                    case "Import":
                        if (!ReadImportElement(element, file))
                            return false;
                        break;
                    case "ImportGroup":
                        bool? active = PropertyCondition(element, file);
                        if (active is null)
                            return InputFailure(file, "ImportGroup Condition", element.Attribute("Condition")?.Value);
                        if (active == true && element.Elements().Any(import =>
                            import.Name.LocalName != "Import" || !ReadImportElement(import, file)))
                            return InputFailure(file, "ImportGroup", element.ToString(SaveOptions.DisableFormatting));
                        break;
                    default:
                        if (element.DescendantsAndSelf().Any(node => node.Name.LocalName is
                            "Import" or "DefineConstants" or "DisableImplicitFrameworkDefines"
                            or "DisableImplicitConfigurationDefines" or "DisableDiagnosticTracing"))
                            return false;
                        if (element.Descendants().FirstOrDefault(node => node.Name.LocalName == "Compile") is { } unsupportedCompileItemsNode)
                            unsupportedCompileItems ??= EvaluationProblem(file, "Compile inside " + element.Name.LocalName,
                                unsupportedCompileItemsNode.ToString(SaveOptions.DisableFormatting));
                        if (element.Descendants().FirstOrDefault(node => node.Name.LocalName == "ProjectReference") is { } unsupportedProjectReferencesNode)
                            unsupportedProjectReferences ??= EvaluationProblem(file, "ProjectReference inside " + element.Name.LocalName,
                                unsupportedProjectReferencesNode.ToString(SaveOptions.DisableFormatting));
                        break;
                }
            }

            return true;
        }

        private bool ReadChoose(XElement choose, string file)
        {
            XElement[] branches = choose.Elements().ToArray();
            if (choose.HasAttributes || branches.Length == 0 || branches[0].Name.LocalName != "When")
                return false;

            XElement? selected = null;
            for (int index = 0; index < branches.Length; index++)
            {
                XElement branch = branches[index];
                if (branch.Elements().Any(child => child.Name.LocalName is not ("PropertyGroup" or "ItemGroup" or "Choose")))
                    return false;

                if (branch.Name.LocalName == "Otherwise")
                {
                    if (index != branches.Length - 1 || branch.HasAttributes)
                        return false;
                    selected ??= branch;
                    continue;
                }

                if (branch.Name.LocalName != "When" || branch.Attribute("Condition") is null ||
                    branch.Attributes().Any(attribute => attribute.Name.LocalName != "Condition"))
                    return false;

                // MSBuild selects the first matching branch during property
                // evaluation and evaluates only that branch's items later.
                if (selected is null)
                {
                    bool? active = PropertyCondition(branch, file);
                    if (active is null)
                        return InputFailure(file, "When Condition", branch.Attribute("Condition")?.Value);
                    if (active == true)
                        selected = branch;
                }
            }

            return selected is null || ReadElements(selected, file);
        }

        private void ReadProperties(XElement group, string file)
        {
            bool? groupActive = PropertyCondition(group, file);
            if (groupActive == false)
                return;

            foreach (XElement property in group.Elements())
            {
                string name = property.Name.LocalName;
                if (globals.Contains(name) ||
                    (build.Configuration is not null && name.Equals("Configuration", StringComparison.OrdinalIgnoreCase)) ||
                    (build.Platform is not null && name.Equals("Platform", StringComparison.OrdinalIgnoreCase)) ||
                    (build.TargetFramework is not null && name.Equals("TargetFramework", StringComparison.OrdinalIgnoreCase)))
                    continue;

                bool? active = groupActive == true ? PropertyCondition(property, file) : null;
                if (active != false)
                {
                    properties[name] = active == true && !property.HasElements ? Expand(property.Value, file) : null;
                    if (name.Equals("TargetFramework", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("TargetFrameworks", StringComparison.OrdinalIgnoreCase))
                        frameworkDeclarationFile = file;
                }
            }
        }

        private bool ReadImportElement(XElement import, string file)
        {
            bool? active = PropertyCondition(import, file);
            if (active != true)
                return active == false || InputFailure(file, "Import Condition", import.Attribute("Condition")?.Value);

            string? target = import.Attribute("Project")?.Value;
            return (import.Attributes().All(attribute => attribute.Name.LocalName is "Project" or "Condition" or "Label") &&
                target is not null && ReadImportTargets(target, file)) || InputFailure(file, "Import Project", target);
        }

        private bool? LocalPathExists(string operand, string file)
        {
            try
            {
                string? path = ImportPath(operand, file);
                return path is null ? null : File.Exists(path) || Directory.Exists(path);
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                return false;
            }
        }

        private bool? PropertyCondition(XElement element, string file) =>
            EvaluateCondition(element, (left, right) =>
            {
                string? leftValue = Expand(left, file);
                string? rightValue = Expand(right, file);
                return leftValue is null || rightValue is null ? null
                    : string.Equals(leftValue, rightValue, StringComparison.OrdinalIgnoreCase);
            }, operand => LocalPathExists(operand, file));

        private string? ImportPath(string value, string file)
        {
            string? expanded = Expand(value, file)?.Trim();
            if (string.IsNullOrEmpty(expanded) || expanded.IndexOfAny(['*', '?', ';', '%']) >= 0)
                return null;

            return LocalImportPath(ResolveImportPath(expanded, file));
        }

        private string? LocalImportPath(string full)
        {
            string relative = Path.GetRelativePath(fullRoot, full).Replace('\\', '/');
            if (relative == ".." || relative.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relative))
                return null;
            return DeterministicVerification.LocalSnapshot(fullRoot, relative);
        }

        private bool ReadImport(string path)
        {
            string? full = LocalImportPath(path);
            if (full is null)
                return false;
            if (visiting.Contains(full))
                return InputFailure(full, "Import cycle", Path.GetRelativePath(fullRoot, full).Replace('\\', '/'));
            if (visited.Contains(full))
                return true;

            try
            {
                byte[] bytes = File.ReadAllBytes(full);
                var evidence = new LayoutSource(Path.GetRelativePath(fullRoot, full).Replace('\\', '/'),
                    DeterministicVerification.Fingerprint(bytes));
                if (!imports.Contains(evidence))
                    imports.Add(evidence);
                using var stream = new MemoryStream(bytes, writable: false);
                XElement document = XElement.Load(stream);
                visiting.Add(full);
                try
                {
                    if (!Read(document, full))
                        return InputFailure(full, "Imported project", document.Name.LocalName);
                    visited.Add(full);
                    return true;
                }
                finally
                {
                    visiting.Remove(full);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or XmlException)
            {
                return InputFailure(full, "Import read", null);
            }
        }

    }
}
