// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Hairs.Cli.Assurance;

/// <summary>
/// The facts one C# declaration states, or why they cannot be read. Two declarations are compared
/// by these facts, so <c>0x2A</c> equals <c>42</c> and <c>DllImportAttribute</c> equals <c>DllImport</c>.
/// </summary>
internal sealed class DeclarationFacts
{
    // Constants are evaluated on their own, so nothing in the component can change what they mean.
    private static readonly CSharpCompilation Isolated = CSharpCompilation.Create("constant",
        references: [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
        options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    private readonly Dictionary<string, Fact> facts = new(StringComparer.Ordinal);

    private DeclarationFacts(string? problem) => Problem = problem;

    /// <param name="Text">What the declaration says, in one spelling.</param>
    /// <param name="Meanings">
    /// What has to differ for a contradiction. Several if the text can stand for more than one thing. None if a
    /// difference cannot be judged here, for example because the text is a name that other code defines, or
    /// because it is not a fact that a reference can settle.
    /// </param>
    private readonly record struct Fact(string Text, params string[] Meanings);

    /// <summary>Why the declaration cannot be compared, or null.</summary>
    internal string? Problem { get; }

    /// <summary>
    /// Whether nothing elsewhere can change what the declaration means. <c>nint</c> and <c>nuint</c> are no
    /// keywords, so an alias or a type of that name can stand for something else.
    /// </summary>
    internal bool IsUnmistakable { get; private init; }

    /// <summary>Whether a declaration states a fact that usually has a source elsewhere: <c>import</c>, <c>constant</c> or null.</summary>
    internal static string? KindOf(MemberDeclarationSyntax node) => node switch
    {
        FieldDeclarationSyntax field when field.Modifiers.Any(SyntaxKind.ConstKeyword) => "constant",
        // An alias can hide the name DllImport, but not that the method has no body here.
        MethodDeclarationSyntax method when method.Modifiers.Any(SyntaxKind.ExternKeyword) ||
            method.AttributeLists.SelectMany(list => list.Attributes).Any(attribute => AttributeName(attribute) == "LibraryImport") => "import",
        _ => null,
    };

    /// <summary>
    /// Compares what both declarations state. A property has failed only if the two contradict each other. What
    /// only one of them states, and what cannot be judged here, is incomplete. Nothing is said about the
    /// accessibility if the reference leaves it out.
    /// </summary>
    internal static IReadOnlyList<Win32PInvoke.Property> Compare(DeclarationFacts expected, DeclarationFacts actual) =>
        [.. expected.facts.Keys.Union(actual.facts.Keys, StringComparer.Ordinal)
            .Where(name => name != "accessibility" || expected.facts.ContainsKey(name))
            .Select(name =>
            {
                Fact? wanted = expected.facts.TryGetValue(name, out Fact stated) ? stated : null;
                Fact? found = actual.facts.TryGetValue(name, out stated) ? stated : null;
                return new Win32PInvoke.Property(name, wanted?.Text == found?.Text ? "passed"
                    : Contradict(name, wanted, found) ? "failed" : "incomplete", wanted?.Text, found?.Text);
            })];

    /// <summary>Reads a constant or, with <paramref name="import"/>, a <c>DllImport</c> method.</summary>
    /// <param name="node">The declaration.</param>
    /// <param name="import">Whether to read an import.</param>
    /// <param name="statedOnly">Leave the accessibility out unless the declaration states one, as for a reference.</param>
    internal static DeclarationFacts Read(MemberDeclarationSyntax? node, bool import, bool statedOnly) =>
        node is null || node.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            ? new("The declaration does not parse.")
            : import ? ReadImport(node, statedOnly) : ReadConstant(node, statedOnly);

    // The type, name and value of a constant that depends on nothing but itself.
    private static DeclarationFacts ReadConstant(MemberDeclarationSyntax node, bool statedOnly)
    {
        if (node is not FieldDeclarationSyntax { Declaration: { Variables: [{ Initializer.Value: { } value }] } declaration } field ||
            !field.Modifiers.Any(SyntaxKind.ConstKeyword))
            return new("Only a field that declares one constant can be compared.");
        if (field.AttributeLists.Count != 0)
            return new("A constant with an attribute cannot be compared.");
        if (!IsBuiltIn(declaration.Type))
            return new($"The type {Quote(declaration.Type)} is not written as a C# keyword.");
        if (value.DescendantNodesAndSelf().FirstOrDefault(part => !IsSelfContained(part)) is { } other)
            return new($"The value uses {Quote(other)}. Only literals, operators and built-in types can be compared.");

        // Only the tokens count. Comments and directives around them change nothing.
        string text = string.Join(' ', field.DescendantTokens().Select(token => token.Text));
        SyntaxTree tree = CSharpSyntaxTree.ParseText($"class Constant {{ {text} }}", new CSharpParseOptions(LanguageVersion.Latest));
        SemanticModel model = Isolated.AddSyntaxTrees(tree).GetSemanticModel(tree);
        if (model.GetDeclaredSymbol(tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Single())
            is not IFieldSymbol { HasConstantValue: true } constant)
            return new($"The value is not a constant of type {Quote(declaration.Type)}.");
        // The same commit has other line endings on another machine, and the compiler takes them as they are.
        if (!statedOnly && constant.ConstantValue is string lines && lines.AsSpan().ContainsAny('\r', '\n') &&
            field.DescendantTokens().Any(token => token.Text.AsSpan().ContainsAny('\r', '\n')))
            return new("The value contains a line break of the file, which Git can change on checkout.");

        var read = new DeclarationFacts(null) { IsUnmistakable = !declaration.DescendantNodes().Any(IsRedefinable) };
        read.AddAccessibility(field, statedOnly);
        read.Add("type", new(constant.Type.ToDisplayString()));
        read.Add("name", new(constant.Name, constant.Name));
        read.Add("value", Constant(constant.ConstantValue));
        return read;
    }

    // What a DllImport method imports, and how.
    private static DeclarationFacts ReadImport(MemberDeclarationSyntax node, bool statedOnly)
    {
        var attributes = node.AttributeLists.Where(list => list.Target is null).SelectMany(list => list.Attributes).ToLookup(AttributeName);
        if (attributes["LibraryImport"].Any())
            return new("LibraryImport cannot be compared yet.");
        if (node is not MethodDeclarationSyntax { Body: null, ExpressionBody: null, TypeParameterList: null } method ||
            !method.Modifiers.Any(SyntaxKind.ExternKeyword) ||
            attributes["DllImport"].ToArray() is not [{ ArgumentList.Arguments: [{ NameEquals: null, NameColon: null } library, ..] arguments }])
            return new("Only an extern method with one DllImport attribute can be compared.");

        // What a declaration leaves out has a fixed meaning, so stating it changes nothing.
        var options = new SortedDictionary<string, Fact>(StringComparer.Ordinal)
        {
            ["CallingConvention"] = new("CallingConvention.Winapi"),
            ["CharSet"] = new("CharSet.Ansi", "CharSet.Ansi"),
            ["EntryPoint"] = new(Primitive(method.Identifier.ValueText), method.Identifier.ValueText),
            ["ExactSpelling"] = new("false"),
            ["PreserveSig"] = new("true", "true"),
            ["SetLastError"] = new("false", "false"),
        };
        foreach (AttributeArgumentSyntax argument in arguments.Skip(1))
        {
            if (argument.NameEquals?.Name.Identifier.ValueText is not { } option || !options.ContainsKey(option) &&
                option is not ("BestFitMapping" or "ThrowOnUnmappableChar"))
                return new("The arguments of DllImport cannot be read.");
            Fact stated = Value(argument.Expression);
            options[option] = (option, argument.Expression) switch
            {
                (_, var none) when Plain(none) == "CharSet.None" => options["CharSet"],
                // Without exact spelling a runtime also tries other names, and an ordinal is no name.
                ("ExactSpelling", _) => new(stated.Text),
                ("EntryPoint", LiteralExpressionSyntax name) => name.Token.ValueText.StartsWith('#') ? new(stated.Text) : new(stated.Text, name.Token.ValueText),
                _ => stated,
            };
        }

        // Without text that .NET converts, the character set only decides which name it looks for first.
        if (!method.ParameterList.Parameters.Select(parameter => parameter.Type).Append(method.ReturnType)
            .Any(type => type is not null && Text.IsMatch(Plain(type))))
            options["CharSet"] = new(options["CharSet"].Text);

        var read = new DeclarationFacts(null);
        read.AddAccessibility(method, statedOnly);
        read.Add("library", library.Expression is LiteralExpressionSyntax { Token.Value: string file }
            ? new(Primitive(file), LibraryName(file)) : Value(library.Expression));
        foreach (var (option, fact) in options)
            read.Add(char.ToLowerInvariant(option[0]) + option[1..], fact);
        read.AddAttributes("attribute", attributes.Where(group => group.Key != "DllImport").SelectMany(group => group));

        read.AddSlot("return", method.AttributeLists.Where(list => list.Target?.Identifier.ValueText == "return"), default, method.ReturnType);
        var parameters = method.ParameterList.Parameters;
        string count = FormattableString.Invariant($"{parameters.Count}");
        read.Add("parameterCount", new(count, count));
        for (int index = 0; index < parameters.Count; index++)
        {
            read.AddSlot(FormattableString.Invariant($"parameter[{index}]"),
                parameters[index].AttributeLists, parameters[index].Modifiers, parameters[index].Type);
        }

        return read;
    }

    private void Add(string name, Fact fact) => facts.Add(name, fact);

    // No specification settles who may use a declaration, but a person has approved what the reference states.
    private void AddAccessibility(MemberDeclarationSyntax node, bool statedOnly)
    {
        string[] stated = [.. node.Modifiers.Where(modifier => modifier.Kind() is SyntaxKind.PublicKeyword or
            SyntaxKind.InternalKeyword or SyntaxKind.ProtectedKeyword or SyntaxKind.PrivateKeyword)
            .Select(modifier => modifier.Text).Order(StringComparer.Ordinal)];
        if (stated.Length != 0)
            Add("accessibility", new(string.Join(' ', stated)));
        else if (!statedOnly)
            Add("accessibility", new(node.Parent is InterfaceDeclarationSyntax ? "public" : "private"));
    }

    private void AddAttributes(string slot, IEnumerable<AttributeSyntax> attributes)
    {
        foreach (var group in attributes.GroupBy(AttributeName, StringComparer.Ordinal))
        {
            Fact[] read = [.. group.Select(Attribute).OrderBy(fact => fact.Text, StringComparer.Ordinal)];
            string text = string.Join(' ', read.Select(fact => fact.Text));
            Add($"{slot}.{group.Key}", read.All(fact => fact.Meanings.Length != 0) ? new(text, text) : new(text));
        }
    }

    // The return value or a parameter: its type, how it is passed, and what its attributes say.
    private void AddSlot(string name, IEnumerable<AttributeListSyntax> lists, SyntaxTokenList modifiers, TypeSyntax? type)
    {
        AttributeSyntax[] attributes = [.. lists.SelectMany(list => list.Attributes)];
        string plain = type is null ? "" : Plain(type);
        string? storage = attributes.Any(attribute => AttributeName(attribute) == "MarshalAs") ? null : Storage(plain);
        if (modifiers.Any(modifier => modifier.Kind() is SyntaxKind.RefKeyword or SyntaxKind.OutKeyword or SyntaxKind.InKeyword))
            storage = "*" + storage;
        string text = string.Join(' ', modifiers.Select(modifier => modifier.Text).Append(plain));
        Add(name, storage is null ? new(text) : new(text, storage));
        AddAttributes(name, attributes);
    }

    // The size of a value, whatever its sign, or a star and what the pointer leads to. Nothing behind the
    // star means that the target is unknown. Null if the type itself is.
    private static string? Storage(string type) => type switch
    {
        "sbyte" or "byte" => "1",
        "short" or "ushort" => "2",
        "int" or "uint" or "bool" => "4",
        "long" or "ulong" => "8",
        "void" or "float" or "double" => type,
        "nint" or "nuint" or "string" or "void*" => "*",
        // .NET converts a bool that it passes itself to four bytes, but not one behind a raw pointer.
        "bool*" => "*bool",
        "char*" => "*2",
        _ when type.StartsWith("delegate*", StringComparison.Ordinal) => "*",
        _ when type.EndsWith('*') => "*" + Storage(type[..^1]),
        _ when type.EndsWith("[]", StringComparison.Ordinal) => "*" + Storage(type[..^2]),
        _ => null,
    };

    private static bool Contradict(string name, Fact? expected, Fact? actual) =>
        expected is { Meanings: { Length: > 0 } wanted } && actual is { Meanings: { Length: > 0 } found } &&
        !wanted.Any(one => found.Any(other => Agree(name, one, other)));

    private static bool Agree(string name, string expected, string actual)
    {
        if (expected == actual)
            return true;

        // Windows has many functions twice, for example MessageBoxA and MessageBoxW, and .NET can add the letter.
        if (name == "entryPoint")
            return IsVariant(expected, actual) || IsVariant(actual, expected);
        if (name != "return" && !name.StartsWith("parameter[", StringComparison.Ordinal))
            return false;

        // Follow both pointers as long as there are two. An unknown target can be the same as any other, and a
        // pointer to bytes often stands for memory of any content.
        int stars = 0;
        while (stars < expected.Length && stars < actual.Length && expected[stars] == '*' && actual[stars] == '*')
            stars++;
        return stars != 0 && (expected[stars..] is "" or "1" || actual[stars..] is "" or "1");

        static bool IsVariant(string name, string other) => other == name + "A" || other == name + "W";
    }

    private static bool IsBuiltIn(TypeSyntax type) => type is PredefinedTypeSyntax || IsRedefinable(type);

    private static bool IsRedefinable(SyntaxNode node) => node is IdentifierNameSyntax { Identifier.ValueText: "nint" or "nuint" };

    // Without a name that something else declares, a value is the same wherever the declaration stands.
    private static bool IsSelfContained(SyntaxNode node) => node switch
    {
        LiteralExpressionSyntax or ParenthesizedExpressionSyntax or PrefixUnaryExpressionSyntax or BinaryExpressionSyntax or
            ConditionalExpressionSyntax or CheckedExpressionSyntax or CastExpressionSyntax or DefaultExpressionSyntax or
            SizeOfExpressionSyntax or PredefinedTypeSyntax => true,
        MemberAccessExpressionSyntax access => access.Expression is PredefinedTypeSyntax,
        IdentifierNameSyntax { Parent: MemberAccessExpressionSyntax } => true,
        IdentifierNameSyntax { Parent: CastExpressionSyntax or DefaultExpressionSyntax or SizeOfExpressionSyntax } => IsRedefinable(node),
        _ => false,
    };

    private static Fact Attribute(AttributeSyntax attribute)
    {
        var arguments = attribute.ArgumentList?.Arguments ?? default;
        Fact[] stated = [.. arguments.Where(argument => argument.NameEquals is null).Select(argument => Value(argument.Expression)),
            .. arguments.Where(argument => argument.NameEquals is not null)
                .Select(argument => Value(argument.Expression) is var value
                    ? value with { Text = $"{argument.NameEquals!.Name.Identifier.ValueText} = {value.Text}" } : default)
                .OrderBy(fact => fact.Text, StringComparer.Ordinal)];
        string text = stated.Length == 0 ? $"[{AttributeName(attribute)}]"
            : $"[{AttributeName(attribute)}({string.Join(", ", stated.Select(fact => fact.Text))})]";
        return stated.All(fact => fact.Meanings.Length != 0) ? new(text, text) : new(text);
    }

    internal static string AttributeName(AttributeSyntax attribute)
    {
        const string suffix = "Attribute";
        string name = Plain(attribute.Name);
        return name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.Ordinal) ? name[..^suffix.Length] : name;
    }

    // .NET itself tries the prefix "lib" and the extension of the platform, and a version can follow, as in libc.so.6.
    private static string LibraryName(string file)
    {
        string name = file[(file.LastIndexOfAny(['/', '\\']) + 1)..].Split('.')[0].ToLowerInvariant();
        return name.StartsWith("lib", StringComparison.Ordinal) ? name[3..] : name;
    }

    // Only a literal and a member of a known enum mean the same everywhere.
    private static Fact Value(ExpressionSyntax expression)
    {
        if (expression is LiteralExpressionSyntax literal)
            return new(Primitive(literal.Token.Value), Primitive(literal.Token.Value));

        string text = Plain(expression);
        return InteropMember.IsMatch(text) ? new(text, text) : new(text);
    }

    private static string Primitive(object? value) =>
        value is null ? "null" : SymbolDisplay.FormatPrimitive(value, quoteStrings: true, useHexadecimalNumbers: false) ?? "null";

    // A number means the same in every type. A negative integer can also stand for its bytes: as an int,
    // -1073741819 is what C# makes of 0xC0000005.
    private static Fact Constant(object? value)
    {
        string text = Primitive(value);
        BigInteger? whole = value switch
        {
            sbyte or short or int or long => Convert.ToInt64(value, CultureInfo.InvariantCulture),
            byte or ushort or uint or ulong => Convert.ToUInt64(value, CultureInfo.InvariantCulture),
            char character => character,
            decimal number when decimal.IsInteger(number) => (BigInteger)number,
            float number when float.IsInteger(number) && !IsNegativeZero(number) => (BigInteger)number,
            double number when double.IsInteger(number) && !IsNegativeZero(number) => (BigInteger)number,
            _ => null,
        };
        if (whole is not { } integer)
            return new(text, value is decimal fraction ? fraction.ToString("G29", CultureInfo.InvariantCulture) : text);

        int bits = value switch { sbyte => 8, short => 16, int => 32, long => 64, _ => 0 };
        string digits = integer.ToString(CultureInfo.InvariantCulture);
        return bits == 0 || integer.Sign >= 0 ? new(text, digits)
            : new(text, digits, (integer + (BigInteger.One << bits)).ToString(CultureInfo.InvariantCulture));

        static bool IsNegativeZero(double number) => number == 0 && double.IsNegative(number);
    }

    /// <summary>The source of a node for a message: on one line, and not longer than needed to find it.</summary>
    internal static string Quote(SyntaxNode node)
    {
        const int limit = 80;
        string text = string.Join(' ', node.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= limit ? $"'{text}'" : $"'{text[..limit]}...'";
    }

    // The same type or enum member, whether its name is qualified, short or a C# keyword.
    private static string Plain(SyntaxNode node)
    {
        string text = Join(node).Replace("global::", "", StringComparison.Ordinal)
            .Replace("System.Runtime.InteropServices.", "", StringComparison.Ordinal);
        return FrameworkType.Replace(text, match => Keywords[match.Groups["name"].Value]);
    }

    /// <summary>
    /// The tokens of a node in one spelling, without comments and line breaks. Roslyn's own formatting needs a deep
    /// call stack for a long expression.
    /// </summary>
    internal static string Join(SyntaxNode node)
    {
        var joined = new StringBuilder();
        foreach (string token in node.DescendantTokens().Select(token => token.Text).Where(token => token.Length != 0))
        {
            if (joined.Length != 0 && IsWord(token[0]) && (IsWord(joined[^1]) || joined[^1] is ',' or '*'))
                joined.Append(' ');
            joined.Append(token);
        }

        return joined.ToString();

        static bool IsWord(char character) => char.IsLetterOrDigit(character) || character == '_';
    }

    private static readonly Dictionary<string, string> Keywords = new(StringComparer.Ordinal)
    {
        ["IntPtr"] = "nint", ["UIntPtr"] = "nuint", ["SByte"] = "sbyte", ["Byte"] = "byte", ["Int16"] = "short", ["UInt16"] = "ushort",
        ["Int32"] = "int", ["UInt32"] = "uint", ["Int64"] = "long", ["UInt64"] = "ulong", ["Single"] = "float", ["Double"] = "double",
        ["Boolean"] = "bool", ["Char"] = "char", ["String"] = "string",
    };

    private static readonly Regex FrameworkType = new(
        $@"(?<![\w.])(?:System\.)?(?<name>{string.Join('|', Keywords.Keys)})\b", RegexOptions.CultureInvariant);

    private static readonly Regex Text = new(@"\b(?:string|char(?!\*)|StringBuilder)\b", RegexOptions.CultureInvariant);

    // Winapi, Auto and LPTStr stand for something else on each platform.
    private static readonly Regex InteropMember = new(
        @"^(?:CharSet\.(?!Auto$)|CallingConvention\.(?!Winapi$)|UnmanagedType\.(?!LPTStr$))\w+$", RegexOptions.CultureInvariant);
}
