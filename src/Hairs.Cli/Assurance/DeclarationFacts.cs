// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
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
    private const string Accessibility = "accessibility";

    // Constants are evaluated on their own, so nothing in the component can change what they mean.
    private static readonly CSharpCompilation Isolated = CSharpCompilation.Create("constant",
        references: [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
        options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    private readonly Dictionary<string, string> values = new(StringComparer.Ordinal);

    private DeclarationFacts(string? problem) => Problem = problem;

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

    /// <summary>Compares what both declarations state. An accessibility the reference leaves out is not compared.</summary>
    internal static IReadOnlyList<Win32PInvoke.Property> Compare(DeclarationFacts expected, DeclarationFacts actual) =>
        [.. expected.values.Keys.Union(actual.values.Keys, StringComparer.Ordinal)
            .Where(name => name != Accessibility || expected.values.ContainsKey(name))
            .Select(name =>
            {
                string? wanted = expected.values.GetValueOrDefault(name);
                string? found = actual.values.GetValueOrDefault(name);
                return new Win32PInvoke.Property(name, wanted == found ? "passed" : "failed", wanted, found);
            })];

    /// <summary>The type, name and value of a constant that depends on nothing but itself.</summary>
    /// <param name="node">The declaration.</param>
    /// <param name="statedOnly">Leave the accessibility out unless the declaration states one, as for a reference.</param>
    internal static DeclarationFacts ReadConstant(MemberDeclarationSyntax? node, bool statedOnly)
    {
        if (node is null || node.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
            return new("The declaration was not found or does not parse.");
        if (node is not FieldDeclarationSyntax { Declaration: { Variables: [{ Initializer.Value: { } value }] } declaration } field ||
            !field.Modifiers.Any(SyntaxKind.ConstKeyword))
            return new("Only a field that declares one constant can be compared.");
        if (field.AttributeLists.Count != 0)
            return new("A constant with an attribute cannot be compared.");
        if (!IsBuiltIn(declaration.Type))
            return new($"The type '{Plain(declaration.Type)}' is not built into C#.");
        if (!IsSelfContained(value))
            return new($"The value '{Plain(value)}' is made of more than literals and built-in types.");

        // Only the tokens count. Comments and directives around them change nothing, and a line
        // break inside a string is what the checkout made of it.
        string text = string.Join(' ', field.DescendantTokens().Select(token => token.Text.Replace("\r\n", "\n", StringComparison.Ordinal)));
        SyntaxTree tree = CSharpSyntaxTree.ParseText($"class Constant {{ {text} }}", new CSharpParseOptions(LanguageVersion.Latest));
        SemanticModel model = Isolated.AddSyntaxTrees(tree).GetSemanticModel(tree);
        if (model.GetDeclaredSymbol(tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Single())
            is not IFieldSymbol { HasConstantValue: true } constant)
            return new($"The value '{Plain(value)}' is not a constant of type '{Plain(declaration.Type)}'.");

        var facts = new DeclarationFacts(null) { IsUnmistakable = !declaration.DescendantNodes().Any(IsRedefinable) };
        facts.AddAccessibility(field, statedOnly);
        facts.values.Add("type", constant.Type.ToDisplayString());
        facts.values.Add("name", constant.Name);
        facts.values.Add("value", Primitive(constant.ConstantValue));
        return facts;
    }

    /// <summary>What a <c>DllImport</c> method imports, and how.</summary>
    /// <inheritdoc cref="ReadConstant" path="/param"/>
    internal static DeclarationFacts ReadImport(MemberDeclarationSyntax? node, bool statedOnly)
    {
        if (node is null || node.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
            return new("The declaration was not found or does not parse.");

        var attributes = node.AttributeLists.Where(list => list.Target is null).SelectMany(list => list.Attributes).ToLookup(AttributeName);
        if (attributes["LibraryImport"].Any())
            return new("LibraryImport cannot be compared yet.");
        if (node is not MethodDeclarationSyntax { Body: null, ExpressionBody: null } method || !method.Modifiers.Any(SyntaxKind.ExternKeyword) ||
            attributes["DllImport"].ToArray() is not [{ ArgumentList.Arguments: [{ NameEquals: null, NameColon: null } library, ..] arguments }])
            return new("Only an extern method with one DllImport attribute can be compared.");

        // What a declaration leaves out has a fixed meaning, so stating it changes nothing.
        var options = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["CallingConvention"] = "CallingConvention.Winapi",
            ["CharSet"] = "CharSet.Ansi",
            ["EntryPoint"] = Primitive(method.Identifier.ValueText),
            ["ExactSpelling"] = "false",
            ["PreserveSig"] = "true",
            ["SetLastError"] = "false",
        };
        foreach (AttributeArgumentSyntax argument in arguments.Skip(1))
        {
            if (argument.NameEquals?.Name.Identifier.ValueText is not { } option)
                return new("The arguments of DllImport cannot be read.");
            options[option] = Value(argument.Expression) is "CharSet.None" ? "CharSet.Ansi" : Value(argument.Expression);
        }

        var facts = new DeclarationFacts(null);
        facts.AddAccessibility(method, statedOnly);
        facts.values.Add("name", method.Identifier.ValueText);
        facts.values.Add("library", Value(library.Expression));
        foreach (var (option, value) in options)
            facts.values.Add(char.ToLowerInvariant(option[0]) + option[1..], value);
        string[] others = [.. attributes.Where(group => group.Key != "DllImport").SelectMany(group => group).Select(Attribute).Order(StringComparer.Ordinal)];
        if (others.Length != 0)
            facts.values.Add("attributes", string.Join(' ', others));

        var returned = method.AttributeLists.Where(list => list.Target?.Identifier.ValueText == "return");
        facts.values.Add("return", Slot(returned, default, method.ReturnType));
        for (int index = 0; index < method.ParameterList.Parameters.Count; index++)
        {
            ParameterSyntax parameter = method.ParameterList.Parameters[index];
            facts.values.Add(FormattableString.Invariant($"parameter[{index}]"),
                Slot(parameter.AttributeLists, parameter.Modifiers, parameter.Type));
        }

        return facts;
    }

    private void AddAccessibility(MemberDeclarationSyntax node, bool statedOnly)
    {
        string[] stated = [.. node.Modifiers.Where(modifier => modifier.Kind() is SyntaxKind.PublicKeyword or
            SyntaxKind.InternalKeyword or SyntaxKind.ProtectedKeyword or SyntaxKind.PrivateKeyword)
            .Select(modifier => modifier.Text).Order(StringComparer.Ordinal)];
        if (stated.Length != 0)
            values.Add(Accessibility, string.Join(' ', stated));
        else if (!statedOnly)
            values.Add(Accessibility, node.Parent is InterfaceDeclarationSyntax ? "public" : "private");
    }

    private static bool IsBuiltIn(TypeSyntax type) => type is PredefinedTypeSyntax || IsRedefinable(type);

    private static bool IsRedefinable(SyntaxNode node) => node is IdentifierNameSyntax { Identifier.ValueText: "nint" or "nuint" };

    // Without a name that something else declares, the value is the same wherever the declaration stands.
    private static bool IsSelfContained(ExpressionSyntax expression) => expression switch
    {
        LiteralExpressionSyntax => true,
        ParenthesizedExpressionSyntax inner => IsSelfContained(inner.Expression),
        PrefixUnaryExpressionSyntax unary => IsSelfContained(unary.Operand),
        BinaryExpressionSyntax binary => IsSelfContained(binary.Left) && IsSelfContained(binary.Right),
        ConditionalExpressionSyntax choice => IsSelfContained(choice.Condition) &&
            IsSelfContained(choice.WhenTrue) && IsSelfContained(choice.WhenFalse),
        CastExpressionSyntax cast => IsBuiltIn(cast.Type) && IsSelfContained(cast.Expression),
        CheckedExpressionSyntax check => IsSelfContained(check.Expression),
        DefaultExpressionSyntax value => IsBuiltIn(value.Type),
        SizeOfExpressionSyntax size => IsBuiltIn(size.Type),
        MemberAccessExpressionSyntax { Expression: PredefinedTypeSyntax } => true,
        _ => false,
    };

    private static string Slot(IEnumerable<AttributeListSyntax> attributes, SyntaxTokenList modifiers, TypeSyntax? type) =>
        string.Join(' ', attributes.SelectMany(list => list.Attributes).Select(Attribute).Order(StringComparer.Ordinal)
            .Concat(modifiers.Select(modifier => modifier.Text)).Append(type is null ? "" : Plain(type)));

    private static string Attribute(AttributeSyntax attribute)
    {
        var arguments = attribute.ArgumentList?.Arguments ?? default;
        string[] stated = [.. arguments.Where(argument => argument.NameEquals is null).Select(argument => Value(argument.Expression)),
            .. arguments.Where(argument => argument.NameEquals is not null)
                .Select(argument => $"{argument.NameEquals!.Name.Identifier.ValueText} = {Value(argument.Expression)}").Order(StringComparer.Ordinal)];
        return stated.Length == 0 ? $"[{AttributeName(attribute)}]" : $"[{AttributeName(attribute)}({string.Join(", ", stated)})]";
    }

    internal static string AttributeName(AttributeSyntax attribute)
    {
        const string suffix = "Attribute";
        string name = Plain(attribute.Name);
        return name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.Ordinal) ? name[..^suffix.Length] : name;
    }

    private static string Value(ExpressionSyntax expression) =>
        expression is LiteralExpressionSyntax literal ? Primitive(literal.Token.Value) : Plain(expression);

    private static string Primitive(object? value) =>
        value is null ? "null" : SymbolDisplay.FormatPrimitive(value, quoteStrings: true, useHexadecimalNumbers: false) ?? "null";

    // The same type or enum member, whether its name is qualified, short or a C# keyword.
    private static string Plain(SyntaxNode node)
    {
        string text = node.WithoutTrivia().NormalizeWhitespace().ToFullString().Replace("global::", "", StringComparison.Ordinal);
        text = text.Replace("System.Runtime.InteropServices.", "", StringComparison.Ordinal);
        return FrameworkType.Replace(text, match => Keywords[match.Groups["name"].Value]);
    }

    private static readonly Dictionary<string, string> Keywords = new(StringComparer.Ordinal)
    {
        ["IntPtr"] = "nint", ["UIntPtr"] = "nuint", ["SByte"] = "sbyte", ["Byte"] = "byte", ["Int16"] = "short", ["UInt16"] = "ushort",
        ["Int32"] = "int", ["UInt32"] = "uint", ["Int64"] = "long", ["UInt64"] = "ulong", ["Single"] = "float", ["Double"] = "double",
        ["Boolean"] = "bool", ["Char"] = "char", ["String"] = "string",
    };

    private static readonly Regex FrameworkType = new(
        $@"(?<![\w.])(?:System\.)?(?<name>{string.Join('|', Keywords.Keys)})\b", RegexOptions.CultureInvariant);
}
