// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hairs.Cli.Assurance;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Hairs.Tests.DeterministicVerificationTests;

namespace Hairs.Tests;

/// <summary>Constants, enums, GUIDs and handles compared with the Windows metadata, as the scope win32-constant does.</summary>
public sealed class Win32ConstantTests
{
    private const string Audio = "73647561-0000-0010-8000-00aa00389b71";
    private const string Callback = "27d4eaaf-28a6-4ca5-9aab-e678168b9527";
    private const string Enumerator = "bcde0395-e52f-467c-8e3d-c4579291692e";

    // The shapes that Windows.Win32.winmd has. The image is read as data and never loaded.
    internal static readonly Lazy<byte[]> Metadata = new(() =>
    {
        const string sdk = """
            using System;
            using Windows.Win32.Foundation;
            using Windows.Win32.Foundation.Metadata;
            namespace Windows.Win32.Foundation.Metadata
            {
                public sealed class GuidAttribute : Attribute { public GuidAttribute(uint a, ushort b, ushort c, byte d, byte e, byte f, byte g, byte h, byte i, byte j, byte k) { } }
                public sealed class ConstantAttribute : Attribute { public ConstantAttribute(string value) { } }
                public sealed class SupportedArchitectureAttribute : Attribute { public SupportedArchitectureAttribute(Architecture architecture) { } }
                [Flags] public enum Architecture { None = 0, X86 = 1, X64 = 2, Arm64 = 4, All = 7 }
            }
            namespace Windows.Win32.Foundation
            {
                public enum HRESULT { }
                public enum HANDLE : long { }
                public enum DEVPROP_BOOLEAN : byte { }
                public struct PROPERTYKEY { }
            }
            namespace Windows.Win32.UI
            {
                public static class Apis
                {
                    public const uint WM_CLOSE = 16;
                    public const uint WM_QUIT = 18;
                    public const uint MCI_OPEN = 0x803;
                    public const uint MCI_SETAUDIO = 0x873;
                    public const uint MCI_SET_AUDIO = 0x800;
                    public const uint HTCLIENT = 1;
                    public const uint HTCAPTION = 2;
                    public const uint CODE_LATE = 9;
                    public const uint CODE_TWICE = 1;
                    public const uint GROUP_TWO = 2;
                    public const uint GROUP_THREE = 3;
                    [Guid(26, 2, 3, 4, 5, 6, 7, 8, 9, 10, 1)] public static readonly Guid FOLDERID_HomeGroup;
                    public const uint DEVICE_STATEMASK_ALL = 15;
                    public const int ERROR_BUSY = 170;
                    [Guid(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public static readonly Guid CLSID_ImagingFactory;
                    [Guid(2, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public static readonly Guid FrameTime;
                    public const HRESULT E_ACCESSDENIED = (HRESULT)(-2147024891);
                    public const HANDLE HKEY_CURRENT_USER = (HANDLE)(-2147483647);
                    public const HANDLE HWND_TOPMOST = (HANDLE)(-1);
                    public const string WC_BUTTONW = "Button";
                    public const string WC_EDITW = "Edit";
                    public const uint FOLDER_PublicDesktop = 7;
                    public const uint NO_ERROR = 0;
                    public const uint PROC_THREAD_ATTRIBUTE_HANDLE_LIST = 0x20002;
                    public const uint VENDOR_TAG = 5;
                    public const string TAG = "tag";
                    public const DEVPROP_BOOLEAN DEVPROP_TRUE = (DEVPROP_BOOLEAN)255;
                    public const string STR_ID = "{73647561-0000-0010-8000-00AA00389B71}";
                    public const string PROC_NAME = "LsaApLogonUser\0";
                    public const double RATIO = 1.414213562;
                    public const float SCALE = 0.5f;
                    [Constant("{1, 2, 3}, 4")] public static readonly PROPERTYKEY PKEY_Name;
                    [Guid(0x73647561, 0, 0x10, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, 0x71)] public static readonly Guid MFMediaType_Audio;
                }
                [Guid(0x27D4EAAF, 0x28A6, 0x4CA5, 0x9A, 0xAB, 0xE6, 0x78, 0x16, 0x8B, 0x95, 0x27)] public interface IWiaTransferCallback { }
                [Guid(0xBCDE0395, 0xE52F, 0x467C, 0x8E, 0x3D, 0xC4, 0x57, 0x92, 0x91, 0x69, 0x2E)] public struct MMDeviceEnumerator { }
                public enum UIA_PROPERTY_ID { UIA_ItemStatusPropertyId = 30026, UIA_IsExpandCollapsePatternAvailablePropertyId = 30028 }
                public enum ToggleState { ToggleState_Off, ToggleState_On, ToggleState_Indeterminate }
                public enum D3D_FEATURE_LEVEL { D3D_FEATURE_LEVEL_9_1 = 0x9100, D3D_FEATURE_LEVEL_10_0 = 0xA000 }
                public enum WHV_MAP_GPA_RANGE_FLAGS { WHvMapGpaRangeFlagRead = 1, WHvMapGpaRangeFlagReset = 2 }
                public enum DEVICE_STATE : uint { DEVICE_STATE_ACTIVE = 1, DEVICE_STATE_DISABLED = 2 }
                public enum EDataFlow { eRender, eCapture, EDataFlow_enum_count }
                public enum RESULT_CODE { RESULT_NOERROR, RESULT_BUSY }
                public enum FORCE { FORCE_ALL = -1, FORCE_NONE = 0 }
                public enum MANY { PLACE }
                public enum SECURITY_INFORMATION : uint { DACL_SECURITY_INFORMATION = 4, PROTECTED_DACL_SECURITY_INFORMATION = 0x80000000 }
                public enum WAVE_FORMAT { WAVE_FORMAT_G726_ADPCM = 100, WAVE_FORMAT_G726ADPCM = 320 }
                public enum GENERIC_RIGHTS : uint { GENERIC_READ = 0x80000000 }
                public enum PROC_THREAD_ATTRIBUTE_NUM : uint { ProcThreadAttributeHandleList = 2 }
                [Guid(11, 2, 3, 4, 5, 6, 7, 8, 9, 10, 1)] public interface IImagingFactory { }
                public enum WIN32_ERROR : uint { ERROR_BUSY = 170, ERROR_FILE_NOT_FOUND = 2, ERROR_NO_LINK = 5 }
                public enum ENCODER { ENCODER_FRAME_TIME = 2, ENCODER_WM_CLOSE = 17, ENCODER_IDLE = 3 }
                public enum ALL_GROUPS { GROUP_ONE = 1 }
                public enum SAME_ONES { SAME_ONE = 1, SAME_TWO = 2 }
                public enum SAME_TWOS { SAME_ONE = 1, SAME_TWO = 2 }
                public enum OLD_TOGGLE_STATE { OLD_TOGGLE_STATE_OFF = 5 }
                public enum NEW_TOGGLE_STATE { NEW_TOGGLE_STATE_OFF, NEW_TOGGLE_STATE_ON }
                public enum REASON { NotReady = 1, IS_NORMAL = 1 }
                public enum EVENT { EVENT_NOT_READY = 5, EVENT_ISNORMAL = 0, EVENT_WMMOUSELEAVE = 7 }
                public enum LEVEL { Low = 1 }
                public enum PRF_MONITOR { PRF_NONE = 0, PRF_ALL = 7, PRF_MONITOR_ALL = 3 }
                public enum LEVEL_FLAGS { LEVEL_LOW = 4 }
                public enum STATUS { FileNotFound = 10, Idle = 3, Link = 6, ALONE = 7 }
                public enum CODE { CODE_NO_ERROR, CODE_BUSY }
                public enum VIRTUAL_KEY : ushort { VK_RETURN = 13, VK_DELETE = 46, VK_XBUTTON1 = 5, VK_XBUTTON2 = 6 }
                public enum MOUSE_DATA : ushort { XBUTTON1 = 1, XBUTTON2 = 2 }
                public enum KEYMODIFIERS : uint { KEYMOD_SHIFT = 1, KEYMOD_ALT = 4 }
                public enum HOT_KEY_MODIFIERS : uint { MOD_ALT = 1, MOD_SHIFT = 4 }
                public enum IconIdentifier { Icon_Error = 32513, Icon_Question = 32514 }
                public enum MESSAGEBOX_STYLE : uint { MB_ICONERROR = 16, MB_ICONQUESTION = 32 }
                public enum TCPSTATE { TCPSTATE_CLOSED, TCPSTATE_LISTEN, TCPSTATE_SYN_SENT }
                public enum MIB_TCP_STATE { MIB_TCP_STATE_CLOSED = 1, MIB_TCP_STATE_LISTEN, MIB_TCP_STATE_SYN_SENT }
                [Guid(27, 2, 3, 4, 5, 6, 7, 8, 9, 10, 1)] public struct HomeGroup { }
                public enum FILE_ACCESS_RIGHTS : uint { DELETE = 0x10000 }
                [Guid(21, 2, 3, 4, 5, 6, 7, 8, 9, 10, 1)] public struct ShellItem { }
                [Guid(22, 2, 3, 4, 5, 6, 7, 8, 9, 10, 1)] public interface IShellItem { }
                [Guid(23, 2, 3, 4, 5, 6, 7, 8, 9, 10, 1)] public interface IContextMenu { }
                [Guid(25, 2, 3, 4, 5, 6, 7, 8, 9, 10, 1)] public interface IMapMIMEToCLSID { }
                namespace Mmc { [Guid(24, 2, 3, 4, 5, 6, 7, 8, 9, 10, 1)] public interface ContextMenu { } }
                namespace Controls { public static class Apis { public const uint WM_MOUSELEAVE = 675; public const uint MCI_OPEN = 1; public const uint CODE_TWICE = 2; } }
                public enum REGISTER_SET { X64RegisterRax, X64RegisterRbx, X64RegisterCs, X64RegisterSysenterCs, X64RegisterTsc, RegisterReferenceTsc }
                public enum SHARED_NAME { One, Both }
                namespace Other { public enum SHARED_NAME { Two, Both } }
                public enum MANY_A { Many = 1 } public enum MANY_B { Many = 2 } public enum MANY_C { Many = 3 }
                public enum MANY_D { Many = 4 } public enum MANY_E { Many = 5 } public enum MANY_F { Many = 6 }
                public enum OUTPUT_STATE { Disabled = 1 }
                public enum INPUT_STATE { Disabled = 2 }
                public enum FILE_RIGHTS : uint { FILE_GENERIC_READ = 0x00120089, FILE_READ_DATA = 1 }
                public enum IF_ACCESS { IF_ACCESS_POINT_TO_POINT = 3, IF_ACCESS_POINTTOPOINT = 3, IF_ACCESS_IN_PUTS = 1, IF_ACCESS_INPUTS = 2 }
                [SupportedArchitecture(Architecture.X64)] public enum REGISTER_NAME { REGISTER_RAX = 0, REGISTER_PENDING = 1 }
                [SupportedArchitecture(Architecture.Arm64)] public enum REGISTER_NAMF { REGISTER_X0 = 0x20000, REGISTER_PENDING = 7 }
            }
            """;
        string many = string.Join(", ", Enumerable.Range(0, 30).Select(index => $"MANY_{index}"));
        var compilation = CSharpCompilation.Create("Windows.Win32", [CSharpSyntaxTree.ParseText(sdk.Replace("PLACE", many))],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)], new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var buffer = new MemoryStream();
        var emitted = compilation.Emit(buffer);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));

        // C# refuses two types of one name, but the metadata has them, one for each processor.
        byte[] image = buffer.ToArray();
        int second = image.AsSpan().IndexOf("REGISTER_NAMF\0"u8);
        "REGISTER_NAME"u8.CopyTo(image.AsSpan(second));

        // It also has no constant of a struct type. HANDLE becomes a struct with a field of the size of a pointer.
        using var pe = new PEReader(new MemoryStream(buffer.ToArray()));
        MetadataReader reader = pe.GetMetadataReader();
        TypeDefinitionHandle handle = reader.TypeDefinitions.Single(type => reader.GetString(reader.GetTypeDefinition(type).Name) == "HANDLE");
        TypeReferenceHandle valueType = reader.TypeReferences.Single(type => reader.GetString(reader.GetTypeReference(type).Name) == "ValueType");
        FieldDefinition field = reader.GetFieldDefinition(reader.GetTypeDefinition(handle).GetFields().First());
        int metadata = pe.PEHeaders.MetadataStartOffset;
        int row = metadata + reader.GetTableMetadataOffset(TableIndex.TypeDef) + (MetadataTokens.GetRowNumber(handle) - 1) * reader.GetTableRowSize(TableIndex.TypeDef);
        // Flags, two names, and then the base type, whose two lowest bits say that it is a reference.
        int extends = row + 4 + 2 * (reader.GetHeapSize(HeapIndex.String) > ushort.MaxValue ? 4 : 2);
        BitConverter.GetBytes((ushort)(MetadataTokens.GetRowNumber(valueType) << 2 | 1)).CopyTo(image, extends);
        image[metadata + reader.GetHeapMetadataOffset(HeapIndex.Blob) + MetadataTokens.GetHeapOffset(field.Signature) + 2] = (byte)SignatureTypeCode.IntPtr;

        // Its constants are stored in four bytes, whatever the size of a pointer. Only they have eight here.
        foreach (FieldDefinitionHandle constant in reader.FieldDefinitions)
        {
            ConstantHandle value = reader.GetFieldDefinition(constant).GetDefaultValue();
            if (!value.IsNil && reader.GetConstant(value).TypeCode == ConstantTypeCode.Int64)
                image[metadata + reader.GetTableMetadataOffset(TableIndex.Constant) + (MetadataTokens.GetRowNumber(value) - 1) * reader.GetTableRowSize(TableIndex.Constant)] =
                    (byte)ConstantTypeCode.Int32;
        }

        return image;
    });

    [Theory(Timeout = 600000)]
    [InlineData("public const uint WM_CLOSE = 0x0010;", "Apis", "WM_CLOSE", "passed", "value", "16", "16")]
    [InlineData("public const int WmClose = 16;", "Apis", "WM_CLOSE", "passed", "type", "uint", "int")]
    [InlineData("public const short Close = 16;", "Apis", "WM_CLOSE", "passed", "name", "WM_CLOSE", "Close")]
    [InlineData("public const uint WM_CLOSE = 17;", "Apis", "WM_CLOSE", "failed", "value", "16", "17")]
    [InlineData("public const string WM_CLOSE = \"16\";", "Apis", "WM_CLOSE", "failed", "value", "16", "\"16\"")]
    [InlineData("public const double WM_CLOSE = 16;", "Apis", "WM_CLOSE", "incomplete", "type", "uint", "double")]
    [InlineData("public const int E_ACCESSDENIED = unchecked((int)0x80070005);", "Apis", "E_ACCESSDENIED", "passed", "value", "-2147024891", "-2147024891")]
    [InlineData("public const uint E_ACCESSDENIED = 0x80070005;", "Apis", "E_ACCESSDENIED", "incomplete", "value", "-2147024891", "2147942405")]
    [InlineData("public const string WC_BUTTONW = \"Button\";", "Apis", "WC_BUTTONW", "passed", "value", "\"Button\"", "\"Button\"")]
    [InlineData("public const string WC_BUTTONW = \"Static\";", "Apis", "WC_BUTTONW", "failed", "value", "\"Button\"", "\"Static\"")]
    [InlineData("public const string WC_BUTTONW = \"BUTTON\";", "Apis", "WC_BUTTONW", "incomplete", "value", "\"Button\"", "\"BUTTON\"")]
    [InlineData("public const string PROC_NAME = \"LsaApLogonUser\";", "Apis", "PROC_NAME", "incomplete", "value", "\"LsaApLogonUser\\0\"", "\"LsaApLogonUser\"")]
    [InlineData("public const string WC_BUTTONW = \"Buttons\";", "Apis", "WC_BUTTONW", "failed", "value", "\"Button\"", "\"Buttons\"")]
    // Some functions need the braces, so another way to write the same ID is not certain.
    [InlineData("public const string STR_ID = \"{73647561-0000-0010-8000-00AA00389B71}\";", "Apis", "STR_ID", "passed", "type", "string", "string")]
    [InlineData("public const string STR_ID = \"" + Audio + "\";", "Apis", "STR_ID", "incomplete", "value", "\"{73647561-0000-0010-8000-00AA00389B71}\"", "\"" + Audio + "\"")]
    [InlineData("public const string STR_ID = \"" + Callback + "\";", "Apis", "STR_ID", "failed", "value", "\"{73647561-0000-0010-8000-00AA00389B71}\"", "\"" + Callback + "\"")]
    [InlineData("public static readonly Guid Id = new(\"" + Audio + "\");", "Apis", "STR_ID", "passed", "value", Audio, Audio)]
    [InlineData("public static readonly Guid Id = Guid.Empty;", "Apis", "STR_ID", "failed", "value", Audio, "00000000-0000-0000-0000-000000000000")]
    [InlineData("public const double Ratio = 1.414213562;", "Apis", "RATIO", "passed", "value", "1.414213562", "1.414213562")]
    [InlineData("public const float Ratio = 1.414213562f;", "Apis", "RATIO", "incomplete", "value", "1.414213562", "1.4142135")]
    [InlineData("public const double Ratio = 1.5;", "Apis", "RATIO", "failed", "value", "1.414213562", "1.5")]
    // A third of all constants share their value with another one, so the names have to fit too.
    [InlineData("public const int UiaItemStatusPropertyId = 30028;", "UIA_PROPERTY_ID", "UIA_ItemStatusPropertyId", "failed", "value", "30026", "30028")]
    [InlineData("public const int UiaItemStatusPropertyId = 30028;", "UIA_PROPERTY_ID", "UIA_IsExpandCollapsePatternAvailablePropertyId", "incomplete", "name", "UIA_IsExpandCollapsePatternAvailablePropertyId", "UiaItemStatusPropertyId")]
    [InlineData("public const uint PublicDesktop = 7;", "Apis", "FOLDER_PublicDesktop", "passed", "name", "FOLDER_PublicDesktop", "PublicDesktop")]
    [InlineData("public const uint Desktop = 7;", "Apis", "FOLDER_PublicDesktop", "incomplete", "name", "FOLDER_PublicDesktop", "Desktop")]
    // The C# name must not be that of another constant, in the same place or, if it leaves words out, anywhere.
    [InlineData("public const uint DACL_SECURITY_INFORMATION = 0x80000000;", "SECURITY_INFORMATION", "PROTECTED_DACL_SECURITY_INFORMATION", "incomplete", "name", "PROTECTED_DACL_SECURITY_INFORMATION", "DACL_SECURITY_INFORMATION")]
    [InlineData("public const int WAVE_FORMAT_G726ADPCM = 100;", "WAVE_FORMAT", "WAVE_FORMAT_G726_ADPCM", "incomplete", "name", "WAVE_FORMAT_G726_ADPCM", "WAVE_FORMAT_G726ADPCM")]
    [InlineData("public const int WaveFormatG726Adpcm = 100;", "WAVE_FORMAT", "WAVE_FORMAT_G726_ADPCM", "incomplete", "name", "WAVE_FORMAT_G726_ADPCM", "WaveFormatG726Adpcm")]
    [InlineData("public const int WAVE_FORMAT_G726_ADPCM = 100;", "WAVE_FORMAT", "WAVE_FORMAT_G726_ADPCM", "passed", "name", "WAVE_FORMAT_G726_ADPCM", "WAVE_FORMAT_G726_ADPCM")]
    [InlineData("public const uint GENERIC_READ = 0x00120089;", "FILE_RIGHTS", "FILE_GENERIC_READ", "incomplete", "name", "FILE_GENERIC_READ", "GENERIC_READ")]
    [InlineData("public const uint GenericRead = 0x00120089;", "FILE_RIGHTS", "FILE_GENERIC_READ", "incomplete", "name", "FILE_GENERIC_READ", "GenericRead")]
    [InlineData("public const uint FileGenericRead = 0x00120089;", "FILE_RIGHTS", "FILE_GENERIC_READ", "passed", "name", "FILE_GENERIC_READ", "FileGenericRead")]
    [InlineData("public const uint ReadData = 1;", "FILE_RIGHTS", "FILE_READ_DATA", "passed", "name", "FILE_READ_DATA", "ReadData")]
    [InlineData("public const uint PROC_THREAD_ATTRIBUTE_HANDLE_LIST = 2;", "PROC_THREAD_ATTRIBUTE_NUM", "ProcThreadAttributeHandleList", "incomplete", "name", "ProcThreadAttributeHandleList", "PROC_THREAD_ATTRIBUTE_HANDLE_LIST")]
    [InlineData("public const uint ProcThreadAttributeHandleList = 2;", "PROC_THREAD_ATTRIBUTE_NUM", "ProcThreadAttributeHandleList", "passed", "name", "ProcThreadAttributeHandleList", "ProcThreadAttributeHandleList")]
    // It has a namesake with the same value, or one that is no number.
    [InlineData("public const int POINT_TO_POINT = 3;", "IF_ACCESS", "IF_ACCESS_POINTTOPOINT", "passed", "name", "IF_ACCESS_POINTTOPOINT", "POINT_TO_POINT")]
    [InlineData("public const int PointToPoint = 3;", "IF_ACCESS", "IF_ACCESS_POINT_TO_POINT", "passed", "name", "IF_ACCESS_POINT_TO_POINT", "PointToPoint")]
    [InlineData("public const uint Tag = 5;", "Apis", "VENDOR_TAG", "passed", "name", "VENDOR_TAG", "Tag")]
    // An ID can end with the word for it, and leave out the letter of an interface. One for a class is none for an interface.
    [InlineData("static readonly Guid IWiaTransferCallbackId = new(\"" + Callback + "\");", "IWiaTransferCallback", null, "passed", "name", "IWiaTransferCallback", "IWiaTransferCallbackId")]
    [InlineData("static readonly Guid IidWiaTransferCallback = new(\"" + Callback + "\");", "IWiaTransferCallback", null, "passed", "name", "IWiaTransferCallback", "IidWiaTransferCallback")]
    [InlineData("static readonly Guid ClsidIWiaTransferCallback = new(\"" + Callback + "\");", "IWiaTransferCallback", null, "incomplete", "name", "IWiaTransferCallback", "ClsidIWiaTransferCallback")]
    [InlineData("static readonly Guid ImagingFactoryClassId = new(\"00000001-0002-0003-0405-060708090a0b\");", "Apis", "CLSID_ImagingFactory", "passed", "name", "CLSID_ImagingFactory", "ImagingFactoryClassId")]
    [InlineData("static readonly Guid IidImagingFactory = new(\"00000001-0002-0003-0405-060708090a0b\");", "Apis", "CLSID_ImagingFactory", "incomplete", "name", "CLSID_ImagingFactory", "IidImagingFactory")]
    // Words that say the opposite cannot be left out.
    [InlineData("public const uint ERROR = 0;", "Apis", "NO_ERROR", "incomplete", "name", "NO_ERROR", "ERROR")]
    [InlineData("public const uint NoError = 0;", "Apis", "NO_ERROR", "passed", "name", "NO_ERROR", "NoError")]
    // The type around a constant can complete its name.
    [InlineData("class VK { const uint DELETE = 46; }", "VIRTUAL_KEY", "VK_DELETE", "passed", "name", "VK_DELETE", "DELETE")]
    [InlineData("class VK { const uint DELETE = 65536; }", "VIRTUAL_KEY", "VK_DELETE", "failed", "value", "46", "65536")]
    [InlineData("class VK { const uint DELETE = 65536; }", "FILE_ACCESS_RIGHTS", "DELETE", "incomplete", "name", "DELETE", "DELETE")]
    [InlineData("class Rights { const uint DELETE = 65536; }", "FILE_ACCESS_RIGHTS", "DELETE", "passed", "name", "DELETE", "DELETE")]
    [InlineData("class VK { const uint Delete = 46; }", "VIRTUAL_KEY", "VK_DELETE", "passed", "name", "VK_DELETE", "Delete")]
    // A name with an underscore is complete, whatever the class is called.
    [InlineData("class Key { const uint MOD_SHIFT = 4; }", "HOT_KEY_MODIFIERS", "MOD_SHIFT", "passed", "name", "MOD_SHIFT", "MOD_SHIFT")]
    [InlineData("class Key { const uint MOD_SHIFT = 1; }", "KEYMODIFIERS", "KEYMOD_SHIFT", "incomplete", "name", "KEYMOD_SHIFT", "MOD_SHIFT")]
    [InlineData("class KEY { const uint MOD_SHIFT = 1; }", "KEYMODIFIERS", "KEYMOD_SHIFT", "passed", "name", "KEYMOD_SHIFT", "MOD_SHIFT")]
    [InlineData("class Key { const uint ModShift = 1; }", "KEYMODIFIERS", "KEYMOD_SHIFT", "incomplete", "name", "KEYMOD_SHIFT", "ModShift")]
    [InlineData("class Key { const uint ModShift = 4; }", "HOT_KEY_MODIFIERS", "MOD_SHIFT", "incomplete", "name", "MOD_SHIFT", "ModShift")]
    [InlineData("class Error { const uint FileNotFound = 2; }", "WIN32_ERROR", "ERROR_FILE_NOT_FOUND", "passed", "name", "ERROR_FILE_NOT_FOUND", "FileNotFound")]
    [InlineData("class MCI { const uint SET_AUDIO = 0x800; }", "Apis", "MCI_SET_AUDIO", "passed", "name", "MCI_SET_AUDIO", "SET_AUDIO")]
    [InlineData("class MCI { const uint SETAUDIO = 0x800; }", "Apis", "MCI_SET_AUDIO", "incomplete", "name", "MCI_SET_AUDIO", "SETAUDIO")]
    [InlineData("class Mci { const uint SetAudio = 0x800; }", "Apis", "MCI_SET_AUDIO", "incomplete", "name", "MCI_SET_AUDIO", "SetAudio")]
    [InlineData("class IID { const string ShellItem = \"00000016-0002-0003-0405-060708090a01\"; }", "IShellItem", null, "passed", "name", "IShellItem", "ShellItem")]
    [InlineData("class IID { const string ShellItem = \"00000015-0002-0003-0405-060708090a01\"; }", "ShellItem", null, "incomplete", "name", "ShellItem", "ShellItem")]
    [InlineData("class CLSID { const string ShellItem = \"00000015-0002-0003-0405-060708090a01\"; }", "ShellItem", null, "passed", "name", "ShellItem", "ShellItem")]
    // GUIDs, on a constant or on a type. One with a digit too few is no other text, but a mistake.
    [InlineData("const string IID_IWiaTransferCallback = \"27d4eaaf-28a6-4ca5-9aab-e678168b952\";", "IWiaTransferCallback", null, "failed", "value", Callback, "\"27d4eaaf-28a6-4ca5-9aab-e678168b952\"")]
    [InlineData("const string IID_IWiaTransferCallback = \"callback\";", "IWiaTransferCallback", null, "incomplete", "value", Callback, "\"callback\"")]
    [InlineData("public static readonly Guid MFMediaType_Audio = new(\"" + Audio + "\");", "Apis", "MFMediaType_Audio", "passed", "value", Audio, Audio)]
    [InlineData("public static readonly System.Guid MFMediaTypeAudio = new System.Guid(\"{73647561-0000-0010-8000-00AA00389B71}\");", "Apis", "MFMediaType_Audio", "passed", "value", Audio, Audio)]
    [InlineData("static readonly Guid MFMediaType_Audio = new(0x73647561, 0x0000, 0x0010, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71);", "Apis", "MFMediaType_Audio", "passed", "value", Audio, Audio)]
    [InlineData("static readonly Guid MFMediaType_Audio = Guid.Parse(\"" + Audio + "\");", "Apis", "MFMediaType_Audio", "passed", "value", Audio, Audio)]
    [InlineData("public const string MFMediaType_Audio = \"" + Audio + "\";", "Apis", "MFMediaType_Audio", "passed", "value", Audio, Audio)]
    [InlineData("public static readonly Guid MFMediaType_Audio = Guid.Empty;", "Apis", "MFMediaType_Audio", "failed", "value", Audio, "00000000-0000-0000-0000-000000000000")]
    [InlineData("public static readonly Guid IidIWiaTransferCallback = new(\"" + Callback + "\");", "IWiaTransferCallback", null, "passed", "value", Callback, Callback)]
    [InlineData("public static readonly Guid IidIWiaTransferCallback = new(\"27D4EA4F-5D06-4095-8E0F-ECE2E6E2D24E\");", "IWiaTransferCallback", null, "failed", "value", Callback, "27d4ea4f-5d06-4095-8e0f-ece2e6e2d24e")]
    [InlineData("public static readonly Guid MMDeviceEnumeratorClassId = new(\"" + Enumerator + "\");", "MMDeviceEnumerator", null, "passed", "name", "MMDeviceEnumerator", "MMDeviceEnumeratorClassId")]
    [InlineData("public static readonly Guid IID_IWiaTransferCallback2 = new(\"" + Callback + "\");", "IWiaTransferCallback", null, "incomplete", "name", "IWiaTransferCallback", "IID_IWiaTransferCallback2")]
    // Handles. Windows extends the sign of these numbers to the size of a pointer.
    [InlineData("public static readonly nint HWND_TOPMOST = -1;", "Apis", "HWND_TOPMOST", "passed", "type", "nint", "nint")]
    [InlineData("public const int HWND_TOPMOST = -1;", "Apis", "HWND_TOPMOST", "passed", "type", "nint", "int")]
    [InlineData("public const int E_ACCESSDENIED = -2147024891;", "Apis", "E_ACCESSDENIED", "passed", "type", "int", "int")]
    // The header has a signed char with -1 here, and the metadata a byte with 255.
    [InlineData("public const byte DEVPROP_TRUE = 255;", "Apis", "DEVPROP_TRUE", "passed", "type", "byte", "byte")]
    [InlineData("public const int DEVPROP_TRUE = -1;", "Apis", "DEVPROP_TRUE", "incomplete", "value", "255", "-1")]
    [InlineData("public const int DEVPROP_TRUE = -2;", "Apis", "DEVPROP_TRUE", "failed", "value", "255", "-2")]
    [InlineData("public static readonly IntPtr HwndTopmost = new(-1);", "Apis", "HWND_TOPMOST", "passed", "value", "-1", "-1")]
    [InlineData("public static readonly IntPtr HKEY_CURRENT_USER = new IntPtr(unchecked((int)0x80000001));", "Apis", "HKEY_CURRENT_USER", "passed", "value", "-2147483647", "-2147483647")]
    [InlineData("public static readonly IntPtr HkeyCurrentUser = unchecked((IntPtr)0x80000001);", "Apis", "HKEY_CURRENT_USER", "incomplete", "value", "-2147483647", "2147483649")]
    [InlineData("public static readonly nuint HWND_TOPMOST = unchecked((nuint)0xFFFFFFFFFFFFFFFF);", "Apis", "HWND_TOPMOST", "incomplete", "value", "-1", "18446744073709551615")]
    [InlineData("public static readonly nint HWND_TOPMOST = IntPtr.Zero;", "Apis", "HWND_TOPMOST", "failed", "value", "-1", "0")]
    public void A_value_is_compared_with_the_place_that_the_entry_names(string declaration, string type, string? member,
        string result, string property, string expected, string actual)
    {
        var evidence = Check(declaration, type, member);
        Assert.Equal(result, evidence.Result);
        Assert.Equal(new Win32PInvoke.Property(property, property == "value" || result == "passed" ? result : "incomplete", expected, actual),
            Assert.Single(evidence.Properties, item => item.Name == property));
        Assert.Equal(result == "incomplete", evidence.Problem is not null);
    }

    [Theory(Timeout = 600000)]
    [InlineData("public const uint WM_CLOSE = 16;", "Apis", "WM_GONE", "The metadata type Windows.Win32.UI.Apis has no constant WM_GONE.")]
    [InlineData("public const uint WM_CLOSE = 16;", "Gone", "WM_CLOSE", "The metadata has no type Windows.Win32.UI.Gone.")]
    [InlineData("public const uint WM_CLOSE = 16;", "Apis", null, "The metadata type Windows.Win32.UI.Apis has no ID, so the entry has to name one of its constants in member.")]
    [InlineData("public const uint PKEY_Name = 16;", "Apis", "PKEY_Name", "The metadata stores PKEY_Name in a form that HAIRS cannot read yet.")]
    [InlineData("public const int UiaItemStatusPropertyId = 30028;", "UIA_PROPERTY_ID", "UIA_IsExpandCollapsePatternAvailablePropertyId",
        "The names UiaItemStatusPropertyId and UIA_IsExpandCollapsePatternAvailablePropertyId differ. Check that both mean the same.")]
    [InlineData("public const uint E_ACCESSDENIED = 0x80070005;", "Apis", "E_ACCESSDENIED", "HAIRS cannot judge every difference.")]
    [InlineData("public const uint WM_CLOSE = Other + 1;", "Apis", "WM_CLOSE", "The value uses 'Other'. Only literals, operators and built-in types can be compared.")]
    [InlineData("public static readonly Guid MFMediaType_Audio = Guid.NewGuid();", "Apis", "MFMediaType_Audio", "'Guid.NewGuid()' is no GUID or handle made of literals.")]
    [InlineData("public static readonly Guid MFMediaType_Audio = new(\"audio\");", "Apis", "MFMediaType_Audio", "'new(\"audio\")' is no GUID or handle made of literals.")]
    [InlineData("static readonly Guid MFMediaType_Audio = new(c: 0x10, a: 0x73647561, b: 0, d: 0x80, e: 0, f: 0, g: 0xAA, h: 0, i: 0x38, j: 0x9B, k: 0x71);", "Apis", "MFMediaType_Audio",
        "'new(c: 0x10, a: 0x73647561, b: 0, d: 0x80, e: 0, f: 0, g: 0xAA, h: 0, i: 0x38, j...' is no GUID or handle made of literals.")]
    [InlineData("public static readonly nint HWND_TOPMOST = Marshal.SizeOf<int>();", "Apis", "HWND_TOPMOST", "'Marshal.SizeOf<int>()' is no GUID or handle made of literals.")]
    [InlineData("public static readonly int WM_CLOSE = 16;", "Apis", "WM_CLOSE", "Only constants, enums, and GUIDs or handles made of literals can be compared.")]
    [InlineData("public static Guid MFMediaType_Audio = new(\"" + Audio + "\");", "Apis", "MFMediaType_Audio", "The field is not readonly, so its value can change.")]
    [InlineData("public void Close() { }", "Apis", "WM_CLOSE", "Only constants, enums, and GUIDs or handles made of literals can be compared.")]
    [InlineData("public const string MFMediaType_Audio = \"audio\";", "Apis", "MFMediaType_Audio", "HAIRS cannot judge every difference.")]
    public void A_value_that_cannot_be_judged_says_why(string declaration, string type, string? member, string reason)
    {
        var evidence = Check(declaration, type, member);
        Assert.Equal(("incomplete", reason), (evidence.Result, evidence.Problem));
    }

    [Theory(Timeout = 600000)]
    [InlineData("enum ToggleState { Off, On, Indeterminate }", "ToggleState", "passed", "member.On", "1 (ToggleState_On)", "1")]
    [InlineData("enum ToggleState : uint { Off = 0, On = 1 }", "ToggleState", "passed", "storage", "int", "uint")]
    [InlineData("enum ToggleState { Off, On = 2, Indeterminate = 1 }", "ToggleState", "failed", "member.On", "1 (ToggleState_On)", "2")]
    [InlineData("enum ToggleState : ushort { Off }", "ToggleState", "incomplete", "storage", "int", "ushort")]
    [InlineData("enum ToggleState { ToggleState_On = 1 }", "ToggleState", "passed", "member.ToggleState_On", "1 (ToggleState_On)", "1")]
    // Words that all Windows members share can be left out, all of them or only the first ones.
    [InlineData("enum FeatureLevel { LEVEL_9_1 = 0x9100, _10_0 = 0xA000 }", "D3D_FEATURE_LEVEL", "passed", "member.LEVEL_9_1", "37120 (D3D_FEATURE_LEVEL_9_1)", "37120")]
    [InlineData("enum MapFlags { Read = 1, Reset = 2 }", "WHV_MAP_GPA_RANGE_FLAGS", "passed", "member.Reset", "2 (WHvMapGpaRangeFlagReset)", "2")]
    [InlineData("enum MapFlags { ad = 1 }", "WHV_MAP_GPA_RANGE_FLAGS", "incomplete", "member.ad", null, "1")]
    [InlineData("enum DeviceState { Active = 1, Disabled = 1 << 1 }", "DEVICE_STATE", "passed", "member.Active", "1 (DEVICE_STATE_ACTIVE)", "1")]
    [InlineData("enum DeviceState { All = 15 }", "DEVICE_STATE", "incomplete", "member.All", null, "15")]
    // An end alone is not enough: this one would say the opposite.
    [InlineData("enum ResultCode { Error }", "RESULT_CODE", "incomplete", "member.Error", null, "0")]
    // Two Windows names that differ only in an underscore: the exact name decides, or a value that both have.
    [InlineData("enum Access { IF_ACCESS_IN_PUTS = 1, IF_ACCESS_INPUTS = 2 }", "IF_ACCESS", "passed", "member.IF_ACCESS_INPUTS", "2 (IF_ACCESS_INPUTS)", "2")]
    [InlineData("enum Access { PointToPoint = 3 }", "IF_ACCESS", "passed", "member.PointToPoint", "3 (IF_ACCESS_POINT_TO_POINT)", "3")]
    [InlineData("enum Access { Inputs = 1 }", "IF_ACCESS", "incomplete", "member.Inputs", null, "1")]
    // The members use the storage of the enum, so only its bits count.
    [InlineData("enum Force : uint { All = 0xFFFFFFFF, None = 0 }", "FORCE", "passed", "member.All", "-1 (FORCE_ALL)", "4294967295")]
    [InlineData("enum DeviceState { Active = Other }", "DEVICE_STATE", "incomplete", "member.Active", "1 (DEVICE_STATE_ACTIVE)", null)]
    public void An_enum_is_compared_member_by_member(string declaration, string type, string result, string property, string? expected, string? actual)
    {
        var evidence = Check(declaration, type);
        Assert.Equal(result, evidence.Result);
        Assert.Equal(new Win32PInvoke.Property(property, result, expected, actual), Assert.Single(evidence.Properties, item => item.Name == property));
        Assert.Equal(result == "incomplete", evidence.Problem is not null);
    }

    // The zero that .NET asks for in a set of flags says nothing about Windows.
    [Theory(Timeout = 600000)]
    [InlineData("enum DeviceState { None = 0, Active = 1 }", "DEVICE_STATE", "passed", null)]
    [InlineData("enum DeviceState { None = 1, Active = 1 }", "DEVICE_STATE", "incomplete", "HAIRS found no clear counterpart for None. Name it in members.")]
    [InlineData("enum DeviceState { Active = 1, A, B, C, D, E, F, G }", "DEVICE_STATE", "incomplete", "HAIRS found no clear counterpart for A, B, C, D, E and 2 more. Name them in members.")]
    [InlineData("enum DeviceState { Active = Other }", "DEVICE_STATE", "incomplete", "The value of Active uses something outside the enum.")]
    [InlineData("enum DeviceState : ushort { Active = 1 }", "DEVICE_STATE", "incomplete", "HAIRS cannot judge every difference.")]
    public void An_enum_that_cannot_be_judged_says_why(string declaration, string type, string result, string? reason)
    {
        var evidence = Check(declaration, type);
        Assert.Equal((result, reason), (evidence.Result, evidence.Problem));
    }

    [Theory(Timeout = 600000)]
    [InlineData("enum DataFlow { Render, Capture }", "EDataFlow", "Render=eRender;Capture=eCapture", "passed", null)]
    [InlineData("enum DeviceState { Active = 1, All = 15 }", "DEVICE_STATE", "All=DEVICE_STATEMASK_ALL", "passed", null)]
    [InlineData("enum DeviceState { Active = 1, All = 14 }", "DEVICE_STATE", "All=DEVICE_STATEMASK_ALL", "failed", null)]
    [InlineData("enum DeviceState { Everything = 15 }", "DEVICE_STATE", "Everything=DEVICE_STATEMASK_ALL", "incomplete", "The names Everything and DEVICE_STATEMASK_ALL differ. Check that both mean the same.")]
    [InlineData("enum DeviceState { Active = 1 }", "DEVICE_STATE", "Gone=DEVICE_STATEMASK_ALL", "incomplete", "The entry names Gone in members, but the enum has no such member.")]
    [InlineData("enum DeviceState { Active = 1 }", "DEVICE_STATE", "Active=DEVICE_STATE_GONE", "incomplete", "The metadata type Windows.Win32.UI.DEVICE_STATE has no constant DEVICE_STATE_GONE.")]
    // A member can be in another type, if the entry says so. The name of the enum completes that of a member.
    [InlineData("enum WM : uint { CLOSE = 16, MOUSELEAVE = 675 }", "Apis", "CLOSE=WM_CLOSE;MOUSELEAVE=Windows.Win32.UI.Controls.Apis.WM_MOUSELEAVE", "passed", null)]
    [InlineData("enum WM : uint { CLOSE = 16, MOUSELEAVE = 675 }", "Apis", "CLOSE=WM_CLOSE;MOUSELEAVE=Windows.Win32.UI.Missing.Apis.WM_MOUSELEAVE", "incomplete",
        "The metadata type Windows.Win32.UI.Missing.Apis has no constant WM_MOUSELEAVE.")]
    [InlineData("enum MCI : uint { SETAUDIO = 0x873, SET_AUDIO = 0x800 }", "Apis", "SETAUDIO=MCI_SETAUDIO;SET_AUDIO=MCI_SET_AUDIO", "passed", null)]
    [InlineData("enum MCI : uint { SETAUDIO = 0x800 }", "Apis", "SETAUDIO=MCI_SET_AUDIO", "incomplete", "Windows also has MCI_SETAUDIO in Windows.Win32.UI.Apis, with another value. Check which one is meant.")]
    [InlineData("enum VK : uint { DELETE = 65536 }", "Apis", "DELETE=Windows.Win32.UI.FILE_ACCESS_RIGHTS.DELETE", "incomplete", "Windows also has VK_DELETE in Windows.Win32.UI.VIRTUAL_KEY, with another value. Check which one is meant.")]
    // Within an enum, only its own Windows names can be confused. GENERIC_READ is somewhere else.
    [InlineData("enum Rights : uint { GenericRead = 0x00120089 }", "FILE_RIGHTS", "GenericRead=FILE_GENERIC_READ", "passed", null)]
    [InlineData("enum Information : uint { DACL_SECURITY_INFORMATION = 0x80000000 }", "SECURITY_INFORMATION", "DACL_SECURITY_INFORMATION=PROTECTED_DACL_SECURITY_INFORMATION", "incomplete",
        "Windows also has DACL_SECURITY_INFORMATION in Windows.Win32.UI.SECURITY_INFORMATION, with another value. Check which one is meant.")]
    // Windows has DEVICE_STATEMASK_ALL beside the enum. Something from another namespace is no member.
    [InlineData("enum DeviceState { Quit = 18 }", "DEVICE_STATE", "Quit=WM_QUIT", "passed", null)]
    [InlineData("enum SharedName { Quit = 18 }", "Other.SHARED_NAME", "Quit=WM_QUIT", "incomplete", "The metadata type Windows.Win32.UI.Other.SHARED_NAME has no constant WM_QUIT.")]
    // Constants without an enum in Windows can still form one in C#, if the entry names each of them.
    [InlineData("enum Messages : uint { Close = 16 }", "Apis", "Close=WM_CLOSE", "passed", null)]
    [InlineData("enum Messages : uint { Close = 16, Quit = 18 }", "Apis", "Close=WM_CLOSE", "incomplete", "HAIRS found no clear counterpart for Quit. Name it in members.")]
    public void An_entry_can_name_members_that_are_called_differently(string declaration, string type, string members, string result, string? reason)
    {
        var evidence = Check(declaration, type, members: members.Split(';').Select(pair => pair.Split('=')).ToDictionary(pair => pair[0], pair => pair[1]));
        Assert.Equal((result, reason), (evidence.Result, evidence.Problem));
    }

    [Fact(Timeout = 600000)]
    public void An_entry_for_an_enum_cannot_name_one_member()
    {
        var evidence = Check("enum ToggleState { Off }", "ToggleState", "ToggleState_Off");
        Assert.Equal(("incomplete", "The entry names one constant, but an enum is compared as a whole. Leave member out."), (evidence.Result, evidence.Problem));
    }

    [Fact(Timeout = 600000)]
    public void An_entry_for_a_constant_cannot_name_members()
    {
        var evidence = Check("public const uint WM_CLOSE = 16;", "Apis", "WM_CLOSE", members: new() { ["Close"] = "WM_CLOSE" });
        Assert.Equal(("incomplete", "The entry names members, but the declaration is no enum."), (evidence.Result, evidence.Problem));
    }

    // The Windows Hypervisor Platform has other registers on ARM64 than on x64, under one name.
    [Theory(Timeout = 600000)]
    [InlineData("enum RegisterName { Rax = 0 }", null, "passed", null)]
    [InlineData("enum RegisterName { Rax = 0, X0 = 0x20000 }", "AnyCPU", "passed", null)]
    [InlineData("enum RegisterName { Rax = 0, Pending = 1 }", null, "incomplete", "The metadata has several values for REGISTER_PENDING, one for each processor. Select one with --platform.")]
    [InlineData("enum RegisterName { Rax = 0, Pending = 1 }", "x64", "passed", null)]
    [InlineData("enum RegisterName { X0 = 0x20000, Pending = 1 }", "ARM64", "failed", null)]
    [InlineData("enum RegisterName { X0 = 0x20000 }", "x64", "incomplete", "HAIRS found no clear counterpart for X0. Name it in members.")]
    [InlineData("enum RegisterName { Rax = 0 }", "x86", "incomplete", "The metadata has no type Windows.Win32.UI.REGISTER_NAME for x86.")]
    public void An_enum_can_differ_between_processors(string declaration, string? platform, string result, string? reason)
    {
        var evidence = Check(declaration, "REGISTER_NAME", platform: platform);
        Assert.Equal((result, reason), (evidence.Result, evidence.Problem));
    }

    [Theory(Timeout = 600000)]
    [InlineData(null, "incomplete", "The metadata has several values for REGISTER_PENDING, one for each processor. Select one with --platform.")]
    [InlineData("x64", "passed", null)]
    [InlineData("ARM64", "failed", null)]
    [InlineData("x86", "incomplete", "The metadata type Windows.Win32.UI.REGISTER_NAME has no constant REGISTER_PENDING.")]
    public void A_member_in_another_type_can_differ_between_processors(string? platform, string result, string? reason)
    {
        var evidence = Check("enum Group { Close = 16, Pending = 1 }", "Apis", platform: platform,
            members: new() { ["Close"] = "WM_CLOSE", ["Pending"] = "Windows.Win32.UI.REGISTER_NAME.REGISTER_PENDING" });
        Assert.Equal((result, reason), (evidence.Result, evidence.Problem));
    }

    [Theory(Timeout = 600000)]
    [InlineData("public const uint WM_CLOSE = 16;", "WM_CLOSE", "Apis", "WM_CLOSE", "passed", true)]
    [InlineData("public const int WM_CLOSE = 16;", "WM_CLOSE", "Apis", "WM_CLOSE", "passed", false)]
    // Windows has this name twice, with two values.
    [InlineData("public const int Disabled = 1;", "Disabled", "OUTPUT_STATE", "Disabled", "passed", false)]
    // One word can be short for a longer name, here for VK_DELETE. HTCAPTION cannot.
    [InlineData("public const uint DELETE = 0x10000;", "DELETE", "FILE_ACCESS_RIGHTS", "DELETE", "passed", false)]
    [InlineData("public const uint HTCAPTION = 2;", "HTCAPTION", "Apis", "HTCAPTION", "passed", true)]
    [InlineData("public const int Isnormal = 1;", "Isnormal", "REASON", "IS_NORMAL", "passed", false)]
    [InlineData("public const int IsNormal = 1;", "IsNormal", "REASON", "IS_NORMAL", "passed", true)]
    // A shorter name, and a handle that only the metadata stores as a number.
    [InlineData("public const uint Close = 16;", "Close", "Apis", "WM_CLOSE", "passed", false)]
    [InlineData("public const uint WmClose = 16;", "WmClose", "Apis", "WM_CLOSE", "passed", true)]
    [InlineData("public const long HWND_TOPMOST = -1;", "HWND_TOPMOST", "Apis", "HWND_TOPMOST", "passed", false)]
    [InlineData("public static readonly System.Guid MFMediaType_Audio = new(\"" + Audio + "\");", "MFMediaType_Audio", "Apis", "MFMediaType_Audio", "passed", false)]
    [InlineData("public static readonly nint HWND_TOPMOST = -1;", "HWND_TOPMOST", "Apis", "HWND_TOPMOST", "passed", false)]
    [InlineData("public enum ToggleState { Off }", "ToggleState", "ToggleState", null, "passed", false)]
    [InlineData("public const uint WM_CLOSE = 17;", "WM_CLOSE", "Apis", "WM_CLOSE", "failed", false)]
    // The metadata has this one only for x64, and the component may run elsewhere.
    [InlineData("public const int REGISTER_RAX = 0;", "REGISTER_RAX", "REGISTER_NAME", "REGISTER_RAX", "passed", false)]
    // Another build can have another value, and a person has to judge a risk above Low.
    [InlineData("public const uint WM_CLOSE = 16;\n#if DEBUG\n#endif", "WM_CLOSE", "Apis", "WM_CLOSE", "passed", false)]
    [InlineData("public const uint WM_CLOSE = 16;", "WM_CLOSE", "Apis", "WM_CLOSE", "passed", false, "Medium")]
    public void Only_a_constant_of_the_same_type_counts_for_a_release(string declaration, string name, string type, string? member,
        string result, bool credit, string security = "Low")
    {
        using var project = new TemporaryComponent();
        JsonObject check = Verify(project, Constants(declaration, Pending.Replace("Security=Low", "Security=" + security)), Entry(project, name, type, member), tier: 2);
        JsonNode evidence = Single(check);
        Assert.Equal((result, !credit), (evidence["result"]!.GetValue<string>(), evidence["humanReviewRequired"]!.GetValue<bool>()));
        // The class around the constant always needs a signature.
        Assert.Equal(credit ? 1 : 2, check["rules"]!["J11"]!.GetValue<int>());
        Assert.Equal(result == "failed", check["rules"]!.AsObject().ContainsKey("J12"));
    }

    // The class around a constant belongs to its name, so WM.CLOSE leaves nothing out.
    [Theory(Timeout = 600000)]
    [InlineData("WM", "CLOSE = 16", "Apis", "WM_CLOSE", true)]
    [InlineData("Messages", "CLOSE = 16", "Apis", "WM_CLOSE", false)]
    // Windows also has the rest alone, with another value.
    [InlineData("KEY", "MOD_SHIFT = 1", "KEYMODIFIERS", "KEYMOD_SHIFT", false)]
    [InlineData("Key", "MOD_SHIFT = 4", "HOT_KEY_MODIFIERS", "MOD_SHIFT", false)]
    [InlineData("Keys", "MOD_SHIFT = 4", "HOT_KEY_MODIFIERS", "MOD_SHIFT", true)]
    public void The_class_around_a_constant_can_complete_its_name(string type, string constant, string place, string member, bool credit)
    {
        using var project = new TemporaryComponent();
        string source = Constants($"public static class {type}\n    {{\n        {Pending}\n        public const uint {constant};\n    }}");
        Verify(project, source, Entry(project, $"{type}.{constant.Split(' ')[0]}", place, member), tier: 2);
        string output = project.Run("check", "--root", project.Root, "--release").Output;
        Assert.Contains("[win32-constant] passed (" + (credit ? "deterministic release evidence)" : "human review path)"), output);
    }

    // The metadata describes 64-bit Windows, and a few constants have another value on x86 without saying so.
    [Theory(Timeout = 600000)]
    [InlineData("x86", false)]
    [InlineData("x64", true)]
    public void A_match_does_not_count_for_a_release_on_x86(string platform, bool credit)
    {
        using var project = new TemporaryComponent();
        Verify(project, Constants("public const uint WM_CLOSE = 16;"), Entry(project, "WM_CLOSE", "Apis", "WM_CLOSE"), tier: 2);
        string output = project.Run("check", "--root", project.Root, "--release", "--platform", platform).Output;
        Assert.Contains("[win32-constant] passed (" + (credit ? "deterministic release evidence)" : "human review path)"), output);
    }

    [Fact(Timeout = 600000)]
    public void A_wrong_constant_fails_the_check_even_if_it_is_exempt()
    {
        using var project = new TemporaryComponent();
        Verify(project, Constants("public const int UiaItemStatusPropertyId = 30028;"),
            Entry(project, "UiaItemStatusPropertyId", "UIA_PROPERTY_ID", "UIA_ItemStatusPropertyId"), tier: 2, namedValues: "watched");
        var result = project.Run("check", "--root", project.Root);
        Assert.Equal(1, result.Exit);
        Assert.Contains("J12 Probe.Constants.UiaItemStatusPropertyId contradicts its approved reference (Test specification 1, UIA_ItemStatusPropertyId): " +
            "value is 30028, and the reference says 30026.", result.Output);
    }

    [Theory(Timeout = 600000)]
    [InlineData("Debug", "passed")]
    [InlineData("Release", "failed")]
    [InlineData(null, "incomplete")]
    public void Conditional_code_is_read_as_the_selected_build_sees_it(string? configuration, string result)
    {
        using var project = new TemporaryComponent();
        string source = Constants("PLACE").Replace($"    {Pending}\n    PLACE", $"#if DEBUG\n    {Pending}\n    public const uint WM_CLOSE = 16;\n#else\n    " +
            $"{Pending}\n    public const uint WM_CLOSE = 17;\n#endif");
        Verify(project, source, Entry(project, "WM_CLOSE", "Apis", "WM_CLOSE"), tier: 2);
        string output = project.Run(["check", "--root", project.Root, .. configuration is null ? Array.Empty<string>() : ["--configuration", configuration]]).Output;
        Assert.Contains($"Probe.Constants.WM_CLOSE [win32-constant] {result}", output);
        int line = project.Read("Constants.cs").Split('\n').TakeWhile(text => !text.Contains("= 17;")).Count() + 1;
        Assert.Equal(result == "failed", output.Contains($"::error file=Constants.cs,line={line}::J12 "));
    }

    // The project names the framework, so nobody has to select it. If it names several, they have to read the code alike.
    [Theory(Timeout = 600000)]
    [InlineData("<TargetFramework>net10.0</TargetFramework>", "NET8_0_OR_GREATER", null, "passed", null)]
    [InlineData("<TargetFramework>net8.0</TargetFramework>", "NET10_0_OR_GREATER", null, "failed", null)]
    [InlineData("<TargetFramework>netstandard2.0</TargetFramework>", "NETSTANDARD2_0", null, "passed", null)]
    [InlineData("<TargetFrameworks>net10.0</TargetFrameworks>", "NET10_0_OR_GREATER", null, "passed", null)]
    [InlineData("<Framework>net10.0</Framework><TargetFramework>$(Framework)</TargetFramework>", "NET10_0_OR_GREATER", null, "passed", null)]
    [InlineData("<TargetFrameworks>net8.0;net10.0</TargetFrameworks>", "NET10_0_OR_GREATER", null, "incomplete", "The code depends on the target framework, and Probe.csproj does not say which one is used. Select one with --target-framework.")]
    [InlineData("<TargetFrameworks>net8.0;net10.0</TargetFrameworks>", "NET8_0_OR_GREATER", null, "passed", null)]
    [InlineData("<TargetFrameworks>net8.0;net10.0</TargetFrameworks>", "NET8_0 || NET10_0", null, "passed", null)]
    [InlineData("<TargetFrameworks>net8.0;net10.0</TargetFrameworks>", "NETFRAMEWORK", null, "failed", null)]
    [InlineData("<TargetFrameworks>net8.0;uap10.0</TargetFrameworks>", "NETFRAMEWORK", null, "incomplete", "The code depends on the target framework, and Probe.csproj does not say which one is used. Select one with --target-framework.")]
    [InlineData("<TargetFrameworks>net8.0;net10.0</TargetFrameworks>", "NET10_0_OR_GREATER", "net10.0", "passed", null)]
    [InlineData("<TargetFrameworks>net8.0;net10.0</TargetFrameworks>", "NET10_0_OR_GREATER", "net8.0", "failed", null)]
    [InlineData("<TargetFramework>net10.0-windows10.0.19041.0</TargetFramework>", "WINDOWS && NET8_0_OR_GREATER && !ANDROID", null, "passed", null)]
    [InlineData("<TargetFramework>net10.0-windows</TargetFramework>", "WINDOWS7_0_OR_GREATER", null, "incomplete", "The code depends on the target framework, and HAIRS does not know all symbols of net10.0-windows.")]
    [InlineData("<TargetFramework>net10.0-windows</TargetFramework>", "WINDOWS7_0 || WINDOWS8_0 || WINDOWS10_0 || WINDOWS11_0 || WINDOWS12_0 || true", null, "incomplete", "The code depends on the target framework, and HAIRS does not know all symbols of net10.0-windows.")]
    [InlineData("<TargetFramework>net10.0-windows</TargetFramework>", "WINDOWS7_0 || WINDOWS8_0 || WINDOWS10_0 || WINDOWS11_0 || true", null, "passed", null)]
    [InlineData("<TargetFramework>net48</TargetFramework>", "NETFRAMEWORK && NET48 && NET472_OR_GREATER && !NET && !NET7_0_OR_GREATER", null, "passed", null)]
    [InlineData("<TargetFramework>net472</TargetFramework>", "NET48_OR_GREATER", null, "failed", null)]
    [InlineData("<TargetFramework>uap10.0</TargetFramework>", "NETFRAMEWORK", null, "incomplete", "The code depends on the target framework, and HAIRS does not know all symbols of uap10.0.")]
    [InlineData("<TargetFramework>uap10.0</TargetFramework>", "FAST", null, "failed", null)]
    [InlineData("<TargetFramework>uap10.0</TargetFramework><DefineConstants>WINDOWS</DefineConstants>", "WINDOWS", null, "passed", null)]
    [InlineData("<TargetFramework>uap10.0</TargetFramework><DisableImplicitFrameworkDefines>true</DisableImplicitFrameworkDefines>", "NETFRAMEWORK", null, "failed", null)]
    [InlineData("", "NET", null, "incomplete", "The code depends on the target framework, and Probe.csproj does not say which one is used. Select one with --target-framework.")]
    public void Conditional_code_for_a_framework_is_read_as_the_project_builds_it(string properties, string symbol, string? framework, string result, string? reason)
    {
        const string interop = "global::System.Runtime.InteropServices.";
        using var project = new TemporaryComponent();
        string source = Constants("PLACE").Replace($"    {Pending}\n    PLACE", $"#if {symbol}\n    {Pending}\n    public const uint WM_CLOSE = 16;\n#else\n    " +
            $"{Pending}\n    public const uint WM_CLOSE = 17;\n#endif");
        Verify(project, source, Entry(project, "WM_CLOSE", "Apis", "WM_CLOSE"), tier: 2);
        project.Write("Probe.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>{properties}</PropertyGroup></Project>");
        string[] options = framework is null ? [] : ["--target-framework", framework];
        string output = project.Run(["check", "--root", project.Root, "--configuration", "Release", .. options]).Output;
        Assert.Contains($"Probe.Constants.WM_CLOSE [win32-constant] {result}", output);
        Assert.Equal(reason is not null, output.Contains("    The code depends on the target framework"));
        Assert.Contains(reason ?? "", output);

        // The same for an import, whose SetLastError differs between the two branches.
        string import = $"[{interop}DllImport(\"kernel32.dll\", SetLastError = true)] internal static extern int CloseHandle(nint handle);";
        using var other = new TemporaryComponent();
        source = Constants("PLACE").Replace($"    {Pending}\n    PLACE", $"#if {symbol}\n    {Pending}\n    {import}\n#else\n    {Pending}\n    {import.Replace("true", "false")}\n#endif");
        other.WriteBytes("Windows.Win32.winmd", Win32PInvokeTests.Metadata.Value);
        other.Write("docs.md", "Test snapshot.");
        Verify(other, source, Win32Entry(other, "Probe.Constants.CloseHandle(nint)"), tier: 2);
        other.Write("Probe.csproj", project.Read("Probe.csproj"));
        output = other.Run(["check", "--root", other.Root, "--configuration", "Release", .. options]).Output;
        Assert.Contains($"Probe.Constants.CloseHandle(nint) [win32-pinvoke] {result}", output);
        Assert.Contains(reason ?? "", output);
    }

    // The same for the configuration. A condition only matters if the builds that have the declaration read it differently.
    [Theory(Timeout = 600000)]
    [InlineData("#if DEBUG", "", "#endif", null, "incomplete")]
    [InlineData("#if RELEASE\n#else", "", "#endif", null, "passed")]
    [InlineData("#if DEBUG\n[System.Obsolete]\n#endif", "", "", null, "incomplete")]
    [InlineData("#if TRACE\n#elif DEBUG\n[System.Obsolete]\n#endif", "", "", null, "passed")]
    [InlineData("#if DEBUG || TRACE", "", "#endif", null, "passed")]
    [InlineData("#if RELEASE", "", "#endif", "Release", "passed")]
    [InlineData("#if DEBUG", "", "#endif", "Release", "incomplete")]
    [InlineData("#if TRACE", "", "#endif", null, "passed")]
    [InlineData("#if DEBUG\n#endif", "", "#if DEBUG\n#endif", null, "passed")]
    [InlineData("#if TRACE\n#else\n#if DEBUG\n#endif\n#endif", "", "", null, "passed")]
    [InlineData("#if FAST\n#elif DEBUG\n#else", "", "#endif", null, "passed")]
    [InlineData("#if TRACE\n#if !DEBUG", "", "#endif\n#endif", null, "passed")]
    [InlineData("#if FAST\n#elif DEBUG", "", "#endif", null, "incomplete")]
    [InlineData("", "\n#if TRACE\n#elif DEBUG\n+ 1\n#endif\n", "", null, "passed")]
    [InlineData("#if TRACE", "", "#elif DEBUG\n#endif", null, "passed")]
    [InlineData("", "\n#if DEBUG\n+ 1\n#endif\n", "", null, "incomplete")]
    [InlineData("", "\n#if FAST\n#if DEBUG\n+ 1\n#endif\n#endif\n", "", null, "passed")]
    [InlineData("", "\n#if DEBUG\n+ 1\n#endif\n", "", "Debug", "failed")]
    [InlineData("", "\n#if DEBUG\n+ 1\n#endif\n", "", "Release", "passed")]
    public void Conditional_code_for_a_configuration_needs_one(string before, string within, string after, string? configuration, string result)
    {
        using var project = new TemporaryComponent();
        string source = Constants("PLACE").Replace($"    {Pending}\n    PLACE", $"{before}\n    {Pending}\n    public const uint WM_CLOSE = 16{within};\n{after}\n");
        Verify(project, source, Entry(project, "WM_CLOSE", "Apis", "WM_CLOSE"), tier: 2);
        string[] options = configuration is null ? [] : ["--configuration", configuration];
        string output = project.Run(["check", "--root", project.Root, .. options]).Output;
        Assert.Contains($"Probe.Constants.WM_CLOSE [win32-constant] {result}", output);
        Assert.Equal(result == "incomplete" && configuration is null, output.Contains("    The code depends on the configuration. Select one with --configuration."));
        Assert.Equal(result == "incomplete" && configuration is not null, output.Contains("    The file has no declaration with this name in the selected build."));
    }

    // A file can define symbols itself, for certain or under a condition of its own.
    [Theory(Timeout = 600000)]
    [InlineData("#define DEBUG", "DEBUG", "passed")]
    [InlineData("#undef TRACE", "TRACE", "failed")]
    [InlineData("#if DEBUG\n#define SMALL\n#endif", "SMALL", "incomplete")]
    [InlineData("#if TRACE\n#define SMALL\n#endif", "SMALL", "passed")]
    public void Symbols_that_a_file_defines_are_known(string start, string symbol, string result)
    {
        using var project = new TemporaryComponent();
        string source = start + "\n" + Constants("PLACE").Replace($"    {Pending}\n    PLACE", $"#if {symbol}\n    {Pending}\n    public const uint WM_CLOSE = 16;\n#else\n    " +
            $"{Pending}\n    public const uint WM_CLOSE = 17;\n#endif");
        Verify(project, source, Entry(project, "WM_CLOSE", "Apis", "WM_CLOSE"), tier: 2);
        string output = project.Run("check", "--root", project.Root).Output;
        Assert.Contains($"Probe.Constants.WM_CLOSE [win32-constant] {result}", output);
        Assert.Equal(result == "incomplete", output.Contains("    The code depends on the configuration. Select one with --configuration."));
    }

    [Fact(Timeout = 600000)]
    public void A_project_that_HAIRS_cannot_evaluate_is_the_reason_given()
    {
        using var project = new TemporaryComponent();
        Verify(project, Constants($"public const uint WM_CLOSE = 16;\n#if FAST\n#endif"), Entry(project, "WM_CLOSE", "Apis", "WM_CLOSE"), tier: 2);
        project.Write("Probe.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><DefineConstants Condition=\"'$(Configuration)' == 'Debug'\">FAST</DefineConstants></PropertyGroup></Project>");
        string output = project.Run("check", "--root", project.Root).Output;
        Assert.Contains("Probe.Constants.WM_CLOSE [win32-constant] incomplete", output);
        Assert.Contains("    The supported preprocessor properties in 'Probe.csproj' could not be evaluated. " +
            "Its conditions may need --configuration, --platform or --target-framework.", output);
        Assert.Contains("[win32-constant] passed", project.Run("check", "--root", project.Root, "--configuration", "Release").Output);
    }

    // Whoever writes a property that is not compared must not believe that it is.
    [Theory(Timeout = 600000)]
    [InlineData("win32-constant", "\"entryPoint\":\"CloseHandle\"")]
    [InlineData("win32-constant", "\"documentation\":{\"file\":\"docs.md\"}")]
    [InlineData("win32-pinvoke", "\"entryPoint\":\"CloseHandle\",\"member\":\"WM_CLOSE\"")]
    [InlineData("win32-pinvoke", "\"entryPoint\":\"CloseHandle\",\"members\":{\"A\":\"B\"}")]
    public void An_entry_cannot_state_what_its_scope_does_not_compare(string scope, string property)
    {
        using var project = new TemporaryComponent();
        Verify(project, Constants("public const uint WM_CLOSE = 16;"), JsonNode.Parse(
            $$"""{"file":"Constants.cs","assembly":"Probe","subject":"Probe.Constants.WM_CLOSE","scope":"{{scope}}","locator":"x","win32":{"metadataType":"Windows.Win32.UI.Apis", {{property}} } }""")!, tier: 2);
        Assert.Contains("Entry 1 of reference.json is incomplete or has an unknown scope.", project.Run("check", "--root", project.Root).Output);
    }

    [Fact(Timeout = 600000)]
    public void GUIDs_and_handles_without_a_reference_are_listed()
    {
        using var project = new TemporaryComponent();
        string source = Constants(string.Join($"\n    {Pending}\n    ", "public const uint WM_CLOSE = 16;", "public static readonly System.Guid Id = System.Guid.Parse(\"" + Audio + "\");",
            "public static readonly nint Handle = new System.IntPtr(unchecked((int)0x80000001));", "public static readonly object Gate = new();", "public enum State { Off }",
            "public static readonly System.Guid Fresh = System.Guid.NewGuid();"));
        JsonObject check = Verify(project, source, Entry(project, "WM_CLOSE", "Apis", "WM_CLOSE"), tier: 2);
        Assert.Equal(["Probe.Constants.Id constant", "Probe.Constants.Handle constant"], check["deterministicVerification"]!["withoutReference"]!.AsArray()
            .Select(item => $"{item!["subject"]} {item["kind"]}"));
        Assert.Contains("  Without a reference: 0 imports and 2 constants", project.Run("check", "--root", project.Root).Output);
    }

    [Fact(Timeout = 600000)]
    public void The_review_wizard_shows_what_a_constant_was_compared_with()
    {
        using var project = new TemporaryComponent();
        Verify(project, Constants("public const int WmClose = 16;"), Entry(project, "WmClose", "Apis", "WM_CLOSE"), tier: 2);
        Assert.Equal(0, Wizard(project, "--prepare").Exit);
        string output = Wizard(project, "--review", "d\nPilotReviewer\n\nd\n\n").Output;
        Assert.Contains("Reference check: passed (Test specification 1, WM_CLOSE)", output);
        Assert.Contains("  Matches: name, value, type", output);
        Assert.Contains("  Other type: int for uint", output);
    }

    // A catalog can name the wrong enum, and some have thousands of members. The JSON report lists them all.
    [Theory(Timeout = 600000)]
    [InlineData("REGISTER_NAME", "A", "incomplete", "    member.A9: incomplete (expected unknown, found 9)", "    and 20 more, listed in the JSON report")]
    [InlineData("ToggleState", "", "failed", "member.ToggleState_Off is 5, and the reference says 0 (ToggleState_Off)", "")]
    public void A_long_list_of_differences_is_cut(string type, string prefix, string result, string shown, string rest)
    {
        using var project = new TemporaryComponent();
        string members = prefix.Length == 0 ? "ToggleState_Off = 5" : string.Join(", ", Enumerable.Range(0, 30).Select(index => $"{prefix}{index}"));
        Verify(project, Constants($"public enum State {{ {members} }}"), Entry(project, "State", type, null), tier: 2);
        string output = project.Run("check", "--root", project.Root).Output;
        Assert.Contains($"Probe.Constants.State [win32-constant] {result}", output);
        Assert.Contains(shown, output);
        Assert.Contains(rest, output);
        Assert.DoesNotContain("member.A10:", output);
    }

    [Fact(Timeout = 600000)]
    public void A_long_contradiction_names_only_the_first_members()
    {
        using var project = new TemporaryComponent();
        Verify(project, Constants("public enum Many { " + string.Join(", ", Enumerable.Range(0, 30).Select(index => $"MANY_{index} = {index + 1}")) + " }"),
            Entry(project, "Many", "MANY", null), tier: 2);
        string violation = Assert.Single(project.Run("check", "--root", project.Root).Output.Split('\n'), line => line.StartsWith("::error", StringComparison.Ordinal));
        Assert.Contains("member.MANY_0 is 1, and the reference says 0 (MANY_0); ", violation);
        Assert.Contains("member.MANY_9 is 10, and the reference says 9 (MANY_9); and 20 more. Correct the declaration", violation);
    }

    // The same check on the real metadata, with the errors that a trial run found in Broiler.Native.
    [Theory(Timeout = 600000)]
    [InlineData("public const int UiaItemStatusPropertyId = 30026;", "UI.Accessibility.UIA_PROPERTY_ID", "UIA_ItemStatusPropertyId", "passed")]
    [InlineData("public const int UiaItemStatusPropertyId = 30028;", "UI.Accessibility.UIA_PROPERTY_ID", "UIA_ItemStatusPropertyId", "failed")]
    [InlineData("public static readonly Guid WiaCategoryFeederBack = new(\"61CA74D4-39DB-42AA-89B1-8C19C9CD4C23\");", "Devices.ImageAcquisition.Apis", "WIA_CATEGORY_FEEDER_BACK", "passed")]
    [InlineData("public static readonly Guid WiaCategoryFeederBack = new(\"FC0606C0-F2C9-4242-8C43-6E1F9E269A6B\");", "Devices.ImageAcquisition.Apis", "WIA_CATEGORY_FEEDER_BACK", "failed")]
    [InlineData("public static readonly Guid IidIWiaTransferCallback = new(\"" + Callback + "\");", "Devices.ImageAcquisition.IWiaTransferCallback", null, "passed")]
    [InlineData("public static readonly Guid IidIWiaTransferCallback = new(\"27D4EA4F-5D06-4095-8E0F-ECE2E6E2D24E\");", "Devices.ImageAcquisition.IWiaTransferCallback", null, "failed")]
    [InlineData("public static readonly Guid MMDeviceEnumeratorClassId = new(\"" + Enumerator + "\");", "Media.Audio.MMDeviceEnumerator", null, "passed")]
    [InlineData("public const int E_ACCESSDENIED = unchecked((int)0x80070005);", "Foundation.Apis", "E_ACCESSDENIED", "passed")]
    [InlineData("public const uint WS_POPUP = 0x80000000;", "UI.WindowsAndMessaging.WINDOW_STYLE", "WS_POPUP", "passed")]
    [InlineData("public static readonly nint INVALID_HANDLE_VALUE = -1;", "Foundation.Apis", "INVALID_HANDLE_VALUE", "passed")]
    [InlineData("public const string WC_BUTTON = \"Button\";", "UI.Controls.Apis", "WC_BUTTON", "passed")]
    [InlineData("public enum ToggleState { Off, On, Indeterminate }", "UI.Accessibility.ToggleState", null, "passed")]
    [InlineData("public enum D2D1_FACTORY_TYPE : uint { SINGLE_THREADED = 0, MULTI_THREADED = 1 }", "Graphics.Direct2D.D2D1_FACTORY_TYPE", null, "passed")]
    [InlineData("public enum D2D1_FACTORY_TYPE : uint { SINGLE_THREADED = 1, MULTI_THREADED = 0 }", "Graphics.Direct2D.D2D1_FACTORY_TYPE", null, "failed")]
    public void The_pinned_metadata_confirms_or_refutes_a_value(string declaration, string type, string? member, string result)
    {
        string? snapshots = Environment.GetEnvironmentVariable("HAIRS_CLOSEHANDLE_REFERENCE_ROOT");
        Assert.SkipWhen(string.IsNullOrEmpty(snapshots), "Set HAIRS_CLOSEHANDLE_REFERENCE_ROOT to the pinned WinMD and documentation directory.");
        Assert.Equal(result, Check(declaration, type, member, metadata: File.ReadAllBytes(Path.Combine(snapshots!, "Windows.Win32.winmd")), root: "Windows.Win32.").Result);
    }

    private static Win32PInvoke.Evidence Check(string declaration, string type, string? member = null, string? platform = null,
        Dictionary<string, string>? members = null, byte[]? metadata = null, string root = "Windows.Win32.UI.")
    {
        using var component = new TemporaryComponent();
        component.WriteBytes("Windows.Win32.winmd", metadata ?? Metadata.Value);
        var reference = new Win32PInvoke.Reference(new("Windows.Win32.winmd", "test", DeterministicVerification.Fingerprint(metadata ?? Metadata.Value)),
            root + type, null, null, member, members);
        var project = new Win32PInvoke.LayoutProject("Probe.csproj", []) { ResolveReferences = () => new(null, [], true, new("Release", platform, "net10.0")) };
        MemberDeclarationSyntax node = CSharpSyntaxTree.ParseText($"class Constants {{ {declaration} }}").GetRoot()
            .DescendantNodes().OfType<MemberDeclarationSyntax>().Skip(1).First(member => member is not ClassDeclarationSyntax);
        using var verifier = new Win32PInvoke(component.Root);
        return verifier.CheckConstant(NamedValue.Read(node), reference, project);
    }

    private static object Entry(TemporaryComponent project, string name, string type, string? member)
    {
        project.WriteBytes("Windows.Win32.winmd", Metadata.Value);
        var win32 = new JsonObject
        {
            ["metadata"] = new JsonObject { ["file"] = "Windows.Win32.winmd", ["version"] = "test", ["fingerprint"] = DeterministicVerification.Fingerprint(Metadata.Value) },
            ["metadataType"] = "Windows.Win32.UI." + type,
        };
        if (member is not null)
            win32["member"] = member;
        return new { file = "Constants.cs", assembly = "Probe", subject = "Probe.Constants." + name, scope = "win32-constant", locator = member ?? type, win32 };
    }
}
