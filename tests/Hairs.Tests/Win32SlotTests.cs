// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Nodes;
using Hairs.Cli.Assurance;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Hairs.Tests.DeterministicVerificationTests;

namespace Hairs.Tests;

/// <summary>Constants and enums for code that calls a COM method by its number, compared with the table of the interface.</summary>
public sealed class Win32SlotTests
{
    private const string Own = "Windows.Win32.Com.";

    // What the metadata has for these tests, next to the sample for all of them. Three methods of IUnknown come first.
    private const string Native = """
        IWidget : IUnknown { HRESULT Draw(); void Clear(); uint GetCount(); void Set([In] int a); void Set([In] float a); HRESULT GetObject(); HRESULT get_Name(); }
        [Guid(31, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface IWidget2 : IWidget { void Clear([In] uint a); HRESULT Reset(); }
        [Guid(32, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface IThing : IUnknown { HRESULT NotifyRelease(); HRESULT Reset(); HRESULT StartEngine(); HRESULT _Invoke(); HRESULT Invoke(); HRESULT _Hidden(); HRESULT GetIndex(); HRESULT Get(); }
        [Guid(33, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface IThingNotify : IUnknown { HRESULT Hidden(); HRESULT OpenDocument(); HRESULT CloseDocument(); }
        [Guid(34, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface IDXGIFolder : IUnknown { HRESULT Open(); HRESULT Close(); HRESULT OpenDocument(); HRESULT CloseDocument(); HRESULT GetCount(); }
        [Guid(35, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface AsyncIWidget : IUnknown { HRESULT Draw(); HRESULT Finish(); }
        [Guid(36, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface IMFPresentation : IUnknown { HRESULT ResetAll(); HRESULT Single(); HRESULT FillOffset(); }
        [Guid(37, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface IShapeFunction : IUnknown { HRESULT Fill(); }
        [Guid(38, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface IPanel : IUnknown { HRESULT get_Visible(); HRESULT put_Visible([In] int a); HRESULT putref_Owner([In] uint a); HRESULT _Show(); HRESULT Show(); }
        [Guid(39, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface IDirect3DFolder9 : IUnknown { HRESULT Open(); HRESULT GetCount(); }
        [Guid(40, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface Column : IUnknown { HRESULT get_Title(); HRESULT Sort(); }
        [Guid(41, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface ShapeMenu : IUnknown { HRESULT Track(); }
        [Guid(42, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface IShapeMenu : IUnknown { HRESULT Query(); HRESULT Track(); }
        [Guid(43, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface IShape_Extra : IUnknown { HRESULT Stroke(); }
        [Guid(44, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface IShapeMenu2 : IUnknown { HRESULT Track(); HRESULT Query(); HRESULT Hide(); }
        [Guid(45, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface IShellNameW : IUnknown { HRESULT Resolve(); HRESULT GetPath(); }
        [Guid(46, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface ICounted : IUnknown { HRESULT get_Count(); HRESULT Add(); }
        [Guid(47, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface IDXGIPanel : IUnknown { HRESULT Show(); HRESULT Flip(); HRESULT Empty(); }
        } namespace Windows.Win32.Graphics.Direct3D9 { [Guid(48, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface IPainter : Windows.Win32.Com.IUnknown { HRESULT Flip(); } } namespace Windows.Win32.Com {
        public static class Apis { public const uint WIDGET_SLOT_COUNT = 5; public const uint CLEAR = 9; public const uint IWIDGET_DRAW_INDEX = 7;
        """;

    private const string Several = "IWidget2 has several methods with the name Clear. Name one of them by its slot: slot[4] with () or slot[10] with (uint).",
        SeveralSets = "IWidget has several methods with the name Set. Name one of them by its slot: slot[6] with (int) or slot[7] with (float).";

    [Theory(Timeout = 600000)]
    [InlineData("const int VtblDraw = 3;", "IWidget", "Draw", "passed")]
    [InlineData("const uint IWidget_Draw_Slot = 3u;", "IWidget", "Draw", "passed")]
    [InlineData("const short DrawVTableIndex = 1 + 2;", "IWidget", "Draw", "passed")]
    [InlineData("static readonly IntPtr VtblDraw = new IntPtr(3);", "IWidget", "Draw", "passed")]
    [InlineData("const int VtblRelease = 2;", "IWidget", "Release", "passed")]
    [InlineData("const int VtblGetName = 9;", "IWidget", "get_Name", "passed")]
    // With a wrong number, the code calls another method, or reads what is behind the table.
    [InlineData("const int VtblDraw = 4;", "IWidget", "Draw", "failed", "3", "4", "Slot 4 of IWidget is Clear.")]
    [InlineData("const int VtblDraw = 10;", "IWidget", "Draw", "failed", "3", "10", "IWidget has only the slots 0 to 9.")]
    [InlineData("const int VtblDraw = -1;", "IWidget", "Draw", "failed", "3", "-1", "IWidget has only the slots 0 to 9.")]
    [InlineData("const ulong VtblDraw = ulong.MaxValue;", "IWidget", "Draw", "failed", "3", "18446744073709551615", "IWidget has only the slots 0 to 9.")]
    [InlineData("const string VtblDraw = \"3\";", "IWidget", "Draw", "incomplete", "3", "\"3\"", "The slot of a method is a whole number.")]
    // An interface has the methods of its base. If it has one of the same name, that one is meant.
    [InlineData("const int VtblDraw = 3;", "IWidget2", "Draw", "passed")]
    [InlineData("const int VtblReset = 11;", "IWidget2", "Reset", "passed")]
    [InlineData("const int VtblClear = 10;", "IWidget2", "Clear", "passed")]
    [InlineData("const int VtblClear = 4;", "IWidget2", "Clear", "incomplete", "10", "4", Several)]
    [InlineData("const int VtblClear = 4;", "IWidget2", "slot[4]", "passed")]
    [InlineData("const int VtblClear = 10;", "IWidget2", "slot[4]", "failed", "4", "10", "Slot 10 of IWidget2 is Clear.")]
    [InlineData("const int VtblClear = 5;", "IWidget2", "Clear", "failed", "10", "5", "Slot 5 of IWidget2 is GetCount.")]
    // A property that can only be read has no setter.
    [InlineData("const int VtblSetCount = 3;", "ICounted", "get_Count", "incomplete", "get_Count", "VtblSetCount", "The names VtblSetCount and get_Count differ. Check that both mean the same.")]
    // Nobody but a person knows which one of two methods is meant.
    [InlineData("const int VtblSet = 6;", "IWidget", "Set", "incomplete", "6 or 7", "6", SeveralSets)]
    [InlineData("const int VtblSet = 8;", "IWidget", "Set", "failed", "6 or 7", "8", "Slot 8 of IWidget is GetObject.")]
    [InlineData("const int VtblSet = 6;", "IWidget", "slot[6]", "passed")]
    [InlineData("const int VtblSet2 = 7;", "IWidget", "slot[7]", "passed")]
    [InlineData("const int VtblSetFloat = 7;", "IWidget", "slot[7]", "passed")]
    [InlineData("const int VtblSetFloat = 6;", "IWidget", "slot[7]", "failed", "7", "6", "Slot 6 of IWidget is Set.")]
    // Some code counts the bytes in the table instead.
    [InlineData("const int VtblDraw = 24;", "IWidget", "Draw", "incomplete", "3", "24", "This is not the slot, but its place in bytes, if a pointer has 8 bytes.")]
    [InlineData("const int VtblDraw = 12;", "IWidget", "Draw", "incomplete", "3", "12", "This is not the slot, but its place in bytes, if a pointer has 4 bytes.")]
    [InlineData("const int VtblClear = 32;", "IWidget2", "Clear", "incomplete", "10", "32", "This is not the slot, but its place in bytes, if a pointer has 8 bytes.")]
    [InlineData("const int VtblDraw = 25;", "IWidget", "Draw", "failed", "3", "25", "IWidget has only the slots 0 to 9.")]
    // In C#, a property has two methods.
    [InlineData("const int VtblVisible = 3;", "IPanel", "get_Visible", "passed")]
    [InlineData("const int VtblVisible = 4;", "IPanel", "put_Visible", "passed")]
    [InlineData("const int VtblVisible = 4;", "IPanel", "get_Visible", "failed", "3", "4", "Slot 4 of IPanel is put_Visible.")]
    [InlineData("const int VtblSetVisible = 4;", "IPanel", "put_Visible", "passed")]
    [InlineData("const int VtblGetVisible = 4;", "IPanel", "put_Visible", "incomplete", "put_Visible", "VtblGetVisible", "The names VtblGetVisible and put_Visible differ. Check that both mean the same.")]
    [InlineData("const int VtblSetOwner = 5;", "IPanel", "putref_Owner", "passed")]
    // The underscore can belong to the method or to the word before it.
    [InlineData("const int Vtbl_Show = 6;", "IPanel", "_Show", "passed")]
    [InlineData("const int Vtbl_Show = 7;", "IPanel", "Show", "passed")]
    [InlineData("const int VtblShow = 6;", "IPanel", "_Show", "incomplete", "_Show", "VtblShow", "The names VtblShow and _Show differ. Check that both mean the same.")]
    // Another interface has a method with the longer name.
    [InlineData("const int VtblFillOffset = 3;", "IShapeFunction", "Fill", "passed")]
    // The name has to be that of the method, whatever the number is.
    [InlineData("const int VtblPaint = 3;", "IWidget", "Draw", "incomplete", "Draw", "VtblPaint", "The names VtblPaint and Draw differ. Check that both mean the same.")]
    [InlineData("const int VtblDraw2 = 3;", "IWidget", "Draw", "incomplete", "Draw", "VtblDraw2", "The names VtblDraw2 and Draw differ. Check that both mean the same.")]
    [InlineData("const int VtblDrawAll = 3;", "IWidget", "Draw", "incomplete", "Draw", "VtblDrawAll", "The names VtblDrawAll and Draw differ. Check that both mean the same.")]
    [InlineData("const int VtblNotifyRelease = 2;", "IThing", "Release", "incomplete", "Release", "VtblNotifyRelease", "The names VtblNotifyRelease and Release differ. Check that both mean the same.")]
    [InlineData("const int VtblPaint = 4;", "IWidget", "Draw", "failed", "3", "4", "Slot 4 of IWidget is Clear.")]
    // Here, the underscore shows where the name of the method begins.
    [InlineData("const int IThingNotify_Release_Slot = 2;", "IThingNotify", "Release", "passed")]
    // The headers turn GetObject into GetObjectW.
    [InlineData("const int VtblGetObjectW = 8;", "IWidget", "GetObject", "passed")]
    [InlineData("const int VtblGetIndex = 9;", "IThing", "GetIndex", "passed")]
    [InlineData("const int VtblGetIndex = 10;", "IThing", "Get", "incomplete", "Get", "VtblGetIndex", "The names VtblGetIndex and Get differ. Check that both mean the same.")]
    [InlineData("const int VtblInvoke = 7;", "IThing", "Invoke", "passed")]
    [InlineData("const int VtblPaint = 3;", "IWidget", "Paint", "incomplete", null, null, "IWidget has no method Paint.")]
    [InlineData("const int VtblPaint = 3;", "IWidget", "slot[10]", "incomplete", null, null, "IWidget has no method slot[10].")]
    [InlineData("const int VtblDraw = 3;", "IWidget", null, "incomplete", null, null, "IWidget is an interface. If this is the slot of a method, name the method in member.")]
    [InlineData("const int VtblDraw = First + 1;", "IWidget", "Draw", "incomplete", null, null, "The value uses 'First'. Only literals, operators and built-in types can be compared.")]
    public void A_constant_can_be_the_slot_of_a_method(string declaration, string type, string? member, string result, string? expected = null, string? actual = null, string? reason = null)
    {
        Win32PInvoke.Evidence evidence = Check($"static class Table {{ {declaration} }}", type, member);
        Assert.True(result == evidence.Result, string.Join(Environment.NewLine, evidence.Properties.Select(property => property.ToString()).Prepend(evidence.Problem ?? "")));
        // A match never counts for a release.
        Assert.False(evidence.IsExact);
        if (reason is null)
            Assert.Equal(["name passed", "value passed"], evidence.Properties.Select(property => $"{property.Name} {property.Result}"));
        else if (result == "incomplete")
            Assert.StartsWith(reason, evidence.Problem);
        else
            Assert.Equal((expected, actual, reason), evidence.Properties.Where(property => property.Result == "failed").Select(property => (property.Expected, property.Actual, property.Reason)).Single());
        if (result == "incomplete" && expected is not null)
            Assert.Contains(evidence.Properties, property => (property.Result, property.Expected, property.Actual, property.Reason) == ("incomplete", expected, actual, null));
    }

    [Theory(Timeout = 600000)]
    [InlineData("enum WidgetVtbl { QueryInterface, AddRef, Release, Draw, Clear, GetCount }", "IWidget", "passed")]
    [InlineData("enum WidgetVtbl : short { Draw = 3, GetName = 9, GetObjectW = 8 }", "IWidget", "passed")]
    [InlineData("enum WidgetVtbl { QueryInterface, AddRef, Release, Draw, Clear = 5 }", "IWidget", "failed", "Clear", "4 (Clear)", "5", "Slot 5 of IWidget is GetCount.")]
    [InlineData("enum WidgetVtbl { Draw = 3, Clear = 99 }", "IWidget", "failed", "Clear", "4 (Clear)", "99", "IWidget has only the slots 0 to 9.")]
    // The members can have the name of the interface before that of the method.
    [InlineData("enum Slots { IWidget_Draw = 3, IWidget_Clear = 4 }", "IWidget", "passed")]
    // Anything else before it is another name. IThing has a method called Release.
    [InlineData("enum ThingVtbl { AddRef = 1, NotifyRelease = 3 }", "IThing", "passed")]
    [InlineData("enum ThingVtbl { AddRef = 1, PostRelease = 3 }", "IThing", "incomplete", "PostRelease", null, "3", "IThing has no method for PostRelease. If it means one, name it in members.")]
    [InlineData("enum ThingVtbl { Invoke = 7, _Invoke = 6 }", "IThing", "passed")]
    [InlineData("enum ThingVtbl { AddRef = 1, INVOKE = 7 }", "IThing", "incomplete", "INVOKE", null, "7", "IThing has no method for INVOKE. If it means one, name it in members.")]
    [InlineData("enum NotifyVtbl { Hidden = 3, OpenDocument = 4 }", "IThingNotify", "passed")]
    [InlineData("enum NotifyVtbl { _Hidden = 3, OpenDocument = 4 }", "IThingNotify", "incomplete", "_Hidden", null, "3", "IThingNotify has no method for _Hidden. If it means one, name it in members.")]
    [InlineData("enum WidgetVtbl { Draw = 3, Set = 6 }", "IWidget", "incomplete", "Set", "6 or 7 (Set)", "6", SeveralSets)]
    [InlineData("enum WidgetVtbl { Draw = 3, Set = 5 }", "IWidget", "failed", "Set", "6 or 7 (Set)", "5", "Slot 5 of IWidget is GetCount.")]
    [InlineData("enum WidgetVtbl { Set = 6, SetFloat = 7 }", "IWidget", "passed", null, null, null, null, "Set=slot[6], SetFloat=slot[7]")]
    [InlineData("enum WidgetVtbl { Draw = 3, Paint = 4 }", "IWidget", "incomplete", "Paint", "4 (Clear)", "4", "The names Paint and Clear differ. Check that both mean the same.", "Paint=Clear")]
    [InlineData("enum WidgetVtbl { Draw = 3, Paint = 5 }", "IWidget", "failed", "Paint", "4 (Clear)", "5", "Slot 5 of IWidget is GetCount.", "Paint=Clear")]
    [InlineData("enum WidgetVtbl { Draw = 3, Paint = 4 }", "IWidget", "incomplete", "Paint", null, "4", "IWidget has no method Wipe.", "Paint=Wipe")]
    [InlineData("enum WidgetVtbl { Draw = 3 }", "IWidget", "incomplete", "Clear", "slot[4]", null, "The entry names Clear in members, but the enum has no such member.", "Clear=slot[4]")]
    // These are no methods, and no numbers of one.
    [InlineData("enum WidgetVtbl { None = -1, Draw = 3, Count = 10 }", "IWidget", "passed")]
    [InlineData("enum WidgetVtbl { None, Draw = 3, LastMethod = 9 }", "IWidget", "passed")]
    [InlineData("enum WidgetVtbl { NotFound = -1, INVALID_SLOT = -2, Draw = 3, Last = 10 }", "IWidget", "passed")]
    [InlineData("enum WidgetVtbl { Draw = 3, Paint = -1 }", "IWidget", "incomplete", "Paint", null, "-1", "IWidget has no method for Paint. If it means one, name it in members.")]
    [InlineData("enum WidgetVtbl { Draw = 3, Set = 0 }", "IWidget", "failed", "Set", "6 or 7 (Set)", "0", "Slot 0 of IWidget is QueryInterface.")]
    [InlineData("enum PanelVtbl { Show = 3, Empty = 0 }", "IDXGIPanel", "failed", "Empty", "5 (Empty)", "0", "Slot 0 of IDXGIPanel is QueryInterface.")]
    [InlineData("enum WidgetVtbl { NotSet = -1, NoSlot = -1, Draw = 3 }", "IWidget", "passed")]
    [InlineData("enum WidgetVtbl { Draw = 3, None = 5 }", "IWidget", "incomplete", "None", null, "5", "IWidget has no method for None. If it means one, name it in members.")]
    // ICounted has a property with this name. But the number of slots is none of them.
    [InlineData("enum CountedVtbl { Add = 4, Count = 3 }", "ICounted", "passed")]
    [InlineData("enum CountedVtbl { Add = 4, Count = 5 }", "ICounted", "passed")]
    [InlineData("enum CountedVtbl { Add = 4, Count = 6 }", "ICounted", "incomplete", "Count", "3 (get_Count)", "6", "Count is 6, but ICounted has 5 slots. If it means get_Count, name it in members.")]
    [InlineData("enum CountedVtbl { Count = 5 }", "ICounted", "incomplete", "Count", "3 (get_Count)", "5", "Count is 5, but ICounted has 5 slots. If it means get_Count, name it in members.")]
    [InlineData("enum CountedVtbl { Add = 4, Count = 6 }", "ICounted", "failed", "Count", "3 (get_Count)", "6", "ICounted has only the slots 0 to 4.", "Count=get_Count")]
    [InlineData("enum CountedVtbl { Add = 4, SetSize = 5 }", "ICounted", "incomplete", "SetSize", null, "5", "ICounted has no method for SetSize. If it means one, name it in members.")]
    [InlineData("enum WidgetVtbl { Count = 10 }", "IWidget", "incomplete", "Count", null, "10", "IWidget has no method for Count. If it means one, name it in members.")]
    [InlineData("enum WidgetVtbl { Draw = 3, METHOD_COUNT = 10 }", "IWidget", "passed")]
    [InlineData("enum WidgetVtbl { Draw = 3, MaxSlots = 10 }", "IWidget", "passed")]
    [InlineData("enum WidgetVtbl { Draw = 3, MaxValue = 10 }", "IWidget", "passed")]
    [InlineData("enum WidgetVtbl { Draw = 3, Resend = 10 }", "IWidget", "incomplete", "Resend", null, "10", "IWidget has no method for Resend. If it means one, name it in members.")]
    [InlineData("enum WidgetVtbl { Draw = 3, Enumerate = 10 }", "IWidget", "incomplete", "Enumerate", null, "10", "IWidget has no method for Enumerate. If it means one, name it in members.")]
    [InlineData("enum WidgetVtbl { Draw = 3, Count = 9 }", "IWidget", "incomplete", "Count", null, "9", "IWidget has no method for Count. If it means one, name it in members.")]
    [InlineData("enum WidgetVtbl { Draw = 3, Paint = 10 }", "IWidget", "incomplete", "Paint", null, "10", "IWidget has no method for Paint. If it means one, name it in members.")]
    [InlineData("enum PanelVtbl { Visible = 3, SetVisible = 4, SetOwner = 5 }", "IPanel", "passed")]
    [InlineData("enum PanelVtbl { Visible = 4 }", "IPanel", "incomplete", "Visible", "3 (get_Visible)", "4", "Visible can be get_Visible or put_Visible. Name the one that is meant in members.")]
    [InlineData("enum PanelVtbl { Visible = 4 }", "IPanel", "passed", null, null, null, null, "Visible=put_Visible")]
    [InlineData("enum PanelVtbl { Visible = 5 }", "IPanel", "failed", "Visible", "3 (get_Visible)", "5", "Slot 5 of IPanel is putref_Owner.")]
    [InlineData("enum WidgetVtbl { Draw = 24 }", "IWidget", "incomplete", "Draw", "3 (Draw)", "24", "This is not the slot, but its place in bytes, if a pointer has 8 bytes.")]
    [InlineData("enum WidgetVtbl { Draw = 3, Clear = Table.Clear }", "IWidget", "incomplete", "Clear", "4 (Clear)", null, "The value of Clear uses something outside the enum.")]
    public void An_enum_can_have_the_slots_of_an_interface(string declaration, string type, string result, string? member = null, string? expected = null, string? actual = null, string? reason = null, string? members = null)
    {
        Win32PInvoke.Evidence evidence = Check(declaration, type, null, members?.Split(", ").Select(pair => pair.Split('=')).ToDictionary(pair => pair[0], pair => pair[1]));
        Assert.True(result == evidence.Result, string.Join(Environment.NewLine, evidence.Properties.Select(property => property.ToString()).Prepend(evidence.Problem ?? "")));
        var open = evidence.Properties.Where(property => property.Result != "passed").Select(property => (property.Name, property.Result, property.Expected, property.Actual, property.Reason ?? evidence.Problem));
        Assert.Equal(member is null ? [] : [("member." + member, result, expected, actual, reason)], open.Where(property => property.Result == result));
    }

    [Theory(Timeout = 600000)]
    [InlineData("static class Table { const int VtblDraw = 3; }", "Draw", "Draw=Clear", "The entry names members, but the declaration is no enum.")]
    [InlineData("enum WidgetVtbl { Draw = 3 }", "Draw", null, "The entry names one constant, but an enum is compared as a whole. Leave member out.")]
    public void An_entry_for_a_slot_has_to_fit_the_declaration(string declaration, string member, string? members, string problem)
    {
        Win32PInvoke.Evidence evidence = Check(declaration, "IWidget", member, members?.Split(", ").Select(pair => pair.Split('=')).ToDictionary(pair => pair[0], pair => pair[1]));
        Assert.Equal(("incomplete", problem), (evidence.Result, evidence.Problem));
    }

    [Theory(Timeout = 600000)]
    // The comment of a constant often names its method.
    [InlineData("/// <summary>IWidget::Draw (the first one).</summary>\nconst int VtblDraw = 99;", "IWidget.Draw")]
    [InlineData("const uint VtblDraw = 3; // IWidget->Draw", "IWidget.Draw")]
    [InlineData("/// <summary>The slot of <see cref=\"Windows.Win32.Com.IWidget.Draw\"/>.</summary>\nconst int Draw = 3;", "IWidget.Draw")]
    [InlineData("/// <summary><see cref=\"Windows.Win32.Com.IWidget.GetCount\"/>, but not the one of IDXGIFolder.</summary>\nconst int VtblGetCount = 5;", "IWidget.GetCount")]
    [InlineData("/// <summary>IThing::NotifyRelease, which is not IUnknown::Release.</summary>\nconst int VtblNotifyRelease = 3;", "IThing.NotifyRelease")]
    [InlineData("/// <summary>IWidget2::Draw, or IWidget::Draw for the older one.</summary>\nconst int VtblDraw = 3;", "IWidget.Draw")]
    [InlineData("/// <summary>IWidget2::Clear, not IWidget::Clear.</summary>\nconst int VtblClear = 10;", "?IWidget.Clear, IWidget2.Clear")]
    [InlineData("/// <summary>IShapeFunction::Fill.</summary>\nconst int VtblFillOffset = 24;", "IShapeFunction.Fill")]
    [InlineData("/// <summary>IPanel::put_Visible.</summary>\nconst int VtblVisible = 4;", "IPanel.put_Visible")]
    [InlineData("/// <summary>AsyncIWidget::Draw.</summary>\nconst int VtblDraw = 99;", "AsyncIWidget.Draw")]
    [InlineData("/// <summary>In IWidgetVtbl.</summary>\nconst int VtblDraw = 99;", "IWidget.Draw")]
    // The constant can have a shorter name, or another one for an overload. Then the number has to fit, and a person compares the names.
    [InlineData("/// <summary>IThing::StartEngine.</summary>\nconst int VtblStart = 5;", "IThing.StartEngine")]
    [InlineData("/// <summary>IThing::StartEngine.</summary>\nconst int VtblStart = 6;", null)]
    [InlineData("/// <summary>IWidget2::GetCount.</summary>\nconst int VtblGetCount2 = 5;", "IWidget2.GetCount")]
    [InlineData("/// <summary>IDXGIFolder::OpenDocument.</summary>\nconst int VtblOpen = 5;", "IDXGIFolder.OpenDocument")]
    [InlineData("/// <summary>IDXGIFolder::OpenDocument.</summary>\nconst int VtblOpen = 6;", "?IDXGIFolder.Open, IDXGIFolder.OpenDocument")]
    [InlineData("/// <summary>IDXGIFolder::OpenDocument.</summary>\nconst int VtblOpen = 3;", "?IDXGIFolder.Open, IDXGIFolder.OpenDocument")]
    [InlineData("/// <summary>Unlike IDXGIFolder::Close.</summary>\nconst int VtblOpen = 3;", "IDXGIFolder.Open")]
    [InlineData("/// <summary>Unlike IDXGIFolder::Close.</summary>\nconst int VtblOpen = 9;", "!IDXGIFolder.Open has the name, but slot 3. Add an entry if it is meant.")]
    [InlineData("/// <summary>The index of IDXGIFolder::OpenDocument.</summary>\nconst int Open = 5;", null)]
    // The metadata does not have this method, so Draw would be a guess.
    [InlineData("/// <summary>IWidget::_Draw.</summary>\nconst int VtblDraw = 3;", "!The metadata does not have this method of IWidget.")]
    // It does not have this interface either, and no other one is meant.
    [InlineData("/// <summary>ID3D12Device::StartEngine.</summary>\nconst int VtblStartEngine = 5;", "!The metadata has no interface ID3D12Device.")]
    [InlineData("// Of ID3D12Device\nconst int VtblStartEngine = 5;", "!The metadata has no interface ID3D12Device.")]
    [InlineData("const int ID3D12Device_StartEngine_Slot = 5;", "!The metadata has no interface ID3D12Device.")]
    [InlineData("static class ID3D12DeviceVtbl { const int StartEngine = 5; }", "!The metadata has no interface ID3D12Device.")]
    [InlineData("static class IWidgetUIVtbl { const int StartEngine = 5; }", "!The metadata has no interface IWidgetUI.")]
    [InlineData("static class IWidgetVtbl { const int StartEngine = 5; }", null)]
    [InlineData("static class DXGIFolderVtbl { const int StartEngine = 5; }", null)]
    [InlineData("enum ID3D12FolderVtbl { OpenDocument = 5, CloseDocument = 6 }", "!The metadata has no interface ID3D12Folder.")]
    [InlineData("/// <summary>The table of ID3D12Folder. IUnknown comes first.</summary>\nenum ID3D12FolderVtbl { QueryInterface, AddRef, Release, OpenDocument = 5 }", "!The metadata has no interface ID3D12Folder.")]
    [InlineData("/// <summary>The slots of ID3D12Folder.</summary>\nenum FolderVtbl { OpenDocument = 5, CloseDocument = 6 }", "!The metadata has no interface ID3D12Folder.")]
    // But each one has these methods.
    [InlineData("static class ID3D12DeviceVtbl { const int Release = 2; }", "IUnknown.Release")]
    [InlineData("static class ID3D12DeviceVtbl { const int Release = 3; }", "!The metadata has no interface ID3D12Device.")]
    [InlineData("static class ID3D12DeviceVtbl {\n // IUnknown\n const int Release = 2;\n const int StartEngine = 9; }", "!The metadata has no interface ID3D12Device.")]
    [InlineData("/// <summary>Called by IDisposable.Dispose.</summary>\nconst int VtblRelease = 2;", "IUnknown.Release")]
    [InlineData("/// <summary>Called by IDisposable.Dispose.</summary>\nconst int VtblStartEngine = 5;", "IThing.StartEngine")]
    [InlineData("/// <summary>One of the IIDs.</summary>\nconst int VtblStartEngine = 5;", "IThing.StartEngine")]
    [InlineData("/// <summary>For an IDisposable.</summary>\nconst int VtblStartEngine = 5;", "IThing.StartEngine")]
    [InlineData("/// <summary>For an ICanvas.</summary>\nconst int VtblStartEngine = 5;", "!The metadata has no interface ICanvas.")]
    // The number of slots is no method, whatever others have.
    [InlineData("static class ICountedVtbl { const int Count = 5; }", null)]
    [InlineData("static class ICountedVtbl { const int SlotCount = 5; }", null)]
    [InlineData("static class ICountedVtbl { const int Count = 3; }", "ICounted.get_Count")]
    [InlineData("/// <summary>ICounted::get_Count</summary>\nconst int VtblCount = 5;", "ICounted.get_Count")]
    [InlineData("static class WidgetVtbl { const int Count = 10; }", null)]
    [InlineData("static class ICountedVtbl { const int SetCount = 3; }", null)]
    [InlineData("enum ICountedVtbl { QueryInterface, AddRef, Release, get_Count, Add, Count }", "ICounted")]
    [InlineData("enum IShapeFunctionVtbl { QueryInterface, AddRef, Release, Fill, Count }", "IShapeFunction")]
    [InlineData("enum IUnknownVtbl { QueryInterface, AddRef, Release, Count }", "IUnknown")]
    // No interface has these names. Others end with Folder as well, but none with Methods.
    [InlineData("static class D3D12FolderVtbl { const int StartEngine = 5; }", "IThing.StartEngine")]
    [InlineData("static class D3D12Folder11Vtbl { const int StartEngine = 6; }", "!No interface is called D3D12Folder11, but others have the method. Add an entry if one of them is meant.")]
    [InlineData("static class D3D12FolderVtbl { const int OpenDocument = 5; }", "!No interface is called D3D12Folder, but others have the method. Add an entry if one of them is meant.")]
    [InlineData("enum D3D12FolderVtbl { OpenDocument = 5, CloseDocument = 6 }", "!No interface is called D3D12Folder, but others have these methods. Add an entry if one of them is meant.")]
    [InlineData("enum D3D12FolderVtbl { Open, Close, OpenDocument, CloseDocument, GetCount, Print, Save, Count }", "!No interface is called D3D12Folder, but others have these methods. Add an entry if one of them is meant.")]
    [InlineData("enum D3D12FolderVtbl { QueryInterface, AddRef, Release, Open, Close, OpenDocument, CloseDocument, GetCuont }", "IDXGIFolder")]
    [InlineData("static class NativeMethodsVtbl { const int StartEngine = 5; }", "IThing.StartEngine")]
    [InlineData("static class NativeMethodsVtbl { const int OpenDocument = 5; }", "?IDXGIFolder.OpenDocument, IThingNotify.OpenDocument")]
    [InlineData("static class native_methods_vtbl { const int StartEngine = 5; }", "IThing.StartEngine")]
    // Or it only names the interface, as the name itself and the class around it can.
    [InlineData("// Number of Draw in the table of IWidget\nconst int VtblDraw = 3;", "IWidget.Draw")]
    [InlineData("const int IWidget_Draw_Slot = 3;", "IWidget.Draw")]
    [InlineData("const int IShape_Extra_Stroke_Slot = 9;", "IShape_Extra.Stroke")]
    [InlineData("const int IWidget_Set2_Slot = 7;", "IWidget.Set")]
    [InlineData("const int VtblFolderOpenDocument = 5;", "IDXGIFolder.OpenDocument")]
    [InlineData("const int DXGI_FOLDER_OPEN_VTABLE_INDEX = 3;", "IDXGIFolder.Open")]
    [InlineData("const int IWidget2_Draw_Slot = 3;", "IWidget2.Draw")]
    [InlineData("const int AsyncIWidget_Draw_Slot = 3;", "AsyncIWidget.Draw")]
    [InlineData("const int IThingNotify_Release_Slot = 2;", "IThingNotify.Release")]
    [InlineData("static class IWidget { const int DrawSlot = 3; }", "IWidget.Draw")]
    [InlineData("static class IDXGIFolderVTbl { const int Open = 3; }", "IDXGIFolder.Open")]
    [InlineData("static class DXGIFolderMethodIndices { const int Open = 3; }", "IDXGIFolder.Open")]
    [InlineData("static class ShapeFunctionVtbl { const int Fill = 3; }", "IShapeFunction.Fill")]
    [InlineData("static class IWidget2Vtbl { /// <summary>IThing::Reset</summary>\n const int Reset = 4; }", "IThing.Reset")]
    // A sentence can mention an interface for another reason. Then a wrong number is only a question.
    [InlineData("// IWidget\nconst int VtblDraw = 4;", "IWidget.Draw")]
    [InlineData("/// <summary>The slot of the method in <c>IWidget</c>.</summary>\nconst int VtblDraw = 4;", "IWidget.Draw")]
    [InlineData("// IWidget2 (inherits IWidget)\nconst int VtblDraw = 4;", "IWidget.Draw")]
    [InlineData("/// <summary>Draws like IWidget.</summary>\nconst int VtblDraw = 4;", "!IWidget.Draw has the name, but slot 3. Add an entry if it is meant.")]
    [InlineData("/// <summary>Draws like IWidget.</summary>\nconst int VtblDraw = 3;", "IWidget.Draw")]
    [InlineData("/// <summary>IDXGIFolder::Close</summary>\nconst int VtblClose = 9;", "IDXGIFolder.Close")]
    [InlineData("/// <summary>Unlike IDXGIFolder::Close.</summary>\nconst int VtblClose = 9;", "!IDXGIFolder.Close has the name, but slot 4. Add an entry if it is meant.")]
    [InlineData("/// <summary>Unlike IWidget::GetCount.</summary>\nconst int VtblFolderGetCount = 7;", "?IDXGIFolder.GetCount, IDirect3DFolder9.GetCount, IWidget.GetCount")]
    [InlineData("// IWidget\nconst int VtblDraw = 3;\nconst int VtblClear = 5;", "IWidget.Clear")]
    [InlineData("// Draws like IWidget\nconst int VtblDraw = 3;\nconst int VtblClear = 5;", "!IWidget.Clear has the name, but slot 4. Add an entry if it is meant.")]
    [InlineData("// vtable of IWidget\nconst int Draw = 3;\nconst int Clear = 5;", "!IWidget.Clear has the name, but slot 4. Add an entry if it is meant.")]
    // The names disagree, so a person has to decide.
    [InlineData("static class IDXGIFolderVtbl {\n // IDirect3DFolder9\n const int GetCount = 5; }", "?IDXGIFolder.GetCount, IDirect3DFolder9.GetCount")]
    [InlineData("static class IDXGIFolderVtbl {\n // IDirect3DFolder9\n const int GetCount = 4; }", "IDirect3DFolder9.GetCount")]
    // The headers call IShellNameW just IShellName.
    [InlineData("static class IShellNameVtbl { const int Resolve = 4; }", "IShellNameW.Resolve")]
    [InlineData("static class ShellNameVtbl { const int Resolve = 4; }", "IShellNameW.Resolve")]
    [InlineData("/// <summary>IShellName::Resolve</summary>\nconst int VtblResolve = 4;", "IShellNameW.Resolve")]
    [InlineData("// IShellName\nconst int VtblResolve = 4;", "IShellNameW.Resolve")]
    [InlineData("enum IShellNameVtbl { Resolve = 4, GetPath = 3 }", "IShellNameW")]
    // This form is enough, if the number fits. But such a name is usual for other things as well.
    [InlineData("const int IThingNotify_OpenDocument = 4;", "IThingNotify.OpenDocument")]
    [InlineData("const int VT_IThingNotify_OpenDocument = 4;", "IThingNotify.OpenDocument")]
    [InlineData("const int IThingNotify_OpenDocument = 9;", "!IThingNotify.OpenDocument has the name, but slot 4. Add an entry if it is meant.")]
    [InlineData("const int IDC_OpenDocument = 4;", null)]
    // The class alone says less than a word such as Vtbl, and a C# interface has other constants as well.
    [InlineData("static class IWidget { const int Clear = 4; }", "IWidget.Clear")]
    [InlineData("static class IWidget { const int Clear = 5; }", "!IWidget.Clear has the name, but slot 4. Add an entry if it is meant.")]
    [InlineData("interface IWidget { const int IThing_Reset = 4; }", "IThing.Reset")]
    [InlineData("interface IWidget { const int CAN_CLEAR = 4; }", null)]
    [InlineData("interface IWidget { const int CAN_CLEAR = 256; }", null)]
    // Something unknown is left of these names, so a wrong number is only a question.
    [InlineData("static class IWidgetVtbl { const int MaxRetryClear = 4; }", "IWidget.Clear")]
    [InlineData("static class IWidgetVtbl { const int MaxRetryClear = 99; }", "!IWidget.Clear has the name, but slot 4. Add an entry if it is meant.")]
    [InlineData("static class IWidgetVtbl { const int WidgetClear = 99; }", "IWidget.Clear")]
    [InlineData("/// <summary>IWidget::Clear</summary>\nconst int VtblMaxRetryClear = 99;", "IWidget.Clear")]
    // The older interface can stand for the one that adds the method.
    [InlineData("static class IWidgetVtbl { const int Reset = 11; }", "IWidget2.Reset")]
    [InlineData("static class IShapeMenuVtbl { const int Hide = 5; }", "IShapeMenu2.Hide")]
    [InlineData("static class IShapeMenuVtbl { const int Hide = 6; }", "!IShapeMenu2.Hide has the name, but slot 5. Add an entry if it is meant.")]
    // Then the number plays no part, as for every other constant. But it can show that a name has another meaning.
    [InlineData("static class IPanelVtbl { const int SetVisible = 99; }", "IPanel.put_Visible")]
    [InlineData("static class IPanelVtbl { const int Visible = 99; }", "IPanel.get_Visible")]
    [InlineData("static class IPanelVtbl { const int Visible = 4; }", "?IPanel.get_Visible, IPanel.put_Visible")]
    [InlineData("const int IPanel_Show_Slot = 7;", "IPanel.Show")]
    [InlineData("const int IPanel_Show_Slot = 6;", "?IPanel.Show, IPanel._Show")]
    // ShapeMenu is an interface, and IShapeMenu is another one.
    [InlineData("static class ShapeMenuVtbl { const int Track = 3; }", "ShapeMenu.Track")]
    [InlineData("static class ShapeMenuVtbl { const int Track = 4; }", "?IShapeMenu.Track, ShapeMenu.Track")]
    [InlineData("const int ShapeMenu_Track_Vtbl = 4;", "?IShapeMenu.Track, ShapeMenu.Track")]
    [InlineData("const int ShapeMenu_Track_Vtbl = 9;", "ShapeMenu.Track")]
    [InlineData("static class ShapeMenuVtbl { const int Query = 3; }", "IShapeMenu.Query")]
    // A short name can be that of several interfaces.
    [InlineData("static class FolderVtbl { const int GetCount = 4; }", "?IDXGIFolder.GetCount, IDirect3DFolder9.GetCount")]
    [InlineData("static class FolderVtbl { const int Close = 4; }", "IDXGIFolder.Close")]
    [InlineData("static class FolderVtbl { const int OpenDocument = 4; }", "?IDXGIFolder.OpenDocument, IThingNotify.OpenDocument")]
    [InlineData("static class Widget2Vtbl { const int Clear = 4; }", "IWidget2.Clear")]
    [InlineData("static class ColumnFunctionVtbl { const int Sort = 9; }", "!Column.Sort has the name, but slot 4. Add an entry if it is meant.")]
    // IPanel is closer to PanelVtbl than IDXGIPanel, if its number fits.
    [InlineData("static class PanelVtbl { const int Show = 7; }", "IPanel.Show")]
    [InlineData("static class PanelVtbl { const int Show = 3; }", "?IDXGIPanel.Show, IPanel.Show")]
    [InlineData("enum PanelVtbl { Show = 7 }", "IPanel")]
    [InlineData("enum PanelVtbl { Show = 3 }", "?IDXGIPanel, IPanel")]
    [InlineData("static class FolderVtbl { const int Close = 5; }", "!IDXGIFolder.Close has the name, but slot 4. Add an entry if it is meant.")]
    // What is left of the name leads to another interface than the comment.
    [InlineData("// IWidget\nconst int VtblDraw = 3;\nconst int VtblFolderGetCount = 7;", "?IDXGIFolder.GetCount, IDirect3DFolder9.GetCount, IWidget.GetCount")]
    [InlineData("// IWidget\nconst int VtblDraw = 3;\nconst int VtblFolderRelease = 2;", "IWidget.Release")]
    // DXGIVtbl is for the interfaces that begin like this, and ComVtbl for the namespace.
    [InlineData("static class DXGIVtbl { const int OpenDocument = 5; }", "IDXGIFolder.OpenDocument")]
    [InlineData("static class DXGIVtbl { const int OpenDocument = 6; }", "!IDXGIFolder.OpenDocument has the name, but slot 5. Add an entry if it is meant.")]
    [InlineData("static class Direct3D9Vtbl { const int Flip = 3; }", "Windows.Win32.Graphics.Direct3D9.IPainter.Flip")]
    [InlineData("static class DXGIVtbl { const int Flip = 3; }", "!IDXGIPanel.Flip has the name, but slot 4. Add an entry if it is meant.")]
    [InlineData("static class VTables { const int Track = 3; }", "?IShapeMenu.Track, IShapeMenu2.Track, ShapeMenu.Track")]
    [InlineData("const int IDXGIFolder_OpenDocument_VtblIdx = 5;", "IDXGIFolder.OpenDocument")]
    [InlineData("static class PanelVtbl { const int SetOwner = 99; }", "!IPanel.putref_Owner has the name, but slot 5. Add an entry if it is meant.")]
    // Windows has a constant called CLEAR, but it is not in such a table.
    [InlineData("static class WidgetVtbl { const int Clear = 4; }", "IWidget.Clear")]
    [InlineData("static class WidgetVtbl { const int Clear = 10; }", "?IWidget.Clear, IWidget2.Clear")]
    [InlineData("/// <summary>The slot of <see cref=\"Windows.Win32.Com.IWidget.Clear\"/>.</summary>\nconst int CLEAR = 4;", "IWidget.Clear")]
    [InlineData("// Number of Clear in the table of IWidget\nconst int CLEAR = 4;", "Apis.CLEAR")]
    [InlineData("static class IWidgetVtbl { const uint WIDGET_SLOT_COUNT = 5; }", "Apis.WIDGET_SLOT_COUNT")]
    // A comment can stand above several constants, up to an empty line. Code that is switched off is no comment.
    [InlineData("// IThingNotify\nconst int VtblHidden = 3;\nconst int VtblOpenDocument = 4;", "IThingNotify.OpenDocument")]
    [InlineData("// The slots of IThingNotify\nconst int Hidden = 3;\nconst int OpenDocument = 4;", "IThingNotify.OpenDocument")]
    [InlineData("#region IThingNotify\nconst int VtblHidden = 3;\nconst int VtblOpenDocument = 4;\n#endregion", "IThingNotify.OpenDocument")]
    [InlineData("// IThingNotify\nconst int VtblHidden = 3;\n\nconst int VtblOpenDocument = 4;", "?IDXGIFolder.OpenDocument, IThingNotify.OpenDocument")]
    [InlineData("// IThingNotify::Hidden\nconst int VtblHidden = 3;\nconst int VtblOpenDocument = 4;", "?IDXGIFolder.OpenDocument, IThingNotify.OpenDocument")]
    [InlineData("#if OLD\n// IThingNotify::OpenDocument\nconst int VtblOpenDocument = 4;\n#else\nconst int VtblOpenDocument = 5;\n#endif", "?IDXGIFolder.OpenDocument, IThingNotify.OpenDocument")]
    [InlineData("#region IThingNotify\nconst int VtblHidden = 3;\n#endregion\nconst int VtblOpenDocument = 4;", "?IDXGIFolder.OpenDocument, IThingNotify.OpenDocument")]
    // The comment of the class says less, because it can be about more.
    [InlineData("/// <summary>The slots of IThingNotify.</summary>\nstatic class Slots { const int OpenDocument = 4; }", "IThingNotify.OpenDocument")]
    [InlineData("/// <summary>The slots of IThingNotify.</summary>\nstatic class Slots { const int OpenDocument = 5; }", "!IThingNotify.OpenDocument has the name, but slot 4. Add an entry if it is meant.")]
    // If there is only the method, whoever declares it can be meant, and the number has to fit.
    [InlineData("const int VtblStartEngine = 5;", "IThing.StartEngine")]
    [InlineData("const int Vtblget_Name = 9;", "IWidget.get_Name")]
    [InlineData("const int VtblOpenDocument = 5;", "?IDXGIFolder.OpenDocument, IThingNotify.OpenDocument")]
    [InlineData("const int VtblFinish = 4;", "AsyncIWidget.Finish")]
    [InlineData("const int VtblFinish = 5;", "!AsyncIWidget.Finish has the name, but slot 4. Add an entry if it is meant.")]
    [InlineData("const int VtblFinishOffset = 32;", "!AsyncIWidget.Finish has the name, but slot 4. Add an entry if it is meant.")]
    [InlineData("const int VtblPresentationResetAll = 3;", "IMFPresentation.ResetAll")]
    [InlineData("const int VtblPresentationResetAll = 4;", "!IMFPresentation.ResetAll has the name, but slot 3. Add an entry if it is meant.")]
    [InlineData("const int DXGI_OPEN_DOCUMENT_VTABLE_INDEX = 5;", "IDXGIFolder.OpenDocument")]
    [InlineData("const int DXGI_OPEN_DOCUMENT_VTABLE_INDEX = 4;", "!IDXGIFolder.OpenDocument has the name, but slot 5. Add an entry if it is meant.")]
    // Nobody knows what the rest of these names is.
    [InlineData("const int D3D_START_ENGINE_VTABLE_INDEX = 5;", null)]
    [InlineData("const int VtblSentationResetAll = 3;", null)]
    [InlineData("const int TotalVtableOpenDocument = 5;", null)]
    // Such a name must not take forever.
    [InlineData("const int X_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Slot_Y_StartEngine = 5;", null)]
    // Every interface has these.
    [InlineData("const int VtblRelease = 2;", "IUnknown.Release")]
    [InlineData("const int VtblQueryInterface = 0;", "IUnknown.QueryInterface")]
    // These are usual names, although Windows has such interfaces.
    [InlineData("static class ShapeMenu { const int Track = 3; }", null)]
    [InlineData("static class Column { const int Title = 3; }", null)]
    [InlineData("enum ShapeMenu { Track = 3 }", null)]
    [InlineData("enum Column { Title = 3, Sort = 4 }", null)]
    // Other words can mean something else, so they need more than a single word for the interface, and a number that fits.
    [InlineData("static class DXGIFolderSlots { const int Open = 3; }", "IDXGIFolder.Open")]
    [InlineData("static class DXGIFolderSlots { const int Open = 4; }", "!IDXGIFolder.Open has the name, but slot 3. Add an entry if it is meant.")]
    [InlineData("static class Direct3DFolderSlots { const int Open = 3; }", "IDirect3DFolder9.Open")]
    [InlineData("static class Direct3DFolderSlots { const int Open = 4; }", "!IDirect3DFolder9.Open has the name, but slot 3. Add an entry if it is meant.")]
    [InlineData("static class Direct3DFolderIndex { const int Open = 3; }", "IDirect3DFolder9.Open")]
    [InlineData("static class Direct3DFolderIndex { const int Open = 4; }", null)]
    [InlineData("static class DXGIFolderIndex { const int Open = 4; }", null)]
    [InlineData("static class IDXGIFolderIndex { const int Open = 4; }", "IDXGIFolder.Open")]
    [InlineData("/// <summary>The vtable index.</summary>\nconst int StartEngine = 5;", "IThing.StartEngine")]
    [InlineData("/// <summary>In the virtual method table.</summary>\nconst int StartEngine = 5;", "IThing.StartEngine")]
    [InlineData("/// <summary>Calls through the vtable.</summary>\nstatic class Native { const int StartEngine = 5; }", null)]
    [InlineData("/// <summary>The first slot after IUnknown.</summary>\nconst int StartEngine = 3;", null)]
    [InlineData("// Column indexes\nconst int Title = 3;", null)]
    [InlineData("/// <summary>The index of Column.Title.</summary>\nconst int Title = 3;", null)]
    [InlineData("/// <summary>The index of IWidget::Draw.</summary>\nconst int Draw = 3;", "IWidget.Draw")]
    [InlineData("/// <summary>The index of IWidget::Draw.</summary>\nconst int Draw = 4;", null)]
    [InlineData("/// <summary>The index in IWidget.</summary>\nconst int Draw = 4;", null)]
    [InlineData("static class WidgetSlots { const int Draw = 3; }", null)]
    [InlineData("const int WidgetDrawIndex = 3;", null)]
    [InlineData("const int ColumnTitleIndex = 3;", null)]
    [InlineData("const int ColumnSortIndex = 2;", null)]
    [InlineData("const int StartEngineSlot = 5;", null)]
    [InlineData("const int OpenIndex = 3;", null)]
    [InlineData("static class Folder { const int OpenIndex = 3; }", null)]
    [InlineData("const int VtblSize = 3;", null)]
    [InlineData("const int StartEngine = 5;", null)]
    [InlineData("const int DXGIFolderOpen = 3;", null)]
    [InlineData("/// <summary>IThing::StartEngine</summary>\nconst int StartEngine = 5;", null)]
    [InlineData("/// <summary>How long the slot of IThing::StartEngine may take.</summary>\nconst int StartEngineTimeout = 5;", null)]
    [InlineData("static class InvTable { const int StartEngine = 5; }", null)]
    // These are constants of Windows.
    [InlineData("const uint WIDGET_SLOT_COUNT = 5;", "Apis.WIDGET_SLOT_COUNT")]
    [InlineData("const uint IWIDGET_DRAW_INDEX = 7;", "Apis.IWIDGET_DRAW_INDEX")]
    // Only a number can be a slot, and HAIRS has to be able to read it.
    [InlineData("const string VtblStartEngine = \"5\";", null)]
    [InlineData("const int VtblStartEngine = First + 2;", "!IThing.StartEngine is of another kind.")]
    [InlineData("const int VtblSize = 1, VtblRelease = 2;", "!IUnknown.Release is of another kind.")]
    // For an enum, the members decide, and its name if several interfaces have them.
    [InlineData("enum WidgetVtbl { QueryInterface, AddRef, Release, Draw, Clear }", "IWidget")]
    [InlineData("enum Widget2Vtbl { QueryInterface, AddRef, Release, Draw, GetCount = 5 }", "IWidget2")]
    [InlineData("enum TableVtbl { QueryInterface, AddRef, Release, Draw, GetCount = 5 }", "IWidget")]
    [InlineData("enum TableVtbl { QueryInterface, AddRef, Release, Draw, Clear }", "IWidget")]
    [InlineData("enum ThingFunctionOrdinals : short { NotifyRelease = 3, StartEngine = 5 }", "IThing")]
    [InlineData("/// <summary>The index of each function of IThingNotify.</summary>\nenum Numbers { OpenDocument = 4, CloseDocument = 5 }", "IThingNotify")]
    [InlineData("/// <summary>The index of each button for IThingNotify.</summary>\nenum Numbers { OpenDocument, CloseDocument }", null)]
    [InlineData("/// <summary>The indexes of IThingNotify.</summary>\nenum Numbers { OpenDocument, CloseDocument }", null)]
    [InlineData("/// <summary>The slots of IThingNotify.</summary>\nenum Numbers { OpenDocument, CloseDocument }", "IThingNotify")]
    [InlineData("/// <summary>The slots of the toolbar for IThingNotify.</summary>\nenum Numbers { OpenDocument, CloseDocument }", "!IThingNotify has these methods, but in other slots. Add an entry if it is meant.")]
    [InlineData("enum DocumentVtbl { OpenDocument = 4, CloseDocument = 5 }", "?IDXGIFolder, IThingNotify")]
    [InlineData("enum FolderVtbl { Open = 3, Close = 4 }", "IDXGIFolder")]
    [InlineData("enum FolderVtbl { Open, Close }", "!IDXGIFolder has these methods, but in other slots. Add an entry if it is meant.")]
    [InlineData("enum FolderVtbl { Open = 3, GetCount = 4 }", "?IDXGIFolder, IDirect3DFolder9")]
    [InlineData("enum FolderVtbl { Open = 3, Close = 4, Close = 4 }", "IDXGIFolder")]
    [InlineData("enum IDXGIFolderVtbl { Open, Close }", "IDXGIFolder")]
    [InlineData("enum IUnknownVtbl { QueryInterface, AddRef, Release }", "IUnknown")]
    [InlineData("enum WidgetVtbl { QueryInterface, AddRef, Release, Paint }", null)]
    [InlineData("enum ShapeFunctionOrdinals { QueryInterface = 0, AddRef = 1, Release = 2, Fill = 3 }", "IShapeFunction")]
    [InlineData("enum ShapeMenuVtbl { Track = 3 }", "ShapeMenu")]
    [InlineData("enum ShapeMenuVtbl { Query = 3, Track = 4 }", "IShapeMenu")]
    [InlineData("enum ShapeMenuVtbl { Query = 4, Track = 3 }", "?IShapeMenu, IShapeMenu2")]
    [InlineData("enum ShapeMenuVtbl { Query = 4, Track = 5 }", "IShapeMenu")]
    [InlineData("enum IShapeMenuVtbl { Query = 4, Track = 3 }", "IShapeMenu")]
    [InlineData("/// <summary>The slots of IShapeMenu.</summary>\nenum ShapeMenuVtbl { Query = 4, Track = 3 }", "IShapeMenu")]
    [InlineData("enum IDXGIFolder { Open = 3, Close = 4 }", "IDXGIFolder")]
    [InlineData("/// <summary>The indexes of the buttons.</summary>\nenum Buttons { Open = 3, Close = 4 }", null)]
    [InlineData("enum FolderSlots { Open = 3, Close = 4 }", null)]
    [InlineData("enum DXGIFolderSlots { Open = 3, Close = 4, Count = 8 }", "IDXGIFolder")]
    [InlineData("enum DXGIFolderSlots { Open = 3, Close = 5 }", "!IDXGIFolder has these methods, but in other slots. Add an entry if it is meant.")]
    [InlineData("enum DXGIFolderIndex { Open = 3, Close = 5 }", null)]
    [InlineData("enum DXGIFolderSlots { Open = 3, Close = 4, Print = 5 }", null)]
    [InlineData("enum TableVtbl { Query = 3 }", null)]
    [InlineData("enum TableVtbl { Open = 3, Close = 4, OpenDocumnet = 5 }", "IDXGIFolder")]
    [InlineData("enum Direct3DFolderVtbl { Open = 3, GetCount = 4, Prnit = 5 }", "IDirect3DFolder9")]
    [InlineData("enum Direct3DFolderSlots { Open = 3, GetCount = 4, Prnit = 5 }", null)]
    [InlineData("enum Direct3DFolderVtbl { NotifyRelease = 3, StartEngine = 5 }", null)]
    [InlineData("enum IWidgetVtbl { Draw = 3, Reset = 11 }", "IWidget2")]
    [InlineData("enum IDXGIFolderVtbl { Open = 3, Print = 4, Save = 5 }", "IDXGIFolder")]
    [InlineData("enum IWidget { Draw, Paint, Save }", null)]
    [InlineData("enum DXGIFolder { Open = 3, Close = 4 }", null)]
    [InlineData("enum TableVtbl { Open = 3, Close = 4, Save = 5, Print = 6 }", null)]
    [InlineData("enum FolderVtbl { Open, Close, Save, Print }", null)]
    [InlineData("enum Folder { OpenDocument, CloseDocument }", null)]
    [InlineData("/// <summary>What IDXGIFolder can do.</summary>\nenum IOAction { Open, Close }", null)]
    public void A_draft_finds_the_method(string declaration, string? place)
    {
        byte[] metadata = Win32ComInterfaceTests.MetadataWith(Native);
        using var component = new TemporaryComponent();
        component.WriteBytes("Windows.Win32.winmd", metadata);
        MemberDeclarationSyntax node = Declared(declaration);
        using var verifier = new Win32PInvoke(component.Root);
        Win32PInvoke.NamedPlace found = verifier.FindPlace(new("Windows.Win32.winmd", "test", DeterministicVerification.Fingerprint(metadata)), NamedValue.Read(node), Win32PInvoke.CommentsOf(node));
        Assert.Equal(place, found.Choices.Count != 0 ? "?" + string.Join(", ", found.Choices.Select(Short)) : found.Unfit is { } unfit ? "!" + Short(unfit) : found.Reference is not { } reference ? null
            : Short(reference.MetadataType + (reference.Member is { } member ? "." + member : "")));

        static string Short(string name) => name.Replace(Own, "");
    }

    [Fact(Timeout = 600000)]
    public void A_wrong_slot_fails_the_check()
    {
        using var project = new TemporaryComponent();
        project.WriteBytes("Windows.Win32.winmd", Win32ComInterfaceTests.MetadataWith(Native));
        Verify(project, Constants("public const int VtblDraw = 4;"), new JsonObject
        {
            ["file"] = "Constants.cs", ["assembly"] = "Probe", ["subject"] = "Probe.Constants.VtblDraw", ["scope"] = "win32-constant", ["locator"] = "x",
            ["win32"] = new JsonObject
            {
                ["metadata"] = new JsonObject { ["file"] = "Windows.Win32.winmd", ["version"] = "test", ["fingerprint"] = DeterministicVerification.Fingerprint(Win32ComInterfaceTests.MetadataWith(Native)) },
                ["metadataType"] = Own + "IWidget", ["member"] = "Draw",
            },
        }, tier: 2);
        var run = project.Run("check", "--root", project.Root);
        Assert.Equal(1, run.Exit);
        Assert.Contains("Probe.Constants.VtblDraw contradicts its approved reference (Test specification 1, x): value is 4, and the reference says 3 (Slot 4 of IWidget is Clear). Correct the declaration", run.Output);
    }

    // The command passes on what is written above a declaration and behind it.
    [Fact(Timeout = 600000)]
    public void A_draft_has_entries_for_slots()
    {
        using var project = new TemporaryComponent();
        project.WriteBytes("Windows.Win32.winmd", Win32ComInterfaceTests.MetadataWith(Native));
        Verify(project, "namespace Probe;\n\npublic static class Constants\n{\n    /// <summary>IWidget::Draw.</summary>\n    public const int VtblDraw = 3;\n    public const int VtblGetCount = 4; // IWidget::GetCount\n\n    // IThingNotify\n    public const int VtblHidden = 3;\n    public const int VtblOpenDocument = 4;\n}\n\n" +
            "public enum WidgetVtbl { Draw = 3, Clear = 4 }\n", new JsonObject { ["file"] = "Constants.cs", ["assembly"] = "Probe", ["subject"] = "Probe.Constants.Missing", ["scope"] = "literal-constant-declaration", ["locator"] = "x", ["declaration"] = "public const int Missing = 1;" });
        var draft = project.Run("draft-catalog", "--root", project.Root, "--catalog", "windows.json", "--metadata", "Windows.Win32.winmd", "--metadata-version", "1");
        Assert.Equal(0, draft.Exit);
        Assert.Equal(["Probe.Constants.VtblDraw win32-constant Windows.Win32.Com.IWidget.Draw {\"metadataType\":\"Windows.Win32.Com.IWidget\",\"member\":\"Draw\"}",
            "Probe.Constants.VtblGetCount win32-constant Windows.Win32.Com.IWidget.GetCount {\"metadataType\":\"Windows.Win32.Com.IWidget\",\"member\":\"GetCount\"}",
            "Probe.Constants.VtblHidden win32-constant Windows.Win32.Com.IThingNotify.Hidden {\"metadataType\":\"Windows.Win32.Com.IThingNotify\",\"member\":\"Hidden\"}",
            "Probe.Constants.VtblOpenDocument win32-constant Windows.Win32.Com.IThingNotify.OpenDocument {\"metadataType\":\"Windows.Win32.Com.IThingNotify\",\"member\":\"OpenDocument\"}",
            "Probe.WidgetVtbl win32-constant Windows.Win32.Com.IWidget {\"metadataType\":\"Windows.Win32.Com.IWidget\"}"],
            JsonNode.Parse(project.Read("windows.json"))!["entries"]!.AsArray().Select(entry => $"{entry!["subject"]} {entry["scope"]} {entry["locator"]} {entry["win32"]!.ToJsonString()}").Order(StringComparer.Ordinal));
        Assert.Contains("    value: failed (expected 5, found 4). Slot 4 of IWidget is Clear.", draft.Output);
        Assert.Contains("Results of the new entries: 4 passed, 1 failed, 0 incomplete, 0 ambiguous", draft.Output);
    }

    // The same check on the real metadata, with constants from Broiler.Native and an enum from Direct3DHook.
    [Theory(Timeout = 600000)]
    [InlineData("const int VtblSetTransform = 30;", "Graphics.Direct2D.ID2D1RenderTarget", "SetTransform", "passed")]
    [InlineData("const int VtblSetTransform = 31;", "Graphics.Direct2D.ID2D1RenderTarget", "SetTransform", "failed")]
    [InlineData("const int VtblCreateBitmap1 = 57;", "Graphics.Direct2D.ID2D1DeviceContext", "CreateBitmap", "passed")]
    [InlineData("const int VtblGetMetrics = 60;", "Graphics.DirectWrite.IDWriteTextLayout", "GetMetrics", "passed")]
    [InlineData("const int VtblCreateSwapChainForComposition = 24;", "Graphics.Dxgi.IDXGIFactory2", "CreateSwapChainForComposition", "passed")]
    [InlineData("enum DXGISwapChainVTbl : short { QueryInterface = 0, SetPrivateData = 3, GetParent = 6, GetDevice = 7, Present = 8, GetBuffer = 9, ResizeTarget = 14, GetLastPresentCount = 17 }", "Graphics.Dxgi.IDXGISwapChain", null, "passed")]
    public void The_pinned_metadata_confirms_or_refutes_a_slot(string declaration, string type, string? member, string result)
    {
        string? snapshots = Environment.GetEnvironmentVariable("HAIRS_CLOSEHANDLE_REFERENCE_ROOT");
        Assert.SkipWhen(string.IsNullOrEmpty(snapshots), "Set HAIRS_CLOSEHANDLE_REFERENCE_ROOT to the pinned WinMD and documentation directory.");
        Assert.Equal(result, Check(declaration, "Windows.Win32." + type, member, metadata: File.ReadAllBytes(Path.Combine(snapshots!, "Windows.Win32.winmd"))).Result);
    }

    private static string Constants(string declaration) => $"namespace Probe;\n\npublic static class Constants\n{{\n    {declaration}\n}}\n";

    // The last declaration is the one that the test is about. It can be inside of another one.
    private static MemberDeclarationSyntax Declared(string declaration) => CSharpSyntaxTree.ParseText(declaration.Contains("class ") || declaration.Contains("enum ") ? declaration : $"class Table\n{{\n{declaration}\n}}\n").GetRoot()
        .DescendantNodes().OfType<MemberDeclarationSyntax>().Last(node => node is EnumDeclarationSyntax or FieldDeclarationSyntax);

    private static Win32PInvoke.Evidence Check(string declaration, string type, string? member, Dictionary<string, string>? members = null, byte[]? metadata = null)
    {
        metadata ??= Win32ComInterfaceTests.MetadataWith(Native);
        using var component = new TemporaryComponent();
        component.WriteBytes("Windows.Win32.winmd", metadata);
        using var verifier = new Win32PInvoke(component.Root);
        return verifier.CheckConstant(NamedValue.Read(Declared(declaration)), new(new("Windows.Win32.winmd", "test", DeterministicVerification.Fingerprint(metadata)), type.Contains('.') ? type : Own + type, null, null, member, members), null);
    }
}
