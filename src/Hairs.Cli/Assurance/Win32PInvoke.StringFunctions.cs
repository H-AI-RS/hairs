// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Hairs.Cli.Assurance;

internal sealed partial class Win32PInvoke
{
    private sealed partial class SymbolProperties
    {
        private string? EvaluatePropertyFunctions(string expression, int firstOpen, string file, int depth,
            Func<string, string?>? argumentMetadata, Action<string[]>? splitResult = null)
        {
            const string msbuild = "[MSBuild]::";
            const string systemString = "[System.String]::";
            const string systemPath = "[System.IO.Path]::";
            string? staticType = null;
            foreach (string prefix in new[] { msbuild, systemString, systemPath })
            {
                if (expression.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    staticType = prefix;
                    break;
                }
            }

            int position;
            string? value;
            bool explicitEscaping = false;
            bool join = false;
            if (staticType is not null)
            {
                position = staticType.Length;
                if (!TryReadCall(expression, file, depth, ref position, out string method, out var arguments,
                    msbuildIntrinsic: staticType == msbuild, argumentMetadata: argumentMetadata, stringIntrinsic: staticType == systemString))
                    return null;

                value = staticType switch
                {
                    msbuild => EvaluateMSBuildFunction(method, arguments, file),
                    systemString => EvaluateStaticStringFunction(method, arguments),
                    systemPath => EvaluateSystemPathFunction(method, arguments),
                    _ => null,
                };

                join = staticType == systemString && method == "JOIN";
                explicitEscaping = staticType == msbuild && method is "ESCAPE" or "UNESCAPE";
                if (explicitEscaping && (position == expression.Length || value is null))
                    return value;
                if (explicitEscaping && method == "ESCAPE")
                    value = UnescapeReferenceSpec(value!);
            }
            else
            {
                int separator = expression.LastIndexOf('.', firstOpen);
                if (separator <= 0)
                    return null;
                value = PropertyValue(expression[..separator], file);
                if (splitResult is not null && value is not null)
                    value = UnescapeReferenceSpec(value);
                position = separator;
            }

            while (value is not null && position < expression.Length)
            {
                if (expression[position++] != '.' ||
                    !TryReadCall(expression, file, depth, ref position, out string method, out var arguments,
                        unescapeAll: explicitEscaping || splitResult is not null, argumentMetadata: argumentMetadata))
                    return null;

                if (method is "SPLIT" or "SPLITLITERAL" && splitResult is not null && position == expression.Length)
                {
                    if (method == "SPLITLITERAL")
                    {
                        if (!TryReadLiteralSplitArguments(arguments, out string[] delimiters, out int count, out StringSplitOptions options, out StringComparison comparison, out CultureInfo? culture))
                            return null;
                        splitResult(SplitLiteral(value, delimiters, count, options, comparison, culture));
                    }
                    else
                    {
                        if (!TryReadSplitArguments(arguments, out char[]? separators, out int count, out StringSplitOptions options))
                            return null;
                        splitResult(value.Split(separators, count, options));
                    }
                    return "";
                }

                value = EvaluateStringFunction(value, method, arguments);
            }

            if (explicitEscaping || join)
                return value is null ? null : EscapeMSBuild(value);

            // MSBuild escapes wildcard and item-list characters returned by
            // property functions. Keep them distinct from authored import globs.
            return value?.Replace("*", "%2a", StringComparison.Ordinal)
                .Replace("?", "%3f", StringComparison.Ordinal)
                .Replace(";", "%3b", StringComparison.Ordinal);
        }

        private bool TryReadCall(string expression, string file, int depth, ref int position, out string method,
            out List<string> arguments, bool msbuildIntrinsic = false, bool unescapeAll = false,
            Func<string, string?>? argumentMetadata = null, bool stringIntrinsic = false)
        {
            method = "";
            arguments = [];
            int open = expression.IndexOf('(', position);
            if (open <= position)
                return false;

            method = expression[position..open].ToUpperInvariant();
            position = open;
            bool escapeIntrinsic = msbuildIntrinsic && method is "ESCAPE" or "UNESCAPE";
            if (!ReadParenthesized(expression, ref position, 0) ||
                ReadArguments(expression[(open + 1)..(position - 1)], file, depth,
                    unescapeAll || escapeIntrinsic || (stringIntrinsic && method == "JOIN"), escapeIntrinsic, argumentMetadata,
                    joinArguments: stringIntrinsic && method == "JOIN") is not { } parsed)
                return false;

            arguments = parsed;
            return true;
        }

        private static bool TryReadSplitArguments(List<string> arguments, out char[]? separators, out int count,
            out StringSplitOptions options)
        {
            separators = arguments.Count > 0 ? arguments[0].ToCharArray() : null;
            count = int.MaxValue;
            options = StringSplitOptions.None;
            if (arguments.Count < 2)
                return true;
            if (arguments.Count > 3)
                return false;

            if (int.TryParse(arguments[1], System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out int limit) && limit >= 0)
            {
                count = limit;
                return arguments.Count == 2 || TryReadSplitOptions(arguments[2], out options);
            }

            return arguments.Count == 2 && TryReadSplitOptions(arguments[1], out options);
        }

        private static bool TryReadLiteralSplitArguments(List<string> arguments, out string[] delimiters,
            out int count, out StringSplitOptions options, out StringComparison comparison, out CultureInfo? culture)
        {
            delimiters = [];
            count = int.MaxValue;
            options = StringSplitOptions.None;
            comparison = StringComparison.Ordinal;
            culture = null;
            int end = arguments.Count;
            const string culturePrefix = "Culture=";
            if (end > 1 && arguments[end - 1].StartsWith(culturePrefix, StringComparison.OrdinalIgnoreCase))
            {
                string name = arguments[--end][culturePrefix.Length..];
                if (name.Length == 0)
                    return false;

                try
                {
                    culture = CultureInfo.GetCultureInfo(name);
                }
                catch (CultureNotFoundException)
                {
                    return false;
                }

                comparison = StringComparison.CurrentCulture;
            }
            if (end > 1)
            {
                StringComparison? explicitComparison = arguments[end - 1].ToUpperInvariant() switch
                {
                    "SYSTEM.STRINGCOMPARISON.ORDINAL" => StringComparison.Ordinal,
                    "SYSTEM.STRINGCOMPARISON.ORDINALIGNORECASE" => StringComparison.OrdinalIgnoreCase,
                    "SYSTEM.STRINGCOMPARISON.INVARIANTCULTURE" => StringComparison.InvariantCulture,
                    "SYSTEM.STRINGCOMPARISON.INVARIANTCULTUREIGNORECASE" => StringComparison.InvariantCultureIgnoreCase,
                    "SYSTEM.STRINGCOMPARISON.CURRENTCULTURE" => StringComparison.CurrentCulture,
                    "SYSTEM.STRINGCOMPARISON.CURRENTCULTUREIGNORECASE" => StringComparison.CurrentCultureIgnoreCase,
                    _ => null
                };
                if (explicitComparison is { } selected)
                {
                    if (culture is not null && selected is not (StringComparison.CurrentCulture or StringComparison.CurrentCultureIgnoreCase))
                        return false;
                    comparison = selected;
                    end--;
                }
            }

            if (end > 1 && arguments[end - 1].StartsWith("System.StringSplitOptions.", StringComparison.OrdinalIgnoreCase))
            {
                if (!TryReadSplitOptions(arguments[--end], out options))
                    return false;
            }

            // Preserve the single-delimiter overloads by reserving a trailing
            // integer for the count and a qualified options string for flags.
            if (end > 1 && int.TryParse(arguments[end - 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int limit))
            {
                if (limit < 0)
                    return false;
                count = limit;
                end--;
            }

            // String.Split uses the first matching separator at each position.
            delimiters = [.. arguments.Take(end).OrderByDescending(delimiter => delimiter.Length)];
            return delimiters.Length > 0 && delimiters.All(delimiter => delimiter.Length > 0);
        }

        private static string[] SplitLiteral(string value, string[] delimiters, int count,
            StringSplitOptions options, StringComparison comparison, CultureInfo? culture)
        {
            if (comparison == StringComparison.Ordinal || count <= 1)
                return value.Split(delimiters, count, options);

            CompareInfo comparer = (culture ?? (comparison is StringComparison.CurrentCulture or StringComparison.CurrentCultureIgnoreCase
                ? CultureInfo.CurrentCulture : CultureInfo.InvariantCulture)).CompareInfo;
            bool trim = options.HasFlag(StringSplitOptions.TrimEntries);
            bool removeEmpty = options.HasFlag(StringSplitOptions.RemoveEmptyEntries);
            var results = new List<string>();
            int start = 0;
            for (int position = 0; position < value.Length; position++)
            {
                if (results.Count == count - 1 && !removeEmpty)
                    break;

                ReadOnlySpan<char> remaining = value.AsSpan(position);
                int delimiterLength = GetLiteralDelimiterLength(remaining, delimiters, comparison, comparer);
                if (delimiterLength == 0)
                    continue;

                ReadOnlySpan<char> entry = value.AsSpan(start, position - start);
                if (trim)
                    entry = entry.Trim();
                if (!removeEmpty || !entry.IsEmpty)
                {
                    // Once the count is reached, preserve the remaining
                    // delimiters and original casing in the final entry.
                    if (results.Count == count - 1)
                        break;
                    results.Add(entry.ToString());
                }

                start = position + delimiterLength;
                position = start - 1;
            }

            ReadOnlySpan<char> tail = value.AsSpan(start);
            if (trim)
                tail = tail.Trim();
            if (!removeEmpty || !tail.IsEmpty)
                results.Add(tail.ToString());
            return [.. results];
        }

        private static int GetLiteralDelimiterLength(ReadOnlySpan<char> remaining, string[] delimiters, StringComparison comparison, CompareInfo comparer)
        {
            if (comparison == StringComparison.OrdinalIgnoreCase)
            {
                foreach (string delimiter in delimiters)
                {
                    if (remaining.StartsWith(delimiter, comparison))
                        return delimiter.Length;
                }
                return 0;
            }

            CompareOptions options = comparison is StringComparison.CurrentCultureIgnoreCase or StringComparison.InvariantCultureIgnoreCase
                ? CompareOptions.IgnoreCase : CompareOptions.None;
            int longest = 0;
            foreach (string delimiter in delimiters)
            {
                // Culture-aware matches can consume a different number of characters
                // than the delimiter, or consume nothing for ignorable characters.
                if (comparer.IsPrefix(remaining, delimiter, options, out int matchedLength))
                    longest = Math.Max(longest, matchedLength);
            }
            return longest;
        }

        private static bool TryReadSplitOptions(string argument, out StringSplitOptions options)
        {
            options = StringSplitOptions.None;
            const string typePrefix = "System.StringSplitOptions.";
            if (!argument.StartsWith(typePrefix, StringComparison.OrdinalIgnoreCase))
                return false;

            foreach (string flag in argument.Split(',', StringSplitOptions.TrimEntries))
            {
                string name = flag.StartsWith(typePrefix, StringComparison.OrdinalIgnoreCase)
                    ? flag[typePrefix.Length..] : flag;
                switch (name.ToUpperInvariant())
                {
                    case "NONE":
                        break;
                    case "REMOVEEMPTYENTRIES":
                        options |= StringSplitOptions.RemoveEmptyEntries;
                        break;
                    case "TRIMENTRIES":
                        options |= StringSplitOptions.TrimEntries;
                        break;
                    default:
                        return false;
                }
            }

            return true;
        }

        private static string? EvaluateStaticStringFunction(string method, List<string> arguments) => method switch
        {
            "COPY" when arguments is [var value] => value,
            "CONCAT" => string.Concat(arguments),
            "JOIN" when arguments.Count > 0 => string.Join(arguments[0], arguments.GetRange(1, arguments.Count - 1)),
            _ => null,
        };

        private static string? EvaluateStringFunction(string value, string method, List<string> arguments) => method switch
        {
            "REPLACE" when arguments is [{ Length: > 0 } oldValue, var newValue] =>
                value.Replace(oldValue, newValue, StringComparison.Ordinal),
            "TOUPPERINVARIANT" when arguments is [] => value.ToUpperInvariant(),
            "TOLOWERINVARIANT" when arguments is [] => value.ToLowerInvariant(),
            "TRIM" when arguments is [] => value.Trim(),
            "TRIM" when arguments is [var chars] => value.Trim(chars.ToCharArray()),
            "TRIMSTART" when arguments is [] => value.TrimStart(),
            "TRIMSTART" when arguments is [var chars] => value.TrimStart(chars.ToCharArray()),
            "TRIMEND" when arguments is [] => value.TrimEnd(),
            "TRIMEND" when arguments is [var chars] => value.TrimEnd(chars.ToCharArray()),
            _ => null,
        };
    }
}
