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
/// Finds the method whose slot a constant is, and the interface for an enum of slots. Windows has thousands of methods, so the
/// name of one says little. A draft calls a number wrong only if the code names the interface, and nothing else than the method.
/// Otherwise the number has to fit, or a person has to decide.
/// </summary>
internal sealed partial class Win32PInvoke
{
    /// <summary>What a name in the code says about the interface.</summary>
    /// <param name="Exact">The one that has this name.</param>
    /// <param name="Whole">The one that has this name with an I before it, such as IDXGISwapChain for DXGISwapChainVtbl.</param>
    /// <param name="Similar">All whose names end with it, such as IDirect3DSwapChain9 for SwapChainVtbl.</param>
    /// <param name="IsCertain">Whether the code writes it like the name of an interface. Then no other one can be meant, even if the
    /// metadata does not have it.</param>
    /// <param name="IsOther">Whether it ends like the name of an interface, but the metadata has none that can be meant. So
    /// D3D12DeviceVtbl is for another one than ID3D11Device, but NativeMethodsVtbl says nothing.</param>
    /// <param name="IsWord">Whether it is a single word. Next to one such as Index it says nothing, because ColumnNameIndex is a usual
    /// name.</param>
    private sealed record InterfaceHint(string[] Exact, string[] Whole, string[] Similar, bool IsCertain, bool IsOther, bool IsWord)
    {
        internal string[] Possible(SlotText text) => text.IsForTable || !IsWord ? [.. Exact, .. Similar] : [];
    }

    /// <param name="Comment">The comments of the declaration.</param>
    /// <param name="Heading">The comment above the group that it belongs to.</param>
    /// <param name="IsForTable">Whether a word in the code means nothing else than the table of an interface.</param>
    /// <param name="IsForSlot">Whether there is any word for such a number, which can also mean something else.</param>
    private sealed record SlotText(string Comment, string Heading, bool IsForTable, bool IsForSlot);

    private readonly Dictionary<(MetadataImage Image, string Name), InterfaceHint?> hints = [];

    /// <summary>The comments above a declaration and behind it. Code that is switched off is no comment.</summary>
    internal static string CommentOf(MemberDeclarationSyntax declaration) =>
        string.Join("\n", declaration.GetLeadingTrivia().Concat(declaration.GetTrailingTrivia()).Where(IsComment).Select(trivia => trivia.ToFullString()));

    /// <summary>The comment above a group of fields, for those below the first one. An empty line ends a group.</summary>
    internal string HeadingOf(MemberDeclarationSyntax declaration)
    {
        if (declaration.Parent is not TypeDeclarationSyntax type)
            return "";
        if (headings.Type != type)
            headings = (type, HeadingsIn(type));
        return headings.BySpan.GetValueOrDefault(declaration.SpanStart, "");
    }

    private (TypeDeclarationSyntax? Type, Dictionary<int, string> BySpan) headings = (null, []);

    private static Dictionary<int, string> HeadingsIn(TypeDeclarationSyntax type)
    {
        var headings = new Dictionary<int, string>();
        string heading = "";
        foreach (MemberDeclarationSyntax member in type.Members)
        {
            SyntaxTriviaList above = member.GetLeadingTrivia();
            string comment = string.Join("\n", above.Where(trivia => IsComment(trivia) && !SyntaxFacts.IsDocumentationCommentTrivia(trivia.Kind())).Select(trivia => trivia.ToFullString()));
            if (member is not FieldDeclarationSyntax || comment.Length != 0 || above.SkipWhile(trivia => trivia.IsKind(SyntaxKind.WhitespaceTrivia)).FirstOrDefault().IsKind(SyntaxKind.EndOfLineTrivia))
                heading = "";
            if (heading.Length != 0)
                headings[member.SpanStart] = heading;
            // IDXGISwapChain::Present is only for the field below it.
            if (member is FieldDeclarationSyntax && !MemberInText.Matches(comment).Any(pair => LooksLikeInterface(pair.Groups[1].Value)))
                heading = comment.Length != 0 ? comment : heading;
        }

        return headings;
    }

    private static bool IsComment(SyntaxTrivia trivia) => trivia.Kind() is SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia or
        SyntaxKind.SingleLineDocumentationCommentTrivia or SyntaxKind.MultiLineDocumentationCommentTrivia or SyntaxKind.RegionDirectiveTrivia;

    /// <returns>Null if nothing says that it is a slot, or if Windows has nothing with the name.</returns>
    private NamedPlace? FindSlot(MetadataImage image, Snapshot metadata, NamedValue value, string comment, string heading)
    {
        string[] names = [.. value.Names, value.Enclosing ?? ""];
        bool isForTable = names.Any(name => HasTable.IsMatch(name)) || value.Holds == "enum" && IsInterface(value.Name);
        var text = new SlotText(comment, heading, isForTable, isForTable || names.Any(name => HasSlot.IsMatch(name)) || SlotInText.IsMatch(comment) || SlotInText.IsMatch(heading));
        if (value.Holds == "enum")
            return !text.IsForSlot || value.Members is null ? null : FindTable(image, metadata, value, text);
        return value.Holds is not ("int" or "uint" or "short" or "ushort" or "byte" or "sbyte" or "long" or "ulong" or "nint" or "nuint" or "IntPtr" or "UIntPtr") ? null
            : value.Names.Where(name => text.IsForSlot || MemberName.IsMatch(name) || IsInterface(value.Enclosing ?? "")).Select(name => FindMethod(image, metadata, value, name, text)).FirstOrDefault(place => place is not null);

        // A class or an enum called ID3D11Device can have its slots. But Windows also has an interface called ContextMenu.
        bool IsInterface(string type) => LooksLikeInterface(type) && InterfacesCalled(image, type).Any();
    }

    private NamedPlace? FindMethod(MetadataImage image, Snapshot metadata, NamedValue value, string name, SlotText text)
    {
        if (MethodIn(image, name) is not var (before, spelled))
            return null;

        // Pairs in the comment such as IDXGISwapChain::Present. The metadata does not have every interface, and it has another name
        // for some methods.
        InterfaceHint? own = HintFrom(image, before), around = HintAround(image, value);
        var stated = MemberInText.Matches(text.Comment).Select(pair => (Type: pair.Groups[1].Value, Method: pair.Groups[2].Value)).Where(pair => LooksLikeInterface(pair.Type) || InterfacesCalled(image, pair.Type).Any())
            .Select(pair => InterfacesCalled(image, pair.Type).Select(type => (Type: type, Method: InterfaceNamed(image, type) is { } table ? MethodsCalled(pair.Method, MethodsOf(image, table)).FirstOrDefault() : null)).ToArray()).ToArray();
        bool isElsewhere = stated.Any(places => places.All(place => place.Method is null));

        // What names the interface, the clearest first: the constant, a pair, the class around it, and a comment.
        (string Type, string Method)[] pairs = [.. stated.SelectMany(places => places).Where(place => place.Method is not null && CanMean(image, name, InterfaceNamed(image, place.Type)!, place.Method)).Select(place => (place.Type, place.Method!))];
        (string Type, string Method)[][] named = !text.IsForSlot ? [] :
            [.. Named(own), pairs, .. Named(around), .. isElsewhere ? [] : new[] { text.Comment, text.Heading }.Select(comment => Having(InterfacesIn(image, comment)))];
        (string Type, string Method)[] found = named.FirstOrDefault(places => places.Length != 0) ?? [];
        bool isNamed = found.Length != 0, canAsk = isNamed;
        InterfaceHint[] said = [.. new[] { own, around }.OfType<InterfaceHint>()];
        string[] whole = [.. said.SelectMany(hint => hint.Exact.Concat(hint.Whole))];
        if (!isNamed)
        {
            // A C# interface can also have a constant called MFBYTESTREAM_CAPABILITY_HAS_SLOW_SEEK.
            found = own is { IsCertain: true } ? Having(own.Exact) : around is { IsCertain: true } ? own is null ? Having(around.Exact) : [] : said.Any(hint => hint.IsOther) || isElsewhere || HasUnknownInterface(image, text.Comment + "\n" + text.Heading) ? []
                : said.Select(hint => Having(hint.Possible(text))).FirstOrDefault(places => places.Length != 0)
                ?? (text.IsForTable && said.All(hint => hint.IsWord || hint.Exact.Length + hint.Whole.Length == 0) ? Having(OwnersOf(image, spelled[0]).Where(CanBegin)) : []);
            // StreamVtbl is for IStream rather than for IMFByteStream.
            if (value.Value is not null && NamedValue.IsInteger(value.Value) && found.Where(place => whole.Contains(place.Type) && Fits(place)).ToArray() is [var likely])
                found = [likely];
            // A word such as Index can mean anything.
            canAsk = text.IsForTable || found.Any(place => whole.Contains(place.Type));
        }

        // An interface has the slots of its base, so the base is enough.
        found = [.. found.Distinct().Where(place => !found.Any(other => IsBase(image, other.Type, place.Type) && SlotsIn(other).SequenceEqual(SlotsIn(place))))];
        if (found is not [var (type, member)])
            return canAsk && found.Length != 0 ? Choice(found) : null;
        if (value.Value is null || !NamedValue.IsInteger(value.Value))
            return canAsk ? new(null, [], $"{type}.{member} is of another kind.") : null;
        if (Fits((type, member)))
            return new(new(metadata, type, null, null, member), []);
        // The number can also be that of put_Name for Name, of _Invoke for Vtbl_Invoke, or of IMFMediaBuffer for MediaBufferVtbl.
        (string Type, string Method)[] others = [.. MethodsMeant(image, name, InterfaceNamed(image, type)!).Select(method => (type, method)),
            .. whole.Any(other => other == type || IsBase(image, other, type)) ? Having(said.SelectMany(hint => hint.Similar)) : []];
        // MaxRetryClear in IWidgetVtbl is something else than Clear.
        bool isClear = pairs.Contains((type, member)) || own is not { Exact.Length: 0, Whole.Length: 0, Similar.Length: 0 };
        return !canAsk ? null : others.Any(Fits) ? Choice([(type, member), .. others.Where(Fits)]) : isNamed && isClear ? new(new(metadata, type, null, null, member), [])
            : new(null, [], $"{type}.{member} has the name, but slot {Numbers(SlotsIn((type, member)))}. Add an entry if it is meant.");

        (string Type, string Method)[][] Named(InterfaceHint? hint) => hint is null || !hint.IsCertain && (!text.IsForTable || hint.IsWord) ? [] : [Having(hint.Exact), Having(hint.Whole)];
        int[] SlotsIn((string Type, string Method) place) => SlotsNamed(image, InterfaceNamed(image, place.Type)!, place.Method);
        bool Fits((string Type, string Method) place) => SlotsNamed(image, InterfaceNamed(image, place.Type)!, place.Method, everywhere: true).Any(slot => slot == Whole(value.Value));
        static NamedPlace Choice(IEnumerable<(string Type, string Method)> places) => new(null, [.. places.Select(place => $"{place.Type}.{place.Method}").Distinct().Order(StringComparer.Ordinal)]);

        // DXGI_PRESENT_VTABLE_INDEX is for IDXGISwapChain. But nobody knows what is left of TotalVtableCount.
        bool CanBegin(string type) => own is null || NamesIn(before).Any(rest => Plain(SimpleName(type)).StartsWith("I" + Plain(rest), StringComparison.Ordinal));

        // Those that have the method, or the interfaces that add it to one of them.
        (string Type, string Method)[] Having(IEnumerable<string> types)
        {
            string[] all = [.. types.Distinct().Where(type => InterfaceNamed(image, type) is not null)];
            (string Type, string Method)[] having = [.. From(all)];
            return having.Length != 0 || all.Length == 0 ? having : [.. From(spelled.SelectMany(method => OwnersOf(image, method)).Distinct().Where(owner => InterfaceNamed(image, owner) is not null && all.Any(type => IsBase(image, type, owner))))];
        }

        IEnumerable<(string Type, string Method)> From(IEnumerable<string> types) => types.Select(type => (Type: type, Method: MethodsMeant(image, name, InterfaceNamed(image, type)!).FirstOrDefault()))
            .Where(place => place.Method is not null).Select(place => (place.Type, place.Method!));
    }

    private NamedPlace? FindTable(MetadataImage image, Snapshot metadata, NamedValue value, SlotText text)
    {
        string[] all = [.. value.Members!.Select(member => member.Name).Distinct()];
        string shared = SharedWords(all);
        // Every interface has the methods of IUnknown, so they say nothing if there are others.
        string[] members = [.. all.Where(member => !OwnersWith(member).Any(type => SimpleName(type) == "IUnknown"))];
        members = members.Length == 0 ? all : members;
        InterfaceHint[] said = [.. new[] { HintFrom(image, value.Name), HintAround(image, value) }.OfType<InterfaceHint>()];
        int methods = members.Count(member => !HasCount.IsMatch(member));
        string[] certain = [.. said.Where(hint => hint.IsCertain).SelectMany(hint => hint.Exact), .. InterfacesIn(image, text.Comment)];
        InterfaceHint[] clear = [.. said.Where(hint => text.IsForTable && !hint.IsWord)];
        string[] found = new[] { certain, clear.SelectMany(hint => hint.Exact), clear.SelectMany(hint => hint.Whole) }.Select(Named).FirstOrDefault(best => best.Length != 0) ?? [];
        // ShapeMenuVtbl can also be for IShapeMenu2, if only its numbers fit.
        if (found.Length != 0)
            return Choose(metadata, found.Any(type => certain.Contains(type) || Fits(type)) ? found : [.. found, .. Best(said.SelectMany(hint => hint.Similar), methods).Where(Fits)]);
        if (said.Any(hint => hint.IsCertain) || HasUnknownInterface(image, text.Comment))
            return null;

        // Many interfaces have methods such as Open and Close. So here, every number has to fit.
        string[] similar = [.. said.SelectMany(hint => hint.Possible(text))];
        int most = text.IsForTable ? members.Length / 2 + 1 : Math.Max(1, methods);
        found = similar.Length != 0 ? Best(similar, most) : text.IsForTable ? Best(Owners(), Math.Max(2, most)) : [];
        // Nothing is called D3D10_1Device, but D3D10_1DeviceVtbl has all methods of ID3D10Device1.
        if (said.Any(hint => hint.IsOther))
            found = [.. found.Where(type => all.Length >= InterfaceNamed(image, type)!.Table.Count && Fits(type))];
        if (found is not [var type])
            return found.Length != 0 && text.IsForTable ? Choose(metadata, found) : null;
        return Fits(type) ? Choose(metadata, found) : text.IsForTable ? new(null, [], $"{type} has these methods, but in other slots. Add an entry if it is meant.") : null;

        bool Fits(string type)
        {
            var properties = new List<Property>();
            CompareSlots(image, value.Members!, new(metadata, type, null, null), properties);
            return Overall(properties) != "failed";
        }

        // An interface can be older than a part of its methods, as IDXGISwapChain for Present1.
        string[] Named(IEnumerable<string> types)
        {
            string[] named = [.. types.Distinct().Where(type => InterfaceNamed(image, type) is not null)];
            return named.Length == 0 ? [] : Best([.. named, .. Owners().Where(owner => named.Any(type => IsBase(image, type, owner)))], members.Length / 2 + 1);
        }

        IEnumerable<string> OwnersWith(string member) => OwnersOf(image, member).Concat(OwnersOf(image, member[shared.Length..]));
        string[] Owners() => [.. members.SelectMany(OwnersWith).Distinct().Where(type => InterfaceNamed(image, type) is not null)];

        // Those with most of the members, but no interface that only inherits them.
        string[] Best(IEnumerable<string> types, int atLeast)
        {
            var counts = types.Distinct().Where(type => InterfaceNamed(image, type) is not null).Select(type => (Type: type, Methods: MethodsOf(image, InterfaceNamed(image, type)!)))
                .Select(type => (type.Type, Found: members.Count(member => MethodsMeant(member, shared, type.Methods).Length != 0))).Where(type => type.Found >= atLeast).ToArray();
            string[] best = [.. counts.Where(type => type.Found == counts.Max(other => other.Found)).Select(type => type.Type)];
            return [.. best.Where(type => !best.Any(other => IsBase(image, other, type)))];
        }
    }

    // A class can be called DXGISwapChainVTbl, or like the interface itself.
    private InterfaceHint? HintAround(MetadataImage image, NamedValue value) =>
        value.Enclosing is { } around && (HasSlot.IsMatch(around) || LooksLikeInterface(around)) ? HintFrom(image, around) : null;

    // Null if nothing is left without the words for a slot.
    private InterfaceHint? HintFrom(MetadataImage image, string name)
    {
        if (!hints.TryGetValue((image, name), out InterfaceHint? hint))
        {
            string[] names = [.. NamesIn(name)];
            // Document is an interface, but also a word for anything.
            string[] exact = [.. names.SelectMany(stated => Named(Plain(stated)).Where(type => LooksLikeInterface(SimpleName(type)) || !IsSingleWord(stated)))];
            string[] whole = [.. names.SelectMany(stated => Named("I" + Plain(stated)))];
            string[] similar = [.. names.SelectMany(image.InterfacesEndingWith).Distinct()];
            // There is a ContextMenu, but ContextMenuVtbl is for IContextMenu.
            bool isCertain = names.Any(LooksLikeInterface) || exact.Length != 0 && whole.Length == 0;
            bool isOther = !isCertain && similar.Length == 0 && names.Any(stated => !IsSingleWord(stated) && image.InterfacesEndingWith(LastWord.Match(stated).Value).Any());
            hint = names.Length == 0 ? null : new(exact, isCertain ? [] : whole, isCertain ? [] : similar, isCertain, isOther, names.All(IsSingleWord));
            hints.Add((image, name), hint);
        }

        return hint;

        string[] Named(string plain) => [.. new[] { plain, plain + "W" }.Select(called => image.TypesByName[called].Where(type => IsOfKind(image, type, null))).FirstOrDefault(types => types.Any()) ?? []];
    }

    // The headers also call IShellLinkW just IShellLink.
    private static IEnumerable<string> InterfacesCalled(MetadataImage image, string name) =>
        new[] { name, name + "W" }.Select(called => TypesCalled(image, called, null)).FirstOrDefault(types => types.Any()) ?? [];

    // What is left without the words for a slot, and without those that say nothing. VT_IDXGIResource has one word more.
    private static IEnumerable<string> NamesIn(string name) => new[] { SlotsAround.Replace(name, ""), WordsAround.Replace(name, "") }.Select(rest => rest.Trim('_'))
        .SelectMany(rest => rest.LastIndexOf('_') is > 0 and var last && LooksLikeInterface(rest[(last + 1)..]) ? new[] { rest[(last + 1)..] } : [rest]).Where(rest => rest.Length != 0).Distinct();

    private static IEnumerable<string> InterfacesIn(MetadataImage image, string text) => WordsOf(text).SelectMany(word => InterfacesCalled(image, word));

    private static bool HasUnknownInterface(MetadataImage image, string text) => WordsOf(text).Any(word => LooksLikeInterface(word) && !InterfacesCalled(image, word).Any());

    private bool IsBase(MetadataImage image, string type, string derived) => type != derived && InterfaceNamed(image, derived)!.Bases.Contains(InterfaceNamed(image, type)!);

    private static bool IsSingleWord(string name) => !name.Contains('_') && (name.Count(char.IsUpper) <= 1 || !name.Any(char.IsLower));

    private static bool LooksLikeInterface(string name) => name.Length > 3 && InterfaceName.IsMatch(name);

    private static readonly Regex InterfaceName = new("^I[A-Z][A-Za-z0-9]*[a-z][A-Za-z0-9]*$", RegexOptions.CultureInvariant), VersionAtEnd = new("(?:[0-9]|Ex)+$", RegexOptions.CultureInvariant),
        LastWord = new("[A-Z][a-z]*(?=[0-9]*$)", RegexOptions.CultureInvariant),
        // VT_IDXGIResource_GetSharedHandle
        MemberName = new("^(?:(?i:vt)_)?I[A-Z][A-Za-z0-9]*_[A-Za-z]", RegexOptions.CultureInvariant),
        SlotsAround = new($"^(?:_*(?:{TableWord}|{SlotWord}))+_*|(?:_*{SlotWord})+_*$", RegexOptions.CultureInvariant),
        WordsAround = new($"^(?:_*(?:{TableWord}|{AnyWord}))+_*|(?:_*{AnyWord})+_*$", RegexOptions.CultureInvariant),
        SlotInText = new(@"\b(?:v-?tables?|vtbls?|virtual (?:function |method )?tables?|slots?|ordinals?|index|indexes|indices)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase),
        // ID2D1RenderTarget::SetTransform, IDXGISwapChain->Present or Windows.Win32.Graphics.Dxgi.IDXGISwapChain.Present.
        MemberInText = new("\\b([A-Za-z_][A-Za-z0-9_]*)(?:::|\\.|->)(?=([A-Za-z_][A-Za-z0-9_]*))", RegexOptions.CultureInvariant);
}
