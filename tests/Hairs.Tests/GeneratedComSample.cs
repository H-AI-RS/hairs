// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Hairs.Tests;

// The source generator of the SDK makes a table of functions for these interfaces, and HAIRS reads this file as text.
// Win32ComInterfaceTests compares the two.

public enum SampleKind { None }

public enum SampleSmall : ushort { None }

public struct SamplePoint
{
    public double X;
    public double Y;
}

[GeneratedComInterface, Guid("00000005-0000-0000-0000-000000000000")]
public partial interface ISampleOther
{
    void Nothing();
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("00000001-0002-0003-0405-060708090a0b")]
public partial interface ISampleBase
{
    [PreserveSig] int First(int a);
    static int Helper() => 1;
    void Second();
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("00000001-0002-0003-0405-060708090a0c")]
public unsafe partial interface ISample : ISampleBase
{
    [PreserveSig] int Numbers(sbyte a, byte b, short c, ushort d, int e, uint f, long g, ulong h, float i, double j, nint k, nuint l);
    [PreserveSig] int Marked([MarshalAs(UnmanagedType.I2)] short a, [MarshalAs(UnmanagedType.Error)] int b, [MarshalAs(UnmanagedType.SysInt)] nint c);
    [PreserveSig] int Enums(SampleKind a, SampleSmall b, out SampleSmall c);
    [PreserveSig] int References(ref int a, in long b, out byte c, ref readonly uint d);
    [PreserveSig] int Pointers(int* a, void* b, void** c, bool* d, char* e, SamplePoint* f, delegate* unmanaged<int, void> g);
    [PreserveSig] int Truth([MarshalAs(UnmanagedType.Bool)] bool a, [MarshalAs(UnmanagedType.VariantBool)] bool b, [MarshalAs(UnmanagedType.U1)] bool c, [MarshalAs(UnmanagedType.Bool)] out bool d);
    [PreserveSig] int Text(string a, char b, [MarshalAs(UnmanagedType.LPWStr)] out string c, [MarshalAs(UnmanagedType.LPStr)] string d, [MarshalAs(UnmanagedType.LPUTF8Str)] string e);
    [PreserveSig] int Structs(SamplePoint a, in SamplePoint b, Guid c, ref Guid d, ComVariant* e);
    [PreserveSig] int Objects(ISampleOther a, out ISampleOther b, [MarshalAs(UnmanagedType.Interface)] object c);
    [PreserveSig] int Arrays([MarshalUsing(ConstantElementCount = 4)] int[] a, [MarshalAs(UnmanagedType.LPArray, SizeConst = 4), Out] SamplePoint[] b);
    void Nothing();
    int Number(int a);
    string Name();
    SamplePoint Point();
    ISampleOther Other(int a);
    [return: MarshalAs(UnmanagedType.Bool)] bool IsTrue();
    [PreserveSig] void NoResult(int a);
    [PreserveSig] uint Count();
    [PreserveSig] SamplePoint Struct();
    [PreserveSig] void* Raw();
    int WithBody() => 3;
}
