// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Xml.Linq;

namespace Hairs.Cli.Assurance;

internal sealed partial class Win32PInvoke
{
    private static bool? EvaluateCondition(XElement element, Func<string, string, bool?> compare, Func<string, bool?> exists,
        Func<string, bool?>? boolean = null, Func<string, string, int?>? order = null) =>
        element.Attribute("Condition")?.Value is { } condition
            ? new ConditionParser(condition, compare, exists, boolean, order).Evaluate()
            : true;

    // Parse skipped operands too, but do not evaluate their properties or
    // inspect paths. And binds more tightly than Or.
    private sealed class ConditionParser(string text, Func<string, string, bool?> compare, Func<string, bool?> exists,
        Func<string, bool?>? boolean, Func<string, string, int?>? order)
    {
        private int position;

        internal bool? Evaluate() => ReadOr(true, 0, out bool? value) && AtEnd() ? value : null;

        private bool ReadOr(bool evaluate, int depth, out bool? value)
        {
            if (!ReadAnd(evaluate, depth, out value))
                return false;

            while (TakeWord("Or"))
            {
                bool evaluateRight = evaluate && value == false;
                if (!ReadAnd(evaluateRight, depth, out bool? right))
                    return false;
                if (evaluateRight)
                    value = right;
            }

            return true;
        }

        private bool ReadAnd(bool evaluate, int depth, out bool? value)
        {
            if (!ReadTerm(evaluate, depth, out value))
                return false;

            while (TakeWord("And"))
            {
                bool evaluateRight = evaluate && value == true;
                if (!ReadTerm(evaluateRight, depth, out bool? right))
                    return false;
                if (evaluateRight)
                    value = right;
            }

            return true;
        }

        private bool ReadTerm(bool evaluate, int depth, out bool? value)
        {
            value = null;
            bool negate = false;
            while (Take("!"))
                negate = !negate;

            if (Take("("))
            {
                if (depth >= 64 || !ReadOr(evaluate, depth + 1, out value) || !Take(")"))
                    return false;
            }
            else if (ReadOperand() is not { } left)
            {
                return false;
            }
            else if (left.Equals("Exists", StringComparison.OrdinalIgnoreCase) && Take("("))
            {
                if (ReadOperand() is not { } path || !Take(")"))
                    return false;
                if (evaluate)
                    value = exists(path);
            }
            else
            {
                bool equal = Take("==");
                if (equal || Take("!="))
                {
                    if (ReadOperand() is not { } right)
                        return false;
                    if (evaluate)
                    {
                        value = compare(left, right);
                        if (!equal)
                            value = !value;
                    }
                }
                else if (order is not null && ReadOrder() is { } operation)
                {
                    if (ReadOperand() is not { } right)
                        return false;
                    if (evaluate && order(left, right) is int comparison)
                        value = operation switch
                        {
                            "<" => comparison < 0,
                            "<=" => comparison <= 0,
                            ">" => comparison > 0,
                            _ => comparison >= 0,
                        };
                }
                else if (bool.TryParse(left, out bool literal))
                {
                    if (evaluate)
                        value = literal;
                }
                else if (boolean is not null && (IsExpansion(left, 0) || left.StartsWith("@(", StringComparison.Ordinal)))
                {
                    if (evaluate)
                        value = boolean(left);
                }
                else
                {
                    return false;
                }
            }

            if (negate)
                value = !value;
            return true;
        }

        private string? ReadOrder()
        {
            foreach (string operation in new[] { "<=", ">=", "<", ">" })
            {
                if (Take(operation))
                    return operation;
            }
            return null;
        }

        private bool AtEnd()
        {
            SkipWhitespace(text, ref position);
            return position == text.Length;
        }

        private bool Take(string token)
        {
            SkipWhitespace(text, ref position);
            if (!text.AsSpan(position).StartsWith(token, StringComparison.Ordinal))
                return false;
            position += token.Length;
            return true;
        }

        private bool TakeWord(string word)
        {
            SkipWhitespace(text, ref position);
            int end = position + word.Length;
            if (!text.AsSpan(position).StartsWith(word, StringComparison.OrdinalIgnoreCase) ||
                (end < text.Length && IsOperandCharacter(text[end])))
                return false;

            position = end;
            return true;
        }

        private string? ReadOperand()
        {
            SkipWhitespace(text, ref position);
            if (position == text.Length)
                return null;

            int start = position;
            if (text[position] is '\'' or '"')
            {
                if (!ReadQuoted(text, ref position, 0, allowItems: boolean is not null))
                    return null;
                string operand = text[(start + 1)..(position - 1)];
                return operand.Contains(text[start]) && !(boolean is not null &&
                    (operand.Contains("@(", StringComparison.Ordinal) || operand.Contains("$(", StringComparison.Ordinal)))
                    ? null : operand;
            }
            if (IsExpansion(text, position) || (boolean is not null && text.AsSpan(position).StartsWith("@(", StringComparison.Ordinal)))
                return ReadExpansion(text, ref position, 0) ? text[start..position] : null;

            while (position < text.Length && IsOperandCharacter(text[position]))
                position++;
            return position > start ? text[start..position] : null;
        }

        private static bool IsOperandCharacter(char value) => char.IsAsciiLetterOrDigit(value) || value is '_' or '.' or '-';
    }
}
