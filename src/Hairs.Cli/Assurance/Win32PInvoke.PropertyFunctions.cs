// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Hairs.Cli.Assurance;

internal sealed partial class Win32PInvoke
{
    private static bool IsExpansion(string text, int position) =>
        text.AsSpan(position).StartsWith("$(", StringComparison.Ordinal);

    private static void SkipWhitespace(string text, ref int position)
    {
        while (position < text.Length && char.IsWhiteSpace(text[position]))
            position++;
    }

    private static bool ReadQuoted(string text, ref int position, int depth, bool allowItems = false)
    {
        char quote = text[position++];
        while (position < text.Length)
        {
            if (text[position] == quote)
            {
                position++;
                return true;
            }

            if (IsExpansion(text, position) || (allowItems && text.AsSpan(position).StartsWith("@(", StringComparison.Ordinal)))
            {
                if (!ReadExpansion(text, ref position, depth + 1))
                    return false;
            }
            else
            {
                position++;
            }
        }

        return false;
    }

    private static bool ReadExpansion(string text, ref int position, int depth)
    {
        position++; // Skip the expansion prefix.
        return ReadParenthesized(text, ref position, depth);
    }

    private static bool ReadParenthesized(string text, ref int position, int depth)
    {
        if (depth >= 64)
            return false;

        position++;
        int parentheses = 1;
        while (position < text.Length)
        {
            // Consume nested property calls as their own expressions so
            // their parentheses and quoted item transforms stay scoped.
            if (IsExpansion(text, position))
            {
                if (!ReadExpansion(text, ref position, depth + 1))
                    return false;
                continue;
            }

            char current = text[position];
            if (current is '\'' or '"' or '\u0060')
            {
                if (!ReadQuoted(text, ref position, depth, allowItems: true))
                    return false;
                continue;
            }

            position++;
            if (current == '(')
                parentheses++;
            else if (current == ')' && --parentheses == 0)
                return true;
        }

        return false;
    }

    private sealed partial class SymbolProperties
    {
        private string? Expand(string value, string file, int depth = 0, bool allowMetadata = false, bool allowItems = false,
            Func<string, string?>? argumentMetadata = null)
        {
            if (depth >= 64)
                return null;

            var expanded = new StringBuilder(value.Length);
            int position = 0;
            while (position < value.Length)
            {
                int start = value.IndexOf("$(", position, StringComparison.Ordinal);
                int vector = argumentMetadata is null || start < 0
                    ? -1 : value.IndexOf("@(", position, StringComparison.Ordinal);
                if (vector >= 0 && vector < start)
                {
                    // Properties inside the vector expand now, but its source
                    // metadata is unavailable until the item transform runs.
                    expanded.Append(value.AsSpan(position, vector - position));
                    position = vector;
                    if (!ReadExpansion(value, ref position, 0) ||
                        Expand(value[vector..position], file, depth + 1, allowMetadata: true, allowItems: true) is not { } item)
                        return null;

                    expanded.Append(item);
                    continue;
                }

                if (start < 0)
                {
                    expanded.Append(value.AsSpan(position));
                    break;
                }

                expanded.Append(value.AsSpan(position, start - position));
                position = start;
                if (!ReadExpansion(value, ref position, 0) ||
                    ExpandProperty(value[(start + 2)..(position - 1)], file, depth, argumentMetadata) is not { } substitution)
                    return null;

                expanded.Append(substitution);
            }

            string result = expanded.ToString();
            return !result.Contains("$(", StringComparison.Ordinal) &&
                (allowItems || !result.Contains("@(", StringComparison.Ordinal)) &&
                (allowMetadata || !result.Contains("%(", StringComparison.Ordinal)) ? result : null;
        }

        private string? ExpandProperty(string property, string file, int depth, Func<string, string?>? argumentMetadata)
        {
            int open = property.IndexOf('(');
            if (open >= 0)
                return EvaluatePropertyFunctions(property, open, file, depth + 1, argumentMetadata);

            return PropertyValue(property, file);
        }

        private string? PropertyValue(string property, string file) => property.ToUpperInvariant() switch
        {
            "MSBUILDTHISFILEDIRECTORY" => Path.GetDirectoryName(file)! + Path.DirectorySeparatorChar,
            "MSBUILDPROJECTDIRECTORY" => Path.GetDirectoryName(projectFile),
            "MSBUILDPROJECTNAME" => Path.GetFileNameWithoutExtension(projectFile),
            "MSBUILDPROJECTFILE" => Path.GetFileName(projectFile),
            _ => this[property],
        };

        // Dispatch only known MSBuild intrinsics. No reflection or arbitrary
        // property functions can run during verification.
        private string? EvaluateMSBuildFunction(string name, List<string> arguments, string file) =>
            name switch
            {
                "GETPATHOFFILEABOVE" when arguments is [var filename] =>
                    FindFileAbove(filename, Path.GetDirectoryName(file)!, returnDirectory: false),
                "GETPATHOFFILEABOVE" when arguments is [var filename, var start] =>
                    FindFileAbove(filename, start, returnDirectory: false),
                "GETDIRECTORYNAMEOFFILEABOVE" when arguments is [var start, var filename] =>
                    FindFileAbove(filename, start, returnDirectory: true),
                "NORMALIZEPATH" or "NORMALIZEDIRECTORY" when arguments.Count > 0 =>
                    NormalizePath(arguments, name == "NORMALIZEDIRECTORY"),
                "ENSURETRAILINGSLASH" when arguments is [var path] => EnsureTrailingSlash(path),
                "ESCAPE" when arguments is [var text] => EscapeMSBuild(text),
                "UNESCAPE" when arguments is [var text] => UnescapeReferenceSpec(text),
                _ => null,
            };

        // These functions manipulate path strings. Import evaluation still
        // validates computed paths against the component root before reading.
        private static string? EvaluateSystemPathFunction(string method, List<string> arguments) => method switch
        {
            "COMBINE" => Path.Combine([.. arguments]),
            "GETFULLPATH" when arguments is [var path] => Path.GetFullPath(path),
            "GETFULLPATH" when arguments is [var path, var basePath] => Path.GetFullPath(path, basePath),
            "GETDIRECTORYNAME" when arguments is [var path] => Path.GetDirectoryName(path) ?? "",
            "GETFILENAME" when arguments is [var path] => Path.GetFileName(path),
            "GETFILENAMEWITHOUTEXTENSION" when arguments is [var path] => Path.GetFileNameWithoutExtension(path),
            "GETEXTENSION" when arguments is [var path] => Path.GetExtension(path),
            "CHANGEEXTENSION" when arguments is [var path, var extension] => Path.ChangeExtension(path, extension),
            _ => null,
        };
        private List<string>? ReadArguments(string text, string file, int depth, bool unescapeAll, bool escapeIntrinsic,
            Func<string, string?>? argumentMetadata, bool joinArguments = false)
        {
            var arguments = new List<string>();
            if (string.IsNullOrWhiteSpace(text))
                return arguments;
            int position = 0;
            while (position < text.Length)
            {
                SkipWhitespace(text, ref position);
                if (position == text.Length)
                    return null;

                int start = position;
                string argument;
                if (text[position] is '\'' or '"' or '\u0060')
                {
                    if (!ReadQuoted(text, ref position, 0, allowItems: escapeIntrinsic))
                        return null;
                    argument = text[(start + 1)..(position - 1)];
                    SkipWhitespace(text, ref position);
                }
                else
                {
                    while (position < text.Length && text[position] != ',')
                    {
                        if (IsExpansion(text, position) ||
                            (escapeIntrinsic && (text.AsSpan(position).StartsWith("%(", StringComparison.Ordinal) ||
                                text.AsSpan(position).StartsWith("@(", StringComparison.Ordinal))))
                        {
                            if (!ReadExpansion(text, ref position, 0))
                                return null;
                        }
                        else if (text[position] is '(' or ')' or '\'' or '"' or '\u0060')
                        {
                            return null;
                        }
                        else
                        {
                            position++;
                        }
                    }

                    argument = text[start..position].Trim();
                    if (argument.Length == 0)
                        return null;
                }

                string[]? split = null;
                if (joinArguments && arguments.Count == 1 && position == text.Length && IsExpansion(argument, 0) &&
                    (argument.Contains(".Split(", StringComparison.OrdinalIgnoreCase) ||
                        argument.Contains(".SplitLiteral(", StringComparison.OrdinalIgnoreCase)))
                {
                    int end = 0;
                    if (ReadExpansion(argument, ref end, 0) && end == argument.Length)
                    {
                        string expression = argument[2..^1];
                        if (EvaluatePropertyFunctions(expression, expression.IndexOf('('), file, depth + 1,
                            argumentMetadata, values => split = values) is null)
                            return null;
                    }
                }

                if (split is not null)
                {
                    arguments.AddRange(split);
                }
                else
                {
                    if (Expand(argument, file, depth, allowMetadata: escapeIntrinsic, allowItems: escapeIntrinsic, argumentMetadata: argumentMetadata) is not { } expanded)
                        return null;
                    if (escapeIntrinsic && argumentMetadata is not null)
                    {
                        if (argumentMetadata(expanded) is not { } resolved)
                            return null;
                        expanded = resolved;
                    }
                    arguments.Add(unescapeAll ? UnescapeReferenceSpec(expanded) :
                        expanded.Replace("%2a", "*", StringComparison.OrdinalIgnoreCase)
                        .Replace("%3f", "?", StringComparison.OrdinalIgnoreCase)
                        .Replace("%3b", ";", StringComparison.OrdinalIgnoreCase));
                }

                if (position == text.Length)
                    break;
                if (text[position++] != ',' || position == text.Length)
                    return null;
            }

            return arguments;
        }

        private static string EscapeMSBuild(string text)
        {
            var escaped = new StringBuilder(text.Length);
            foreach (char character in text)
            {
                if (character is '%' or '*' or '?' or '@' or '$' or '(' or ')' or ';' or '\'')
                {
                    escaped.Append('%');
                    escaped.Append(((int)character).ToString("x2", CultureInfo.InvariantCulture));
                }
                else
                {
                    escaped.Append(character);
                }
            }

            return escaped.ToString();
        }

        private string? FindFileAbove(string filename, string startingDirectory, bool returnDirectory)
        {
            if (string.IsNullOrWhiteSpace(filename) || filename is "." or ".." ||
                filename.IndexOfAny(['/', '\\', ':', '*', '?', ';', '%']) >= 0)
                return null;

            string directory = startingDirectory.Length == 0 ? Directory.GetCurrentDirectory() :
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(NativeSeparators(startingDirectory)));
            for (string? current = directory; current is not null; current = Path.GetDirectoryName(current))
            {
                string candidate = Path.Combine(current, filename);
                try
                {
                    string? path = LocalImportPath(candidate);
                    if (path is null)
                        return null;
                    if (File.Exists(path))
                        return returnDirectory ? current : path;
                }
                catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
                {
                    // This directory has no match.
                }

                if (PathComparer.Equals(current, fullRoot))
                    break;
            }

            return "";
        }

        private static string NormalizePath(IEnumerable<string> arguments, bool directory)
        {
            string path = Path.GetFullPath(Path.Combine([.. arguments.Select(NativeSeparators)]));
            return directory ? EnsureTrailingSlash(path) : path;
        }

        private static string NativeSeparators(string path) =>
            path.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

        private static string EnsureTrailingSlash(string path) =>
            path.Length == 0 || path[^1] is '/' or '\\' ? path : path + Path.DirectorySeparatorChar;
    }
}
