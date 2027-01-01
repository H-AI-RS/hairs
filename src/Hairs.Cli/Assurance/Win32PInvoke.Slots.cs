// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Metadata;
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
        bool hasMethods = members.Any(member => !IsCount(member.Name) && MethodsMeant(member.Name, shared, methods).Length != 0 || reference.Members?.ContainsKey(member.Name) == true);
        var unknown = new List<string>();
        foreach (var (name, value) in members)
        {
            string? shown = value is null ? null : Shown(value), named = reference.Members?.GetValueOrDefault(name);
            string[] meant = MethodsMeant(name, shared, methods);
            // Next to methods, some members are none, such as None = 0, or the number of slots at the end.
            if (named is null && hasMethods && value is not null && (IsNone(name) && meant.Length == 0 && Whole(value) <= 0 || IsCount(name) && Whole(value) == table.Table.Count || IsLast(name) && Whole(value) == table.Table.Count - 1))
            {
                properties.Add(new Property("member." + name, "passed", "no slot", shown));
                continue;
            }

            if ((named ?? meant.FirstOrDefault()) is not { } target)
            {
                unknown.Add(name);
                properties.Add(new Property("member." + name, "incomplete", null, shown));
                continue;
            }

            int[] slots = SlotsNamed(image, table, target);
            string method = slots.Length == 0 ? target : image.Reader.GetString(table.Table[slots[0]].Name);
            Comparison comparison = slots.Length == 0 ? Undecided(WithoutMethod(table, target)) : value is null ? Undecided(FromOutside(name)) : CompareNumber(image, table, target, slots, value);
            if (comparison.Result == "passed" && !meant.Contains(method) && !IsOverload(name, method, methods))
                comparison = Undecided(OtherName(name, method));
            // The number can also be that of put_Name for Name.
            if (comparison.Result == "failed" && named is null && meant.Skip(1).FirstOrDefault(other => CompareNumber(image, table, other, SlotsNamed(image, table, other), value).Result != "failed") is { } also)
                comparison = Undecided($"{name} can be {target} or {also}. Name the one that is meant in members.");
            if (comparison.Result == "failed" && named is null && IsCount(name))
                comparison = Undecided(FormattableString.Invariant($"{name} is {shown}, but {table.Name} has {table.Table.Count} slots. If it means {target}, name it in members."));
            if (comparison.Result == "incomplete")
                doubt ??= comparison.Reason;
            properties.Add(new Property("member." + name, comparison.Result, slots.Length == 0 ? null : $"{Numbers(slots)} ({method})", shown, comparison.Result == "failed" ? comparison.Reason : null));
        }

        return doubt ?? (unknown.Count == 0 ? null : $"{table.Name} has no method for {Listed(unknown)}. If {(unknown.Count == 1 ? "it means one, name it" : "they mean one, name them")} in members.");
    }

    // With a wrong number, the code calls another method, or it reads behind the table. If several methods have the name, a person
    // has to say which one is meant. Some code counts the bytes of the pointers before it instead.
    private static Comparison CompareNumber(MetadataImage image, NativeInterface type, string member, int[] slots, object? value)
    {
        if (value is null || !NamedValue.IsInteger(value))
            return Undecided("The slot of a method is a whole number.");
        decimal number = Whole(value);
        int[] all = SlotsNamed(image, type, member, everywhere: true);
        if (slots is [var only] && number == only)
            return Same;
        if (all.Any(slot => number == slot))
            return Undecided(SeveralMethods(image, type, member, all));
        return PointerSizes(0).FirstOrDefault(size => all.Any(slot => number == slot * size)) is > 0 and var bytes ? Undecided(FormattableString.Invariant($"This is not the slot, but its place in bytes, if a pointer has {bytes} bytes."))
            : new("failed", number < 0 || number >= type.Table.Count ? FormattableString.Invariant($"{type.Name} has only the slots 0 to {type.Table.Count - 1}.")
                : FormattableString.Invariant($"Slot {number} of {type.Name} is {image.Reader.GetString(type.Table[(int)number].Name)}."));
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

    private static string SeveralMethods(MetadataImage image, NativeInterface type, string member, int[] slots) => $"{type.Name} has several methods with the name {member}. " +
        $"Name one of them by its slot: {string.Join(" or ", slots.Select(slot => FormattableString.Invariant($"slot[{slot}] with ({ParametersOf(image, type.Table[slot])})")))}.";

    private static string ParametersOf(MetadataImage image, MethodDefinition method) =>
        string.Join(", ", method.DecodeSignature(new NativeTypes(image, EveryProcessor), null).ParameterTypes.Select(type => type.Name));

    // The names of the methods in a table, without underscores and case. An overload has its name twice.
    private ILookup<string, string> MethodsOf(MetadataImage image, NativeInterface type)
    {
        if (!methodsOf.TryGetValue(type, out ILookup<string, string>? methods))
            methodsOf.Add(type, methods = type.Table.Select(method => image.Reader.GetString(method.Name)).ToLookup(Plain, StringComparer.Ordinal));
        return methods;
    }

    private readonly Dictionary<NativeInterface, ILookup<string, string>> methodsOf = new(ReferenceEqualityComparer.Instance);

    // The methods with a name in C#, the most likely one first. Two can differ only in an underscore, and one at the start is never
    // left out.
    private static IEnumerable<string> MethodsCalled(string name, ILookup<string, string> methods)
    {
        foreach (var (spelling, start, isOverload) in Spellings(name))
        {
            string[] same = [.. methods[Plain(spelling)].Where(method => start is null ? method.StartsWith('_') || !spelling.StartsWith('_') : method.StartsWith(start, StringComparison.Ordinal))];
            if (same.Length > (isOverload ? 1 : 0) && (same.Contains(spelling) || same.Distinct().Count() == 1))
                yield return same.Contains(spelling) ? spelling : same[0];
        }
    }

    // The name as it is, GetObject for GetObjectW, because the headers add that letter, and CreateBitmap for CreateBitmap1, if
    // there are two of them. In C#, a property has SetName and Name or GetName for put_Name and get_Name.
    private static IEnumerable<(string Name, string? Start, bool IsOverload)> Spellings(string method)
    {
        yield return (method, null, false);
        if (method.Length > 1 && method.EndsWith('W'))
            yield return (method[..^1], null, false);
        if (method.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9') is { Length: > 0 } rest && rest != method)
            yield return (rest, null, true);
        string[] setters = ["put_", "putref_"];
        foreach (string setter in method.StartsWith("Set", StringComparison.OrdinalIgnoreCase) && Plain(method).Length > 3 ? setters : [])
            yield return (setter + method[3..], setter, false);
        foreach (string accessor in setters.Prepend("get_"))
            yield return (accessor + method, accessor, false);
    }

    // The interfaces that declare a method with this name.
    private static IEnumerable<string> OwnersOf(MetadataImage image, string name) => Spellings(name)
        .Select(spelling => image.MethodsByName[Plain(spelling.Name)].Where(owner => spelling.Start is null || owner.Method.StartsWith(spelling.Start, StringComparison.Ordinal)).Select(owner => owner.Type).Distinct())
        .FirstOrDefault(owners => owners.Any()) ?? [];

    // The names in a C# name that methods of Windows have, the longest one first, and what is before them. VtblNotifyRelease is not
    // Release, although that is a method as well. But VtblStartOffset can be the offset of Start.
    private static (string Before, string[] Names)? MethodIn(MetadataImage image, string name) => PartsOf(name)
        .Select(part => (part.Before, Names: part.Names.Where(method => OwnersOf(image, method).Any()).ToArray())).Where(part => part.Names.Length != 0)
        .Select(part => ((string, string[])?)part).FirstOrDefault();

    // The methods of an interface that a constant can mean, the most likely one first. In Vtbl_Invoke, the underscore can also belong
    // to the method.
    private string[] MethodsMeant(MetadataImage image, string name, NativeInterface type) => MethodIn(image, name) is not var (before, names) ? [] : names
        .Select(method => new[] { method, "_" + method }.Take(before.EndsWith('_') ? 2 : 1).SelectMany(spelling => MethodsCalled(spelling, MethodsOf(image, type))).Distinct().ToArray())
        .FirstOrDefault(methods => methods.Length != 0) ?? [];

    // The same for a member of an enum. All of them can begin with the same words, such as the name of the interface.
    private static string[] MethodsMeant(string member, string shared, ILookup<string, string> methods) => new[] { member, member[shared.Length..] }
        .Select(name => MethodsCalled(name, methods).Distinct().ToArray()).FirstOrDefault(meant => meant.Length != 0) ?? [];

    private bool CanMean(MetadataImage image, string name, NativeInterface type, string method) =>
        IsOverload(name, method, MethodsOf(image, type)) || MethodsMeant(image, name, type).Contains(method);

    // The second of two methods called Set can be SetFloat in C#.
    private static bool IsOverload(string name, string method, ILookup<string, string> methods) => methods[Plain(method)].Count(other => other == method) > 1 &&
        PartsOf(name).SelectMany(part => part.Names).Any(part => Plain(part).StartsWith(Plain(method), StringComparison.Ordinal));

    // Where a C# name can have the name of a method, and what is before it: at the end, as in VtblPresent, or before words as in
    // PresentIndex. The longest one comes first, but an underscore shows best where it begins, as in IThingNotify_Release.
    private static IEnumerable<(string Before, string[] Names)> PartsOf(string name)
    {
        var ends = new List<int> { name.Length };
        while (WordAtEnd.Match(name[..ends[^1]]) is { Success: true, Index: > 0 and var end })
            ends.Add(end);
        // Vtblget_Name has no capital letter where the method begins.
        int first = TableAtStart.Match(name).Length;
        // SetCurrentName does not stand for get_CurrentName.
        return Enumerable.Range(0, name.Length).Where(start => (start == first || IsWordStart(name, start)) && !AccessorAtEnd.IsMatch(name[..start])).OrderBy(start => start == 0 || start == first || name[start - 1] == '_' ? 0 : 1)
            .Select(start => (name[..start], ends.Where(end => end > start).Select(end => name[start..end]).ToArray()));
    }

    // MethodCount and NUM_SLOTS, but not SetSize.
    private static bool IsCount(string name) => IsMadeOf(name, CountWords);

    private static bool IsLast(string name) => IsMadeOf(name, LastWords);

    private static bool IsNone(string name) => IsMadeOf(name, NoneWords) || Plain(name) is "NOTSET" or "NOTFOUND";

    private static bool IsMadeOf(string name, string[] words) => Words(name).ToArray() is var parts &&
        parts.Any(part => words.Contains(part, StringComparer.OrdinalIgnoreCase)) && parts.All(part => words.Concat(NeutralWords).Contains(part, StringComparer.OrdinalIgnoreCase));

    private static readonly string[] CountWords = ["Count", "Length", "Size", "Total", "Num", "Number", "Max", "End", "Last"], LastWords = ["Last", "Max", "End"],
        NoneWords = ["None", "No", "Invalid", "Unknown", "Undefined", "Null", "Missing", "Unset", "Empty", "Unused"],
        NeutralWords = ["Vtbl", "VTable", "Vftbl", "VfTable", "Table", "Slot", "Slots", "Method", "Methods", "Function", "Functions", "Entry", "Entries", "Index", "Value", "Of", "All"];

    // Words for such a number. Those for the table mean nothing else, and the last ones say nothing by themselves.
    private const string TableWord = "(?:(?<![A-Za-z])v|V)(?i:table|tbl|ftable|ftbl)",
        SlotOnly = "(?:(?<![A-Za-z])s|S)(?i:lot)(?i:s)?(?![a-z])",
        // Idx, but not the start of IDXGI.
        IndexWord = "(?:(?:(?<![A-Za-z])[io]|[IO])(?i:(?<=o)rdinals?|(?<=i)(?:ndex|ndexes|ndices))|Idx|(?<![A-Za-z])(?:idx|IDX)(?![A-Z]))(?![a-z])",
        SlotWords = "(?:" + TableWord + "(?i:s)?(?![a-z])|" + SlotOnly + "|" + IndexWord + ")",
        AnyWord = "(?:" + SlotWords + "|(?:(?<![A-Za-z])[mfo]|[MFO])(?i:ethod|unction|ffset)(?i:s)?(?![a-z]))";

    private static readonly Regex HasTable = new(TableWord, RegexOptions.CultureInvariant), HasSlot = new(SlotOnly, RegexOptions.CultureInvariant), HasIndex = new(IndexWord, RegexOptions.CultureInvariant),
        TableAtStart = new($"^_*{TableWord}_*", RegexOptions.CultureInvariant), WordAtEnd = new($"_*{AnyWord}_*$", RegexOptions.CultureInvariant),
        AccessorAtEnd = new("(?:^|_|[a-z0-9])(?:[SPG]et|[SPG]ut)_?$|(?:^|_)(?:SET|PUT|GET)_?$", RegexOptions.CultureInvariant);
}
