// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Hairs.Assurance;

namespace Hairs.Cli.Assurance;

internal sealed partial class Win32PInvoke
{
    private sealed partial class SymbolProperties
    {
        private readonly List<(XElement Group, string File)> compileItemGroups = [];
        private string? unsupportedCompileItems;
        internal int CompileItemGroupCount => compileItemGroups.Count;

        internal IReadOnlySet<string>? SelectCompileFiles(IEnumerable<string> candidates, bool dotnetSdk, int implicitStart,
            out string? problem)
        {
            problem = unsupportedCompileItems ??
                $"The supported Compile items in '{Path.GetRelativePath(fullRoot, projectFile)}' could not be evaluated.";
            if (unsupportedCompileItems is not null ||
                !TrySwitch("EnableDefaultItems", out bool defaultItems, defaultValue: true) ||
                !TrySwitch("EnableDefaultCompileItems", out bool defaultCompile, defaultValue: true))
                return null;

            string? operationProblem = null;
            var covered = candidates.ToHashSet(PathComparer);
            var selected = new Dictionary<string, int>(PathComparer);
            // Preserve the captured source set for legacy projects without
            // explicit Compile items. SDK defaults apply at their import position.
            if (defaultItems && defaultCompile && (dotnetSdk || compileItemGroups.Count == 0))
            {
                if (!ApplyGroups(compileItemGroups.Take(implicitStart)))
                {
                    problem = operationProblem;
                    return null;
                }

                if (MatchPatterns(this["DefaultItemExcludes"], covered) is not { } exclusions ||
                    MatchPatterns(this["DefaultExcludesInProjectFolder"], covered) is not { } localExclusions ||
                    MatchPatterns(this["DefaultItemExcludesInProjectFolder"], covered) is not { } projectExclusions)
                    return null;
                if (dotnetSdk && !TrySdkCompileExclusions(covered, exclusions))
                {
                    problem = EvaluationProblem(projectFile, "SDK default Compile exclusions",
                        "BaseOutputPath, BaseIntermediateOutputPath or hidden directories");
                    return null;
                }
                localExclusions.UnionWith(projectExclusions);

                string projectDirectory = Path.GetDirectoryName(Path.GetFullPath(projectFile))!;
                foreach (string file in covered)
                {
                    if (dotnetSdk && !IsBelow(projectDirectory, Path.Combine(fullRoot, file)))
                        continue;
                    if (!exclusions.Contains(file) && !localExclusions.Contains(file))
                        Add(file);
                }
            }
            else
            {
                implicitStart = 0;
            }

            if (!ApplyGroups(compileItemGroups.Skip(implicitStart)))
            {
                problem = operationProblem;
                return null;
            }
            if (selected.FirstOrDefault(entry => entry.Value > 1).Key is { } duplicate)
            {
                problem = EvaluationProblem(projectFile, "Duplicate Compile item", duplicate);
                return null;
            }

            problem = null;
            return selected.Keys.ToHashSet(PathComparer);

            void Add(string file) => selected[file] = selected.GetValueOrDefault(file) + 1;

            bool Fail(string file, string operation, string? expression)
            {
                operationProblem = EvaluationProblem(file, operation, expression);
                return false;
            }

            bool ApplyGroups(IEnumerable<(XElement Group, string File)> groups)
            {
                foreach (var (group, file) in groups)
                {
                    bool? active = PropertyCondition(group, file);
                    if (active is null)
                        return Fail(file, "Compile ItemGroup Condition", group.Attribute("Condition")?.Value);
                    if (active == false)
                        continue;

                    foreach (XElement item in group.Elements().Where(item => item.Name.LocalName == "Compile"))
                    {
                        active = PropertyCondition(item, file);
                        if (active is null)
                            return Fail(file, "Compile Condition", item.Attribute("Condition")?.Value);
                        if (active == false)
                            continue;

                        XAttribute? include = item.Attribute("Include");
                        XAttribute? remove = item.Attribute("Remove");
                        // This only changes metadata, such as the file that another one belongs to. The compiler does not see it.
                        if (item.Attribute("Update") is not null && include is null && remove is null)
                            continue;
                        if ((include is null) == (remove is null) || item.Attributes().Any(attribute => attribute.Name.LocalName is
                            "Update" or "KeepDuplicates" or "KeepMetadata" or "RemoveMetadata" or "MatchOnMetadata" or "MatchOnMetadataOptions"))
                            return Fail(file, "Compile", item.ToString(SaveOptions.DisableFormatting));

                        if (include is not null)
                        {
                            if (MatchPatterns(Expand(include.Value, file), covered, keepLiterals: true) is not { } included)
                                return Fail(file, "Compile Include", include.Value);
                            string exclude = item.Attribute("Exclude")?.Value ?? "";
                            if (MatchPatterns(Expand(exclude, file), included) is not { } excluded)
                                return Fail(file, "Compile Exclude", exclude);
                            included.ExceptWith(excluded);
                            if (!included.IsSubsetOf(covered))
                                return Fail(file, "Compile Include (uncaptured source)", include.Value);
                            foreach (string source in included)
                                Add(source);
                        }
                        else
                        {
                            if (item.Attribute("Exclude") is { } exclude)
                                return Fail(file, "Compile Remove with Exclude", exclude.Value);
                            if (MatchPatterns(Expand(remove!.Value, file), selected.Keys) is not { } removed)
                                return Fail(file, "Compile Remove", remove.Value);
                            foreach (string source in removed)
                                selected.Remove(source);
                        }
                    }
                }

                return true;
            }
        }

        private bool TrySdkCompileExclusions(HashSet<string> candidates, HashSet<string> exclusions)
        {
            string projectDirectory = Path.GetDirectoryName(projectFile)!;
            foreach (var (name, fallback) in new[] { ("BaseOutputPath", "bin"), ("BaseIntermediateOutputPath", "obj") })
            {
                string? directory = properties.ContainsKey(name) ? this[name] : fallback;
                if (directory is null || directory.IndexOfAny(['*', '?', ';', '%']) >= 0)
                    return false;
                string output = Path.GetFullPath(Path.Combine(projectDirectory,
                    NativeSeparators(directory.Length == 0 ? fallback : directory)));
                exclusions.UnionWith(candidates.Where(file => IsBelow(output, Path.Combine(fullRoot, file))));
            }

            if (MatchPatterns("**/.*/**", candidates) is not { } hidden)
                return false;
            exclusions.UnionWith(hidden);
            return true;
        }

        // Match against the recorded source set, without walking directories or
        // opening files that the assurance corpus did not capture.
        private HashSet<string>? MatchPatterns(string? value, IEnumerable<string> candidates, bool keepLiterals = false)
        {
            if (value is null || value.Contains('%'))
                return null;

            var matches = new HashSet<string>(PathComparer);
            foreach (string specification in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string pattern = specification.Replace('\\', '/');
                int wildcard = pattern.IndexOfAny(['*', '?']);
                int prefixEnd = wildcard < 0 ? pattern.Length : pattern.LastIndexOf('/', wildcard) + 1;
                string prefix = pattern[..prefixEnd];
                string full = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(projectFile)!, prefix));
                string relative = Path.GetRelativePath(fullRoot, full).Replace('\\', '/').TrimEnd('/');
                if (relative == ".." || relative.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relative))
                    return null;

                if (wildcard < 0)
                {
                    // Keep the captured spelling of a matching source.
                    string? captured = candidates.FirstOrDefault(file => PathComparer.Equals(file, relative));
                    if (captured is not null)
                        matches.Add(captured);
                    else if (keepLiterals)
                        matches.Add(relative);
                    continue;
                }

                string globPattern = "_/" + (relative == "." ? "" : relative + "/") + pattern[prefixEnd..];
                if (!AssuranceGlob.TryParse(GlobCase(globPattern), out AssuranceGlob? glob, out _))
                    return null;

                matches.UnionWith(candidates.Where(file => glob!.IsMatch(GlobCase("_/" + file))));
            }

            return matches;
        }

        private static bool IsBelow(string directory, string path)
        {
            string relative = Path.GetRelativePath(directory, path);
            return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
                !Path.IsPathRooted(relative);
        }

        private static string GlobCase(string value) => OperatingSystem.IsWindows() ? value.ToUpperInvariant() : value;
    }
}
