// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hairs.Cli.Assurance;

/// <summary>
/// Constants and enums for code that calls a COM method by its number. Each number is the slot of a method in the table of its
/// interface.
/// </summary>
internal sealed partial class Win32PInvoke
{
    // Adds the name and the number of a constant, and returns what a person has to look at.
    private string? CompareSlot(MetadataImage image, NamedValue value, string type, string member, List<Property> properties)
    {
        if (InterfaceNamed(image, type) is not { } table)
            return WithoutBases(type);
        int[] slots = SlotsNamed(image, table, member);
        if (slots.Length == 0)
            return WithoutMethod(table, member);

        string method = image.Reader.GetString(table.Table[slots[0]].Name);
        string? doubt = CanMean(image, value.Name, table, method) ? null : OtherName(value.Name, method);
        properties.Add(new Property("name", doubt is null ? "passed" : "incomplete", method, value.Name));
        Comparison comparison = CompareNumber(image, table, member, slots, value.Value);
        properties.Add(new Property("value", comparison.Result, Numbers(slots), Shown(value.Value), comparison.Result == "failed" ? comparison.Reason : null));
        return doubt ?? comparison.Reason;
    }

    // Adds every member of an enum, and returns what a person has to look at.
    private string? CompareSlots(MetadataImage image, IReadOnlyList<(string Name, object? Value)> members, Reference reference, List<Property> properties)
    {
        if (InterfaceNamed(image, reference.MetadataType!) is not { } table)
            return WithoutBases(reference.MetadataType!);

        string? doubt = AddMissing(members, reference, properties);
        ILookup<string, string> methods = MethodsOf(image, table);
        string shared = SharedWords([.. members.Select(member => member.Name)]);
        var unknown = new List<string>();
        foreach (var (name, value) in members)
        {
            string? shown = value is null ? null : Shown(value), named = reference.Members?.GetValueOrDefault(name), called = MethodOf(name, shared, methods);
            if ((named ?? called) is not { } target)
            {
                unknown.Add(name);
                properties.Add(new Property("member." + name, "incomplete", null, shown));
                continue;
            }

            int[] slots = SlotsNamed(image, table, target);
            string method = slots.Length == 0 ? target : image.Reader.GetString(table.Table[slots[0]].Name);
            Comparison comparison = slots.Length == 0 ? Undecided(WithoutMethod(table, target)) : value is null ? Undecided(FromOutside(name)) : CompareNumber(image, table, target, slots, value);
            if (comparison.Result == "passed" && called != method && !IsOverload(name, method, methods))
                comparison = Undecided(OtherName(name, method));
            if (comparison.Result == "incomplete")
                doubt ??= comparison.Reason;
            properties.Add(new Property("member." + name, comparison.Result, slots.Length == 0 ? null : $"{Numbers(slots)} ({method})", shown, comparison.Result == "failed" ? comparison.Reason : null));
        }

        return doubt ?? WithoutCounterpart(unknown);
    }

    // With a wrong number, the code calls another method, or it reads behind the table. If several methods have the name, a person
    // has to say which one is meant.
    private static Comparison CompareNumber(MetadataImage image, NativeInterface type, string member, int[] slots, object? value)
    {
        if (value is null || !NamedValue.IsInteger(value))
            return Undecided("The slot of a method is a whole number.");
        decimal number = Whole(value);
        if (number < 0 || number >= type.Table.Count)
            return new("failed", FormattableString.Invariant($"{type.Name} has only the slots 0 to {type.Table.Count - 1}."));
        int slot = (int)number;
        int[] all = SlotsNamed(image, type, member, everywhere: true);
        return !all.Contains(slot) ? new("failed", FormattableString.Invariant($"Slot {slot} of {type.Name} is {image.Reader.GetString(type.Table[slot].Name)}."))
            : slots is [var only] && only == slot ? Same : Undecided(SeveralMethods(type, member, all));
    }

    // The slots that a name stands for. An interface can have a method of its own with the name of one in its base.
    private static int[] SlotsNamed(MetadataImage image, NativeInterface type, string member, bool everywhere = false)
    {
        int[] slots = SlotName.Match(member) is { Success: true } stated
            ? [.. Enumerable.Range(0, type.Table.Count).Where(slot => FormattableString.Invariant($"{slot}") == stated.Groups[1].Value)]
            : [.. Enumerable.Range(0, type.Table.Count).Where(slot => image.Reader.StringComparer.Equals(type.Table[slot].Name, member))];
        int first = type.Bases.FirstOrDefault()?.Table.Count ?? 0;
        return !everywhere && slots.Any(slot => slot >= first) ? [.. slots.Where(slot => slot >= first)] : slots;
    }

    private static string Numbers(int[] slots) => string.Join(" or ", slots.Select(slot => FormattableString.Invariant($"{slot}")));

    private static string WithoutBases(string type) => $"The metadata does not have the interface {type} with all of its bases.";

    private static string WithoutMethod(NativeInterface type, string member) => $"{type.Name} has no method {member}.";

    private static string SeveralMethods(NativeInterface type, string member, int[] slots) => $"{type.Name} has several methods with the name {member}. " +
        $"Name one of them by its slot: {string.Join(" or ", slots.Select(slot => FormattableString.Invariant($"slot[{slot}]")))}.";

    // The names of the methods in a table, without underscores and case. An overload has its name twice.
    private static ILookup<string, string> MethodsOf(MetadataImage image, NativeInterface type) =>
        type.Table.Select(method => image.Reader.GetString(method.Name)).ToLookup(Plain, StringComparer.Ordinal);

    // The method with a name in C#, or null. Two methods can differ only in an underscore, and one at the start is never left out.
    private static string? MethodCalled(string name, ILookup<string, string> methods)
    {
        foreach (var (spelling, isOverload) in Spellings(name))
        {
            string[] same = [.. methods[Plain(spelling)].Where(method => method.StartsWith('_') || !spelling.StartsWith('_'))];
            if (same.Length > (isOverload ? 1 : 0) && (same.Contains(spelling) || same.Distinct().Count() == 1))
                return same.Contains(spelling) ? spelling : same[0];
        }

        return null;
    }

    // The members of an enum can begin with the same words, such as the name of the interface.
    private static string? MethodOf(string member, string shared, ILookup<string, string> methods) =>
        MethodCalled(member, methods) ?? (shared.Length == 0 ? null : MethodCalled(member[shared.Length..], methods));

    // The name as it is, GetObject for GetObjectW, because the headers add that letter, and CreateBitmap for CreateBitmap1, if
    // there are two of them.
    private static IEnumerable<(string Name, bool IsOverload)> Spellings(string method)
    {
        yield return (method, false);
        if (method.Length > 1 && method.EndsWith('W'))
            yield return (method[..^1], false);
        if (method.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9') is { Length: > 0 } rest && rest != method)
            yield return (rest, true);
    }

    // The name in a C# name that any method of Windows has, and what is before it. VtblNotifyRelease is not Release, although that
    // is a method as well.
    private static (string Before, string Method)? MethodIn(MetadataImage image, string name) => PartsOf(name)
        .Where(part => Spellings(part.Method).Any(spelling => image.MethodsByName[Plain(spelling.Name)].Any())).Select(part => ((string, string)?)part).FirstOrDefault();

    private static bool CanMean(MetadataImage image, string name, NativeInterface type, string method) => MethodsOf(image, type) is var methods &&
        (IsOverload(name, method, methods) || MethodIn(image, name) is var (_, called) && MethodCalled(called, methods) == method);

    // The second of two methods called Set can be SetFloat in C#.
    private static bool IsOverload(string name, string method, ILookup<string, string> methods) =>
        methods[Plain(method)].Count(other => other == method) > 1 && PartsOf(name).Any(part => Plain(part.Method).StartsWith(Plain(method), StringComparison.Ordinal));

    // Where a C# name can have the name of a method, and what is before it: at the end, as in VtblPresent, or before words as in
    // PresentIndex. The longest one comes first, but an underscore shows best where it begins, as in IThingNotify_Release.
    private static IEnumerable<(string Before, string Method)> PartsOf(string name)
    {
        var ends = new List<int> { name.Length };
        while (WordAtEnd.Match(name[..ends[^1]]) is { Success: true, Index: > 0 and var end })
            ends.Add(end);
        // Vtblget_Name has no capital letter where the method begins.
        int first = TableAtStart.Match(name).Length;
        return Enumerable.Range(0, name.Length).Where(start => start == first || IsWordStart(name, start)).OrderBy(start => start == 0 || start == first || name[start - 1] == '_' ? 0 : 1)
            .SelectMany(start => ends.Where(end => end > start).Select(end => (name[..start], name[start..end])));
    }

    // Words for such a number. Those for the table mean nothing else, and some say nothing at all.
    private const string TableWord = "(?:(?<![A-Za-z])v|V)(?i:table|tbl|ftable|ftbl)",
        SlotWord = "(?:" + TableWord + "|(?:(?<![A-Za-z])s|S)(?i:lot)|(?:(?<![A-Za-z])o|O)(?i:rdinal)|(?:(?<![A-Za-z])i|I)(?i:ndex|ndice|ndexe))(?i:s)?(?![a-z])",
        AnyWord = "(?:" + SlotWord + "|(?:(?<![A-Za-z])[mf]|[MF])(?i:ethod|unction)(?i:s)?(?![a-z]))";

    private static readonly Regex HasTable = new(TableWord, RegexOptions.CultureInvariant), HasSlot = new(SlotWord, RegexOptions.CultureInvariant),
        TableAtStart = new($"^_*{TableWord}_*", RegexOptions.CultureInvariant), WordAtEnd = new($"_*{AnyWord}_*$", RegexOptions.CultureInvariant),
        SlotsAround = new($"^(?:_*(?:{TableWord}|{SlotWord})_*)+|(?:_*{SlotWord}_*)+$", RegexOptions.CultureInvariant),
        WordsAround = new($"^(?:_*(?:{TableWord}|{AnyWord})_*)+|(?:_*{AnyWord}_*)+$", RegexOptions.CultureInvariant),
        SlotInText = new(@"\b(?:v-?tables?|vtbls?|virtual (?:function |method )?tables?|slots?|ordinals?|index|indexes|indices)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    // ID2D1RenderTarget::SetTransform, IDXGISwapChain->Present or Windows.Win32.Graphics.Dxgi.IDXGISwapChain.Present.
    private static readonly Regex MemberInText = new("([A-Za-z_][A-Za-z0-9_]*)(?:::|\\.|->)(?=([A-Za-z_][A-Za-z0-9_]*))", RegexOptions.CultureInvariant);

    // Whether it can only be about the table of an interface, as VtblPresent and the members of DXGISwapChainVTbl.
    private static bool IsForTable(NamedValue value) => value.Names.Append(value.Enclosing ?? "").Any(name => HasTable.IsMatch(name));

    /// <summary>
    /// Finds the method whose slot a constant is, or the interface for an enum of slots. The names or a comment have to say that
    /// they are slots. Null if nothing is found.
    /// </summary>
    /// <param name="comment">What is written above the declaration, and behind it.</param>
    /// <param name="isSure">Whether only what can mean nothing else counts: a word such as Vtbl, the name of an interface, or the
    /// method in the comment.</param>
    private NamedPlace? FindSlot(MetadataImage image, Snapshot metadata, NamedValue value, string comment, bool isSure)
    {
        // An enum called IDXGISwapChain can only be for its methods.
        bool isForTable = IsForTable(value) || TypesCalled(image, value.Holds == "enum" ? value.Name : value.Enclosing ?? "", null).Any();
        if (!isForTable && !value.Names.Append(value.Enclosing ?? "").Any(name => HasSlot.IsMatch(name)) && !SlotInText.IsMatch(comment))
            return null;
        if (value.Holds == "enum")
            return isSure && !isForTable || value.Members is not { } members ? null : FindTable(image, metadata, value, [.. members.Select(member => member.Name)], comment, isForTable);
        return value.Holds is not ("int" or "uint" or "short" or "ushort" or "byte" or "sbyte" or "long" or "ulong" or "nint" or "nuint" or "IntPtr" or "UIntPtr") ? null
            : value.Names.Select(name => FindMethod(image, metadata, value, name, comment, isSure && !isForTable)).FirstOrDefault(place => place is not null);
    }

    private NamedPlace? FindMethod(MetadataImage image, Snapshot metadata, NamedValue value, string name, string comment, bool onlyComment)
    {
        // The comment of a constant often names its method. The metadata may have another name for it.
        var stated = MemberInText.Matches(comment).SelectMany(pair => TypesCalled(image, pair.Groups[1].Value, null).Where(type => InterfaceNamed(image, type) is not null).Select(type => (Type: type, Method: MethodFrom(type, pair.Groups[2].Value)))).ToArray();
        (string Type, string Method)[] found = [.. stated.Where(place => place.Method is not null && CanMean(image, name, InterfaceNamed(image, place.Type)!, place.Method)).Select(place => (place.Type, place.Method!))];
        string? doubt = null;
        if (found.Length == 0 && !onlyComment && !stated.Any(place => place.Method is null) && MethodIn(image, name) is var (before, method))
        {
            // The comment, the name or the class around it can also name only the interface, as in VtblBitmap1Map.
            string around = value.Enclosing ?? "";
            found = new[]
            {
                WordsOf(comment).SelectMany(word => TypesCalled(image, word, null)), InterfacesLike(image, before),
                HasSlot.IsMatch(around) ? InterfacesLike(image, around) : TypesCalled(image, around, null),
            }.Select(types => From(types, method)).FirstOrDefault(places => places.Length != 0) ?? [];
            // If there is only the method, whoever declares that one can be meant. But every interface has those of IUnknown.
            if (found.Length == 0 && IsForTable(value))
            {
                found = From(Spellings(method).SelectMany(spelling => image.MethodsByName[Plain(spelling.Name)]).Select(owner => owner.Type), method);
                if (Plain(WordsAround.Replace(before, "")).Length != 0)
                    doubt = "has only a part of the name";
                else if (found.FirstOrDefault(place => SimpleName(place.Type) == "IUnknown") is { Type: not null } root)
                    found = [root];
                else if (IsWord(method))
                    doubt = "has the name, but a single word can also mean something else";
            }
        }

        // An interface has the slots of its base, so the base is enough.
        found = [.. found.Distinct().Where(place => !found.Any(other => IsBase(image, other.Type, place.Type) && SlotsIn(other).SequenceEqual(SlotsIn(place))))];
        return found switch
        {
            [] => null,
            [var (type, member)] when value.Value is null || !NamedValue.IsInteger(value.Value) => new(null, [], $"{type}.{member} is of another kind."),
            [var (type, member)] => doubt is null ? new(new(metadata, type, null, null, member), []) : new(null, [], $"{type}.{member} {doubt}. Add an entry if it is meant."),
            _ => new(null, [.. found.Select(place => $"{place.Type}.{place.Method}").Order(StringComparer.Ordinal)]),
        };

        string? MethodFrom(string type, string method) => InterfaceNamed(image, type) is { } table ? MethodCalled(method, MethodsOf(image, table)) : null;
        int[] SlotsIn((string Type, string Method) place) => SlotsNamed(image, InterfaceNamed(image, place.Type)!, place.Method);
        (string Type, string Method)[] From(IEnumerable<string> types, string method) => [.. types.Distinct().Select(type => (Type: type, Method: MethodFrom(type, method))).Where(place => place.Method is not null).Select(place => (place.Type, place.Method!))];
    }

    // The interface that has most members of an enum as methods.
    private NamedPlace? FindTable(MetadataImage image, Snapshot metadata, NamedValue value, string[] members, string comment, bool isForTable)
    {
        string shared = SharedWords(members);
        string[] named = [.. WordsOf(comment).SelectMany(word => TypesCalled(image, word, null)), .. InterfacesLike(image, value.Name)];
        var types = members.Concat(members.Select(member => member[shared.Length..])).SelectMany(Spellings).SelectMany(spelling => image.MethodsByName[Plain(spelling.Name)]).Select(owner => owner.Type).Concat(named).Distinct()
            .Where(type => InterfaceNamed(image, type) is not null).Select(type => (Type: type, Methods: MethodsOf(image, InterfaceNamed(image, type)!)))
            .Select(type => (type.Type, Found: members.Count(member => MethodOf(member, shared, type.Methods) is not null))).ToArray();
        int most = types.Length == 0 ? 0 : types.Max(type => type.Found);
        // A few names can be the same by accident, above all single words such as Open and Close.
        if (most < 2 || most * 2 <= members.Length || !isForTable && members.Count(member => !IsWord(member)) < 2)
            return null;
        string[] best = [.. types.Where(type => type.Found == most).Select(type => type.Type)];
        if (best.Intersect(named).Any())
            best = [.. best.Intersect(named)];
        return Choose(metadata, [.. best.Where(type => !best.Any(other => IsBase(image, other, type)))]);
    }

    // The interfaces that a name in C# can stand for: IDXGISwapChain for DXGISwapChainVTbl and SwapChainSlots. A whole name comes
    // first, so IPipeByte is not AsyncIPipeByte.
    private static string[] InterfacesLike(MetadataImage image, string name) => NamesIn(name).SelectMany(stated => new[]
        {
            image.TypesByName[Plain(stated)], image.TypesByName["I" + Plain(stated)],
            image.TypesByName.Where(group => group.Key.EndsWith(Plain(stated), StringComparison.Ordinal)).SelectMany(group => group).Where(type => EndsWith(SimpleName(type), stated)),
        }).Select(types => types.Where(type => IsOfKind(image, type, null)).ToArray()).FirstOrDefault(types => types.Length != 0) ?? [];

    // What is left without the words for a slot, and without those that say nothing.
    private static IEnumerable<string> NamesIn(string name) => new[] { SlotsAround.Replace(name, ""), WordsAround.Replace(name, "") }.Where(rest => Plain(rest).Length != 0).Distinct();

    // IMFPresentationClock ends with Clock, but not with OnClock.
    private static bool EndsWith(string native, string name) => native.Replace("_", "", StringComparison.Ordinal) is var letters && Plain(name).Length is var length &&
        Plain(letters).EndsWith(Plain(name), StringComparison.Ordinal) && !char.IsLower(letters[^length]);

    private bool IsBase(MetadataImage image, string type, string derived) => type != derived && InterfaceNamed(image, derived)!.Bases.Contains(InterfaceNamed(image, type)!);
}
