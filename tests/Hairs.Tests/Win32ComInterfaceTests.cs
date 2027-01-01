// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Runtime.InteropServices.Marshalling;
using System.Text.Json.Nodes;
using Hairs.Cli.Assurance;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Hairs.Tests.DeterministicVerificationTests;

namespace Hairs.Tests;

/// <summary>COM interfaces compared with the Windows metadata, as the scope win32-com-interface does.</summary>
public sealed class Win32ComInterfaceTests
{
    private const string Widget = "00000001-0002-0003-0405-060708090a0b";
    private const string Generated = "GeneratedComInterface";
    private const string Old = "ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown)";

    // What every sample of the metadata has. PLACE is for the interface that a test is about.
    private const string Sdk = """
        using Windows.Win32.Foundation;
        using Windows.Win32.Foundation.Metadata;
        using Guid = System.Guid;
        using InAttribute = System.Runtime.InteropServices.InAttribute;
        using OutAttribute = System.Runtime.InteropServices.OutAttribute;
        using DllImportAttribute = System.Runtime.InteropServices.DllImportAttribute;
        using CallingConvention = System.Runtime.InteropServices.CallingConvention;
        namespace Windows.Win32.Foundation.Metadata
        {
            public sealed class GuidAttribute : System.Attribute { public GuidAttribute(uint a, ushort b, ushort c, byte d, byte e, byte f, byte g, byte h, byte i, byte j, byte k) { } }
            public sealed class NativeTypedefAttribute : System.Attribute { }
            public sealed class ConstAttribute : System.Attribute { }
            public sealed class CanReturnMultipleSuccessValuesAttribute : System.Attribute { }
            public sealed class NativeArrayInfoAttribute : System.Attribute { public string CountFieldName; public int CountConst; public short CountParamIndex; }
            public sealed class MemorySizeAttribute : System.Attribute { public short BytesParamIndex; }
            public sealed class RAIIFreeAttribute : System.Attribute { public RAIIFreeAttribute(string release) { } }
            public sealed class DocumentationAttribute : System.Attribute { public DocumentationAttribute(string link) { } }
            public sealed class FlexibleArrayAttribute : System.Attribute { }
            public enum Architecture { X86 = 1, X64 = 2, Arm64 = 4 }
            public sealed class SupportedArchitectureAttribute : System.Attribute { public SupportedArchitectureAttribute(Architecture architecture) { } }
        }
        namespace Windows.Win32.Foundation
        {
            [NativeTypedef] public struct HRESULT { public int Value; }
            [NativeTypedef] public struct BOOL { public int Value; }
            [NativeTypedef] public struct VARIANT_BOOL { public short Value; }
            [NativeTypedef] public struct BOOLEAN { public byte Value; }
            [NativeTypedef] public unsafe struct HWND { public void* Value; }
            [NativeTypedef] public unsafe struct BSTR { public char* Value; }
            [NativeTypedef] public unsafe struct PWSTR { public char* Value; }
            [NativeTypedef] public unsafe struct PSTR { public byte* Value; }
            public struct POINT { public int x; public int y; }
            public struct TOKEN { public long value; }
            public struct FILETIME { public uint low; public uint high; }
            public struct SCALE { public float value; }
            public unsafe struct HOLDER { public void* value; }
            public unsafe struct PROPVARIANT { public ushort vt; public fixed ushort reserved[3]; public void* value; }
            public struct TWO { public long first; public int second; public int third; }
            public unsafe struct LINK { public void* next; public int value; }
            public struct TAGGED { public ushort type; public ushort first; public ushort second; public ushort third; public long content; }
            public struct WIDE { public uint kind; public uint reserved; public WIDEUNION content; }
            public unsafe struct POINTERS { public void* first; public void* second; }
            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)] public struct WIDEUNION { [System.Runtime.InteropServices.FieldOffset(0)] public long number; [System.Runtime.InteropServices.FieldOffset(0)] public POINTERS pointers; }
            public unsafe struct MIXED { public byte kind; public UNION content; public uint tail; }
            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)] public unsafe struct UNION { [System.Runtime.InteropServices.FieldOffset(0)] public long number; [System.Runtime.InteropServices.FieldOffset(0)] public int part; }
            public struct PROPERTYKEY { public Guid fmtid; public uint pid; }
            public unsafe struct VARIANT { public ushort vt; public short reserved; public int more; public void* value; public void* record; }
            public unsafe struct SAFEARRAY { public ushort dimensions; public void* data; }
            public struct LIST { public int count; public KIND kind; public char letter; public BOOLEAN flag; public Windows.Win32.Com.IUnknown owner; public WNDPROC callback; }
            public enum KIND { KIND_A }
            [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Winapi)] public delegate int WNDPROC(int message);
            [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Winapi)] public unsafe delegate BOOL ENUMPROC(HWND window, PWSTR text, POINT* place);
            [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)] public delegate void CPROC(int message);
            [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Winapi)] public delegate int FARPROC();
            [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Winapi)] public delegate void GETPROC(WNDPROC other);
            [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Winapi)] public unsafe delegate int DATAPROC([NativeArrayInfo(CountParamIndex = 1)] byte* data, uint size, uint other);
            [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Winapi)] public delegate HANDLE OPENPROC(HANDLE file, int access);
            [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Winapi)] public unsafe delegate int HELDPROC(HELD* held);
            [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Winapi)] public unsafe delegate void FILLPROC([System.Runtime.InteropServices.In] POINT* place, [System.Runtime.InteropServices.Out] uint* value, [System.Runtime.InteropServices.In, System.Runtime.InteropServices.Out] uint* state);
            [NativeTypedef] public unsafe struct HANDLE { public void* Value; }
            [NativeTypedef] public struct CHAR { public byte Value; }
            public struct HELD { public HANDLE handle; }
            public unsafe struct BLOB { public uint size; public byte* data; }
            public unsafe struct CLASS { public uint style; public WNDPROC procedure; public PWSTR name; }
            public unsafe struct NODE { public NODE* next; public POINT* place; public IDENTITY* id; }
            public struct IDENTITY { public Guid id; }
            public struct TEXTS { public PWSTR first; public PSTR second; }
            public unsafe struct RECORDA { public RECORDA* next; public PSTR name; }
            public unsafe struct RECORDW { public RECORDW* next; public PWSTR name; }
            public unsafe struct RECORDS { public RECORDA* first; }
            public unsafe struct DECIMAL { public ushort reserved; public byte scale; public byte sign; public uint high; public ulong low; }
            public struct OWNER { public Windows.Win32.Com.IOther other; }
            public struct CELL { public LETTER letter; public ushort attributes; }
            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)] public struct LETTER { [System.Runtime.InteropServices.FieldOffset(0)] public char wide; [System.Runtime.InteropServices.FieldOffset(0)] public CHAR narrow; }
            public struct INPUT { public uint type; public EVENT content; }
            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)] public struct EVENT { [System.Runtime.InteropServices.FieldOffset(0)] public MOUSE mouse; [System.Runtime.InteropServices.FieldOffset(0)] public KEY key; }
            public struct MOUSE { public int x; public int y; public uint data; public uint flags; public uint time; public nuint extra; }
            public struct KEY { public ushort code; public ushort scan; public uint flags; public uint time; public nuint extra; }
            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)] public struct EITHER { [System.Runtime.InteropServices.FieldOffset(0)] public PWSTR text; [System.Runtime.InteropServices.FieldOffset(0)] public WNDPROC procedure; }
            [NativeTypedef] public struct COLORREF { public uint Value; }
            [NativeTypedef] public struct REGHANDLE { public ulong Value; }
            public unsafe struct SECURITY { public uint nLength; public void* descriptor; public BOOL inherit; }
            public unsafe struct VERSIONED { public uint cbSize; public uint first; public void* second; public uint third; public uint fourth; public long fifth; }
            public struct FLAGS { public BOOL first; public BOOLEAN second; public VARIANT_BOOL third; public PWSTR name; }
            public unsafe struct NAMED { public uint kind; public char*[,] name; }
            public unsafe struct LISTED { public uint count; [FlexibleArray] public int*[,] values; }
            public unsafe struct POINTS { public uint count; [FlexibleArray] public POINT*[,] values; }
            public unsafe struct CORNERS { public POINT*[,,] corners; }
            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Pack = 1)] public struct TIGHT { public byte first; public uint second; }
        }
        namespace Windows.Win32.Com
        {
            [Guid(0, 0, 0, 0xC0, 0, 0, 0, 0, 0, 0, 0x46)]
            public unsafe interface IUnknown { HRESULT QueryInterface(Guid* riid, void** ppv); uint AddRef(); uint Release(); }
            [Guid(0x20400, 0, 0, 0xC0, 0, 0, 0, 0, 0, 0, 0x46)]
            public unsafe interface IDispatch : IUnknown { HRESULT GetTypeInfoCount(uint* a); HRESULT GetTypeInfo(uint a); HRESULT GetIDsOfNames(uint a); HRESULT Invoke(int a); }
            [Guid(5, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)] public interface IOther : IUnknown { HRESULT Nothing(); }
            [Guid(6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)] public interface IDerived : IOther { HRESULT More(); }
            [Guid(7, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)] public interface IStranger : IUnknown { HRESULT Else(); }
            [Guid(12, 0, 0, 0xC0, 0, 0, 0, 0, 0, 0, 0x46)] public interface IStream : IUnknown { }
            public interface INoId : IUnknown { HRESULT Quiet(); }
            [Guid(11, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)] public interface ITwin : IUnknown { }
            [Guid(12, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)] public interface IFirst : IUnknown { }
            [Guid(12, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)] public interface ISecond : IUnknown { }
            namespace Other { [Guid(13, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0)] public interface ITwin : IUnknown { } }
            [Guid(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11)] public unsafe interface PLACE }
        }
        """;

    private const string Types = """
        public enum Kind { A } public enum Small : ushort { A }
        public struct Point { public int X; public int Y; }
        public struct Gap { public byte First; public int Second; }
        public struct Primary(int x, int y) { public int X = x; public int Y = y; }
        public struct Captured(int x, int y) { public int X = x; public int Y() => y; }
        public struct Triple { public int A; public int B; public int C; }
        public struct Halves { public IntPtr Next; public ushort Low; public ushort High; }
        public struct Loose { public bool A; public bool B; }
        public struct Short { public long First; public int Second; }
        public struct Link { public int Next; public int Value; }
        public struct Narrow { public uint Kind; public uint Reserved; public IntPtr First; public IntPtr Second; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct Packed { public uint Kind; public uint Reserved; public IntPtr First; public IntPtr Second; }
        public struct Key { public Guid Id; public uint Number; }
        public struct Handle { public IntPtr Value; }
        public struct Code { public int Value; }
        [StructLayout(LayoutKind.Sequential)] public class Pair { public int X; public int Y; }
        [StructLayout(LayoutKind.Sequential)] public class Derived : Pair { public int Z; public int W; }
        public struct Around { public Pair Both; }
        public class Free { public int X; public int Y; }
        [NativeMarshalling(typeof(Kind))] public struct Special { public int X; public int Y; }
        [NativeMarshalling(typeof(Kind))] public enum Converted { A }
        [GeneratedComInterface, Guid("00000005-0000-0000-0000-000000000000")] public partial interface IOther { void Nothing(); }
        [GeneratedComInterface, Guid("00000005-0000-0000-0000-000000000000")] public partial interface IOwnName { void Nothing(); }
        [GeneratedComInterface, Guid("00000006-0000-0000-0000-000000000000")] public partial interface IDerived { void Nothing(); void More(); }
        [GeneratedComInterface, Guid("00000007-0000-0000-0000-000000000000")] public partial interface IStranger { void Else(); }
        [GeneratedComInterface, Guid("00000099-0000-0000-0000-000000000000")] public partial interface IMine { }
        [GeneratedComInterface, Guid("00000000-0000-0000-c000-000000000046")] public partial interface IUnknown { }
        [ComImport, Guid("00000005-0000-0000-0000-000000000000"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IOtherOld { void Nothing(); }
        public interface IPlain { }
        """;

    private const string KeptText = "Windows marks this text as const, so it can be one that Windows keeps. But .NET releases every string that it gets. An IntPtr leaves it alone.";

    private static readonly ConcurrentDictionary<string, byte[]> Images = new(StringComparer.Ordinal);

    [Theory(Timeout = 600000)]
    // Numbers need the same size. The sign and the name of an enum do not matter.
    [InlineData("HRESULT M([In] uint a)", "[PreserveSig] int M(uint a)", "passed")]
    [InlineData("HRESULT M([In] uint a)", "[PreserveSig] int M(int a)", "passed")]
    [InlineData("HRESULT M([In] uint a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.U4)] uint a)", "passed")]
    [InlineData("HRESULT M([In] uint a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.Error)] int a)", "passed")]
    [InlineData("HRESULT M([In] uint a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.U2)] uint a)", "failed", "parameter[0]", "uint", "uint", ".NET does not accept UnmanagedType.U2 for uint.")]
    [InlineData("HRESULT M([In] uint a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.Currency)] uint a)", "incomplete", "parameter[0]", "uint", "uint", "uint is converted in a way of its own here, so HAIRS cannot tell what Windows gets.")]
    [InlineData("HRESULT M([In] uint a)", "[PreserveSig] int M(ulong a)", "failed", "parameter[0]", "uint", "ulong")]
    [InlineData("HRESULT M([In] uint a)", "[PreserveSig] int M(float a)", "failed", "parameter[0]", "uint", "float")]
    [InlineData("HRESULT M([In] uint a)", "[PreserveSig] int M(IntPtr a)", "failed", "parameter[0]", "uint", "nint")]
    [InlineData("HRESULT M([In] uint a)", "[PreserveSig] int M(ref uint a)", "failed", "parameter[0]", "uint", "uint*")]
    [InlineData("HRESULT M([In] long a)", "[PreserveSig] int M(ref long a)", "failed", "parameter[0]", "long", "long*")]
    [InlineData("HRESULT M([In] long a)", "[PreserveSig] int M(IntPtr a)", "incomplete", "parameter[0]", "long", "nint", "nint has the size of long only in some builds.")]
    [InlineData("HRESULT M([In] nuint a)", "[PreserveSig] int M(ref nuint a)", "incomplete", "parameter[0]", "nuint", "nuint*", "nuint takes up as much as a pointer, but Windows does not say that it leads to nuint*.")]
    [InlineData("HRESULT M([In] KIND a)", "[PreserveSig] int M(Kind a)", "passed")]
    [InlineData("HRESULT M([In] KIND a)", "[PreserveSig] int M(uint a)", "passed")]
    [InlineData("HRESULT M([In] KIND a)", "[PreserveSig] int M(Small a)", "failed", "parameter[0]", "KIND", "Small")]
    [InlineData("HRESULT M([In] uint a, [In] ushort b)", "[PreserveSig] int M(uint a, ushort b)", "passed")]
    [InlineData("HRESULT M([In] uint a, [In] ushort b)", "[PreserveSig] int M(ushort b, uint a)", "failed", "parameter[1]", "ushort", "uint")]
    [InlineData("HRESULT M([In] uint a, [In] uint b)", "[PreserveSig] int M(uint a)", "failed", "parameterCount", "2", "1")]
    // A handle takes up as much as a pointer. Without a platform, that has no single size.
    [InlineData("HRESULT M([In] HWND a)", "[PreserveSig] int M(IntPtr a)", "passed")]
    [InlineData("HRESULT M([In] HWND a)", "[PreserveSig] int M(Handle a)", "passed")]
    [InlineData("HRESULT M([In] HWND a)", "[PreserveSig] int M(Microsoft.Win32.SafeHandles.SafeFileHandle a)", "passed")]
    [InlineData("HRESULT M([In] HWND a)", "[PreserveSig] int M(int a)", "failed", "parameter[0]", "HWND", "int")]
    [InlineData("HRESULT M([In] HWND a)", "[PreserveSig] int M(long a)", "incomplete", "parameter[0]", "HWND", "long", "long has the size of HWND only in some builds.")]
    [InlineData("HRESULT M([In] HWND a)", "[PreserveSig] int M(IOther a)", "incomplete", "parameter[0]", "HWND", "IOther*", "HWND takes up as much as a pointer, but Windows does not say that it leads to IOther*.")]
    // What a pointer leads to counts as well, unless one side does not say it.
    [InlineData("HRESULT M([Out] uint* a)", "[PreserveSig] int M(out uint a)", "passed")]
    [InlineData("HRESULT M([Out] uint* a)", "[PreserveSig] int M(ref int a)", "passed")]
    [InlineData("HRESULT M([Out] uint* a)", "[PreserveSig] int M(uint* a)", "passed")]
    [InlineData("HRESULT M([Out] uint* a)", "[PreserveSig] int M(IntPtr a)", "passed")]
    [InlineData("HRESULT M([Out] uint* a)", "[PreserveSig] int M(void* a)", "passed")]
    [InlineData("HRESULT M([Out] uint* a)", "[PreserveSig] int M(out Kind a)", "passed")]
    [InlineData("HRESULT M([Out] uint* a)", "[PreserveSig] int M(out ulong a)", "failed", "parameter[0]", "uint*", "ulong*")]
    [InlineData("HRESULT M([Out] uint* a)", "[PreserveSig] int M(uint a)", "failed", "parameter[0]", "uint*", "uint")]
    [InlineData("HRESULT M([Out] uint* a)", "[PreserveSig] int M(byte* a)", "incomplete", "parameter[0]", "uint*", "byte*", "One pointer leads to bytes, and those can be anything, also uint.")]
    [InlineData("HRESULT M([Out] byte* a)", "[PreserveSig] int M(uint* a)", "incomplete", "parameter[0]", "byte*", "uint*", "One pointer leads to bytes, and those can be anything, also uint.")]
    [InlineData("HRESULT M([Out] BOOLEAN* a)", "[PreserveSig] int M(out byte a)", "passed")]
    [InlineData("HRESULT M([Out] uint* a)", "[PreserveSig] int M(string a)", "incomplete", "parameter[0]", "uint*", "string", "The code does not say what Windows gets for this string.")]
    [InlineData("HRESULT M([In] void* a)", "[PreserveSig] int M(IOther a)", "passed")]
    [InlineData("HRESULT M([Out] void** a)", "[PreserveSig] int M(out IOther a)", "passed")]
    [InlineData("HRESULT M([Out] void** a)", "[PreserveSig] int M(out IntPtr a)", "passed")]
    [InlineData("HRESULT M([Out] void** a)", "[PreserveSig] int M(out int a)", "failed", "parameter[0]", "void**", "int*")]
    [InlineData("HRESULT M([In] WNDPROC a)", "[PreserveSig] int M(IntPtr a)", "passed")]
    [InlineData("HRESULT M([In] WNDPROC a)", "[PreserveSig] int M(delegate* unmanaged<int, int> a)", "passed")]
    [InlineData("HRESULT M([In] WNDPROC a)", "[PreserveSig] int M(delegate* unmanaged<long, int> a)", "failed", "parameter[0]", "WNDPROC", "delegate* unmanaged<long, int>", "In the function, its parameter[0] is long, and Windows has int.")]
    [InlineData("HRESULT M([In] WNDPROC a)", "[PreserveSig] int M(IOther a)", "failed", "parameter[0]", "WNDPROC", "IOther*")]
    // Whether a value goes in or comes out. The metadata is not always exact there, so a person decides.
    [InlineData("HRESULT M([In] uint* a)", "[PreserveSig] int M(in uint a)", "passed")]
    [InlineData("HRESULT M([In] uint* a)", "[PreserveSig] int M(ref uint a)", "passed")]
    [InlineData("HRESULT M([In] uint* a)", "[PreserveSig] int M([In] ref uint a)", "passed")]
    [InlineData("HRESULT M([In] uint* a)", "[PreserveSig] int M(out uint a)", "incomplete", "parameter[0].direction", "in", "out", "Windows reads here, but C# does not hand over a value.")]
    [InlineData("HRESULT M([In, Out] uint* a)", "[PreserveSig] int M(out uint a)", "incomplete", "parameter[0].direction", "in and out", "out", "Windows reads here, but C# does not hand over a value.")]
    [InlineData("HRESULT M([Out] uint* a)", "[PreserveSig] int M(in uint a)", "incomplete", "parameter[0].direction", "out", "in", "Windows writes here, but C# does not take over what it writes.")]
    [InlineData("HRESULT M([Out] uint* a)", "[PreserveSig] int M([In] ref uint a)", "incomplete", "parameter[0].direction", "out", "in")]
    [InlineData("HRESULT M([In] uint* a)", "[PreserveSig] int M([Out] ref uint a)", "incomplete", "parameter[0].direction", "in", "out")]
    [InlineData("HRESULT M(uint* a)", "[PreserveSig] int M(in uint a)", "passed")]
    // For a plain value, Out changes nothing. Behind an untyped pointer, it can be a note for whoever reads the code.
    [InlineData("HRESULT M([Out] HWND* a)", "[PreserveSig] int M([Out] IntPtr a)", "incomplete", "parameter[0].direction", "out", "in", "For a plain value, [Out] changes nothing. If it is for what Windows writes, use out.")]
    [InlineData("HRESULT M([Out] void* a)", "[PreserveSig] int M([Out] IntPtr a)", "passed")]
    [InlineData("HRESULT M([Out] POINT* a)", "[PreserveSig] int M([Out] IntPtr a)", "passed")]
    // Only the names tell two parameters of the same type apart.
    [InlineData("HRESULT M([In] uint first, [In] uint second)", "[PreserveSig] int M(uint First, uint sec_ond)", "passed")]
    [InlineData("HRESULT M([In] uint first, [In] uint second)", "[PreserveSig] int M(uint one, uint two)", "passed")]
    [InlineData("HRESULT M([In] uint first, [In] uint second)", "[PreserveSig] int M(uint second, uint first)", "failed", "parameter[0].name", "first", "second", "Windows has second as parameter[1].")]
    [InlineData("HRESULT M([In] uint first, [In] uint second)", "[PreserveSig] int M(uint other, uint first)", "incomplete", "parameter[1].name", "second", "first", "Windows has first as parameter[0].")]
    [InlineData("HRESULT M([In] uint param0, [In] uint param1)", "[PreserveSig] int M(uint param1, uint param2)", "passed")]
    // Arrays
    [InlineData("HRESULT M([In] uint* a)", "[PreserveSig] int M([MarshalUsing(ConstantElementCount = 4)] uint[] a)", "passed")]
    [InlineData("HRESULT M([In] uint* a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPArray, SizeConst = 4)] ulong[] a)", "failed", "parameter[0]", "uint*", "ulong*")]
    // .NET does not copy such an array, so C# sees what Windows writes there. But it makes a copy of text.
    [InlineData("HRESULT M([Out] uint* a)", "[PreserveSig] int M([MarshalUsing(ConstantElementCount = 4)] uint[] a)", "passed")]
    [InlineData("HRESULT M([Out] BSTR* a)", "[PreserveSig] int M([MarshalUsing(ConstantElementCount = 4), MarshalUsing(typeof(BStrStringMarshaller), ElementIndirectionDepth = 1)] string[] a)", "incomplete", "parameter[0].direction", "out", "in")]
    [InlineData("HRESULT M([Out] uint* a)", "[PreserveSig] int M([Out, MarshalUsing(ConstantElementCount = 4)] uint[] a)", "passed")]
    [InlineData("HRESULT M([In] BOOL* a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.Bool)] bool[] a)", "passed")]
    [InlineData("HRESULT M([In] BOOL* a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.VariantBool)] bool[] a)", "failed", "parameter[0]", "BOOL*", "VARIANT_BOOL*")]
    [InlineData("HRESULT M([In] uint* a)", "[PreserveSig] int M([MarshalUsing(typeof(Kind))] uint[] a)", "incomplete", "parameter[0]", "uint*", "uint[]", "uint[] is converted in a way of its own here, so HAIRS cannot tell what Windows gets.")]
    [InlineData("HRESULT M([In] uint* a)", "[PreserveSig] int M(Missing a)", "incomplete", "parameter[0]", "uint*", "Missing", "HAIRS does not find the type Missing. It reads the source files of the project, but no packages and no generated code.")]
    public void A_parameter_is_compared_with_the_one_in_Windows(string native, string managed, string result, string? property = null,
        string? expected = null, string? actual = null, string? reason = null) => Compare(native, managed, result, property, expected, actual, reason);

    [Theory(Timeout = 600000)]
    // Without PreserveSig, .NET checks the HRESULT itself and returns the last parameter.
    [InlineData("HRESULT M()", "void M()", "passed")]
    [InlineData("HRESULT M()", "[PreserveSig] int M()", "passed")]
    [InlineData("HRESULT M()", "[PreserveSig] long M()", "failed", "return", "HRESULT", "long")]
    [InlineData("HRESULT M()", "[PreserveSig] void M()", "incomplete", "return", "HRESULT", "void", "The C# method leaves out what Windows returns.")]
    [InlineData("HRESULT M()", "[PreserveSig] [return: MarshalAs(UnmanagedType.Bool)] bool M()", "incomplete", "return", "HRESULT", "BOOL", "Windows has HRESULT here, and a bool says only whether it is zero.")]
    [InlineData("HRESULT M([Out] uint* a)", "uint M()", "passed")]
    [InlineData("HRESULT M([Out] uint* a)", "ulong M()", "failed", "parameter[0]", "uint*", "ulong*")]
    // Many interfaces leave out the parameters of a method that they do not use.
    [InlineData("HRESULT M([Out] uint* a)", "void M()", "incomplete", "parameterCount", "1", "0", "A method that only fills the slot is fine, as long as nobody calls it.")]
    [InlineData("HRESULT M([Out] uint* a)", "[PreserveSig] int M()", "incomplete", "parameterCount", "1", "0", "A method that only fills the slot is fine, as long as nobody calls it.")]
    [InlineData("HRESULT M([In] uint a, [In] uint b)", "int M()", "incomplete", "parameterCount", "2", "1", "A method that only fills the slot is fine, as long as nobody calls it.")]
    [InlineData("HRESULT M([In] uint a)", "int M()", "incomplete", "parameter[0]", "uint", "int*", "Without PreserveSig, .NET adds what the C# method returns as a last parameter. A method that only fills the slot is fine, as long as nobody calls it.")]
    [InlineData("void M([In] uint a)", "void M()", "incomplete", "return", "void", "HRESULT", "A method that only fills the slot is fine, as long as nobody calls it.")]
    [InlineData("POINT M()", "void M()", "incomplete", "return", "POINT", "HRESULT", "Windows returns a struct through a pointer. Declare it as the first parameter, with out. A method that only fills the slot is fine, as long as nobody calls it.")]
    // Many forget PreserveSig.
    [InlineData("HRESULT M([In] uint a)", "int M(uint a)", "failed", "parameterCount", "1", "2",
        "Without PreserveSig, .NET adds what the C# method returns as a last parameter. If the int is the HRESULT, the method needs PreserveSig.")]
    [InlineData("HRESULT M([In] uint a)", "uint M(uint a)", "failed", "parameterCount", "1", "2", "Without PreserveSig, .NET adds what the C# method returns as a last parameter.")]
    [InlineData("HRESULT M([In] uint a)", "uint M()", "failed", "parameter[0]", "uint", "uint*", "Without PreserveSig, .NET adds what the C# method returns as a last parameter.")]
    // .NET makes an exception of a failure, and nothing of a success.
    [InlineData("[CanReturnMultipleSuccessValues] HRESULT M()", "[PreserveSig] int M()", "passed")]
    [InlineData("[CanReturnMultipleSuccessValues] HRESULT M()", "void M()", "incomplete", "return", "HRESULT", "HRESULT",
        "Windows has several codes for success here. Without PreserveSig, the code does not see which one it was.")]
    [InlineData("HRESULT M([Out] uint* a)", "[PreserveSig] uint M()", "failed", "parameterCount", "1", "0")]
    [InlineData("HRESULT M([In] uint* a)", "uint M()", "incomplete", "parameter[0].direction", "in", "out")]
    [InlineData("HRESULT M([Out] BSTR* a)", "[return: MarshalAs(UnmanagedType.BStr)] string M()", "passed")]
    [InlineData("HRESULT M([Out] BSTR* a)", "[return: MarshalAs(UnmanagedType.LPWStr)] string M()", "failed", "parameter[0]", "BSTR*", "PWSTR*")]
    [InlineData("HRESULT M([Out] IOther* a)", "IOther M()", "passed")]
    // Any other result needs it.
    [InlineData("uint M()", "[PreserveSig] uint M()", "passed")]
    [InlineData("uint M()", "uint M()", "failed", "parameterCount", "0", "1")]
    [InlineData("uint M()", "void M()", "incomplete", "return", "uint", "HRESULT", "Without PreserveSig, .NET takes the result for an HRESULT, but Windows returns uint.")]
    [InlineData("void M()", "[PreserveSig] void M()", "passed")]
    [InlineData("void M()", "void M()", "failed", "return", "void", "HRESULT")]
    [InlineData("void M()", "[PreserveSig] int M()", "failed", "return", "void", "int")]
    [InlineData("BOOL M()", "[PreserveSig] [return: MarshalAs(UnmanagedType.Bool)] bool M()", "passed")]
    // A method of an object returns a struct through a pointer in front of the parameters, and a number without one.
    [InlineData("POINT M([In] int a)", "[PreserveSig] Point M(int a)", "passed")]
    [InlineData("POINT M([In] int a)", "[PreserveSig] void M(out Point p, int a)", "passed")]
    [InlineData("POINT M([In] int a)", "[PreserveSig] Point* M(Point* p, int a)", "passed")]
    [InlineData("POINT M([In] int a)", "[PreserveSig] void M(in Point p, int a)", "incomplete", "parameter[0].direction", "out", "in")]
    [InlineData("POINT M([In] int a)", "[PreserveSig] void M(int a, out Point p)", "failed", "parameter[0]", "POINT*", "int")]
    [InlineData("POINT M()", "void M(out Point p)", "failed", "return", "POINT*", "HRESULT")]
    [InlineData("POINT M([In] int a)", "[PreserveSig] void M(int a)", "failed", "return", "POINT", "void", "Windows returns a struct through a pointer. Declare it as the first parameter, with out.")]
    [InlineData("POINT M()", "[PreserveSig] long M()", "failed", "return", "POINT", "long", "Windows returns a struct through a pointer. Declare it as the first parameter, with out.")]
    [InlineData("HWND M()", "[PreserveSig] Handle M()", "failed", "return", "HWND", "Handle", "Generated code gets Handle through a pointer, because it is a struct. Windows returns HWND without one.")]
    [InlineData("HRESULT M()", "[PreserveSig] Code M()", "failed", "return", "HRESULT", "Code", "Generated code gets Code through a pointer, because it is a struct. Windows returns HRESULT without one.")]
    [InlineData("HRESULT M()", "[PreserveSig] [return: MarshalAs(UnmanagedType.Error)] Code M()", "passed")]
    [InlineData("HRESULT M([In] HRESULT a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.Error)] Code a)", "passed")]
    [InlineData("HRESULT M()", "[PreserveSig] [return: MarshalAs(UnmanagedType.Error)] Point M()", "incomplete", "return", "HRESULT", "Point", "HAIRS cannot tell yet what Windows gets for this Point.")]
    [InlineData("POINT M()", "[PreserveSig] Missing M()", "incomplete", "return", "POINT", "Missing")]
    [InlineData("IOther M()", "[PreserveSig] IOther M()", "passed")]
    [InlineData("IOther M()", "[PreserveSig] IDerived M()", "incomplete", "return", "IOther*", "IDerived*", "Windows hands over an object with IOther. It may not have IDerived.")]
    [InlineData("uint* M()", "[PreserveSig] ref uint M()", "incomplete", "return", "uint*", "ref")]
    public void What_a_method_returns_depends_on_PreserveSig(string native, string managed, string result, string? property = null,
        string? expected = null, string? actual = null, string? reason = null) => Compare(native, managed, result, property, expected, actual, reason);

    [Theory(Timeout = 600000)]
    [InlineData("HRESULT M([In] BOOL a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.Bool)] bool a)", Generated, "passed")]
    [InlineData("HRESULT M([In] BOOL a)", "[PreserveSig] int M(int a)", Generated, "passed")]
    [InlineData("HRESULT M([In] BOOL a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.VariantBool)] bool a)", Generated, "failed", "BOOL", "VARIANT_BOOL")]
    [InlineData("HRESULT M([In] BOOL a)", "[PreserveSig] int M(bool a)", Generated, "incomplete", "BOOL", "bool", "The code does not say what Windows gets for this bool.")]
    [InlineData("HRESULT M([In] BOOLEAN a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.U1)] bool a)", Generated, "passed")]
    [InlineData("HRESULT M([In] uint a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.Bool)] bool a)", Generated, "incomplete", "uint", "BOOL", "Windows has uint here, and a bool says only whether it is zero.")]
    [InlineData("HRESULT M([Out] BOOL* a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.Bool)] out bool a)", Generated, "passed")]
    [InlineData("HRESULT M([Out] BOOL* a)", "[PreserveSig] int M(bool* a)", Generated, "failed", "BOOL*", "bool*")]
    // The runtime hands over a class with a layout as a pointer to its fields.
    [InlineData("HRESULT M([In] POINT* a)", "[PreserveSig] int M(Pair a)", Old, "passed")]
    [InlineData("HRESULT M([In] TWO* a)", "[PreserveSig] int M(Pair a)", Old, "failed", "sequential(pack=8, size=0, bytes=16, align=8)[0:i8, 8:i4, 12:i4]", "sequential(pack=8, size=0, bytes=8, align=4)[0:i4, 4:i4]", null, "parameter[0].layout")]
    [InlineData("HRESULT M([In] POINT* a)", "[PreserveSig] int M(Pair a)", Generated, "incomplete", "POINT*", "Pair", "HAIRS cannot tell yet what Windows gets for this Pair.")]
    [InlineData("HRESULT M([In] POINT* a)", "[PreserveSig] int M(Derived a)", Old, "incomplete", "sequential(pack=8, size=0, bytes=8, align=4)[0:i4, 4:i4]", null, null, "parameter[0].layout")]
    [InlineData("HRESULT M([In] POINT* a)", "[PreserveSig] int M(in Around a)", Old, "passed")]
    [InlineData("HRESULT M([In] POINT* a)", "[PreserveSig] int M(Free a)", Old, "incomplete", "POINT*", "Free", "HAIRS cannot tell yet what Windows gets for this Free.")]
    // With ComImport, .NET gets a small struct like a number, but no struct that Windows returns.
    [InlineData("HRESULT M()", "[PreserveSig] Code M()", Old, "passed")]
    [InlineData("HWND M()", "[PreserveSig] Handle M()", Old, "passed")]
    [InlineData("POINT M()", "[PreserveSig] void M(out Point a)", Old, "passed")]
    [InlineData("POINT M()", "[PreserveSig] Point M()", Old, "incomplete", "POINT", "Point", "With ComImport, .NET does not get a struct that a method returns. Declare it as the first parameter, with out.", "return")]
    [InlineData("POINT M()", "[PreserveSig] long M()", Old, "failed", "POINT", "long", "Windows returns a struct through a pointer. Declare it as the first parameter, with out.", "return")]
    // Without an attribute, ComImport has rules of its own, and they differ from those for DllImport.
    [InlineData("HRESULT M([In] VARIANT_BOOL a)", "[PreserveSig] int M(bool a)", Old, "passed")]
    [InlineData("HRESULT M([In] BOOL a)", "[PreserveSig] int M(bool a)", Old, "failed", "BOOL", "VARIANT_BOOL")]
    [InlineData("HRESULT M([In] BSTR a)", "[PreserveSig] int M(string a)", Old, "passed")]
    [InlineData("HRESULT M([In] PSTR a)", "[PreserveSig] int M(string a)", Old, "failed", "PSTR", "BSTR")]
    [InlineData("HRESULT M([Out] PWSTR a)", "[PreserveSig] int M(System.Text.StringBuilder a)", Old, "passed")]
    [InlineData("HRESULT M([Out] PWSTR a)", "[PreserveSig] int M(System.Text.StringBuilder a)", Generated, "incomplete", "PWSTR", "StringBuilder", "HAIRS cannot tell yet what Windows gets for this StringBuilder.")]
    [InlineData("HRESULT M([In] PWSTR a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPTStr)] string a)", Generated, "passed")]
    [InlineData("HRESULT M([In] PWSTR a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPTStr)] string a)", Old, "incomplete", "PWSTR", "string", "HAIRS cannot tell yet what Windows gets for this string.")]
    [InlineData("HRESULT M([In] PROPVARIANT a)", "[PreserveSig] int M(ComVariant a)", Generated, "passed")]
    [InlineData("HRESULT M([In] ushort a)", "[PreserveSig] int M(char a)", Old, "passed")]
    [InlineData("HRESULT M([In] ushort a)", "[PreserveSig] int M(char a)", Generated, "incomplete", "ushort", "char", "The code does not say what Windows gets for this char.")]
    [InlineData("HRESULT M([In] VARIANT a)", "[PreserveSig] int M(object a)", Old, "passed")]
    [InlineData("HRESULT M([In] POINT a)", "[PreserveSig] int M(object a)", Old, "failed", "POINT", "VARIANT", "With ComImport, object becomes VARIANT unless MarshalAs says otherwise.", "parameter[0].layout")]
    [InlineData("HRESULT M([In] SAFEARRAY* a)", "[PreserveSig] int M(int[] a)", Old, "passed")]
    [InlineData("HRESULT M([In] int* a)", "[PreserveSig] int M(int[] a)", Old, "failed", "int*", "SAFEARRAY*", "With ComImport, int[] becomes SAFEARRAY* unless MarshalAs says otherwise.")]
    [InlineData("HRESULT M([In] int* a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPArray)] int[] a)", Old, "passed")]
    [InlineData("HRESULT M([In] PWSTR* a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPArray)] string[] a)", Old, "incomplete", "PWSTR*", "BSTR*",
        "Windows can read a BSTR like any other text, as long as it does not keep or release it. With ComImport, string becomes BSTR unless MarshalAs says otherwise.")]
    [InlineData("HRESULT M([In] PWSTR* a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr)] string[] a)", Old, "passed")]
    [InlineData("HRESULT M([In] Guid* a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPStruct)] Guid a)", Old, "passed")]
    [InlineData("HRESULT M([In] IOther a)", "[PreserveSig] int M(IOtherOld a)", Old, "passed")]
    [InlineData("HRESULT M([In] IOther a)", "[PreserveSig] int M(IOther a)", Old, "incomplete", "IOther*", "IOther", "HAIRS cannot tell yet what Windows gets for this IOther.")]
    [InlineData("HRESULT M([In] IOther a)", "[PreserveSig] int M(IOtherOld a)", Generated, "incomplete", "IOther*", "IOtherOld", "HAIRS cannot tell yet what Windows gets for this IOtherOld.")]
    [InlineData("HRESULT M([In] uint language, [In] int a)", "[PreserveSig, LCIDConversion(0)] int M(int a)", Old, "passed")]
    [InlineData("HRESULT M([In] int a, [In] uint language)", "[PreserveSig, LCIDConversion(1)] int M(int a)", Old, "passed")]
    [InlineData("HRESULT M([In] WNDPROC a)", "[PreserveSig] int M(Action a)", Old, "incomplete", "WNDPROC", "Action", "HAIRS cannot tell yet what Windows gets for this Action.")]
    // The runtime does not know this attribute, so it is a mistake.
    [InlineData("HRESULT M([In] BSTR a)", "[PreserveSig] int M([MarshalUsing(typeof(Utf16StringMarshaller))] string a)", Old, "passed")]
    // Nobody can see in the code what .NET makes of an array, an object or a string, so the output says it.
    [InlineData("HRESULT M([Out] void* a)", "[PreserveSig] int M([Out] byte[] a)", Old, "incomplete", "void*", "SAFEARRAY*",
        "Windows does not say what the pointer leads to, and .NET hands over SAFEARRAY*. With ComImport, byte[] becomes SAFEARRAY* unless MarshalAs says otherwise.")]
    [InlineData("HRESULT M([In] void* a)", "[PreserveSig] int M(string a)", Old, "incomplete", "void*", "BSTR",
        "Windows does not say what the pointer leads to, and .NET hands over BSTR. With ComImport, string becomes BSTR unless MarshalAs says otherwise.")]
    [InlineData("HRESULT M([Out] void* a)", "[PreserveSig] int M([Out, MarshalAs(UnmanagedType.LPArray)] byte[] a)", Old, "passed")]
    [InlineData("HRESULT M([Out] void** a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.IUnknown)] out object a)", Old, "passed")]
    [InlineData("HRESULT M([Out] void** a)", "[PreserveSig] int M(out object a)", Old, "failed", "void**", "VARIANT*", "With ComImport, object becomes VARIANT unless MarshalAs says otherwise.")]
    [InlineData("HRESULT M([In] IOther a)", "[PreserveSig] int M(object a)", Old, "failed", "IOther*", "VARIANT", "With ComImport, object becomes VARIANT unless MarshalAs says otherwise.")]
    [InlineData("HRESULT M([In] byte* a)", "[PreserveSig] int M(int[] a)", Old, "failed", "byte*", "SAFEARRAY*", "With ComImport, int[] becomes SAFEARRAY* unless MarshalAs says otherwise.")]
    [InlineData("HRESULT M([In] POINT* a)", "[PreserveSig] int M(int[] a)", Old, "failed", "POINT", "SAFEARRAY", "With ComImport, int[] becomes SAFEARRAY* unless MarshalAs says otherwise.", "parameter[0].layout")]
    [InlineData("HRESULT M([In] PROPVARIANT a)", "[PreserveSig] int M(object a)", Old, "incomplete", "PROPVARIANT", "VARIANT",
        "A PROPVARIANT can have a type that .NET does not convert, such as VT_LPWSTR. Then the call throws an exception.", "parameter[0].layout")]
    [InlineData("HRESULT M([In] POINT a)", "[PreserveSig] int M(ComVariant a)", Old, "incomplete", "POINT", "ComVariant", "HAIRS knows ComVariant only by its name.", "parameter[0].layout")]
    // The elements of an array have rules of their own.
    [InlineData("HRESULT M([In] VARIANT_BOOL* a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPArray)] bool[] a)", Old, "passed")]
    [InlineData("HRESULT M([In] VARIANT* a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPArray)] object[] a)", Old, "passed")]
    [InlineData("HRESULT M([Out] PWSTR a)", "[PreserveSig] int M([Out, MarshalAs(UnmanagedType.LPArray)] char[] a)", Old, "passed")]
    [InlineData("HRESULT M([Out] IOther* a)", "[PreserveSig] int M([Out, MarshalAs(UnmanagedType.LPArray)] IOtherOld[] a)", Old, "passed")]
    [InlineData("HRESULT M([Out] IOther* a)", "[PreserveSig] int M([Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.IUnknown)] IOtherOld[] a)", Old, "passed")]
    [InlineData("HRESULT M([Out] int** a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPArray)] out int[] a)", Old, "incomplete", null, null, "MarshalAs does not say how many elements there are, so C# gets only the first one.", "parameter[0].length")]
    [InlineData("HRESULT M([Out] int** a, [In] int b)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] out int[] a, int b)", Old, "passed")]
    [InlineData("HRESULT M([In] POINT* a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPArray)] Pair[] a)", Old, "incomplete", "POINT*", "Pair*", "HAIRS cannot tell yet what Windows gets for a Pair in an array.")]
    // .NET has some types of its own for COM. They have the ID and the name of those in Windows.
    [InlineData("HRESULT M([In] IStream a)", "[PreserveSig] int M(System.Runtime.InteropServices.ComTypes.IStream a)", Old, "passed")]
    [InlineData("HRESULT M([In] IOther a)", "[PreserveSig] int M(System.Runtime.InteropServices.ComTypes.IStream a)", Old, "failed", "IOther*", "IStream*")]
    [InlineData("HRESULT M([In] IStream a)", "[PreserveSig] int M(System.Runtime.InteropServices.ComTypes.IStream a)", Generated, "incomplete", "IStream*", "IStream", "HAIRS cannot tell yet what Windows gets for this IStream.")]
    [InlineData("HRESULT M([Out] FILETIME* a)", "[PreserveSig] int M(out System.Runtime.InteropServices.ComTypes.FILETIME a)", Old, "passed")]
    [InlineData("HRESULT M([Out] FILETIME* a)", "[PreserveSig] int M(out System.Runtime.InteropServices.ComTypes.FILETIME a)", Generated, "passed")]
    [InlineData("HRESULT M([Out] POINT* a)", "[PreserveSig] int M(out System.Runtime.InteropServices.ComTypes.FORMATETC a)", Old, "incomplete", "POINT", "FORMATETC", "HAIRS knows FORMATETC only by its name.", "parameter[0].layout")]
    [InlineData("HRESULT M([In] HWND a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.Interface)] IntPtr a)", Old, "failed", "HWND", "nint", ".NET does not accept UnmanagedType.Interface for nint.")]
    [InlineData("HRESULT M([In] KIND a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.U2)] Kind a)", Old, "failed", "KIND", "Kind", ".NET does not accept UnmanagedType.U2 for Kind.")]
    // The source generator needs a word on each of them.
    [InlineData("HRESULT M([In] VARIANT a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.Struct)] object a)", Generated, "passed")]
    [InlineData("HRESULT M([In] VARIANT a)", "[PreserveSig] int M(ComVariant a)", Generated, "passed")]
    [InlineData("HRESULT M([In] VARIANT a)", "[PreserveSig] int M(object a)", Generated, "incomplete", "VARIANT", "object", "HAIRS cannot tell yet what Windows gets for this object.")]
    [InlineData("HRESULT M([In] BSTR a)", "[PreserveSig] int M(string a)", Generated, "incomplete", "BSTR", "string", "The code does not say what Windows gets for this string.")]
    [InlineData("HRESULT M([In] PWSTR a)", "[PreserveSig] int M(string a)", "GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)", "passed")]
    [InlineData("HRESULT M([In] PSTR a)", "[PreserveSig] int M(string a)", "GeneratedComInterface(StringMarshalling = StringMarshalling.Utf8)", "passed")]
    [InlineData("HRESULT M([In] BSTR a)", "[PreserveSig] int M(string a)", "GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)", "failed", "BSTR", "PWSTR")]
    [InlineData("HRESULT M([In] ushort a)", "[PreserveSig] int M(char a)", "GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)", "passed")]
    [InlineData("HRESULT M([In] BSTR a)", "[PreserveSig] int M(string a)", "GeneratedComInterface(StringMarshalling = StringMarshalling.Custom, StringMarshallingCustomType = typeof(BStrStringMarshaller))", "passed")]
    [InlineData("HRESULT M([In] BSTR a)", "[PreserveSig] int M(string a)", "GeneratedComInterface(StringMarshalling = StringMarshalling.Custom, StringMarshallingCustomType = typeof(Kind))", "incomplete", "BSTR", "string",
        "string is converted in a way of its own here, so HAIRS cannot tell what Windows gets.")]
    public void What_Windows_gets_depends_on_who_converts_a_type(string native, string managed, string form, string result,
        string? expected = null, string? actual = null, string? reason = null, string? property = null) =>
        Compare(native, managed, result, property ?? (expected is null ? null : "parameter[0]"), expected, actual, reason, form);

    // The table that the source generator of the SDK has made is the one that counts. It becomes metadata, and HAIRS has to
    // read the same from the code.
    [Fact(Timeout = 600000)]
    public void The_source_generator_reads_a_signature_like_HAIRS()
    {
        var functions = typeof(ISample).Assembly.GetTypes().Where(type => type.Name.EndsWith("InterfaceImplementationVtable", StringComparison.Ordinal))
            .Select(type => type.GetFields()).Single(fields => fields.Any(field => field.Name.StartsWith("Numbers_", StringComparison.Ordinal)));
        string[] methods = [.. functions.Skip(3).Select((field, index) =>
        {
            string name = field.Name[..field.Name.LastIndexOf('_')];
            Assert.Equal($"{name}_{index + 3}", field.Name);
            var method = (typeof(ISample).GetMethod(name) ?? typeof(ISampleBase).GetMethod(name))!;
            bool isTruth(int parameter) => parameter < method.GetParameters().Length
                ? method.GetParameters()[parameter].ParameterType is var type && (type == typeof(bool) || type.IsByRef && type.GetElementType() == typeof(bool)) : method.ReturnType == typeof(bool);
            // The first parameter is the object. HAIRS knows the result as an HRESULT if .NET checks it.
            var parameters = field.FieldType.GetFunctionPointerParameterTypes().Skip(1).Select((type, parameter) => $"{Written(type, isTruth(parameter))} p{parameter}");
            string returned = method.MethodImplementationFlags.HasFlag(System.Reflection.MethodImplAttributes.PreserveSig) ? Written(field.FieldType.GetFunctionPointerReturnType(), false) : "HRESULT";
            return $"{returned} {name}({string.Join(", ", parameters)});";
        })];
        Assert.Equal(23, methods.Length);
        using var stream = typeof(ISample).Assembly.GetManifestResourceStream("GeneratedComSample.cs")!;
        using var reader = new StreamReader(stream);
        string native = $"IBase : IUnknown {{ {string.Join(" ", methods[..2])} }} public enum SampleKind {{ }} public enum SampleSmall : ushort {{ }} public struct SamplePoint {{ public double X; public double Y; }} " +
            $"[Guid(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12)] public unsafe interface IWidget : IBase {{ {string.Join(" ", methods[2..])}";
        Win32PInvoke.Evidence evidence = Check(native, "using System;\n" + reader.ReadToEnd(), form: null, name: "ISample");
        Assert.True(evidence.Result == "passed", string.Join(Environment.NewLine, evidence.Properties.Where(property => property.Result != "passed").Select(property => property.ToString()).Prepend(evidence.Problem ?? "")));
        Assert.Equal(methods.Length - 2, evidence.Slots!.Count);

        static string Written(Type type, bool isTruth) => type.IsPointer ? Written(type.GetElementType()!, isTruth) + "*" : isTruth
            ? type == typeof(int) ? "BOOL" : type == typeof(short) ? "VARIANT_BOOL" : "BOOLEAN"
            : type.IsFunctionPointer || type == typeof(void) ? "void" + (type.IsFunctionPointer ? "*" : "") : type == typeof(bool) ? "byte" : type == typeof(ComVariant) ? "VARIANT" : type.Namespace == "System" ? "System." + type.Name : type.Name;
    }

    [Theory(Timeout = 600000)]
    [InlineData("HRESULT M([In] BSTR a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.BStr)] string a)", "passed")]
    [InlineData("HRESULT M([In] BSTR a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPWStr)] string a)", "failed", "parameter[0]", "BSTR", "PWSTR")]
    [InlineData("HRESULT M([In] BSTR a)", "[PreserveSig] int M(IntPtr a)", "passed")]
    [InlineData("HRESULT M([In] BSTR a)", "[PreserveSig] int M(char* a)", "incomplete", "parameter[0]", "BSTR", "wchar_t*", "A BSTR has its length in front of the text.")]
    [InlineData("HRESULT M([In] PWSTR a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPWStr)] string a)", "passed")]
    [InlineData("HRESULT M([In] PWSTR a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.BStr)] string a)", "incomplete", "parameter[0]", "PWSTR", "BSTR", "Windows can read a BSTR like any other text, as long as it does not keep or release it.")]
    [InlineData("HRESULT M([In] PWSTR a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPStr)] string a)", "failed", "parameter[0]", "PWSTR", "PSTR")]
    [InlineData("HRESULT M([In] PSTR a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPUTF8Str)] string a)", "passed")]
    // What .NET gets as a BSTR has to be one.
    [InlineData("HRESULT M([Out] PWSTR* a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPWStr)] out string a)", "passed")]
    [InlineData("HRESULT M([Out] PWSTR* a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.BStr)] out string a)", "failed", "parameter[0]", "PWSTR*", "BSTR*")]
    [InlineData("HRESULT M([Out] PWSTR* a)", "[PreserveSig] int M(out IntPtr a)", "passed")]
    // .NET releases every string that it gets, so Windows must not need it any more.
    [InlineData("HRESULT M([Out, Const] PWSTR* a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPWStr)] out string a)", "incomplete", "parameter[0]", "PWSTR*", "PWSTR*", KeptText)]
    [InlineData("HRESULT M([Out, Const] ushort** a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPWStr)] out string a)", "incomplete", "parameter[0]", "ushort**", "PWSTR*", KeptText)]
    [InlineData("HRESULT M([Out, Const] PWSTR* a)", "[PreserveSig] int M(out IntPtr a)", "passed")]
    [InlineData("HRESULT M([In, Const] PWSTR a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPWStr)] string a)", "passed")]
    [InlineData("HRESULT M([In, Const] PWSTR* a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPWStr)] in string a)", "passed")]
    [InlineData("[return: Const] PWSTR M()", "[PreserveSig] [return: MarshalAs(UnmanagedType.LPWStr)] string M()", "incomplete", "return", "PWSTR", "PWSTR", KeptText)]
    [InlineData("[return: Const] PWSTR M()", "[PreserveSig] IntPtr M()", "passed")]
    [InlineData("PWSTR M()", "[PreserveSig] [return: MarshalAs(UnmanagedType.LPWStr)] string M()", "passed")]
    // The marshallers of .NET can be named as well.
    [InlineData("HRESULT M([In] BSTR a)", "[PreserveSig] int M([MarshalUsing(typeof(BStrStringMarshaller))] string a)", "passed")]
    [InlineData("HRESULT M([In] PWSTR a)", "[PreserveSig] int M([MarshalUsing(typeof(Utf16StringMarshaller))] string a)", "passed")]
    [InlineData("HRESULT M([In] PSTR a)", "[PreserveSig] int M([MarshalUsing(typeof(Utf8StringMarshaller))] string a)", "passed")]
    [InlineData("HRESULT M([In] PSTR a)", "[PreserveSig] int M([MarshalUsing(typeof(AnsiStringMarshaller))] string a)", "passed")]
    [InlineData("HRESULT M([In] BSTR a)", "[PreserveSig] int M([MarshalUsing(typeof(Utf16StringMarshaller))] string a)", "failed", "parameter[0]", "BSTR", "PWSTR")]
    [InlineData("HRESULT M([In] BSTR* a)", "[PreserveSig] int M([MarshalUsing(ConstantElementCount = 2), MarshalUsing(typeof(BStrStringMarshaller), ElementIndirectionDepth = 1)] string[] a)", "passed")]
    [InlineData("HRESULT M([In] PWSTR* a)", "[PreserveSig] int M([MarshalUsing(ConstantElementCount = 2), MarshalUsing(typeof(Utf8StringMarshaller), ElementIndirectionDepth = 1)] string[] a)", "failed", "parameter[0]", "PWSTR*", "PSTR*")]
    [InlineData("HRESULT M([In] BSTR* a)", "[PreserveSig] int M([MarshalUsing(typeof(BStrStringMarshaller))] string[] a)", "incomplete", "parameter[0]", "BSTR*", "string[]", "string[] is converted in a way of its own here, so HAIRS cannot tell what Windows gets.")]
    [InlineData("HRESULT M([In] BSTR a)", "[PreserveSig] int M([MarshalUsing(typeof(Kind))] string a)", "incomplete", "parameter[0]", "BSTR", "string", "string is converted in a way of its own here, so HAIRS cannot tell what Windows gets.")]
    // A function cannot write into a string of C#.
    [InlineData("HRESULT M([Out] PWSTR a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPWStr)] string a)", "incomplete", "parameter[0].direction", "out", "in", "Windows writes here, but C# does not take over what it writes.")]
    [InlineData("HRESULT M([Out] PWSTR a)", "[PreserveSig] int M(char* a)", "passed")]
    [InlineData("HRESULT M([Out] PWSTR a)", "[PreserveSig] int M(ushort* a)", "passed")]
    [InlineData("HRESULT M([Out] PWSTR a)", "[PreserveSig] int M(byte* a)", "incomplete", "parameter[0]", "PWSTR", "byte*", "Bytes can be anything, also PWSTR.")]
    [InlineData("HRESULT M([Out] PWSTR a)", "[PreserveSig] int M(uint* a)", "failed", "parameter[0]", "PWSTR", "uint*")]
    [InlineData("HRESULT M([Out] PSTR a)", "[PreserveSig] int M(byte* a)", "passed")]
    [InlineData("HRESULT M([Out] PSTR a)", "[PreserveSig] int M(char* a)", "failed", "parameter[0]", "PSTR", "wchar_t*")]
    [InlineData("HRESULT M([In] ushort* a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.LPWStr)] string a)", "passed")]
    [InlineData("HRESULT M([In] PWSTR a)", "[PreserveSig] int M(IOther a)", "failed", "parameter[0]", "PWSTR", "IOther*")]
    public void Text_has_to_be_of_the_same_kind(string native, string managed, string result, string? property = null,
        string? expected = null, string? actual = null, string? reason = null) => Compare(native, managed, result, property, expected, actual, reason);

    [Theory(Timeout = 600000)]
    // The ID says which interface it is. The name does not matter.
    [InlineData("HRESULT M([In] IOther a)", "[PreserveSig] int M(IOther a)", "passed")]
    [InlineData("HRESULT M([In] IOther a)", "[PreserveSig] int M(IOwnName a)", "passed")]
    [InlineData("HRESULT M([In] IOther a)", "[PreserveSig] int M(IntPtr a)", "passed")]
    [InlineData("HRESULT M([In] IOther a)", "[PreserveSig] int M(IDerived a)", "passed")]
    [InlineData("HRESULT M([In] IDerived a)", "[PreserveSig] int M(IOther a)", "incomplete", "IDerived*", "IOther*", "Windows needs IDerived, and the code only says IOther.")]
    [InlineData("HRESULT M([In] IOther a)", "[PreserveSig] int M(IStranger a)", "failed", "IOther*", "IStranger*")]
    [InlineData("HRESULT M([In] IOther a)", "[PreserveSig] int M(IMine a)", "incomplete", "IOther*", "IMine*", "Windows has no interface with the ID of IMine, so HAIRS cannot tell whether the object has IOther.")]
    [InlineData("HRESULT M([In] IOther a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.IUnknown)] object a)", "incomplete", "IOther*", "IUnknown*", "Windows needs IOther, and the code only says IUnknown.")]
    [InlineData("HRESULT M([In] IOther a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.Interface)] object a)", "incomplete", "IOther*", "object*", "The code does not say that the object has IOther.")]
    [InlineData("HRESULT M([In] IUnknown a)", "[PreserveSig] int M(IStranger a)", "passed")]
    [InlineData("HRESULT M([In] IUnknown a)", "[PreserveSig] int M(IMine a)", "passed")]
    [InlineData("HRESULT M([In] IUnknown a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.IUnknown)] object a)", "passed")]
    [InlineData("HRESULT M([In] INoId a)", "[PreserveSig] int M(IOther a)", "incomplete", "INoId*", "IOther*", "The metadata has no ID for INoId.")]
    [InlineData("HRESULT M([In] IOther a)", "[PreserveSig] int M(IPlain a)", "incomplete", "IOther*", "IPlain", "HAIRS cannot tell yet what Windows gets for this IPlain.")]
    // .NET can ask an object that it gets for a base, but not for more than it has.
    [InlineData("HRESULT M([Out] IDerived* a)", "[PreserveSig] int M(out IOther a)", "passed")]
    [InlineData("HRESULT M([Out] IDerived* a)", "[PreserveSig] int M([MarshalAs(UnmanagedType.Interface)] out object a)", "passed")]
    [InlineData("HRESULT M([Out] IOther* a)", "[PreserveSig] int M(out IDerived a)", "incomplete", "IOther**", "IDerived**", "Windows hands over an object with IOther. It may not have IDerived.")]
    [InlineData("HRESULT M([Out] IOther* a)", "[PreserveSig] int M(IOther a)", "failed", "IOther**", "IOther*")]
    [InlineData("HRESULT M([In] IOther a)", "[PreserveSig] int M(ref IOther a)", "failed", "IOther*", "IOther**")]
    [InlineData("HRESULT M([In] IOther a)", "[PreserveSig] int M(void** a)", "incomplete", "IOther*", "void**", "HAIRS cannot tell whether void** leads to an object with IOther.")]
    [InlineData("HRESULT M([In] IOther a)", "[PreserveSig] int M(nint* a)", "incomplete", "IOther*", "nint*", "HAIRS cannot tell whether nint* leads to an object with IOther.")]
    [InlineData("HRESULT M([In] IOther a)", "[PreserveSig] int M(ref uint a)", "failed", "IOther*", "uint*")]
    public void An_object_needs_the_interface_that_Windows_uses(string native, string managed, string result,
        string? expected = null, string? actual = null, string? reason = null) =>
        Compare(native, managed, result, expected is null ? null : "parameter[0]", expected, actual, reason);

    [Theory(Timeout = 600000)]
    [InlineData("HRESULT M([In] POINT a)", "[PreserveSig] int M(Point a)", "passed")]
    [InlineData("HRESULT M([In] POINT a)", "[PreserveSig] int M(Primary a)", "passed")]
    // C# puts the field for a parameter that a method uses in front of all others, so these two have changed places.
    [InlineData("HRESULT M([In] POINT a)", "[PreserveSig] int M(Captured a)", "failed", "parameter[0].layout[0].name", "x", "y", "Windows has y at byte 4.")]
    [InlineData("HRESULT M([In] POINT a)", "[PreserveSig] int M(long a)", "incomplete", "parameter[0]", "POINT", "long", "long can have the size of POINT, but only one of them is a struct.")]
    [InlineData("HRESULT M([In] POINT a)", "[PreserveSig] int M(int a)", "failed", "parameter[0]", "POINT", "int")]
    // Both halves of the number are in the struct. In the other struct, a part of it gets lost.
    [InlineData("HRESULT M([In] long a)", "[PreserveSig] int M(Point a)", "passed")]
    [InlineData("HRESULT M([In] long a)", "[PreserveSig] int M(Gap a)", "incomplete", "parameter[0]", "long", "Gap", "Gap can have the size of long, but only one of them is a struct.")]
    [InlineData("HRESULT M([In] POINT* a)", "[PreserveSig] int M(in Point a)", "passed")]
    [InlineData("HRESULT M([In] POINT* a)", "[PreserveSig] int M(Point a)", "failed", "parameter[0]", "POINT*", "Point")]
    [InlineData("HRESULT M([In] POINT a)", "[PreserveSig] int M(in Point a)", "failed", "parameter[0]", "POINT", "Point*")]
    [InlineData("HRESULT M([In] POINT a)", "[PreserveSig] int M(IntPtr a)", "incomplete", "parameter[0]", "POINT", "nint", "nint can have the size of POINT, but only one of them is a struct.")]
    [InlineData("HRESULT M([In] POINT* a)", "[PreserveSig] int M(Handle a)", "passed")]
    // Around a single field, a struct takes up what that does, by value and behind a pointer.
    [InlineData("HRESULT M([In] TOKEN a)", "[PreserveSig] int M(long a)", "passed")]
    [InlineData("HRESULT M([Out] TOKEN* a)", "[PreserveSig] int M(out long a)", "passed")]
    [InlineData("HRESULT M([Out] HWND* a)", "[PreserveSig] int M(out Handle a)", "passed")]
    [InlineData("HRESULT M([Out] IOther* a)", "[PreserveSig] int M(out Handle a)", "passed")]
    [InlineData("HRESULT M([Out] IOther* a)", "[PreserveSig] int M(out Point a)", "failed", "parameter[0]", "IOther**", "Point*")]
    [InlineData("HRESULT M([Out] POINT* a)", "[PreserveSig] int M(out IOther a)", "failed", "parameter[0]", "POINT*", "IOther**")]
    [InlineData("HRESULT M([In] TOKEN a)", "[PreserveSig] int M(int a)", "failed", "parameter[0]", "TOKEN", "int")]
    [InlineData("HRESULT M([In] TOKEN a)", "[PreserveSig] int M(void* a)", "incomplete", "parameter[0]", "TOKEN", "void*", "void* has the size of TOKEN only in some builds.")]
    [InlineData("HRESULT M([In] TOKEN a)", "[PreserveSig] int M(in long a)", "incomplete", "parameter[0]", "TOKEN", "long*", "long* can have the size of TOKEN, but only one of them is a struct.")]
    [InlineData("HRESULT M([In] HOLDER a)", "[PreserveSig] int M(IntPtr a)", "passed")]
    [InlineData("HRESULT M([In] HOLDER a)", "[PreserveSig] int M(IOther a)", "incomplete", "parameter[0]", "HOLDER", "IOther*", "IOther* can have the size of HOLDER, but only one of them is a struct.")]
    [InlineData("HRESULT M([In] SCALE a)", "[PreserveSig] int M(int a)", "incomplete", "parameter[0]", "SCALE", "int", "int can have the size of SCALE, but only one of them is a struct.")]
    // Behind a pointer, a longer struct does no harm. In an array, every struct after the first one would be at another place.
    [InlineData("HRESULT M([In] POINT* a)", "[PreserveSig] int M(in Triple a)", "incomplete", "parameter[0].layout", "sequential(pack=8, size=0, bytes=8, align=4)[0:i4, 4:i4]", "sequential(pack=8, size=0, bytes=12, align=4)[0:i4, 4:i4, 8:i4]",
        "The struct begins like the one in Windows, but has 12 bytes instead of 8. Some methods take a longer struct as well.")]
    [InlineData("HRESULT M([In] POINT a)", "[PreserveSig] int M(Triple a)", "failed", "parameter[0].layout", "sequential(pack=8, size=0, bytes=8, align=4)[0:i4, 4:i4]", "sequential(pack=8, size=0, bytes=12, align=4)[0:i4, 4:i4, 8:i4]",
        "The struct has 12 bytes in the code, and 8 in Windows.")]
    [InlineData("HRESULT M([In] POINT* a)", "[PreserveSig] int M([MarshalUsing(ConstantElementCount = 4)] Triple[] a)", "failed", "parameter[0].layout", "sequential(pack=8, size=0, bytes=8, align=4)[0:i4, 4:i4]", "sequential(pack=8, size=0, bytes=12, align=4)[0:i4, 4:i4, 8:i4]",
        "The struct has 12 bytes in the code, and 8 in Windows.")]
    [InlineData("HRESULT M([In] POINT* a)", "[PreserveSig] int M([MarshalUsing(ConstantElementCount = 4)] int[] a)", "incomplete", "parameter[0]", "POINT*", "int*", "POINT has 8 bytes, and int only 4. That is fine only if the pointer leads to several of them.")]
    [InlineData("HRESULT M([Out] POINT* a)", "[PreserveSig] int M(out int a)", "failed", "parameter[0]", "POINT*", "int*", "POINT has 8 bytes, and int only 4.")]
    [InlineData("HRESULT M([In] POINT* a)", "[PreserveSig] int M(in Loose a)", "failed", "parameter[0].layout", "sequential(pack=8, size=0, bytes=8, align=4)[0:i4, 4:i4]", "sequential(pack=8, size=0, bytes=2, align=1)[0:u1, 1:u1]", "The struct has 2 bytes in the code, and 8 in Windows.")]
    [InlineData("HRESULT M([In] POINT a)", "[PreserveSig] int M(Special a)", "incomplete", "parameter[0]", "POINT", "Special", "Special is converted in a way of its own here, so HAIRS cannot tell what Windows gets.")]
    [InlineData("HRESULT M([In] KIND a)", "[PreserveSig] int M(Converted a)", "incomplete", "parameter[0]", "KIND", "Converted", "Converted is converted in a way of its own here, so HAIRS cannot tell what Windows gets.")]
    [InlineData("HRESULT M([Out] KIND* a)", "[PreserveSig] int M(Converted* a)", "passed")]
    // On x86, only the long needs an address that eight divides. Without that alternative of the union, nothing moves.
    [InlineData("HRESULT M([In] WIDE* a)", "[PreserveSig] int M(in Narrow a)", "passed")]
    [InlineData("HRESULT M([In] WIDE* a)", "[PreserveSig] int M(in Packed a)", "passed")]
    // The sizes of pointers can have different results.
    [InlineData("HRESULT M([In] LINK* a)", "[PreserveSig] int M(in Link a)", "failed", "parameter[0].layout", "sequential(pack=8, size=0, bytes=16, align=8)[0:pointer-sized, 8:i4]", "sequential(pack=8, size=0, bytes=8, align=4)[0:i4, 4:i4]",
        "The struct has 8 bytes in the code, and 16 in Windows. This is so for pointers of eight bytes. If the code is not for them, select a platform with --platform.")]
    [InlineData("HRESULT M([In] LINK* a)", "[PreserveSig] int M(in Halves a)", "incomplete", "parameter[0].layout", "sequential(pack=8, size=0, bytes=8, align=4)[0:pointer-sized, 4:i4]", "sequential(pack=8, size=0, bytes=8, align=4)[0:pointer-sized, 4:u2, 6:u2]",
        "At byte 4, Windows has a number of 4 bytes, and the code has a number of 2 bytes.")]
    // The padding at the end hides that a field is missing.
    [InlineData("HRESULT M([In] TWO* a)", "[PreserveSig] int M(in Short a)", "incomplete", "parameter[0].layout", "sequential(pack=8, size=0, bytes=16, align=8)[0:i8, 8:i4, 12:i4]", "sequential(pack=8, size=0, bytes=16, align=8)[0:i8, 8:i4]", "At byte 12, Windows has a number of 4 bytes, and the code has no field.")]
    // Only the struct that states its offsets can leave something out, and not the one around it.
    [InlineData("HRESULT M([In] TAGGED* a)", "[PreserveSig] int M(in Tagged a)", "incomplete", "parameter[0].layout", "sequential(pack=8, size=0, bytes=16, align=8)[0:u2, 2:u2, 4:u2, 6:u2, 8:i8]",
        "sequential(pack=8, size=0, bytes=16, align=8)[0:u2, 8:explicit(pack=8, size=0, bytes=8, align=8)[0:i8]]", "At byte 2, Windows has a number of 2 bytes, and the code has no field.")]
    [InlineData("HRESULT M([In] PROPERTYKEY* a)", "[PreserveSig] int M(in Key a)", "passed")]
    [InlineData("HRESULT M([In] Guid* a)", "[PreserveSig] int M(in Guid a)", "passed")]
    [InlineData("HRESULT M([In] Guid* a)", "[PreserveSig] int M(Guid a)", "failed", "parameter[0]", "Guid*", "Guid")]
    [InlineData("HRESULT M([In] Guid a)", "[PreserveSig] int M(Guid a)", "passed")]
    [InlineData("HRESULT M([In] LIST* a)", "[PreserveSig] int M(in Items a)", "passed")]
    [InlineData("HRESULT M([In] LIST* a)", "[PreserveSig] int M(in Point a)", "failed", "parameter[0].layout", "sequential(pack=8, size=0, bytes=20, align=4)[0:i4, 4:i4, 8:u2, 10:u1, 12:pointer-sized, 16:pointer-sized]", "sequential(pack=8, size=0, bytes=8, align=4)[0:i4, 4:i4]")]
    public void A_struct_needs_the_same_bytes(string native, string managed, string result, string? property = null,
        string? expected = null, string? actual = null, string? reason = null) =>
        Compare(native, managed, result, property, expected, actual, reason, types: "[StructLayout(LayoutKind.Explicit)] public struct Exact { [FieldOffset(0)] public long Number; } public struct Tagged { public ushort Type; public Exact Content; } public struct Items { public int Count; public Kind Kind; public ushort Letter; public byte Flag; public IntPtr Owner; public IntPtr Callback; }");

    // What the fields are for does not show in the layout, and the runtime refuses some of them.
    [Theory(Timeout = 600000)]
    [InlineData("HRESULT M([In] CLASS* a)", "[PreserveSig] int M(in Class a)", "passed")]
    [InlineData("HRESULT M([In] CLASS* a)", "[PreserveSig] int M(in WrongClass a)", "failed", "parameter[0].layout[8]", "WNDPROC", "WrongProcedure", "Windows calls the function with StdCall, and the code says Cdecl.")]
    [InlineData("HRESULT M([In] CLASS* a)", "[PreserveSig] int M(in AnsiClass a)", "failed", "parameter[0].layout[16]", "PWSTR", "PSTR", "In a struct, string becomes PSTR unless CharSet or MarshalAs says otherwise.")]
    [InlineData("HRESULT M([In] BLOB* a)", "[PreserveSig] int M(in Blob a)", "failed", "parameter[0].layout[8]", "byte*", "SAFEARRAY*", "In a struct, byte[] becomes SAFEARRAY* unless MarshalAs says otherwise.")]
    [InlineData("HRESULT M([In] BLOB* a)", "[PreserveSig] int M(in WithBuilder a)", "failed", "parameter[0].layout", "sequential(pack=8, size=0, bytes=8, align=4)[0:u4, 4:pointer-sized]", null,
        ".NET cannot hand over WithBuilder because of its field WithBuilder.Data. The runtime does not accept a StringBuilder in a struct.")]
    // A COM object hands out text that the caller has to release, and .NET does so.
    [InlineData("HRESULT M([Out] CLASS* a)", "[PreserveSig] int M(out Class a)", "passed")]
    [InlineData("HRESULT M([In] RECORDS* a)", "[PreserveSig] int M(in Records a)", "incomplete", "parameter[0].layout[0]", "RECORDA*", "Record*",
        "The metadata has RECORDA here, and the code fits RECORDW. The metadata often names the one for ANSI text, also where Windows takes RECORDW.")]
    [InlineData("HRESULT M([Out] HELD* a)", "[PreserveSig] int M(out Held a)", "failed", "parameter[0]", "HELD*", "Held*", "The runtime cannot make an object for the handle that Windows puts into Held.")]
    [InlineData("HRESULT M([Out] HANDLE* a)", "[PreserveSig] int M(out SafeHandle a)", "failed", "parameter[0]", "HANDLE*", "SafeHandle*", "SafeHandle is abstract, so the runtime cannot make one of a handle that it gets.")]
    public void The_fields_of_a_struct_count_as_well(string native, string managed, string result, string? property = null, string? expected = null, string? actual = null, string? reason = null) =>
        Compare(native, managed, result, property, expected, actual, reason, Old, """
            public delegate int Procedure(int message); [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate int WrongProcedure(int message);
            public struct Class { public uint Style; public Procedure Function; [MarshalAs(UnmanagedType.LPWStr)] public string Name; } public struct WrongClass { public uint Style; public WrongProcedure Function; public IntPtr Name; }
            public struct AnsiClass { public uint Style; public IntPtr Function; public string Name; } public struct Blob { public uint Size; public byte[] Data; } public struct WithBuilder { public uint Size; public System.Text.StringBuilder Data; }
            public class Window : SafeHandle { public Window() : base(default, true) { } public override bool IsInvalid => false; protected override bool ReleaseHandle() => true; } public struct Held { public Window Handle; }
            public unsafe struct Record { public Record* Next; public char* Name; } public unsafe struct Records { public Record* First; }
            """);

    // Two interfaces can differ only in their text, and then the letter says which one it is.
    [Theory(Timeout = 600000)]
    [InlineData("IWidget", "incomplete")]
    [InlineData("IWidgetA", "passed")]
    public void The_letter_of_an_interface_says_which_text_it_takes(string name, string result)
    {
        Win32PInvoke.Evidence evidence = Check($"{name} : IUnknown {{ HRESULT M([In] RECORDA* a);", "[PreserveSig] int M(in Record a);", types: "public unsafe struct Record { public Record* Next; public sbyte* Name; }",
            metadataType: "Windows.Win32.Com." + name);
        Assert.True(result == evidence.Result, string.Join(Environment.NewLine, evidence.Properties.Select(found => found.ToString()).Prepend(evidence.Problem ?? "")));
    }

    // The compiler knows the fields of a struct, whatever else the project lacks.
    [Theory(Timeout = 600000)]
    [InlineData("struct Mine { public byte Kind; public Part Content; public uint Tail; } [StructLayout(LayoutKind.Explicit)] public struct Part { [FieldOffset(0)] public long Number; [FieldOffset(0)] public int Half; }", "passed")]
    [InlineData("struct Mine { public byte Kind; public long Content; public uint Tail; public static int Count; public const int Limit = 1; }", "passed")]
    [InlineData("struct Mine { public byte Kind { get; set; } public long Content { get; set; } public uint Tail { get; set; } }", "passed")]
    [InlineData("record struct Mine(byte Kind, long Content, uint Tail);", "passed")]
    [InlineData("struct Mine { public uint Tail; public long Content; public byte Kind; }", "failed")]
    [InlineData("[StructLayout(LayoutKind.Sequential, Pack = 1)] public struct Mine { public byte Kind; public long Content; public uint Tail; }", "failed")]
    [InlineData("[StructLayout(LayoutKind.Sequential, Size = 32)] public struct Mine { public byte Kind; public long Content; public uint Tail; }", "failed")]
    [InlineData("[StructLayout(LayoutKind.Explicit)] public struct Mine { [FieldOffset(0)] public byte Kind; [FieldOffset(8)] public long Content; [FieldOffset(16)] public uint Tail; }", "passed")]
    [InlineData("[StructLayout(LayoutKind.Explicit)] public struct Mine { [FieldOffset(0)] public byte Kind; [FieldOffset(8)] public double Content; [FieldOffset(16)] public uint Tail; }", "incomplete")]
    // A struct that states its size or its offsets can leave a field out. Any other one may have forgotten it.
    [InlineData("[StructLayout(LayoutKind.Explicit, Size = 24)] public struct Mine { [FieldOffset(0)] public byte Kind; [FieldOffset(8)] public long Content; }", "passed", true, "The code does not name every field that Windows has.")]
    [InlineData("[StructLayout(LayoutKind.Explicit)] public struct Mine { [FieldOffset(8)] public long Content; [FieldOffset(16)] public uint Tail; }", "passed", true, "The code does not name every field that Windows has.")]
    [InlineData("[StructLayout(LayoutKind.Sequential, Size = 24)] public struct Mine { public byte Kind; public long Content; }", "passed", true, "The code does not name every field that Windows has.")]
    [InlineData("struct Mine { public Part Content; public uint Tail; } [StructLayout(LayoutKind.Explicit, Size = 16)] public struct Part { [FieldOffset(8)] public long Number; }", "passed", true, "The code does not name every field that Windows has.")]
    [InlineData("struct Mine { public byte Kind; public Part Content; } [StructLayout(LayoutKind.Explicit, Size = 16)] public struct Part { [FieldOffset(0)] public long Number; }", "passed", true, "The code does not name every field that Windows has.")]
    [InlineData("struct Mine { public Part Content; } [StructLayout(LayoutKind.Explicit, Size = 24)] public struct Part { [FieldOffset(0)] public byte Kind; [FieldOffset(8)] public long Number; }", "passed", true, "The code does not name every field that Windows has.")]
    [InlineData("struct Mine { public long First; public Part Content; } [StructLayout(LayoutKind.Explicit, Size = 16)] public struct Part { [FieldOffset(0)] public long Number; [FieldOffset(8)] public uint Tail; }", "incomplete")]
    [InlineData("struct Mine { public byte Kind; public byte Padding; public long Content; public uint Tail; }", "incomplete")]
    [InlineData("struct Mine { public long Content; public long Second; public uint Tail; }", "incomplete")]
    // In a union, nobody says which field is meant. Outside of one, half a number is never right.
    [InlineData("[StructLayout(LayoutKind.Explicit, Size = 24)] public struct Mine { [FieldOffset(0)] public byte Kind; [FieldOffset(8)] public short Content; [FieldOffset(16)] public uint Tail; }", "incomplete", true,
        "At byte 8, Windows has a number of 8 bytes, and the code has a number of 2 bytes.")]
    [InlineData("[StructLayout(LayoutKind.Explicit, Size = 24)] public struct Mine { [FieldOffset(0)] public byte Kind; [FieldOffset(8)] public long Content; [FieldOffset(16)] public ushort Tail; }", "failed", true,
        "At byte 16, Windows has a number of 4 bytes, and the code has a number of 2 bytes.")]
    [InlineData("[StructLayout(LayoutKind.Explicit)] public struct Mine { [FieldOffset(0)] public byte Kind; [FieldOffset(4)] public long Content; [FieldOffset(12)] public uint Tail; }", "failed")]
    // Generated code hands a struct over as it is, whatever MarshalAs says.
    [InlineData("struct Mine { public byte Kind; public long Content; [MarshalAs(UnmanagedType.U4)] public uint Tail; }", "passed")]
    [InlineData("struct Mine { public byte Kind; public long Content; public string Tail; }", "incomplete", false)]
    [InlineData("struct Mine { public byte Kind; public long Content; public uint Tail; public event Action Changed; }", "incomplete", false)]
    [InlineData("unsafe struct Mine { public fixed byte Kind[8]; public long Content; public uint Tail; }", "incomplete")]
    [InlineData("struct Mine { public Four Kind; public long Content; public uint Tail; } [System.Runtime.CompilerServices.InlineArray(4)] public struct Four { byte first; }", "incomplete")]
    [InlineData("partial struct Mine { public byte Kind; public long Content; } public partial struct Mine { public uint Tail; }", "incomplete", false)]
    public void The_layout_of_a_struct_is_read_from_the_code(string declaration, string result, bool isKnown = true, string? note = null)
    {
        Win32PInvoke.Evidence evidence = Check("IWidget : IUnknown { HRESULT M([In] MIXED* a);", "[PreserveSig] int M(ref Mine a);", types: declaration.StartsWith('[') ? declaration : "public " + declaration);
        Win32PInvoke.Property layout = Assert.Single(evidence.Properties, property => property.Name == "slot[3].M.parameter[0].layout");
        Assert.Equal((result, result, isKnown), (evidence.Result, layout.Result, layout.Actual is not null));
        if (result == "passed" || note is not null)
            Assert.Equal(note, layout.Reason);
    }

    // Nobody knows the order that .NET chooses, and the runtime does not hand over such a struct.
    [Theory(Timeout = 600000)]
    [InlineData(Generated, "incomplete", ".NET orders the fields of Mine by itself.")]
    [InlineData(Old, "failed", ".NET orders the fields of Mine by itself, so it cannot hand over the struct.")]
    public void NET_can_order_the_fields_by_itself(string form, string result, string reason) =>
        AssertProperty(Check("IWidget : IUnknown { HRESULT M([In] MIXED* a);", "[PreserveSig] int M(ref Mine a);", form, types: "[StructLayout(LayoutKind.Auto)] public struct Mine { public byte Kind; public long Content; public uint Tail; }"),
            "slot[3].M.parameter[0]", "MIXED*", "Mine*", reason, result);

    [Theory(Timeout = 600000)]
    [InlineData("X86", "int", "incomplete")]
    [InlineData("X86", "long", "failed")]
    [InlineData("x64", "int", "failed")]
    [InlineData("x64", "long", "incomplete")]
    [InlineData("ARM64", "IntPtr", "passed")]
    public void The_platform_decides_what_can_hold_a_pointer(string platform, string type, string result) =>
        Assert.Equal(result, Check("IWidget : IUnknown { HRESULT M([In] HWND a);", $"[PreserveSig] int M({type} a);", platform: platform).Result);

    private const string Three = "IWidget : IUnknown { HRESULT First([In] int a); HRESULT Second([In] uint* a); HRESULT Third();";

    [Theory(Timeout = 600000)]
    [InlineData("void First(int a); void Second(in uint a); void Third();", "passed")]
    [InlineData("void Second(in uint a); void First(int a); void Third();", "failed", "slot[3]", "First", "Second", "Windows has Second in slot 4.")]
    [InlineData("void First(int a); void Third();", "failed", "slot[4]", "Second", "Third", "Windows has Third in slot 5.")]
    [InlineData("void First(int a); void Second(in uint a); void Third(); void Fourth();", "failed", "slot[6]", null, "Fourth", "IWidget ends with slot 5.")]
    // Windows can have more methods, but only as long as nothing in C# implements the interface.
    [InlineData("void First(int a); void Second(in uint a);", "passed", "lastSlot", "5", "4", "The code ends with slot 4, and Windows has methods up to slot 5. That is fine as long as no C# class implements the interface.")]
    [InlineData("void First(int a); void Second(in uint a);", "failed", "lastSlot", "5", "4", "Probe.Mine implements the interface, so Windows can call every method.",
        "[GeneratedComClass] public partial class Mine : IWidget { public void First(int a) { } public void Second(in uint a) { } }")]
    [InlineData("void First(int a); void Second(in uint a);", "failed", "lastSlot", "5", "4", "Probe.Outer.Mine implements the interface, so Windows can call every method.",
        "public partial class Outer { [GeneratedComClass] partial class Mine : IWidget { public void First(int a) { } public void Second(in uint a) { } } }")]
    // Without the attribute, the class has no table, so Windows cannot call it.
    [InlineData("void First(int a); void Second(in uint a);", "passed", "lastSlot", "5", "4", null,
        "public class Mine : IWidget { public void First(int a) { } public void Second(in uint a) { } }")]
    [InlineData("void First(int a); void Second(in uint a); void Third();", "passed", "lastSlot", "5", "5", null,
        "[GeneratedComClass] public partial class Mine : IWidget { public void First(int a) { } public void Second(in uint a) { } public void Third() { } }")]
    // A name that Windows does not have can be fine, or it only fills the slot. A person can say what it stands for.
    [InlineData("void Begin(int a);", "incomplete", "slot[3]", "First", "Begin", "Windows does not know this name. If First is meant, name it in members.")]
    [InlineData("void Reserved1(); void Second(in uint a);", "incomplete", "slot[3]", "First", "Reserved1",
        "Windows does not know this name, and First has another signature. A method that only fills the slot is fine, as long as nobody calls it.")]
    [InlineData("void First(int a); void First(in uint a);", "incomplete", "slot[4]", "Second", "First", "Windows does not know this name. If Second is meant, name it in members.")]
    [InlineData("void First(int a); void Second(in uint a); static int Helper() => 1; sealed int Another() => 2; void Third();", "passed", "slot[5]", "Third", "Third")]
    public void The_order_of_the_methods_counts(string managed, string result, string? property = null, string? expected = null, string? actual = null,
        string? reason = null, string types = "")
    {
        Win32PInvoke.Evidence evidence = Check(Three, managed, types: types);
        Assert.Equal(result, evidence.Result);
        if (property is not null)
            AssertProperty(evidence, property, expected, actual, reason, result);
        // A method in the wrong slot is another one, so its parameters say nothing.
        Assert.True(result != "failed" || property!.Length > "slot[0]".Length || !evidence.Properties.Any(found => found.Name.StartsWith(property + ".", StringComparison.Ordinal)));
    }

    [Theory(Timeout = 600000)]
    [InlineData("void Begin(int a);", "Begin", "First", "passed")]
    [InlineData("void Begin(long a);", "Begin", "First", "failed", "slot[3].Begin.parameter[0]", "int", "long")]
    [InlineData("void Begin(int a);", "Begin", "Second", "failed", "slot[3]", "First", "Begin", "Windows has Second in slot 4.")]
    [InlineData("void Begin(int a);", "Begin", "Start", "incomplete", "slot[3]", "First", "Begin", "The entry names Start, but Windows has no such method.")]
    [InlineData("void First(int a);", "Begin", "First", "incomplete", "member.Begin", "First", null, "The interface has no method with this name.")]
    public void An_entry_can_name_methods_that_are_called_differently(string managed, string member, string native, string result,
        string? property = null, string? expected = null, string? actual = null, string? reason = null)
    {
        Win32PInvoke.Evidence evidence = Check(Three, managed, members: new() { [member] = native });
        Assert.Equal(result, evidence.Result);
        if (property is not null)
            AssertProperty(evidence, property, expected, actual, reason, result);
    }

    // Windows calls the accessors of a property get_ and put_, and can use one name for several methods.
    [Theory(Timeout = 600000)]
    [InlineData("int GetCount(); void SetCount(int value); void Draw(int a); void Draw(uint a, uint b);", Generated, "passed")]
    [InlineData("int get_Count(); void put_Count(int value); void Draw(int a); void Draw(uint a, uint b);", Generated, "passed")]
    [InlineData("int Count { get; set; } void Draw(int a); void Draw(uint a, uint b);", Old, "passed")]
    [InlineData("int Count { set; get; } void Draw(int a);", Old, "failed", "slot[3]", "get_Count", "set_Count")]
    [InlineData("int GetCount(); void SetCount(int value); void Draw(uint a, uint b); void Draw(int a);", Generated, "failed", "slot[5].Draw.parameterCount", "1", "2")]
    [InlineData("int GetCount(); void SetCount(int value); void Draw(int a); void Draw2(uint a, uint b);", Generated, "incomplete", "slot[6]", "Draw", "Draw2")]
    [InlineData("int GetCount(); void Draw(int a); void Draw(uint a, uint b);", Generated, "failed", "slot[4]", "put_Count", "Draw")]
    [InlineData("int GetCount(); void SetCount(int value); void Draw(int a); void Draw(uint a, uint b); void SetOwner(IntPtr a);", Generated, "passed")]
    [InlineData("int GetCount(); void SetCount(int value); void Draw(int a); void Draw(uint a, uint b); void GetOwner(IntPtr a);", Generated, "incomplete", "slot[7]", "putref_Owner", "GetOwner")]
    [InlineData("int GetCount(); void SetCount(int value); void Draw(int a); void Draw(uint a, uint b); void putref_Owner(IntPtr a);", Generated, "passed")]
    [InlineData("int GetCount(); void SetCount(int value); void Draw(int a); void Draw(uint a, uint b); void put_Owner(IntPtr a);", Generated, "incomplete", "slot[7]", "putref_Owner", "put_Owner")]
    public void Accessors_and_overloads_are_methods_like_any_other(string managed, string form, string result, string? property = null, string? expected = null, string? actual = null)
    {
        Win32PInvoke.Evidence evidence = Check("IWidget : IUnknown { HRESULT get_Count([Out] int* a); HRESULT put_Count([In] int a); HRESULT Draw([In] int a); HRESULT Draw([In] uint a, [In] uint b); HRESULT putref_Owner([In] IUnknown a);", managed, form);
        Assert.Equal(result, evidence.Result);
        if (property is not null)
            AssertProperty(evidence, property, expected, actual, null, result);
    }

    // The source generator puts the methods of a base in front. With ComImport, an interface has to repeat them.
    [Theory(Timeout = 600000)]
    [InlineData(Generated, " : IBase", "void Own();", "public partial interface IBase { void Nothing(); }", "passed")]
    [InlineData(Generated, "", "void Nothing(); void Own();", "public partial interface IBase { void Nothing(); }", "passed")]
    [InlineData(Generated, " : IBase, IDisposable", "void Own();", "public partial interface IBase { void Nothing(); }", "passed")]
    [InlineData(Generated, " : IBase", "void Nothing(); void Own();", "public partial interface IBase { void Nothing(); }", "failed", "slot[4]", "Own", "Nothing", "Windows has Nothing in slot 3.")]
    [InlineData(Generated, " : IBase", "void Own();", "public partial interface IBase { }", "failed", "slot[3]", "Nothing", "Own", "Windows has Own in slot 4.")]
    [InlineData(Generated, "", "void Own();", "public partial interface IBase { void Nothing(); }", "failed", "slot[3]", "Nothing", "Own", "Windows has Own in slot 4.")]
    [InlineData(Old, " : IBase", "new void Nothing(); void Own();", "public interface IBase { void Nothing(); }", "passed")]
    [InlineData(Old, " : IBase", "void Own();", "public interface IBase { void Nothing(); }", "failed", "slot[3]", "Nothing", "Own", "Windows has Own in slot 4.")]
    [InlineData(Generated, " : IBase, IStranger", "void Own();", "public partial interface IBase { void Nothing(); }", "failed")]
    public void The_methods_of_a_base_come_first(string form, string bases, string managed, string parent, string result,
        string? property = null, string? expected = null, string? actual = null, string? reason = null)
    {
        Win32PInvoke.Evidence evidence = Check("IWidget : IOther { HRESULT Own();", managed, form, bases,
            $"[{form}, Guid(\"00000005-0000-0000-0000-000000000000\")] {parent}");
        Assert.Equal(result, evidence.Result);
        bool isFromSeveral = bases.Contains("IStranger");
        Assert.Equal(isFromSeveral ? "The interface is derived from several others." : null, evidence.Problem);
        if (isFromSeveral)
            Assert.Equal(["IBase passed", "IStranger failed"], evidence.Properties.Where(found => found.Name == "base").Select(found => $"{found.Actual} {found.Result}"));
        else if (property is not null)
            AssertProperty(evidence, property, expected, actual, reason, result);
        else if (bases.Length != 0)
            AssertProperty(evidence, "base", "IOther", "IBase", null, "passed");
    }

    [Theory(Timeout = 600000)]
    [InlineData("00000005-0000-0000-0000-000000000000", "passed")]
    [InlineData("00000000-0000-0000-c000-000000000046", "passed")]
    [InlineData("00000007-0000-0000-0000-000000000000", "failed")]
    [InlineData("00000099-0000-0000-0000-000000000000", "failed")]
    public void A_base_needs_the_ID_of_one_in_Windows(string id, string result)
    {
        Win32PInvoke.Evidence evidence = Check("IWidget : IOther { HRESULT Own();", "void Own();", bases: " : IBase",
            types: $"[GeneratedComInterface, Guid(\"{id}\")] public partial interface IBase {{ void Nothing(); }}");
        Assert.Equal(result, evidence.Result);
        AssertProperty(evidence, "base", "IOther", "IBase", null, result);
    }

    // The methods of a base come first, so without the base, the slots are open. ComImport does not need it.
    [Theory(Timeout = 600000)]
    [InlineData(Generated, " : IMissing", "")]
    [InlineData(Generated, " : IBase", "[GeneratedComInterface, Guid(\"00000005-0000-0000-0000-000000000000\")] public partial interface IBase : IMissing { void Nothing(); }")]
    [InlineData(Old, " : IMissing", "")]
    public void A_base_that_HAIRS_does_not_find_leaves_the_slots_open(string form, string bases, string types)
    {
        const string reason = "It reads the source files of the project, but no packages and no generated code.";
        Win32PInvoke.Evidence evidence = Check("IWidget : IOther { HRESULT Own();", form == Generated ? "void Own();" : "void Nothing(); void Own();", form, bases, types);
        Assert.Equal(("incomplete", form == Generated ? "HAIRS does not find the base IMissing, so it cannot tell the slots. " + reason : null), (evidence.Result, evidence.Problem));
        if (types.Length == 0)
            AssertProperty(evidence, "base", "IOther", "IMissing", "HAIRS does not find the type IMissing. " + reason, "incomplete");
        Assert.Equal(form == Old, evidence.Properties.Any(property => property is { Name: "slot[4]", Result: "passed" }));
    }

    // With ComImport, a base moves no slot. It only says that the object has this interface as well.
    [Theory(Timeout = 600000)]
    [InlineData(Old, "incomplete", "With ComImport, a base only says that the object has this interface as well, and the metadata does not say so.")]
    [InlineData(Generated, "failed", null)]
    public void A_base_that_Windows_does_not_have_counts_for_the_slots(string form, string result, string? reason)
    {
        Win32PInvoke.Evidence evidence = Check("IWidget : IUnknown { HRESULT Own();", "void Own();", form, " : IBase", $"[{form}, Guid(\"00000007-0000-0000-0000-000000000000\")] public partial interface IBase {{ }}");
        AssertProperty(evidence, "base", "IUnknown", "IBase", reason, result);
        Assert.Equal(reason, evidence.Properties.Single(property => property.Name == "base").Reason);
    }

    // An interface that stands for a class has the ID of its base.
    [Theory(Timeout = 600000)]
    [InlineData(Widget, "passed")]
    [InlineData("00000007-0000-0000-0000-000000000000", "incomplete")]
    public void An_interface_for_a_class_has_the_ID_of_its_base(string id, string result)
    {
        Win32PInvoke.Evidence evidence = Check("IWidget : IUnknown { HRESULT Own();", $"[ComImport, CoClass(typeof(object)), Guid(\"{Widget}\")] public interface IWidget : IReal {{ }}", form: null,
            types: $"[{Old}, Guid(\"{id}\")] public interface IReal {{ void Own(); }}");
        AssertProperty(evidence, "base", "IUnknown", "IReal", null, result);
    }

    // The name comes first, so the output has to say whose ID the code has.
    [Theory(Timeout = 600000)]
    [InlineData("00000005-0000-0000-0000-000000000000", "This is the ID of Windows.Win32.Com.IOther.")]
    [InlineData("0000000c-0000-0000-0000-000000000000", "This is the ID of Windows.Win32.Com.IFirst and Windows.Win32.Com.ISecond.")]
    [InlineData("00000099-0000-0000-0000-000000000000", null)]
    public void A_wrong_ID_can_belong_to_another_interface(string id, string? reason)
    {
        Win32PInvoke.Evidence evidence = Check("IWidget : IUnknown { HRESULT Own();", $"[GeneratedComInterface, Guid(\"{id}\")] public partial interface IWidget {{ void Own(); }}", form: null);
        AssertProperty(evidence, "id", Widget, id, reason, "failed");
        Assert.Equal(reason, evidence.Properties.Single(property => property.Name == "id").Reason);
    }

    private const string Implements = "Probe.Mine implements the interface, so Windows can call every method.", CanImplement = "Probe.Mine implements the interface. If Windows gets such an object, it can call every method.";

    // Windows calls a class that implements the interface. Then what went in comes out, and nothing may be missing.
    [Theory(Timeout = 600000)]
    [InlineData(Old, "HRESULT M([In] PWSTR a)", "void M(string a)", "incomplete", "parameter[0]", "PWSTR", "BSTR",
        "What .NET gets as a BSTR has to be one. " + CanImplement + " With ComImport, string becomes BSTR unless MarshalAs says otherwise.")]
    [InlineData(Generated, "HRESULT M([In] PWSTR a)", "void M([MarshalAs(UnmanagedType.BStr)] string a)", "failed", "parameter[0]", "PWSTR", "BSTR", "What .NET gets as a BSTR has to be one. " + Implements)]
    [InlineData(Old, "HRESULT M([In] PWSTR a)", "void M([MarshalAs(UnmanagedType.LPWStr)] string a)", "passed")]
    [InlineData(Old, "HRESULT M([Out] PWSTR* a)", "void M([MarshalAs(UnmanagedType.LPWStr)] out string a)", "passed")]
    [InlineData(Generated, "HRESULT M([In] IOther a)", "void M(IDerived a)", "incomplete", "parameter[0]", "IOther*", "IDerived*", "Windows hands over an object with IOther. It may not have IDerived. " + Implements)]
    [InlineData(Generated, "HRESULT M([In] IDerived a)", "void M(IOther a)", "incomplete", "parameter[0]", "IDerived*", "IOther*", "Windows needs IDerived, and the code only says IOther.")]
    [InlineData(Generated, "HRESULT M([In] IOther a)", "void M(IOther a)", "passed")]
    [InlineData(Generated, "HRESULT M([In] uint a)", "void M()", "failed", "parameterCount", "1", "0")]
    [InlineData(Old, "HRESULT M([In] uint a)", "void M()", "incomplete", "parameterCount", "1", "0", CanImplement)]
    [InlineData(Old, "HRESULT First([In] uint a)", "void M()", "incomplete", null, "First", "M", "Windows does not know this name, and First has another signature. " + CanImplement)]
    [InlineData(Generated, "HRESULT First([In] uint a)", "void M()", "failed", null, "First", "M", "Windows does not know this name, and First has another signature. " + Implements)]
    [InlineData(Generated, "HRESULT First([In] uint a)", "void M(uint a)", "incomplete", null, "First", "M", "Windows does not know this name. If First is meant, name it in members.")]
    // The runtime cannot know how long an array from Windows is, and then takes a single element.
    [InlineData(Old, "HRESULT M([Out, MemorySize(BytesParamIndex = 1)] void* a, [In] uint b)", "void M([Out, MarshalAs(UnmanagedType.LPArray)] byte[] a, uint b)", "incomplete", "parameter[0].length", "parameter[1]", null,
        "MarshalAs does not say how many elements there are, so C# gets only the first one. " + CanImplement)]
    [InlineData(Old, "HRESULT M([Out, MemorySize(BytesParamIndex = 1)] void* a, [In] uint b)", "void M([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] byte[] a, uint b)", "passed")]
    [InlineData(Old, "HRESULT M([Out, MemorySize(BytesParamIndex = 1)] void* a, [In] uint b)", "void M([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] int[] a, uint b)", "incomplete", "parameter[0].length", "parameter[1]", "parameter[1]",
        "Windows counts bytes in parameter[1], and .NET counts elements. " + CanImplement)]
    [InlineData(Generated, "HRESULT M([In, NativeArrayInfo(CountParamIndex = 1)] uint* a, [In] uint b, [In] uint c)", "void M([MarshalUsing(CountElementName = \"c\")] uint[] a, uint b, uint c)",
        "failed", "parameter[0].length", "parameter[1]", "parameter[2]", "Windows counts in parameter[1], but the code names parameter[2]. " + Implements)]
    [InlineData(Generated, "HRESULT M([In, NativeArrayInfo(CountParamIndex = 1)] uint* a, [In] uint b, [In] uint c)", "void M([MarshalUsing(CountElementName = \"b\")] uint[] a, uint b, uint c)", "passed")]
    [InlineData(Generated, "HRESULT M([In, NativeArrayInfo(CountParamIndex = 1)] uint* a, [In] uint b)", "void M([MarshalUsing(ConstantElementCount = 4)] uint[] a, uint b)", "passed")]
    [InlineData(Old, "HRESULT M([Out, MemorySize(BytesParamIndex = 1)] void* a, [In] uint b)", "void M([Out, MarshalAs(UnmanagedType.LPArray, SizeConst = 8)] byte[] a, uint b)", "passed")]
    [InlineData(Old, "HRESULT M([In, NativeArrayInfo(CountFieldName = \"x\", CountConst = 3, CountParamIndex = 1)] uint* a, [In] uint b, [In] uint c)", "void M([MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] uint[] a, uint b, uint c)",
        "failed", "parameter[0].length", "parameter[1]", "parameter[2]", "Windows counts in parameter[1], but the code names parameter[2]. " + CanImplement)]
    [InlineData(Old, "HRESULT M([In, NativeArrayInfo(CountParamIndex = 1)] uint* a, [In] uint b)", "void M([MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] uint[] a, uint b)", "passed")]
    [InlineData(Old, "POINT M([In, NativeArrayInfo(CountParamIndex = 1)] uint* a, [In] uint b)", "[PreserveSig] void M(out Point p, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] uint[] a, uint b)", "passed")]
    [InlineData(Old, "HRESULT M([In] uint* a, [In] uint b)", "void M([MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] uint[] a, uint b)", "passed")]
    // C# can hand over a SafeHandle, but not get one this way.
    [InlineData(Old, "HRESULT M([In] HANDLE a)", "void M(Microsoft.Win32.SafeHandles.SafeWaitHandle a)", "incomplete", "parameter[0]", "HANDLE", "SafeWaitHandle",
        "Windows calls the method, and there .NET cannot make or return an object for a handle. " + CanImplement)]
    public void Windows_calls_a_class_that_implements_the_interface(string form, string native, string managed, string result,
        string? property = null, string? expected = null, string? actual = null, string? reason = null)
    {
        string body = System.Text.RegularExpressions.Regex.Replace(managed, @"\[[^\]]*\]\s", "");
        string implementer = $"{(form == Generated ? "[GeneratedComClass] " : "")}public partial class Mine : IWidget {{ public {body} => throw new Exception(); }}";
        Win32PInvoke.Evidence evidence = Check($"IWidget : IUnknown {{ {native};", managed + ";", form, types: implementer);
        Assert.True(result == evidence.Result, string.Join(Environment.NewLine, evidence.Properties.Select(found => found.ToString()).Prepend(evidence.Problem ?? "")));
        if (expected is not null)
            AssertProperty(evidence, property is null ? "slot[3]" : "slot[3].M." + property, expected, actual, reason, result);
    }

    // A class with GeneratedComClass is for Windows. Any other one with the interface can also be for C# only.
    [Theory(Timeout = 600000)]
    [InlineData(Old, "", null)]
    [InlineData(Old, "public class Mine : IWidget { public void M(string a) { } }", CanImplement)]
    [InlineData(Old, "public struct Mine : IWidget { public void M(string a) { } }", CanImplement)]
    [InlineData(Old, "public interface IMore : IWidget { } public class Mine : IMore { public void M(string a) { } }", CanImplement)]
    [InlineData(Old, "[ComImport, Guid(\"00000099-0000-0000-0000-000000000000\")] public class Mine : IWidget { public virtual extern void M(string a); }", null)]
    [InlineData(Old, "[ComImport, Guid(\"00000099-0000-0000-0000-000000000000\")] public class Theirs : IWidget { public virtual extern void M(string a); } public class Mine : Theirs { }", null)]
    [InlineData("", "[GeneratedComClass] public partial class Mine : IWidget { public void M(string a) { } }", Implements)]
    [InlineData("", "public class Base : IWidget { public void M(string a) { } } [GeneratedComClass] public partial class Mine : Base { }", Implements)]
    [InlineData("", "public class Base<T> : IWidget { public void M(string a) { } } [GeneratedComClass] public partial class Mine : Base<int> { }", Implements)]
    [InlineData("", "[GeneratedComClass] public partial class Mine { } public partial class Mine : IWidget { public void M(string a) { } }", Implements)]
    [InlineData("", "public partial class Mine : IWidget { public void M(string a) { } }", null)]
    [InlineData("(Options = ComInterfaceOptions.ManagedObjectWrapper)", "[GeneratedComClass] public partial class Mine : IWidget { public void M(string a) { } }", Implements)]
    [InlineData("(Options = ComInterfaceOptions.ComObjectWrapper)", "[GeneratedComClass] public partial class Mine : IWidget { public void M(string a) { } }", null)]
    public void Only_a_class_that_Windows_can_reach_is_called(string form, string types, string? reason)
    {
        Win32PInvoke.Evidence evidence = Check("IWidget : IUnknown { HRESULT M([In] PWSTR a);", form == Old ? "void M(string a);" : "void M([MarshalAs(UnmanagedType.BStr)] string a);", form == Old ? Old : Generated + form, types: types);
        AssertProperty(evidence, "slot[3].M.parameter[0]", "PWSTR", "BSTR", (reason is null ? "Windows can read a BSTR like any other text, as long as it does not keep or release it." : "What .NET gets as a BSTR has to be one. " + reason) +
            (form == Old ? " With ComImport, string becomes BSTR unless MarshalAs says otherwise." : ""), reason == Implements ? "failed" : "incomplete");
    }

    // The table of an interface for IDispatch goes on with four methods, and ComImport counts them unless told otherwise.
    [Theory(Timeout = 600000)]
    [InlineData("ComImport", "void Own();", "passed")]
    [InlineData("ComImport, InterfaceType(ComInterfaceType.InterfaceIsDual)", "void Own();", "passed")]
    [InlineData(Old, "void Own();", "failed")]
    [InlineData(Old, "void _VtblGap1_4(); void Own();", "passed")]
    [InlineData(Old, "void _VtblGap1_3(); void Own();", "failed")]
    [InlineData(Old, "void GetTypeInfoCount(out uint a); void GetTypeInfo(uint a); void _VtblGap(); void Invoke(int a); void Own();", "passed")]
    [InlineData("ComImport, InterfaceType(ComInterfaceType.InterfaceIsIDispatch)", "void Own();", "incomplete", "HAIRS compares only the methods of InterfaceIsIUnknown and InterfaceIsDual.")]
    [InlineData("ComImport, InterfaceType((short)1)", "void _VtblGap1_4(); void Own();", "passed")]
    [InlineData("GeneratedComInterface, InterfaceType(ComInterfaceType.InterfaceIsDual)", "void Own();", "incomplete", "HAIRS compares only the methods of InterfaceIsIUnknown and InterfaceIsDual.")]
    [InlineData("GeneratedComInterface, InterfaceType(ComInterfaceType.InterfaceIsIUnknown)", "void Own();", "failed")]
    [InlineData("ComImport, InterfaceType(Names.Kind)", "void _VtblGap1_4(); void Own();", "incomplete", "HAIRS does not find Names.Kind in the attribute InterfaceType, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    // The generator does not know gaps.
    [InlineData(Generated, "void _VtblGap1_4(); void Own();", "failed")]
    public void The_kind_of_an_interface_decides_where_its_methods_begin(string form, string managed, string result, string? problem = null)
    {
        Win32PInvoke.Evidence evidence = Check("IWidget : IDispatch { HRESULT Own();", managed, form);
        Assert.Equal((result, problem), (evidence.Result, evidence.Problem));
    }

    [Theory(Timeout = 600000)]
    [InlineData("[GeneratedComInterface, Guid(\"" + Widget + "\")] public partial interface IWidget { void Own(); }", "passed", null)]
    [InlineData("[GeneratedComInterface, Guid(\"{" + Widget + "}\")] public partial interface IWidget { void Own(); }", "passed", null)]
    [InlineData("[GeneratedComInterface, Guid(\"00000001-0002-0003-0405-060708090a0c\")] public partial interface IWidget { void Own(); }", "failed", null)]
    [InlineData("[GeneratedComInterface] public partial interface IWidget { void Own(); }", "incomplete", null)]
    [InlineData("[GeneratedComInterface, Guid(Names.Id)] public partial interface IWidget { void Own(); }", "incomplete", null)]
    // The ID counts, even if the methods cannot be compared.
    [InlineData("[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIDispatch), Guid(\"" + Widget + "\")] public interface IWidget { void Own(); }", "incomplete", "HAIRS compares only the methods of InterfaceIsIUnknown and InterfaceIsDual.")]
    [InlineData("[ComImport, InterfaceType(ComInterfaceType.InterfaceIsIDispatch), Guid(\"00000001-0002-0003-0405-060708090a0c\")] public interface IWidget { void Own(); }", "failed", "HAIRS compares only the methods of InterfaceIsIUnknown and InterfaceIsDual.")]
    [InlineData("[ComImport, GeneratedComInterface, Guid(\"" + Widget + "\")] public partial interface IWidget { void Own(); }", "incomplete", "Only an interface with either GeneratedComInterface or ComImport can be compared.")]
    [InlineData("[Guid(\"" + Widget + "\")] public interface IWidget { void Own(); }", "incomplete", "Only an interface with either GeneratedComInterface or ComImport can be compared.")]
    [InlineData("[GeneratedComInterface, Guid(\"" + Widget + "\")] public partial interface IWidget { void Own(); } public partial interface IWidget { void Else(); }", "incomplete", "The methods are in several parts of the interface, so their order is open.")]
    [InlineData("[GeneratedComInterface, Guid(\"" + Widget + "\")] public partial interface IWidget { void Own(); } public partial interface IWidget { }", "passed", null)]
    public void The_ID_and_the_attributes_have_to_fit(string declaration, string result, string? problem)
    {
        Win32PInvoke.Evidence evidence = Check("IWidget : IUnknown { HRESULT Own();", declaration, form: null);
        Assert.Equal((result, problem), (evidence.Result, evidence.Problem));
        if (problem?.StartsWith("Only an interface", StringComparison.Ordinal) != true)
        {
            Win32PInvoke.Property id = evidence.Properties.Single(property => property.Name == "id");
            Assert.Equal((result == "incomplete" && problem is not null ? "passed" : result, declaration.Contains("Names.Id") ? "HAIRS does not find Names.Id in the attribute Guid. It reads the source files of the project, but no packages and no generated code."
                : declaration.Contains("Guid(") ? null : "The interface has no Guid attribute."), (id.Result, id.Reason));
        }
    }

    [Theory(Timeout = 600000)]
    [InlineData("Windows.Win32.Com.INoId", "void Quiet();", "incomplete", null)]
    [InlineData("Windows.Win32.Com.IMissing", "void Quiet();", "incomplete", "The metadata does not have the interface Windows.Win32.Com.IMissing with all of its bases.")]
    [InlineData("Windows.Win32.Foundation.POINT", "void Quiet();", "incomplete", "The metadata does not have the interface Windows.Win32.Foundation.POINT with all of its bases.")]
    public void An_entry_needs_an_interface_in_the_metadata(string type, string managed, string result, string? problem)
    {
        Win32PInvoke.Evidence evidence = Check("IWidget : IUnknown { HRESULT Own();", managed, metadataType: type);
        Assert.Equal((result, problem), (evidence.Result, evidence.Problem));
        if (problem is null)
            Assert.Equal("The metadata has no ID for INoId.", evidence.Properties.Single(property => property.Name == "id").Reason);
    }

    private const string Notify = "IWidget : IUnknown { HRESULT Notify([In] BSTR name, [In] uint count); HRESULT Finish();";
    private const string NotifyWithId = "IWidget : IUnknown { HRESULT Notify([In] BSTR name, [In] uint count); HRESULT Finish([In] Guid* id);";

    [Fact(Timeout = 600000)]
    public void A_wrong_interface_fails_the_check()
    {
        using var project = new TemporaryComponent();
        JsonObject check = Verify(project, Interface("void Finish(); void Notify([MarshalAs(UnmanagedType.BStr)] string name, uint count);"), Entry(project), tier: 2);
        Assert.Equal("failed", Single(check)["result"]!.GetValue<string>());
        var run = project.Run("check", "--root", project.Root);
        Assert.Equal(1, run.Exit);
        Assert.Contains("  Constants.cs: Probe.IWidget [win32-com-interface] failed (contradicts its reference)", run.Output);
        Assert.Contains("    slot[3]: failed (expected Notify, found Finish). Windows has Finish in slot 4.", run.Output);
        Assert.Contains("J12 Probe.IWidget contradicts its approved reference (Test specification 1, IWidget): slot[3] is Finish, and the reference says Notify " +
            "(Windows has Finish in slot 4); slot[4] is Notify, and the reference says Finish (Windows has Notify in slot 3). Correct the declaration", run.Output);
    }

    // A person reviews each method on its own, so the report says which slot it is in. What a compiled result depends on is there too.
    [Fact(Timeout = 600000)]
    public void The_report_connects_the_methods_with_their_slots()
    {
        using var project = new TemporaryComponent();
        JsonNode result = Single(Verify(project, Interface("void Notify([MarshalAs(UnmanagedType.BStr)] string name, uint count); void Finish();"), Entry(project), tier: 2));
        Assert.Equal("passed", result["result"]!.GetValue<string>());
        // A person has to look at it, even if it matches.
        Assert.True(result["humanReviewRequired"]!.GetValue<bool>());
        Assert.Equal(["Probe.IWidget.Notify(string, uint) 3", "Probe.IWidget.Finish() 4"],
            result["win32"]!["slots"]!.AsArray().Select(slot => $"{slot!["subject"]} {slot["slot"]}"));
        Assert.Equal("Constants.cs", result["win32"]!["layoutInputs"]!["sources"]![0]!["file"]!.GetValue<string>());
        Assert.Contains("[win32-com-interface] passed (human review path)", project.Run("check", "--root", project.Root).Output);
    }

    [Fact(Timeout = 600000)]
    public void The_review_wizard_shows_the_result_for_the_interface_and_for_each_method()
    {
        using var project = new TemporaryComponent();
        Verify(project, Interface("[PreserveSig] int Notify([MarshalAs(UnmanagedType.LPWStr)] string name, int count);"), Entry(project), tier: 2);
        Assert.Equal(0, Wizard(project, "--prepare").Exit);
        string output = Wizard(project, "--review", "d\nPilotReviewer\n\nd\n\nd\n\n").Output;
        string[] questions = output.Split("Reference check: ");
        Assert.Equal(3, questions.Length);
        Assert.StartsWith("failed (Test specification 1, IWidget)", questions[1]);
        Assert.Contains("  Matches: id, slot[3], slot[3].Notify.return, slot[3].Notify.parameter[1], lastSlot", questions[1]);
        Assert.Contains("  lastSlot: The code ends with slot 3, and Windows has methods up to slot 4. That is fine as long as no C# class implements the interface.", questions[1]);
        Assert.StartsWith("failed (Test specification 1, IWidget, slot 3)", questions[2]);
        Assert.Contains("  Matches: slot[3], slot[3].Notify.return, slot[3].Notify.parameter[1]", questions[2]);
        Assert.DoesNotContain("  lastSlot:", questions[2]);
        Assert.All(questions[1..], question => Assert.Contains("  slot[3].Notify.parameter[0]: failed (expected BSTR, found PWSTR)", question));
        Assert.All(questions[1..], question => Assert.Contains("  Other type, same storage: slot[3].Notify.parameter[1] (int for uint)", question));
    }

    [Fact(Timeout = 600000)]
    public void A_method_can_match_although_the_interface_does_not()
    {
        using var project = new TemporaryComponent();
        Verify(project, Interface("void Notify([MarshalAs(UnmanagedType.BStr)] string name, uint count); void Finish();").Replace(Widget, "00000001-0002-0003-0405-060708090a0c"), Entry(project), tier: 2);
        Assert.Equal(0, Wizard(project, "--prepare").Exit);
        string[] questions = Wizard(project, "--review", "d\nPilotReviewer\n\nd\n\nd\n\nd\n\n").Output.Split("Reference check: ");
        Assert.Equal(["failed (Test specification 1, IWidget)", "passed (Test specification 1, IWidget, slot 3)", "passed (Test specification 1, IWidget, slot 4)"],
            questions[1..].Select(question => question.ReplaceLineEndings("\n").Split('\n')[0]));
    }

    [Fact(Timeout = 600000)]
    public void Interfaces_without_a_reference_are_listed()
    {
        using var project = new TemporaryComponent();
        string source = Interface("void Notify([MarshalAs(UnmanagedType.BStr)] string name, uint count);").Replace("IWidget", "IOther") +
            $"    {Pending}\npublic interface IPlain {{ }}\n    {Pending}\n[System.Runtime.InteropServices.ComImport, Guid(\"{Widget}\")]\npublic interface IWidget {{ }}\n";
        JsonObject check = Verify(project, source, Entry(project), tier: 2);
        Assert.Equal(["Probe.IOther interface"], check["deterministicVerification"]!["withoutReference"]!.AsArray().Select(item => $"{item!["subject"]} {item["kind"]}"));
        Assert.Contains("  Without a reference: 0 imports, 1 COM interface and 0 constants", project.Run("check", "--root", project.Root).Output);
    }

    // The selected build decides what a type in a signature is, wherever that is declared.
    [Theory(Timeout = 600000)]
    [InlineData("#if DEBUG\npublic enum Count : uint { }\n#else\npublic enum Count : ushort { }\n#endif\n", "Count", null, "incomplete")]
    [InlineData("#if DEBUG\npublic enum Count : uint { }\n#else\npublic enum Count : ushort { }\n#endif\n", "Count", "Debug", "passed")]
    [InlineData("#if DEBUG\npublic enum Count : uint { }\n#else\npublic enum Count : ushort { }\n#endif\n", "Count", "Release", "failed")]
    [InlineData("public struct Count { public uint Value;\n#if DEBUG\n    public uint More;\n#endif\n}\n", "Count", null, "incomplete")]
    [InlineData("public struct Count { public uint Value;\n#if DEBUG\n    public uint More;\n#endif\n}\n", "Count", "Release", "passed")]
    [InlineData("#if DEBUG\npublic enum Unused { }\n#endif\n", "uint", null, "passed")]
    [InlineData("#if DEBUG\npublic struct Unused { public int Value; }\n#else\npublic struct Unused { public long Value; }\n#endif\n", "uint", null, "passed")]
    public void A_type_can_depend_on_the_build(string declaration, string type, string? configuration, string result)
    {
        using var project = new TemporaryComponent();
        project.Write("Types.cs", "namespace Probe;\n" + declaration);
        Verify(project, Interface($"[PreserveSig] int Notify(IntPtr name, {type} count); [PreserveSig] int Finish(in Guid id);"), Entry(project, NotifyWithId), tier: 2);
        string output = project.Run(["check", "--root", project.Root, .. configuration is null ? [] : new[] { "--configuration", configuration }]).Output;
        Assert.Contains($"Probe.IWidget [win32-com-interface] {result}", output);
        Assert.Equal(result == "incomplete", output.Contains("    The code depends on the configuration. Select one with --configuration."));
    }

    private const string Listens = "{ public void Notify(string name, uint count) { } }";
    private const string AppProject = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup><ProjectReference Include=\"../Probe.csproj\" /></ItemGroup></Project>";

    // Another project can have the class. If HAIRS cannot tell whether it has the interface, somebody has to hear of it.
    [Theory(Timeout = 600000)]
    [InlineData("class Listener : Probe.IWidget " + Listens, null, "Listener implements the interface. If Windows gets such an object, it can call every method.")]
    [InlineData("class Listener { Probe.IWidget widget; }", null, null)]
    [InlineData("#if DEBUG\nclass Listener : Probe.IWidget " + Listens + "\n#endif\n", null, "The code depends on the configuration. Select one with --configuration.")]
    [InlineData("#if DEBUG\nclass Listener : Probe.IWidget " + Listens + "\n#endif\n", "Debug", "Listener implements the interface. If Windows gets such an object, it can call every method.")]
    [InlineData("#if DEBUG\nclass Listener : Probe.IWidget " + Listens + "\n#endif\n", "Release", null)]
    [InlineData("class Listener\n#if DEBUG\n: Probe.IWidget\n#endif\n" + Listens, null, "The code depends on the configuration. Select one with --configuration.")]
    [InlineData("#if DEBUG\n[System.Obsolete]\n#endif\nclass Listener : Probe.IWidget " + Listens, null, "Listener implements the interface. If Windows gets such an object, it can call every method.")]
    [InlineData("#if DEBUG\nclass Listener { Probe.IWidget widget; }\n#endif\n", null, null)]
    // The name of the interface does not have to be there.
    [InlineData("using Alias = Probe.IWidget;\n#if DEBUG\nclass Listener : Alias " + Listens + "\n#endif\n", null, "The code depends on the configuration. Select one with --configuration.")]
    [InlineData("interface IMore : Probe.IWidget { }\n#if DEBUG\nclass Listener : IMore " + Listens + "\n#endif\n", null, "The code depends on the configuration. Select one with --configuration.")]
    // It can also be the name of another interface.
    [InlineData("interface IWidget { } class Listener : IWidget " + Listens, null, null)]
    [InlineData("class Listener : Probe.IWidget " + Listens, null, "HAIRS cannot tell whether Listener in App/Listener.cs implements the interface. It does not find the type IWidget there.", "<ProjectReference Include=\"../Probe.csproj\" />", "")]
    [InlineData("interface IWidget { }\n#if DEBUG\nclass Listener : Missing.IWidget " + Listens + "\n#endif\n", null, null, "<ProjectReference Include=\"../Probe.csproj\" />", "")]
    [InlineData("interface IWidget { } class Listener : Missing.IWidget " + Listens, null, null, "<ProjectReference Include=\"../Probe.csproj\" />", "")]
    [InlineData("interface IWidget { }\n#if DEBUG\nclass Listener : Probe.IWidget " + Listens + "\n#endif\n", null, "The code depends on the configuration. Select one with --configuration.")]
    // HAIRS has to understand the project file, but not what an item says about a file.
    [InlineData("class Listener : Probe.IWidget " + Listens, null, "HAIRS cannot tell whether Listener in App/Listener.cs implements the interface. In project 'App/App.csproj', 'App/App.csproj' could not be evaluated: Compile Include (uncaptured source) = Missing.cs.",
        "</ItemGroup>", "<Compile Include=\"Missing.cs\" /></ItemGroup>")]
    [InlineData("class Listener : Probe.IWidget " + Listens, null, "Listener implements the interface. If Windows gets such an object, it can call every method.", "</ItemGroup>", "<Compile Update=\"Listener.cs\"><DependentUpon>Form.cs</DependentUpon></Compile></ItemGroup>")]
    [InlineData("class Listener : Probe.IWidget " + Listens, null, null, "</ItemGroup>", "<Compile Remove=\"Listener.cs\" /></ItemGroup>")]
    public void A_class_in_another_project_can_implement_the_interface(string source, string? configuration, string? reason, string from = "", string to = "")
    {
        using var project = new TemporaryComponent();
        Verify(project, Interface("void Notify([MarshalAs(UnmanagedType.BStr)] string name, uint count);").Replace("GeneratedComInterface", Old), Entry(project), tier: 2);
        AssertEnd(project, source, configuration, reason is null ? "passed" : "incomplete", reason, from.Length == 0 ? AppProject : AppProject.Replace(from, to));
    }

    // HAIRS does not see the internal types of another project, even if that allows it, and no attribute without its using.
    [Theory(Timeout = 600000)]
    [InlineData("using System.Runtime.InteropServices.Marshalling;\n[GeneratedComClass] partial class Listener : Probe.IWidget " + Listens, "public", "failed", "Listener implements the interface, so Windows can call every method.")]
    [InlineData("using System.Runtime.InteropServices.Marshalling;\n[GeneratedComClass] partial class Listener : Probe.IWidget " + Listens + "\n#if DEBUG\nclass Another : Probe.IWidget " + Listens + "\n#endif\n", "public", "failed",
        "Listener implements the interface, so Windows can call every method.")]
    [InlineData("using System.Runtime.InteropServices.Marshalling;\n[GeneratedComClass] partial class Listener : Probe.IWidget " + Listens, "internal", "incomplete",
        "HAIRS cannot tell whether Listener in App/Listener.cs implements the interface. It does not find the type IWidget there.")]
    [InlineData("[GeneratedComClass] partial class Listener : Probe.IWidget " + Listens, "public", "incomplete",
        "HAIRS cannot tell whether Listener in App/Listener.cs implements the interface. It does not find the attribute GeneratedComClass there.")]
    [InlineData("partial class Listener : Probe.IWidget " + Listens, "public", "passed", null)]
    public void A_class_can_hide_from_HAIRS(string source, string access, string result, string? reason)
    {
        using var project = new TemporaryComponent();
        project.Write("Friends.cs", "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"App\")]");
        Verify(project, Interface("void Notify([MarshalAs(UnmanagedType.BStr)] string name, uint count);").Replace("public partial", access + " partial"), Entry(project), tier: 2);
        AssertEnd(project, source, null, result, reason, AppProject);
    }

    // HAIRS reads a file as part of a single project, but another one in the same folder can compile it.
    [Theory(Timeout = 600000)]
    [InlineData("Second.csproj", "incomplete", "HAIRS cannot tell whether Listener in Listener.cs implements the interface. It reads the file as part of Probe.csproj, which leaves it out.")]
    [InlineData("App/App.csproj", "passed", null)]
    public void Two_projects_in_a_folder_can_share_a_file(string second, string result, string? reason)
    {
        using var project = new TemporaryComponent();
        project.Write("Listener.cs", "class Listener : Probe.IWidget " + Listens);
        Verify(project, Interface("void Notify([MarshalAs(UnmanagedType.BStr)] string name, uint count);").Replace("GeneratedComInterface", Old), Entry(project), tier: 2);
        project.Write("Probe.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup><Compile Remove=\"Listener.cs;App/**\" /></ItemGroup></Project>");
        project.Write(second, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        project.Write("hairs.config.json", project.Read("hairs.config.json").Replace("[\"Probe.csproj\"]", $"[\"Probe.csproj\", \"{second}\"]"));
        string output = project.Run("check", "--root", project.Root).Output;
        Assert.Contains($"Probe.IWidget [win32-com-interface] {result}", output);
        if (reason is not null)
            Assert.Contains($"    lastSlot: {result} (expected 4, found 3). {reason}", output);
    }

    // What HAIRS cannot tell about a class of the same project comes before what it cannot tell about any other one.
    [Fact(Timeout = 600000)]
    public void The_nearest_class_is_the_one_that_counts()
    {
        using var project = new TemporaryComponent();
        project.Write("Inner.cs", "namespace Probe;\n#if DEBUG\nclass Inner : IWidget " + Listens + "\n#endif\n");
        Verify(project, Interface("void Notify([MarshalAs(UnmanagedType.BStr)] string name, uint count);").Replace("GeneratedComInterface", Old), Entry(project), tier: 2);
        AssertEnd(project, "class Listener : Probe.IWidget " + Listens, null, "incomplete", "The code depends on the configuration. Select one with --configuration.",
            AppProject.Replace("<ProjectReference Include=\"../Probe.csproj\" />", ""));
    }

    private static void AssertEnd(TemporaryComponent project, string source, string? configuration, string result, string? reason, string app)
    {
        project.Write("Probe.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup><Compile Remove=\"App/**\" /></ItemGroup></Project>");
        project.Write("App/App.csproj", app);
        project.Write("App/Listener.cs", source);
        project.Write("hairs.config.json", project.Read("hairs.config.json").Replace("[\"Probe.csproj\"]", "[\"Probe.csproj\", \"App/App.csproj\"]"));
        string output = project.Run(["check", "--root", project.Root, .. configuration is null ? [] : new[] { "--configuration", configuration }]).Output;
        Assert.Contains($"Probe.IWidget [win32-com-interface] {result}", output);
        if (reason is not null)
            Assert.Contains($"    lastSlot: {result} (expected 4, found 3). {reason}", output);
    }

    // If nobody knows whether there is such a class, a difference that only matters for one is not certain.
    [Theory(Timeout = 600000)]
    [InlineData(null, "incomplete (expected PWSTR, found BSTR). What .NET gets as a BSTR has to be one. The code depends on the configuration. Select one with --configuration. With ComImport, string becomes BSTR unless MarshalAs says otherwise.")]
    [InlineData("Debug", "incomplete (expected PWSTR, found BSTR). What .NET gets as a BSTR has to be one. Probe.Listener implements the interface. If Windows gets such an object, it can call every method. With ComImport, string becomes BSTR unless MarshalAs says otherwise.")]
    [InlineData("Release", "incomplete (expected PWSTR, found BSTR). Windows can read a BSTR like any other text, as long as it does not keep or release it. With ComImport, string becomes BSTR unless MarshalAs says otherwise.")]
    public void The_build_decides_whether_Windows_calls_a_class(string? configuration, string result)
    {
        using var project = new TemporaryComponent();
        project.Write("Listener.cs", "namespace Probe;\n#if DEBUG\nclass Listener : IWidget { public void Notify(string name) { } }\n#endif\n");
        Verify(project, Interface("void Notify(string name);").Replace("GeneratedComInterface", Old), Entry(project, "IWidget : IUnknown { HRESULT Notify([In] PWSTR name);"), tier: 2);
        Assert.Contains("    slot[3].Notify.parameter[0]: " + result, project.Run(["check", "--root", project.Root, .. configuration is null ? [] : new[] { "--configuration", configuration }]).Output);
    }

    // The bases of a base decide on the slots as well.
    [Theory(Timeout = 600000)]
    [InlineData(null, "incomplete")]
    [InlineData("Debug", "failed")]
    [InlineData("Release", "passed")]
    public void A_base_of_a_base_can_depend_on_the_build(string? configuration, string result)
    {
        using var project = new TemporaryComponent();
        project.Write("Bases.cs", """
            using System.Runtime.InteropServices;
            using System.Runtime.InteropServices.Marshalling;
            namespace Probe;
            [GeneratedComInterface, Guid("00000005-0000-0000-0000-000000000000")] public partial interface IFar {
            #if !DEBUG
                void Nothing();
            #endif
            }
            [GeneratedComInterface, Guid("00000006-0000-0000-0000-000000000000")] public partial interface INear : IFar { void More(); }
            """);
        Verify(project, Interface("void Own();").Replace("interface IWidget", "interface IWidget : INear"), Entry(project, "IWidget : IDerived { HRESULT Own();"), tier: 2);
        string output = project.Run(["check", "--root", project.Root, .. configuration is null ? [] : new[] { "--configuration", configuration }]).Output;
        Assert.Contains($"Probe.IWidget [win32-com-interface] {result}", output);
        Assert.Equal(result == "incomplete", output.Contains("    The code depends on the configuration. Select one with --configuration."));
    }

    // An attribute that the compiler does not find changes what .NET does, and the project file can have the using for it.
    [Theory(Timeout = 600000)]
    [InlineData("<Using Include=\"System.Runtime.InteropServices\" />", "passed")]
    [InlineData("<Using Include=\"System.Runtime.InteropServices\" Condition=\"'$(Nothing)' == 'x'\" />", "incomplete")]
    [InlineData("<Using Include=\"System.Runtime.InteropServices\" /><Using Remove=\"System.Runtime.InteropServices\" />", "incomplete")]
    [InlineData("<Using Include=\"System.Runtime.InteropServices.PreserveSigAttribute\" Alias=\"PreserveSig\" /><Using Include=\"System.Runtime.InteropServices.GuidAttribute\" Alias=\"Guid\" />", "passed")]
    [InlineData("<Using Include=\"Missing.Package\" />", "incomplete")]
    [InlineData("", "incomplete")]
    public void The_usings_of_the_project_file_count(string items, string result)
    {
        using var project = new TemporaryComponent();
        Verify(project, Interface("[PreserveSig] int Notify(nint name, uint count);").Replace("using System;\nusing System.Runtime.InteropServices;\n", ""), Entry(project), tier: 2);
        project.Write("Probe.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup>{items}</ItemGroup></Project>");
        string output = project.Run("check", "--root", project.Root).Output;
        Assert.Contains($"Probe.IWidget [win32-com-interface] {result}", output);
        Assert.Equal(result == "incomplete", output.Contains(
            "    HAIRS does not find the attribute PreserveSig, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code."));
    }

    // The attributes of a struct and of its fields count as well, wherever it is declared.
    [Theory(Timeout = 600000)]
    [InlineData("using System.Runtime.InteropServices;\nnamespace Probe; [StructLayout(LayoutKind.Sequential, Size = 8)] public struct Count { public uint Value; }", "failed")]
    [InlineData("namespace Probe; [StructLayout(LayoutKind.Sequential, Size = 8)] public struct Count { public uint Value; }", "incomplete")]
    [InlineData("namespace Probe; public struct Count { [MarshalAs(UnmanagedType.U8)] public uint Value; }", "incomplete")]
    [InlineData("namespace Probe; public struct Count { [Missing] public uint Value; }", "passed")]
    public void An_attribute_of_a_struct_can_be_missing(string types, string result)
    {
        using var project = new TemporaryComponent();
        project.Write("Types.cs", types);
        Verify(project, Interface("[PreserveSig] int Notify(IntPtr name, Count count);"), Entry(project), tier: 2);
        string output = project.Run("check", "--root", project.Root).Output;
        Assert.Contains($"Probe.IWidget [win32-com-interface] {result}", output);
        Assert.Equal(result == "incomplete", output.Contains("    slot[3].Notify.parameter[1]: incomplete (expected uint, found Count). HAIRS does not find "));
    }

    // A project can be for one platform only.
    [Theory(Timeout = 600000)]
    [InlineData("", null, "failed")]
    [InlineData("<PlatformTarget>x86</PlatformTarget>", null, "incomplete")]
    [InlineData("<PlatformTarget>x86</PlatformTarget>", "x64", "incomplete")]
    [InlineData("<PlatformTarget>AnyCPU</PlatformTarget>", null, "failed")]
    [InlineData("<PlatformTarget>AnyCPU</PlatformTarget>", "x86", "incomplete")]
    [InlineData("<PlatformTarget>ARM64</PlatformTarget>", null, "failed")]
    [InlineData("<RuntimeIdentifier>win-x86</RuntimeIdentifier>", null, "incomplete")]
    [InlineData("<RuntimeIdentifier>win-x86</RuntimeIdentifier>", "x64", "failed")]
    [InlineData("<RuntimeIdentifier>win</RuntimeIdentifier>", null, "failed")]
    public void The_project_can_name_the_platform(string property, string? platform, string result)
    {
        using var project = new TemporaryComponent();
        Verify(project, Interface("[PreserveSig] int Notify(int name, uint count);"), Entry(project), tier: 2);
        project.Write("Probe.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework>{property}</PropertyGroup></Project>");
        Assert.Contains($"Probe.IWidget [win32-com-interface] {result}", project.Run(["check", "--root", project.Root, .. platform is null ? [] : new[] { "--platform", platform }]).Output);
    }

    // The reference assemblies of .NET leave out the ID of such an interface, and the fields of such a struct have no order there.
    [Theory(Timeout = 600000)]
    [InlineData(null)]
    [InlineData("net10.0")]
    [InlineData("net10.0-windows")]
    public void The_COM_types_of_NET_do_not_depend_on_the_framework(string? framework)
    {
        using var project = new TemporaryComponent();
        Verify(project, Interface("[PreserveSig] int Notify(System.Runtime.InteropServices.ComTypes.IStream stream, out System.Runtime.InteropServices.ComTypes.FILETIME time);").Replace("GeneratedComInterface", Old),
            Entry(project, "IWidget : IUnknown { HRESULT Notify([In] IStream stream, [Out] FILETIME* time);"), tier: 2);
        Assert.Contains("Probe.IWidget [win32-com-interface] passed", project.Run(["check", "--root", project.Root, .. framework is null ? [] : new[] { "--target-framework", framework }]).Output);
    }

    // The SDK adds some usings to every file, unless a project does not want them. Without a framework, only a part of it is there.
    [Theory(Timeout = 600000)]
    [InlineData("<ImplicitUsings>enable</ImplicitUsings>", null, "passed")]
    [InlineData("<ImplicitUsings>True</ImplicitUsings>", "net10.0", "passed")]
    [InlineData("<ImplicitUsings>disable</ImplicitUsings>", null, "incomplete")]
    [InlineData("", "net10.0", "incomplete")]
    public void The_usings_of_the_SDK_count(string property, string? framework, string result)
    {
        using var project = new TemporaryComponent();
        Verify(project, Interface("[PreserveSig] int Notify(IntPtr name, uint count);").Replace("using System;\n", ""), Entry(project), tier: 2);
        project.Write("Probe.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework>{property}</PropertyGroup></Project>");
        string output = project.Run(["check", "--root", project.Root, .. framework is null ? [] : new[] { "--target-framework", framework }]).Output;
        Assert.Contains($"Probe.IWidget [win32-com-interface] {result}", output);
        Assert.Equal(result == "incomplete", output.Contains("found IntPtr). HAIRS does not find the type IntPtr. It reads the source files of the project, but no packages and no generated code."));
    }

    // Whoever writes a property that is not compared must not believe that it is.
    [Theory(Timeout = 600000)]
    [InlineData("\"entryPoint\":\"Notify\"")]
    [InlineData("\"member\":\"Notify\"")]
    [InlineData("\"documentation\":{\"file\":\"docs.md\"}")]
    public void An_entry_cannot_state_what_is_not_compared(string property)
    {
        using var project = new TemporaryComponent();
        Verify(project, Interface("void Finish();"), JsonNode.Parse(
            $$"""{"file":"Constants.cs","assembly":"Probe","subject":"Probe.IWidget","scope":"win32-com-interface","locator":"x","win32":{"metadataType":"Windows.Win32.Com.IWidget", {{property}} } }""")!, tier: 2);
        Assert.Contains("Entry 1 of reference.json is incomplete or has an unknown scope.", project.Run("check", "--root", project.Root).Output);
    }

    [Fact(Timeout = 600000)]
    public void An_entry_for_something_else_says_what_is_missing()
    {
        using var project = new TemporaryComponent();
        Verify(project, $"namespace Probe;\n    {Pending}\npublic class IWidget {{ }}\n", Entry(project), tier: 2);
        Assert.Contains("    The file has no interface with this name in the selected build.", project.Run("check", "--root", project.Root).Output);
    }

    // The name comes first, so that a wrong ID contradicts Windows. An interface can also have a name of its own, but only one ID.
    [Theory(Timeout = 600000)]
    [InlineData("IWidget", Widget, "Windows.Win32.Com.IWidget", "passed")]
    [InlineData("IWidget", "00000001-0002-0003-0405-060708090a0c", "Windows.Win32.Com.IWidget", "failed")]
    [InlineData("IWidget", "00000005-0000-0000-0000-000000000000", "Windows.Win32.Com.IWidget", "failed")]
    [InlineData("INotifier", Widget, "Windows.Win32.Com.IWidget", "passed")]
    [InlineData("INotifier", "00000001-0002-0003-0405-060708090a0c", null, null)]
    public void A_draft_finds_an_interface_by_its_name_or_its_ID(string name, string id, string? place, string? result)
    {
        using var project = new TemporaryComponent();
        Verify(project, Interface("void Notify([MarshalAs(UnmanagedType.BStr)] string name, uint count);").Replace("IWidget", name).Replace(Widget, id), Entry(project), tier: 2);
        var draft = project.Run("draft-catalog", "--root", project.Root, "--catalog", "windows.json", "--metadata", "Windows.Win32.winmd", "--metadata-version", "1");
        Assert.Equal(0, draft.Exit);
        if (place is null)
        {
            Assert.Matches($@"^No entry, because Windows does not have the name:\r?\n  Constants\.cs\([0-9]+\): Probe\.{name}\r?\nNothing to add to windows\.json\.\r?\n$", draft.Output);
            return;
        }

        // The policy already has an entry for IWidget, so the draft does not repeat it.
        if (name == "IWidget")
        {
            Assert.Contains("Nothing to add to windows.json.", draft.Output);
            project.Write("reference.json", "{}");
            project.Write("hairs.config.json", project.Read("hairs.config.json").Replace("\"verificationPolicy\": \"verification.json\",", ""));
            draft = project.Run("draft-catalog", "--root", project.Root, "--catalog", "windows.json", "--metadata", "Windows.Win32.winmd", "--metadata-version", "1");
        }

        JsonNode entry = Assert.Single(JsonNode.Parse(project.Read("windows.json"))!["entries"]!.AsArray())!;
        Assert.Equal(("win32-com-interface", place, "{\"metadataType\":\"" + place + "\"}"),
            (entry["scope"]!.GetValue<string>(), entry["locator"]!.GetValue<string>(), entry["win32"]!.ToJsonString()));
        Assert.Contains($"Results of the new entries: {(result == "passed" ? 1 : 0)} passed, {(result == "failed" ? 1 : 0)} failed, 0 incomplete, 0 ambiguous", draft.Output);
    }

    // Windows uses a few names and a few IDs twice.
    [Theory(Timeout = 600000)]
    [InlineData("ITwin", "0000000b-0000-0000-0000-000000000000", "Windows.Win32.Com.ITwin")]
    [InlineData("ITwin", "0000000d-0000-0000-0000-000000000000", "Windows.Win32.Com.Other.ITwin")]
    [InlineData("ITwin", "00000099-0000-0000-0000-000000000000", "?Windows.Win32.Com.ITwin, Windows.Win32.Com.Other.ITwin")]
    [InlineData("ISecond", "0000000c-0000-0000-0000-000000000000", "Windows.Win32.Com.ISecond")]
    [InlineData("IOwnName", "0000000c-0000-0000-0000-000000000000", "?Windows.Win32.Com.IFirst, Windows.Win32.Com.ISecond")]
    // The name of something else does not count, and neither does an ID that HAIRS cannot read.
    [InlineData("POINT", "00000005-0000-0000-0000-000000000000", "Windows.Win32.Com.IOther")]
    [InlineData("IOther", null, "Windows.Win32.Com.IOther")]
    [InlineData("IOwnName", null, null)]
    public void A_draft_leaves_a_choice_to_a_person(string name, string? id, string? place)
    {
        byte[] metadata = MetadataWith(Notify);
        using var component = new TemporaryComponent();
        component.WriteBytes("Windows.Win32.winmd", metadata);
        var declaration = CSharpSyntaxTree.ParseText($"[ComImport, Guid({(id is null ? "Id" : $"\"{id}\"")})] interface {name} {{ }}").GetRoot().DescendantNodes().OfType<InterfaceDeclarationSyntax>().Single();
        using var verifier = new Win32PInvoke(component.Root);
        Win32PInvoke.NamedPlace found = verifier.FindInterface(new("Windows.Win32.winmd", "test", DeterministicVerification.Fingerprint(metadata)), declaration);
        Assert.Equal(place, found.Choices.Count == 0 ? found.Reference?.MetadataType : "?" + string.Join(", ", found.Choices));
    }

    // The same check on the real metadata, with the error that a trial run found in Broiler.Native.
    [Theory(Timeout = 600000)]
    [InlineData("Devices.ImageAcquisition.IWiaTransferCallback", "27d4eaaf-28a6-4ca5-9aab-e678168b9527", "passed")]
    [InlineData("Devices.ImageAcquisition.IWiaTransferCallback", "27d4ea4f-5d06-4095-8e0f-ece2e6e2d24e", "failed")]
    public void The_pinned_metadata_confirms_or_refutes_an_interface(string type, string id, string result)
    {
        string? snapshots = Environment.GetEnvironmentVariable("HAIRS_CLOSEHANDLE_REFERENCE_ROOT");
        Assert.SkipWhen(string.IsNullOrEmpty(snapshots), "Set HAIRS_CLOSEHANDLE_REFERENCE_ROOT to the pinned WinMD and documentation directory.");
        string declaration = $"[GeneratedComInterface, Guid(\"{id}\")] public partial interface IWidget {{ [PreserveSig] int TransferCallback(int flags, IntPtr parameters); " +
            "[PreserveSig] int GetNextStream(int flags, [MarshalAs(UnmanagedType.BStr)] string item, [MarshalAs(UnmanagedType.BStr)] string name, out IntPtr stream); }";
        Assert.Equal(result, Check("", declaration, form: null, metadataType: "Windows.Win32." + type, metadata: File.ReadAllBytes(Path.Combine(snapshots!, "Windows.Win32.winmd"))).Result);
    }

    private static string Interface(string methods) => $"using System;\nusing System.Runtime.InteropServices;\nusing System.Runtime.InteropServices.Marshalling;\nnamespace Probe;\n    {Pending}\n" +
        $"[GeneratedComInterface, Guid(\"{Widget}\")]\npublic partial interface IWidget\n{{\n{string.Concat(methods.Split("; ").Select(method => $"    {Pending}\n    {method.TrimEnd(';')};\n"))}}}\n";

    private static object Entry(TemporaryComponent project, string native = Notify)
    {
        project.WriteBytes("Windows.Win32.winmd", MetadataWith(native));
        return new
        {
            file = "Constants.cs", assembly = "Probe", subject = "Probe.IWidget", scope = "win32-com-interface", locator = "IWidget",
            win32 = new
            {
                metadata = new { file = "Windows.Win32.winmd", version = "test", fingerprint = DeterministicVerification.Fingerprint(MetadataWith(native)) },
                metadataType = "Windows.Win32.Com.IWidget",
            },
        };
    }

    private static void Compare(string native, string managed, string result, string? property, string? expected, string? actual, string? reason,
        string form = Generated, string types = "")
    {
        Win32PInvoke.Evidence evidence = Check($"IWidget : IUnknown {{ {native};", managed + ";", form, types: types);
        Assert.True(result == evidence.Result, string.Join(Environment.NewLine, evidence.Properties.Select(found => found.ToString()).Prepend(evidence.Problem ?? "")));
        if (property is not null)
            AssertProperty(evidence, "slot[3].M." + property, expected, actual, reason, result);
        else
            Assert.All(evidence.Properties, found => Assert.Equal((found.Name, "passed"), (found.Name, found.Result)));
    }

    private static void AssertProperty(Win32PInvoke.Evidence evidence, string name, string? expected, string? actual, string? reason, string result)
    {
        Win32PInvoke.Property property = Assert.Single(evidence.Properties, property => property.Name == name);
        Assert.Equal((result, expected, actual), (property.Result, property.Expected, property.Actual));
        if (reason is not null)
            Assert.Equal(reason, property.Reason);
    }

    /// <param name="native">The interface in the metadata, without the last brace.</param>
    /// <param name="managed">The methods of the C# interface, or the whole declaration without a <paramref name="form"/>.</param>
    private static Win32PInvoke.Evidence Check(string native, string managed, string? form = Generated, string bases = "", string types = "", string? platform = null,
        Dictionary<string, string>? members = null, string metadataType = "Windows.Win32.Com.IWidget", byte[]? metadata = null, string name = "IWidget")
    {
        metadata ??= MetadataWith(native);
        using var component = new TemporaryComponent();
        component.WriteBytes("Windows.Win32.winmd", metadata);
        string source = name != "IWidget" ? managed : Usings + "namespace Probe;\n" + Types + types + "\n" + (form is null ? managed
            : $"[{form}, Guid(\"{Widget}\")]\npublic unsafe {(form.StartsWith(Generated, StringComparison.Ordinal) ? "partial " : "")}interface IWidget{bases} {{ {managed} }}");
        var project = new Win32PInvoke.LayoutProject("Probe.csproj", [("Widget.cs", source, true)]) { ResolveReferences = () => new(null, [], true, new("Release", platform, null)) };
        var reference = new Win32PInvoke.Reference(new("Windows.Win32.winmd", "test", DeterministicVerification.Fingerprint(metadata)), metadataType, null, null, null, members);
        using var verifier = new Win32PInvoke(component.Root);
        return verifier.CheckInterface(project.TreeFor("Widget.cs")!.GetRoot().DescendantNodes().OfType<InterfaceDeclarationSyntax>().First(type => type.Identifier.ValueText == name),
            reference, project, "missing", [project]);
    }

    internal const string Usings = "using System;\nusing System.Runtime.InteropServices;\nusing System.Runtime.InteropServices.Marshalling;\n";

    /// <summary>Metadata in the form of Windows.Win32.winmd, with one more interface. It is read as data and never loaded.</summary>
    internal static byte[] MetadataWith(string native) => Images.GetOrAdd(native, static native =>
    {
        var compilation = CSharpCompilation.Create("Windows.Win32", [CSharpSyntaxTree.ParseText(Sdk.Replace("PLACE", native, StringComparison.Ordinal))],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), MetadataReference.CreateFromFile(System.Reflection.Assembly.Load("System.Runtime.InteropServices").Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        using var buffer = new MemoryStream();
        var emitted = compilation.Emit(buffer);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        return WithArrays(buffer.ToArray());
    });

    // C# has no field with an array inside, as the metadata has them. So the samples have a table of pointers in its place, and
    // this turns its signature into the shorter one of int[1], POINT[1] or char[32]. With a third dimension, it becomes POINT[2],
    // and with a fourth one ushort[3].
    // Nobody reads the bytes that are left.
    private static byte[] WithArrays(byte[] image)
    {
        const byte pointer = 0x0f, table = 0x14, structure = 0x11, character = 0x03, integer = 0x08, half = 0x07;
        int found = 0;
        for (int place = 0; place < image.Length - 12; place++)
        {
            if (image[place] != table || image[place + 1] != pointer || image[place + 2] is not (structure or character or integer or half))
                continue;
            byte element = image[place + 2];
            // The number of a type takes two bytes if it is over 127.
            int end = place + (element != structure ? 3 : image[place + 3] < 0x80 ? 4 : 5);
            byte rank = image[end];
            byte[] shape = [rank, 0, rank, .. new byte[rank]];
            if (rank is not (2 or 3 or 4) || !image.AsSpan(end, shape.Length).SequenceEqual(shape))
                continue;
            image.AsSpan(place + 2, end - place - 2).CopyTo(image.AsSpan(place + 1));
            new byte[] { 1, 1, (byte)(element == character ? 32 : rank - 1), 0, 0, 0 }.CopyTo(image, end - 1);
            found++;
        }

        Assert.InRange(found, 4, 6);
        return image;
    }
}
