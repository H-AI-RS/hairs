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
        IReadOnlyList<LayoutFileTime> FileTimes, bool DisablesMarshalling, IReadOnlyList<UnknownSymbols> UnknownSymbols);

    /// <summary>Preprocessor symbols that the selected build may or may not have.</summary>
    /// <param name="Reason">Why HAIRS cannot tell, and what helps.</param>
    internal sealed record UnknownSymbols(Func<string, bool> Include, string Reason);

    // NET, NET48, NET8_0_OR_GREATER, NETSTANDARD2_0, WINDOWS and WINDOWS10_0_19041_0_OR_GREATER.
    private static readonly Regex FrameworkSymbol = new(
        @"^(?:NET|NETCOREAPP|NETSTANDARD|NETFRAMEWORK|WINDOWS|ANDROID|IOS|MACCATALYST|MACOS|TVOS|TIZEN|BROWSER)(?:[0-9][0-9_]*(?:_OR_GREATER)?)?$",
        RegexOptions.CultureInvariant);

    // net10.0-windows10.0.19041.0 is net10.0 with symbols for a platform.
    private static readonly Regex PlatformFramework = new(@"^(net[0-9]+\.[0-9]+)-([a-z]+)[0-9.]*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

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
        string? ownFramework = null, startFramework = null;
        if (dotnetSdk && build.TargetFramework is null)
        {
            var own = new SymbolProperties(root, projectFile, build, [], startFramework: "");
            if (ReadProperties(own, out _))
                (ownFramework, startFramework) = own.OnlyFramework;
        }

        var evaluator = new SymbolProperties(root, projectFile, build, imports, startFramework);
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

        var symbols = new HashSet<string>(declared, StringComparer.Ordinal);
        var unknown = new List<UnknownSymbols>();
        if (dotnetSdk && !evaluator.HasGlobalDefineConstants && !disableConfiguration)
        {
            if (effective.Configuration is { } configuration)
            {
                string implicitDefine = configuration.ToUpperInvariant().Replace('-', '_').Replace('.', '_').Replace(' ', '_');
                if (SyntaxFacts.IsValidIdentifier(implicitDefine))
                    symbols.Add(implicitDefine);
            }
            else
            {
                unknown.Add(new(symbol => symbol is "DEBUG" or "RELEASE",
                    "The code depends on the configuration. Select one with --configuration."));
            }
        }

        if (dotnetSdk && !evaluator.HasGlobalDefineConstants && !disableFramework)
        {
            if (disableTracing)
                symbols.Remove("TRACE");

            string? framework = effective.TargetFramework ?? (ownFramework is not null && IsBuildSelectionName(ownFramework) ? ownFramework : null);
            if (AddFrameworkSymbols(symbols, framework) is { } others)
            {
                string name = Path.GetRelativePath(Path.GetFullPath(root), projectFile).Replace('\\', '/');
                unknown.Add(new(others, "The code depends on the target framework, and " + (framework is null
                    ? $"{name} does not say which one is used. Select one with --target-framework."
                    : $"HAIRS does not know all symbols of {framework}.")));
            }
        }

        return new ProjectInputs([.. symbols.Order(StringComparer.Ordinal)], compileFiles, compileProblem,
            evaluator.SelectProjectReferences(), evaluator.ReferenceProblem, effective, evaluator.FileTimes,
            // The SDK turns this property into an attribute. A value that cannot be read may be true.
            DisablesMarshalling: !evaluator.TrySwitch("DisableRuntimeMarshalling", out bool disabled) || disabled, unknown);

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
            properties.OnlyFramework = properties.ReadOnlyFramework();
            return !dotnetSdk || properties.ImportDirectoryFile("Directory.Build.targets");
        }
    }

    // Adds the symbols that the SDK defines for a framework. Returns those that HAIRS cannot tell, or null if it knows all.
    private static Func<string, bool>? AddFrameworkSymbols(HashSet<string> symbols, string? framework)
    {
        Match platform = PlatformFramework.Match(framework ?? "");
        string target = platform.Success ? platform.Groups[1].Value : framework ?? "";
        if (TryReadCoreFramework(target, out Version? version))
        {
            symbols.UnionWith(["NET", "NETCOREAPP",
                FormattableString.Invariant($"NET{version.Major}_{version.Minor}")]);
            AddLegacyCoreCompatibilitySymbols(symbols, version);
            for (int major = 5; major <= version.Major; major++)
                symbols.Add(FormattableString.Invariant($"NET{major}_0_OR_GREATER"));
            symbols.Add(FormattableString.Invariant($"NET{version.Major}_{version.Minor}_OR_GREATER"));
            if (!platform.Success)
                return null;

            // The installed SDK decides which versions of a platform have a symbol.
            string name = platform.Groups[2].Value.ToUpperInvariant();
            symbols.Add(name);
            return symbol => symbol.Length > name.Length && symbol.StartsWith(name, StringComparison.Ordinal) && char.IsAsciiDigit(symbol[name.Length]);
        }

        if (TryReadLegacyCoreFramework(target, out Version? legacyVersion))
        {
            symbols.UnionWith(["NETCOREAPP", FormattableString.Invariant($"NETCOREAPP{legacyVersion.Major}_{legacyVersion.Minor}")]);
            AddLegacyCoreCompatibilitySymbols(symbols, legacyVersion);
            return null;
        }

        if (TryReadStandardFramework(target, out Version? standardVersion))
        {
            symbols.UnionWith(["NETSTANDARD", FormattableString.Invariant($"NETSTANDARD{standardVersion.Major}_{standardVersion.Minor}")]);
            for (int major = 1; major <= standardVersion.Major; major++)
            {
                int lastMinor = major == standardVersion.Major ? standardVersion.Minor : 6;
                for (int minor = 0; minor <= lastMinor; minor++)
                    symbols.Add(FormattableString.Invariant($"NETSTANDARD{major}_{minor}_OR_GREATER"));
            }

            return null;
        }

        return FrameworkSymbol.IsMatch;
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
            bool coreConsumer = TryReadCoreFramework(requested, out Version? consumer) ||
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

        private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        internal string? this[string name] => properties.GetValueOrDefault(name);

        /// <summary>
        /// The framework that a project names if it names only one, and what TargetFramework is when MSBuild starts to
        /// read the project: nothing, or the only entry of TargetFrameworks.
        /// </summary>
        internal (string? Name, string? Start) OnlyFramework { get; set; }

        internal (string? Name, string? Start) ReadOnlyFramework() => this["TargetFramework"] switch
        {
            { Length: > 0 } single => (single, ""),
            "" when SplitAssignments(this["TargetFrameworks"]) is [var only] => (only, only),
            _ => (null, null),
        };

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
