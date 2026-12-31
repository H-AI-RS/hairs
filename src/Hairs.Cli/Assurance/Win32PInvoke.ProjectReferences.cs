// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Hairs.Cli.Assurance;

internal sealed partial class Win32PInvoke
{
    private sealed record LayoutReference(string Path, BuildSelection Build, bool CheckFramework);

    private sealed partial class SymbolProperties
    {
        private readonly List<(XElement Group, XElement Item, string File, int GroupStart)> referenceItemOperations = [];
        private readonly List<(XElement Group, string File)> referenceItemDefinitionGroups = [];
        private string? unsupportedProjectReferences;
        internal string? ReferenceProblem { get; private set; }

        private bool ReferenceFailure(string file, string operation, string? expression)
        {
            ReferenceProblem ??= EvaluationProblem(file, operation, expression);
            return false;
        }
        private readonly Dictionary<string, FileInfo?> referenceTimestampFiles = new(PathComparer);
        internal List<LayoutFileTime> FileTimes { get; } = [];
        private sealed record ReferencePath(string Path, string Identity, string RecursiveDir,
            string DefiningProjectFullPath, LocalWildcard? IncludeWildcard = null, string? EscapedIdentity = null);
        private sealed record MetadataOrigin(string File, string Operation, string Expression);
        private sealed record ReferenceItem(ReferencePath Source, Dictionary<string, string> Metadata,
            Dictionary<string, MetadataOrigin> Origins);

        private static readonly Regex ReferenceMetadataExpression = new(
            @"%\((?:(?<type>[\w-]+)\.)?(?<name>[\w-]+)\)", RegexOptions.CultureInvariant);

        internal IReadOnlyList<LayoutReference>? SelectProjectReferences()
        {
            if (unsupportedProjectReferences is not null)
            {
                ReferenceProblem = unsupportedProjectReferences;
                return null;
            }

            if (EvaluateReferenceItems("ProjectReference", referenceItemOperations.Count, depth: 0) is not { } items)
                return null;

            var selected = new List<LayoutReference>();
            foreach (ReferenceItem item in items)
            {
                if (item.Metadata.TryGetValue("ReferenceOutputAssembly", out string? output))
                {
                    if (!bool.TryParse(UnescapeReferenceSpec(output), out bool include))
                    {
                        InvalidReferenceMetadata(item, "ReferenceOutputAssembly", output);
                        return null;
                    }
                    if (!include)
                        continue;
                }

                if (ReferenceBuild(item, out bool explicitFramework) is not { } target)
                    return null;
                bool checkFramework = !explicitFramework && target.TargetFramework is not null;
                if (!selected.Any(reference => PathComparer.Equals(reference.Path, item.Source.Path) &&
                    reference.Build == target && reference.CheckFramework == checkFramework))
                    selected.Add(new LayoutReference(item.Source.Path, target, checkFramework));
            }

            return selected;
        }

        private bool InvalidReferenceMetadata(ReferenceItem item, string name, string? value) =>
            item.Origins.TryGetValue(name, out MetadataOrigin? origin)
                ? ReferenceFailure(origin.File, origin.Operation, origin.Expression)
                : ReferenceFailure(item.Source.DefiningProjectFullPath, $"ProjectReference metadata {name}", value);

        private readonly Dictionary<(string Type, int Before), IReadOnlyList<ReferenceItem>?> referenceItemCache = [];

        private IReadOnlyList<ReferenceItem>? EvaluateReferenceItems(string type, int before, int depth)
        {
            // These item types can contain implicit SDK items absent from the
            // local XML. An incomplete list could silently omit references.
            if (depth >= 64 || type is "COMPILE" or "CONTENT" or "NONE" or "EMBEDDEDRESOURCE")
                return null;

            var key = (type.ToUpperInvariant(), before);
            if (!referenceItemCache.TryGetValue(key, out IReadOnlyList<ReferenceItem>? result))
            {
                result = Evaluate();
                referenceItemCache.Add(key, result);
            }

            return result;

            IReadOnlyList<ReferenceItem>? Evaluate()
            {
                if (!TryReferenceDefaults(type, out Dictionary<string, string> defaults, out var defaultOrigins))
                    return null;

                var items = new List<ReferenceItem>();
                for (int index = 0; index < before; index++)
                {
                    var (group, item, file, groupStart) = referenceItemOperations[index];
                    if (!item.Name.LocalName.Equals(type, StringComparison.OrdinalIgnoreCase))
                        continue;

                    bool? active = ReferenceCondition(group, file, before: groupStart, depth: depth);
                    if (active is null)
                    {
                        ReferenceFailure(file, $"{type} ItemGroup Condition", group.Attribute("Condition")?.Value);
                        return null;
                    }
                    if (active == false)
                        continue;

                    active = ReferenceCondition(item, file, before: index, depth: depth);
                    if (active is null)
                    {
                        ReferenceFailure(file, $"{type} Condition", item.Attribute("Condition")?.Value);
                        return null;
                    }
                    if (active == true && !ApplyReferenceItem(item, file, items, defaults, defaultOrigins, index, depth))
                        return null;
                }

                return items;
            }
        }

        private bool TryReferenceDefaults(string type, out Dictionary<string, string> defaults,
            out Dictionary<string, MetadataOrigin> origins)
        {
            defaults = new(StringComparer.OrdinalIgnoreCase);
            origins = new(StringComparer.OrdinalIgnoreCase);
            // MSBuild evaluates item definitions after properties and before
            // items, even when an Include precedes the definition in XML.
            foreach (var (group, file) in referenceItemDefinitionGroups)
            {
                var definitions = group.Elements().Where(item => item.Name.LocalName.Equals(type, StringComparison.OrdinalIgnoreCase));
                if (!definitions.Any())
                    continue;

                bool? active = PropertyCondition(group, file);
                if (active is null)
                    return ReferenceFailure(file, $"{type} ItemDefinitionGroup Condition", group.Attribute("Condition")?.Value);
                if (active == false)
                    continue;
                if (group.Attributes().FirstOrDefault(attribute => attribute.Name.LocalName != "Condition") is { } unsupported)
                    return ReferenceFailure(file, $"{type} ItemDefinitionGroup {unsupported.Name.LocalName}", unsupported.Value);

                foreach (XElement definition in definitions)
                {
                    active = ReferenceCondition(definition, file, defaults, path: null, type: type);
                    if (active is null)
                        return ReferenceFailure(file, $"{type} item definition Condition", definition.Attribute("Condition")?.Value);
                    if (active == true && !ApplyReferenceMetadata(definition, file, defaults, origins, path: null))
                        return false;
                }
            }

            return true;
        }

        private bool ApplyReferenceItem(XElement item, string file, List<ReferenceItem> items, Dictionary<string, string> defaults,
            Dictionary<string, MetadataOrigin> defaultOrigins, int before, int depth)
        {
            XAttribute? include = item.Attribute("Include");
            XAttribute? exclude = item.Attribute("Exclude");
            XAttribute? update = item.Attribute("Update");
            XAttribute? remove = item.Attribute("Remove");
            if ((include is not null ? 1 : 0) + (update is not null ? 1 : 0) + (remove is not null ? 1 : 0) != 1 ||
                (exclude is not null && include is null))
                return ReferenceFailure(file, item.Name.LocalName, item.ToString(SaveOptions.DisableFormatting));

            if (remove is not null)
            {
                if (item.Attributes().Any(attribute => attribute.Name.LocalName is not ("Remove" or "Condition")) || item.HasElements ||
                    ReferenceMatcher(remove.Value, file, before, depth) is not { } matches)
                    return ReferenceFailure(file, $"{item.Name.LocalName} Remove", remove.Value);

                items.RemoveAll(reference => matches(reference.Source.Path));
                return true;
            }

            if (update is not null)
            {
                if (ReferenceMatcher(update.Value, file, before, depth) is not { } matches)
                    return ReferenceFailure(file, $"{item.Name.LocalName} Update", update.Value);

                foreach (ReferenceItem reference in items)
                {
                    if (matches(reference.Source.Path) && !ApplyReferenceMetadata(item, file, reference.Metadata, reference.Origins, reference.Source, before, depth))
                        return false;
                }

                return true;
            }

            Func<string, bool>? excluded = exclude is null ? null : ReferenceMatcher(exclude.Value, file, before, depth, allowEmpty: true);
            if (exclude is not null && excluded is null)
                return ReferenceFailure(file, $"{item.Name.LocalName} Exclude", exclude.Value);
            if (ReferenceIncludes(include!.Value, file, before, depth) is not { } included)
                return ReferenceFailure(file, $"{item.Name.LocalName} Include", include.Value);

            foreach (var (path, inherited) in included)
            {
                if (excluded?.Invoke(path.Path) == true)
                    continue;

                var metadata = new Dictionary<string, string>(defaults, defaults.Comparer);
                var origins = new Dictionary<string, MetadataOrigin>(defaultOrigins, defaultOrigins.Comparer);
                if (inherited is not null)
                {
                    foreach (var (name, value) in inherited.Metadata)
                    {
                        metadata[name] = value;
                        if (inherited.Origins.TryGetValue(name, out MetadataOrigin? origin))
                            origins[name] = origin;
                        else
                            origins.Remove(name);
                    }
                }

                if (!ApplyReferenceMetadata(item, file, metadata, origins, path, before, depth))
                    return false;
                items.Add(new ReferenceItem(path, metadata, origins));
            }

            return true;
        }

        private bool ApplyReferenceMetadata(XElement item, string file, Dictionary<string, string> metadata,
            Dictionary<string, MetadataOrigin> origins, ReferencePath? path, int? before = null, int depth = 0)
        {
            foreach (XAttribute attribute in item.Attributes())
            {
                string name = attribute.Name.LocalName;
                if (name == "Condition" || (path is not null && name is "Include" or "Exclude" or "Update"))
                    continue;

                if (!ReadMetadata(name, attribute.Value))
                    return false;
            }

            foreach (XElement element in item.Elements())
            {
                if (element.HasElements || element.Attributes().Any(attribute => attribute.Name.LocalName != "Condition"))
                    return ReferenceFailure(file, Operation(element.Name.LocalName), element.ToString(SaveOptions.DisableFormatting));

                bool? active = ReferenceCondition(element, file, metadata, path, item.Name.LocalName, before, depth);
                if (active is null)
                    return ReferenceFailure(file, Operation(element.Name.LocalName) + " Condition", element.Attribute("Condition")?.Value);
                if (active == true && !ReadMetadata(element.Name.LocalName, element.Value))
                    return false;
            }

            return true;

            string Operation(string name) =>
                $"{item.Name.LocalName} {(item.Attribute("Update") is not null ? "Update" :
                    item.Attribute("Include") is not null ? "Include" : "item definition")} metadata {name}";

            bool ReadMetadata(string name, string text)
            {
                if (IsStructuralReferenceMetadata(name) ||
                    ExpandReferenceValue(text, file, metadata, path, item.Name.LocalName, before, depth) is not { } value)
                    return ReferenceFailure(file, Operation(name), text);

                metadata[name] = value;
                origins[name] = new MetadataOrigin(file, Operation(name), text);
                return true;
            }
        }

        private bool? ReferenceCondition(XElement element, string file, Dictionary<string, string>? metadata = null,
            ReferencePath? path = null, string type = "ProjectReference", int? before = null, int depth = 0)
        {
            return EvaluateCondition(element, (left, right) =>
            {
                string? leftValue = ExpandOperand(left);
                string? rightValue = ExpandOperand(right);
                return leftValue is null || rightValue is null ? null
                    : string.Equals(leftValue, rightValue, StringComparison.OrdinalIgnoreCase);
            }, ExistsOperand,
                boolean: before is null ? null : operand => bool.TryParse(ExpandOperand(operand), out bool value) ? value : null,
                order: before is null ? null : (left, right) =>
                    long.TryParse(ExpandOperand(left), NumberStyles.Integer, CultureInfo.InvariantCulture, out long first) &&
                    long.TryParse(ExpandOperand(right), NumberStyles.Integer, CultureInfo.InvariantCulture, out long second)
                        ? first.CompareTo(second) : null);

            string? ExpandOperand(string operand) =>
                ExpandReferenceValue(operand, file, metadata, path, type, before, depth) is { } value
                    ? UnescapeReferenceSpec(value) : null;

            bool? ExistsOperand(string operand)
            {
                if (ExpandReferenceValue(operand, file, metadata, path, type, before, depth) is not { } value)
                    return null;
                if (!operand.Contains("@(", StringComparison.Ordinal) && !value.Contains(';') && !ReferenceEscape.IsMatch(value))
                    return LocalPathExists(value, file);

                string[] paths = value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                string directory = Path.GetDirectoryName(projectFile)!;
                foreach (string itemPath in paths)
                {
                    bool? exists = ReferenceItemExists(UnescapeReferenceSpec(itemPath), directory);
                    if (exists != true)
                        return exists;
                }

                return paths.Length > 0;
            }
        }

        private string? ExpandReferenceMetadata(string text, string file, Dictionary<string, string> metadata, ReferencePath? path, string itemType, bool forItemSpec = false) =>
            ExpandReferenceValue(text, file, metadata, path, itemType, before: null, depth: 0, forItemSpec);

        private string? ExpandReferenceValue(string text, string file, Dictionary<string, string>? metadata,
            ReferencePath? path, string itemType, int? before, int depth, bool forItemSpec = false)
        {
            if (Expand(text, file, allowMetadata: metadata is not null || before is not null, allowItems: before is not null,
                argumentMetadata: metadata is null ? null : ResolveArgumentMetadata) is not { } expanded)
                return null;

            if (before is int index)
            {
                if (ExpandReferenceItemText(expanded, file, index, depth) is not { } itemText)
                    return null;
                expanded = itemText;
            }

            if (metadata is null)
                return expanded.Contains("%(", StringComparison.Ordinal) ? null : expanded;

            return SubstituteMetadata(expanded, forItemSpec);

            string? ResolveArgumentMetadata(string argument)
            {
                // A transform's metadata belongs to its source items. Leave
                // those expressions intact until the item evaluation pass.
                int start = argument.IndexOf("@(", StringComparison.Ordinal);
                if (start < 0)
                    return SubstituteMetadata(argument, itemSpec: false);

                var resolved = new StringBuilder(argument.Length);
                int position = 0;
                do
                {
                    if (SubstituteMetadata(argument[position..start], itemSpec: false) is not { } prefix)
                        return null;
                    resolved.Append(prefix);

                    position = start;
                    if (!ReadExpansion(argument, ref position, depth: 0))
                        return null;
                    resolved.Append(argument.AsSpan(start, position - start));
                    start = argument.IndexOf("@(", position, StringComparison.Ordinal);
                } while (start >= 0);

                if (SubstituteMetadata(argument[position..], itemSpec: false) is not { } suffix)
                    return null;
                return resolved.Append(suffix).ToString();
            }

            string? SubstituteMetadata(string valueText, bool itemSpec)
            {
                bool supported = true;
                string result = ReferenceMetadataExpression.Replace(valueText, match =>
                {
                    Group type = match.Groups["type"];
                    string name = match.Groups["name"].Value;
                    if ((!type.Success || type.Value.Equals(itemType, StringComparison.OrdinalIgnoreCase)) &&
                        GetReferenceMetadata(name, metadata!, path) is { } value)
                    {
                        if (IsStructuralReferenceMetadata(name))
                            return EscapeReferenceIdentity(value,
                                escapeWildcards: !itemSpec || !name.Equals("Identity", StringComparison.OrdinalIgnoreCase));
                        return value;
                    }

                    supported = false;
                    return "";
                });

                return supported && !result.Contains("%(", StringComparison.Ordinal) ? result : null;
            }
        }

        private string? GetReferenceMetadata(string name, Dictionary<string, string> metadata, ReferencePath? path)
        {
            return name.ToUpperInvariant() switch
            {
                "DEFININGPROJECTFULLPATH" => path?.DefiningProjectFullPath,
                "DEFININGPROJECTDIRECTORY" => path is null ? null : ReferenceDirectory(path.DefiningProjectFullPath),
                "DEFININGPROJECTNAME" => path is null ? null : Path.GetFileNameWithoutExtension(path.DefiningProjectFullPath),
                "DEFININGPROJECTEXTENSION" => path is null ? null : Path.GetExtension(path.DefiningProjectFullPath),
                "IDENTITY" => path?.Identity,
                "RELATIVEDIR" => path is null ? null : ReferenceDirectory(NativeSeparators(path.Identity)),
                "RECURSIVEDIR" => path?.RecursiveDir,
                "FILENAME" => path is null ? null : Path.GetFileNameWithoutExtension(path.Path),
                "EXTENSION" => path is null ? null : Path.GetExtension(path.Path),
                "FULLPATH" => path is null ? null : FullReference(path.Path, fullRoot),
                "ROOTDIR" => path is null ? null : Path.GetPathRoot(FullReference(path.Path, fullRoot)),
                "DIRECTORY" => path is null ? null : ReferenceDirectoryWithoutRoot(FullReference(path.Path, fullRoot)),
                "MODIFIEDTIME" => path is null ? null : ReferenceTime(path.Path, "ModifiedTime", file => file.LastWriteTime),
                "CREATEDTIME" => path is null ? null : ReferenceTime(path.Path, "CreatedTime", file => file.CreationTime),
                "ACCESSEDTIME" => path is null ? null : ReferenceTime(path.Path, "AccessedTime", file => file.LastAccessTime),
                _ => IsStructuralReferenceMetadata(name) ? null : metadata.GetValueOrDefault(name, ""),
            };
        }

        private string ReferenceTime(string path, string metadata, Func<FileInfo, DateTime> select)
        {
            if (!referenceTimestampFiles.TryGetValue(path, out FileInfo? info))
            {
                try
                {
                    var candidate = new FileInfo(DeterministicVerification.LocalSnapshot(fullRoot, path));
                    // Refresh once so all three fields use the same file stat.
                    candidate.Refresh();
                    info = candidate.Exists ? candidate : null;
                }
                catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
                {
                    // MSBuild expands timestamp metadata on a missing item to empty.
                }

                referenceTimestampFiles.Add(path, info);
            }

            if (info is null)
                return "";

            string value = select(info).ToString("yyyy-MM-dd HH:mm:ss.fffffff", CultureInfo.InvariantCulture);
            var used = new LayoutFileTime(path, metadata, value);
            if (!FileTimes.Contains(used))
                FileTimes.Add(used);
            return value;
        }

        // Item-spec metadata and build controls outside the modeled reference
        // graph must not be mistaken for custom user metadata.
        private static bool IsStructuralReferenceMetadata(string name) =>
            name.ToUpperInvariant() is "INCLUDE" or "EXCLUDE" or "UPDATE" or "REMOVE" or "CONDITION" or
                "KEEPMETADATA" or "REMOVEMETADATA" or "KEEPDUPLICATES" or "MATCHONMETADATA" or "MATCHONMETADATAOPTIONS" or
                "IDENTITY" or "FULLPATH" or "ROOTDIR" or "FILENAME" or "EXTENSION" or "RELATIVEDIR" or "DIRECTORY" or
                "RECURSIVEDIR" or "MODIFIEDTIME" or "CREATEDTIME" or "ACCESSEDTIME" or
                "DEFININGPROJECTFULLPATH" or "DEFININGPROJECTDIRECTORY" or "DEFININGPROJECTNAME" or "DEFININGPROJECTEXTENSION" or
                "BUILDREFERENCE" or "OUTPUTITEMTYPE" or "TARGETS" or "SKIPGETTARGETFRAMEWORKPROPERTIES" or "UNDEFINEPROPERTIES";

        private BuildSelection? ReferenceBuild(ReferenceItem item, out bool explicitFramework)
        {
            explicitFramework = false;
            string? configurationOverride = ReadValue("SetConfiguration");
            string? platformOverride = ReadValue("SetPlatform");
            string? frameworkOverride = ReadValue("SetTargetFramework");
            string? additional = ReadValue("AdditionalProperties");
            string? remove = ReadValue("GlobalPropertiesToRemove");
            if (string.IsNullOrWhiteSpace(configurationOverride) && string.IsNullOrWhiteSpace(platformOverride) &&
                string.IsNullOrWhiteSpace(frameworkOverride) && string.IsNullOrWhiteSpace(additional) &&
                string.IsNullOrWhiteSpace(remove))
                return build;

            var globals = ReadGlobals(build.GlobalProperties);
            var removed = SplitAssignments(build.RemovedProperties).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!ApplyOverride(configurationOverride, "CONFIGURATION", "SetConfiguration") ||
                !ApplyOverride(platformOverride, "PLATFORM", "SetPlatform") ||
                !ApplyOverride(frameworkOverride, "TARGETFRAMEWORK", "SetTargetFramework"))
                return null;

            // MSBuild task item metadata takes precedence over its Properties.
            foreach (string assignment in SplitAssignments(additional))
            {
                if (!TryAssign(assignment, out string name, out string value))
                {
                    InvalidReferenceMetadata(item, "AdditionalProperties", additional);
                    return null;
                }
                // Store percent escapes for expansion in the child project.
                globals[name] = value.Replace("%", "%25", StringComparison.Ordinal);
            }

            // MSBuild removes the named properties after applying task and
            // item overrides. A later reference can set a removed name anew.
            removed.ExceptWith(globals.Keys);
            foreach (string entry in SplitAssignments(remove))
            {
                string name = entry.ToUpperInvariant();
                if (!IsGlobalPropertyName(name))
                {
                    InvalidReferenceMetadata(item, "GlobalPropertiesToRemove", remove);
                    return null;
                }
                globals.Remove(name);
                removed.Add(name);
            }

            explicitFramework = globals.ContainsKey("TARGETFRAMEWORK");
            if (!Select("CONFIGURATION", build.Configuration, out string? configuration) ||
                !Select("PLATFORM", build.Platform, out string? platform) ||
                !Select("TARGETFRAMEWORK", build.TargetFramework, out string? framework))
                return null;

            return new BuildSelection(configuration, platform, framework,
                globals.Count == 0 ? null : string.Join(';', globals.OrderBy(entry => entry.Key, StringComparer.Ordinal)
                    .Select(entry => entry.Key + "=" + entry.Value)),
                removed.Count == 0 ? null : string.Join(';', removed.Order(StringComparer.Ordinal)));

            string? ReadValue(string name) =>
                item.Metadata.TryGetValue(name, out string? value) ? UnescapeReferenceSpec(value) : null;

            bool ApplyOverride(string? assignment, string expectedName, string metadataName)
            {
                if (string.IsNullOrWhiteSpace(assignment))
                    return true;

                if (!TryAssign(assignment, out string name, out string value) ||
                    name != expectedName || !IsBuildSelectionName(value))
                    return InvalidReferenceMetadata(item, metadataName, assignment);

                globals[name] = value;
                return true;
            }

            bool Select(string name, string? inherited, out string? selected)
            {
                if (globals.Remove(name, out string? value))
                {
                    selected = value;
                    return IsBuildSelectionName(value) || InvalidReferenceMetadata(item, "AdditionalProperties", additional);
                }

                selected = removed.Contains(name) ? null : inherited;
                return true;
            }
        }

        private static Dictionary<string, string> ReadGlobals(string? properties)
        {
            var globals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string assignment in SplitAssignments(properties))
            {
                int equals = assignment.IndexOf('=');
                globals.Add(assignment[..equals], assignment[(equals + 1)..]);
            }

            return globals;
        }

        private static string[] SplitAssignments(string? value) =>
            value?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];

        private static bool TryAssign(string assignment, out string name, out string value)
        {
            int equals = assignment.IndexOf('=');
            name = equals > 0 ? assignment[..equals].Trim().ToUpperInvariant() : "";
            value = equals > 0 ? assignment[(equals + 1)..].Trim() : "";
            return IsGlobalPropertyName(name) && !value.Contains(';');
        }

        private static bool IsGlobalPropertyName(string name) =>
            name.Length > 0 && (char.IsAsciiLetter(name[0]) || name[0] == '_') &&
                name.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '.' or '-') &&
                !name.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase);

        private static readonly Regex ReferenceItemExpression = new(
            """\A@\(\s*(?<type>[\w-]+)\s*(?<pipeline>(?:->.*?)?)\s*(?:,\s*(?:'(?<separator>[^']*)'|"(?<separator>[^"]*)")\s*)?\)\z""",
            RegexOptions.CultureInvariant);

        private const string ItemFunctionArgument = """(?:'[^']*'|"[^"]*"|[^,'"()]+?)""";
        private static readonly Regex ReferenceItemStage = new(
            """\G\s*->\s*(?:'(?<template>[^']*)'|"(?<template>[^"]*)"|(?<distinct>Distinct(?<withCase>WithCase)?)\s*\(\s*\)|""" +
            """WithMetadataValue\s*\(\s*(?<name>""" + ItemFunctionArgument +
            """)\s*,\s*(?<value>""" + ItemFunctionArgument + """)\s*\)|""" +
            """(?<has>HasMetadata)\s*\(\s*(?<name>""" + ItemFunctionArgument + """)\s*\)|""" +
            """(?<project>Metadata)\s*\(\s*(?<name>""" + ItemFunctionArgument + """)\s*\)|""" +
            """(?<clear>ClearMetadata)\s*\(\s*\)|(?<reverse>Reverse)\s*\(\s*\)|(?<exists>Exists)\s*\(\s*\)|""" +
            """(?<directoryName>DirectoryName)\s*\(\s*\)|(?<ancestors>GetPathsOfAllDirectoriesAbove)\s*\(\s*\)|""" +
            """(?<combine>Combine)\s*\(\s*(?<part>""" + ItemFunctionArgument + """)\s*\)|""" +
            """(?<upper>ToUpperInvariant)\s*\(\s*\)|(?<lower>ToLowerInvariant)\s*\(\s*\)|""" +
            """(?<trim>Trim(?<trimSide>Start|End)?)\s*\(\s*(?<characters>""" + ItemFunctionArgument + """)?\s*\)|(?<replace>Replace)\s*\(\s*(?<old>""" + ItemFunctionArgument +
            """)\s*,\s*(?<new>""" + ItemFunctionArgument + """)\s*\)|""" +
            """(?<comparison>StartsWith|EndsWith|Contains|Equals|CompareTo)\s*\(\s*(?<text>""" + ItemFunctionArgument + """)\s*\)|""" +
            """(?<index>(?<last>Last)?IndexOf)\s*\(\s*(?<text>""" + ItemFunctionArgument + """)(?:\s*,\s*(?<offset>""" +
            ItemFunctionArgument + """)(?:\s*,\s*(?<count>""" + ItemFunctionArgument + """))?)?\s*\)|""" +
            """(?<slice>Substring|Remove)\s*\(\s*(?<offset>""" + ItemFunctionArgument + """)(?:\s*,\s*(?<count>""" +
            ItemFunctionArgument + """))?\s*\)|(?<insert>Insert)\s*\(\s*(?<offset>""" + ItemFunctionArgument +
            """)\s*,\s*(?<text>""" + ItemFunctionArgument + """)\s*\)|""" +
            """(?<pad>(?<left>PadLeft)|PadRight)\s*\(\s*(?<width>""" + ItemFunctionArgument +
            """)(?:\s*,\s*(?<padding>""" + ItemFunctionArgument + """))?\s*\)|""" +
            """(?<literal>SplitLiteral)\s*\(\s*(?<literalArg>""" + ItemFunctionArgument +
            """)(?:\s*,\s*(?<literalArg>""" + ItemFunctionArgument + """))*\s*\)|""" +
            """(?<split>Split)\s*\(\s*(?:(?<characters>""" + ItemFunctionArgument + """)(?:\s*,\s*(?<count>""" +
            ItemFunctionArgument + """)(?:\s*,\s*(?<options>""" + ItemFunctionArgument + """))?)?)?\s*\))""",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        private static readonly Regex ReferenceScalarStage = new(
            """\G\s*->\s*(?:(?<count>Count)\s*\(\s*\)|AnyHaveMetadataValue\s*\(\s*(?<name>""" + ItemFunctionArgument +
            """)\s*,\s*(?<value>""" + ItemFunctionArgument + """)\s*\))\z""",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        private string? ExpandReferenceItemText(string value, string file, int before, int depth)
        {
            int start = value.IndexOf("@(", StringComparison.Ordinal);
            if (start < 0)
                return value;

            var expanded = new StringBuilder(value.Length);
            int position = 0;
            do
            {
                expanded.Append(value.AsSpan(position, start - position));
                position = start;
                if (!ReadExpansion(value, ref position, depth: 0) ||
                    EvaluateReferenceItemText(value[start..position], file, before, depth) is not { } itemText)
                    return null;
                expanded.Append(itemText);
                start = value.IndexOf("@(", position, StringComparison.Ordinal);
            } while (start >= 0);

            expanded.Append(value.AsSpan(position));
            return expanded.ToString();
        }

        private string? EvaluateReferenceItemText(string expression, string file, int before, int depth)
        {
            Match vector = ReferenceItemExpression.Match(expression);
            if (!vector.Success)
                return null;

            string type = vector.Groups["type"].Value;
            string pipeline = vector.Groups["pipeline"].Value;
            int position = 0;
            while (position < pipeline.Length)
            {
                Match scalar = ReferenceScalarStage.Match(pipeline, position);
                if (scalar.Success)
                {
                    if (EvaluateReferenceItems(type.ToUpperInvariant(), before, depth + 1) is not { } sources ||
                        ApplyReferenceItemStages(pipeline[..position], file, type, sources) is not { } items)
                        return null;

                    if (scalar.Groups["count"].Success)
                        return items.Count.ToString(CultureInfo.InvariantCulture);

                    string name = ItemFunctionValue(scalar.Groups["name"].Value);
                    string expected = ItemFunctionValue(scalar.Groups["value"].Value);
                    foreach (var item in items)
                    {
                        if (item.Source is not { } source ||
                            GetReferenceMetadata(name, source.Metadata, source.Source) is not { } value)
                            return null;
                        if (string.Equals(value, expected, StringComparison.OrdinalIgnoreCase))
                            return "true";
                    }
                    return "false";
                }

                Match stage = ReferenceItemStage.Match(pipeline, position);
                if (!stage.Success)
                    return null;
                position += stage.Length;
            }
            if (EvaluateReferenceItems(type.ToUpperInvariant(), before, depth + 1) is not { } sourceItems ||
                ApplyReferenceItemStages(pipeline, file, type, sourceItems, asText: true) is not { } results)
                return null;

            Group separator = vector.Groups["separator"];
            return string.Join(separator.Success ? separator.Value : ";", results.Select(item => item.Path));
        }

        private IReadOnlyList<(ReferencePath Path, ReferenceItem? Source)>? ReferenceIncludes(
            string value, string file, int before, int depth)
        {
            if (ReferenceSpecifications(value, file, before, depth) is not { } specifications)
                return null;

            // Both literal and transformed item specs are relative to the owning project.
            string directory = Path.GetDirectoryName(projectFile)!;
            var included = new List<(ReferencePath, ReferenceItem?)>();
            foreach (var (escaped, source) in specifications)
            {
                string spec = UnescapeReferenceSpec(escaped);
                if (source is not null)
                {
                    string full = FullReference(spec, directory);
                    LocalWildcard? wildcard = source.Source.IncludeWildcard;
                    string recursiveDir = wildcard?.Matches(full) == true
                        ? ReferenceDirectory(Path.GetRelativePath(wildcard.Directory, full)) : "";
                    included.Add((new ReferencePath(RelativeReference(full), spec, recursiveDir, file, wildcard, escaped), source));
                }
                else if (!IsReferenceGlob(escaped))
                {
                    included.Add((new ReferencePath(RelativeReference(FullReference(spec, directory)), spec, "", file, EscapedIdentity: escaped), null));
                }
                else if (ParseLocalWildcard(spec, directory) is { } wildcard &&
                    ExpandLocalWildcard(wildcard) is { } matches)
                {
                    foreach (string match in matches)
                    {
                        // MSBuild preserves the fixed Include prefix in Identity
                        // and uses the directory matched by the remaining glob for RecursiveDir.
                        string suffix = Path.GetRelativePath(wildcard.Directory, match);
                        included.Add((new ReferencePath(RelativeReference(match),
                            wildcard.FixedPrefix + suffix, ReferenceDirectory(suffix), file, wildcard,
                            EscapeReferenceIdentity(wildcard.FixedPrefix + suffix)), null));
                    }
                }
                else
                {
                    return null;
                }
            }

            return included;
        }

        private Func<string, bool>? ReferenceMatcher(string value, string file, int before, int depth,
            bool allowEmpty = false)
        {
            if (ReferenceSpecifications(value, file, before, depth, allowEmpty) is not { } specifications)
                return null;

            string directory = Path.GetDirectoryName(projectFile)!;
            var literals = new HashSet<string>(PathComparer);
            var wildcards = new List<LocalWildcard>();
            foreach (var (escaped, _) in specifications)
            {
                string path = UnescapeReferenceSpec(escaped);
                if (!IsReferenceGlob(escaped))
                    literals.Add(RelativeReference(FullReference(path, directory)));
                else if (ParseLocalWildcard(path, directory) is { } wildcard)
                    wildcards.Add(wildcard);
                else
                    return null;
            }

            return item => literals.Contains(item) || wildcards.Any(wildcard => wildcard.Matches(FullReference(item, fullRoot)));
        }

        private static IReadOnlyList<string>? SplitReferenceSpecifications(string value)
        {
            var specifications = new List<string>();
            int start = 0;
            int position = 0;
            while (position < value.Length)
            {
                if (value.AsSpan(position).StartsWith("@(", StringComparison.Ordinal))
                {
                    if (!ReadExpansion(value, ref position, depth: 0))
                        return null;
                    continue;
                }

                if (value[position] == ';')
                {
                    AddSpecification(position);
                    start = position + 1;
                }
                position++;
            }

            AddSpecification(position);
            return specifications;

            void AddSpecification(int end)
            {
                string spec = value[start..end].Trim();
                if (spec.Length > 0)
                    specifications.Add(spec);
            }
        }

        private IReadOnlyList<(string Path, ReferenceItem? Source)>? ReferenceSpecifications(
            string value, string file, int before, int depth, bool allowEmpty = false)
        {
            if (Expand(value, file, allowMetadata: true, allowItems: true) is not { } expanded)
                return null;

            if (SplitReferenceSpecifications(expanded) is not { } specifications ||
                (!allowEmpty && specifications.Count == 0))
                return null;

            var paths = new List<(string, ReferenceItem?)>();
            foreach (string spec in specifications)
            {
                if (!spec.Contains("@(", StringComparison.Ordinal))
                {
                    if (spec.Contains("%(", StringComparison.Ordinal))
                        return null;
                    paths.Add((spec, null));
                    continue;
                }

                Match expression = ReferenceItemExpression.Match(spec);
                if (!expression.Success)
                    return null;

                string type = expression.Groups["type"].Value;
                if (EvaluateReferenceItems(type.ToUpperInvariant(), before, depth + 1) is not { } sources)
                    return null;

                Group separator = expression.Groups["separator"];
                if (ApplyReferenceItemStages(expression.Groups["pipeline"].Value, file, type, sources, asText: separator.Success)
                    is not { } transformed)
                    return null;
                if (separator.Success)
                {
                    // An explicit separator creates one item spec and drops
                    // source metadata, even when the separator is a semicolon.
                    string joined = string.Join(separator.Value, transformed.Select(item => item.Path));
                    if (joined.Length > 0)
                        AddVectorEntry(joined, null);
                }
                else
                {
                    foreach (var (path, source) in transformed)
                    {
                        if (path.Length > 0)
                            AddVectorEntry(path, source);
                    }
                }
            }

            return paths;

            void AddVectorEntry(string path, ReferenceItem? source)
            {
                // Vector specs with no metadata still must not expand as globs.
                paths.Add((path, source ?? new ReferenceItem(
                    new ReferencePath(RelativeReference(FullReference(UnescapeReferenceSpec(path), Path.GetDirectoryName(projectFile)!)), path, "", file), [], [])));
            }
        }

        private IReadOnlyList<(string Path, ReferenceItem? Source)>? ApplyReferenceItemStages(
            string pipeline, string file, string type, IReadOnlyList<ReferenceItem> sources, bool asText = false)
        {
            var items = sources.Select(source => (Path: source.Source.EscapedIdentity ?? EscapeReferenceIdentity(source.Source.Identity), Source: (ReferenceItem?)source)).ToList();
            string directory = Path.GetDirectoryName(projectFile)!;
            int position = 0;
            while (position < pipeline.Length)
            {
                Match stage = ReferenceItemStage.Match(pipeline, position);
                if (!stage.Success)
                    return null;
                position += stage.Length;

                Group template = stage.Groups["template"];
                if (template.Success)
                {
                    var transformed = new List<(string, ReferenceItem?)>();
                    foreach (var (identity, source) in items)
                    {
                        if (source is null)
                            return null;

                        ReferencePath current = source.Source;
                        string decoded = UnescapeReferenceSpec(identity);
                        if (decoded != current.Identity)
                            current = current with { Identity = decoded, Path = RelativeReference(FullReference(decoded, directory)) };

                        if (ExpandReferenceMetadata(template.Value, file, source.Metadata, current, type, forItemSpec: true) is not { } path)
                            return null;
                        if (asText || path.Length > 0)
                            transformed.Add((path, source));
                    }

                    items = transformed;
                    continue;
                }

                if (stage.Groups["distinct"].Success)
                {
                    StringComparer comparer = stage.Groups["withCase"].Success ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
                    items = [.. items.DistinctBy(item => UnescapeReferenceSpec(item.Path), comparer)];
                    continue;
                }

                if (stage.Groups["ancestors"].Success)
                {
                    // MSBuild returns a sorted set of absolute parent paths,
                    // including the filesystem root, without probing the disk.
                    var ancestors = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var item in items)
                    {
                        if (item.Source is null)
                            return null;

                        string? parent = Path.GetDirectoryName(FullReference(UnescapeReferenceSpec(item.Path), directory));
                        while (parent is not null && ancestors.Add(parent))
                            parent = Path.GetDirectoryName(parent);
                    }

                    items = [.. ancestors.Select(path => (EscapeReferenceIdentity(path), (ReferenceItem?)null))];
                    continue;
                }

                if (stage.Groups["directoryName"].Success)
                {
                    var directories = new List<(string, ReferenceItem?)>();
                    foreach (var item in items)
                    {
                        if (item.Source is null)
                            return null;

                        string absolute = Path.Combine(directory, NativeSeparators(UnescapeReferenceSpec(item.Path)));
                        if (Path.GetDirectoryName(absolute) is { Length: > 0 } parent)
                            directories.Add((EscapeReferenceIdentity(parent), item.Source));
                    }

                    items = directories;
                    continue;
                }

                if (stage.Groups["combine"].Success)
                {
                    string part = ItemFunctionValue(stage.Groups["part"].Value);
                    // MSBuild combines the decoded spec with the literal argument,
                    // then escapes the resulting path and drops source metadata.
                    items = [.. items.Select(item => (
                        EscapeReferenceIdentity(Path.Combine(UnescapeReferenceSpec(item.Path), part)), (ReferenceItem?)null))];
                    continue;
                }

                if (stage.Groups["upper"].Success)
                {
                    items = [.. items.Select(item =>
                        (EscapeMSBuild(UnescapeReferenceSpec(item.Path).ToUpperInvariant()), item.Source))];
                    continue;
                }

                if (stage.Groups["lower"].Success)
                {
                    items = [.. items.Select(item =>
                        (EscapeMSBuild(UnescapeReferenceSpec(item.Path).ToLowerInvariant()), item.Source))];
                    continue;
                }

                if (stage.Groups["trim"].Success)
                {
                    Group characters = stage.Groups["characters"];
                    char[]? trimChars = characters.Success
                        ? UnescapeReferenceSpec(ItemFunctionValue(characters.Value)).ToCharArray() : null;
                    string side = stage.Groups["trimSide"].Value.ToUpperInvariant();
                    items = [.. items.Select(item =>
                    {
                        string text = UnescapeReferenceSpec(item.Path);
                        string trimmed = side switch
                        {
                            "START" => text.TrimStart(trimChars),
                            "END" => text.TrimEnd(trimChars),
                            _ => text.Trim(trimChars),
                        };
                        return (EscapeMSBuild(trimmed), item.Source);
                    })];
                    continue;
                }

                if (stage.Groups["replace"].Success)
                {
                    string oldValue = UnescapeReferenceSpec(ItemFunctionValue(stage.Groups["old"].Value));
                    string newValue = UnescapeReferenceSpec(ItemFunctionValue(stage.Groups["new"].Value));
                    if (oldValue.Length == 0)
                        return null;

                    items = [.. items.Select(item =>
                        (EscapeMSBuild(UnescapeReferenceSpec(item.Path).Replace(oldValue, newValue, StringComparison.Ordinal)),
                            item.Source))];
                    continue;
                }

                if (stage.Groups["comparison"].Success)
                {
                    string operand = UnescapeReferenceSpec(ItemFunctionValue(stage.Groups["text"].Value));
                    string operation = stage.Groups["comparison"].Value.ToUpperInvariant();
                    items = [.. items.Select(item =>
                    {
                        string text = UnescapeReferenceSpec(item.Path);
                        string result = operation switch
                        {
                            "STARTSWITH" => text.StartsWith(operand, StringComparison.CurrentCulture).ToString(),
                            "ENDSWITH" => text.EndsWith(operand, StringComparison.CurrentCulture).ToString(),
                            "EQUALS" => string.Equals(text, operand, StringComparison.Ordinal).ToString(),
                            "COMPARETO" => text.CompareTo(operand).ToString(CultureInfo.InvariantCulture),
                            _ => text.Contains(operand, StringComparison.Ordinal).ToString(),
                        };
                        return (result, item.Source);
                    })];
                    continue;
                }

                if (stage.Groups["index"].Success)
                {
                    string search = UnescapeReferenceSpec(ItemFunctionValue(stage.Groups["text"].Value));
                    Group offsetArgument = stage.Groups["offset"];
                    Group countArgument = stage.Groups["count"];
                    int offset = 0;
                    int count = 0;
                    if ((offsetArgument.Success && !TryReadIndex(offsetArgument.Value, out offset)) ||
                        (countArgument.Success && !TryReadIndex(countArgument.Value, out count)))
                        return null;

                    bool last = stage.Groups["last"].Success;
                    var indexed = new List<(string, ReferenceItem?)>();
                    foreach (var item in items)
                    {
                        string text = UnescapeReferenceSpec(item.Path);
                        int index = (last, offsetArgument.Success, countArgument.Success) switch
                        {
                            (true, _, true) => text.LastIndexOf(search, offset, count, StringComparison.CurrentCulture),
                            (true, true, _) => text.LastIndexOf(search, offset, StringComparison.CurrentCulture),
                            (true, _, _) => text.LastIndexOf(search, StringComparison.CurrentCulture),
                            (false, _, true) => text.IndexOf(search, offset, count, StringComparison.CurrentCulture),
                            _ => text.IndexOf(search, offset, StringComparison.CurrentCulture),
                        };
                        indexed.Add((index.ToString(CultureInfo.InvariantCulture), item.Source));
                    }

                    items = indexed;
                    continue;
                }

                if (stage.Groups["slice"].Success)
                {
                    Group lengthArgument = stage.Groups["count"];
                    int length = 0;
                    if (!TryReadIndex(stage.Groups["offset"].Value, out int start) ||
                        (lengthArgument.Success && !TryReadIndex(lengthArgument.Value, out length)))
                        return null;

                    bool remove = stage.Groups["slice"].Value.Equals("Remove", StringComparison.OrdinalIgnoreCase);
                    items = [.. items.Select(item =>
                    {
                        string text = UnescapeReferenceSpec(item.Path);
                        string slice = (remove, lengthArgument.Success) switch
                        {
                            (true, true) => text.Remove(start, length),
                            (true, false) => text.Remove(start),
                            (false, true) => text.Substring(start, length),
                            _ => text.Substring(start),
                        };
                        return (EscapeMSBuild(slice), item.Source);
                    })];
                    continue;
                }

                if (stage.Groups["insert"].Success)
                {
                    if (!TryReadIndex(stage.Groups["offset"].Value, out int start))
                        return null;

                    string insertion = UnescapeReferenceSpec(ItemFunctionValue(stage.Groups["text"].Value));
                    items = [.. items.Select(item =>
                        (EscapeMSBuild(UnescapeReferenceSpec(item.Path).Insert(start, insertion)), item.Source))];
                    continue;
                }

                if (stage.Groups["pad"].Success)
                {
                    if (!TryReadIndex(stage.Groups["width"].Value, out int width))
                        return null;

                    Group padding = stage.Groups["padding"];
                    string character = padding.Success ? UnescapeReferenceSpec(ItemFunctionValue(padding.Value)) : " ";
                    if (character.Length != 1)
                        return null;

                    bool left = stage.Groups["left"].Success;
                    items = [.. items.Select(item =>
                    {
                        string text = UnescapeReferenceSpec(item.Path);
                        string padded = left ? text.PadLeft(width, character[0]) : text.PadRight(width, character[0]);
                        return (EscapeMSBuild(padded), item.Source);
                    })];
                    continue;
                }

                if (stage.Groups["literal"].Success)
                {
                    var arguments = stage.Groups["literalArg"].Captures
                        .Select(capture => UnescapeReferenceSpec(ItemFunctionValue(capture.Value))).ToList();
                    if (!TryReadLiteralSplitArguments(arguments, out string[] delimiters, out int limit, out StringSplitOptions options, out StringComparison comparison, out CultureInfo? culture))
                        return null;

                    items = [.. items.Select(item =>
                        (EscapeMSBuild(string.Join(';', SplitLiteral(UnescapeReferenceSpec(item.Path), delimiters, limit, options, comparison, culture))),
                            item.Source))];
                    continue;
                }

                if (stage.Groups["split"].Success)
                {
                    var arguments = new List<string>(3);
                    foreach (string groupName in new[] { "characters", "count", "options" })
                    {
                        Group argument = stage.Groups[groupName];
                        if (argument.Success)
                            arguments.Add(UnescapeReferenceSpec(ItemFunctionValue(argument.Value)));
                    }

                    if (!TryReadSplitArguments(arguments, out char[]? separators, out int limit, out StringSplitOptions options))
                        return null;

                    // MSBuild serializes the string array into one escaped
                    // item spec for each input item.
                    items = [.. items.Select(item =>
                        (EscapeMSBuild(string.Join(';', UnescapeReferenceSpec(item.Path).Split(separators, limit, options))),
                            item.Source))];
                    continue;
                }

                if (stage.Groups["reverse"].Success)
                {
                    items.Reverse();
                    continue;
                }

                if (stage.Groups["exists"].Success)
                {
                    var existing = new List<(string, ReferenceItem?)>();
                    foreach (var item in items)
                    {
                        // Item specs are relative to the owning project,
                        // including when the expression occurs in an import.
                        if (item.Source is null || ReferenceItemExists(UnescapeReferenceSpec(item.Path), directory) is not bool exists)
                            return null;
                        if (exists)
                            existing.Add(item);
                    }

                    items = existing;
                    continue;
                }

                if (stage.Groups["clear"].Success)
                {
                    items = [.. items.Select(item => (item.Path, (ReferenceItem?)null))];
                    continue;
                }

                bool project = stage.Groups["project"].Success;
                string name = ItemFunctionValue(stage.Groups["name"].Value);
                string? expected = stage.Groups["has"].Success ? null : ItemFunctionValue(stage.Groups["value"].Value);
                // MSBuild filters on the source item's metadata even after a transform.
                var filtered = new List<(string, ReferenceItem?)>();
                foreach (var item in items)
                {
                    if (item.Source is not { } source)
                    {
                        if (project)
                            continue;
                        return null;
                    }

                    if (GetReferenceMetadata(name, source.Metadata, source.Source) is not { } actual)
                        return null;
                    if (project)
                    {
                        if (IsStructuralReferenceMetadata(name))
                            actual = EscapeReferenceIdentity(actual, escapeWildcards: !name.Equals("Identity", StringComparison.OrdinalIgnoreCase));
                        foreach (string path in actual.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                            filtered.Add((path, source));
                    }
                    else if (expected is null ? actual.Length > 0 : string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                    {
                        filtered.Add(item);
                    }
                }

                items = filtered;
            }

            return items;
        }

        private bool? ReferenceItemExists(string identity, string directory)
        {
            string full = FullReference(identity, directory);
            try
            {
                string trimmed = Path.TrimEndingDirectorySeparator(full);
                if (PathComparer.Equals(trimmed, Path.TrimEndingDirectorySeparator(fullRoot)))
                    return Directory.Exists(fullRoot);

                if (LocalImportPath(trimmed) is null)
                    return null;
                return full.Length == trimmed.Length || Directory.Exists(trimmed);
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                return false;
            }
        }

        private static bool TryReadIndex(string argument, out int index) =>
            int.TryParse(UnescapeReferenceSpec(ItemFunctionValue(argument)), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out index) && index >= 0;

        // MSBuild passes argument text through to the item function. In particular,
        // metadata filters compare escaped values and do not unescape metadata names.
        private static string ItemFunctionValue(string argument)
        {
            string value = argument.Trim();
            return value.Length >= 2 && value[0] is '\'' or '"' ? value[1..^1] : value;
        }

        private static readonly Regex ReferenceEscape = new(@"%[0-9a-f]{2}",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static string UnescapeReferenceSpec(string value) =>
            ReferenceEscape.Replace(value, escape => ((char)byte.Parse(escape.Value.AsSpan(1), NumberStyles.HexNumber,
                CultureInfo.InvariantCulture)).ToString());

        private static bool IsReferenceGlob(string escaped) =>
            escaped.IndexOfAny(['*', '?']) >= 0 &&
            !escaped.Contains("%2a", StringComparison.OrdinalIgnoreCase) &&
            !escaped.Contains("%3f", StringComparison.OrdinalIgnoreCase);

        private static string EscapeReferenceIdentity(string value, bool escapeWildcards = true)
        {
            string escaped = value.Replace("%", "%25", StringComparison.Ordinal).Replace(";", "%3b", StringComparison.Ordinal);
            return escapeWildcards ? escaped.Replace("*", "%2a", StringComparison.Ordinal).Replace("?", "%3f", StringComparison.Ordinal)
                : escaped;
        }

        private static string ReferenceDirectory(string identity) =>
            identity[..(identity.LastIndexOf(Path.DirectorySeparatorChar) + 1)];

        private static string ReferenceDirectoryWithoutRoot(string fullPath) =>
            ReferenceDirectory(fullPath)[Path.GetPathRoot(fullPath)!.Length..];

        private static string FullReference(string path, string directory) =>
            Path.GetFullPath(Path.Combine(directory, NativeSeparators(path)));

        private string RelativeReference(string path) => Path.GetRelativePath(fullRoot, path).Replace('\\', '/');
    }
}
