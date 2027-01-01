// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Hairs.Cli.Assurance;

/// <summary>
/// Finds the method whose slot a constant is, and the interface for an enum of slots. Windows has thousands of methods, so the
/// name of one says little. A draft calls a number wrong only if the code writes the name of the interface, and if nothing else is
/// left of the name of the constant. Otherwise the number has to fit, or a person has to decide.
/// </summary>
internal sealed partial class Win32PInvoke
{
    /// <summary>The comments that can say what a constant is for.</summary>
    /// <param name="Own">Those of the declaration.</param>
    /// <param name="Group">The one above the group of constants that it belongs to.</param>
    /// <param name="Class">Those of the class around it.</param>
    internal sealed record Comments(string Own, string Group, string Class)
    {
        internal static readonly Comments None = new("", "", "");

        /// <summary>Those that are for the constant, and not for the whole class.</summary>
        internal string Near { get; } = Own + "\n" + Group;
    }

    /// <summary>How clearly a word in the code says that a number is a slot.</summary>
    private enum SlotWord
    {
        None,

        /// <summary>Index or Ordinal, which are usual for many other things.</summary>
        Index,

        /// <summary>Slot, which needs the name of an interface next to it.</summary>
        Slot,

        /// <summary>VTable, Vtbl and the like, which mean nothing else.</summary>
        Table,
    }

    /// <summary>What a name in the code says about the interface.</summary>
    /// <param name="Name">The name without the words for a slot.</param>
    /// <param name="Exact">The interfaces that have this name.</param>
    /// <param name="Whole">Those that have it with an I before it, such as IDXGISwapChain for DXGISwapChainVtbl.</param>
    /// <param name="Similar">All whose names end with it, such as IDirect3DSwapChain9 for SwapChainVtbl.</param>
    /// <param name="IsWritten">Whether it is written like the name of an interface. Then no other one is meant, even if the metadata
    /// does not have it.</param>
    /// <param name="IsOther">Whether it ends like an interface, but none has the name. So the methods of others say little about
    /// D3D12DeviceVtbl. NativeMethodsVtbl says nothing at all.</param>
    /// <param name="IsWord">Whether it is a single word. Next to Index, it is a usual name, as in ColumnNameIndex.</param>
    private sealed record InterfaceHint(string Name, string[] Exact, string[] Whole, string[] Similar, bool IsWritten, bool IsOther, bool IsWord)
    {
        internal bool IsInterface => !IsWord && Exact.Length + Whole.Length != 0;
    }

    private readonly Dictionary<(MetadataImage Image, string Name), InterfaceHint?> hints = [];

    /// <summary>The comments of a declaration. Code that is switched off is no comment.</summary>
    internal static Comments CommentsOf(MemberDeclarationSyntax declaration)
    {
        return declaration.Parent is not TypeDeclarationSyntax type ? new(Own(declaration), "", "")
            : new(Own(declaration), Headings.GetValue(type, HeadingsIn).GetValueOrDefault(declaration.SpanStart, ""), Own(type));

        static string Own(MemberDeclarationSyntax declared) =>
            string.Join("\n", declared.GetLeadingTrivia().Concat(declared.GetTrailingTrivia()).Where(IsComment).Select(trivia => trivia.ToFullString()));
    }

    private static readonly ConditionalWeakTable<TypeDeclarationSyntax, Dictionary<int, string>> Headings = [];

    // The comment above a group of fields, for those below the first one. An empty line or the end of a region ends a group.
    private static Dictionary<int, string> HeadingsIn(TypeDeclarationSyntax type)
    {
        var headings = new Dictionary<int, string>();
        string heading = "";
        foreach (MemberDeclarationSyntax member in type.Members)
        {
            SyntaxTriviaList above = member.GetLeadingTrivia();
            string comment = string.Join("\n", above.Where(trivia => IsComment(trivia) && !SyntaxFacts.IsDocumentationCommentTrivia(trivia.Kind())).Select(trivia => trivia.ToFullString()));
            if (member is not FieldDeclarationSyntax || comment.Length != 0 || above.Any(trivia => trivia.IsKind(SyntaxKind.EndRegionDirectiveTrivia)) ||
                above.SkipWhile(trivia => trivia.IsKind(SyntaxKind.WhitespaceTrivia)).FirstOrDefault().IsKind(SyntaxKind.EndOfLineTrivia))
                heading = "";
            if (heading.Length != 0)
                headings[member.SpanStart] = heading;
            // IDXGISwapChain::Present is only for the field below it.
            if (member is FieldDeclarationSyntax && !PairsIn(comment).Any())
                heading = comment.Length != 0 ? comment : heading;
        }

        return headings;
    }

    private static bool IsComment(SyntaxTrivia trivia) => trivia.Kind() is SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia or
        SyntaxKind.SingleLineDocumentationCommentTrivia or SyntaxKind.MultiLineDocumentationCommentTrivia or SyntaxKind.RegionDirectiveTrivia;

    /// <returns>Null if nothing says that it is a slot, or if Windows has nothing with the name.</returns>
    private NamedPlace? FindSlot(MetadataImage image, Snapshot metadata, NamedValue value, Comments comments)
    {
        string[] names = [.. value.Names, value.Enclosing ?? ""];
        string every = comments.Near + "\n" + comments.Class;
        // A comment for a whole class can mention tables in general.
        SlotWord word = names.Any(name => HasTable.IsMatch(name)) || HasTable.IsMatch(comments.Near) || TableInText.IsMatch(comments.Near) ? SlotWord.Table
            : names.Any(name => HasSlot.IsMatch(name)) || HasTable.IsMatch(every) || TableInText.IsMatch(every) || SlotInText.IsMatch(every) ? SlotWord.Slot
            : names.Any(name => HasIndex.IsMatch(name)) || IndexInText.IsMatch(every) ? SlotWord.Index : SlotWord.None;
        // An enum or a class called ID3D11Device can have its slots without such a word.
        if (value.Holds == "enum")
            return value.Members is null || word == SlotWord.None && !LooksLikeInterface(value.Name) ? null : FindTable(image, metadata, value, comments, word);
        return value.Holds is not ("int" or "uint" or "short" or "ushort" or "byte" or "sbyte" or "long" or "ulong" or "nint" or "nuint" or "IntPtr" or "UIntPtr") ? null
            : value.Names.Where(name => word != SlotWord.None || MemberName.IsMatch(name) || LooksLikeInterface(value.Enclosing ?? ""))
                .Select(name => new MethodSearch(this, image, metadata, value, name, comments, word).Find()).FirstOrDefault(place => place is not null);
    }

    /// <summary>A method of an interface.</summary>
    private readonly record struct SlotPlace(string Type, string Method);

    /// <summary>
    /// The search for the method whose slot a constant is. Each step returns null if it says nothing, and <see cref="Nowhere"/> if
    /// there is no entry, whatever the next steps would say.
    /// </summary>
    private sealed class MethodSearch(Win32PInvoke win32, MetadataImage image, Snapshot metadata, NamedValue value, string name, Comments comments, SlotWord word)
    {
        private readonly bool isNumber = value.Value is not null && NamedValue.IsInteger(value.Value);

        // The pairs in the comment, such as IDXGISwapChain1::Present1, as they are written, and those that Windows has.
        private readonly (string Type, string Method)[] written = [.. PairsIn(comments.Own, image)];
        private SlotPlace[] pairs = [];

        // The names of methods in the name of the constant, and what else it and the class say.
        private string[] methods = [];
        private InterfaceHint? own;
        private readonly InterfaceHint? around = win32.HintAround(image, value);
        private InterfaceHint[] said = [];
        private bool isCount;

        internal NamedPlace? Find()
        {
            pairs = [.. written.SelectMany(pair => InterfacesCalled(image, pair.Type).Where(type => win32.InterfaceNamed(image, type) is not null)
                .SelectMany(type => MethodsCalled(pair.Method, win32.MethodsOf(image, TableOf(type))).Take(1).Select(method => new SlotPlace(type, method))))];
            SlotPlace[] matching = [.. pairs.Where(pair => win32.CanMean(image, name, TableOf(pair.Type), pair.Method))];
            // The number of slots is no method, unless the comment says so.
            isCount = IsCount(name) && matching.Length == 0;
            if (MethodIn(image, name) is not var (before, names))
                return FromOtherName();

            methods = names;
            own = win32.HintFrom(image, before);
            said = [.. new[] { own, around }.OfType<InterfaceHint>()];
            NamedPlace? place = FromName() ?? FromPairs(matching) ?? FromOtherName() ?? FromUnknownName() ?? FromNearby() ?? FromUnknownInterface() ?? FromNewerInterface() ??
                FromPartOfName() ?? FromClassComment() ?? FromMethodAlone();
            return place == Nowhere ? null : place;
        }

        // IDXGISwapChain_Present_Slot, or DXGISwapChainPresentVtbl.
        private NamedPlace? FromName() => own is null || !own.IsWritten && (word != SlotWord.Table || own.IsWord) ? null
            : First(own.Exact, own.Whole) is { Length: > 0 } places ? Decide(places, canState: word != SlotWord.None, [.. Having(own.Similar).Where(Fits)]) : null;

        // VtblByteStreamRead is for IMFByteStream, also with a comment such as "unlike IStream::Read".
        private NamedPlace? FromPairs(SlotPlace[] matching) => matching.Length == 0 ? null
            : Decide(matching.Any(Explains) ? matching : [.. matching, .. InOtherSlots(Having(own!.Similar), matching)], canState: word >= SlotWord.Slot && !IsCompared.IsMatch(comments.Own));

        // The constant can have a shorter name than the method in the comment, or another one for an overload. Then its number has to fit.
        private NamedPlace? FromOtherName() => word == SlotWord.Table && pairs.Where(Fits).ToArray() is [var place] ? Entry(place) : null;

        // The metadata does not have every interface, and it has other names for some methods. Then a method of another one is wrong.
        private NamedPlace? FromUnknownName() =>
            written.Where(pair => methods.Any(method => Plain(method) == Plain(pair.Method))).Select(pair => pair.Type)
                .Concat(said.Where(hint => hint.IsWritten && !hint.Exact.Any(type => win32.InterfaceNamed(image, type) is not null)).Select(hint => hint.Name)).FirstOrDefault() is { } type ? Missing(type)
            : word == SlotWord.None && (own is not null || around is not { IsWritten: true }) ? Nowhere : null;

        // What stands around the constant, the closest first.
        private NamedPlace? FromNearby()
        {
            // A group can also have constants for something else, so they need a word for a slot in their names.
            bool hasWord = new[] { name, value.Enclosing ?? "" }.Any(text => HasTable.IsMatch(text) || HasSlot.IsMatch(text));
            (SlotPlace[] Places, bool CanState)[] sources =
            [
                (Having(InterfacesIn(image, comments.Own)), word >= SlotWord.Slot && IsOnlyName(comments.Own)),
                around is { IsWritten: true } ? (Having(around.Exact), word != SlotWord.None) : around is { IsWord: false } ? (First(around.Exact, around.Whole), word == SlotWord.Table) : ([], false),
                (Having(InterfacesIn(image, comments.Group)), hasWord && IsOnlyName(comments.Group)),
            ];
            if (sources.FirstOrDefault(source => source.Places.Length != 0) is not { Places: { } closest, CanState: var canState })
                return word == SlotWord.None ? Nowhere : null;

            // VtblPresent does not fit a comment with Present1, and VtblBitmapGetSize does not fit one with ID2D1RenderTarget.
            bool isClear = closest.Any(Explains);
            SlotPlace[] others = [.. InOtherSlots(sources.SelectMany(source => source.Places), closest)], stated = [.. pairs.Where(pair => closest.Any(place => place.Type == pair.Type))];
            return Decide([.. closest, .. stated.Where(pair => methods.Any(method => Plain(pair.Method).StartsWith(Plain(method), StringComparison.Ordinal))), .. isClear ? [] : InOtherSlots(Having(own!.Similar), closest)],
                canState && isClear && others.Length == 0, [.. others, .. stated, .. around is { IsWritten: false } ? Having(around.Similar).Where(Fits) : []]);
        }

        private NamedPlace? FromUnknownInterface() => UnknownIn(image, comments.Near).FirstOrDefault(type => !written.Any(pair => pair.Type == type)) is { } type ? Missing(type) : null;

        // An older interface can stand for the one that adds the method, as IDXGIFactory for IDXGIFactory2.
        private NamedPlace? FromNewerInterface()
        {
            string[] older = [.. InterfacesIn(image, comments.Near), .. around is { IsWord: false } ? around.Exact.Concat(around.Whole) : []];
            SlotPlace[] newer = First(older.SelectMany(type => VersionsOf(image, type)),
                methods.SelectMany(method => OwnersOf(image, method)).Distinct().Where(owner => older.Any(type => !IsGeneral(type) && win32.IsBase(image, type, owner))));
            return newer.Length == 0 ? null : Decide(newer, canState: false);
        }

        // SwapChainVtbl can be for IDXGISwapChain and for IDirect3DSwapChain9.
        private NamedPlace? FromPartOfName()
        {
            foreach (InterfaceHint hint in said.Where(hint => word == SlotWord.Table || !hint.IsWord))
            {
                SlotPlace[] places = Having(hint.Exact.Concat(hint.Similar));
                // StreamVtbl is for IStream rather than for IMFByteStream.
                if (places.Length != 0 && (hint == own || !hint.IsWord || places.Any(Fits)))
                    return Decide(places.Where(place => hint.Whole.Contains(place.Type) && Fits(place)).ToArray() is [var likely] ? [likely] : places, canState: false);
            }

            return around is { IsWritten: true } ? Nowhere : null;
        }

        private NamedPlace? FromClassComment() => Having(InterfacesIn(image, comments.Class)) is { Length: > 0 } places ? Decide(places, canState: false) : null;

        // Nothing but the method is known. DXGI_PRESENT_VTABLE_INDEX is for IDXGISwapChain, but nobody knows what is left of TotalVtableCount.
        private NamedPlace? FromMethodAlone()
        {
            if (word != SlotWord.Table)
                return null;
            string[] owners = [.. OwnersOf(image, methods[0]).Where(type => own is null || IsFor(type, own))], better = around is null ? [] : [.. owners.Where(type => IsFor(type, around))];
            SlotPlace[] places = WithoutDerived(Having(better.Length != 0 || around is { IsInterface: true } ? better : owners));
            return places.Length == 0 || places is [var only] && Fits(only) || better.Length != 0 || said.FirstOrDefault(hint => hint.IsOther) is not { } other ? Decide(places, canState: false)
                : isCount ? null : Question($"No interface is called {other.Name}, but others have the method. Add an entry if one of them is meant.");
        }

        /// <param name="canState">Whether the code is so clear that another number is wrong.</param>
        /// <param name="others">Other places that are possible if the number does not fit.</param>
        private NamedPlace Decide(IEnumerable<SlotPlace> candidates, bool canState, SlotPlace[]? others = null)
        {
            SlotPlace[] places = WithoutDerived(candidates);
            bool canAsk = !isCount && (canState || word != SlotWord.Index) && places.Length != 0;
            if (places is not [var only])
                return canAsk ? Choice(places) : Nowhere;
            if (!isNumber)
                return canAsk ? Question($"{only.Type}.{only.Method} is of another kind.") : Nowhere;
            if (Fits(only))
                return Entry(only);
            // The number can also be that of put_Name for Name, or of _Invoke for Vtbl_Invoke.
            SlotPlace[] possible = [.. win32.MethodsMeant(image, name, TableOf(only.Type)).Select(method => new SlotPlace(only.Type, method)).Where(Fits), .. others ?? []];
            return !canAsk ? Nowhere : possible.Length != 0 ? Choice([only, .. possible]) : canState ? Entry(only)
                : Question($"{only.Type}.{only.Method} has the name, but slot {Numbers(SlotsOf(only))}. Add an entry if it is meant.");
        }

        // Every interface has the methods of IUnknown, also one that the metadata does not have.
        private NamedPlace Missing(string type) => Having(image.TypesByName["IUNKNOWN"]).Where(Fits).ToArray() is [var place] ? Entry(place)
            : word < SlotWord.Slot || isCount ? Nowhere : Question(win32.WithoutInterface(image, type) ?? $"The metadata does not have this method of {type}.");

        private NamedPlace Entry(SlotPlace place) => new(new(metadata, place.Type, null, null, place.Method), []);

        private static NamedPlace Choice(IEnumerable<SlotPlace> places) => new(null, [.. places.Select(place => $"{place.Type}.{place.Method}").Distinct().Order(StringComparer.Ordinal)]);

        private static NamedPlace Question(string text) => new(null, [], text);

        private NativeInterface TableOf(string type) => win32.InterfaceNamed(image, type)!;

        private int[] SlotsOf(SlotPlace place) => SlotsNamed(image, TableOf(place.Type), place.Method);

        private bool Fits(SlotPlace place) => isNumber && SlotsNamed(image, TableOf(place.Type), place.Method, everywhere: true).Any(slot => slot == Whole(value.Value!));

        // Whether nothing else than the interface is left of the name of the constant.
        private bool Explains(SlotPlace place) => own is null || own.Exact.Concat(own.Similar).Contains(place.Type) || IsFor(place.Type, own);

        // The methods that these interfaces have with the name of the constant.
        private SlotPlace[] Having(IEnumerable<string> types) => [.. types.Distinct().Where(type => win32.InterfaceNamed(image, type) is not null)
            .SelectMany(type => win32.MethodsMeant(image, name, TableOf(type)).Take(1).Select(method => new SlotPlace(type, method)))];

        private SlotPlace[] First(params IEnumerable<string>[] groups) => groups.Select(Having).FirstOrDefault(places => places.Length != 0) ?? [];

        private IEnumerable<SlotPlace> InOtherSlots(IEnumerable<SlotPlace> places, SlotPlace[] known) => places.Where(place => !known.Any(one => SlotsOf(one).SequenceEqual(SlotsOf(place))));

        // An interface has the slots of its base, so the base is enough.
        private SlotPlace[] WithoutDerived(IEnumerable<SlotPlace> places) => [.. places.Distinct().Where(place => !places.Any(other => win32.IsBase(image, other.Type, place.Type) && SlotsOf(other).SequenceEqual(SlotsOf(place))))];
    }

    private NamedPlace? FindTable(MetadataImage image, Snapshot metadata, NamedValue value, Comments comments, SlotWord word)
    {
        string[] all = [.. value.Members!.Select(member => member.Name).Distinct()];
        string shared = SharedWords(all);
        // Some members are no method. And every interface has those of IUnknown, so they say nothing if there are others.
        string[] methods = [.. all.Where(member => !IsCount(member) && !IsNone(member))], others = [.. methods.Where(member => !OwnersWith(member).Any(type => SimpleName(type) == "IUnknown"))];
        string[] members = others.Length != 0 ? others : methods;
        if (members.Length == 0)
            return null;

        int most = members.Length / 2 + 1;
        InterfaceHint[] said = [.. new[] { HintFrom(image, value.Name), HintAround(image, value) }.OfType<InterfaceHint>()];
        if (said.FirstOrDefault(hint => hint.IsWritten) is { } written)
            return written.Exact.Any(type => InterfaceNamed(image, type) is not null) ? Found(Best(WithNewer(written.Exact), word == SlotWord.None ? most : 1)) : Missing(written.Name);
        if (Best(WithNewer(InterfacesIn(image, comments.Own)), most) is { Length: > 0 } named)
            return named.Any(Fits) || word >= SlotWord.Slot && IsOnlyName(comments.Own) ? Choose(metadata, named) : InOtherSlots(named);
        if (UnknownIn(image, comments.Own).FirstOrDefault() is { } absent)
            return Missing(absent);

        InterfaceHint[] clear = [.. said.Where(hint => word == SlotWord.Table && !hint.IsWord)];
        string[] found = new[] { clear.SelectMany(hint => hint.Exact), clear.SelectMany(hint => hint.Whole) }.Select(types => Best(WithNewer(types), most)).FirstOrDefault(best => best.Length != 0) ?? [];
        // ShapeMenuVtbl can also be for IShapeMenu2, if only its numbers fit.
        if (found.Length != 0)
            return Choose(metadata, found.Any(Fits) ? found : [.. found, .. Best(clear.SelectMany(hint => hint.Similar), members.Length).Where(Fits)]);

        // Many interfaces have methods such as Open and Close. So here, every number has to fit.
        string[] similar = [.. said.Where(hint => word == SlotWord.Table || !hint.IsWord).SelectMany(hint => hint.Exact.Concat(hint.Similar))];
        found = Best(similar, word == SlotWord.Table ? most : members.Length);
        if (word == SlotWord.Table && !found.Any(Fits) && !said.Any(hint => !hint.IsWord && hint.Similar.Length != 0))
            found = Best(Owners(), Math.Max(2, most));
        if (found.Where(Fits).ToArray() is [var only] && (found.Length == 1 || said.Any(hint => hint.Whole.Contains(only))))
            return Found([only]);
        return found.Length != 0 && word >= SlotWord.Slot && said.FirstOrDefault(hint => hint.IsOther) is { } none
            ? new(null, [], $"No interface is called {none.Name}, but others have these methods. Add an entry if one of them is meant.") : InOtherSlots(found);

        NamedPlace? Found(string[] types) => types.Length == 0 ? null : Choose(metadata, types);
        NamedPlace? InOtherSlots(string[] types) => word < SlotWord.Slot ? null : types is [var type] ? new(null, [], $"{type} has these methods, but in other slots. Add an entry if it is meant.") : Found(types);
        NamedPlace? Missing(string type) => word < SlotWord.Slot ? null : new(null, [], WithoutInterface(image, type));
        IEnumerable<string> OwnersWith(string member) => OwnersOf(image, member).Concat(OwnersOf(image, member[shared.Length..]));
        IEnumerable<string> Owners() => members.SelectMany(OwnersWith).Distinct();
        // An interface can be older than a part of its methods, as IDXGISwapChain for Present1.
        IEnumerable<string> WithNewer(IEnumerable<string> types) => types.SelectMany(type => VersionsOf(image, type).Where(other => other == type || IsBase(image, type, other)));

        bool Fits(string type)
        {
            var properties = new List<Property>();
            CompareSlots(image, value.Members!, new(metadata, type, null, null), properties);
            return Overall(properties) != "failed";
        }

        // Those with most of the members, but no interface that only inherits them.
        string[] Best(IEnumerable<string> types, int atLeast)
        {
            var counts = types.Distinct().Where(type => InterfaceNamed(image, type) is not null).Select(type => (Type: type, Methods: MethodsOf(image, InterfaceNamed(image, type)!)))
                .Select(type => (type.Type, Found: members.Count(member => MethodsMeant(member, shared, type.Methods).Length != 0))).Where(type => type.Found >= atLeast).ToArray();
            string[] best = [.. counts.Where(type => type.Found == counts.Max(other => other.Found)).Select(type => type.Type)];
            return [.. best.Where(type => !best.Any(other => IsBase(image, other, type)))];
        }
    }

    // Null if the metadata has the interface.
    private string? WithoutInterface(MetadataImage image, string type) => InterfacesCalled(image, type).FirstOrDefault() is not { } known ? $"The metadata has no interface {type}."
        : InterfaceNamed(image, known) is null ? WithoutBases(known) : null;

    // A class can be called DXGISwapChainVTbl, or like the interface itself.
    private InterfaceHint? HintAround(MetadataImage image, NamedValue value) =>
        value.Enclosing is { } around && (HasAny.IsMatch(around) || LooksLikeInterface(around)) ? HintFrom(image, around) : null;

    // Null if nothing is left without the words for a slot.
    private InterfaceHint? HintFrom(MetadataImage image, string name)
    {
        if (!hints.TryGetValue((image, name), out InterfaceHint? hint))
        {
            string[] names = [.. NamesIn(name)];
            // Document is an interface, but also a word for anything.
            string[] exact = [.. names.SelectMany(stated => Named(Plain(stated)).Where(type => LooksLikeInterface(SimpleName(type)) || !IsSingleWord(stated)))];
            string[] whole = [.. names.SelectMany(stated => Named("I" + Plain(stated)))];
            bool isWritten = names.Concat(exact.Select(type => SimpleName(type).Replace("_", "", StringComparison.Ordinal))).Any(LooksLikeInterface);
            string[] similar = isWritten ? [] : [.. names.SelectMany(image.InterfacesEndingWith).Distinct()];
            bool isOther = !isWritten && similar.Length == 0 && names.Any(stated => !IsSingleWord(stated) && LastWord.Match(stated) is { Success: true } last && image.InterfacesEndingWith(last.Value).Any());
            hint = names.Length == 0 ? null : new(names.FirstOrDefault(LooksLikeInterface) ?? names[0], exact, isWritten ? [] : whole, similar, isWritten, isOther, names.All(IsSingleWord));
            hints.Add((image, name), hint);
        }

        return hint;

        string[] Named(string plain) => [.. new[] { plain, plain + "W" }.Select(called => image.TypesByName[called].Where(type => IsOfKind(image, type, null))).FirstOrDefault(types => types.Any()) ?? []];
    }

    // DXGIVtbl is for the interfaces that begin with IDXGI, and Direct3D9Vtbl for those in the namespace Direct3D9.
    private static bool IsFor(string type, InterfaceHint hint) => Plain(SimpleName(type)).StartsWith("I" + Plain(hint.Name), StringComparison.Ordinal) ||
        type.Split('.') is [.., var place, _] && Plain(place) == Plain(hint.Name);

    // The headers also call IShellLinkW just IShellLink.
    private static IEnumerable<string> InterfacesCalled(MetadataImage image, string name) =>
        new[] { name, name + "W" }.Select(called => TypesCalled(image, called, null)).FirstOrDefault(types => types.Any()) ?? [];

    // What is left without the words for a slot, and without those that say nothing. VT_IDXGIResource has one word more.
    private static IEnumerable<string> NamesIn(string name) => new[] { SlotsAround.Replace(name, ""), WordsAround.Replace(name, "") }.Select(rest => rest.Trim('_'))
        .SelectMany(rest => rest.LastIndexOf('_') is > 0 and var last && LooksLikeInterface(rest[(last + 1)..]) ? new[] { rest[(last + 1)..] } : [rest]).Where(rest => rest.Length != 0).Distinct();

    // In a comment, only such a name is for an interface. Windows also has some that are called Frame, Property or Column.
    private static IEnumerable<string> InterfacesIn(MetadataImage image, string text) => WordsOf(text).Select(WithoutTable).Where(LooksLikeInterface).SelectMany(word => InterfacesCalled(image, word));

    // Those that the metadata does not have. IDisposable and others are from .NET, so they say nothing.
    private static IEnumerable<string> UnknownIn(MetadataImage image, string text) => WordsOf(text).Select(WithoutTable)
        .Where(word => LooksLikeInterface(word) && !InterfacesCalled(image, word).Any() && !FrameworkInterfaces.Contains(word));

    private static readonly HashSet<string> FrameworkInterfaces = [.. typeof(object).Assembly.GetExportedTypes().Where(type => type.IsInterface).Select(type => type.Name.Split('`')[0])];

    // Whether a comment has nothing but the names of interfaces, as in "// The slots of ID2D1RenderTarget".
    private static bool IsOnlyName(string comment) => WordsOf(comment).Select(WithoutTable).All(word => LooksLikeInterface(word) || word.Length == 0 || PlainWords.Contains(word, StringComparer.OrdinalIgnoreCase));

    private static readonly string[] PlainWords = ["summary", "para", "remarks", "see", "cref", "c", "region", "Windows", "Win32", "the", "a", "of", "in", "for", "from", "vtable", "virtual", "table", "slot", "slots", "index", "indexes",
        "indices", "ordinal", "ordinals", "number", "numbers", "method", "methods", "function", "functions", "interface", "COM", "and", "own", "base", "inherits", "inherited", "derived"];

    // Column.Name can be anything in C#. But only C++ writes DWebBrowserEvents2::Invoke.
    private static IEnumerable<(string Type, string Method)> PairsIn(string text, MetadataImage? image = null) => MemberInText.Matches(text)
        .Select(pair => (Type: WithoutTable(pair.Groups[1].Value), Method: pair.Groups[2].Value, IsNative: !pair.Value.EndsWith('.')))
        .Where(pair => LooksLikeInterface(pair.Type) || pair.IsNative && image is not null && InterfacesCalled(image, pair.Type).Any()).Select(pair => (pair.Type, pair.Method)).Distinct();

    // In the headers, IDXGISwapChainVtbl is the name of the table.
    private static string WithoutTable(string word) => TableAtEnd.Replace(word, "");

    // All versions of an interface, such as IDXGIFactory2 for IDXGIFactory.
    private static IEnumerable<string> VersionsOf(MetadataImage image, string type) => VersionAtEnd.Replace(SimpleName(type), "") is var name
        ? image.InterfacesEndingWith(name).Where(other => VersionAtEnd.Replace(SimpleName(other), "").Equals(name, StringComparison.OrdinalIgnoreCase)) : [];

    // Every interface or many of them are derived from these.
    private static bool IsGeneral(string type) => SimpleName(type) is "IUnknown" or "IDispatch" or "IInspectable";

    private bool IsBase(MetadataImage image, string type, string derived) => type != derived && InterfaceNamed(image, type) is { } native && InterfaceNamed(image, derived) is { } other && other.Bases.Contains(native);

    private static bool IsSingleWord(string name) => !name.Contains('_') && (name.Count(char.IsUpper) <= 1 || !name.Any(char.IsLower));

    // IStream and IDXGIFactory, but not IIDs.
    private static bool LooksLikeInterface(string name) => name.Length > 3 && InterfaceName.IsMatch(name);

    private static readonly Regex InterfaceName = new("^I(?![A-Z]+s$)[A-Z][A-Za-z0-9]*[a-z][A-Za-z0-9]*$", RegexOptions.CultureInvariant), VersionAtEnd = new("(?:[0-9]|Ex)+$", RegexOptions.CultureInvariant),
        LastWord = new("[A-Z][a-z]{2,}(?=[0-9]*$)", RegexOptions.CultureInvariant),
        // VT_IDXGIResource_GetSharedHandle
        MemberName = new("^(?:(?i:vt)_)?I[A-Z][A-Za-z0-9]*_[A-Za-z]", RegexOptions.CultureInvariant),
        HasAny = new(SlotWords, RegexOptions.CultureInvariant), TableAtEnd = new($"_*{TableWord}$", RegexOptions.CultureInvariant),
        SlotsAround = new($"^(?:_*(?:{SlotWords}|{TableWord}))+_*|(?:_*{SlotWords})+_*$", RegexOptions.CultureInvariant),
        WordsAround = new($"^(?:_*(?:{AnyWord}|{TableWord}))+_*|(?:_*{AnyWord})+_*$", RegexOptions.CultureInvariant),
        TableInText = new(@"\b(?:v-tables?|virtual (?:function |method )?tables?)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase),
        SlotInText = new(@"\bslots?\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase),
        IndexInText = new(@"\b(?:ordinals?|index|indexes|indices)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase),
        IsCompared = new(@"\b(?:unlike|like|not|instead|similar|than)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase),
        // ID2D1RenderTarget::SetTransform, IDXGISwapChain->Present or Windows.Win32.Graphics.Dxgi.IDXGISwapChain.Present.
        MemberInText = new("\\b([A-Za-z_][A-Za-z0-9_]*)(?:::|\\.|->)(?=([A-Za-z_][A-Za-z0-9_]*))", RegexOptions.CultureInvariant);
}
