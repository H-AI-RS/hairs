// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Hairs.Tests;

// The source generator of the SDK writes an import for each of these methods, and the runtime lays out these structs. HAIRS reads
// this file as text, and Win32ImportTests compares the two. Nobody calls the methods, and there is no library with this name.

public enum ImportKind { None }

public enum ImportSmall : byte { None }

public struct ImportPoint
{
    public int X;
    public int Y;
}

public sealed class ImportHandle() : SafeHandle(0, true)
{
    public override bool IsInvalid => handle == 0;

    protected override bool ReleaseHandle() => true;
}

internal static unsafe partial class ImportSample
{
    private const string Library = "sample.dll";

    [LibraryImport(Library)] internal static partial int Numbers(sbyte a, byte b, short c, ushort d, int e, uint f, long g, ulong h, float i, double j, nint k, nuint l);
    [LibraryImport(Library)] internal static partial void Enums(ImportKind a, ImportSmall b, out ImportSmall c);
    [LibraryImport(Library)] internal static partial uint References(ref int a, in long b, out byte c, ref readonly uint d, out nint e);
    [LibraryImport(Library)] internal static partial long Pointers(int* a, void* b, void** c, bool* d, char* e, ImportPoint* f, delegate* unmanaged<int, void> g);
    [LibraryImport(Library, SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] internal static partial bool Truth([MarshalAs(UnmanagedType.Bool)] bool a, [MarshalAs(UnmanagedType.VariantBool)] bool b, [MarshalAs(UnmanagedType.U1)] bool c, [MarshalAs(UnmanagedType.Bool)] out bool d);
    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf16)] internal static partial void Wide(string a, char b, ReadOnlySpan<char> c, Span<char> d, [Out] char[] e, out string f, string[] g);
    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)] internal static partial void Narrow(string a, [MarshalAs(UnmanagedType.LPWStr)] string b, [MarshalAs(UnmanagedType.LPStr)] string c);
    [LibraryImport(Library)] internal static partial void Marked([MarshalAs(UnmanagedType.LPWStr)] string a, [MarshalAs(UnmanagedType.U2)] char b, [MarshalUsing(typeof(Utf16StringMarshaller))] string c, [MarshalAs(UnmanagedType.I2)] short d);
    [LibraryImport(Library)] internal static partial ImportPoint Structs(ImportPoint a, in ImportPoint b, out ImportPoint c, Guid d, in Guid e);
    [LibraryImport(Library)] internal static partial void Arrays(int[] a, [Out] ImportPoint[] b, Span<byte> c, ReadOnlySpan<ImportPoint> d, [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.Bool)] bool[] e);
    [LibraryImport(Library)] internal static partial nint Handles(ImportHandle a, out ImportHandle b, [MarshalAs(UnmanagedType.FunctionPtr)] Action c, ImportCallback d);
    [LibraryImport(Library)] internal static partial ImportHandle Opened(ISampleOther a, out ISampleOther b);
    [LibraryImport(Library, EntryPoint = "Renamed")][UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])] internal static partial void Named(int a);

    internal delegate int ImportCallback(int a);
}

/// <summary>Structs as DllImport takes them.</summary>
public static class ImportLayouts
{
    public struct Numbers { public sbyte A; public double B; public short C; public nint D; public byte E; public float F; public ImportSmall G; public ImportKind H; }

    public struct Truth { public byte A; public bool B; [MarshalAs(UnmanagedType.U1)] public bool C; [MarshalAs(UnmanagedType.Bool)] public bool D; [MarshalAs(UnmanagedType.I1)] public bool E; }

    public struct Narrow { public char A; public string B; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 5)] public string C; public char D; [MarshalAs(UnmanagedType.LPWStr)] public string E; public short F; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct Wide { public char A; public string B; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 5)] public string C; public char D; [MarshalAs(UnmanagedType.LPStr)] public string E; public short F; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto, Pack = 2)]
    public struct Packed { public byte A; public long B; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)] public int[] C; public byte D; public Guid E; }

    [StructLayout(LayoutKind.Sequential, Size = 64)]
    public struct Sized { public byte A; public ImportPoint B; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 2)] public ImportPoint[] C; public Action D; public byte E; }

    [StructLayout(LayoutKind.Explicit)]
    public struct Union { [FieldOffset(0)] public int A; [FieldOffset(0)] public long B; [FieldOffset(12)] public short C; [FieldOffset(16)] public ImportPoint D; }

    [InlineArray(3)]
    public struct Row { private ImportPoint first; }

    public struct Inline { public byte A; public Row B; public short C; public string D; }

    public struct Nested { public byte A; public Truth B; public short C; public Wide D; public Union E; public byte F; }

    [StructLayout(LayoutKind.Sequential)]
    public sealed class Reference { public byte A; public string? B; public bool C; public Nested D; }
}
