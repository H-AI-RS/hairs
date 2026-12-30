// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
    private object? constant;

    private DeclarationFacts(string? problem) => Problem = problem;

    /// <param name="Text">What the declaration says, in one spelling.</param>
    /// <param name="Meaning">
    /// What has to differ for a contradiction. None if a difference cannot be judged here, for example because the
    /// text is a name that other code defines, or because it is not a fact that a reference can settle.
    /// </param>
    private readonly record struct Fact(string Text, string? Meaning = null);

    /// <summary>Why the declaration cannot be compared, or null.</summary>
    internal string? Problem { get; }

    /// <summary>Why some of what the declaration states cannot be judged, or null.</summary>
    internal string? Doubt { get; private set; }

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
                bool contradiction = name == "value" ? !IsSameNumber(expected.constant, actual.constant) : Contradict(name, wanted, found);
                return new Win32PInvoke.Property(name, wanted?.Text == found?.Text ? "passed"
                    : contradiction ? "failed" : "incomplete", wanted?.Text, found?.Text);
            })];

    /// <summary>Reads a constant or, with <paramref name="import"/>, a <c>DllImport</c> method.</summary>
    /// <param name="node">The declaration.</param>
    /// <param name="import">Whether to read an import.</param>
    /// <param name="statedOnly">Leave the accessibility out unless the declaration states one, as for a reference.</param>
    /// <param name="marshallingDoubt">Why it is not certain how .NET passes text and bool here, or null.</param>
    internal static DeclarationFacts Read(MemberDeclarationSyntax? node, bool import, bool statedOnly, string? marshallingDoubt = null) =>
        node is null || node.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            ? new("The declaration does not parse.")
            : import ? ReadImport(node, statedOnly, marshallingDoubt) : ReadConstant(node, statedOnly);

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
        if (Evaluate(text) is not { HasConstantValue: true } constant)
            return new($"The value is not a constant of type {Quote(declaration.Type)}.");
        // The same commit has other line endings on another machine, and the compiler takes them as they are.
        string unix = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (!statedOnly && unix.Contains('\n') && !Equals(Evaluate(unix)?.ConstantValue,
            Evaluate(unix.Replace("\n", "\r\n", StringComparison.Ordinal))?.ConstantValue))
            return new("The value depends on a line break of the file, which Git can change on checkout.");

        var read = new DeclarationFacts(null)
        {
            IsUnmistakable = !declaration.DescendantNodes().Any(IsRedefinable),
            constant = constant.ConstantValue,
        };
        read.AddAccessibility(field, statedOnly);
        read.Add("type", new(constant.Type.ToDisplayString()));
        read.Add("name", new(constant.Name, constant.Name));
        read.Add("value", new(Primitive(constant.ConstantValue)));
        return read;

        static IFieldSymbol? Evaluate(string text)
        {
            SyntaxTree tree = CSharpSyntaxTree.ParseText($"class Constant {{ {text} }}", new CSharpParseOptions(LanguageVersion.Latest));
            return Isolated.AddSyntaxTrees(tree).GetSemanticModel(tree)
                .GetDeclaredSymbol(tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Single()) as IFieldSymbol;
        }
    }

    // What a DllImport method imports, and how.
    private static DeclarationFacts ReadImport(MemberDeclarationSyntax node, bool statedOnly, string? marshallingDoubt)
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
            ["CharSet"] = new("CharSet.Ansi"),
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
                // Both change which names a runtime tries, and an ordinal is no name. What the character set
                // means for text counts where the text is.
                ("ExactSpelling" or "CharSet", _) => new(stated.Text),
                ("EntryPoint", LiteralExpressionSyntax name) => name.Token.ValueText.StartsWith('#') ? new(stated.Text) : new(stated.Text, name.Token.ValueText),
                _ => stated,
            };
        }

        var read = new DeclarationFacts(null);
        read.AddAccessibility(method, statedOnly);
        read.Add("library", library.Expression is LiteralExpressionSyntax { Token.Value: string file }
            ? new(Primitive(file), LibraryName(file)) : Value(library.Expression));
        foreach (var (option, fact) in options)
            read.Add(char.ToLowerInvariant(option[0]) + option[1..], fact);
        read.AddAttributes("attribute", attributes.Where(group => group.Key != "DllImport").SelectMany(group => group));

        string? charSet = marshallingDoubt is null ? options["CharSet"].Text : null;
        read.AddSlot("return", method.AttributeLists.Where(list => list.Target?.Identifier.ValueText == "return"), default, method.ReturnType, charSet);
        var parameters = method.ParameterList.Parameters;
        string count = FormattableString.Invariant($"{parameters.Count}");
        read.Add("parameterCount", new(count, count));
        for (int index = 0; index < parameters.Count; index++)
        {
            read.AddSlot(FormattableString.Invariant($"parameter[{index}]"),
                parameters[index].AttributeLists, parameters[index].Modifiers, parameters[index].Type, charSet);
        }

        if (method.ParameterList.Parameters.Select(parameter => parameter.Type).Append(method.ReturnType)
            .Any(type => type is not null && IsConverted(Plain(WithoutAnnotation(type)))))
            read.Doubt = marshallingDoubt;
        return read;
    }

    private void Add(string name, Fact fact) => facts[name] = fact;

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
            string name = $"{slot}.{group.Key}";
            if (group.Key == "MarshalAs" && group.ToArray() is [{ ArgumentList.Arguments: [{ NameEquals: null } kind, ..] arguments }])
            {
                // Leaving an option out is no contradiction, so each one counts on its own.
                Add(name, Value(kind.Expression));
                foreach (AttributeArgumentSyntax option in arguments.Skip(1))
                    Add($"{name}.{option.NameEquals?.Name.Identifier.ValueText}", Value(option.Expression));
            }
            else
            {
                // What another attribute means is not known here.
                Add(name, new(string.Join(' ', group.Select(Attribute).Order(StringComparer.Ordinal))));
            }
        }
    }

    // Text and bool are not passed as they are in the code.
    private static bool IsConverted(string type) => type.Replace("[]", "", StringComparison.Ordinal) is "string" or "StringBuilder" or "char" or "bool";

    // The return value or a parameter: what crosses the border to native code, and what else its attributes say.
    // Without a character set, it is not certain what happens to text and bool.
    private void AddSlot(string name, IEnumerable<AttributeListSyntax> lists, SyntaxTokenList modifiers, TypeSyntax? type, string? charSet)
    {
        AttributeSyntax[] attributes = [.. lists.SelectMany(list => list.Attributes)];
        AttributeSyntax[] marshalAs = [.. attributes.Where(attribute => AttributeName(attribute) == "MarshalAs")];
        string? unmanaged = marshalAs is [{ ArgumentList.Arguments: [{ NameEquals: null } kind] }] ? Plain(kind.Expression) : null;
        string plain = type is null ? "" : Plain(WithoutAnnotation(type));
        (string Form, string? Storage)? passed = marshalAs.Length != 0 && unmanaged is null || charSet is null && IsConverted(plain) ? null
            : Passed(plain, unmanaged, charSet ?? "");

        string? storage = passed?.Storage;
        if (modifiers.Any(SyntaxKind.OutKeyword))
            storage = "*" + (storage == "1" ? OneByte : storage);
        else if (modifiers.Any(SyntaxKind.RefKeyword) || modifiers.Any(SyntaxKind.InKeyword))
            storage = "*" + storage;
        Add(name, new(string.Join(' ', modifiers.Select(modifier => modifier.Text).Append(plain + passed?.Form)), storage));
        AddAttributes(name, passed is null ? attributes : attributes.Except(marshalAs));
    }

    /// <summary>
    /// Text and arrays without the question mark that allows null, because it changes nothing on the other side. On a
    /// number, it makes another type.
    /// </summary>
    internal static TypeSyntax WithoutAnnotation(TypeSyntax type) =>
        type is NullableTypeSyntax { ElementType: var annotated } && (annotated is ArrayTypeSyntax || Plain(annotated) is "string" or "StringBuilder")
            ? annotated : type;

    // How .NET passes a type: what to add to its name, and its storage. CharSet and MarshalAs decide it together with
    // the type, so "string" can mean three things. Null if MarshalAs says something that is not known for this type.
    private static (string Form, string? Storage)? Passed(string type, string? unmanaged, string charSet)
    {
        if (unmanaged is null && type.EndsWith("[]", StringComparison.Ordinal))
            return Passed(type[..^2], null, charSet) is { } element ? (element.Form, "*" + element.Storage) : null;

        return (type, unmanaged ?? charSet) switch
        {
            ("string" or "StringBuilder", "UnmanagedType.LPWStr" or "UnmanagedType.LPTStr" or "CharSet.Unicode") => (" as UTF-16", "*2"),
            ("string" or "StringBuilder", "UnmanagedType.LPUTF8Str") => (" as UTF-8", "*" + OneByte),
            ("string" or "StringBuilder", "UnmanagedType.LPStr" or "CharSet.Ansi") => (" as ANSI", "*" + OneByte),
            ("char", "UnmanagedType.U2" or "UnmanagedType.I2" or "CharSet.Unicode") => (" as UTF-16", "2"),
            ("char", "UnmanagedType.U1" or "UnmanagedType.I1" or "CharSet.Ansi") => (" as ANSI", OneByte),
            ("bool", "UnmanagedType.U1" or "UnmanagedType.I1") => (" as one byte", OneByte),
            ("bool", _) when unmanaged is null or "UnmanagedType.Bool" => (" as four bytes", "4"),
            _ when unmanaged is null => ("", Storage(type)),
            _ when type != "string" && Storage(type) is { } storage && storage == Unmanaged(unmanaged) => ("", storage),
            _ => null,
        };
    }

    // One byte that is a letter, a bool or a single variable. A byte alone can also be the first of many.
    private const string OneByte = "one byte";

    // The size of a value, whatever its sign, or a star and what the pointer leads to. Nothing behind the
    // star means that the target is unknown. Null if the type itself is.
    private static string? Storage(string type) => type switch
    {
        "sbyte" or "byte" => "1",
        "short" or "ushort" => "2",
        "int" or "uint" => "4",
        "long" or "ulong" => "8",
        "void" or "float" or "double" => type,
        "nint" or "nuint" or "string" or "void*" => "*",
        // Behind a raw pointer, .NET converts nothing.
        "bool*" => "*" + OneByte,
        "char*" => "*2",
        _ when type.StartsWith("delegate*", StringComparison.Ordinal) => "*",
        _ when type.EndsWith('*') => "*" + Storage(type[..^1]),
        _ => null,
    };

    // The storage of what MarshalAs names, if it is a number or text.
    private static string? Unmanaged(string member) => member switch
    {
        "UnmanagedType.I1" or "UnmanagedType.U1" => "1",
        "UnmanagedType.I2" or "UnmanagedType.U2" => "2",
        "UnmanagedType.I4" or "UnmanagedType.U4" or "UnmanagedType.Error" => "4",
        "UnmanagedType.I8" or "UnmanagedType.U8" => "8",
        "UnmanagedType.R4" => "float",
        "UnmanagedType.R8" => "double",
        "UnmanagedType.SysInt" or "UnmanagedType.SysUInt" => "*",
        "UnmanagedType.LPStr" or "UnmanagedType.LPUTF8Str" => "*" + OneByte,
        "UnmanagedType.LPWStr" or "UnmanagedType.LPTStr" => "*2",
        _ => null,
    };

    private static bool Contradict(string name, Fact? expected, Fact? actual) =>
        expected?.Meaning is { } wanted && actual?.Meaning is { } found && !Agree(name, wanted, found);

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
        string wanted = expected[stars..], found = actual[stars..];
        if (stars != 0 && (wanted is "" or "1" || found is "" or "1"))
            return true;
        // Where pointers have eight bytes, a long can hold one.
        return (wanted, found) is ("1", OneByte) or (OneByte, "1") or ("8", ['*', ..]) or (['*', ..], "8");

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

    private static string Attribute(AttributeSyntax attribute)
    {
        var arguments = attribute.ArgumentList?.Arguments ?? default;
        string[] stated = [.. arguments.Where(argument => argument.NameEquals is null).Select(argument => Value(argument.Expression).Text),
            .. arguments.Where(argument => argument.NameEquals is not null)
                .Select(argument => $"{argument.NameEquals!.Name.Identifier.ValueText} = {Value(argument.Expression).Text}").Order(StringComparer.Ordinal)];
        return stated.Length == 0 ? $"[{AttributeName(attribute)}]" : $"[{AttributeName(attribute)}({string.Join(", ", stated)})]";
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
        return InteropMember.IsMatch(text) ? new(text, Unmanaged(text) ?? text) : new(text);
    }

    private static string Primitive(object? value) =>
        value is null ? "null" : SymbolDisplay.FormatPrimitive(value, quoteStrings: true, useHexadecimalNumbers: false) ?? "null";

    // Whether two constants of different types can stand for the same number. The more precise one is rounded. A
    // negative integer can also stand for its bytes: as an int, -1073741819 is what C# makes of 0xC0000005.
    private static bool IsSameNumber(object? expected, object? actual)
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
            null or string or bool => null,
            char character => (ushort)character,
            _ => value,
        };

        static IEnumerable<decimal> Values(object number)
        {
            decimal value = Convert.ToDecimal(number, CultureInfo.InvariantCulture);
            int bits = number switch { sbyte => 8, short => 16, int => 32, long => 64, _ => 0 };
            return value < 0 && bits != 0 ? [value, value + (decimal)(UInt128.One << bits)] : [value];
        }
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
            .Replace("System.Runtime.InteropServices.", "", StringComparison.Ordinal).Replace("System.Text.", "", StringComparison.Ordinal);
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

    // Winapi and Auto stand for something else on each platform.
    private static readonly Regex InteropMember = new(
        @"^(?:CharSet\.(?!Auto$)|CallingConvention\.(?!Winapi$)|UnmanagedType\.)\w+$", RegexOptions.CultureInvariant);
}
