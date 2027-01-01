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
        [Guid(36, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface IMFPresentation : IUnknown { HRESULT ResetAll(); HRESULT Single(); }
        [Guid(37, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface IShapeFunction : IUnknown { HRESULT Fill(); }
        public static class Apis { public const uint WIDGET_SLOT_COUNT = 5; public const uint CLEAR = 9; public const uint IWIDGET_DRAW_INDEX = 7;
        """;

    private const string Several = "IWidget2 has several methods with the name Clear. Name one of them by its slot: slot[4] or slot[10].";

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
    // Nobody but a person knows which one of two methods is meant.
    [InlineData("const int VtblSet = 6;", "IWidget", "Set", "incomplete", "6 or 7", "6", "IWidget has several methods with the name Set. Name one of them by its slot: slot[6] or slot[7].")]
    [InlineData("const int VtblSet = 8;", "IWidget", "Set", "failed", "6 or 7", "8", "Slot 8 of IWidget is GetObject.")]
    [InlineData("const int VtblSet = 6;", "IWidget", "slot[6]", "passed")]
    [InlineData("const int VtblSet2 = 7;", "IWidget", "slot[7]", "passed")]
    [InlineData("const int VtblSetFloat = 7;", "IWidget", "slot[7]", "passed")]
    [InlineData("const int VtblSetFloat = 6;", "IWidget", "slot[7]", "failed", "7", "6", "Slot 6 of IWidget is Set.")]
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
    [InlineData("enum ThingVtbl { AddRef = 1, PostRelease = 3 }", "IThing", "incomplete", "PostRelease", null, "3", "HAIRS found no clear counterpart for PostRelease. Name it in members.")]
    [InlineData("enum ThingVtbl { Invoke = 7, _Invoke = 6 }", "IThing", "passed")]
    [InlineData("enum ThingVtbl { AddRef = 1, INVOKE = 7 }", "IThing", "incomplete", "INVOKE", null, "7", "HAIRS found no clear counterpart for INVOKE. Name it in members.")]
    [InlineData("enum NotifyVtbl { Hidden = 3, OpenDocument = 4 }", "IThingNotify", "passed")]
    [InlineData("enum NotifyVtbl { _Hidden = 3, OpenDocument = 4 }", "IThingNotify", "incomplete", "_Hidden", null, "3", "HAIRS found no clear counterpart for _Hidden. Name it in members.")]
    [InlineData("enum WidgetVtbl { Draw = 3, Set = 6 }", "IWidget", "incomplete", "Set", "6 or 7 (Set)", "6", "IWidget has several methods with the name Set. Name one of them by its slot: slot[6] or slot[7].")]
    [InlineData("enum WidgetVtbl { Draw = 3, Set = 5 }", "IWidget", "failed", "Set", "6 or 7 (Set)", "5", "Slot 5 of IWidget is GetCount.")]
    [InlineData("enum WidgetVtbl { Set = 6, SetFloat = 7 }", "IWidget", "passed", null, null, null, null, "Set=slot[6], SetFloat=slot[7]")]
    [InlineData("enum WidgetVtbl { Draw = 3, Paint = 4 }", "IWidget", "incomplete", "Paint", "4 (Clear)", "4", "The names Paint and Clear differ. Check that both mean the same.", "Paint=Clear")]
    [InlineData("enum WidgetVtbl { Draw = 3, Paint = 5 }", "IWidget", "failed", "Paint", "4 (Clear)", "5", "Slot 5 of IWidget is GetCount.", "Paint=Clear")]
    [InlineData("enum WidgetVtbl { Draw = 3, Paint = 4 }", "IWidget", "incomplete", "Paint", null, "4", "IWidget has no method Wipe.", "Paint=Wipe")]
    [InlineData("enum WidgetVtbl { Draw = 3 }", "IWidget", "incomplete", "Clear", "slot[4]", null, "The entry names Clear in members, but the enum has no such member.", "Clear=slot[4]")]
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

    // The value plays no part here, as for every other constant.
    [Theory(Timeout = 600000)]
    // The comment of a constant often names its method.
    [InlineData("/// <summary>IWidget::Draw (the first one).</summary>\nconst int VtblDraw = 99;", "IWidget.Draw")]
    [InlineData("const uint VtblDraw = 3; // IWidget->Draw", "IWidget.Draw")]
    [InlineData("/// <summary>The slot of <see cref=\"Windows.Win32.Com.IWidget.Draw\"/>.</summary>\nconst int Draw = 3;", "IWidget.Draw")]
    [InlineData("/// <summary>IThing::NotifyRelease, which is not IUnknown::Release.</summary>\nconst int VtblNotifyRelease = 3;", "IThing.NotifyRelease")]
    [InlineData("/// <summary>IWidget2::Draw, or IWidget::Draw for the older one.</summary>\nconst int VtblDraw = 3;", "IWidget.Draw")]
    [InlineData("/// <summary>IWidget2::Clear, not IWidget::Clear.</summary>\nconst int VtblClear = 10;", "?IWidget.Clear, IWidget2.Clear")]
    // The metadata does not have this method, so Draw would be a guess.
    [InlineData("/// <summary>IWidget::_Draw.</summary>\nconst int VtblDraw = 3;", null)]
    // Or it only names the interface, as the name itself and the class around it can.
    [InlineData("// Number of Draw in the table of IWidget\nconst int VtblDraw = 3;", "IWidget.Draw")]
    [InlineData("const int IWidget_Draw_Slot = 3;", "IWidget.Draw")]
    [InlineData("const int WidgetDrawIndex = 3;", "IWidget.Draw")]
    [InlineData("const int IWidget_Set2_Slot = 7;", "IWidget.Set")]
    [InlineData("const int VtblFolderOpenDocument = 5;", "IDXGIFolder.OpenDocument")]
    [InlineData("const int DXGI_FOLDER_OPEN_VTABLE_INDEX = 3;", "IDXGIFolder.Open")]
    [InlineData("const int IWidget2_Draw_Slot = 3;", "IWidget2.Draw")]
    [InlineData("const int AsyncIWidget_Draw_Slot = 3;", "AsyncIWidget.Draw")]
    [InlineData("const int IThingNotify_Release_Slot = 2;", "IThingNotify.Release")]
    [InlineData("static class WidgetSlots { const int Draw = 3; }", "IWidget.Draw")]
    [InlineData("static class IWidget { const int DrawSlot = 3; }", "IWidget.Draw")]
    [InlineData("static class IWidget { const int Clear = 4; }", "IWidget.Clear")]
    [InlineData("static class IDXGIFolderVTbl { const int Open = 3; }", "IDXGIFolder.Open")]
    [InlineData("static class WidgetMethodIndices { const int Draw = 3; }", "IWidget.Draw")]
    [InlineData("static class ShapeFunctionVtbl { const int Fill = 3; }", "IShapeFunction.Fill")]
    [InlineData("static class IWidgetUIVtbl { const int StartEngine = 5; }", "IThing.StartEngine")]
    // Windows has a constant called CLEAR, but it is not in such a table.
    [InlineData("static class WidgetVtbl { const int Clear = 4; }", "IWidget.Clear")]
    [InlineData("/// <summary>The slot of <see cref=\"Windows.Win32.Com.IWidget.Clear\"/>.</summary>\nconst int CLEAR = 4;", "IWidget.Clear")]
    [InlineData("// Number of Clear in the table of IWidget\nconst int CLEAR = 4;", "Apis.CLEAR")]
    // If there is only the method, whoever declares it can be meant.
    [InlineData("const int VtblStartEngine = 5;", "IThing.StartEngine")]
    [InlineData("const int Vtblget_Name = 9;", "IWidget.get_Name")]
    [InlineData("const int VtblOpenDocument = 5;", "?IDXGIFolder.OpenDocument, IThingNotify.OpenDocument")]
    [InlineData("const int VtblFinish = 4;", "!AsyncIWidget.Finish has the name, but a single word can also mean something else. Add an entry if it is meant.")]
    [InlineData("const int D3D_START_ENGINE_VTABLE_INDEX = 5;", "!IThing.StartEngine has only a part of the name. Add an entry if it is meant.")]
    [InlineData("const int VtblPresentationResetAll = 3;", "IMFPresentation.ResetAll")]
    [InlineData("const int VtblSentationResetAll = 3;", "!IMFPresentation.ResetAll has only a part of the name. Add an entry if it is meant.")]
    // Every interface has these.
    [InlineData("const int VtblRelease = 2;", "IUnknown.Release")]
    [InlineData("const int VtblQueryInterface = 0;", "IUnknown.QueryInterface")]
    // Other words can mean something else, so they need the interface.
    [InlineData("const int StartEngineSlot = 5;", null)]
    [InlineData("const int OpenIndex = 3;", null)]
    [InlineData("static class Folder { const int OpenIndex = 3; }", null)]
    [InlineData("const int VtblSize = 3;", null)]
    [InlineData("const int StartEngine = 5;", null)]
    [InlineData("/// <summary>IThing::StartEngine</summary>\nconst int StartEngine = 5;", null)]
    [InlineData("/// <summary>How long the slot of IThing::StartEngine may take.</summary>\nconst int StartEngineTimeout = 5;", null)]
    [InlineData("const int InvTableStartEngine = 5;", null)]
    // These are constants of Windows.
    [InlineData("const uint WIDGET_SLOT_COUNT = 5;", "Apis.WIDGET_SLOT_COUNT")]
    [InlineData("const uint IWIDGET_DRAW_INDEX = 7;", "Apis.IWIDGET_DRAW_INDEX")]
    // Only a number can be a slot, and HAIRS has to be able to read it.
    [InlineData("const string VtblStartEngine = \"5\";", null)]
    [InlineData("const int VtblStartEngine = First + 2;", "!IThing.StartEngine is of another kind.")]
    [InlineData("const int VtblSize = 1, VtblRelease = 2;", "!IUnknown.Release is of another kind.")]
    // For an enum, the members decide, and its name if several interfaces have them.
    [InlineData("enum WidgetVtbl { QueryInterface, AddRef, Release, Draw, Clear }", "IWidget")]
    [InlineData("enum Widget2Vtbl { QueryInterface, AddRef, Release, Draw, GetCount }", "IWidget2")]
    [InlineData("enum TableVtbl { QueryInterface, AddRef, Release, Draw, GetCount }", "IWidget")]
    [InlineData("enum TableVtbl { QueryInterface, AddRef, Release, Draw, Clear }", "IWidget")]
    [InlineData("enum ThingFunctionOrdinals : short { NotifyRelease = 3, StartEngine = 5 }", "IThing")]
    [InlineData("/// <summary>The index of each function of IThingNotify.</summary>\nenum Numbers { OpenDocument = 4, CloseDocument = 5 }", "IThingNotify")]
    [InlineData("enum DocumentVtbl { OpenDocument = 4, CloseDocument = 5 }", "?IDXGIFolder, IThingNotify")]
    [InlineData("enum FolderVtbl { Open, Close }", "IDXGIFolder")]
    [InlineData("enum IDXGIFolder { Open = 3, Close = 4 }", "IDXGIFolder")]
    [InlineData("enum FolderSlots { Open, Close }", null)]
    [InlineData("enum FolderVtbl { Open }", null)]
    [InlineData("enum FolderVtbl { Open, Close, Save, Print }", null)]
    [InlineData("enum Folder { OpenDocument, CloseDocument }", null)]
    public void A_draft_finds_the_method(string declaration, string? place)
    {
        byte[] metadata = Win32ComInterfaceTests.MetadataWith(Native);
        using var component = new TemporaryComponent();
        component.WriteBytes("Windows.Win32.winmd", metadata);
        MemberDeclarationSyntax node = Declared(declaration);
        using var verifier = new Win32PInvoke(component.Root);
        Win32PInvoke.NamedPlace found = verifier.FindPlace(new("Windows.Win32.winmd", "test", DeterministicVerification.Fingerprint(metadata)), NamedValue.Read(node), node.GetLeadingTrivia().ToFullString() + node.GetTrailingTrivia().ToFullString());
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
        Verify(project, "namespace Probe;\n\npublic static class Constants\n{\n    /// <summary>IWidget::Draw.</summary>\n    public const int VtblDraw = 3;\n    public const int VtblGetCount = 4; // IWidget::GetCount\n}\n\n" +
            "public enum WidgetVtbl { Draw = 3, Clear = 4 }\n", new JsonObject { ["file"] = "Constants.cs", ["assembly"] = "Probe", ["subject"] = "Probe.Constants.Missing", ["scope"] = "literal-constant-declaration", ["locator"] = "x", ["declaration"] = "public const int Missing = 1;" });
        var draft = project.Run("draft-catalog", "--root", project.Root, "--catalog", "windows.json", "--metadata", "Windows.Win32.winmd", "--metadata-version", "1");
        Assert.Equal(0, draft.Exit);
        Assert.Equal(["Probe.Constants.VtblDraw win32-constant Windows.Win32.Com.IWidget.Draw {\"metadataType\":\"Windows.Win32.Com.IWidget\",\"member\":\"Draw\"}",
            "Probe.Constants.VtblGetCount win32-constant Windows.Win32.Com.IWidget.GetCount {\"metadataType\":\"Windows.Win32.Com.IWidget\",\"member\":\"GetCount\"}",
            "Probe.WidgetVtbl win32-constant Windows.Win32.Com.IWidget {\"metadataType\":\"Windows.Win32.Com.IWidget\"}"],
            JsonNode.Parse(project.Read("windows.json"))!["entries"]!.AsArray().Select(entry => $"{entry!["subject"]} {entry["scope"]} {entry["locator"]} {entry["win32"]!.ToJsonString()}").Order(StringComparer.Ordinal));
        Assert.Contains("    value: failed (expected 5, found 4). Slot 4 of IWidget is Clear.", draft.Output);
        Assert.Contains("Results of the new entries: 2 passed, 1 failed, 0 incomplete, 0 ambiguous", draft.Output);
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
