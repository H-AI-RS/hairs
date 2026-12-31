// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Hairs.Cli.Assurance;

/// <summary>
/// The value that one C# declaration gives a name: a constant, a GUID or a handle made of literals, or the members
/// of an enum. It is evaluated on its own, so nothing else in the component can change what it means.
/// </summary>
internal sealed class NamedValue
{
    private const string Supported = "Only constants, enums, and GUIDs or handles made of literals can be compared.";

    private static readonly CSharpCompilation Isolated = CSharpCompilation.Create("constant",
        references: [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
        options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    private NamedValue(string problem) => (Problem, Name) = (problem, "");

    private NamedValue(string name, string? type, object? value) => (Name, Type, Value) = (name, type, value);

    /// <summary>Why the declaration has no value that can be compared, or null.</summary>
    internal string? Problem { get; }

    internal string Name { get; }

    /// <summary>Every name that the declaration gives, also if HAIRS cannot read what it stands for.</summary>
    internal IReadOnlyList<string> Names { get; private set; } = [];

    /// <summary>What the names stand for, also if HAIRS cannot read it: <c>enum</c>, <c>Guid</c> or the type of a constant.</summary>
    internal string? Holds { get; private set; }

    /// <summary>The type around the declaration. Its name can complete the one of a constant, as WM does for CLOSE.</summary>
    internal string? Enclosing { get; private set; }

    /// <summary>What the class around an ID says about it, or its own name: IID is for an interface, CLSID for a class.</summary>
    internal bool? IsForInterface => (Enclosing is null ? null : Win32PInvoke.IsForInterface(Enclosing)) ?? Win32PInvoke.IsForInterface(Name);

    /// <summary>The name with that of the type around it.</summary>
    internal string? Whole => Enclosing is null ? null : Enclosing + Name;

    /// <summary>The type as a C# keyword. For an enum, the type of its members. Null for a GUID, which has only one.</summary>
    internal string? Type { get; }

    /// <summary>The value: a number, text or a <see cref="Guid"/>. Null for an enum, and for the constant <c>null</c>.</summary>
    internal object? Value { get; }

    /// <summary>The members of an enum. One without a value uses something outside the enum.</summary>
    internal IReadOnlyList<(string Name, object? Value)>? Members { get; private init; }

    /// <summary>
    /// Whether nothing elsewhere can change what the declaration means. <c>nint</c>, <c>nuint</c> and <c>Guid</c> are
    /// no keywords, so an alias or a type of that name can stand for something else.
    /// </summary>
    internal bool IsUnmistakable { get; private init; }

    /// <summary>A declaration that does not exist, and why.</summary>
    internal static NamedValue Missing(string problem) => new(problem);

    internal static NamedValue Read(MemberDeclarationSyntax node)
    {
        NamedValue value = ReadAlone(node);
        value.Enclosing = (node.Parent as BaseTypeDeclarationSyntax)?.Identifier.ValueText;
        if (node is EnumDeclarationSyntax type)
            (value.Names, value.Holds) = (new[] { type.Identifier.ValueText }, "enum");
        else if (node is FieldDeclarationSyntax { Declaration: { } field })
            (value.Names, value.Holds) = (field.Variables.Select(variable => variable.Identifier.ValueText).ToArray(), SystemType(field.Type));
        return value;
    }

    private static NamedValue ReadAlone(MemberDeclarationSyntax node) => node switch
    {
        _ when node.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error) => new("The declaration does not parse."),
        FieldDeclarationSyntax field when field.Modifiers.Any(SyntaxKind.ConstKeyword) => ReadConstant(field),
        FieldDeclarationSyntax { Declaration: { Variables: [{ Initializer.Value: { } value } variable] } declaration } field when
            field.Modifiers.Any(SyntaxKind.StaticKeyword) && field.Modifiers.Any(SyntaxKind.ReadOnlyKeyword) => SystemType(declaration.Type) switch
            {
                "Guid" => ReadGuid(value) is { } id ? new(variable.Identifier.ValueText, null, id) : NoLiterals(value),
                "IntPtr" or "nint" => ReadHandle(value) is { } handle ? new(variable.Identifier.ValueText, "nint", handle) : NoLiterals(value),
                "UIntPtr" or "nuint" => ReadHandle(value) is { } handle ? new(variable.Identifier.ValueText, "nuint", handle) : NoLiterals(value),
                _ => new(Supported),
            },
        FieldDeclarationSyntax field when HoldsIdOrHandle(field) && !field.Modifiers.Any(SyntaxKind.ReadOnlyKeyword) => new("The field is not readonly, so its value can change."),
        EnumDeclarationSyntax declaration => ReadEnum(declaration),
        _ => new(Supported),
    };

    /// <summary>Whether a field can stand for a Windows constant that HAIRS cannot read: by its type, or by a name in the style
    /// of Windows, as in HWND_TOPMOST or E_FAIL.</summary>
    internal static bool CanBeFromWindows(FieldDeclarationSyntax field) => HoldsIdOrHandle(field) || field.Modifiers.Any(SyntaxKind.StaticKeyword) &&
        field.Declaration.Variables.Any(variable => char.IsUpper(variable.Identifier.ValueText.FirstOrDefault()) && variable.Identifier.ValueText.Contains('_'));

    private static bool HoldsIdOrHandle(FieldDeclarationSyntax field) => field.Modifiers.Any(SyntaxKind.StaticKeyword) &&
        SystemType(field.Declaration.Type) is "Guid" or "IntPtr" or "UIntPtr" or "nint" or "nuint";

    private static NamedValue NoLiterals(ExpressionSyntax value) => new($"{DeclarationFacts.Quote(value)} is no GUID or handle made of literals.");

    /// <summary>Reads the type, name and value of a constant that depends on nothing but itself.</summary>
    /// <param name="node">The declaration.</param>
    /// <param name="fromFile">Whether the declaration comes from a file, whose line breaks can differ between machines.</param>
    internal static NamedValue ReadConstant(MemberDeclarationSyntax node, bool fromFile = true)
    {
        if (node is not FieldDeclarationSyntax { Declaration: { Variables: [{ Initializer.Value: { } value }] } declaration } field ||
            !field.Modifiers.Any(SyntaxKind.ConstKeyword))
            return new("Only a field that declares one constant can be compared.");
        if (field.AttributeLists.Count != 0)
            return new("A constant with an attribute cannot be compared.");
        if (declaration.Type is not PredefinedTypeSyntax && !IsRedefinable(declaration.Type))
            return new($"The type {DeclarationFacts.Quote(declaration.Type)} is not written as a C# keyword.");
        if (value.DescendantNodesAndSelf().FirstOrDefault(part => !IsSelfContained(part)) is { } other)
            return new($"The value uses {DeclarationFacts.Quote(other)}. Only literals, operators and built-in types can be compared.");

        // Only the tokens count. Comments and directives around them change nothing.
        string text = string.Join(' ', field.DescendantTokens().Select(token => token.Text));
        if (Evaluate(text) is not { HasConstantValue: true } constant)
            return new($"The value is not a constant of type {DeclarationFacts.Quote(declaration.Type)}.");
        // The same commit has other line endings on another machine, and the compiler takes them as they are.
        string unix = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (fromFile && unix.Contains('\n') && !Equals(Evaluate(unix)?.ConstantValue,
            Evaluate(unix.Replace("\n", "\r\n", StringComparison.Ordinal))?.ConstantValue))
            return new("The value depends on a line break of the file, which Git can change on checkout.");

        return new(constant.Name, constant.Type.ToDisplayString(), constant.ConstantValue)
        {
            IsUnmistakable = !declaration.DescendantNodes().Any(IsRedefinable),
        };

        static IFieldSymbol? Evaluate(string text)
        {
            SyntaxTree tree = CSharpSyntaxTree.ParseText($"class Constant {{ {text} }}", new CSharpParseOptions(LanguageVersion.Latest));
            return Isolated.AddSyntaxTrees(tree).GetSemanticModel(tree)
                .GetDeclaredSymbol(tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Single()) as IFieldSymbol;
        }
    }

    // new("..."), new Guid(1, 2, 3, ...), Guid.Parse("...") or Guid.Empty.
    private static object? ReadGuid(ExpressionSyntax value)
    {
        (ExpressionSyntax read, SemanticModel model) = EvaluateAs("Guid", value);
        object?[]? arguments = read switch
        {
            MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Empty" } => [Guid.Empty.ToString()],
            BaseObjectCreationExpressionSyntax { Initializer: null, ArgumentList.Arguments: { Count: > 0 } created } => Constants(created),
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Parse" }, ArgumentList.Arguments: { Count: 1 } parsed } => Constants(parsed),
            _ => null,
        };
        // Only a call that the compiler accepts for System.Guid has a symbol.
        if (arguments is null || model.GetSymbolInfo(read).Symbol?.ContainingType.ToDisplayString() != "System.Guid")
            return null;
        if (arguments is [string text])
            return Guid.TryParse(text, out Guid parsed) ? parsed : null;
        if (arguments.Length != 11 || arguments.Any(argument => argument is null or string))
            return null;

        long[] parts = [.. arguments.Select(argument => Convert.ToInt64(argument, CultureInfo.InvariantCulture))];
        byte[] end = [.. parts.Skip(3).Select(part => (byte)part)];
        return new Guid((uint)parts[0], (ushort)parts[1], (ushort)parts[2], end[0], end[1], end[2], end[3], end[4], end[5], end[6], end[7]);

        // Named arguments can come in another order.
        object?[] Constants(SeparatedSyntaxList<ArgumentSyntax> list) => [.. list.Select(argument =>
            argument.NameColon is null && model.GetConstantValue(argument.Expression) is { HasValue: true } constant ? constant.Value : null)];
    }

    // -1, new(-1), (IntPtr)(-1), unchecked((nint)0x80000001) or IntPtr.Zero. The number behind it is a constant.
    private static object? ReadHandle(ExpressionSyntax value)
    {
        (ExpressionSyntax read, SemanticModel model) = EvaluateAs("IntPtr", value);
        while (true)
        {
            switch (read)
            {
                case ParenthesizedExpressionSyntax inner:
                    read = inner.Expression;
                    continue;
                case CheckedExpressionSyntax inner:
                    read = inner.Expression;
                    continue;
                case CastExpressionSyntax cast when SystemType(cast.Type) is "IntPtr" or "UIntPtr" or "nint" or "nuint":
                    read = cast.Expression;
                    continue;
                case BaseObjectCreationExpressionSyntax { Initializer: null, ArgumentList.Arguments: [{ } argument] } created when
                    created is not ObjectCreationExpressionSyntax { Type: { } type } || SystemType(type) is "IntPtr" or "UIntPtr" or "nint" or "nuint":
                    read = argument.Expression;
                    continue;
                case MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Zero" } zero when SystemType(zero.Expression) is "IntPtr" or "UIntPtr" or "nint" or "nuint":
                    return 0;
                default:
                    return model.GetConstantValue(read) is { HasValue: true, Value: { } number } && IsInteger(number) ? number : null;
            }
        }
    }

    // The initializer again, in a compilation that knows only .NET. A name from the component has no value there.
    private static (ExpressionSyntax Value, SemanticModel Model) EvaluateAs(string type, ExpressionSyntax value)
    {
        string text = string.Join(' ', value.DescendantTokens().Select(token => token.Text));
        SyntaxTree tree = CSharpSyntaxTree.ParseText($"using System; class Constant {{ static readonly {type} Value = {text}; }}",
            new CSharpParseOptions(LanguageVersion.Latest));
        ExpressionSyntax read = tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().First().Initializer!.Value;
        while (read is ParenthesizedExpressionSyntax parenthesized)
            read = parenthesized.Expression;
        return (read, Isolated.AddSyntaxTrees(tree).GetSemanticModel(tree));
    }

    private static NamedValue ReadEnum(EnumDeclarationSyntax declaration)
    {
        // Attributes such as [Flags] do not change a value.
        string members = string.Join(", ", declaration.Members.Select(member => member.Identifier.Text +
            (member.EqualsValue is { } value ? " " + string.Join(' ', value.DescendantTokens().Select(token => token.Text)) : "")));
        SyntaxTree tree = CSharpSyntaxTree.ParseText($"using System; enum {declaration.Identifier.Text} {declaration.BaseList} {{ {members} }}",
            new CSharpParseOptions(LanguageVersion.Latest));
        SemanticModel model = Isolated.AddSyntaxTrees(tree).GetSemanticModel(tree);
        EnumDeclarationSyntax read = tree.GetRoot().DescendantNodes().OfType<EnumDeclarationSyntax>().Single();
        // The compiler takes int where it does not know the type.
        if (read.BaseList is { } storage && model.GetTypeInfo(storage.Types[0].Type).Type is not { SpecialType: not SpecialType.None })
            return new($"The type {DeclarationFacts.Quote(storage.Types[0].Type)} is not a built-in one.");

        INamedTypeSymbol type = model.GetDeclaredSymbol(read)!;
        return new(type.Name, type.EnumUnderlyingType!.ToDisplayString(), null)
        {
            Members = [.. type.GetMembers().OfType<IFieldSymbol>().Select(member => (member.Name, member.HasConstantValue ? member.ConstantValue : null))],
        };
    }

    internal static bool IsInteger(object value) => value is sbyte or byte or short or ushort or int or uint or long or ulong or char;

    /// <summary>
    /// Whether two constants of different types can stand for the same number. The more precise one is rounded. A
    /// negative integer can also stand for its bytes: as an <c>int</c>, -1073741819 is what C# makes of 0xC0000005,
    /// and in 64 bits its sign fills the rest.
    /// </summary>
    internal static bool IsSameNumber(object? expected, object? actual)
    {
        if (Number(expected) is not { } wanted || Number(actual) is not { } found ||
            wanted is float or double && wanted.GetType() == found.GetType())
            return false;
        if (wanted is float || found is float)
            return Convert.ToSingle(wanted, CultureInfo.InvariantCulture) == Convert.ToSingle(found, CultureInfo.InvariantCulture);
        if (wanted is double || found is double)
            return Convert.ToDouble(wanted, CultureInfo.InvariantCulture) == Convert.ToDouble(found, CultureInfo.InvariantCulture);
        return Values(wanted).Intersect(Values(found)).Any();

        static object? Number(object? value) => value switch
        {
            null or string or bool or Guid => null,
            char character => (ushort)character,
            _ => value,
        };

        static IEnumerable<decimal> Values(object number)
        {
            decimal value = Convert.ToDecimal(number, CultureInfo.InvariantCulture);
            int bits = number switch { sbyte => 8, short => 16, int => 32, long => 64, _ => 0 };
            return value < 0 && bits != 0
                ? [value, value + (decimal)(UInt128.One << bits), value + (decimal)(UInt128.One << 64)] : [value];
        }
    }

    // Guid for Guid, System.Guid and global::System.Guid, however they are spaced.
    private static string SystemType(ExpressionSyntax type)
    {
        string text = DeclarationFacts.Join(type);
        return text.StartsWith("global::System.", StringComparison.Ordinal) ? text["global::System.".Length..]
            : text.StartsWith("System.", StringComparison.Ordinal) ? text["System.".Length..] : text;
    }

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
}
