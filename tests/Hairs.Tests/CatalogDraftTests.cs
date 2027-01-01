// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using System.Text.Json.Nodes;
using Hairs.Cli.Assurance;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Hairs.Tests.DeterministicVerificationTests;

namespace Hairs.Tests;

/// <summary>What <c>draft-catalog</c> writes, what it leaves to a person, and that it never looks at a value to find a place.</summary>
public sealed class CatalogDraftTests
{
    private const string Audio = "73647561-0000-0010-8000-00aa00389b71";

    [Theory(Timeout = 600000)]
    [InlineData("public const uint WM_CLOSE = 16;", "Apis.WM_CLOSE")]
    [InlineData("public const uint WmClose = 16;", "Apis.WM_CLOSE")]
    [InlineData("public const int UiaItemStatusPropertyId = 30026;", "UIA_PROPERTY_ID.UIA_ItemStatusPropertyId")]
    // The value is wrong, and even that of another constant. The place is still the one with the name.
    [InlineData("public const uint WM_CLOSE = 17;", "Apis.WM_CLOSE")]
    [InlineData("public const int UiaItemStatusPropertyId = 30028;", "UIA_PROPERTY_ID.UIA_ItemStatusPropertyId")]
    [InlineData("public static readonly Guid IidIWiaTransferCallback = new(\"" + Audio + "\");", "IWiaTransferCallback")]
    // A shorter name says too little, unless the enclosing type completes it.
    [InlineData("public const uint CLOSE = 16;", null)]
    [InlineData("public static class WM { public const uint CLOSE = 16; }", "Apis.WM_CLOSE")]
    // That name comes first, because Windows can have the rest for something else. The value is still not asked.
    [InlineData("public static class VK { public const uint DELETE = 46; }", "VIRTUAL_KEY.VK_DELETE")]
    [InlineData("public static class VK { public const uint DELETE = 65536; }", "VIRTUAL_KEY.VK_DELETE")]
    // A name with an underscore is complete, unless Windows writes both of them exactly like this.
    [InlineData("public static class Key { public const uint MOD_SHIFT = 1; }", "HOT_KEY_MODIFIERS.MOD_SHIFT")]
    [InlineData("public static class File { public const uint GENERIC_READ = 0x120089; }", "GENERIC_RIGHTS.GENERIC_READ")]
    [InlineData("public static class FILE { public const uint GENERIC_READ = 0x120089; }", "?GENERIC_RIGHTS.GENERIC_READ, FILE_RIGHTS.FILE_GENERIC_READ")]
    // In C# style, only a person can tell, unless Windows writes the rest as one word. Then the class completes it.
    [InlineData("public static class Key { public const uint ModShift = 4; }", "?HOT_KEY_MODIFIERS.MOD_SHIFT, KEYMODIFIERS.KEYMOD_SHIFT")]
    [InlineData("public static class Error { public const int FileNotFound = 2; }", "WIN32_ERROR.ERROR_FILE_NOT_FOUND")]
    [InlineData("public static class Vk { public const ushort Delete = 46; }", "VIRTUAL_KEY.VK_DELETE")]
    [InlineData("public static class MB { public const uint ICONERROR = 16; }", "MESSAGEBOX_STYLE.MB_ICONERROR")]
    // In any other class, one word can be short for a longer name, also in capitals.
    [InlineData("public static class VirtualKeys { public const ushort DELETE = 46; }", "?FILE_ACCESS_RIGHTS.DELETE, VIRTUAL_KEY.VK_DELETE")]
    [InlineData("public static class VirtualKeys { public const ushort XBUTTON1 = 1; }", "?MOUSE_DATA.XBUTTON1, VIRTUAL_KEY.VK_XBUTTON1")]
    [InlineData("public static class Flags { public const uint ICONERROR = 32513; }", "?IconIdentifier.Icon_Error, MESSAGEBOX_STYLE.MB_ICONERROR")]
    [InlineData("public static class Folder { public static readonly Guid HomeGroup = Guid.Empty; }", "?HomeGroup, Apis.FOLDERID_HomeGroup")]
    [InlineData("public static class CLSID { public static readonly Guid HomeGroup = Guid.Empty; }", "HomeGroup")]
    [InlineData("public static readonly Guid CLSID_HomeGroup = Guid.Empty;", "HomeGroup")]
    [InlineData("public static class MCI { public const uint SETAUDIO = 0x800; }", "Apis.MCI_SETAUDIO")]
    [InlineData("public static class Mci { public const uint SetAudio = 0x800; }", "?Apis.MCI_SETAUDIO, Apis.MCI_SET_AUDIO")]
    // One place with a value for each processor is still one place.
    [InlineData("public const int REGISTER_PENDING = 1;", "REGISTER_NAME.REGISTER_PENDING")]
    // A number is no text.
    [InlineData("public const string WM_CLOSE = \"16\";", "!Windows.Win32.UI.Apis.WM_CLOSE is of another kind.")]
    [InlineData("public const int WC_BUTTONW = 1;", "!Windows.Win32.UI.Apis.WC_BUTTONW is of another kind.")]
    [InlineData("public const string WC_BUTTONW = null;", "!Windows.Win32.UI.Apis.WC_BUTTONW is of another kind.")]
    [InlineData("public const int MFMediaType_Audio = 1;", "!Windows.Win32.UI.Apis.MFMediaType_Audio is of another kind.")]
    [InlineData("public const string STR_ID = \"no ID\";", "Apis.STR_ID")]
    [InlineData("public static readonly nint HWND_TOPMOST = -1;", "Apis.HWND_TOPMOST")]
    // The type decides between places with the same value, because only the same type can count.
    [InlineData("public const uint ERROR_BUSY = 170;", "WIN32_ERROR.ERROR_BUSY")]
    [InlineData("public const int ERROR_BUSY = 170;", "Apis.ERROR_BUSY")]
    [InlineData("public const long ERROR_BUSY = 0;", "Apis.ERROR_BUSY")]
    // A name with an underscore is copied from Windows. Without one, it can be the usual spelling of another in C#.
    [InlineData("public const uint PROC_THREAD_ATTRIBUTE_HANDLE_LIST = 2;", "Apis.PROC_THREAD_ATTRIBUTE_HANDLE_LIST")]
    [InlineData("public const uint ProcThreadAttributeHandleList = 2;", "?PROC_THREAD_ATTRIBUTE_NUM.ProcThreadAttributeHandleList, Apis.PROC_THREAD_ATTRIBUTE_HANDLE_LIST")]
    // Within a type, the exact name decides between two spellings, whatever the value is.
    [InlineData("public const int WAVE_FORMAT_G726_ADPCM = 320;", "WAVE_FORMAT.WAVE_FORMAT_G726_ADPCM")]
    [InlineData("public const int WAVE_FORMAT_G726ADPCM = 100;", "WAVE_FORMAT.WAVE_FORMAT_G726ADPCM")]
    [InlineData("public const int WaveFormatG726Adpcm = 100;", "?WAVE_FORMAT.WAVE_FORMAT_G726ADPCM, WAVE_FORMAT.WAVE_FORMAT_G726_ADPCM")]
    [InlineData("public const int Disabled = 1;", "?INPUT_STATE.Disabled, OUTPUT_STATE.Disabled, DEVICE_STATE.DEVICE_STATE_DISABLED")]
    // A name is complete if it is copied, or if it has the same words in C# style. These only look alike.
    [InlineData("public const int NOT_READY = 1;", "?REASON.NotReady, EVENT.EVENT_NOT_READY")]
    [InlineData("public const int NotReady = 1;", "?REASON.NotReady, EVENT.EVENT_NOT_READY")]
    [InlineData("public const int Isnormal = 1;", "?REASON.IS_NORMAL, EVENT.EVENT_ISNORMAL")]
    [InlineData("public const int IsNormal = 0;", "REASON.IS_NORMAL")]
    [InlineData("public const int IS_NORMAL = 0;", "REASON.IS_NORMAL")]
    // C# can split a word of Windows.
    [InlineData("public const uint WmMouseLeave = 675;", "Controls.Apis.WM_MOUSELEAVE")]
    [InlineData("public const int ICON_ERROR = 16;", "?IconIdentifier.Icon_Error, MESSAGEBOX_STYLE.MB_ICONERROR")]
    // The closest names come first. Two words in C# style, as in WmClose, are complete.
    [InlineData("public const int FileNotFound = 2;", "?STATUS.FileNotFound, WIN32_ERROR.ERROR_FILE_NOT_FOUND")]
    [InlineData("public const int FileNotFound = 10;", "?STATUS.FileNotFound, WIN32_ERROR.ERROR_FILE_NOT_FOUND")]
    [InlineData("public const int FILENOTFOUND = 2;", "?STATUS.FileNotFound, WIN32_ERROR.ERROR_FILE_NOT_FOUND")]
    [InlineData("public const int HTCAPTION = 3;", "Apis.HTCAPTION")]
    [InlineData("public const int _FileNotFound = 2;", "?STATUS.FileNotFound, WIN32_ERROR.ERROR_FILE_NOT_FOUND")]
    [InlineData("public const int Low = 1;", "?LEVEL.Low, LEVEL_FLAGS.LEVEL_LOW")]
    [InlineData("public const uint Idle = 1;", "STATUS.Idle")]
    [InlineData("public const int Link = 5;", "STATUS.Link")]
    [InlineData("public const int Alone = 5;", "STATUS.ALONE")]
    [InlineData("public static readonly Guid FrameTime = Guid.Empty;", "Apis.FrameTime")]
    [InlineData("public const int Many = 1;", "?MANY_A.Many, MANY_B.Many, MANY_C.Many, MANY_D.Many and 2 more")]
    // IDs of types and constants, with or without the word that says what they are.
    [InlineData("public static readonly Guid IWiaTransferCallback = Guid.Empty;", "IWiaTransferCallback")]
    [InlineData("public static readonly Guid IWiaTransferCallbackId = Guid.Empty;", "IWiaTransferCallback")]
    [InlineData("public static readonly Guid IidWiaTransferCallback = Guid.Empty;", "IWiaTransferCallback")]
    [InlineData("public const string IID_IWiaTransferCallback = \"" + Audio + "\";", "IWiaTransferCallback")]
    [InlineData("public const string IID_IWiaTransferCallback = \"73647561-0000-0010-8000-00aa00389b7\";", "IWiaTransferCallback")]
    [InlineData("public const string WiaTransferCallback = \"text\";", null)]
    // Text can also look like an ID, although a digit is missing.
    [InlineData("public const string IWiaTransferCallback = \"73647561-0000-0010-8000-00aa00389b7\";", "IWiaTransferCallback")]
    [InlineData("public const string IWiaTransferCallback = \"text\";", null)]
    [InlineData("public struct IShellItem { public static readonly Guid IID_Guid = Guid.Empty; }", "IShellItem")]
    [InlineData("public struct IShellItem { public static readonly Guid IID = Guid.Empty; }", "IShellItem")]
    [InlineData("public static readonly Guid IID_IWiaTransferCallback = new(\"" + Audio + "0\");", "!'new(\"" + Audio + "0\")' is no GUID or handle made of literals.")]
    [InlineData("public static readonly Guid IID_IWiaTransferCallback = typeof(Constants).GUID;", "!'typeof(Constants).GUID' is no GUID or handle made of literals.")]
    [InlineData("public static Guid IID_IWiaTransferCallback = new(\"" + Audio + "\");", "!The field is not readonly, so its value can change.")]
    [InlineData("public static readonly Guid Fresh = Guid.NewGuid();", "-")]
    // Something that HAIRS cannot read is mentioned if Windows has a constant or an ID of the name. A struct is neither.
    [InlineData("public static nint HWND_TOPMOST = -1;", "!The field is not readonly, so its value can change.")]
    [InlineData("public static readonly HWND HWND_TOPMOST = (HWND)(-1);", "!Only constants, enums, and GUIDs or handles made of literals can be compared.")]
    [InlineData("public static readonly HWND Handle = (HWND)(-1);", "-")]
    [InlineData("private static int _alone = 1;", "-")]
    [InlineData("private static nint handle = -1;", "-")]
    [InlineData("private static Guid handle = Guid.NewGuid();", "-")]
    [InlineData("public const int Handle = Constants.Base + 1;", null)]
    [InlineData("public const string IID_IShellItem = Constants.Base + \"1\";", "!The value uses 'Constants.Base'. Only literals, operators and built-in types can be compared.")]
    [InlineData("public const string GUID_ShellItem = Constants.Base + \"1\";", "!The value uses 'Constants.Base'. Only literals, operators and built-in types can be compared.")]
    [InlineData("public const string ShellItem = Constants.Base + \"1\";", null)]
    [InlineData("public enum ToggleState : Missing { Off, On }", "!The type 'Missing' is not a built-in one.")]
    [InlineData("public enum Handle : Missing { Off, On }", null)]
    // The word for an ID can also be the name of the class around it.
    [InlineData("public static class IID { public const string ShellItem = \"" + Audio + "\"; }", "IShellItem")]
    [InlineData("public static class CLSID { public const string ShellItem = \"" + Audio + "\"; }", "ShellItem")]
    [InlineData("public static class CLSID { public static readonly Guid IShellItem = Guid.Empty; }", "!Windows.Win32.UI.IShellItem is of another kind.")]
    // Without the word for an ID, a number has another name.
    [InlineData("public static readonly Guid WM_CLOSEId = Guid.Empty;", null)]
    [InlineData("public static readonly Guid WM_CLOSE = Guid.Empty;", "!Windows.Win32.UI.Apis.WM_CLOSE is of another kind.")]
    [InlineData("public static readonly Guid ShellItem = Guid.Empty;", "ShellItem")]
    // It counts more than a word at the end of the name. Any other class says nothing.
    [InlineData("public static readonly Guid IID_IMapMIMEToCLSID = Guid.Empty;", "IMapMIMEToCLSID")]
    [InlineData("public static class IID { public static readonly Guid IMapMIMEToCLSID = Guid.Empty; }", "IMapMIMEToCLSID")]
    [InlineData("public const string GUID_ShellItem = \"73647561-0000-0010-8000-00aa00389b7\";", "ShellItem")]
    // Two interfaces fit, with and without the letter that this name leaves out.
    [InlineData("public static readonly Guid IidContextMenu = Guid.Empty;", "?IContextMenu, Mmc.ContextMenu")]
    [InlineData("public static readonly Guid IidIContextMenu = Guid.Empty;", "IContextMenu")]
    [InlineData("public static readonly Guid MMDeviceEnumeratorClassId = Guid.Empty;", "MMDeviceEnumerator")]
    [InlineData("public static readonly Guid MFMediaType_Audio = Guid.Empty;", "Apis.MFMediaType_Audio")]
    [InlineData("public static readonly Guid StrId = Guid.Empty;", "Apis.STR_ID")]
    // A class and an interface can share the rest of the name.
    [InlineData("public static readonly Guid ClsidImagingFactory = Guid.Empty;", "Apis.CLSID_ImagingFactory")]
    [InlineData("public static readonly Guid IidImagingFactory = Guid.Empty;", "IImagingFactory")]
    [InlineData("public static readonly Guid ClsidIWiaTransferCallback = Guid.Empty;", "!Windows.Win32.UI.IWiaTransferCallback is of another kind.")]
    [InlineData("public static readonly Guid IidMMDeviceEnumerator = Guid.Empty;", "!Windows.Win32.UI.MMDeviceEnumerator is of another kind.")]
    // Enums. The members that the check does not find by itself are named, if only one constant can be meant.
    [InlineData("public enum ToggleState { Off, On }", "ToggleState")]
    // This does not compile. But it must not stop the draft either.
    [InlineData("public enum ToggleState { Off, On, On }", "ToggleState")]
    [InlineData("public enum DeviceState { Active = 1, All = 15 }", "DEVICE_STATE")]
    [InlineData("public enum EDataFlow { Render = 7, Capture = 7 }", "EDataFlow {Capture=eCapture, Render=eRender}")]
    [InlineData("public enum RegisterSet { Rax, Rbx, Cs, Tsc }", "REGISTER_SET {Cs=X64RegisterCs, Rax=X64RegisterRax, Rbx=X64RegisterRbx, Tsc=X64RegisterTsc}")]
    [InlineData("public enum RegisterSet { Cs }", "REGISTER_SET")]
    // CODE_NO_ERROR ends with the name, but says the opposite.
    [InlineData("public enum Code { Error, Busy }", "CODE")]
    // The name of an enum can be the same by accident. Its members tell.
    [InlineData("public enum ToggleState { Red, Green }", null)]
    [InlineData("public enum ResultCode { Error }", null)]
    [InlineData("public enum SharedName { One }", "SHARED_NAME")]
    [InlineData("public enum SharedName { Two }", "Other.SHARED_NAME")]
    [InlineData("public enum SharedName { Both }", "?Other.SHARED_NAME, SHARED_NAME")]
    [InlineData("public enum SharedName { Both, Two }", "Other.SHARED_NAME")]
    // Constants that are an enum only in C#.
    [InlineData("public enum WM : uint { NONE = 0, CLOSE = 1, QUIT = 2 }", "Apis {CLOSE=WM_CLOSE, QUIT=WM_QUIT}")]
    [InlineData("public enum Message : uint { WM_CLOSE = 1, WM_QUIT = 2 }", "Apis {WM_CLOSE=WM_CLOSE, WM_QUIT=WM_QUIT}")]
    // They can be in several places, but most of them have to be there. The exact name decides between two spellings.
    [InlineData("public enum WM : uint { CLOSE = 1, QUIT = 2, MOUSELEAVE = 3 }", "Apis {CLOSE=WM_CLOSE, MOUSELEAVE=Windows.Win32.UI.Controls.Apis.WM_MOUSELEAVE, QUIT=WM_QUIT}")]
    [InlineData("public enum WM : uint { NONE = 0, CLOSE = 1, QUIT = 2, MISSING = 3 }", "Apis {CLOSE=WM_CLOSE, QUIT=WM_QUIT}")]
    [InlineData("public enum WM : uint { CLOSE = 1, QUIT = 2, MISSING = 3, OTHER = 4 }", null)]
    // The members can also be whole names. One word has to be written exactly as in Windows then.
    [InlineData("public enum HitTest { HTCLIENT = 1, HTCAPTION = 3 }", "Apis {HTCAPTION=HTCAPTION, HTCLIENT=HTCLIENT}")]
    [InlineData("public enum HitTest { Htclient = 1, Htcaption = 3 }", null)]
    [InlineData("public enum HitTest { HTCLIENT = 1, HTCAPTION = 3, XBUTTON1 = 5 }", "Apis {HTCAPTION=HTCAPTION, HTCLIENT=HTCLIENT}")]
    [InlineData("public enum Icons { ICONERROR, ICONQUESTION }", null)]
    [InlineData("public enum Reasons { NOT_READY, WMCLOSE }", null)]
    [InlineData("public enum Key : uint { MOD_ALT, MOD_SHIFT }", "HOT_KEY_MODIFIERS")]
    // Two places can have all members, also under longer names. Then a person has to choose.
    [InlineData("public enum KEY : uint { MOD_ALT, MOD_SHIFT }", "?HOT_KEY_MODIFIERS, KEYMODIFIERS")]
    [InlineData("public enum Key : uint { ModAlt, ModShift }", "?KEYMODIFIERS, HOT_KEY_MODIFIERS")]
    [InlineData("public enum MB : uint { ICONERROR, ICONQUESTION }", "MESSAGEBOX_STYLE")]
    [InlineData("public enum Buttons { XBUTTON1, XBUTTON2 }", "?MOUSE_DATA, VIRTUAL_KEY")]
    [InlineData("public enum TcpState { Closed, Listen }", "?TCPSTATE, MIB_TCP_STATE")]
    [InlineData("public enum TCPSTATE { Closed, Listen }", "TCPSTATE")]
    [InlineData("public enum Same { One, Two }", "SAME_ONES")]
    // The place with most of the members counts, wherever the first one is.
    [InlineData("public enum Group { One, Two, Three }", "Apis {One=Windows.Win32.UI.ALL_GROUPS.GROUP_ONE, Three=GROUP_THREE, Two=GROUP_TWO}")]
    // Some members of a Windows enum are single constants.
    [InlineData("public enum PrfMonitor { None, All }", "PRF_MONITOR")]
    [InlineData("public enum Code { Busy, Late, Twice }", "CODE {Late=Windows.Win32.UI.Apis.CODE_LATE}")]
    // MCI_OPEN is also somewhere else, with another value. The other members show which one is meant.
    [InlineData("public enum MCI { OPEN, SETAUDIO, SET_AUDIO }", "Apis {OPEN=MCI_OPEN, SETAUDIO=MCI_SETAUDIO, SET_AUDIO=MCI_SET_AUDIO}")]
    [InlineData("public enum Mci { Open, SetAudio }", "Apis {Open=MCI_OPEN}")]
    [InlineData("public enum VK { DELETE, RETURN }", "VIRTUAL_KEY")]
    [InlineData("public enum Numbers { One, Two, Many }", null)]
    [InlineData("public enum WM : uint { CLOSE = 16, MISSING = 2 }", null)]
    [InlineData("public enum WM : uint { CLOSE = 16 }", null)]
    [InlineData("public enum WC { BUTTONW, EDITW }", null)]
    // These have no name in Windows, or HAIRS cannot read them.
    [InlineData("public const int MaxItems = 42;", null)]
    [InlineData("public const uint WM_CLOSE = Other + 1; private const uint Other = 15;", "!The value uses 'Other'. Only literals, operators and built-in types can be compared.")]
    [InlineData("public const uint WM_CLOSE = 16, WM_QUIT = 18;", "!Only a field that declares one constant can be compared.")]
    [InlineData("public static class WM { public const uint CLOSE = Constants.Base + 1; }", "!The value uses 'Constants.Base'. Only literals, operators and built-in types can be compared.")]
    [InlineData("public const int MaxItems = Other + 1; private const int Other = 41;", null)]
    public void A_place_is_found_by_the_name(string declaration, string? place)
    {
        using var project = new TemporaryComponent();
        var result = Draft(project, "using System;\n" + Constants(string.Join($";\n    {Pending}\n    ", declaration.Split("; "))), "--dry-run");
        Assert.Equal((0, ""), (result.Exit, result.Error));

        // With a leading question mark, a person has to choose. With an exclamation mark, an entry would not make sense.
        string name = MemberOf(declaration), first = $"Probe.Constants.{name}";
        // With a hyphen, the output does not mention it at all.
        if (place == "-")
            Assert.DoesNotContain(first, result.Output);
        Assert.Equal(place is null, Section(result.Output, "No entry, because Windows does not have the name:").Any(line => line.EndsWith(": " + first, StringComparison.Ordinal)));
        Assert.Equal(place?.StartsWith('?') == true ? [Full(place[1..])] : [], Section(result.Output, "No entry, because Windows has the name for different things.").Where(line => line.StartsWith("    ")).Select(line => line[4..]));
        Assert.Equal(place?.StartsWith('!') == true ? [place[1..]] : [], Section(result.Output, "No entry, although Windows has the name:").Where(line => line.StartsWith("    ")).Select(line => line[4..]));

        result = Draft(project, null);
        JsonNode? entry = File.Exists(project.PathOf("references/windows.json"))
            ? JsonNode.Parse(project.Read("references/windows.json"))!["entries"]!.AsArray().SingleOrDefault(item => item!["subject"]!.GetValue<string>() == first) : null;
        Assert.Equal(place is null or ['?' or '!' or '-', ..] ? null : Full(place), entry is null ? null : Shown(entry));

        static string Full(string places) => places.IndexOf('{') is > 0 and var members ? "Windows.Win32.UI." + places
            : string.Join(", ", places.Split(", ").Select(part => "Windows.Win32.UI." + part));
        static string Shown(JsonNode entry)
        {
            JsonNode win32 = entry["win32"]!;
            string found = win32["metadataType"]!.GetValue<string>() + (win32["member"] is { } member ? "." + member.GetValue<string>() : "");
            Assert.Equal(found, entry["locator"]!.GetValue<string>());
            Assert.Equal(("Constants.cs", "Probe", "win32-constant"), (entry["file"]!.GetValue<string>(), entry["assembly"]!.GetValue<string>(), entry["scope"]!.GetValue<string>()));
            return found + (win32["members"] is JsonObject members ? $" {{{string.Join(", ", members.Select(pair => $"{pair.Key}={pair.Value!.GetValue<string>()}"))}}}" : "");
        }
    }

    // The name of what the test is about: WM.CLOSE for a constant in a nested class.
    private static string MemberOf(string declaration)
    {
        var nodes = CSharpSyntaxTree.ParseText($"class Constants {{ {declaration} }}").GetRoot().DescendantNodes().OfType<MemberDeclarationSyntax>().Skip(1)
            .Where(node => node is not EnumMemberDeclarationSyntax).ToArray();
        return nodes is [TypeDeclarationSyntax type, FieldDeclarationSyntax inner] ? $"{type.Identifier.ValueText}.{inner.Declaration.Variables[0].Identifier.ValueText}"
            : nodes[0] is FieldDeclarationSyntax field ? string.Join(", ", field.Declaration.Variables.Select(variable => variable.Identifier.ValueText))
            : ((BaseTypeDeclarationSyntax)nodes[0]).Identifier.ValueText;
    }

    /// <summary>The lines below a heading of the output, up to the next heading.</summary>
    private static IEnumerable<string> Section(string output, string heading) =>
        output.ReplaceLineEndings("\n").Split('\n').SkipWhile(line => !line.StartsWith(heading, StringComparison.Ordinal)).Skip(1).TakeWhile(line => line.StartsWith("  ", StringComparison.Ordinal));

    private const string Sample = "public const uint WM_CLOSE = 16;|public const int UiaItemStatusPropertyId = 30028;|public const int HWND_TOPMOST = -1;|" +
        "public const int WAVE_FORMAT_G726ADPCM = 100;|public enum DeviceState { Active = 1, All = 15 }|public const int MaxItems = 42;|" +
        // An entry for an import also needs facts from the documentation, so it is not drafted.
        "[global::System.Runtime.InteropServices.DllImport(\"kernel32.dll\")] internal static extern int CloseHandle(nint handle);";

    private static string SampleSource => Constants(string.Join($"\n    {Pending}\n    ", Sample.Split('|')));

    [Fact(Timeout = 600000)]
    public void What_needs_a_decision_comes_first()
    {
        using var project = new TemporaryComponent();
        var result = Draft(project, SampleSource);
        Assert.Equal((0, ""), (result.Exit, result.Error));
        string[] lines = result.Output.ReplaceLineEndings("\n").TrimEnd().Split('\n');
        Assert.Equal("The code contradicts Windows. Correct it. If the name means something else here, move the entry to the list \"unrelated\":", lines[0]);
        Assert.Matches(@"^  Constants\.cs\(\d+\): Probe\.Constants\.UiaItemStatusPropertyId, compared with Windows\.Win32\.UI\.UIA_PROPERTY_ID\.UIA_ItemStatusPropertyId$", lines[1]);
        Assert.Equal("    value: failed (expected 30026, found 30028)", lines[2]);
        Assert.Matches(@"WAVE_FORMAT_G726ADPCM$", lines[3]);
        Assert.Equal("HAIRS cannot judge these. Complete the entry, or check the declaration yourself:", lines[5]);
        Assert.Equal("    HAIRS found no clear counterpart for All. Name it in members.", lines[7]);
        Assert.Equal("No entry, because Windows does not have the name:", lines[9]);
        Assert.Matches(@"^  Constants\.cs\(\d+\): Probe\.Constants\.MaxItems$", lines[10]);
        Assert.Matches(@"^  Constants\.cs\(\d+\): Probe\.Constants\.CloseHandle\(nint\)$", lines[11]);
        Assert.Equal("Results of the new entries: 2 passed, 2 failed, 1 incomplete, 0 ambiguous", lines[12]);
        Assert.Equal("Wrote 5 entries to references/windows.json. They count only after a person has gone through them and pinned the file in the policy: " +
            DeterministicVerification.Fingerprint(project.ReadBytes("references/windows.json")), lines[13]);
        Assert.Equal(14, lines.Length);
    }

    // Until a person pins the draft, nothing counts. After that, the check gives what the draft has announced.
    [Fact(Timeout = 600000)]
    public void The_check_gives_what_the_draft_announces()
    {
        using var project = new TemporaryComponent();
        Prepare(project, SampleSource);
        project.Write("hairs.config.json", project.Read("hairs.config.json").Replace("\"schema\": 1,", "\"schema\": 1, \"namedValues\": \"reviewed\","));
        Assert.Equal(0, project.Run("generate", "--root", project.Root).Exit);
        Assert.Contains("Results of the new entries: 2 passed, 2 failed, 1 incomplete, 0 ambiguous", Draft(project, null).Output);
        JsonObject policy = new()
        {
            ["schema"] = 1, ["reviewer"] = "Test Reviewer", ["rulesetVersion"] = DeterministicVerification.RulesetVersion, ["verifierFingerprint"] = "",
            ["references"] = new JsonArray(new JsonObject { ["file"] = "references/windows.json", ["fingerprint"] = "" }),
        };
        project.Write("verification.json", policy.ToJsonString());
        string before = project.Run("check", "--root", project.Root, "--release").Output;
        Assert.Contains("J12 verification.json cannot be applied", before);
        Assert.DoesNotContain("[win32-constant]", before);

        JsonNode check = JsonNode.Parse(project.Run("check", "--root", project.Root, "--json", "-").Output)!["deterministicVerification"]!;
        policy["verifierFingerprint"] = check["verifierFingerprint"]!.GetValue<string>();
        policy["references"]![0]!["fingerprint"] = DeterministicVerification.Fingerprint(project.ReadBytes("references/windows.json"));
        project.Write("verification.json", policy.ToJsonString());
        string after = project.Run("check", "--root", project.Root, "--release").Output;
        Assert.Contains("  Catalog references/windows.json: " + policy["references"]![0]!["fingerprint"]!.GetValue<string>() + " (Microsoft.Windows.SDK.Win32Metadata 71, tier 2)", after);
        Assert.Contains("Probe.Constants.WM_CLOSE [win32-constant] passed (deterministic release evidence)", after);
        Assert.Contains("  Results: 2 passed, 2 failed, 1 incomplete, 0 ambiguous", after);
        Assert.Contains("  Without a reference: 1 import and 1 constant", after);
        Assert.Contains("J12 Probe.Constants.UiaItemStatusPropertyId contradicts its approved reference (Microsoft.Windows.SDK.Win32Metadata 71, " +
            "Windows.Win32.UI.UIA_PROPERTY_ID.UIA_ItemStatusPropertyId): value is 30028, and the reference says 30026.", after);
    }

    [Fact(Timeout = 600000)]
    public void A_dry_run_writes_nothing()
    {
        using var project = new TemporaryComponent();
        var result = Draft(project, SampleSource, "--dry-run");
        Assert.Equal((0, ""), (result.Exit, result.Error));
        Assert.EndsWith("Dry run: nothing was written. 5 entries would be added to references/windows.json.", result.Output.TrimEnd());
        Assert.False(Directory.Exists(project.PathOf("references")));
    }

    // Whoever extends a catalog finds the old part unchanged, however it is written.
    [Theory(Timeout = 600000)]
    [InlineData("drafted")]
    [InlineData("by hand")]
    [InlineData("windows line ends")]
    [InlineData("byte order mark")]
    [InlineData("without entries")]
    public void A_catalog_is_extended_without_changing_it(string kind)
    {
        using var project = new TemporaryComponent();
        Prepare(project, Constants("public const uint WM_CLOSE = 16;"));
        string pin = "{\"version\":\"71\",\"file\":\"Windows.Win32.winmd\",\"fingerprint\":\"" + DeterministicVerification.Fingerprint(Win32ConstantTests.Metadata.Value) + "\"}";
        string byHand = """
            { "entries" : [ { "subject": "Probe.Constants.WM_CLOSE", "file": "Constants.cs", "assembly": "Probe", "locator": "WinUser.h, \"entries\": [",
                "scope": "win32-constant", "win32": { "member": "WM_CLOSE", "metadataType": "Windows.Win32.UI.Apis", "metadata": PIN } } ],
              "tier": 2, "version": "71", "reference": "Test specification", "schema": 1 }
            """.ReplaceLineEndings(kind == "windows line ends" ? "\r\n" : "\n").Replace("PIN", pin);
        if (kind == "drafted")
            Assert.Equal(0, Draft(project, null).Exit);
        else if (kind == "without entries")
            project.Write("references/windows.json", "{\"schema\":1,\"reference\":\"Test specification\",\"version\":\"71\",\"tier\":2,\"metadata\":" + pin + ",\"entries\":[]}");
        else
            project.Write("references/windows.json", byHand, kind == "byte order mark");
        byte[] before = project.ReadBytes("references/windows.json");
        int kept = kind == "without entries" ? 0 : 1;

        // Nothing new, so nothing is written. An empty catalog gets the first entry.
        if (kept == 1)
        {
            Assert.Equal("Nothing to add to references/windows.json.", Run(project, "--catalog", "references/windows.json").Output.TrimEnd());
            Assert.Equal(before, project.ReadBytes("references/windows.json"));
        }

        Prepare(project, Constants($"public const uint WM_CLOSE = 16;\n    {Pending}\n    public const uint WM_QUIT = 18;\n    {Pending}\n    public const int ERROR_BUSY = 170;"));
        var result = Run(project, "--catalog", "references/windows.json");
        Assert.Equal((0, ""), (result.Exit, result.Error));
        Assert.Contains($"Results of the new entries: {3 - kept} passed, 0 failed, 0 incomplete, 0 ambiguous", result.Output);
        Assert.Contains($"Wrote {3 - kept} entries to references/windows.json{(kept == 0 ? "." : ", after the 1 that it had.")} They count only after", result.Output);

        byte[] after = project.ReadBytes("references/windows.json");
        int same = before.AsSpan().CommonPrefixLength(after);
        Assert.True(after.AsSpan().EndsWith(before.AsSpan(same)), "The old text has changed.");
        string text = Encoding.UTF8.GetString(after);
        Assert.Equal(kind == "byte order mark", text.StartsWith('\uFEFF'));
        Assert.Equal(kind == "windows line ends", text.Contains("\r\n"));
        Assert.Equal(kind == "windows line ends" ? 0 : text.Count(character => character == '\n'), text.Replace("\r\n", "").Count(character => character == '\n'));
        JsonArray entries = JsonNode.Parse(text.TrimStart('\uFEFF'))!["entries"]!.AsArray();
        Assert.Equal(["Probe.Constants.WM_CLOSE", "Probe.Constants.WM_QUIT", "Probe.Constants.ERROR_BUSY"], entries.Select(entry => entry!["subject"]!.GetValue<string>()));
        Assert.Equal(kind is "drafted" or "without entries", entries[^1]!["win32"]!["metadata"] is null);
    }

    [Fact(Timeout = 600000)]
    public void What_another_catalog_mentions_gets_no_second_entry()
    {
        using var project = new TemporaryComponent();
        Verify(project, Constants($"public const uint WM_CLOSE = 16;\n    {Pending}\n    public const uint WM_QUIT = 18;"), new
        {
            file = "Constants.cs", assembly = "Probe", subject = "Probe.Constants.WM_CLOSE", scope = "literal-constant-declaration", locator = "§1", declaration = "public const uint WM_CLOSE = 16;",
        });
        project.WriteBytes("Windows.Win32.winmd", Win32ConstantTests.Metadata.Value);
        Assert.Equal(0, Run(project, New).Exit);
        Assert.Equal("Probe.Constants.WM_QUIT", Assert.Single(JsonNode.Parse(project.Read("references/windows.json"))!["entries"]!.AsArray())!["subject"]!.GetValue<string>());

        // The policy can name the new catalog before it exists.
        File.Delete(project.PathOf("references/windows.json"));
        project.Write("verification.json", project.Read("verification.json").Replace("\"reference.json\"", "\"references/windows.json\""));
        Assert.Contains("Wrote 2 entries", Run(project, New).Output);
    }

    // What a person has set aside does not come back.
    [Fact(Timeout = 600000)]
    public void An_unrelated_declaration_is_left_out()
    {
        using var project = new TemporaryComponent();
        Draft(project, SampleSource);
        JsonObject catalog = JsonNode.Parse(project.Read("references/windows.json"))!.AsObject();
        JsonArray entries = catalog["entries"]!.AsArray();
        JsonNode moved = entries.Single(entry => entry!["subject"]!.GetValue<string>() == "Probe.Constants.WAVE_FORMAT_G726ADPCM")!;
        entries.Remove(moved);
        project.Write("references/windows.json", catalog.ToJsonString());
        Assert.Contains("Wrote 1 entry to references/windows.json, after the 4 that it had.", Run(project, "--catalog", "references/windows.json").Output);

        // The whole entry can move there. The output says that something is left out.
        catalog["unrelated"] = new JsonArray(moved);
        project.Write("references/windows.json", catalog.ToJsonString());
        string[] lines = Run(project, "--catalog", "references/windows.json").Output.ReplaceLineEndings("\n").TrimEnd().Split('\n');
        Assert.Equal(["Left out, because a catalog lists them as unrelated: 1 declaration", "Nothing to add to references/windows.json."], lines[^2..]);

        // It also counts for another catalog of the policy, but not for a declaration of the same name somewhere else.
        project.Write("verification.json", "{\"schema\":1,\"references\":[{\"file\":\"references/windows.json\"}]}");
        Assert.Contains("Left out, because a catalog lists them as unrelated: 1 declaration", Run(project, "--catalog", "other.json", "--metadata", "Windows.Win32.winmd", "--metadata-version", "71").Output);
        moved["file"] = "Other.cs";
        project.Write("references/windows.json", catalog.ToJsonString());
        Assert.Contains("Wrote 1 entry to references/windows.json, after the 4 that it had.", Run(project, "--catalog", "references/windows.json").Output);
        moved["file"] = null;
        project.Write("references/windows.json", catalog.ToJsonString());
        Assert.Contains("One of the unrelated declarations in references/windows.json has no file, assembly or subject.", Run(project, "--catalog", "references/windows.json").Error);
    }

    // The file is written next to the old one and then moved, so a full disk cannot leave half of it.
    [Fact(Timeout = 600000)]
    public void The_file_is_replaced_without_a_trace()
    {
        using var project = new TemporaryComponent();
        Draft(project, SampleSource);
        Assert.Equal(["windows.json"], Directory.EnumerateFileSystemEntries(project.PathOf("references")).Select(path => Path.GetFileName(path)!));
        project.Write("Constants.cs", SampleSource.Replace("MaxItems", "WM_QUIT"));
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(project.PathOf("references/windows.json"), mode);
        Assert.Contains("Wrote 1 entry", Run(project, "--catalog", "references/windows.json").Output);
        if (!OperatingSystem.IsWindows())
            Assert.Equal(mode, File.GetUnixFileMode(project.PathOf("references/windows.json")));
        Assert.Equal(["windows.json"], Directory.EnumerateFileSystemEntries(project.PathOf("references")).Select(path => Path.GetFileName(path)!));
    }

    [Theory(Timeout = 600000)]
    [InlineData("src", "Probe.Constants.WM_CLOSE", "Probe.More.WM_QUIT")]
    [InlineData("src/", "Probe.Constants.WM_CLOSE", "Probe.More.WM_QUIT")]
    [InlineData("src\\Windows", "Probe.More.WM_QUIT")]
    [InlineData("src/Windows/More.cs", "Probe.More.WM_QUIT")]
    public void A_path_restricts_the_draft(string path, params string[] subjects)
    {
        using var project = new TemporaryComponent();
        Prepare(project, Constants("public const uint WM_CLOSE = 16;"), "src/Constants.cs");
        project.Write("src/Windows/More.cs", Constants("public const uint WM_QUIT = 18;").Replace("class Constants", "class More"));
        project.Write("src2/Other.cs", Constants("public const int ERROR_BUSY = 170;").Replace("class Constants", "class Other"));
        Assert.Equal(0, Run(project, [.. New, "--path", path]).Exit);
        Assert.Equal(subjects, JsonNode.Parse(project.Read("references/windows.json"))!["entries"]!.AsArray().Select(entry => entry!["subject"]!.GetValue<string>()));
    }

    [Theory(Timeout = 600000)]
    [InlineData("--catalog|references/windows.json", "references/windows.json does not exist yet. A new catalog needs --metadata and --metadata-version.")]
    [InlineData("--catalog|references/windows.json|--metadata|Windows.Win32.winmd", "references/windows.json does not exist yet. A new catalog needs --metadata and --metadata-version.")]
    [InlineData("--metadata|Windows.Win32.winmd|--metadata-version|71", "draft-catalog needs --catalog <file>")]
    [InlineData("--catalog|new.json|--metadata|Missing.winmd|--metadata-version|71", "'Missing.winmd' does not exist.")]
    [InlineData("--catalog|new.json|--metadata|Constants.cs|--metadata-version|71", null)]
    [InlineData("--catalog|../new.json|--metadata|Windows.Win32.winmd|--metadata-version|71", "'../new.json' cannot be a catalog. Expected a component-relative path with forward slashes and without control characters.")]
    [InlineData("--catalog|new.json|--metadata|../Windows.Win32.winmd|--metadata-version|71", "'../Windows.Win32.winmd' cannot be read. Expected a component-relative path with forward slashes and without control characters.")]
    [InlineData("--catalog|hairs.config.json", null)]
    [InlineData("--catalog|old.json|--metadata|Other.winmd", "old.json pins Windows.Win32.winmd in version 71. Use another file for another source.")]
    [InlineData("--catalog|old.json|--metadata-version|72", "old.json pins Windows.Win32.winmd in version 71. Use another file for another source.")]
    [InlineData("--catalog|changed.json", "'Windows.Win32.winmd' differs from what changed.json pins. Its fingerprint is sha256:")]
    [InlineData("--catalog|format.json", "format.json is not a catalog for a single metadata file. Use another file for the draft.")]
    [InlineData("--catalog|mixed.json", "mixed.json is not a catalog for a single metadata file. Use another file for the draft.")]
    [InlineData("--catalog|invalid.json", "Entry 1 of invalid.json is incomplete or has an unknown scope.")]
    [InlineData("--catalog|old.json|--path|missing", "--path: 'missing' contains no covered file. The path is relative to the root.")]
    [InlineData("--catalog|old.json|--json|-", "'--json' is not an option of 'assurance draft-catalog'")]
    public void A_draft_that_cannot_be_written_says_why(string arguments, string? reason)
    {
        using var project = new TemporaryComponent();
        Prepare(project, Constants("public const uint WM_CLOSE = 16;"));
        string pin = "\"metadata\":{\"file\":\"Windows.Win32.winmd\",\"version\":\"71\",\"fingerprint\":\"" + DeterministicVerification.Fingerprint(Win32ConstantTests.Metadata.Value) + "\"}";
        string old = "{\"schema\":1,\"reference\":\"Test\",\"version\":\"71\",\"tier\":2," + pin + ",\"entries\":[]}";
        project.Write("old.json", old);
        project.Write("changed.json", old.Replace("sha256:", "sha256:0"));
        project.Write("invalid.json", old.Replace("[]", "[{}]"));
        string entry = "{\"file\":\"a\",\"assembly\":\"b\",\"subject\":\"c\",\"scope\":\"win32-constant\",\"locator\":\"d\",\"win32\":{\"metadataType\":\"e\"PIN}}";
        project.Write("mixed.json", old.Replace("[]", $"[{entry.Replace("PIN", "")},{entry.Replace("PIN", "," + pin.Replace("Windows.Win32.winmd", "Other.winmd"))}]"));
        project.Write("format.json", "{\"schema\":1,\"reference\":\"Test\",\"version\":\"71\",\"tier\":2,\"entries\":[{\"file\":\"a\",\"assembly\":\"b\",\"subject\":\"c\",\"scope\":\"literal-constant-declaration\",\"locator\":\"d\",\"declaration\":\"e\"}]}");
        string[] before = [.. Directory.EnumerateFileSystemEntries(project.Root, "*", SearchOption.AllDirectories).Order()];
        string configuration = project.Read("hairs.config.json");

        var result = Run(project, arguments.Split('|'));
        Assert.Equal((2, ""), (result.Exit, result.Output));
        Assert.StartsWith("hairs assurance: " + reason, result.Error);
        Assert.Equal(before, Directory.EnumerateFileSystemEntries(project.Root, "*", SearchOption.AllDirectories).Order());
        Assert.Equal((old, configuration), (project.Read("old.json"), project.Read("hairs.config.json")));
    }

    // A catalog can name the metadata once. An entry can still name its own.
    [Fact(Timeout = 600000)]
    public void Entries_use_the_metadata_of_their_catalog()
    {
        using var project = new TemporaryComponent();
        Draft(project, Constants($"public const uint WM_CLOSE = 16;\n    {Pending}\n    public const uint WM_QUIT = 18;"));
        JsonObject catalog = JsonNode.Parse(project.Read("references/windows.json"))!.AsObject();
        Assert.All(catalog["entries"]!.AsArray(), entry => Assert.Null(entry!["win32"]!["metadata"]));
        catalog["entries"]![1]!["win32"]!["metadata"] = new JsonObject { ["file"] = "Missing.winmd", ["version"] = "72", ["fingerprint"] = "sha256:00" };
        project.Write("references/windows.json", catalog.ToJsonString());

        string output = Approve(project, "references/windows.json");
        Assert.Contains("Probe.Constants.WM_CLOSE [win32-constant] passed", output);
        Assert.Contains("Probe.Constants.WM_QUIT [win32-constant] incomplete", output);
        Assert.Contains("J12 references/windows.json cannot be applied in full, so 1 of its entries could not be compared. The pinned file 'Missing.winmd' does not exist.", output);
    }

    // Whoever follows the output can end up with a catalog that has nothing but unrelated declarations. The others still count.
    [Fact(Timeout = 600000)]
    public void A_catalog_can_have_only_unrelated_declarations()
    {
        using var project = new TemporaryComponent();
        Prepare(project, Constants("public const uint WM_CLOSE = 17;"));
        project.Write("Other.cs", Constants("public const int Idle = 1;").Replace("class Constants", "class Other"));
        string[] metadata = ["--metadata", "Windows.Win32.winmd", "--metadata-version", "71"];
        Run(project, ["--catalog", "a.json", "--path", "Constants.cs", .. metadata]);
        Assert.Contains("Probe.Other.Idle, compared with Windows.Win32.UI.STATUS.Idle", Run(project, ["--catalog", "b.json", "--path", "Other.cs", .. metadata]).Output);

        JsonObject catalog = JsonNode.Parse(project.Read("b.json"))!.AsObject();
        JsonNode moved = catalog["entries"]![0]!;
        catalog["entries"] = new JsonArray();
        project.Write("b.json", catalog.ToJsonString());
        Assert.Contains("J12 verification.json cannot be applied, so nothing was compared with a reference. b.json has no entries.", Approve(project, "a.json", "b.json"));

        catalog["unrelated"] = new JsonArray(moved.DeepClone());
        project.Write("b.json", catalog.ToJsonString());
        string output = Approve(project, "a.json", "b.json");
        Assert.DoesNotContain("cannot be applied", output);
        Assert.Contains("J12 Probe.Constants.WM_CLOSE contradicts its approved reference", output);
        Assert.Contains("Results: 0 passed, 1 failed, 0 incomplete, 0 ambiguous", output);
    }

    /// <summary>Pins the catalogs in a policy, as a person does, and returns the output of the check.</summary>
    private static string Approve(TemporaryComponent project, params string[] catalogs)
    {
        JsonObject policy = new()
        {
            ["schema"] = 1, ["reviewer"] = "Test Reviewer", ["rulesetVersion"] = DeterministicVerification.RulesetVersion, ["verifierFingerprint"] = "",
            ["references"] = new JsonArray([.. catalogs.Select(file => new JsonObject { ["file"] = file, ["fingerprint"] = DeterministicVerification.Fingerprint(project.ReadBytes(file)) })]),
        };
        project.Write("verification.json", policy.ToJsonString());
        policy["verifierFingerprint"] = JsonNode.Parse(project.Run("check", "--root", project.Root, "--json", "-").Output)!["deterministicVerification"]!["verifierFingerprint"]!.GetValue<string>();
        project.Write("verification.json", policy.ToJsonString());
        return project.Run("check", "--root", project.Root).Output;
    }

    private static readonly string[] New = ["--catalog", "references/windows.json", "--metadata", "Windows.Win32.winmd", "--metadata-version", "71"];

    /// <param name="source">The code of the component, or null to leave it as it is.</param>
    private static (int Exit, string Output, string Error) Draft(TemporaryComponent project, string? source, params string[] options)
    {
        if (source is not null)
            Prepare(project, source);
        return Run(project, [.. New, .. options]);
    }

    private static (int Exit, string Output, string Error) Run(TemporaryComponent project, params string[] options) =>
        project.Run(["draft-catalog", "--root", project.Root, .. options]);

    private static void Prepare(TemporaryComponent project, string source, string file = "Constants.cs")
    {
        project.Project("Probe.csproj");
        project.Write("hairs.config.json", """
            {
              "schema": 1,
              "projects": ["Probe.csproj"],
              "verificationPolicy": "verification.json",
              "spdx": {"copyright": ["2026 HAIRS contributors"], "license": "Apache-2.0"}
            }
            """);
        project.Write(file, source);
        project.WriteBytes("Windows.Win32.winmd", Win32ConstantTests.Metadata.Value);
    }
}
