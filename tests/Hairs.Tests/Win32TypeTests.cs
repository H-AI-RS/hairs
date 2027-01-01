// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Nodes;
using Hairs.Cli.Assurance;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Hairs.Tests.DeterministicVerificationTests;

namespace Hairs.Tests;

/// <summary>Structs and delegates on their own, compared with the Windows metadata, as the scopes win32-struct and win32-delegate do.</summary>
public sealed class Win32TypeTests
{
    private const string Structs = "Windows.Win32.Foundation.", Own = "Windows.Win32.Com.";

    // What the metadata has for these tests, next to the sample for all of them.
    private const string Native = """
        IWidget : IUnknown
        {
            HRESULT Draw([In] POINT* place, [In] uint color); void Clear([In] POINT place); POINT GetSize(); uint GetCount(); void Set([In] int a); void Set([In] float a);
            HRESULT Fill([In, NativeArrayInfo(CountParamIndex = 1)] uint* items, [In] uint count);
        }
        [Guid(9, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface IWidget2 : IWidget { void Clear([In] uint a); }
        public struct COLORS { public uint red; public uint green; public uint blue; }
        public struct COUNTS { public uint cbSize; public uint dwFlags; public uint cItems; }
        public struct MARKS { public uint Flags; public uint Items; }
        public struct SPARES { public uint Reserved1; public uint value; public uint dwReserved2; }
        public struct MOUSEDATA { public ushort usFlags; public BUTTONS Anonymous; public uint ulRaw; }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)] public struct BUTTONS
        {
            [System.Runtime.InteropServices.FieldOffset(0)] public uint ulButtons; [System.Runtime.InteropServices.FieldOffset(0)] public PRESSED Anonymous;
            public struct PRESSED { public ushort usButtonFlags; public ushort usButtonData; }
        }
        public struct FRAMES { public uint presentCount; public uint refreshCount; public uint lastVirtualRefreshCount; }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)] public unsafe struct VALUE
        {
            [System.Runtime.InteropServices.FieldOffset(0)] public int lValue; [System.Runtime.InteropServices.FieldOffset(0)] public float fltValue; [System.Runtime.InteropServices.FieldOffset(0)] public long llValue;
            [System.Runtime.InteropServices.FieldOffset(0)] public PWSTR pwszValue; [System.Runtime.InteropServices.FieldOffset(0)] public PSTR pszValue; [System.Runtime.InteropServices.FieldOffset(0)] public POINT place;
            [System.Runtime.InteropServices.FieldOffset(0)] public ushort*[,,,] chars;
        }
        public struct BOUNDS { public uint minCount; public uint count; public POINT place; public uint tiltX; }
        public struct BRUSHED { public uint lbStyle; public uint lbColor; public VALUE Anonymous; }
        public struct USER { public uint usri1_flags; public uint usri1_password_age; public VALUE Anonymous; }
        public struct VERSIONS { public uint sv101_version_major; public uint sv101_version_minor; }
        public struct RANGE { public VALUE lower; public VALUE upper; }
        public struct OUTPUTS { public uint outputbufferSize; public uint outputbufferKind; public VALUE Anonymous; }
        public struct HELD { public uint m_cItems; public uint m_dwFlags; }
        public struct EXTENT { public int cx; public int cy; }
        public struct AREAS { public uint size; public AREA first; public AREA second; }
        public struct STYLUS { public int x; public int y; public uint flags; public int TiltX; public int TiltY; }
        public struct SPANS { public int count; public SPAN one; public SPAN two; }
        public struct SPAN { public POINT from; public int kind; }
        public struct MOVES { public int fromX; public int fromY; public SIDES side; }
        public struct SIDES { public int left; public int top; public int right; public int bottom; }
        public struct PEN { public POINT place; public uint flags; public int tiltX; public int tiltY; }
        public struct PLACED { public int x; public int y; public int cx; public int cy; }
        public unsafe struct FIRST { public void* pFirst; }
        public unsafe struct SECOND { public void* pSecond; }
        public struct PAIRED { public FIRST one; public SECOND two; }
        public struct EVENTS { public uint type; public CHOICE Anonymous; }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)] public struct CHOICE { [System.Runtime.InteropServices.FieldOffset(0)] public MOUSED mouse; [System.Runtime.InteropServices.FieldOffset(0)] public KEYED key; }
        public struct MOUSED { public ushort usFlags; public uint buttons; public uint extra; }
        public struct KEYED { public ushort code; public ushort scan; public uint flags; public uint extra; }
        public struct PACKETS { public uint type; public CONTENT Anonymous; }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)] public struct CONTENT { [System.Runtime.InteropServices.FieldOffset(0)] public KEYED key; [System.Runtime.InteropServices.FieldOffset(0)] public HALVED half; [System.Runtime.InteropServices.FieldOffset(0)] public SINGLE single; }
        public struct HALVED { public ushort code; public byte scan; public uint flags; public uint extra; }
        public struct SINGLE { public ushort code; }
        public unsafe struct TITLED { public uint size; [FlexibleArray] public ushort*[,] title; }
        public unsafe struct BYTES { public uint size; public byte* data; }
        public unsafe struct METHODS { public uint kind; public BYTES blob; public uint rootCount; public void* roots; }
        public struct TRUTH { public BOOL first; public int second; }
        public struct SMALL { public BOOLEAN first; public BOOLEAN second; }
        public unsafe struct LINKDATA { public IShellLinkA link; }
        [Guid(21, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface IShellLinkA : IUnknown { }
        [Guid(22, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface IShellLinkW : IUnknown { }
        public struct ENTRY { public uint size; }
        public struct ENTRYW { public uint size; }
        public struct AREA { public int x; }
        namespace Plus { public struct Area { public float X; } public struct Region { public float X; } }
        [System.Runtime.InteropServices.UnmanagedFunctionPointer(CallingConvention.Winapi)] public unsafe delegate BOOL THINGPROCA(PSTR name, RECORDA* record);
        [System.Runtime.InteropServices.UnmanagedFunctionPointer(CallingConvention.Winapi)] public unsafe delegate BOOL THINGPROCW(PWSTR name, RECORDW* record);
        [Guid(23, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface IShape : IUnknown { HRESULT Draw(); HRESULT Open([Out] void** sink); HRESULT Close(); HRESULT Flush(); }
        [Guid(24, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public struct Cluster { }
        public static unsafe class Apis
        {
            [DllImport("USER32.dll", ExactSpelling = true)] public static extern BOOL EnumThingsA([In] THINGPROCA callback);
            [DllImport("USER32.dll", ExactSpelling = true)] public static extern BOOL EnumThingsW([In] THINGPROCW callback);
            [DllImport("USER32.dll", ExactSpelling = true)] public static extern BOOL SetThingHandler([In] THINGPROCW handler);
            [DllImport("USER32.dll", ExactSpelling = true)] public static extern int DefThingProcW([In] HWND window);
            [DllImport("USER32.dll", ExactSpelling = true)] public static extern BOOL Flush([In] HWND window, [In] int reason);
            [DllImport("USER32.dll", ExactSpelling = true)] public static extern BOOL EnumPlaces([In] THINGPROCW first, [In] WNDPROC second);
            [DllImport("USER32.dll", ExactSpelling = true, SetLastError = true)] public static extern BOOL Open([In] HWND window, [Out] POINT* place);
            [DllImport("USER32.dll", ExactSpelling = true, CallingConvention = System.Runtime.InteropServices.CallingConvention.Cdecl)] public static extern int Count([In] int a);
            [DllImport("USER32.dll", ExactSpelling = true)] public static extern HANDLE Take();
        """;

    private const string Types = """
        public struct Point { public int X; public int Y; }
        public struct Cut { public int X; public short Y; }
        public struct Bytes { public uint Size; public IntPtr Data; }
        public struct Two<T> { public T X; public T Y; }
        public delegate int Handler(int message);
        public delegate int LongHandler(long message);
        public abstract class AnyHandle : SafeHandle { protected AnyHandle() : base(default, true) { } }
        """;

    // The bytes do not show which of two numbers comes first. The names do.
    [Theory(Timeout = 600000)]
    [InlineData(Structs + "POINT", "struct Mine { public int X; public int Y; }", "passed")]
    [InlineData(Structs + "POINT", "struct Mine { public int Y; public int X; }", "failed", 0, "x", "Y", 4)]
    [InlineData(Structs + "POINT", "struct Mine(int y, int x) { public int Y { get; } = y; public int X { get; } = x; }", "failed", 0, "x", "Y", 4)]
    [InlineData(Structs + "POINT", "struct Mine { public int Left; public int Top; }", "passed")]
    // A single name can be the same by accident.
    [InlineData(Structs + "POINT", "struct Mine { public int Y; public int Depth; }", "incomplete", 0, "x", "Y", 4)]
    [InlineData(Own + "COLORS", "struct Mine { public uint Green; public uint Blue; public uint Red; }", "failed", 0, "red", "Green", 4)]
    [InlineData(Own + "COLORS", "struct Mine { public uint Red; public uint Blue; public uint Alpha; }", "incomplete", 4, "green", "Blue", 8)]
    // C# often leaves out the type at the start of a name.
    [InlineData(Own + "COUNTS", "struct Mine { public uint Size; public uint Flags; public uint Items; }", "passed")]
    [InlineData(Own + "COUNTS", "struct Mine { public uint Size; public uint Items; public uint Flags; }", "failed", 4, "dwFlags", "Items", 8)]
    [InlineData(Own + "MARKS", "struct Mine { public uint dwItems; public uint dwFlags; }", "failed", 0, "Flags", "dwItems", 4)]
    [InlineData(Own + "MARKS", "struct Mine { private uint _dwItems; private uint _dwFlags; }", "failed", 0, "Flags", "_dwItems", 4)]
    [InlineData(Own + "MARKS", "struct Mine { public uint _flags; public uint m_items; }", "passed")]
    // A shorter name fits as well, unless the code has the exact one somewhere else.
    [InlineData(Own + "BOUNDS", "struct Mine { public uint MinCount; public uint Count; public Point Place; public uint X; }", "passed")]
    [InlineData(Own + "BOUNDS", "struct Mine { public uint Count; public uint MinCount; public Point Place; public uint X; }", "failed", 0, "minCount", "Count", 4)]
    [InlineData(Own + "BOUNDS", "struct Mine { public uint First; public uint Second; public Point Place; public uint Count; }", "incomplete", 16, "tiltX", "Count", 4)]
    [InlineData(Own + "EXTENT", "struct Mine { public int Y; public int X; }", "failed", 0, "cx", "Y", 4)]
    [InlineData(Own + "HELD", "struct Mine { public uint Flags; public uint Items; }", "failed", 0, "m_cItems", "Flags", 4)]
    // In the code, that holds only for the letters of a type. These names begin with a word, so they do not mean x and y.
    [InlineData(Own + "PLACED", "struct Mine { public int left; public int top; public int sizeX; public int sizeY; }", "passed")]
    [InlineData(Own + "PLACED", "struct Mine { public int dstX; public int dstY; public int cX; public int cY; }", "passed")]
    [InlineData(Own + "PLACED", "struct Mine { public int nY; public int nX; public int cx; public int cy; }", "failed", 0, "x", "nY", 4)]
    [InlineData(Own + "FRAMES", "struct Mine { public uint First; public uint Second; public uint RefreshCount; }", "incomplete", 8, "lastVirtualRefreshCount", "RefreshCount", 4)]
    [InlineData(Own + "FRAMES", "struct Mine { public uint PresentCount; public uint RefreshCount; public uint VirtualRefreshCount; }", "passed")]
    [InlineData(Own + "FRAMES", "struct Mine { public uint PresentCount; public uint VirtualRefreshCount; public uint RefreshCount; }", "failed", 4, "refreshCount", "VirtualRefreshCount", 8)]
    // Nobody uses these, so their names do not matter.
    [InlineData(Own + "SPARES", "struct Mine { public uint Reserved2; public uint Value; public uint Reserved1; }", "passed")]
    // Windows begins the buttons at byte 4, so both names have moved by two bytes.
    [InlineData(Own + "MOUSEDATA", "struct Mine { public ushort Flags; public ushort ButtonFlags; public ushort ButtonData; public uint Raw; }", "failed", 2, null, "ButtonFlags", 4)]
    [InlineData(Own + "MOUSEDATA", "struct Mine { public ushort Flags; public ushort ButtonFlags; public ushort ButtonData; public uint Raw; }", "failed", 4, "usButtonFlags", "ButtonData", 6)]
    [InlineData(Own + "MOUSEDATA", "[StructLayout(LayoutKind.Explicit)] struct Mine { [FieldOffset(0)] public ushort Flags; [FieldOffset(4)] public ushort ButtonFlags; [FieldOffset(6)] public ushort ButtonData; [FieldOffset(8)] public uint Raw; }", "passed")]
    // The metadata makes up names for unions, and the code can use them for others.
    [InlineData(Own + "MOUSEDATA", "[StructLayout(LayoutKind.Explicit)] struct Mine { [FieldOffset(0)] public ushort Flags; [FieldOffset(4)] public uint Buttons; [FieldOffset(8)] public Whole Anonymous; } public struct Whole { public uint Raw; }", "passed")]
    // X can be short for tiltX. With a capital letter, it may be another word, so this is worth a look, but no contradiction.
    [InlineData(Own + "PEN", "struct Mine { public Spot Place; public uint Flags; public int X; public int Y; } public struct Spot { public int Left; public int Top; }", "passed")]
    [InlineData(Own + "STYLUS", "struct Mine { public int Left; public int Top; public uint Flags; public int X; public int Y; }", "incomplete", 12, "TiltX", "X", 0)]
    // Many structs have x and y, or left and top, so these two are no more than a single name. With a third one, it is clear.
    [InlineData(Own + "PEN", "struct Mine { public Spot Spot; public int X; public int Y; public uint Flags; } public struct Spot { public int Left; public int Top; }", "failed", 8, "flags", "X", 0)]
    [InlineData(Own + "MOVES", "struct Mine { public int Left; public int Top; public int ToX; public int ToY; public int EndX; public int EndY; }", "incomplete", 0, "fromX", "Left", 8)]
    [InlineData(Own + "MOVES", "struct Mine { public int Left; public int Top; public int Right; public int Bottom; public int EndX; public int EndY; }", "failed", 0, "fromX", "Left", 8)]
    [InlineData(Own + "PEN", "struct Mine { public Point Place; public uint Flags; public int X; public int Y; }", "passed")]
    // Windows can begin all fields of a struct with the same letters.
    [InlineData(Own + "BRUSHED", "struct Mine { public uint Style; public uint Color; public ulong Rest; }", "passed")]
    [InlineData(Own + "BRUSHED", "struct Mine { public uint Color; public uint Style; public ulong Rest; }", "failed", 0, "lbStyle", "Color", 4)]
    [InlineData(Own + "USER", "struct Mine { public uint PasswordAge; public uint Flags; public ulong Rest; }", "failed", 0, "usri1_flags", "PasswordAge", 4)]
    [InlineData(Own + "VERSIONS", "struct Mine { public uint VersionMinor; public uint VersionMajor; }", "failed", 0, "sv101_version_major", "VersionMinor", 4)]
    [InlineData(Own + "OUTPUTS", "struct Mine { public uint Kind; public uint Size; public ulong Rest; }", "failed", 0, "outputbufferSize", "Kind", 4)]
    [InlineData(Own + "AREAS", "struct Mine { private uint _; public int First; public int Second; }", "passed")]
    // A name can be wrong although the one inside of it is right.
    [InlineData(Own + "RANGE", "struct Mine { public Whole Upper; public Whole Lower; } [StructLayout(LayoutKind.Explicit)] public struct Whole { [FieldOffset(0)] public long llValue; }", "failed", 0, "lower", "Upper", 8)]
    // Two fields that belong to different structs are more than one name.
    [InlineData(Own + "SPANS", "struct Mine { public Part A; public Part B; public int Rest; } public struct Part { public Point P; public int K; }", "failed", 0, "count", "X", 4)]
    // The name can be in a struct with only this field. What such a struct in C# calls it says nothing.
    [InlineData(Own + "PAIRED", "struct Mine { public IntPtr pFirst; public IntPtr pSecond; }", "passed")]
    [InlineData(Own + "PAIRED", "struct Mine { public IntPtr pSecond; public IntPtr pFirst; }", "failed", 0, "one", "pSecond", 8)]
    [InlineData(Own + "PLACED", "struct Mine { public int left; public int top; public Column right; public Row bottom; } public struct Column { public int x; } public struct Row { public int y; }", "passed")]
    // A struct that stands for several pairs of fields has the same names again and again.
    [InlineData(Own + "METHODS", "struct Mine { public uint Kind; public Bytes Blob; public Bytes Roots; }", "passed")]
    [InlineData(Structs + "CORNERS", "struct Mine { public Point First; public Point Second; }", "passed")]
    [InlineData(Structs + "CORNERS", "struct Mine { [MarshalAs(UnmanagedType.ByValArray, SizeConst = 2)] public Point[] Corners; }", "passed")]
    [InlineData(Structs + "CORNERS", "struct Mine { public Point First; public int Y; public int X; }", "failed", 8, "x", "Y", 12)]
    // The same name in two places is still a single one.
    [InlineData(Structs + "CORNERS", "struct Mine { public Half First; public Half Second; } public struct Half { public int Left; public int X; }", "incomplete", 4, "y", "X", 0)]
    public void The_names_of_fields_show_their_order(string native, string declaration, string result, int? place = null, string? expected = null, string? actual = null, int? other = null) =>
        AssertProperty(Check(declaration, native, platform: "x64"), place is null ? null : FormattableString.Invariant($"layout[{place}].name"), expected, actual, FormattableString.Invariant($"Windows has {actual} at byte {other}."), result);

    // The same behind a pointer, where only the worst difference is reported.
    [Theory(Timeout = 600000)]
    [InlineData("public int X; public int Y;", "passed")]
    [InlineData("public int Left; public int Top;", "passed")]
    [InlineData("public int Y; public int X;", "failed", "At byte 0, Windows has x, and the code has Y. Windows has Y at byte 4.")]
    [InlineData("public int Y; public int Depth;", "incomplete", "At byte 0, Windows has x, and the code has Y. Windows has Y at byte 4.")]
    [InlineData("public int Y; public short X;", "failed", "At byte 4, Windows has a number of 4 bytes, and the code has a number of 2 bytes.")]
    public void The_names_count_behind_a_pointer_as_well(string fields, string result, string? reason = null) =>
        AssertProperty(Check($"unsafe struct Mine {{ public Mine* Next; public Place* Here; public IntPtr Id; }} public struct Place {{ {fields} }}", Structs + "NODE", platform: "x64"),
            result == "passed" ? null : "layout[8]", "POINT*", "Place*", reason, result);

    // If the layout is wrong, every name can be somewhere else. And what it shows does not have to be there twice.
    [Theory(Timeout = 600000)]
    [InlineData(Structs + "TIGHT", "public uint Second; public byte First;", "failed")]
    [InlineData(Own + "COLORS", "public float Red; public uint Green; public uint Blue;", "incomplete")]
    public void A_wrong_layout_says_enough(string native, string fields, string result)
    {
        Win32PInvoke.Evidence evidence = Check($"struct Mine {{ {fields} }}", native, platform: "x64");
        Assert.Equal(["layout"], evidence.Properties.Select(property => property.Name));
        Assert.Equal(result, evidence.Result);
    }

    // In a union, another field in the same place can hide a wrong one. Only the name shows it.
    [Theory(Timeout = 600000)]
    [InlineData("[FieldOffset(0)] public int Value;", "passed")]
    [InlineData("[FieldOffset(0)] public int LValue;", "passed")]
    [InlineData("[FieldOffset(0)] public int lValue; [FieldOffset(0)] public float fltValue; [FieldOffset(0)] public long llValue; [FieldOffset(0)] public Point place;", "passed")]
    [InlineData("[FieldOffset(0)] public uint lValue;", "passed")]
    [InlineData("[FieldOffset(0)] public float lValue;", "incomplete", "int", "float", "Windows has lValue here with another type. " + Several)]
    [InlineData("[FieldOffset(0)] public long lValue;", "incomplete", "int", "long", "Windows has lValue here with another type. " + Several)]
    [InlineData("[FieldOffset(0)] public int fltValue;", "incomplete", "float", "int", "Windows has fltValue here with another type. " + Several)]
    [InlineData("[FieldOffset(0)] public long place;", "passed")]
    [InlineData("[FieldOffset(0)] public long Other;", "passed")]
    [InlineData("[FieldOffset(0), MarshalAs(UnmanagedType.LPWStr)] public string pwszValue;", "passed")]
    [InlineData("[FieldOffset(0), MarshalAs(UnmanagedType.LPStr)] public string pszValue;", "passed")]
    [InlineData("[FieldOffset(0), MarshalAs(UnmanagedType.LPWStr)] public string pszValue;", "incomplete", "PSTR", "PWSTR", "Windows has pszValue here with another type. " + Several)]
    [InlineData("[FieldOffset(0)] public IntPtr pszValue;", "passed")]
    [InlineData("[FieldOffset(0)] public short lValue;", "incomplete", "int", "short", "Windows has lValue here with another type. " + Several)]
    [InlineData("[FieldOffset(0)] public double llValue;", "incomplete", "long", "double", "Windows has llValue here with another type. " + Several)]
    [InlineData("[FieldOffset(0)] public fixed ushort chars[3];", "passed")]
    [InlineData("[FieldOffset(0)] public short chars;", "passed")]
    [InlineData("[FieldOffset(0)] public byte chars;", "incomplete", "ushort[3]", "byte", "Windows has chars here with another type. " + Several)]
    [InlineData("[FieldOffset(0)] public fixed ushort chars[4];", "incomplete", "ushort[3]", "ushort[4]", "Windows has chars here with another type. " + Several)]
    [InlineData("[FieldOffset(0)] public IntPtr lValue;", "incomplete", "int", "pointer-sized", "Windows has lValue here with another type. " + Several)]
    public void In_a_union_the_field_with_the_same_name_counts(string fields, string result, string? expected = null, string? actual = null, string? reason = null) =>
        AssertProperty(Check($"[StructLayout(LayoutKind.Explicit)] struct Mine {{ {fields} {(fields.Contains("string") ? "" : "[FieldOffset(0)] private long all;")} }}", Own + "VALUE", platform: "x64"), result == "passed" ? null : "layout[0]", expected, actual, reason, result);

    private const string Several = "The layout does not show that, because there are several fields in this place.";

    // If the code has one alternative as a whole, it does not need what another one has in between.
    [Theory(Timeout = 600000)]
    [InlineData("public uint Type; public ushort Flags; public uint Buttons; public uint Extra;", "passed")]
    [InlineData("public uint Type; public ushort Code; public ushort Scan; public uint Flags; public uint Extra;", "passed")]
    [InlineData("public uint Type;", "incomplete", "The struct begins like the one in Windows, but has only 4 of 16 bytes. That is fine as long as the memory behind it belongs to it as well.")]
    [InlineData("public uint Type; public ushort Flags; public uint Buttons;", "incomplete", "The struct begins like the one in Windows, but has only 12 of 16 bytes. That is fine as long as the memory behind it belongs to it as well.")]
    [InlineData("public uint Type; public ushort Code; private short gap; public uint Flags; public uint Extra;", "passed")]
    public void A_struct_can_have_one_alternative_of_a_union(string fields, string result, string? reason = null) =>
        AssertProperty(Check($"struct Mine {{ {fields} }}", Own + "EVENTS", platform: "x64"), result == "passed" ? null : "layout", null, null, reason, result);

    // The first two alternatives have something at byte 6, and the third one is not what the code has.
    [Theory(Timeout = 600000)]
    [InlineData("public uint Type; public ushort Code; public ushort Scan; public uint Flags; public uint Extra;", "passed")]
    [InlineData("public uint Type; public ushort Code; public byte Scan; public uint Flags; public uint Extra;", "passed")]
    [InlineData("public uint Type; public ushort Code; public uint Flags; public uint Extra;", "incomplete", "At byte 6, Windows has a number of 2 bytes, and the code has no field.")]
    public void A_forgotten_field_shows_in_a_union_as_well(string fields, string result, string? reason = null) =>
        AssertProperty(Check($"struct Mine {{ {fields} }}", Own + "PACKETS", platform: "x64"), result == "passed" ? null : "layout", null, null, reason, result);

    // .NET converts a struct that it copies, and nobody does so behind a pointer.
    [Theory(Timeout = 600000)]
    [InlineData(Structs + "SECURITY", "struct Mine { public uint Length; public IntPtr Descriptor; public int Inherit; }", "passed")]
    [InlineData(Structs + "SECURITY", "struct Mine { public uint Length; public IntPtr Descriptor; }", "incomplete", "The struct begins like the one in Windows, but has only 16 of 24 bytes. That is fine as long as the code says so in nLength.")]
    [InlineData(Structs + "POINT", "struct Mine { public int X; }", "incomplete", "The struct begins like the one in Windows, but has only 4 of 8 bytes. That is fine as long as the memory behind it belongs to it as well.")]
    [InlineData(Structs + "POINT", "struct Mine { public int X; public int Y; public int Z; }", "incomplete", "The struct begins like the one in Windows, but has 12 bytes instead of 8. Some methods take a longer struct as well.")]
    [InlineData(Structs + "POINT", "struct Mine { public int X; public short Y; }", "failed", "At byte 4, Windows has a number of 4 bytes, and the code has a number of 2 bytes.")]
    [InlineData(Own + "TRUTH", "struct Mine { public int First; public int Second; }", "passed")]
    [InlineData(Own + "TRUTH", "struct Mine { [MarshalAs(UnmanagedType.Bool)] public bool First; public int Second; }", "passed")]
    [InlineData(Own + "TRUTH", "struct Mine { public bool First; public int Second; }", "incomplete", Converted + "At byte 0, Windows has a number of 4 bytes, and the code has a single byte.")]
    [InlineData(Own + "TRUTH", "struct Mine { public Inner First; public int Second; } public struct Inner { [MarshalAs(UnmanagedType.Bool)] public bool Value; }", "passed")]
    [InlineData(Own + "SMALL", "struct Mine { public byte First; public byte Second; }", "passed")]
    [InlineData(Own + "SMALL", "struct Mine { public bool First; public bool Second; }", "incomplete",
        AsItIs + "The struct has 8 bytes in the code, and 2 in Windows.")]
    [InlineData(Own + "SMALL", "struct Mine { public bool First; public int Second; }", "failed", "The struct has 8 bytes in the code, and 2 in Windows.")]
    // A struct with text or objects is only for .NET.
    [InlineData(Structs + "CLASS", "[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Mine { public uint Style; public Handler Procedure; public string Name; }", "passed")]
    [InlineData(Structs + "NAMED", "[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Mine { public uint Kind; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; }", "passed")]
    [InlineData(Structs + "NAMED", "struct Mine { public uint Kind; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; }", "failed", "The struct has 36 bytes in the code, and 68 in Windows.")]
    // The runtime cannot convert such a buffer, so the code can only use it as it is.
    [InlineData(Structs + "NAMED", "unsafe struct Mine { public uint Kind; public fixed char Name[32]; }", "passed")]
    [InlineData(Structs + "NAMED", "struct Mine { public uint Kind; public InlineArray16<ushort> First; public InlineArray16<ushort> Second; }", "passed")]
    [InlineData(Structs + "NAMED", "struct Mine { public uint Kind; public InlineArray16<char> First; public InlineArray16<char> Second; }", "incomplete",
        AsItIs + "The struct has 36 bytes in the code, and 68 in Windows.")]
    [InlineData(Structs + "NAMED", "struct Mine { public uint Kind; public InlineArray16<Missing> First; }", "incomplete",
        "HAIRS cannot tell the layout of Mine because of its field InlineArray16<Missing>. HAIRS does not find the type Missing. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData(Structs + "NAMED", "struct Mine { public uint Kind; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = Names.Length)] public string Name; }", "incomplete",
        "HAIRS cannot tell the layout of Mine because of its field Mine.Name. HAIRS does not find Names.Length in the attribute MarshalAs. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData(Structs + "POINT", "[StructLayout(LayoutKind.Explicit)] struct Mine { [FieldOffset(0)] public int X; [FieldOffset(Names.Second)] public int Y; }", "incomplete",
        "HAIRS does not find Names.Second in the attribute FieldOffset, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData(Structs + "POINT", "struct Mine { public Two<int> Both; }", "passed")]
    [InlineData(Structs + "POINT", "struct Mine { public Two<short> Both; }", "failed", "The struct has 4 bytes in the code, and 8 in Windows.")]
    [InlineData(Structs + "POINT", "[StructLayout(LayoutKind.Sequential)] class Mine { public int X; public int Y; }", "passed")]
    [InlineData(Structs + "SECURITY", "[StructLayout(LayoutKind.Sequential)] class Mine { public uint Length; public IntPtr Descriptor; public bool Inherit; }", "passed")]
    // Windows has only the first character of this text. The last bytes can be unused.
    [InlineData(Own + "TITLED", "[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Mine { public uint Size; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 5)] public string Title; }", "passed")]
    [InlineData(Own + "TITLED", "[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Mine { public uint Size; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 6)] public string Title; }", "passed")]
    [InlineData(Own + "TITLED", "[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Mine { public uint Size; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 2)] public string Title; }", "passed")]
    [InlineData(Own + "TITLED", "struct Mine { public uint Size; public char Title; }", "incomplete", 
        AsItIs + "At byte 4, Windows has a number of 2 bytes, and the code has a single byte. In a struct, char becomes CHAR unless CharSet or MarshalAs says otherwise.")]
    // Nobody knows the order of such fields, and .NET does not hand them over.
    [InlineData(Structs + "POINT", "struct Mine { public (int X, int Y) Both; }", "incomplete",
        "HAIRS cannot tell the layout of Mine because of its field Mine.Both. .NET orders the fields of (int X, int Y) by itself.")]
    // A handle is a struct only in the metadata.
    [InlineData(Structs + "HWND", "struct Mine { public IntPtr Value; }", "passed")]
    [InlineData(Structs + "HWND", "readonly struct Mine(nint value) { public readonly nint Value = value; }", "passed")]
    [InlineData(Structs + "HWND", "struct Mine { public long Value; }", "incomplete", "Mine has the size of HWND only in some builds.")]
    [InlineData(Structs + "HWND", "struct Mine { public int Value; }", "failed", "Windows has 8 bytes here, and the code has 4 bytes.")]
    [InlineData(Structs + "HRESULT", "struct Mine { public int Value; }", "passed")]
    public void A_struct_can_have_an_entry_of_its_own(string native, string declaration, string result, string? reason = null) =>
        AssertProperty(Check(declaration, native, platform: "x64"), result == "passed" ? null : "layout", null, null, reason, result);

    // Such a project does not convert anything for an import, whatever MarshalAs says.
    [Theory(Timeout = 600000)]
    [InlineData("[MarshalAs(UnmanagedType.Bool)] public bool First; public int Second;", "At byte 0, Windows has a number of 4 bytes, and the code has a single byte.")]
    [InlineData("public bool First; public int Second;", "At byte 0, Windows has a number of 4 bytes, and the code has a single byte.")]
    public void A_project_can_switch_the_conversion_off(string fields, string reason) =>
        AssertProperty(Check($"struct Mine {{ {fields} }}", Own + "TRUTH", platform: "x64", assembly: "[assembly: DisableRuntimeMarshalling]"), "layout", null, null,
            "This is so if .NET converts the struct, as with Marshal.PtrToStructure. As it is in memory, for example with DllImport or behind a pointer, it differs. " + reason, "incomplete");

    private const string Converted = "This is so if .NET converts the struct, as with DllImport or Marshal.PtrToStructure. As it is in memory, for example behind a pointer, it differs. ";
    private const string AsItIs = "This is so for the struct as it is in memory, for example behind a pointer. If .NET converts it, as with DllImport or Marshal.PtrToStructure, it differs. ";

    // Windows has some structs once for each processor. The types inside of them do not say so themselves.
    [Theory(Timeout = 600000)]
    [InlineData("CONTEXT", "struct Mine { public uint Flags; public Inner Part; } public struct Inner { public uint Size; }", "x86", "passed")]
    [InlineData("CONTEXT", "struct Mine { public uint Flags; public Inner Part; } public struct Inner { public uint Size; }", "x64", "failed", "The struct has 8 bytes in the code, and 16 in Windows.")]
    [InlineData("CONTEXT", "struct Mine { public uint Flags; public Inner Part; } public struct Inner { public uint Size; }", null, "failed",
        "The struct has 8 bytes in the code, and 16 in Windows. This is so for pointers of eight bytes. If the code is not for them, select a platform with --platform.")]
    [InlineData("CONTEXT+PART", "struct Mine { public uint Size; }", "x86", "passed")]
    [InlineData("CONTEXT+PART", "struct Mine { public uint Size; }", "x64", "failed", "The struct has 4 bytes in the code, and 8 in Windows.")]
    [InlineData("CONTEXT+PART", "struct Mine { public ulong Size; }", "x64", "passed")]
    [InlineData("CONTEXT+PART", "struct Mine { public uint Size; }", null, "failed",
        "The struct has 4 bytes in the code, and 8 in Windows. This is so for pointers of eight bytes. If the code is not for them, select a platform with --platform.")]
    public void A_type_can_be_for_one_processor(string native, string declaration, string? platform, string result, string? reason = null) =>
        AssertProperty(Check(declaration, Own + native, platform: platform, metadata: Contexts.Value), result == "passed" ? null : "layout", null, null, reason, result);

    [Theory(Timeout = 600000)]
    [InlineData("CONTEXT+PART", "struct Mine { public uint Size; }", "ARM64", "The metadata does not define CONTEXT+PART for ARM64.")]
    [InlineData("CONTEXTPROC", "delegate void Mine(uint a);", "x86", null)]
    [InlineData("CONTEXTPROC", "delegate void Mine(ulong a);", "x64", null)]
    [InlineData("CONTEXTPROC", "delegate void Mine(uint a);", "ARM64", "The metadata does not define CONTEXTPROC for ARM64.")]
    [InlineData("CONTEXTPROC", "delegate void Mine(uint a);", null, "CONTEXTPROC is not the same on every processor. Select one with --platform.")]
    public void A_type_for_other_processors_has_no_result(string native, string declaration, string? platform, string? problem)
    {
        Win32PInvoke.Evidence evidence = Check(declaration, Own + native, platform: platform, metadata: Contexts.Value);
        Assert.Equal((problem is null ? "passed" : "incomplete", problem), (evidence.Result, evidence.Problem));
    }

    // C# cannot declare a name twice, so the second one gets it afterwards.
    private static readonly Lazy<byte[]> Contexts = new(() =>
    {
        byte[] image = [.. Win32ComInterfaceTests.MetadataWith("""
            IWidget : IUnknown { }
            [SupportedArchitecture(Architecture.X86)] public struct CONTEXT { public uint flags; public PART part; public struct PART { public uint size; } }
            [SupportedArchitecture(Architecture.X64)] public struct CONTEXU { public uint flags; public PART part; public struct PART { public ulong size; } }
            [SupportedArchitecture(Architecture.X86), System.Runtime.InteropServices.UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate void CONTEXTPROC(uint a);
            [SupportedArchitecture(Architecture.X64), System.Runtime.InteropServices.UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate void CONTEXUPROC(ulong a);
            public struct LAST { public int a;
            """)];
        int found = 0;
        for (int place; (place = image.AsSpan().IndexOf("CONTEXU"u8)) >= 0; found++)
            "CONTEXT"u8.CopyTo(image.AsSpan(place));
        Assert.Equal(2, found);
        return image;
    });

    // An entry names the struct for one kind of text, so there is no doubt which one is meant.
    [Theory(Timeout = 600000)]
    [InlineData(Structs + "RECORDA", "struct Mine { public IntPtr Next; [MarshalAs(UnmanagedType.LPStr)] public string Name; }")]
    [InlineData(Structs + "RECORDA", "unsafe struct Mine { public Mine* Next; public byte* Name; }")]
    [InlineData(Structs + "RECORDW", "unsafe struct Mine { public Mine* Next; public char* Name; }")]
    [InlineData(Own + "THINGPROCA", "unsafe delegate bool Mine(byte* name, Record* record); public unsafe struct Record { public Record* Next; public byte* Name; }")]
    [InlineData(Own + "THINGPROCW", "unsafe delegate bool Mine(char* name, Record* record); public unsafe struct Record { public Record* Next; public char* Name; }")]
    public void An_entry_can_be_for_either_kind_of_text(string native, string declaration) =>
        AssertProperty(Check(declaration, native, platform: "x64"), null, null, null, null, "passed");

    // The metadata often has only the interface for ANSI text, as with structs.
    [Theory(Timeout = 600000)]
    [InlineData("00000016-0002-0003-0405-060708090a0b", "The metadata has IShellLinkA here, and the code fits IShellLinkW. The metadata often names the one for ANSI text, also where Windows takes IShellLinkW.")]
    [InlineData("00000015-0002-0003-0405-060708090a0b", "The metadata has IShellLinkA here, and the code fits only that one. The metadata often names the one for ANSI text, also where Windows takes IShellLinkW.")]
    [InlineData("00000001-0002-0003-0405-060708090a0b", null, "failed")]
    public void The_metadata_can_name_the_wrong_one_of_two_interfaces(string id, string? reason, string result = "incomplete") =>
        AssertProperty(Check($"struct Mine {{ [MarshalAs(UnmanagedType.Interface)] public ILink Link; }} [ComImport, Guid(\"{id}\"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface ILink {{ }}", Own + "LINKDATA", platform: "x64"),
            "layout[0]", "IShellLinkA*", "ILink*", reason, result);

    // Windows calls this kind of function, so its parameters go to C#, and its result goes back.
    [Theory(Timeout = 600000)]
    [InlineData("WNDPROC", "delegate int Mine(int message);", "passed")]
    [InlineData("WNDPROC", "[UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Mine(int message);", "passed")]
    [InlineData("WNDPROC", "[UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Mine(int message);", "failed", "callingConvention", "StdCall", "Cdecl")]
    [InlineData("CPROC", "[UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Mine(int message);", "passed")]
    [InlineData("WNDPROC", "delegate int Mine(long message);", "failed", "signature.parameter[0]", "int", "long")]
    [InlineData("WNDPROC", "delegate void Mine(int message);", "failed", "signature.return", "int", "void", "Windows reads what the function returns, and the code returns nothing.")]
    [InlineData("WNDPROC", "delegate int Mine(int message, int more);", "failed", "signature.parameterCount", "1", "2")]
    [InlineData("WNDPROC", "delegate T Mine<T>(T message);", "failed", "signature", "WNDPROC", "Mine", ".NET makes no function of a generic delegate, and Mine is one.")]
    [InlineData("FILLPROC", "delegate void Mine(in Point place, out uint value, ref uint state);", "passed")]
    [InlineData("FILLPROC", "delegate void Mine(out Point place, out uint value, ref uint state);", "incomplete", "signature.parameter[0].direction", "in", "out", "Windows hands over a value, but C# does not get it.")]
    [InlineData("FILLPROC", "delegate void Mine(in Point place, in uint value, ref uint state);", "incomplete", "signature.parameter[1].direction", "out", "in", "Windows expects a value, but C# does not hand one back.")]
    [InlineData("FILLPROC", "delegate int Mine(in Point place, out uint value, ref uint state);", "incomplete", "signature.return", "void", "int", "Windows ignores the result.")]
    [InlineData("FILLPROC", "delegate void Mine(in Cut place, out uint value, ref uint state);", "failed", "signature.parameter[0].layout", null, null, "At byte 4, Windows has a number of 4 bytes, and the code has a number of 2 bytes.")]
    [InlineData("DATAPROC", "delegate int Mine(IntPtr data, uint other, uint size);", "failed", "signature.parameter[1].name", "size", "other", "Windows has other as parameter[2].")]
    [InlineData("DATAPROC", "delegate int Mine(byte[] data, uint size, uint other);", "incomplete", "signature.parameter[0].length", "parameter[1]", null, "MarshalAs does not say how many elements there are, so C# gets only the first one.")]
    [InlineData("ENUMPROC", "delegate bool Mine(IntPtr window, string text, ref Point place);", "failed", "signature.parameter[1]", "PWSTR", "PSTR", "In a delegate, string becomes PSTR unless CharSet or MarshalAs says otherwise.")]
    [InlineData("ENUMPROC", "[UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode)] delegate bool Mine(IntPtr window, string text, ref Point place);", "passed")]
    // Code can also get such a function from Windows and call it. Then a class for a handle works.
    [InlineData("OPENPROC", "delegate IntPtr Mine(SafeWaitHandle file, int access);", "incomplete", "signature.parameter[0]", "HANDLE", "SafeWaitHandle",
        "If Windows calls the function, .NET cannot make or return an object for a handle there. That works only if the code calls it.")]
    // An import does not look into a function that another one gets. Here, this is only one step.
    [InlineData("GETPROC", "delegate void Mine(Handler other);", "passed")]
    [InlineData("GETPROC", "delegate void Mine(Lost other); [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = Names.Text)] public delegate int Lost(int message);", "incomplete", "signature.parameter[0]", "WNDPROC", "Lost",
        "HAIRS cannot tell how .NET makes a function of Lost.")]
    [InlineData("WNDPROC", "delegate int Mine([MarshalAs(Names.Kind)] int message);", "incomplete", "signature.parameter[0]", "int", "int", "HAIRS does not find Names.Kind in the attribute MarshalAs. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("GETPROC", "delegate void Mine(LongHandler other);", "failed", "signature.parameter[0]", "WNDPROC", "LongHandler", "In the function, its parameter[0] is long, and Windows has int.")]
    public void A_delegate_can_stand_for_a_function_that_Windows_calls(string native, string declaration, string result, string? property = null, string? expected = null, string? actual = null, string? reason = null) =>
        AssertProperty(Check(declaration, Structs + native, platform: "x64"), property, expected, actual, reason, result);

    [Fact(Timeout = 600000)]
    public void A_generic_delegate_is_not_compared_any_further() => Assert.Equal(["callingConvention", "signature"],
        Check("delegate T Mine<T>(T message, int more);", Structs + "WNDPROC", platform: "x64").Properties.Select(property => property.Name));

    // The code finds a method by its slot. Its delegate gets the object first.
    [Theory(Timeout = 600000)]
    [InlineData("IWidget", "Draw", "delegate int Mine(IntPtr self, in Point place, uint color);", "passed")]
    [InlineData("IWidget", "Draw", "unsafe delegate int Mine(void* self, Point* place, uint color);", "passed")]
    [InlineData("IWidget", "Draw", "delegate int Mine(IntPtr self, uint color, in Point place);", "failed", "slot[3].Draw.parameter[1]", "POINT*", "uint", "Windows has 8 bytes here, and the code has 4 bytes.")]
    [InlineData("IWidget", "Draw", "delegate int Mine(in Point place, uint color);", "failed", "slot[3].Draw.parameterCount", "3", "2")]
    [InlineData("IWidget", "Draw", "delegate int Mine(IntPtr self, in Cut place, uint color);", "failed", "slot[3].Draw.parameter[1].layout", null, null, "At byte 4, Windows has a number of 4 bytes, and the code has a number of 2 bytes.")]
    [InlineData("IWidget", "Draw", "[UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Mine(IntPtr self, in Point place, uint color);", "failed", "callingConvention", "StdCall", "Cdecl")]
    [InlineData("IWidget", "Clear", "delegate void Mine(IntPtr self, Point place);", "passed")]
    [InlineData("IWidget", "Clear", "delegate int Mine(IntPtr self, Point place);", "failed", "slot[4].Clear.return", "void", "int", "Windows returns nothing here, so the code gets a value without a meaning.")]
    [InlineData("IWidget", "GetCount", "delegate uint Mine(IntPtr self);", "passed")]
    [InlineData("IWidget", "Fill", "delegate int Mine(IntPtr self, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] uint[] items, uint count);", "passed")]
    [InlineData("IWidget", "Fill", "delegate int Mine(IntPtr self, uint[] items, uint count);", "passed")]
    [InlineData("IWidget", "Fill", "delegate int Mine(IntPtr self, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] uint[] items, uint count);", "failed", "slot[9].Fill.parameter[1].length", "parameter[2]", "parameter[1]",
        "Windows counts in parameter[2], but the code names parameter[1].")]
    // A method writes a struct that it returns to a place after the object. A function would not.
    [InlineData("IWidget", "GetSize", "delegate void Mine(IntPtr self, out Point size);", "passed")]
    [InlineData("IWidget", "GetSize", "delegate IntPtr Mine(IntPtr self, out Point size);", "passed")]
    [InlineData("IWidget", "GetSize", "delegate Point Mine(IntPtr self);", "failed", "slot[5].GetSize.return", "POINT", "Point", "Windows returns the struct of a method through a pointer. Declare it as the second parameter, with out.")]
    [InlineData("IWidget", "GetSize", "delegate void Mine(IntPtr self);", "failed", "slot[5].GetSize.return", "POINT", "void", "Windows returns the struct of a method through a pointer. Declare it as the second parameter, with out.")]
    // The methods of the base come first, and an interface can have another one of the same name.
    [InlineData("IWidget", "QueryInterface", "delegate int Mine(IntPtr self, in Guid id, out IntPtr result);", "passed")]
    [InlineData("IWidget", "Release", "delegate uint Mine(IntPtr self, int more);", "failed", "slot[2].Release.parameterCount", "1", "2")]
    [InlineData("IWidget2", "Clear", "delegate void Mine(IntPtr self, uint a);", "passed")]
    [InlineData("IWidget2", "Draw", "delegate int Mine(IntPtr self, in Point place);", "failed", "slot[3].Draw.parameterCount", "3", "2")]
    [InlineData("IWidget", "slot[7]", "delegate void Mine(IntPtr self, int a);", "passed")]
    [InlineData("IWidget", "slot[8]", "delegate void Mine(IntPtr self, float a);", "passed")]
    [InlineData("IWidget", "slot[8]", "delegate void Mine(IntPtr self, int a);", "failed", "slot[8].Set.parameter[1]", "float", "int")]
    public void A_delegate_can_stand_for_a_method(string type, string member, string declaration, string result, string? property = null, string? expected = null, string? actual = null, string? reason = null) =>
        AssertProperty(Check(declaration, Own + type, member, platform: "x64"), property, expected, actual, reason, result);

    // The code finds such a function with GetProcAddress, so no import names it.
    [Theory(Timeout = 600000)]
    [InlineData("Open", "[UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)] delegate bool Mine(IntPtr window, out Point place);", "passed")]
    [InlineData("Open", "[UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)] delegate bool Mine(SafeWaitHandle window, out Point place);", "passed")]
    [InlineData("Open", "delegate bool Mine(IntPtr window, out Point place);", "incomplete", "setLastError", "true", "false",
        "Windows sets an error code here, and without SetLastError, .NET does not keep it. That is fine as long as no code reads it.")]
    [InlineData("Open", "[UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)] delegate bool Mine(IntPtr window, in Point place);", "incomplete", "signature.parameter[1].direction", "out", "in",
        "Windows writes here, but C# does not take over what it writes.")]
    [InlineData("Count", "[UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Mine(int a);", "passed")]
    [InlineData("Count", "delegate int Mine(int a);", "failed", "callingConvention", "Cdecl", "StdCall")]
    [InlineData("Take", "delegate SafeWaitHandle Mine();", "passed")]
    [InlineData("Take", "delegate AnyHandle Mine();", "failed", "signature.return", "HANDLE", "AnyHandle", "AnyHandle is abstract, so the runtime cannot make one of a handle that it gets.")]
    public void A_delegate_can_stand_for_an_export(string export, string declaration, string result, string? property = null, string? expected = null, string? actual = null, string? reason = null) =>
        AssertProperty(Check(declaration, Own + "Apis", export: export, platform: "x64"), property, expected, actual, reason, result);

    // Without runtime marshalling, a delegate refuses what an import does.
    [Theory(Timeout = 600000)]
    [InlineData("delegate void Mine(Point* place, uint* value, uint* state);", "passed")]
    [InlineData("delegate void Mine(in Point place, uint* value, uint* state);", "failed", "signature.parameter[0]", "POINT*", "ref", "The project uses DisableRuntimeMarshalling, so .NET cannot hand over a reference.")]
    [InlineData("[UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)] delegate void Mine(Point* place, uint* value, uint* state);", "failed", "setLastError", "false", "true",
        "The project uses DisableRuntimeMarshalling, so .NET refuses SetLastError.")]
    public void A_delegate_can_do_without_the_runtime(string declaration, string result, string? property = null, string? expected = null, string? actual = null, string? reason = null) =>
        AssertProperty(Check(declaration.Replace("delegate", "unsafe delegate"), Structs + "FILLPROC", platform: "x64", assembly: "[assembly: DisableRuntimeMarshalling]"), property, expected, actual, reason, result);

    // What an entry names has to fit what it is for.
    [Theory(Timeout = 600000)]
    [InlineData("struct Mine { public int X; }", Structs + "NOTHING", null, null, "The metadata does not have the type Windows.Win32.Foundation.NOTHING.")]
    [InlineData("struct Mine { public int X; }", Structs + "KIND", null, null, "KIND is no struct in the metadata.")]
    [InlineData("struct Mine { public int X; }", Own + "IWidget", null, null, "IWidget is no struct in the metadata.")]
    [InlineData("struct Mine { public int X; }", null, null, null, "The entry has to name the metadata and a type in it.")]
    [InlineData("class Mine { public int X; }", Structs + "POINT", null, null, "HAIRS cannot tell yet what Windows gets for this Mine.")]
    [InlineData("[StructLayout(LayoutKind.Auto)] struct Mine { public int X; public int Y; }", Structs + "POINT", null, null, ".NET orders the fields of Mine by itself, so it cannot hand over the struct.")]
    [InlineData("[NativeMarshalling(typeof(Point))] struct Mine { public int X; }", Structs + "POINT", null, null, "Mine has a marshaller of its own, so Windows gets another struct.")]
    [InlineData("struct Mine<T> { public T X; public T Y; }", Structs + "POINT", null, null, "Mine is generic, so its layout depends on how the code uses it.")]
    [InlineData("[Missing.StructLayout(0)] struct Mine { public int X; }", Structs + "POINT", null, null, "HAIRS does not find the attribute StructLayout, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("[Missing.UnmanagedFunctionPointer(0)] delegate int Mine(int message);", Structs + "WNDPROC", null, null, "HAIRS does not find the attribute UnmanagedFunctionPointer, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("delegate int Mine([Missing.MarshalAs(0)] int message);", Structs + "WNDPROC", null, null, "HAIRS does not find the attribute MarshalAs, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    // The compiler leaves out what it does not find. Without this, the default would count.
    [InlineData("[StructLayout(Names.Kind)] struct Mine { public int X; public int Y; }", Structs + "POINT", null, null, "HAIRS does not find Names.Kind in the attribute StructLayout, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("[StructLayout((LayoutKind)Names.Kind)] struct Mine { public int X; public int Y; }", Structs + "POINT", null, null, "HAIRS does not find (LayoutKind)Names.Kind in the attribute StructLayout, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("[StructLayout(LayoutKind.Sequential, Pack = Names.Pack)] struct Mine { public int X; public int Y; }", Structs + "POINT", null, null, "HAIRS does not find Names.Pack in the attribute StructLayout, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("[StructLayout(LayoutKind.Sequential, CharSet = Names.Text)] struct Mine { public int X; public int Y; }", Structs + "POINT", null, null, "HAIRS does not find Names.Text in the attribute StructLayout, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("[UnmanagedFunctionPointer(Names.Convention)] delegate int Mine(int message);", Structs + "WNDPROC", null, null, "HAIRS does not find Names.Convention in the attribute UnmanagedFunctionPointer, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("[UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = Names.Text)] delegate int Mine(int message);", Structs + "WNDPROC", null, null, "HAIRS does not find Names.Text in the attribute UnmanagedFunctionPointer, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("delegate ref int Mine(int message);", Structs + "WNDPROC", null, null, "Mine returns a reference. HAIRS cannot tell what Windows gets for that.")]
    [InlineData("delegate int Mine(int message);", Structs + "FARPROC", null, null, "FARPROC stands for any function, so there is nothing to compare.")]
    [InlineData("delegate int Mine(int message);", Structs + "POINT", null, null, "POINT is no function in the metadata. For a method or an export, the entry also needs member or entryPoint.")]
    [InlineData("delegate int Mine(IntPtr self);", Own + "IWidget", "Paint", null, "IWidget has no method Paint.")]
    [InlineData("delegate int Mine(IntPtr self);", Own + "IWidget", "slot[10]", null, "IWidget has no method slot[10].")]
    [InlineData("delegate void Mine(IntPtr self, int a);", Own + "IWidget", "Set", null, "IWidget has several methods with the name Set. Name one of them by its slot: slot[7] with (int) or slot[8] with (float).")]
    [InlineData("delegate void Mine(IntPtr self, int a);", Structs + "POINT", "Set", null, "The metadata does not have the interface Windows.Win32.Foundation.POINT with all of its bases.")]
    [InlineData("delegate void Mine(int a);", Own + "Apis", null, "Close", "The metadata type Windows.Win32.Com.Apis has no function Close.")]
    public void An_entry_has_to_name_something_that_fits(string declaration, string? type, string? member, string? export, string problem)
    {
        Win32PInvoke.Evidence evidence = Check(declaration, type, member, export);
        Assert.Equal(("incomplete", problem), (evidence.Result, evidence.Problem));
    }

    private const string Layout = "[StructLayout(LayoutKind.Sequential)] struct ", Function = "[UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate int ";

    // A draft takes the type with the same name. Without an attribute, only a name as Windows writes it says what the type is for.
    [Theory(Timeout = 600000)]
    [InlineData(Layout + "POINT { }", "POINT")]
    [InlineData(Layout + "Point { }", "POINT")]
    [InlineData("[StructLayout(LayoutKind.Sequential)] class Point { }", "POINT")]
    [InlineData("struct POINT { }", "POINT")]
    [InlineData("struct Point { }", null)]
    [InlineData("unsafe struct Point { public fixed int Values[2]; }", "POINT")]
    [InlineData("struct Point { [MarshalAs(UnmanagedType.Bool)] public bool Value; }", "POINT")]
    [InlineData("class POINT { }", "-")]
    [InlineData("[StructLayout(LayoutKind.Auto)] struct POINT { }", "-")]
    [InlineData("[StructLayout(LayoutKind.Sequential)] struct POINT<T> { }", "-")]
    [InlineData("[NativeMarshalling(typeof(Other))] struct POINT { }", "-")]
    [InlineData("interface POINT { }", "-")]
    [InlineData("readonly record struct POINT(int X, int Y);", "POINT")]
    [InlineData("record struct Point(int X, int Y);", null)]
    [InlineData("record POINT(int X, int Y);", "-")]
    // The name of an interface or a function says nothing about a struct.
    [InlineData(Layout + "IWidget { }", null)]
    [InlineData(Layout + "WNDPROC { }", null)]
    [InlineData(Layout + "Hwnd { }", "HWND")]
    // Windows has many structs for two kinds of text, and sometimes the one for ANSI text has no letter.
    [InlineData(Layout + "Record { }", "RECORDW")]
    [InlineData(Layout + "RecordA { }", "RECORDA")]
    [InlineData("[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)] struct Record { }", "RECORDA")]
    [InlineData("[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Record { }", "RECORDW")]
    [InlineData(Layout + "Entry { }", "?ENTRY, ENTRYW")]
    [InlineData(Layout + "Entry { }", "ENTRYW", "ENTRYW has another size")]
    [InlineData("[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)] struct Entry { }", "ENTRY")]
    [InlineData("[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)] struct Entry { }", "ENTRYW")]
    [InlineData("struct ENTRYW { }", "ENTRYW")]
    // These two differ only in their letters. A copied name is not the one in the style of C#.
    [InlineData(Layout + "AREA { }", "AREA")]
    [InlineData("struct AREA { }", "AREA")]
    [InlineData(Layout + "Area { }", "?AREA, Plus.Area")]
    [InlineData(Layout + "Area { }", "AREA", "AREA begins with something else")]
    // A single word in the style of C# can mean anything, unless the criterion names it. And an ID has no fields to compare.
    [InlineData(Layout + "REGION { }", "!Plus.Region has the name, but a single word can also mean something else. Add an entry if it is meant.")]
    [InlineData(Layout + "Region { }", "Plus.Region", "Region differs")]
    [InlineData(Layout + "Cluster { }", null)]
    // A name that is only similar counts as much as another type in the criterion, and less if it is a single word.
    [InlineData(Layout + "Token { }", "TOKEN")]
    [InlineData(Layout + "Token { }", "?POINT, TOKEN", "POINT differs")]
    [InlineData(Layout + "Token { }", "TOKEN", "TOKEN has no POINT")]
    [InlineData(Layout + "TOKEN { }", "TOKEN", "POINT differs")]
    [InlineData(Layout + "Region { }", "POINT", "POINT differs")]
    [InlineData(Function + "EnumProc(int a);", "?WNDPROC, ENUMPROC", "WNDPROC differs")]
    // In another struct, such a word is for a part of that one.
    [InlineData("struct Outer { " + Layout + "Token { } }", "!TOKEN has the name, but a single word can also mean something else. Add an entry if it is meant.")]
    [InlineData("struct Outer { " + Layout + "Token { } }", "TOKEN", "TOKEN differs")]
    [InlineData("struct Outer { " + Layout + "TOKEN { } }", "TOKEN")]
    [InlineData("static class Native { " + Layout + "Token { } }", "TOKEN")]
    [InlineData("struct REGION { }", null)]
    // The criterion next to the declaration can name the struct. BOOL and HWND are in there only for a field.
    [InlineData(Layout + "Position { }", "POINT", "the header has another order in POINT, or x is no BOOL")]
    [InlineData(Layout + "Position { }", "?POINT, TOKEN", "POINT or TOKEN differs")]
    [InlineData(Layout + "Position { }", null, "the field is no HWND")]
    [InlineData(Layout + "Position { }", null, "a point differs")]
    [InlineData(Layout + "Position { }", null, "Area differs")]
    [InlineData("struct Position { }", null, "POINT differs")]
    // Functions that Windows calls.
    [InlineData(Function + "WNDPROC(int a);", "WNDPROC")]
    [InlineData(Function + "WndProc(int a);", "WNDPROC")]
    [InlineData("delegate int WNDPROC(int a);", "WNDPROC")]
    [InlineData("delegate int WndProc(int a);", null)]
    [InlineData("delegate int WNDPROC<T>(T a);", "-")]
    [InlineData(Function + "POINT(int a);", null)]
    [InlineData(Function + "WndProcDelegate(int a);", "WNDPROC")]
    [InlineData(Function + "Procedure(int a);", "WNDPROC", "WNDPROC has other parameters")]
    [InlineData(Function + "Procedure(int a);", "?CPROC, WNDPROC", "WNDPROC or CPROC has other parameters")]
    [InlineData(Function + "ThingProc(string a);", "THINGPROCW")]
    [InlineData("[UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Ansi)] delegate int ThingProc(string a);", "THINGPROCA")]
    // EnumThingsProc is what EnumThings calls. EnumPlaces takes two functions, so the name does not say which one it is.
    [InlineData(Function + "EnumThingsProc(string a);", "THINGPROCW")]
    [InlineData(Function + "EnumThingsACallback(string a);", "THINGPROCA")]
    [InlineData("delegate int EnumThingsProc(string a);", "THINGPROCW")]
    [InlineData("[UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Ansi)] delegate int EnumThingsProc(string a);", "THINGPROCA")]
    [InlineData(Function + "EnumPlacesProc(string a);", "?THINGPROCW, WNDPROC")]
    // These functions have such a name themselves.
    [InlineData(Function + "SetThingHandler(IntPtr handler);", "Apis.SetThingHandler")]
    [InlineData(Function + "DefThingProc(IntPtr window);", "Apis.DefThingProcW")]
    [InlineData(Function + "EnumPlacesProc(string a);", "Apis.EnumPlaces", "BOOL EnumPlaces(THINGPROC, WNDPROC) has another convention")]
    // Methods of an object, which they get first.
    [InlineData(Function + "GetCountProc(IntPtr self);", "IWidget.GetCount")]
    [InlineData(Function + "GetCount(nint self);", "IWidget.GetCount")]
    [InlineData("[UnmanagedFunctionPointer(CallingConvention.Winapi)] unsafe delegate int GetCountMethod(void* self);", "IWidget.GetCount")]
    [InlineData(Function + "GetCountProc(int a);", null)]
    [InlineData(Function + "GetCountProc();", null)]
    [InlineData(Function + "GetCountProc(int a);", null, "IWidget::GetCount differs")]
    [InlineData("delegate int GetCountProc(IntPtr self);", null)]
    // Without the criterion, those with the same number of parameters come first. A struct that the method returns is one more.
    [InlineData(Function + "DrawProc(IntPtr self);", "?IShape.Draw, IWidget.Draw")]
    [InlineData(Function + "DrawProc(IntPtr self, IntPtr place, uint color);", "?IWidget.Draw, IShape.Draw")]
    [InlineData(Function + "DrawProc(IntPtr self, int a);", "?IShape.Draw, IWidget.Draw")]
    [InlineData(Function + "DrawProc(IntPtr self, int a);", "IShape.Draw", "IShape has Draw in another slot")]
    [InlineData(Function + "GetSizeProc(IntPtr self, IntPtr size);", "IWidget.GetSize")]
    [InlineData(Function + "GetCountProc(IntPtr self, int a);", "!IWidget.GetCount has the name, but another number of parameters. Add an entry if it is meant.")]
    // Nothing in COM has the convention of C or is a callback, unless the criterion says that it is meant.
    [InlineData(Function + "GetCountCallback(IntPtr self);", null)]
    [InlineData(Function + "GetCountCallback(IntPtr self);", "IWidget.GetCount", "IWidget::GetCount differs")]
    [InlineData("[UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int GetCountProc(IntPtr self);", null)]
    [InlineData("[UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int GetCountProc(IntPtr self);", "IWidget.GetCount", "IWidget::GetCount differs")]
    // The criterion can name an interface that gets the method from its base.
    [InlineData(Function + "ClearProc(IntPtr self);", "IWidget2.Clear", "IWidget2::Clear differs")]
    [InlineData(Function + "GetCountProc(IntPtr self);", "IWidget2.GetCount", "IWidget2::GetCount differs")]
    [InlineData(Function + "CreateProc(IntPtr self);", "IShape.Open", "IShape has no HRESULT Open(void **sink)")]
    [InlineData(Function + "CreateProc(IntPtr self);", null, "IShape has no Open")]
    // Functions that the code looks up. With Proc at the end, this is clear if they do not take another one.
    [InlineData(Function + "FlushProc(IntPtr window, int reason);", "?Apis.Flush, IShape.Flush")]
    [InlineData(Function + "FlushProc(IntPtr self);", "?IShape.Flush, Apis.Flush")]
    [InlineData(Function + "CountDelegate(int a, int b);", "!Apis.Count has the name, but another number of parameters. Add an entry if it is meant.")]
    [InlineData(Function + "CountDelegate(int a);", "Apis.Count")]
    [InlineData(Function + "Count(int a);", "Apis.Count")]
    [InlineData(Function + "CountFn(int a);", "Apis.Count")]
    [InlineData("delegate int Count(int a);", null)]
    [InlineData(Function + "CountProc(int a);", "Apis.Count")]
    [InlineData(Function + "CountCallback(int a);", null)]
    [InlineData(Function + "CountHandler(int a);", null)]
    [InlineData(Function + "CountCallback(int a);", "Apis.Count", "int Count(int a) differs")]
    [InlineData(Function + "CountProc(int a);", "Apis.Count", "int Count(int a) differs")]
    [InlineData(Function + "OpenDelegate(IntPtr window);", "?Apis.Open, IShape.Open")]
    [InlineData(Function + "OpenDelegate(IntPtr window);", "Apis.Open", "BOOL Open(HWND, POINT*) differs")]
    [InlineData(Function + "OpenDelegate(IntPtr window);", "IShape.Open", "IShape::Open differs")]
    [InlineData(Function + "OpenDelegate(IntPtr window);", "IShape.Open", "IShape has HRESULT Open(void **sink)")]
    [InlineData(Function + "OpenDelegate(HWND window, IntPtr place);", "Apis.Open")]
    public void A_draft_finds_what_a_type_stands_for(string declaration, string? place, string? criterion = null)
    {
        byte[] metadata = Win32ComInterfaceTests.MetadataWith(Native);
        using var component = new TemporaryComponent();
        component.WriteBytes("Windows.Win32.winmd", metadata);
        // The last declaration is the one that the test is about. It can be inside of another one.
        MemberDeclarationSyntax declared = CSharpSyntaxTree.ParseText(declaration).GetRoot().DescendantNodes().OfType<MemberDeclarationSyntax>().Last(node => node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax);
        string? kind = Win32PInvoke.KindOfType(declared);
        Assert.Equal(place == "-", kind is null);
        if (kind is null)
            return;

        using var verifier = new Win32PInvoke(component.Root);
        var source = new Win32PInvoke.Snapshot("Windows.Win32.winmd", "test", DeterministicVerification.Fingerprint(metadata));
        Win32PInvoke.NamedPlace found = declared is DelegateDeclarationSyntax function ? verifier.FindDelegate(source, function, criterion, kind == "plain")
            : verifier.FindStruct(source, (TypeDeclarationSyntax)declared, criterion, kind == "plain");
        Assert.Equal(place, found.Choices.Count != 0 ? "?" + string.Join(", ", found.Choices.Select(Short)) : found.Unfit is { } unfit ? "!" + Short(unfit) : found.Reference is not { } reference ? null
            : Short(reference.MetadataType + ((reference.Member ?? reference.EntryPoint) is { } member ? "." + member : "")));
        // A method and an export have different places in an entry.
        if (found.Reference is { } entry)
            Assert.Equal((place!.StartsWith('I') ? place.Split('.')[1] : null, place.StartsWith("Apis.", StringComparison.Ordinal) ? place.Split('.')[1] : null), (entry.Member, entry.EntryPoint));

        static string Short(string name) => name.Replace(Structs, "").Replace(Own, "");
    }

    private const string Interop = "using System;\nusing System.Runtime.InteropServices;\nnamespace Probe;\n    " + Pending + "\n";

    [Fact(Timeout = 600000)]
    public void A_wrong_struct_fails_the_check()
    {
        using var project = new TemporaryComponent();
        JsonNode result = Single(Verify(project, Interop + "[StructLayout(LayoutKind.Sequential)]\npublic struct Point\n{\n    public int Y;\n    public int X;\n}\n", Entry(project, "Point", "win32-struct", Structs + "POINT"), tier: 2));
        Assert.Equal(("failed", true), (result["result"]!.GetValue<string>(), result["humanReviewRequired"]!.GetValue<bool>()));
        Assert.Equal("Constants.cs", result["win32"]!["layoutInputs"]!["sources"]![0]!["file"]!.GetValue<string>());
        var run = project.Run("check", "--root", project.Root);
        Assert.Equal(1, run.Exit);
        Assert.Contains("  Constants.cs: Probe.Point [win32-struct] failed (contradicts its reference)", run.Output);
        Assert.Contains("    layout[0].name: failed (expected x, found Y). Windows has Y at byte 4.", run.Output);
        Assert.Contains("J12 Probe.Point contradicts its approved reference (Test specification 1, x): layout[0].name is Y, and the reference says x " +
            "(Windows has Y at byte 4); layout[4].name is X, and the reference says y (Windows has X at byte 0). Correct the declaration", run.Output);
    }

    [Fact(Timeout = 600000)]
    public void The_report_says_where_a_layout_differs()
    {
        using var project = new TemporaryComponent();
        Verify(project, Interop + "[StructLayout(LayoutKind.Sequential)]\npublic struct Point\n{\n    public int X;\n    public short Y;\n}\n", Entry(project, "Point", "win32-struct", Structs + "POINT"), tier: 2);
        Assert.Contains("    layout: failed (expected sequential(pack=8, size=0, bytes=8, align=4)[0:int, 4:int], found sequential(pack=8, size=0, bytes=8, align=4)[0:int, 4:short]). " +
            "At byte 4, Windows has a number of 4 bytes, and the code has a number of 2 bytes.", project.Run("check", "--root", project.Root).Output);
    }

    [Theory(Timeout = 600000)]
    [InlineData("public delegate int Draw(IntPtr self, uint color);", "IWidget", "member", "Draw", "failed", "    slot[3].Draw.parameterCount: failed (expected 3, found 2)")]
    [InlineData("public delegate int Count(int a);", "Apis", "entryPoint", "Count", "failed", "    callingConvention: failed (expected Cdecl, found StdCall)")]
    [InlineData("[UnmanagedFunctionPointer(CallingConvention.Cdecl)]\npublic delegate int Count(int a);", "Apis", "entryPoint", "Count", "passed", "[win32-delegate] passed (human review path)")]
    public void A_delegate_is_checked_like_any_other_entry(string declaration, string type, string property, string member, string result, string line)
    {
        using var project = new TemporaryComponent();
        Verify(project, Interop + declaration + "\n", Entry(project, member, "win32-delegate", Own + type, (property, member)), tier: 2);
        string output = project.Run("check", "--root", project.Root).Output;
        Assert.Contains($"Probe.{member} [win32-delegate] {result}", output);
        Assert.Contains(line, output);
    }

    // Whoever writes a property that is not compared must not believe that it is.
    [Theory(Timeout = 600000)]
    [InlineData("win32-struct", "member", "x")]
    [InlineData("win32-struct", "entryPoint", "x")]
    [InlineData("win32-delegate", "documentation", null)]
    [InlineData("win32-delegate", "entryPoint", "Count")]
    public void An_entry_cannot_state_what_is_not_compared(string scope, string property, string? value)
    {
        using var project = new TemporaryComponent();
        JsonNode entry = System.Text.Json.JsonSerializer.SerializeToNode(Entry(project, "Point", scope, Structs + "POINT", ("member", "Draw")))!;
        if (scope == "win32-struct")
            entry["win32"]!.AsObject().Remove("member");
        entry["win32"]![property] = value ?? (JsonNode)new JsonObject { ["file"] = "docs.md" };
        Verify(project, Interop + "public struct Point { }\n", entry, tier: 2);
        Assert.Contains("Entry 1 of reference.json is incomplete or has an unknown scope.", project.Run("check", "--root", project.Root).Output);
    }

    // Only the kind of declaration that the entry is for can have a result.
    [Theory(Timeout = 600000)]
    [InlineData("public delegate int Point(int a);", "win32-struct", "    The file has no struct with this name in the selected build.")]
    [InlineData("public interface Point { }", "win32-struct", "    The file has no struct with this name in the selected build.")]
    [InlineData("public struct Point { }", "win32-delegate", "    The file has no delegate with this name in the selected build.")]
    public void An_entry_for_something_else_says_what_is_missing(string declaration, string scope, string line)
    {
        using var project = new TemporaryComponent();
        Verify(project, Interop + declaration + "\n", Entry(project, "Point", scope, Structs + "POINT"), tier: 2);
        Assert.Contains(line, project.Run("check", "--root", project.Root).Output);
    }

    // What the selected build has decides, also for a type that a field has.
    [Theory(Timeout = 600000)]
    [InlineData("#if DEBUG\nusing Part = System.Int16;\n#else\nusing Part = System.Int32;\n#endif\n", "", null, "incomplete")]
    [InlineData("#if DEBUG\nusing Part = System.Int16;\n#else\nusing Part = System.Int32;\n#endif\n", "", "Debug", "failed")]
    [InlineData("#if DEBUG\nusing Part = System.Int16;\n#else\nusing Part = System.Int32;\n#endif\n", "", "Release", "passed")]
    [InlineData("", "#if DEBUG\npublic enum Part : short { }\n#else\npublic enum Part { }\n#endif\n", null, "incomplete")]
    [InlineData("", "#if DEBUG\npublic enum Part : short { }\n#else\npublic enum Part { }\n#endif\n", "Release", "passed")]
    [InlineData("", "public enum Part { }\npublic static class Other\n{\n#if DEBUG\n    public static int Value => 1;\n#endif\n}\n", null, "passed")]
    public void A_struct_can_depend_on_the_build(string usings, string types, string? configuration, string result)
    {
        using var project = new TemporaryComponent();
        project.Write("Types.cs", "namespace Probe;\n" + types);
        Verify(project, usings + Interop + "[StructLayout(LayoutKind.Sequential)]\npublic struct Point\n{\n    public Part X;\n    public Part Y;\n}\n", Entry(project, "Point", "win32-struct", Structs + "POINT"), tier: 2);
        string output = project.Run(["check", "--root", project.Root, .. configuration is null ? [] : new[] { "--configuration", configuration }]).Output;
        Assert.Contains($"Probe.Point [win32-struct] {result}", output);
        Assert.Equal(result == "incomplete", output.Contains("    The code depends on the configuration. Select one with --configuration."));
    }

    // Windows has some structs once for each processor, and a pointer is not always as long.
    [Theory(Timeout = 600000)]
    [InlineData("Handle", "HWND", "public long Value;", null, "incomplete")]
    [InlineData("Handle", "HWND", "public long Value;", "x64", "incomplete")]
    [InlineData("Handle", "HWND", "public long Value;", "x86", "failed")]
    [InlineData("Handle", "HWND", "public nint Value;", null, "passed")]
    [InlineData("Security", "SECURITY", "public uint Length; public nint Descriptor; public int Inherit;", null, "passed")]
    [InlineData("Security", "SECURITY", "public uint Length; public int Descriptor; public int Inherit;", null, "failed")]
    [InlineData("Security", "SECURITY", "public uint Length; public int Descriptor; public int Inherit;", "x86", "incomplete")]
    public void A_struct_can_depend_on_the_processor(string name, string native, string fields, string? platform, string result)
    {
        using var project = new TemporaryComponent();
        Verify(project, Interop + $"[StructLayout(LayoutKind.Sequential)]\npublic struct {name} {{ {fields} }}\n", Entry(project, name, "win32-struct", Structs + native), tier: 2);
        string output = project.Run(["check", "--root", project.Root, .. platform is null ? [] : new[] { "--platform", platform }]).Output;
        Assert.Contains($"Probe.{name} [win32-struct] {result}", output);
    }

    [Fact(Timeout = 600000)]
    public void Structs_and_delegates_without_a_reference_are_listed()
    {
        using var project = new TemporaryComponent();
        string source = Interop + string.Join($"\n    {Pending}\n", "[StructLayout(LayoutKind.Sequential)]\npublic struct Point { public int X; public int Y; }",
            "[StructLayout(LayoutKind.Sequential)]\npublic struct Other { public int X; }", "[StructLayout(LayoutKind.Auto)]\npublic struct Ordered { public int X; }", "public struct POINT { public int X; }",
            "[UnmanagedFunctionPointer(CallingConvention.Winapi)]\npublic delegate int Called(int a);", "public delegate int Usual(int a);", "");
        JsonObject check = Verify(project, source[..^(Pending.Length + 6)] + "\n", Entry(project, "Point", "win32-struct", Structs + "POINT"), tier: 2);
        // Nothing says that the last two are for Windows. A name in capitals is enough for a draft, but not for a complaint.
        Assert.Equal(["Probe.Other struct", "Probe.Called delegate"], check["deterministicVerification"]!["withoutReference"]!.AsArray().Select(item => $"{item!["subject"]} {item["kind"]}"));
        Assert.Contains("  Without a reference: 0 imports, 1 struct, 1 delegate and 0 constants", project.Run("check", "--root", project.Root).Output);
    }

    [Fact(Timeout = 600000)]
    public void The_review_wizard_shows_the_result_for_a_struct()
    {
        using var project = new TemporaryComponent();
        Verify(project, Interop + "[StructLayout(LayoutKind.Sequential)]\npublic struct Point\n{\n    public int Y;\n    public int X;\n}\n", Entry(project, "Point", "win32-struct", Structs + "POINT"), tier: 2);
        Assert.Equal(0, Wizard(project, "--prepare").Exit);
        string question = Wizard(project, "--review", "d\nPilotReviewer\n\n").Output.Split("Reference check: ")[1];
        Assert.StartsWith("failed (Test specification 1, x)", question);
        Assert.Contains("  Matches: layout", question);
        Assert.Contains("  layout[0].name: failed (expected x, found Y). Windows has Y at byte 4.", question);
    }

    // The command reads the criterion next to the declaration, and its results are those of the check.
    [Fact(Timeout = 600000)]
    public void A_draft_has_entries_for_structs_and_delegates()
    {
        using var project = new TemporaryComponent();
        string Block(string criterion) => Pending.Replace("Security=Low", "Security=High").Replace("\n", $"\n    // Hairs-Falsified-If: {criterion}\n") + "\n";
        Verify(project, "using System;\nusing System.Runtime.InteropServices;\nnamespace Probe;\n    " + Block("Windows has the fields of POINT in another order.") +
            "[StructLayout(LayoutKind.Sequential)]\npublic struct Position\n{\n    public int Y;\n    public int X;\n}\n    " + Block("IShape has Draw with a parameter.") +
            "[UnmanagedFunctionPointer(CallingConvention.Winapi)]\npublic delegate int DrawProc(IntPtr self);\n    " + Block("int Count(int) has another convention.") +
            "[UnmanagedFunctionPointer(CallingConvention.Cdecl)]\npublic delegate int CountProc(int a);\n    " + Block("Windows has other fields.") +
            "[StructLayout(LayoutKind.Sequential)]\npublic struct Entry\n{\n    public uint Size;\n}\n    " + Block("Windows has other fields.") +
            "[StructLayout(LayoutKind.Sequential)]\npublic struct Nowhere\n{\n    public uint Size;\n}\n    " + Pending + "\npublic struct Inner\n{\n    public uint Size;\n}\n",
            Entry(project, "Missing", "win32-struct", Structs + "POINT"), tier: 2);
        var draft = project.Run("draft-catalog", "--root", project.Root, "--catalog", "windows.json", "--metadata", "Windows.Win32.winmd", "--metadata-version", "1");
        Assert.Equal(0, draft.Exit);
        Assert.Equal(["Probe.CountProc win32-delegate Windows.Win32.Com.Apis.Count {\"metadataType\":\"Windows.Win32.Com.Apis\",\"entryPoint\":\"Count\"}",
            "Probe.DrawProc win32-delegate Windows.Win32.Com.IShape.Draw {\"metadataType\":\"Windows.Win32.Com.IShape\",\"member\":\"Draw\"}",
            "Probe.Position win32-struct Windows.Win32.Foundation.POINT {\"metadataType\":\"Windows.Win32.Foundation.POINT\"}"],
            JsonNode.Parse(project.Read("windows.json"))!["entries"]!.AsArray().Select(entry => $"{entry!["subject"]} {entry["scope"]} {entry["locator"]} {entry["win32"]!.ToJsonString()}").Order(StringComparer.Ordinal));
        Assert.Contains("Results of the new entries: 2 passed, 1 failed, 0 incomplete, 0 ambiguous", draft.Output);
        Assert.Matches(@"No entry, because Windows has the name for different things\.[^\n]*\n  Constants\.cs\([0-9]+\): Probe\.Entry\r?\n    Windows\.Win32\.Com\.ENTRY, Windows\.Win32\.Com\.ENTRYW\r?\n", draft.Output);
        Assert.Matches(@"No entry, because Windows does not have the name:\r?\n  Constants\.cs\([0-9]+\): Probe\.Nowhere\r?\n", draft.Output);
        Assert.DoesNotContain("Probe.Inner", draft.Output);
    }

    // The same check on the real metadata, with the error that a trial run found in Broiler.Native.
    [Theory(Timeout = 600000)]
    [InlineData("UI.Input.RAWMOUSE", "struct Mine { public ushort Flags; public uint Buttons; public uint RawButtons; public int LastX; public int LastY; public uint ExtraInformation; }", "passed")]
    [InlineData("UI.Input.RAWMOUSE", "struct Mine { public ushort Flags; public ushort ButtonFlags; public ushort ButtonData; public ushort Reserved; public uint RawButtons; public int LastX; public int LastY; public uint ExtraInformation; }", "failed",
        "layout[2].name", "Windows has ButtonFlags at byte 4.")]
    [InlineData("UI.WindowsAndMessaging.WNDCLASSEXW", "unsafe struct Mine { public uint Size; public uint Style; public IntPtr Procedure; public int ClassExtra; public int WindowExtra; public IntPtr Instance; public IntPtr Icon; public IntPtr Cursor; public IntPtr Background; public char* MenuName; public char* ClassName; public IntPtr SmallIcon; }", "passed")]
    [InlineData("UI.WindowsAndMessaging.WNDENUMPROC", "delegate bool Mine(IntPtr window, IntPtr value);", "passed")]
    [InlineData("UI.WindowsAndMessaging.WNDENUMPROC", "delegate bool Mine(IntPtr window, int value);", "failed", "signature.parameter[1]", "Windows has 8 bytes here, and the code has 4 bytes.")]
    [InlineData("Graphics.Direct2D.ID2D1RenderTarget", "delegate void Mine(IntPtr self, in Matrix transform); public struct Matrix { public float A; public float B; public float C; public float D; public float E; public float F; }", "passed", null, null, "SetTransform")]
    [InlineData("Graphics.Direct2D.ID2D1RenderTarget", "delegate int Mine(IntPtr self, in Matrix transform); public struct Matrix { public float A; public float B; public float C; public float D; public float E; public float F; }", "failed",
        "slot[30].SetTransform.return", "Windows returns nothing here, so the code gets a value without a meaning.", "SetTransform")]
    public void The_pinned_metadata_confirms_or_refutes_a_type(string type, string declaration, string result, string? property = null, string? reason = null, string? member = null)
    {
        string? snapshots = Environment.GetEnvironmentVariable("HAIRS_CLOSEHANDLE_REFERENCE_ROOT");
        Assert.SkipWhen(string.IsNullOrEmpty(snapshots), "Set HAIRS_CLOSEHANDLE_REFERENCE_ROOT to the pinned WinMD and documentation directory.");
        AssertProperty(Check(declaration, "Windows.Win32." + type, member, platform: "x64", metadata: File.ReadAllBytes(Path.Combine(snapshots!, "Windows.Win32.winmd"))), property, null, null, reason, result);
    }

    private static object Entry(TemporaryComponent project, string subject, string scope, string type, (string Name, string Value)? more = null)
    {
        byte[] metadata = Win32ComInterfaceTests.MetadataWith(Native);
        project.WriteBytes("Windows.Win32.winmd", metadata);
        var win32 = new JsonObject
        {
            ["metadata"] = new JsonObject { ["file"] = "Windows.Win32.winmd", ["version"] = "test", ["fingerprint"] = DeterministicVerification.Fingerprint(metadata) },
            ["metadataType"] = type,
        };
        if (more is var (name, value))
            win32[name] = value;
        return new JsonObject { ["file"] = "Constants.cs", ["assembly"] = "Probe", ["subject"] = "Probe." + subject, ["scope"] = scope, ["locator"] = "x", ["win32"] = win32 };
    }

    private static void AssertProperty(Win32PInvoke.Evidence evidence, string? name, string? expected, string? actual, string? reason, string result)
    {
        Assert.True(result == evidence.Result, string.Join(Environment.NewLine, evidence.Properties.Select(found => found.ToString()).Prepend(evidence.Problem ?? "")));
        if (name is null)
        {
            Assert.All(evidence.Properties, found => Assert.Equal((found.Name, "passed"), (found.Name, found.Result)));
            return;
        }

        Win32PInvoke.Property property = Assert.Single(evidence.Properties, property => property.Name == name);
        Assert.Equal((result, expected ?? (name.EndsWith(".name", StringComparison.Ordinal) && actual is not null ? null : property.Expected), actual ?? property.Actual, reason), (property.Result, property.Expected, property.Actual, property.Reason));
    }

    /// <param name="declaration">The type Mine, and others that it needs.</param>
    /// <param name="type">What the entry names in the metadata.</param>
    private static Win32PInvoke.Evidence Check(string declaration, string? type, string? member = null, string? export = null, string? platform = null, string assembly = "", byte[]? metadata = null)
    {
        metadata ??= Win32ComInterfaceTests.MetadataWith(Native);
        using var component = new TemporaryComponent();
        component.WriteBytes("Windows.Win32.winmd", metadata);
        string source = Win32ComInterfaceTests.Usings + "using System.Runtime.CompilerServices;\nusing Microsoft.Win32.SafeHandles;\n" + assembly + "\nnamespace Probe;\n" +
            System.Text.RegularExpressions.Regex.Replace(declaration, @"^((?:\[[^\]]*\] )?)", "$1public ") + "\n" + Types;
        var project = new Win32PInvoke.LayoutProject("Probe.csproj", [("Mine.cs", source, true)]) { ResolveReferences = () => new(null, [], true, new("Release", platform, "net10.0")) };
        var reference = new Win32PInvoke.Reference(new("Windows.Win32.winmd", "test", DeterministicVerification.Fingerprint(metadata)), type, export, null, member);
        using var verifier = new Win32PInvoke(component.Root);
        MemberDeclarationSyntax found = project.TreeFor("Mine.cs")!.GetRoot().DescendantNodes().OfType<MemberDeclarationSyntax>()
            .First(node => node is TypeDeclarationSyntax { Identifier.ValueText: "Mine" } or DelegateDeclarationSyntax { Identifier.ValueText: "Mine" });
        return found is DelegateDeclarationSyntax function ? verifier.CheckDelegate(function, reference, project, "missing") : verifier.CheckStruct((TypeDeclarationSyntax)found, reference, project, "missing");
    }
}
