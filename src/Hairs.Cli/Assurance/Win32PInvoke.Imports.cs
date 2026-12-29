// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;

namespace Hairs.Cli.Assurance;

internal sealed partial class Win32PInvoke
{
    private sealed partial class SymbolProperties
    {
        private bool ReadImportTargets(string value, string file)
        {
            string? expanded = Expand(value, file);
            if (string.IsNullOrWhiteSpace(expanded) || expanded.Contains('%'))
                return false;

            string[] targets = expanded.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (string target in targets)
            {
                if (target.IndexOfAny(['*', '?']) < 0)
                {
                    if (!ReadImport(ResolveImportPath(target, file)))
                        return false;
                }
                else if (ParseLocalWildcard(target, Path.GetDirectoryName(file)!) is not { } wildcard ||
                    ExpandLocalWildcard(wildcard) is not { } matches || !matches.All(ReadImport))
                {
                    return false;
                }
            }

            return targets.Length > 0;
        }

        private static string ResolveImportPath(string path, string file) =>
            Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, NativeSeparators(path)));

        private sealed record LocalWildcard(string Directory, string[] Segments, string FixedPrefix)
        {
            // Remove matches items already in the list, even when the file
            // named by an earlier literal Include does not exist on disk.
            internal bool Matches(string path)
            {
                string relative = Path.GetRelativePath(Directory, path);
                if (relative is "." or ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                    Path.IsPathRooted(relative))
                    return false;

                string[] parts = relative.Replace('\\', '/').Split('/');
                var matched = new bool[parts.Length + 1];
                matched[0] = true;
                foreach (string segment in Segments)
                {
                    if (segment == "**")
                    {
                        for (int i = 1; i < matched.Length; i++)
                            matched[i] |= matched[i - 1];
                    }
                    else
                    {
                        for (int i = parts.Length; i > 0; i--)
                            matched[i] = matched[i - 1] && MatchesWildcardSegment(segment, parts[i - 1]);
                        matched[0] = false;
                    }
                }

                return matched[^1];
            }
        }

        private LocalWildcard? ParseLocalWildcard(string target, string baseDirectory)
        {
            string pattern = target.Replace('\\', '/');
            int wildcard = pattern.IndexOfAny(['*', '?']);
            int prefixEnd = pattern.LastIndexOf('/', wildcard) + 1;
            string prefix = NativeSeparators(pattern[..prefixEnd]);
            string directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(baseDirectory, prefix)));
            string relative = Path.GetRelativePath(fullRoot, directory).Replace('\\', '/');
            if (relative == ".." || relative.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relative) ||
                relative.Split('/').Any(segment => segment.Equals(".git", StringComparison.OrdinalIgnoreCase)))
                return null;

            string[] segments = pattern[prefixEnd..].Split('/');
            return segments.Any(segment => segment is "" or "." or ".." || (segment != "**" && segment.Contains("**")))
                ? null : new LocalWildcard(directory, segments, prefix);
        }

        private IReadOnlyList<string>? ExpandLocalWildcard(LocalWildcard wildcard)
        {
            string directory = wildcard.Directory;
            string[] segments = wildcard.Segments;
            try
            {
                if (!PathComparer.Equals(directory, fullRoot) && LocalImportPath(directory) is null)
                    return null;
                if (!Directory.Exists(directory))
                    return [];
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                return [];
            }

            var matches = new HashSet<string>(PathComparer);
            var visitedDirectories = new Dictionary<string, HashSet<int>>(PathComparer);
            var pending = new Stack<(string Directory, int Segment)>();
            pending.Push((directory, 0));
            while (pending.TryPop(out var entry))
            {
                if (!visitedDirectories.TryGetValue(entry.Directory, out HashSet<int>? visitedSegments))
                {
                    visitedSegments = [];
                    visitedDirectories.Add(entry.Directory, visitedSegments);
                }

                if (!visitedSegments.Add(entry.Segment))
                    continue;

                string segment = segments[entry.Segment];
                bool last = entry.Segment == segments.Length - 1;
                bool recursive = segment == "**";
                if (recursive && !last)
                    pending.Push((entry.Directory, entry.Segment + 1));

                foreach (string path in Directory.EnumerateFileSystemEntries(entry.Directory))
                {
                    string name = Path.GetFileName(path);
                    if (name.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
                        !MatchesWildcardSegment(segment, name))
                        continue;

                    FileAttributes attributes = File.GetAttributes(path);
                    bool isDirectory = attributes.HasFlag(FileAttributes.Directory);
                    if (isDirectory ? last && !recursive : !last)
                        continue;

                    // Fail closed on a matching link rather than enumerating
                    // its target or silently omitting a potential import.
                    if (attributes.HasFlag(FileAttributes.ReparsePoint))
                        return null;
                    if (isDirectory)
                        pending.Push((path, recursive ? entry.Segment : entry.Segment + 1));
                    else
                        matches.Add(path);
                }
            }

            return [.. matches.Order(StringComparer.OrdinalIgnoreCase).ThenBy(path => path, StringComparer.Ordinal)];
        }

        private static bool MatchesWildcardSegment(string segment, string name) =>
            FileSystemName.MatchesSimpleExpression(segment is "**" or "*.*" ? "*" : segment, name, ignoreCase: true);
    }
}
