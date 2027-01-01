// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using Hairs.Cli.Assurance;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Hairs.Tests;

/// <summary>Imported functions compared with the Windows metadata, as the scope win32-pinvoke does.</summary>
public sealed class Win32ImportTests
{
    private const string Generated = "LibraryImport(\"user32.dll\")", Old = "DllImport(\"user32.dll\")";
    private const string Utf16 = "LibraryImport(\"user32.dll\", StringMarshalling = StringMarshalling.Utf16)", Unicode = "DllImport(\"user32.dll\", CharSet = CharSet.Unicode)";

    private const string Types = """
        public enum Kind { A } public enum Small : byte { A }
        public struct Point { public int X; public int Y; } public struct Two<T> { public T First; public T Second; } public struct Both { public Two<bool> Values; }
        public struct Line { public Point From; public Point To; } public struct Uneven { public Point From; public long To; } public struct Tupled { public (int, int) Value; }
        public struct Color { public byte Red; public byte Green; public byte Blue; public byte Unused; }
        public struct Triple { public int A; public int B; public int C; }
        public struct Halves { public ushort A; public ushort B; public uint C; }
        public struct Cut { public int A; public ushort B; }
        public struct Rough { public bool Flag; public int Number; }
        public struct Code { public int Value; }
        public struct Code64 { public long Value; }
        public struct Pieces { public uint Low; public uint High; }
        public struct REGHANDLE { public IntPtr Value; }
        public struct Handle { public IntPtr Value; }
        public struct Security { public int Length; public IntPtr Descriptor; public bool Inherit; }
        public struct RawSecurity { public int Length; public IntPtr Descriptor; public int Inherit; }
        public struct Versioned { public int Size; public uint First; public IntPtr Second; public uint Third; public uint Fourth; public long Fifth; }
        public struct Earlier { public int Size; public uint First; public IntPtr Second; }
        public struct Padded { public int Size; public uint First; public IntPtr Second; public uint Third; }
        public struct Later { public int Size; public uint First; public IntPtr Second; public uint Third; public uint Fourth; public long Fifth; public long Sixth; }
        public struct Wrong { public int Size; public IntPtr First; }
        public struct Flags { public bool First; [MarshalAs(UnmanagedType.U1)] public bool Second; [MarshalAs(UnmanagedType.VariantBool)] public bool Third; [MarshalAs(UnmanagedType.LPWStr)] public string Name; }
        public struct PlainFlags { public bool First; public bool Second; public IntPtr Name; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct Named { public uint Kind; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; }
        public struct AnsiNamed { public uint Kind; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct Letters { public uint Kind; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public char[] Name; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public unsafe struct Fixed { public uint Kind; public fixed char Name[32]; }
        public unsafe struct Raw { public uint Kind; public fixed ushort Name[32]; }
        [InlineArray(32)] public struct Buffer32 { private ushort first; }
        public struct Inline { public uint Kind; public Buffer32 Name; }
        public struct Count { public uint Number; }
        public struct One { public uint Number; public int First; }
        public struct Four { public uint Number; public int First; public int Second; public int Third; public int Fourth; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct Tight { public byte First; public uint Second; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct SwappedTight { public uint Second; public byte First; }
        public struct Loose { public byte First; public uint Second; }
        [StructLayout(LayoutKind.Sequential)] public class Pair { public int X; public int Y; }
        public class Window : SafeHandle { public Window() : base(default, true) { } public override bool IsInvalid => false; protected override bool ReleaseHandle() => true; }
        public abstract class AnyWindow : SafeHandle { protected AnyWindow() : base(default, true) { } }
        public class Known(IntPtr handle) : SafeHandle(handle, true) { public override bool IsInvalid => false; protected override bool ReleaseHandle() => true; }
        public struct Held { public Window Handle; }
        public struct Blob { public int Size; public byte[] Data; }
        public unsafe struct RawBlob { public int Size; public byte* Data; }
        public struct WithBuilder { public int Size; public StringBuilder Data; }
        public struct WithReference { public int Size; public HandleRef Data; }
        public struct WithGeneric { public int Size; public Action<int> Data; }
        public struct WithMarkedGuid { public int Size; [MarshalAs(UnmanagedType.LPStruct)] public Guid Data; }
        public struct WithWindows { public int Size; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 2)] public Window[] Data; }
        public struct WithPairs { public int Size; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 2)] public Pair[] Data; }
        public struct Around { public WithBuilder Inner; }
        [StructLayout(LayoutKind.Explicit)] public struct WithForeign { [FieldOffset(0)] public Foreign Data; [FieldOffset(0)] public IntPtr Raw; }
        [StructLayout(LayoutKind.Explicit)] public struct WithForeignOrNone { [FieldOffset(0)] public Foreign? Data; [FieldOffset(0)] public string Text; }
        public struct Class { public uint Style; public Handler Procedure; [MarshalAs(UnmanagedType.LPWStr)] public string Name; }
        public struct WideClass { public uint Style; public WideHandler Procedure; [MarshalAs(UnmanagedType.LPWStr)] public string Name; }
        public struct AnsiClass { public uint Style; public Handler Procedure; public string Name; }
        public struct RawClass { public uint Style; public IntPtr Procedure; public IntPtr Name; }
        public unsafe struct FastClass { public uint Style; public delegate* unmanaged<int, int> Procedure; public char* Name; }
        public unsafe struct SlowClass { public uint Style; public delegate* unmanaged[Cdecl]<int, int> Procedure; public char* Name; }
        public unsafe struct Node { public Node* Next; public Point* Place; public Guid* Id; }
        public unsafe struct CutNode { public CutNode* Next; public Cut* Place; public IntPtr Id; }
        public struct Owner { [MarshalAs(UnmanagedType.Interface)] public IOtherOld Other; }
        public struct Stranger { [MarshalAs(UnmanagedType.Interface)] public IStrangerOld Other; }
        public struct Cell { public char Letter; public ushort Attributes; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct WideCell { public char Letter; public ushort Attributes; }
        public struct Mouse { public int X; public int Y; public uint Data; public uint Flags; public uint Time; public IntPtr Extra; }
        public struct Input { public uint Type; public Mouse Content; }
        public struct ShortInput { public uint Type; public int X; public int Y; public uint Data; }
        public struct Either { public Handler Procedure; }
        public struct EitherText { [MarshalAs(UnmanagedType.LPWStr)] public string Text; }
        public struct EitherWrong { public WideHandler Procedure; }
        [StructLayout(LayoutKind.Explicit)] public struct EitherWrongs { [FieldOffset(0)] public WideHandler Procedure; [FieldOffset(0)] public string Text; }
        [StructLayout(LayoutKind.Sequential)] public class Half1 { public int X; }
        [StructLayout(LayoutKind.Sequential)] public class FlagsClass { public bool First; [MarshalAs(UnmanagedType.U1)] public bool Second; [MarshalAs(UnmanagedType.VariantBool)] public bool Third; public IntPtr Name; }
        public struct Text { public string Value; }
        public struct RecordA { public IntPtr Next; [MarshalAs(UnmanagedType.LPStr)] public string Name; }
        public unsafe struct RecordW { public RecordW* Next; public char* Name; }
        public struct RawRecord { public IntPtr Next; public IntPtr Name; }
        public unsafe struct Records { public RecordW* First; }
        [StructLayout(LayoutKind.Explicit)] public struct Bytes { [FieldOffset(0)] public uint All; [FieldOffset(0)] public byte First; [FieldOffset(3)] public byte Last; [FieldOffset(1)] public ushort Middle; }
        public struct Viewed { public Bytes Length; public IntPtr Descriptor; public Bytes Inherit; }
        [StructLayout(LayoutKind.Explicit)] public struct Overlaid { [FieldOffset(0)] public int X; [FieldOffset(4)] public int Y; [FieldOffset(2)] public int Between; }
        [StructLayout(LayoutKind.Explicit)] public struct Words { [FieldOffset(0)] public ushort Low; [FieldOffset(2)] public ushort High; }
        public struct PartlyViewed { public Words Length; public IntPtr Descriptor; public Bytes Inherit; }
        [StructLayout(LayoutKind.Explicit)] public struct Misplaced { [FieldOffset(0)] public uint Length; [FieldOffset(4)] public uint Inherit; [FieldOffset(8)] public IntPtr Descriptor; [FieldOffset(16)] public uint Other; }
        public struct Parts { public uint Low; public uint High; public short A; public short B; public short C; }
        [StructLayout(LayoutKind.Explicit, Size = 16)] public struct Moved { [FieldOffset(0)] public int A; [FieldOffset(4)] public long B; [FieldOffset(12)] public int C; }
        [StructLayout(LayoutKind.Explicit)] public struct Union { [FieldOffset(0)] public Mouse Mouse; [FieldOffset(0)] public KeyPress Key; }
        [StructLayout(LayoutKind.Explicit, Size = 24)] public struct WideNumber { [FieldOffset(0)] public uint Kind; [FieldOffset(4)] public uint Reserved; [FieldOffset(8)] public long Number; }
        public struct WidePointers { public uint Kind; public uint Reserved; public IntPtr First; public IntPtr Second; }
        [StructLayout(LayoutKind.Explicit)] public struct WideCut { [FieldOffset(0)] public uint Kind; [FieldOffset(4)] public long Number; [FieldOffset(12)] public uint Rest; [FieldOffset(16)] public IntPtr Second; }
        public struct KeyPress { public ushort Code; public ushort Scan; public uint Flags; public uint Time; public IntPtr Extra; }
        public struct AnyInput { public uint Type; public Union Content; }
        [StructLayout(LayoutKind.Explicit)] public struct ShiftedInput { [FieldOffset(0)] public uint Type; [FieldOffset(4)] public Mouse Mouse; [FieldOffset(4)] public KeyPress Key; }
        public struct Texts { [MarshalAs(UnmanagedType.ByValArray, SizeConst = 2, ArraySubType = UnmanagedType.LPWStr)] public string[] Values; }
        public partial class Half { public int Value; }
        public partial class Parted(IntPtr handle) : SafeHandle(handle, true) { public override bool IsInvalid => false; protected override bool ReleaseHandle() => true; }
        public partial struct Empty { }
        public class Lost : SafeLostHandle { }
        public delegate int Handler(int message);
        public delegate int WideHandler(long message);
        public delegate bool Enumerate(IntPtr window, string text, ref Point place);
        [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode)] public delegate bool UnicodeEnumerate(IntPtr window, string text, ref Point place);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void Plain(int message);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate Window PlainWindow(int message);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] public delegate bool MarkedEnumerate(IntPtr window, string text, ref Point place);
        public delegate int Data(byte[] data, uint size, uint other);
        public delegate int SizedData([MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] byte[] data, uint size, uint other);
        public delegate int MissizedData([MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] byte[] data, uint size, uint other);
        public delegate int SwappedData(IntPtr data, uint other, uint size);
        public delegate IntPtr Open(IntPtr file, int access);
        public delegate IntPtr OpenWindow(Window file, int access);
        public delegate IntPtr OpenReference(HandleRef file, int access);
        public delegate Window OpenedWindow(IntPtr file, int access);
        public delegate int OfHeld(in Held held);
        public delegate int OfRawHeld(ref IntPtr held);
        public delegate void Fill(in Point place, out uint value, out uint state);
        public delegate void FillBoth(ref Point place, ref uint value, in uint state);
        public delegate void FillRaw(IntPtr place, IntPtr value, ref uint state);
        public delegate void FillNothing(in Point place, in uint value, ref uint state);
        public delegate void FillAll(out Point place, out uint value, ref uint state);
        public delegate int FillNumber(in Point place, out uint value, ref uint state);
        public delegate double FillDouble(in Point place, out uint value, ref uint state);
        [GeneratedComInterface, Guid("00000005-0000-0000-0000-000000000000")] public partial interface IOther { void Nothing(); }
        [ComImport, Guid("00000005-0000-0000-0000-000000000000"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IOtherOld { void Nothing(); }
        [ComImport, Guid("00000007-0000-0000-0000-000000000000"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IStrangerOld { void Else(); }
        """;

    [Theory(Timeout = 600000)]
    [InlineData("[LibraryImport(\"user32.dll\")] public static partial void M(int a);", "passed")]
    [InlineData("[DllImport(\"user32.dll\")] public static extern void M(int a);", "passed")]
    [InlineData("[DllImport(\"User32\")] internal static extern void M(int a);", "passed")]
    [InlineData("[LibraryImport(Library)] private static partial void M(int a); private const string Library = \"user32.dll\";", "passed")]
    [InlineData("[LibraryImport(Names.User)] public static partial void M(int a); private static class Names { public const string User = Prefix + \"32.dll\", Prefix = \"user\"; }", "passed")]
    [InlineData("[LibraryImport(\"user32.dll\", EntryPoint = nameof(M))] public static partial void M(int a);", "passed")]
    [InlineData("[LibraryImport(\"user32.dll\", EntryPoint = \"M\")] public static partial void Renamed(int a);", "passed")]
    [InlineData("[SuppressGCTransition, DefaultDllImportSearchPaths(DllImportSearchPath.System32), LibraryImport(\"user32.dll\")] public static partial void M(int a);", "passed")]
    [InlineData("[DllImport(\"user32.dll\", BestFitMapping = false, ThrowOnUnmappableChar = true)] public static extern void M(int a);", "passed")]
    [InlineData("[global::System.Runtime.InteropServices.LibraryImportAttribute(\"user32.dll\")] public static partial void M(int a);", "passed")]
    // The metadata names only one library for each function.
    [InlineData("[LibraryImport(\"gdi32.dll\")] public static partial void M(int a);", "incomplete", "library", "USER32.dll", "gdi32.dll", "Windows documents the function for USER32.dll. HAIRS cannot tell whether gdi32.dll has it as well.")]
    [InlineData("[DllImport(\"user32.drv\")] public static extern void M(int a);", "incomplete", "library", "USER32.dll", "user32.drv", "Windows documents the function for USER32.dll. HAIRS cannot tell whether user32.drv has it as well.")]
    [InlineData("[LibraryImport(\"api-ms-win-ntuser-window-l1-1-0.dll\")] public static partial void M(int a);", "incomplete", "library", "USER32.dll", "api-ms-win-ntuser-window-l1-1-0.dll",
        "An API set stands for a library of Windows, and HAIRS cannot tell whether it is this one.")]
    [InlineData("[LibraryImport(\"user32.dll\", EntryPoint = \"Other\")] public static partial void M(int a);", "failed", "entryPoint", "M", "Other")]
    [InlineData("[DllImport(\"user32.dll\", EntryPoint = \"#12\")] public static extern void M(int a);", "incomplete", "entryPoint", "M", "#12", "The metadata does not say which function has this number.")]
    public void An_import_can_be_written_in_many_ways(string import, string result, string? property = null, string? expected = null, string? actual = null, string? reason = null) =>
        Compare("void M(int a)", import, result, property, expected, actual, reason);

    [Theory(Timeout = 600000)]
    [InlineData("public static void M(int a) { }", "Only a static method with LibraryImport or DllImport can be compared.")]
    [InlineData("public static extern void M(int a);", "Only a static method with LibraryImport or DllImport can be compared.")]
    [InlineData("[LibraryImport(\"user32.dll\")] public static void M(int a) { }", "With LibraryImport, only a static partial method without a body can be compared.")]
    [InlineData("[LibraryImport(\"user32.dll\")] public static partial void M(int a); public static partial void M(int a) { }", "With LibraryImport, only a static partial method without a body can be compared.")]
    [InlineData("[LibraryImport(null)] public static partial void M(int a);", "HAIRS cannot read the name of the library or of the function.")]
    [InlineData("[LibraryImport(Names.User)] public static partial void M(int a);", "HAIRS does not find Names.User in the attribute LibraryImport, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("[LibraryImport(\"user32.dll\", EntryPoint = Names.Function)] public static partial void M(int a);", "HAIRS does not find Names.Function in the attribute LibraryImport, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("[DllImport(\"user32.dll\", CharSet = Names.Text)] public static extern void M(int a);", "HAIRS does not find Names.Text in the attribute DllImport, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("[LibraryImport(\"user32.dll\"), UnmanagedCallConv(CallConvs = Names.Conventions)] public static partial void M(int a);", "HAIRS does not find Names.Conventions in the attribute UnmanagedCallConv, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("[LibraryImport(\"user32.dll\")] public static partial void M([MarshalUsing(ConstantElementCount = Names.Count)] int[] a);", "HAIRS does not find Names.Count in the attribute MarshalUsing, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("[LibraryImport(\"user32.dll\"), Missing.UnmanagedCallConv] public static partial void M(int a);", "HAIRS does not find the attribute UnmanagedCallConv, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("[LibraryImport(\"user32.dll\")] public static partial void M([Missing.MarshalAs] int a);", "HAIRS does not find the attribute MarshalAs, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    public void Not_every_method_is_an_import(string method, string problem)
    {
        Win32PInvoke.Evidence evidence = Check("void M(int a)", method);
        Assert.Equal(("incomplete", problem), (evidence.Result, evidence.Problem));
    }

    [Theory(Timeout = 600000)]
    // LibraryImport looks for the name as it is.
    [InlineData("LibraryImport(\"user32.dll\")", "ProbeW", "ProbeW", "passed")]
    [InlineData("LibraryImport(\"user32.dll\", EntryPoint = \"ProbeW\")", "Probe", "ProbeW", "passed")]
    [InlineData(Generated, "Probe", "ProbeW", "failed", "LibraryImport looks only for Probe.")]
    [InlineData(Utf16, "Probe", "ProbeW", "failed", "LibraryImport looks only for Probe.")]
    [InlineData(Generated, "ProbeA", "ProbeW", "failed")]
    // Some libraries have the name without the letter for ANSI text as well, such as ShellExecuteEx in shell32.dll.
    [InlineData(Generated, "Probe", "ProbeA", "incomplete", "LibraryImport looks only for Probe. Some libraries have this name for the same function, and HAIRS cannot tell whether USER32.dll does.")]
    [InlineData("DllImport(\"user32.dll\", ExactSpelling = true)", "Probe", "ProbeA", "incomplete", "With ExactSpelling, .NET looks only for Probe. Some libraries have this name for the same function, and HAIRS cannot tell whether USER32.dll does.")]
    [InlineData("DllImport(\"user32.dll\", ExactSpelling = true)", "Probe", "ProbeW", "failed", "With ExactSpelling, .NET looks only for Probe.")]
    [InlineData("DllImport(\"user32.dll\", ExactSpelling = true, CharSet = CharSet.Unicode)", "Probe", "ProbeW", "failed", "With ExactSpelling, .NET looks only for Probe.")]
    // The CharSet decides which letter DllImport tries, and when.
    [InlineData(Old, "Probe", "ProbeA", "passed")]
    [InlineData("DllImport(\"user32.dll\", CharSet = CharSet.Ansi)", "Probe", "ProbeA", "passed")]
    [InlineData("DllImport(\"user32.dll\", CharSet = CharSet.None)", "Probe", "ProbeA", "passed")]
    [InlineData(Old, "Probe", "ProbeW", "failed", "Without ExactSpelling, .NET looks for Probe and then for ProbeA.")]
    [InlineData(Unicode, "Probe", "ProbeW", "passed")]
    [InlineData("DllImport(\"user32.dll\", CharSet = CharSet.Auto)", "Probe", "ProbeW", "passed")]
    [InlineData(Unicode, "Probe", "ProbeA", "failed", "Without ExactSpelling, .NET looks for ProbeW and then for Probe.")]
    [InlineData(Unicode, "ProbeW", "ProbeW", "passed")]
    [InlineData(Unicode, "ProbeA", "ProbeA", "passed")]
    [InlineData(Old, "ProbeW", "ProbeW", "passed")]
    // A function without a letter wins only if .NET tries it first.
    [InlineData(Old, "Both", "Both", "passed")]
    [InlineData(Unicode, "Both", "Both", "failed", "Without ExactSpelling, .NET looks for BothW and then for Both.")]
    [InlineData(Unicode, "Both", "BothW", "passed")]
    [InlineData(Old, "Both", "BothW", "failed", "Without ExactSpelling, .NET looks for Both and then for BothA.")]
    [InlineData("DllImport(\"user32.dll\", ExactSpelling = true, CharSet = CharSet.Unicode)", "Both", "Both", "passed")]
    // The module can have another default. Generated code ignores it.
    [InlineData(Old, "Probe", "ProbeW", "passed", null, "[module: DefaultCharSet(CharSet.Unicode)]")]
    [InlineData(Generated, "Probe", "ProbeW", "failed", "LibraryImport looks only for Probe.", "[module: DefaultCharSet(CharSet.Unicode)]")]
    public void The_name_of_a_function_can_end_with_a_letter(string import, string name, string function, string result, string? reason = null, string assembly = "")
    {
        const string other = "[DllImport(\"USER32.dll\", ExactSpelling = true)] public static extern void ";
        Win32PInvoke.Evidence evidence = Check($"void ProbeA(); {other}ProbeW(); {other}Both(); {other}BothW()", Import(import, $"void {name}()"), entryPoint: function, assembly: assembly);
        AssertProperty(evidence, result == "passed" ? null : "entryPoint", function, null, reason, result);
    }

    [Theory(Timeout = 600000)]
    [InlineData("", Generated, "passed")]
    [InlineData("", "DllImport(\"user32.dll\", CallingConvention = CallingConvention.StdCall)", "passed")]
    [InlineData("", "DllImport(\"user32.dll\", CallingConvention = CallingConvention.Cdecl)", "failed", "StdCall", "Cdecl")]
    [InlineData("", "DllImport(\"user32.dll\", CallingConvention = CallingConvention.ThisCall)", "failed", "StdCall", "ThisCall")]
    [InlineData("", Generated + ", UnmanagedCallConv(CallConvs = new[] { typeof(CallConvStdcall) })", "passed")]
    [InlineData("", Generated + ", UnmanagedCallConv(CallConvs = [typeof(CallConvStdcall), typeof(CallConvSuppressGCTransition)])", "passed")]
    [InlineData("", Generated + ", UnmanagedCallConv(CallConvs = [typeof(CallConvSuppressGCTransition)])", "passed")]
    [InlineData("", Generated + ", UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])", "failed", "StdCall", "Cdecl")]
    [InlineData("", Generated + ", UnmanagedCallConv(CallConvs = [typeof(CallConvSwift)])", "incomplete", "StdCall", null, "HAIRS does not know this calling convention.")]
    [InlineData("", Old + ", UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])", "failed", "StdCall", "Cdecl")]
    [InlineData(", CallingConvention = CallingConvention.Cdecl", Generated, "failed", "Cdecl", "StdCall")]
    [InlineData(", CallingConvention = CallingConvention.Cdecl", Generated + ", UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])", "passed")]
    [InlineData(", CallingConvention = CallingConvention.Cdecl", "DllImport(\"user32.dll\", CallingConvention = CallingConvention.Cdecl)", "passed")]
    public void The_calling_convention_has_to_be_the_same(string native, string import, string result, string? expected = null, string? actual = null, string? reason = null) =>
        AssertProperty(Check("void M(int a)", Import(import, "void M(int a)"), options: native), result == "passed" ? null : "callingConvention", expected, actual, reason, result);

    // The metadata has the flag from the documentation. But not every function has to keep its error, and the documentation has
    // mistakes of its own. Only a person who has read it can turn a difference into a contradiction.
    [Theory(Timeout = 600000)]
    [InlineData(true, true, null, "passed", null)]
    [InlineData(false, false, null, "passed", null)]
    [InlineData(true, false, null, "incomplete", "Windows sets an error code here, and without SetLastError, .NET does not keep it. That is fine as long as no code reads it. See https://learn.microsoft.com/m.")]
    [InlineData(false, true, null, "incomplete", "Windows documents no error code for this function. What .NET keeps here says nothing, so no code should read it. See https://learn.microsoft.com/m.")]
    [InlineData(true, true, true, "passed", null)]
    [InlineData(false, false, false, "passed", null)]
    [InlineData(true, false, true, "failed", null)]
    [InlineData(false, true, false, "failed", null)]
    [InlineData(true, true, false, "incomplete", "The entry says false, and the metadata says true.")]
    [InlineData(false, true, true, "incomplete", "The entry says true, and the metadata says false.")]
    public void A_person_decides_whether_the_last_error_matters(bool isSet, bool isSaved, bool? documented, string result, string? reason)
    {
        foreach (string import in new[] { "LibraryImport(\"user32.dll\", SetLastError = PLACE)", "DllImport(\"user32.dll\", SetLastError = PLACE)" })
        {
            Win32PInvoke.Evidence evidence = Check("void M(int a)", Import(import.Replace("PLACE", isSaved ? "true" : "false"), "void M(int a)"),
                options: isSet ? ", SetLastError = true" : "", attributes: "[Documentation(\"https://learn.microsoft.com/m\")] ", lastError: documented);
            AssertProperty(evidence, result == "passed" ? null : "setLastError", (documented ?? isSet) ? "true" : "false", isSaved ? "true" : "false", reason, result);
        }
    }

    [Theory(Timeout = 600000)]
    // Numbers need the same size.
    [InlineData("void M([In] uint a)", "void M(int a)", "passed")]
    [InlineData("void M([In] KIND a)", "void M(uint a)", "passed")]
    [InlineData("void M([In] uint a)", "void M(Kind a)", "passed")]
    [InlineData("void M([In] uint a)", "void M(Small a)", "failed", "parameter[0]", "uint", "Small", "Windows has 4 bytes here, and the code has a single byte.")]
    [InlineData("void M([In] uint a)", "void M(long a)", "failed", "parameter[0]", "uint", "long")]
    [InlineData("void M([In] uint a)", "void M(float a)", "failed", "parameter[0]", "uint", "float")]
    [InlineData("void M([In] nuint a)", "void M(nint a)", "passed")]
    [InlineData("void M([In] nuint a)", "void M(int a)", "failed", "parameter[0]", "nuint", "int")]
    [InlineData("void M([In] nuint a)", "void M(ulong a)", "incomplete", "parameter[0]", "nuint", "ulong", "ulong has the size of nuint only in some builds.")]
    [InlineData("void M([In] HWND a)", "void M(nint a)", "passed")]
    [InlineData("void M([In] HWND a)", "void M(int a)", "failed", "parameter[0]", "HWND", "int", "Windows has as many bytes as a pointer here, and the code has 4 bytes.")]
    [InlineData("void M([In] HWND a)", "void M(Window a)", "passed")]
    [InlineData("void M([In] HWND a)", "void M(void* a)", "passed")]
    // A struct can stand for a number if it has nothing else.
    [InlineData("void M([In] COLORREF a)", "void M(uint a)", "passed")]
    [InlineData("void M([In] COLORREF a)", "void M(Color a)", "passed")]
    [InlineData("void M([In] COLORREF a)", "void M(Code a)", "passed")]
    [InlineData("void M([In] COLORREF a)", "void M(Point a)", "failed", "parameter[0]", "COLORREF", "Point", "Windows has 4 bytes here, and the code has 8 bytes.")]
    [InlineData("COLORREF M()", "Color M()", "passed")]
    [InlineData("HRESULT M()", "Code M()", "passed")]
    [InlineData("HRESULT M()", "int M()", "passed")]
    // A number that C# adds or leaves out moves all others.
    [InlineData("void M([In] int a, [In] int b)", "void M(int a)", "failed", "parameterCount", "2", "1")]
    [InlineData("void M([In] int a)", "void M(int a, int b)", "failed", "parameterCount", "1", "2")]
    [InlineData("void M([In] int width, [In] int height)", "void M(int height, int width)", "failed", "parameter[0].name", "width", "height", "Windows has height as parameter[1].")]
    // What a function returns.
    [InlineData("int M()", "void M()", "incomplete", "return", "int", "void", "The C# method leaves out what Windows returns.")]
    [InlineData("void M()", "int M()", "failed", "return", "void", "int", "Windows returns nothing here, so the code gets a value without a meaning.")]
    [InlineData("nint M()", "int M()", "failed", "return", "nint", "int")]
    [InlineData("POINT M()", "Point M()", "passed")]
    [InlineData("PWSTR M()", "nint M()", "passed")]
    [InlineData("IOther M()", "IOther M()", "passed")]
    public void A_number_or_a_handle_needs_the_same_size(string native, string managed, string result, string? property = null, string? expected = null, string? actual = null, string? reason = null)
    {
        Compare(native, Import(Generated, managed), result, property, expected, actual, reason);
        if (!managed.Contains("IOther"))
            Compare(native, Import(Old, managed), result, property, expected, actual, reason);
    }

    [Theory(Timeout = 600000)]
    // Generated code needs a word on text, and DllImport has a default.
    [InlineData("void M([In] PWSTR a)", Utf16, "void M(string a)", "passed")]
    [InlineData("void M([In] PWSTR a)", "LibraryImport(\"user32.dll\", StringMarshalling = StringMarshalling.Utf8)", "void M(string a)", "failed", "PWSTR", "PSTR")]
    [InlineData("void M([In] PSTR a)", "LibraryImport(\"user32.dll\", StringMarshalling = StringMarshalling.Utf8)", "void M(string a)", "passed")]
    [InlineData("void M([In] PWSTR a)", "LibraryImport(\"user32.dll\", StringMarshalling = StringMarshalling.Custom, StringMarshallingCustomType = typeof(Utf16StringMarshaller))", "void M(string a)", "passed")]
    [InlineData("void M([In] PWSTR a)", "LibraryImport(\"user32.dll\", StringMarshalling = StringMarshalling.Custom, StringMarshallingCustomType = typeof(Kind))", "void M(string a)", "incomplete", "PWSTR", "string",
        "string is converted in a way of its own here, so HAIRS cannot tell what Windows gets.")]
    [InlineData("void M([In] PWSTR a)", Generated, "void M(string a)", "incomplete", "PWSTR", "string", "The code does not say what Windows gets for this string.")]
    [InlineData("void M([In] PWSTR a)", Generated, "void M([MarshalAs(UnmanagedType.LPWStr)] string a)", "passed")]
    [InlineData("void M([In] PWSTR a)", Old, "void M(string a)", "failed", "PWSTR", "PSTR", "With DllImport, string becomes PSTR unless CharSet or MarshalAs says otherwise.")]
    [InlineData("void M([In] PSTR a)", Old, "void M(string a)", "passed")]
    [InlineData("void M([In] PWSTR a)", Unicode, "void M(string a)", "passed")]
    [InlineData("void M([In] PWSTR a)", "DllImport(\"user32.dll\", CharSet = CharSet.Auto)", "void M(string a)", "passed")]
    [InlineData("void M([In] PSTR a)", Unicode, "void M(string a)", "failed", "PSTR", "PWSTR", "With DllImport, string becomes PWSTR unless CharSet or MarshalAs says otherwise.")]
    [InlineData("void M([In] PSTR a)", Unicode, "void M([MarshalAs(UnmanagedType.LPStr)] string a)", "passed")]
    [InlineData("void M([In] PWSTR a)", Old, "void M([MarshalAs(UnmanagedType.LPWStr)] string a)", "passed")]
    [InlineData("void M([In] PWSTR a)", Old, "void M([MarshalAs(UnmanagedType.LPTStr)] string a)", "passed")]
    [InlineData("void M([In] BSTR a)", Old, "void M([MarshalAs(UnmanagedType.BStr)] string a)", "passed")]
    [InlineData("void M([In] BSTR a)", Unicode, "void M(string a)", "failed", "BSTR", "PWSTR", "With DllImport, string becomes PWSTR unless CharSet or MarshalAs says otherwise.")]
    [InlineData("void M([In] PWSTR a)", Old, "void M(IntPtr a)", "passed")]
    // Windows writes into a buffer, and not into a string.
    [InlineData("void M([Out] PWSTR a)", Unicode, "void M(StringBuilder a)", "passed")]
    [InlineData("void M([Out] PWSTR a)", Old, "void M(StringBuilder a)", "failed", "PWSTR", "PSTR", "With DllImport, StringBuilder becomes PSTR unless CharSet or MarshalAs says otherwise.")]
    [InlineData("void M([Out] PWSTR a)", Old, "void M([MarshalAs(UnmanagedType.LPWStr)] StringBuilder a)", "passed")]
    [InlineData("void M([Out] PWSTR a)", Old, "void M([MarshalAs(UnmanagedType.LPTStr)] StringBuilder a)", "passed")]
    [InlineData("void M([Out] PWSTR a)", Unicode, "void M([In] StringBuilder a)", "incomplete", "out", "in", "Windows writes here. Without [Out], .NET may not copy that back.", "parameter[0].direction")]
    [InlineData("void M([In] PWSTR a)", Unicode, "void M([Out] StringBuilder a)", "incomplete", "in", "out", "Windows reads here. With [Out] alone, .NET may not hand over what is there.", "parameter[0].direction")]
    [InlineData("void M([Out] PWSTR a)", Utf16, "void M(string a)", "incomplete", "out", "in", "Windows writes here, but C# does not take over what it writes.", "parameter[0].direction")]
    [InlineData("void M([Out] PWSTR a)", Generated, "void M(StringBuilder a)", "incomplete", "PWSTR", "StringBuilder", "HAIRS cannot tell yet what Windows gets for this StringBuilder.")]
    [InlineData("void M([Out] PWSTR a)", Generated, "void M(char* a)", "passed")]
    [InlineData("void M([Out] PWSTR a)", Utf16, "void M([Out] char[] a)", "passed")]
    [InlineData("void M([Out] PWSTR a)", Utf16, "void M(Span<char> a)", "passed")]
    [InlineData("void M([In] PWSTR a)", Utf16, "void M(ReadOnlySpan<char> a)", "passed")]
    [InlineData("void M([Out] PWSTR a)", Generated, "void M(Span<ushort> a)", "passed")]
    [InlineData("void M([Out] PWSTR a)", Generated, "void M(Span<char> a)", "incomplete", "PWSTR", "char*", "The code does not say what Windows gets for this char.")]
    [InlineData("void M([Out] PWSTR a)", Old, "void M([Out] char[] a)", "failed", "PWSTR", "CHAR*", "With DllImport, char becomes CHAR unless CharSet or MarshalAs says otherwise.")]
    [InlineData("void M([Out] PWSTR a)", Unicode, "void M([Out] char[] a)", "passed")]
    [InlineData("void M([Out] PWSTR a)", Generated, "void M(byte* a)", "incomplete", "PWSTR", "byte*", "Bytes can be anything, also PWSTR.")]
    // In C, char* can lead to anything, and char16_t* cannot.
    [InlineData("void M([Out] PSTR a)", Generated, "void M(out int a)", "incomplete", "PSTR", "int*", "In C, char* can lead to anything, also to int.")]
    [InlineData("void M([Out] PSTR a)", Generated, "void M(out Point a)", "incomplete", "PSTR", "Point*", "In C, char* can lead to anything, also to Point.")]
    [InlineData("void M([Out] PWSTR a)", Generated, "void M(out Point a)", "failed", "PWSTR", "Point*")]
    // Windows hands out a text, and .NET releases it.
    [InlineData("void M([Out] PWSTR* a)", Utf16, "void M(out string a)", "passed")]
    [InlineData("PWSTR M()", Utf16, "string M()", "incomplete", "PWSTR", "PWSTR", ".NET releases every string that it gets, as if it came from CoTaskMemAlloc. The text that a function returns rarely does. An IntPtr leaves it alone.", "return")]
    [InlineData("PWSTR M()", Unicode, "string M()", "incomplete", "PWSTR", "PWSTR", ".NET releases every string that it gets, as if it came from CoTaskMemAlloc. The text that a function returns rarely does. An IntPtr leaves it alone.", "return")]
    [InlineData("PWSTR M()", Generated, "char* M()", "passed")]
    // A single character.
    [InlineData("void M([In] ushort a)", Unicode, "void M(char a)", "passed")]
    [InlineData("void M([In] char a)", Old, "void M(char a)", "failed", "wchar_t", "CHAR", "Windows has 2 bytes here, and the code has a single byte. With DllImport, char becomes CHAR unless CharSet or MarshalAs says otherwise.")]
    [InlineData("void M([In] char a)", Utf16, "void M(char a)", "passed")]
    [InlineData("void M([In] char a)", Generated, "void M(char a)", "incomplete", "wchar_t", "char", "The code does not say what Windows gets for this char.")]
    [InlineData("void M([In] char a)", Generated, "void M([MarshalAs(UnmanagedType.U2)] char a)", "passed")]
    public void Text_depends_on_who_converts_it(string native, string import, string managed, string result, string? expected = null, string? actual = null, string? reason = null, string? property = null) =>
        Compare(native, Import(import, managed), result, property ?? (expected is null ? null : "parameter[0]"), expected, actual, reason);

    [Theory(Timeout = 600000)]
    [InlineData("void M([In] BOOL a)", Old, "void M(bool a)", "passed")]
    [InlineData("void M([In] BOOLEAN a)", Old, "void M(bool a)", "failed", "BOOLEAN", "BOOL", "Windows has a single byte here, and the code has 4 bytes. With DllImport, bool becomes BOOL unless MarshalAs says otherwise.")]
    [InlineData("void M([In] BOOLEAN a)", Old, "void M([MarshalAs(UnmanagedType.U1)] bool a)", "passed")]
    [InlineData("void M([In] VARIANT_BOOL a)", Old, "void M([MarshalAs(UnmanagedType.VariantBool)] bool a)", "passed")]
    [InlineData("void M([In] BOOL a)", Generated, "void M(bool a)", "incomplete", "BOOL", "bool", "The code does not say what Windows gets for this bool.")]
    [InlineData("void M([In] BOOL a)", Generated, "void M([MarshalAs(UnmanagedType.Bool)] bool a)", "passed")]
    [InlineData("void M([In] uint a)", Generated, "void M([MarshalAs(UnmanagedType.Bool)] bool a)", "incomplete", "uint", "BOOL", "Windows has uint here, and a bool says only whether it is zero.")]
    [InlineData("void M([Out] BOOL* a)", Old, "void M(out bool a)", "passed")]
    [InlineData("BOOL M()", Old, "[return: MarshalAs(UnmanagedType.Bool)] bool M()", "passed")]
    [InlineData("BOOL M()", Old, "bool M()", "passed")]
    [InlineData("BOOL M()", Generated, "[return: MarshalAs(UnmanagedType.U1)] bool M()", "failed", "BOOL", "BOOLEAN", "Windows has 4 bytes here, and the code has a single byte.", "return")]
    [InlineData("void M([In] double a)", Old, "void M(DateTime a)", "passed")]
    [InlineData("void M([In] double a)", Old, "void M([MarshalAs(UnmanagedType.Struct)] DateTime a)", "passed")]
    [InlineData("void M([Out] double* a)", Old, "void M(out DateTime a)", "passed")]
    [InlineData("void M([In] double* a)", Old, "void M(DateTime[] a)", "passed")]
    [InlineData("void M([In] long a)", Old, "void M(DateTime a)", "failed", "long", "DATE", ".NET makes a DATE of a DateTime, which is a double.")]
    [InlineData("void M([In] DECIMAL* a)", Old, "void M(in decimal a)", "passed")]
    [InlineData("void M([In] DECIMAL* a)", Old, "void M([MarshalAs(UnmanagedType.LPStruct)] decimal a)", "passed")]
    // .NET converts nothing behind a pointer.
    [InlineData("void M([Out] BOOL* a)", Old, "void M(bool* a)", "failed", "BOOL*", "bool*", "Behind the pointer, Windows has 4 bytes, and the code has a single byte.")]
    [InlineData("void M([Out] BOOLEAN* a)", Old, "void M(bool* a)", "passed")]
    [InlineData("void M([In] BOOL* a)", Old, "void M(bool[] a)", "passed")]
    [InlineData("void M([In] BOOLEAN* a)", Old, "void M([MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U1)] bool[] a)", "passed")]
    // .NET refuses what does not fit, and the call throws an exception.
    [InlineData("void M([In] uint a)", Old, "void M([MarshalAs(UnmanagedType.U2)] uint a)", "failed", "uint", "uint", ".NET does not accept UnmanagedType.U2 for uint.")]
    [InlineData("void M([In] uint a)", Old, "void M([MarshalAs(UnmanagedType.I4)] uint a)", "passed")]
    [InlineData("void M([In] POINT* a)", Old, "void M([MarshalAs(UnmanagedType.Struct)] Pair a)", "failed", "POINT*", "Pair", ".NET does not accept UnmanagedType.Struct for Pair.")]
    [InlineData("void M([In] POINT* a)", Old, "void M([MarshalAs(UnmanagedType.LPStruct)] Point a)", "failed", "POINT*", "Point", ".NET does not accept UnmanagedType.LPStruct for Point.")]
    [InlineData("void M([In] HWND* a)", Old, "void M(Window[] a)", "failed", "HWND*", "Window[]", "The runtime cannot hand over an array of Window.")]
    [InlineData("void M([In] HWND* a)", Old, "void M(HandleRef[] a)", "failed", "HWND*", "HandleRef[]", "The runtime cannot hand over an array of HandleRef.")]
    [InlineData("void M([In] HWND* a)", Old, "void M(Handler[] a)", "incomplete", "HWND*", "Handler*", "HAIRS cannot tell yet what Windows gets for a Handler in an array.")]
    // For an array of numbers, the runtime ignores what MarshalAs says about the elements.
    [InlineData("void M([In] HWND* a)", Old, "void M([MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.I8)] IntPtr[] a)", "passed")]
    [InlineData("void M([In] uint* a)", Old, "void M([MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U1)] Kind[] a)", "passed")]
    [InlineData("void M([In] BOOL* a)", Old, "void M([MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.I8)] bool[] a)", "passed")]
    [InlineData("void M([In] char* a)", Unicode, "void M([MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.I4)] char[] a)", "passed")]
    [InlineData("void M([In] byte* a)", Unicode, "void M([MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U1)] char[] a)", "passed")]
    [InlineData("void M([In] Guid** a)", Old, "void M([MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPStruct)] Guid[] a)", "failed", "Guid**", "Guid*",
        "Behind the pointer, Windows has as many bytes as a pointer, and the code has 16 bytes.")]
    // .NET makes a class for a handle only of what an import returns, and only if it can make one at all.
    [InlineData("HWND M()", Old, "Window M()", "passed")]
    [InlineData("HWND M()", Old, "AnyWindow M()", "failed", "HWND", "AnyWindow", "AnyWindow is abstract, so the runtime cannot make one of a handle that it gets.", "return")]
    [InlineData("HWND M()", Old, "Known M()", "failed", "HWND", "Known", "Known has no constructor without parameters, so the runtime cannot make one of a handle that it gets.", "return")]
    [InlineData("HWND M()", Old, "HandleRef M()", "failed", "HWND", "HandleRef", "The runtime cannot make a HandleRef of a handle that it gets.", "return")]
    [InlineData("HWND M()", Old, "Microsoft.Win32.SafeHandles.SafeWaitHandle M()", "passed")]
    [InlineData("HWND M()", Old, "Microsoft.Win32.SafeHandles.SafeHandleZeroOrMinusOneIsInvalid M()", "failed", "HWND", "SafeHandleZeroOrMinusOneIsInvalid",
        "SafeHandleZeroOrMinusOneIsInvalid is abstract, so the runtime cannot make one of a handle that it gets.", "return")]
    [InlineData("void M([In] HWND a)", Old, "void M(AnyWindow a)", "passed")]
    [InlineData("void M([In] HWND a)", Old, "void M(Known a)", "passed")]
    [InlineData("void M([Out] HWND* a)", Old, "void M(out Window a)", "passed")]
    [InlineData("void M([Out] HWND* a)", Old, "void M(out Known a)", "failed", "HWND*", "Known*", "Known has no constructor without parameters, so the runtime cannot make one of a handle that it gets.")]
    [InlineData("void M([Out] void* a)", Old, "void M(out Known a)", "failed", "void*", "Known*", "Known has no constructor without parameters, so the runtime cannot make one of a handle that it gets.")]
    [InlineData("void M([In, Out] HWND* a)", Old, "void M(ref SafeHandle a)", "failed", "HWND*", "SafeHandle*", "SafeHandle is abstract, so the runtime cannot make one of a handle that it gets.")]
    [InlineData("void M([In] HWND* a)", Old, "void M(in HandleRef a)", "failed", "HWND*", "HandleRef*", "The runtime cannot make a HandleRef of a handle that it gets.")]
    [InlineData("int* M()", Old, "int[] M()", "failed", "int*", "int*", "The runtime cannot return an array.", "return")]
    [InlineData("VARIANT M()", Old, "object M()", "failed", "VARIANT", "VARIANT", "The runtime cannot return a VARIANT.", "return")]
    [InlineData("void M([In] int* a)", Old, "void M(Span<int> a)", "failed", "int*", "Span<int>", "The runtime cannot hand over Span<int>.")]
    [InlineData("void M([In] int* a)", Old, "void M(ReadOnlySpan<int> a)", "failed", "int*", "ReadOnlySpan<int>", "The runtime cannot hand over ReadOnlySpan<int>.")]
    [InlineData("void M([In] uint a)", Old, "void M(uint? a)", "failed", "uint", "uint?", "The runtime cannot hand over uint?.")]
    [InlineData("void M([In] int** a)", Old, "void M(int[][] a)", "failed", "int**", "int[][]", "The runtime cannot hand over int[][].")]
    // Each way has types of its own.
    [InlineData("void M([In] HWND a)", Old, "void M(HandleRef a)", "passed")]
    [InlineData("void M([In] HWND a)", Generated, "void M(HandleRef a)", "incomplete", "HWND", "HandleRef", "HAIRS cannot tell the size of HandleRef.")]
    [InlineData("void M([In] Guid* a)", Old, "void M([MarshalAs(UnmanagedType.LPStruct)] Guid a)", "passed")]
    [InlineData("void M([In] Guid* a)", Old, "void M(Guid a)", "failed", "Guid*", "Guid", "Windows has as many bytes as a pointer here, and the code has 16 bytes.")]
    [InlineData("void M([In] POINT* a)", Old, "void M(Pair a)", "passed")]
    [InlineData("void M([In] POINT* a)", Generated, "void M(Pair a)", "incomplete", "POINT*", "Pair", "HAIRS cannot tell yet what Windows gets for this Pair.")]
    [InlineData("void M([In] POINT* a)", Old, "void M(ref Pair a)", "failed", "POINT*", "Pair**", "Behind the pointer, Windows has 8 bytes, and the code has as many bytes as a pointer.")]
    [InlineData("void M([In] VARIANT a)", Old, "void M(object a)", "passed")]
    [InlineData("void M([In] IOther a)", Old, "void M(IOtherOld a)", "passed")]
    [InlineData("void M([In] IOther a)", Old, "void M([MarshalAs(UnmanagedType.IUnknown)] object a)", "incomplete", "IOther*", "IUnknown*", "Windows needs IOther, and the code only says IUnknown.")]
    [InlineData("void M([In] IOther a)", Generated, "void M(IOther a)", "passed")]
    [InlineData("void M([Out] IOther* a)", Generated, "void M(out IOther a)", "passed")]
    [InlineData("void M([In] IOther a)", Old, "void M(IOther a)", "incomplete", "IOther*", "IOther", "HAIRS cannot tell yet what Windows gets for this IOther.")]
    // HAIRS reads neither generated code nor packages.
    [InlineData("void M([In] HWND a)", Old, "void M(Empty a)", "incomplete", "HWND", "Empty", "HAIRS finds no fields in Empty. They may be in generated code, which HAIRS does not read.")]
    [InlineData("void M([In] HWND a)", Old, "void M(Half a)", "incomplete", "HWND", "Half", "HAIRS cannot tell yet what Windows gets for this Half. A part of it may be in generated code, which HAIRS does not read.")]
    [InlineData("void M([In] HWND a)", Old, "void M(Lost a)", "incomplete", "HWND", "Lost", "HAIRS does not find the type SafeLostHandle, the base of Lost. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("HWND M()", Old, "Parted M()", "passed")]
    [InlineData("void M([In] HWND a)", Old, "void M(Foreign? a)", "incomplete", "HWND", "Foreign", "HAIRS does not find the type Foreign. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("void M([In] HWND a)", Old, "void M(Foreign a)", "incomplete", "HWND", "Foreign", "HAIRS does not find the type Foreign. It reads the source files of the project, but no packages and no generated code.")]
    public void A_type_of_NET_becomes_one_of_Windows(string native, string import, string managed, string result, string? expected = null, string? actual = null, string? reason = null, string? property = null) =>
        Compare(native, Import(import, managed), result, property ?? (expected is null ? null : "parameter[0]"), expected, actual, reason);

    [Theory(Timeout = 600000)]
    [InlineData("void M([Out] int* a)", Generated, "void M(out int a)", "passed")]
    [InlineData("void M([In] int* a)", Generated, "void M(in int a)", "passed")]
    [InlineData("void M([In, Out] int* a)", Generated, "void M(ref int a)", "passed")]
    [InlineData("void M([In, Out] int* a)", Generated, "void M(int* a)", "passed")]
    [InlineData("void M([In] int* a)", Generated, "void M(out int a)", "incomplete", "parameter[0].direction", "in", "out", "Windows reads here, but C# does not hand over a value.")]
    [InlineData("void M([Out] int* a)", Generated, "void M(in int a)", "incomplete", "parameter[0].direction", "out", "in", "Windows writes here, but C# does not take over what it writes.")]
    [InlineData("void M([Out] int* a)", Generated, "void M(int a)", "failed", "parameter[0]", "int*", "int")]
    [InlineData("void M([In] int a)", Generated, "void M(in int a)", "failed", "parameter[0]", "int", "int*")]
    [InlineData("void M([Out] HWND* a)", Old, "void M([Out] nint a)", "incomplete", "parameter[0].direction", "out", "in", "For a plain value, [Out] changes nothing. If it is for what Windows writes, use out.")]
    // .NET hands over an array of numbers in its place, and copies one of structs with DllImport.
    [InlineData("void M([Out] int* a)", Old, "void M(int[] a)", "passed")]
    [InlineData("void M([Out] int* a)", Generated, "void M(int[] a)", "passed")]
    [InlineData("void M([Out] POINT* a)", Old, "void M(Point[] a)", "incomplete", "parameter[0].direction", "out", "in", "Windows writes here. Without [Out], .NET may not copy that back.")]
    [InlineData("void M([Out] POINT* a)", Old, "void M([Out] Point[] a)", "passed")]
    [InlineData("void M([In] POINT* a)", Old, "void M((int, int)[] a)", "failed", "parameter[0]", "POINT*", "(int, int)*", ".NET orders the fields of (int, int) by itself, so it cannot hand over the struct.")]
    [InlineData("void M([In] POINT* a)", Old, "void M(in Two<bool> a)", "failed", "parameter[0]", "POINT*", "Two<bool>*", "The runtime cannot hand over Two<bool>, because the struct is generic and has to be converted.")]
    [InlineData("void M([Out] POINT* a)", Generated, "void M(Point[] a)", "passed")]
    [InlineData("void M([Out] POINT* a)", Generated, "void M(Span<Point> a)", "passed")]
    [InlineData("void M([Out] POINT* a)", Generated, "void M(ReadOnlySpan<Point> a)", "incomplete", "parameter[0].direction", "out", "in", "Windows writes here, but C# does not take over what it writes.")]
    [InlineData("void M([Out] BOOL* a)", Old, "void M(bool[] a)", "incomplete", "parameter[0].direction", "out", "in", "Windows writes here. Without [Out], .NET may not copy that back.")]
    [InlineData("void M([Out] POINT* a)", Old, "void M(Pair a)", "passed")]
    [InlineData("void M([Out] FLAGS* a)", Old, "void M(FlagsClass a)", "incomplete", "parameter[0].direction", "out", "in", "Windows writes here. Without [Out], .NET may not copy that back.")]
    [InlineData("void M([Out] FLAGS* a)", Old, "void M([Out] FlagsClass a)", "passed")]
    [InlineData("void M([In] POINT* a)", Old, "void M(Half1 a)", "failed", "parameter[0].layout", "sequential(pack=8, size=0, bytes=8, align=4)[0:i4, 4:i4]", "i4", "The struct has 4 bytes in the code, and 8 in Windows.")]
    [InlineData("void M([In] POINT* a)", Old, "void M([Out] Pair a)", "incomplete", "parameter[0].direction", "in", "out", "Windows reads here. With [Out] alone, .NET may not hand over what is there.")]
    // The metadata knows which parameter has the length.
    [InlineData("void M([In, NativeArrayInfo(CountParamIndex = 1)] int* a, [In] int count, [In] int other)", Old, "void M([MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] int[] a, int count, int other)", "passed")]
    [InlineData("void M([In, NativeArrayInfo(CountParamIndex = 1)] int* a, [In] int count, [In] int other)", Old, "void M([MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] int[] a, int count, int other)", "failed",
        "parameter[0].length", "parameter[1]", "parameter[2]", "Windows counts in parameter[1], but the code names parameter[2].")]
    [InlineData("void M([In, NativeArrayInfo(CountParamIndex = 1)] int* a, [In] int count, [In] int other)", Generated, "void M([MarshalUsing(CountElementName = nameof(other))] int[] a, int count, int other)", "failed",
        "parameter[0].length", "parameter[1]", "parameter[2]", "Windows counts in parameter[1], but the code names parameter[2].")]
    // Windows can write the number of elements that are there into another parameter.
    [InlineData("void M([Out, NativeArrayInfo(CountParamIndex = 1)] int* a, [In] int count, [Out] int* found)", Generated, "void M([Out, MarshalUsing(CountElementName = nameof(found))] int[] a, int count, out int found)", "passed")]
    [InlineData("void M([In] int* a)", Old, "void M(int[] a)", "passed")]
    public void A_parameter_has_a_direction_and_a_length(string native, string import, string managed, string result, string? property = null, string? expected = null, string? actual = null, string? reason = null) =>
        Compare(native, Import(import, managed), result, property, expected, actual, reason);

    [Theory(Timeout = 600000)]
    // Without PreserveSig, .NET checks the HRESULT, and the method returns what the last parameter is for.
    [InlineData("HRESULT M([In] int a, [Out] int* b)", "int M(int a)", "passed")]
    [InlineData("HRESULT M([In] int a)", "void M(int a)", "passed")]
    [InlineData("HRESULT M([In] int a)", "int M(int a)", "failed", "parameterCount", "1", "2",
        "Without PreserveSig, .NET adds what the C# method returns as a last parameter. If the int is the HRESULT, the method needs PreserveSig.")]
    [InlineData("int M([In] int a)", "void M(int a)", "incomplete", "return", "int", "HRESULT", "Without PreserveSig, .NET takes the result for an HRESULT, but Windows returns int.")]
    [InlineData("[CanReturnMultipleSuccessValues] HRESULT M([In] int a)", "void M(int a)", "incomplete", "return", "HRESULT", "HRESULT",
        "Windows has several codes for success here. Without PreserveSig, the code does not see which one it was.")]
    // The runtime makes a number of a DateTime.
    [InlineData("HRESULT M([Out] double* a)", "DateTime M()", "passed")]
    [InlineData("HRESULT M([Out] Guid* a)", "Guid M()", "failed", "parameter[0]", "Guid*", "Guid*", "Without PreserveSig, the runtime cannot return a struct. Without PreserveSig, .NET adds what the C# method returns as a last parameter.")]
    public void DllImport_can_check_an_HRESULT(string native, string managed, string result, string? property = null, string? expected = null, string? actual = null, string? reason = null) =>
        Compare(native, Import("DllImport(\"user32.dll\", PreserveSig = false)", managed), result, property, expected, actual, reason);

    [Theory(Timeout = 600000)]
    // The runtime converts the fields of a struct. For generated code, they have to fit as they are.
    [InlineData("SECURITY", Old, "in Security", "passed")]
    [InlineData("SECURITY", Generated, "in Security", "failed", "At byte 8, Windows has a number of 4 bytes, and the code has a single byte.")]
    [InlineData("SECURITY", Generated, "in RawSecurity", "passed")]
    [InlineData("SECURITY", Old, "RawSecurity*", "passed")]
    [InlineData("SECURITY", Old, "Security*", "failed", "At byte 8, Windows has a number of 4 bytes, and the code has a single byte.")]
    [InlineData("FLAGS", Old, "in Flags", "passed")]
    [InlineData("FLAGS", Old, "in PlainFlags", "incomplete",
        "At byte 4, Windows has a single byte, and the code has a number of 4 bytes. Some of these bytes are unused in Windows, so they can have any content. In a struct, bool becomes BOOL unless MarshalAs says otherwise.", "x64")]
    [InlineData("NAMED", Old, "in Named", "passed")]
    [InlineData("NAMED", Old, "in AnsiNamed", "failed", "The struct has 36 bytes in the code, and 68 in Windows.")]
    [InlineData("NAMED", Old, "in Letters", "passed")]
    [InlineData("NAMED", Old, "in Fixed", "passed")]
    [InlineData("NAMED", Generated, "in Fixed", "passed")]
    [InlineData("NAMED", Generated, "in Raw", "passed")]
    [InlineData("NAMED", Generated, "in Inline", "passed")]
    [InlineData("NAMED", Generated, "in Named", "incomplete", "HAIRS cannot tell the layout of Named because of its field Named.Name. HAIRS cannot tell yet what Windows gets for this string.")]
    [InlineData("TIGHT", Generated, "in Tight", "passed")]
    [InlineData("TIGHT", Generated, "in SwappedTight", "failed", "At byte 0, Windows has a single byte, and the code has a number of 4 bytes.")]
    [InlineData("TIGHT", Generated, "in Loose", "failed", "The struct has 8 bytes in the code, and 5 in Windows.")]
    [InlineData("POINT", Generated, "in Point", "passed")]
    [InlineData("POINT", Generated, "in Cut", "failed", "At byte 4, Windows has a number of 4 bytes, and the code has a number of 2 bytes.")]
    // The runtime hands over a generic struct only if there is nothing to convert. Inside of another struct, it does both.
    [InlineData("POINT", Old, "in Two<int>", "passed")]
    [InlineData("POINT", Generated, "in Two<int>", "passed")]
    [InlineData("POINT", Old, "in Both", "passed")]
    [InlineData("POINT", Generated, "in Both", "failed", "The struct has 2 bytes in the code, and 8 in Windows.")]
    // The code can name the parts of a number as well.
    [InlineData("SECURITY", Generated, "in Viewed", "passed")]
    [InlineData("POINT", Generated, "in Overlaid", "incomplete", "At byte 2, the code has a number of 4 bytes, and Windows has one at byte 0.")]
    [InlineData("SECURITY", Generated, "in PartlyViewed", "incomplete", "At byte 0, Windows has a number of 4 bytes, and the code has a number of 2 bytes.")]
    [InlineData("SECURITY", Generated, "in Misplaced", "incomplete", "At byte 4, Windows has no field, and the code has a number of 4 bytes.", "x64")]
    [InlineData("TWO", Generated, "in Parts", "failed", "At byte 12, Windows has a number of 4 bytes, and the code has a number of 2 bytes.")]
    [InlineData("TWO", Generated, "in Moved", "failed", "At byte 4, the code has a number of 8 bytes, and Windows has one at byte 0.")]
    [InlineData("POINT", Generated, "in Halves", "incomplete", "At byte 0, Windows has a number of 4 bytes, and the code has a number of 2 bytes.")]
    [InlineData("POINT", Generated, "in Triple", "incomplete", "The struct begins like the one in Windows, but has 12 bytes instead of 8. Some methods take a longer struct as well.")]
    // A struct with a field for its size can be one of an earlier version.
    [InlineData("VERSIONED", Generated, "in Versioned", "passed")]
    [InlineData("VERSIONED", Generated, "in Earlier", "incomplete", "The struct begins like the one in Windows, but has only 12 of 32 bytes. That is fine as long as the code says so in cbSize.")]
    [InlineData("VERSIONED", Generated, "in Padded", "incomplete", "The struct begins like the one in Windows, but has only 24 of 32 bytes. That is fine as long as the code says so in cbSize.", "x64")]
    [InlineData("VERSIONED", Generated, "in Later", "incomplete", "The struct begins like the one in Windows, but has 40 bytes instead of 32. Some methods take a longer struct as well.")]
    [InlineData("VERSIONED", Generated, "in Wrong", "failed", "The struct has 8 bytes in the code, and 32 in Windows.")]
    // In an array, nothing else says where the next one begins.
    [InlineData("VERSIONED", Generated, "Earlier[]", "incomplete", "The struct begins like the one in Windows, but has only 12 of 32 bytes. That is fine as long as the code says so in cbSize.")]
    [InlineData("VERSIONED", Generated, "Later[]", "incomplete", "The struct begins like the one in Windows, but has 40 bytes instead of 32. Some methods take a longer struct as well.")]
    [InlineData("POINT", Generated, "Triple[]", "failed", "The struct has 12 bytes in the code, and 8 in Windows.")]
    // One element can stand for several in Windows.
    [InlineData("POINT", Generated, "Line[]", "incomplete", "An element has 16 bytes in the code, and 8 in Windows. That is fine as long as the code counts those of Windows.")]
    [InlineData("CORNERS", Generated, "Point[]", "incomplete", "An element has 8 bytes in the code, and 16 in Windows. That is fine as long as the code counts those of Windows.")]
    [InlineData("POINT", Generated, "Uneven[]", "failed", "The struct has 16 bytes in the code, and 8 in Windows.")]
    // .NET orders the fields of a tuple by itself.
    [InlineData("POINT", Old, "in Tupled", "failed", ".NET cannot hand over Tupled because of its field Tupled.Value. .NET orders the fields of (int, int) by itself, so it cannot hand over the struct.")]
    [InlineData("POINT", Generated, "in Tupled", "incomplete", "HAIRS cannot tell the layout of Tupled because of its field Tupled.Value. .NET orders the fields of (int, int) by itself.")]
    // Behind a plain pointer, there can be more than the struct. Behind a reference, there is nothing else.
    [InlineData("LINK", Generated, "in Handle", "failed", "The struct has 4 bytes in the code, and 8 in Windows.")]
    [InlineData("LINK", Generated, "Handle*", "incomplete", "The struct begins like the one in Windows, but has only 4 of 8 bytes. That is fine as long as the memory behind it belongs to it as well.")]
    // Windows declares only the first element of a list at the end.
    [InlineData("LISTED", Generated, "in One", "passed")]
    [InlineData("LISTED", Generated, "in Four", "passed")]
    [InlineData("LISTED", Generated, "in Count", "incomplete", "The struct leaves out the list at the end of LISTED. That is fine as long as Windows does not need it here.")]
    [InlineData("POINTS", Generated, "in Count", "incomplete", "The struct leaves out the list at the end of POINTS. That is fine as long as Windows does not need it here.")]
    // In a union, one of the alternatives is enough.
    [InlineData("INPUT", Old, "in Input", "passed")]
    [InlineData("INPUT", Old, "in Input", "passed", null, "x64")]
    [InlineData("INPUT", Old, "in AnyInput", "passed", null, "x64")]
    [InlineData("INPUT", Old, "in ShiftedInput", "failed", "At byte 28, the code has a pointer, and Windows has one at byte 24.", "x64")]
    [InlineData("INPUT", Old, "in ShiftedInput", "passed", null, "x86")]
    [InlineData("WIDE", Generated, "in WideNumber", "passed", null, "x64")]
    [InlineData("WIDE", Generated, "in WidePointers", "passed", null, "x64")]
    [InlineData("WIDE", Generated, "in WideCut", "failed", "At byte 4, Windows has a number of 4 bytes, and the code has a number of 8 bytes.", "x64")]
    [InlineData("INPUT", Old, "in ShortInput", "failed", "The struct has 16 bytes in the code, and 40 in Windows.", "x64")]
    [InlineData("CELL", Old, "in WideCell", "passed")]
    // The framework has some structs of Windows as well.
    [InlineData("POINT", Generated, "in System.Drawing.Point", "passed")]
    [InlineData("FILETIME", Old, "in System.Runtime.InteropServices.ComTypes.FILETIME", "passed")]
    public void A_struct_has_the_layout_that_its_converter_makes(string native, string import, string managed, string result, string? reason = null, string? platform = null)
    {
        Win32PInvoke.Evidence evidence = Check($"void M([In] {native}* a)", Import(import, $"void M({managed} a)"), platform: platform);
        AssertProperty(evidence, result == "passed" ? null : "parameter[0].layout", null, null, reason, result);
    }

    // What the fields are for does not show in the layout.
    [Theory(Timeout = 600000)]
    [InlineData("CLASS", Old, "in Class", "passed")]
    [InlineData("CLASS", Old, "in RawClass", "passed")]
    [InlineData("CLASS", Generated, "in FastClass", "passed")]
    [InlineData("CLASS", Old, "in WideClass", "failed", 8, "WNDPROC", "WideHandler", "In the function, its parameter[0] is long, and Windows has int.")]
    [InlineData("CLASS", Generated, "in SlowClass", "failed", 8, "WNDPROC", "delegate* unmanaged[Cdecl]<int, int>", "Windows calls the function with StdCall, and the code says Cdecl.")]
    [InlineData("CLASS", Old, "in AnsiClass", "failed", 16, "PWSTR", "PSTR", "In a struct, string becomes PSTR unless CharSet or MarshalAs says otherwise.")]
    [InlineData("BLOB", Generated, "in RawBlob", "passed")]
    [InlineData("BLOB", Old, "in Blob", "failed", 8, "byte*", "SAFEARRAY*", "In a struct, byte[] becomes SAFEARRAY* unless MarshalAs says otherwise.")]
    [InlineData("NODE", Generated, "in Node", "passed")]
    [InlineData("NODE", Generated, "in CutNode", "failed", 0, "NODE*", "CutNode*", "At byte 8, Windows has POINT*, and the code has Cut*. At byte 4, Windows has a number of 4 bytes, and the code has a number of 2 bytes.")]
    [InlineData("OWNER", Old, "in Owner", "passed")]
    [InlineData("OWNER", Old, "in Stranger", "failed", 0, "IOther*", "IStrangerOld*", null)]
    [InlineData("TEXTS", Old, "in Texts", "failed", 8, "PSTR", "PWSTR", null)]
    [InlineData("EITHER", Old, "in Either", "passed")]
    [InlineData("EITHER", Old, "in EitherText", "passed")]
    [InlineData("EITHER", Old, "in EitherWrong", "failed", 0, "WNDPROC", "WideHandler", "In the function, its parameter[0] is long, and Windows has int.")]
    // Two fields can have the same place, but it is one result.
    [InlineData("EITHER", Old, "in EitherWrongs", "failed", 0, "WNDPROC", "WideHandler", "In the function, its parameter[0] is long, and Windows has int.")]
    [InlineData("CELL", Old, "in Cell", "incomplete", 0, "wchar_t", "CHAR", "Windows has characters of two bytes and of a single byte in this place. In a struct, char becomes CHAR unless CharSet or MarshalAs says otherwise.")]
    public void The_fields_of_a_struct_lead_to_something(string native, string import, string managed, string result, int? place = null, string? expected = null, string? actual = null, string? reason = null) =>
        AssertProperty(Check($"void M([In] {native}* a)", Import(import, $"void M({managed} a)"), platform: "x64"), place is null ? null : $"parameter[0].layout[{place}]", expected, actual, reason, result);

    // The metadata often has only the struct for ANSI text, also for a function that takes the other one. A letter or another text says more.
    [Theory(Timeout = 600000)]
    [InlineData("void M([In] RECORDA* a)", "void M(in RecordA a)", "incomplete", "layout", "The metadata has RECORDA here, and the code fits only that one. " + OftenAnsi)]
    [InlineData("void M([In] RECORDA* a)", "void M(in RecordW a)", "incomplete", "layout", "The metadata has RECORDA here, and the code fits RECORDW. " + OftenAnsi)]
    [InlineData("void M([In] RECORDA* a)", "void M(in RawRecord a)", "passed")]
    [InlineData("void M([In] RECORDA* a)", "void M(in Parts a)", "failed", "layout", "At byte 8, Windows has a pointer, and the code has a number of 2 bytes.")]
    [InlineData("void M([In] RECORDA* a)", "void M(in Count a)", "failed", "layout", "The struct has 4 bytes in the code, and 16 in Windows.")]
    [InlineData("void M([In] RECORDS* a)", "void M(in Records a)", "incomplete", "layout[0]", "The metadata has RECORDA here, and the code fits RECORDW. " + OftenAnsi)]
    [InlineData("void M([In] RECORDW* a)", "void M(in RecordW a)", "passed")]
    [InlineData("void M([In] RECORDW* a)", "void M(in RecordA a)", "failed", "layout[8]")]
    [InlineData("void MA([In] RECORDA* a)", "void MA(in RecordA a)", "passed")]
    [InlineData("void MA([In] RECORDA* a)", "void MA(in RecordW a)", "failed", "layout[8]")]
    [InlineData("void M([In] RECORDA* a, [In] PSTR b)", "void M(in RecordA a, byte* b)", "passed")]
    [InlineData("void M([In] RECORDA* a, [In] PSTR b)", "void M(in RecordW a, byte* b)", "failed", "layout[8]")]
    [InlineData("void M([In] RECORDA* a, [In] PSTR b, [In] PWSTR c)", "void M(in RecordA a, byte* b, char* c)", "incomplete", "layout", "The metadata has RECORDA here, and the code fits only that one. " + OftenAnsi)]
    public void The_metadata_can_name_the_wrong_one_of_two_structs(string native, string managed, string result, string? property = null, string? reason = null) =>
        AssertProperty(Check(native, Import("DllImport(\"user32.dll\", ExactSpelling = true)", managed), platform: "x64", entryPoint: native.Contains("MA(", StringComparison.Ordinal) ? "MA" : "M"),
            property is null ? null : "parameter[0]." + property, null, null, reason, result);

    private const string OftenAnsi = "The metadata often names the one for ANSI text, also where Windows takes RECORDW.";

    // .NET loads a struct only if every object has a place of its own in its memory. In an inner struct, the objects come first there.
    [Theory(Timeout = 600000)]
    [InlineData("uint:0 string:8")]
    [InlineData("uint:0 string:4", 1, "An object cannot be at byte 4, because that is no multiple of 8.")]
    [InlineData("string:0 IntPtr:0", 0, "An object cannot share its place with a number, as it does with F1.")]
    [InlineData("string:0 string:0")]
    [InlineData("string:0 byte:7", 0, "An object cannot share its place with a number, as it does with F1.")]
    [InlineData("string:0 byte:8")]
    [InlineData("Guid:0 string:8", 1, "An object cannot share its place with a number, as it does with F0.")]
    [InlineData("Guid:0 string:16")]
    [InlineData("bool:7 string:8")]
    [InlineData("Inner:0 int:0", 0, "An object cannot share its place with a number, as it does with F1.")]
    [InlineData("Inner:0 int:8")]
    [InlineData("Inner:4", 0, "An object cannot be at byte 4, because that is no multiple of 8.")]
    [InlineData("Inner:0 string:0")]
    [InlineData("Inner:0 string:0 string:8", 2, "An object cannot share its place with a number, as it does with F0.")]
    [InlineData("Inner:0 Inner:0")]
    public void The_runtime_refuses_a_struct_like_HAIRS(string fields, int? refused = null, string? reason = null)
    {
        var places = fields.Split(' ').Select(field => field.Split(':')).ToArray();
        ModuleBuilder module = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Places"), AssemblyBuilderAccess.RunAndCollect).DefineDynamicModule("Places");
        TypeBuilder inner = Define("Inner", TypeAttributes.SequentialLayout), outer = Define("Mine", TypeAttributes.ExplicitLayout);
        inner.DefineField("Number", typeof(int), FieldAttributes.Public);
        inner.DefineField("Text", typeof(string), FieldAttributes.Public);
        var types = new Dictionary<string, Type>
        {
            ["uint"] = typeof(uint), ["int"] = typeof(int), ["byte"] = typeof(byte), ["bool"] = typeof(bool), ["Guid"] = typeof(Guid), ["IntPtr"] = typeof(IntPtr), ["string"] = typeof(string), ["Inner"] = inner.CreateType(),
        };
        foreach (string[] place in places)
            outer.DefineField("F" + outer.Name + place[1] + place[0], types[place[0]], FieldAttributes.Public).SetOffset(int.Parse(place[1], CultureInfo.InvariantCulture));
        Exception? exception = Record.Exception(() => Activator.CreateInstance(outer.CreateType()));
        Assert.Equal(reason is null ? null : typeof(TypeLoadException), exception?.GetType());

        string declared = string.Join(" ", places.Select((place, index) => $"[FieldOffset({place[1]})] public {place[0]} F{index};"));
        AssertProperty(Check("void M([In] void* a)", $"{Import(Old, "void M(ref Mine a)")} [StructLayout(LayoutKind.Explicit)] public struct Mine {{ {declared} }} public struct Inner {{ public int Number; public string Text; }}", platform: "x64"),
            reason is null ? null : "parameter[0]", null, null, $".NET cannot hand over Mine because of its field Mine.F{refused}. {reason}", reason is null ? "passed" : "failed");

        TypeBuilder Define(string name, TypeAttributes layout) => module.DefineType(name, TypeAttributes.Public | TypeAttributes.Sealed | layout, typeof(ValueType));
    }

    // Some fields leave the layout open, and with some of them, no call works.
    [Theory(Timeout = 600000)]
    [InlineData("WithBuilder", "failed", ".NET cannot hand over WithBuilder because of its field WithBuilder.Data. The runtime does not accept a StringBuilder in a struct.")]
    [InlineData("Around", "failed", ".NET cannot hand over Around because of its field WithBuilder.Data. The runtime does not accept a StringBuilder in a struct.")]
    [InlineData("WithReference", "failed", ".NET cannot hand over WithReference because of its field WithReference.Data. The runtime does not accept a HandleRef in a struct.")]
    [InlineData("WithGeneric", "failed", ".NET cannot hand over WithGeneric because of its field WithGeneric.Data. .NET makes no function of a generic delegate, and Action<int> is one.")]
    [InlineData("WithMarkedGuid", "failed", ".NET cannot hand over WithMarkedGuid because of its field WithMarkedGuid.Data. .NET does not accept UnmanagedType.LPStruct for Guid.")]
    [InlineData("WithWindows", "failed", ".NET cannot hand over WithWindows because of its field WithWindows.Data. The runtime cannot hand over an array of Window.")]
    [InlineData("WithPairs", "incomplete", "HAIRS cannot tell the layout of WithPairs because of its field WithPairs.Data. HAIRS cannot tell yet what Windows gets for a Pair in an array.")]
    // A type that HAIRS does not find can be an object or a number.
    [InlineData("WithForeign", "incomplete", "HAIRS cannot tell the layout of WithForeign because of its field WithForeign.Data. HAIRS does not find the type Foreign. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("WithForeignOrNone", "incomplete", "HAIRS cannot tell the layout of WithForeignOrNone because of its field WithForeignOrNone.Data. HAIRS does not find the type Foreign. It reads the source files of the project, but no packages and no generated code.")]
    public void A_field_can_leave_the_layout_open(string type, string result, string reason) =>
        AssertProperty(Check("void M([In] BLOB* a)", Import(Old, $"void M(in {type} a)")), "parameter[0].layout", null, null, reason, result);

    // After the call, .NET reads a struct again that Windows has changed. Not everything in it can come back.
    [Theory(Timeout = 600000)]
    [InlineData("void M([In] CLASS* a)", "void M(ref Class a)", "passed")]
    [InlineData("void M([Out] CLASS* a)", "void M(out RawClass a)", "passed")]
    [InlineData("void M([Out] CLASS* a)", "void M(out Class a)", "incomplete", ReleasesFields)]
    [InlineData("void M([In, Out] CLASS* a)", "void M(ref Class a)", "incomplete", ReleasesFields)]
    [InlineData("void M([Out] CLASS* a)", "void M([Out] Class[] a)", "incomplete", ReleasesFields)]
    [InlineData("void M([In] HELD* a)", "void M(in Held a)", "passed")]
    [InlineData("void M([Out] HELD* a)", "void M(out Held a)", "failed", "The runtime cannot make an object for the handle that Windows puts into Held.")]
    [InlineData("void M([In, Out] HELD* a)", "void M(ref Held a)", "incomplete",
        "Windows writes here. If it changes the handle in the struct, .NET throws an exception, because it cannot make an object for it there.")]
    public void What_Windows_puts_into_a_struct_has_to_come_back(string native, string managed, string result, string? reason = null) =>
        AssertProperty(Check(native, Import(Old, managed), platform: "x64"), result == "passed" ? null : "parameter[0]", null, null, reason, result);

    private const string ReleasesFields = "Windows writes here. After the call, .NET releases the text in the struct, as if it came from CoTaskMemAlloc. That is fine only if Windows leaves these pointers alone. An IntPtr avoids it.";

    [Theory(Timeout = 600000)]
    [InlineData("void M([In] POINT a)", "void M(Point a)", "passed")]
    [InlineData("void M([In] POINT a)", "void M(Triple a)", "failed", "parameter[0].layout", "The struct has 12 bytes in the code, and 8 in Windows.")]
    [InlineData("void M([In] POINT a)", "void M(in Point a)", "failed", "parameter[0]", "Windows has 8 bytes here, and the code has as many bytes as a pointer.")]
    [InlineData("void M([In] POINT* a)", "void M(Point a)", "failed", "parameter[0]", "Windows has as many bytes as a pointer here, and the code has 8 bytes.")]
    // Numbers can stand for the fields of a struct, if there are enough.
    [InlineData("void M([Out] POINT* a)", "void M(out int a)", "failed", "parameter[0]", "POINT has 8 bytes, and int only 4.")]
    [InlineData("void M([Out] POINT* a)", "void M(int* a)", "incomplete", "parameter[0]", "POINT has 8 bytes, and int only 4. That is fine only if the pointer leads to several of them.")]
    [InlineData("void M([Out] POINT* a)", "void M(out long a)", "incomplete", "parameter[0]", "Only one of POINT and long is a struct.")]
    [InlineData("void M([Out] POINT* a)", "void M(byte* a)", "incomplete", "parameter[0]", "One pointer leads to bytes, and those can be anything, also POINT.")]
    [InlineData("void M([Out] POINT* a)", "void M(nint a)", "passed")]
    [InlineData("void M([In] long a)", "void M(Point a)", "passed")]
    // Around a single field, a struct is the same as the field itself. Eight bytes fit a pointer only in some builds.
    [InlineData("void M([In] HOLDER a)", "void M(nint a)", "passed")]
    [InlineData("void M([In] HOLDER a)", "void M(long a)", "incomplete", "parameter[0]", "long has the size of HOLDER only in some builds.")]
    [InlineData("void M([In] HOLDER a)", "void M(long a)", "incomplete", "parameter[0]", "long has the size of HOLDER only in some builds.", "x64")]
    [InlineData("void M([In] HWND a)", "void M(Code64 a)", "incomplete", "parameter[0]", "Code64 has the size of HWND only in some builds.", "x64")]
    [InlineData("void M([In] HWND a)", "void M(Pieces a)", "incomplete", "parameter[0]", "Pieces can have the size of HWND, but only one of them is a struct.", "x64")]
    [InlineData("void M([In] REGHANDLE a)", "void M(REGHANDLE a)", "incomplete", "parameter[0]", "REGHANDLE has the size of the one in Windows only in some builds.", "x64")]
    [InlineData("void M([In] long a)", "void M(Pieces a)", "passed", null, null, "x64")]
    public void A_struct_is_handed_over_as_such_or_as_a_pointer(string native, string managed, string result, string? property = null, string? reason = null, string? platform = null)
    {
        foreach (string import in new[] { Generated, Old })
            AssertProperty(Check(native, Import(import, managed), platform: platform), property, null, null, reason, result);
    }

    [Theory(Timeout = 600000)]
    [InlineData("WNDPROC", Generated, "delegate* unmanaged<int, int>", "passed")]
    [InlineData("WNDPROC", Generated, "delegate* unmanaged[Stdcall]<int, int>", "passed")]
    [InlineData("WNDPROC", Generated, "delegate* unmanaged[Cdecl]<int, int>", "failed", "Windows calls the function with StdCall, and the code says Cdecl.")]
    [InlineData("WNDPROC", Generated, "delegate*<int, int>", "failed", "Windows calls the function with StdCall, and the code says the convention of C#.")]
    [InlineData("WNDPROC", Generated, "delegate* unmanaged<int, int, int>", "failed", "Windows calls the function with 1 parameter, and the code has 2.")]
    [InlineData("WNDPROC", Generated, "delegate* unmanaged<int, void>", "failed", "In the function, its result is void, and Windows has int. Windows reads what the function returns, and the code returns nothing.")]
    [InlineData("WNDPROC", Generated, "nint", "passed")]
    [InlineData("WNDPROC", Generated, "Handler", "passed")]
    [InlineData("WNDPROC", Old, "Handler", "passed")]
    [InlineData("WNDPROC", Old, "WideHandler", "failed", "In the function, its parameter[0] is long, and Windows has int.")]
    [InlineData("WNDPROC", Old, "Plain", "failed", "Windows calls the function with StdCall, and the code says Cdecl.")]
    [InlineData("CPROC", Old, "Plain", "passed")]
    [InlineData("CPROC", Old, "Handler", "failed", "Windows calls the function with Cdecl, and the code says StdCall.")]
    // Windows hands a text to the delegate, and its CharSet says how the runtime reads it.
    [InlineData("ENUMPROC", Old, "UnicodeEnumerate", "passed")]
    [InlineData("ENUMPROC", Unicode, "Enumerate", "failed", "In the function, its parameter[1] is PSTR, and Windows has PWSTR. In a delegate, string becomes PSTR unless CharSet or MarshalAs says otherwise.")]
    [InlineData("ENUMPROC", Generated, "delegate* unmanaged<nint, char*, Point*, int>", "passed")]
    [InlineData("ENUMPROC", Generated, "delegate* unmanaged<nint, char*, Cut*, int>", "failed", "In the function, its parameter[2] is Cut*, and Windows has POINT*. At byte 4, Windows has a number of 4 bytes, and the code has a number of 2 bytes.")]
    // This name stands for any function.
    [InlineData("FARPROC", Generated, "delegate* unmanaged<long, void>", "passed")]
    [InlineData("GETPROC", Generated, "delegate* unmanaged<delegate* unmanaged<int, int>, void>", "incomplete",
        "In the function, its parameter[0] is delegate* unmanaged<int, int>, and Windows has WNDPROC. HAIRS does not compare a function that another function gets.")]
    // What the class of a handle can do in an import, it cannot do here.
    [InlineData("OPENPROC", Old, "Open", "passed")]
    [InlineData("OPENPROC", Old, "OpenWindow", "failed", "In the function, its parameter[0] is Window, and Windows has HANDLE. " + NoHandles)]
    [InlineData("OPENPROC", Old, "OpenReference", "failed", "In the function, its parameter[0] is HandleRef, and Windows has HANDLE. " + NoHandles)]
    [InlineData("OPENPROC", Old, "OpenedWindow", "failed", "In the function, its result is Window, and Windows has HANDLE. " + NoHandles)]
    [InlineData("CPROC", Old, "PlainWindow", "failed", "In the function, its result is Window, and Windows has void. " + NoHandles)]
    [InlineData("HELDPROC", Old, "OfRawHeld", "passed")]
    [InlineData("HELDPROC", Old, "OfHeld", "failed", "In the function, its parameter[0] is Held*, and Windows has HELD*. " + NoHandles)]
    // What Windows hands over has to arrive, and what it expects has to come back. Often, the metadata does not know the direction.
    [InlineData("FILLPROC", Old, "Fill", "passed")]
    [InlineData("FILLPROC", Old, "FillBoth", "passed")]
    [InlineData("FILLPROC", Old, "FillRaw", "passed")]
    [InlineData("FILLPROC", Generated, "delegate* unmanaged<Point*, uint*, uint*, void>", "passed")]
    [InlineData("FILLPROC", Old, "FillAll", "incomplete", "In the function, its parameter[0] goes the wrong way. Windows hands over a value, but C# does not get it.")]
    [InlineData("FILLPROC", Old, "FillNothing", "incomplete", "In the function, its parameter[1] goes the wrong way. Windows expects a value, but C# does not hand one back.")]
    // Nobody reads a number that the function returns without need. A double would stay on the stack of an x86 processor.
    [InlineData("FILLPROC", Old, "FillNumber", "incomplete", "In the function, its result is int, and Windows has void. Windows ignores the result.")]
    [InlineData("FILLPROC", Old, "FillDouble", "failed", "In the function, its result is double, and Windows has void.")]
    // An array from Windows needs its length.
    [InlineData("DATAPROC", Old, "SizedData", "passed")]
    [InlineData("DATAPROC", Old, "Data", "incomplete", "In the function, its parameter[0] is an array. MarshalAs does not say how many elements there are, so C# gets only the first one.")]
    [InlineData("DATAPROC", Old, "MissizedData", "failed", "In the function, its parameter[0] is an array. Windows counts in parameter[1], but the code names parameter[2].")]
    [InlineData("DATAPROC", Old, "SwappedData", "failed", "In the function, its parameter[1] has the name other. Windows has other as parameter[2].")]
    [InlineData("WNDPROC", Old, "Action<int>", "failed", ".NET makes no function of a generic delegate, and Action<int> is one.")]
    [InlineData("WNDPROC", Generated, "Action<int>", "failed", ".NET makes no function of a generic delegate, and Action<int> is one.")]
    [InlineData("ENUMPROC", Old, "Enumerate", "failed", Ansi, "[module: DefaultCharSet(CharSet.Unicode)]")]
    [InlineData("ENUMPROC", Old, "MarkedEnumerate", "failed", Ansi, "[module: DefaultCharSet(CharSet.Unicode)]")]
    public void A_function_that_Windows_calls_has_a_signature_as_well(string native, string import, string managed, string result, string? reason = null, string assembly = "") =>
        AssertProperty(Check($"void M([In] {native} a)", Import(import, $"void M({managed} a)"), assembly: assembly), result == "passed" ? null : "parameter[0]", null, null, reason, result);

    private const string NoHandles = "Windows calls the function, and there .NET cannot make or return an object for a handle.";
    private const string Ansi = "In the function, its parameter[1] is PSTR, and Windows has PWSTR. In a delegate, string becomes PSTR unless CharSet or MarshalAs says otherwise.";

    // The module decides about text in structs and imports, but not in delegates.
    [Theory(Timeout = 600000)]
    [InlineData("", "failed")]
    [InlineData("[module: DefaultCharSet(CharSet.Unicode)]", "passed")]
    public void A_struct_has_the_default_of_its_module(string assembly, string result) =>
        AssertProperty(Check("void M([In] EITHER* a)", Import(Old, "void M(in Text a)"), assembly: assembly), result == "passed" ? null : "parameter[0].layout[0]", "PWSTR", "PSTR",
            "In a struct, string becomes PSTR unless CharSet or MarshalAs says otherwise.", result);

    [Theory(Timeout = 600000)]
    // Some functions and some structs are not there on every processor, or are different there.
    [InlineData("x86", "Limited", "int", "incomplete", "platform", "x64 and ARM64", "x86", "Windows has the function only for x64 and ARM64. Code for another processor must not call it.")]
    [InlineData(null, "Limited", "int", "incomplete", "platform", "x64 and ARM64", "any", "Windows has the function only for x64 and ARM64. Code for another processor must not call it.")]
    [InlineData("x64", "Limited", "int", "passed")]
    [InlineData("ARM64", "Limited", "int", "passed")]
    [InlineData("x86", "Several", "int", "passed")]
    [InlineData("x86", "Several", "long", "failed", "parameter[0]", "int", "long")]
    [InlineData("x64", "Several", "long", "passed")]
    [InlineData("x64", "Several", "int", "failed", "parameter[0]", "long", "int")]
    public void A_function_can_depend_on_the_processor(string? platform, string function, string type, string result, string? property = null, string? expected = null, string? actual = null, string? reason = null)
    {
        const string other = "[DllImport(\"USER32.dll\", ExactSpelling = true)] ";
        Win32PInvoke.Evidence evidence = Check("[SupportedArchitecture(Architecture.X64 | Architecture.Arm64)] void Limited(int a); " +
            other + "[SupportedArchitecture(Architecture.X86)] public static extern void Several(int a); " +
            other + "[SupportedArchitecture(Architecture.X64 | Architecture.Arm64)] public static extern void Several(long a)",
            Import(Generated, $"void {function}({type} a)"), platform: platform, entryPoint: function);
        AssertProperty(evidence, property, expected, actual, reason, result);
        if (platform is null)
            return;
        Win32PInvoke.Evidence open = Check("void Limited(int a); " + other + "[SupportedArchitecture(Architecture.X86)] public static extern void Several(int a); " +
            other + "[SupportedArchitecture(Architecture.X64 | Architecture.Arm64)] public static extern void Several(long a)", Import(Generated, "void Several(int a)"), entryPoint: "Several");
        Assert.Equal(("incomplete", "The metadata has Several once for each processor. Select one with --platform."), (open.Result, open.Problem));
    }

    [Theory(Timeout = 600000)]
    [InlineData("void M([MarshalAs(UnmanagedType.LPStr)] string a)", "passed")]
    [InlineData("void M([MarshalAs(UnmanagedType.LPStr)] string a, int b)", "incomplete", "1", "2", "Windows takes any number of further parameters, and HAIRS cannot tell whether these are right.")]
    [InlineData("void M()", "failed", "1", "0")]
    public void Some_functions_take_any_number_of_parameters(string managed, string result, string? expected = null, string? actual = null, string? reason = null) =>
        AssertProperty(Check("void M([In] PSTR a, __arglist)", Import("DllImport(\"user32.dll\", CallingConvention = CallingConvention.Cdecl)", managed), options: ", CallingConvention = CallingConvention.Cdecl"),
            result == "passed" ? null : "parameterCount", expected, actual, reason, result);

    // Without runtime marshalling, DllImport hands over everything as it is, and refuses what it would have to convert.
    [Theory(Timeout = 600000)]
    [InlineData("void M([In] BOOLEAN a)", Old, "void M(bool a)", "passed")]
    [InlineData("void M([In] BOOL a)", Old, "void M(bool a)", "failed", "parameter[0]", "Windows has 4 bytes here, and the code has a single byte.")]
    [InlineData("void M([In] BOOL a)", Old, "void M([MarshalAs(UnmanagedType.Bool)] bool a)", "failed", "parameter[0]", "Windows has 4 bytes here, and the code has a single byte.")]
    [InlineData("void M([In] char a)", Old, "void M(char a)", "passed")]
    [InlineData("void M([In] PWSTR a)", Unicode, "void M(string a)", "failed", "parameter[0]", "The project uses DisableRuntimeMarshalling, so .NET cannot hand over this string.")]
    [InlineData("void M([Out] int* a)", Old, "void M(out int a)", "failed", "parameter[0]", "The project uses DisableRuntimeMarshalling, so .NET cannot hand over a reference.")]
    [InlineData("void M([Out] int* a)", Old, "void M(int* a)", "passed")]
    [InlineData("void M([In] SECURITY* a)", Old, "void M(RawSecurity* a)", "passed")]
    [InlineData("void M([In] HWND a)", Old, "void M(Window a)", "failed", "parameter[0]", "The project uses DisableRuntimeMarshalling, so .NET cannot hand over this Window.")]
    [InlineData("void M([In] HWND a)", Old, "void M(HandleRef a)", "failed", "parameter[0]", "The project uses DisableRuntimeMarshalling, so .NET cannot hand over this HandleRef.")]
    [InlineData("void M([In] IOther a)", Old, "void M(IOther a)", "failed", "parameter[0]", "The project uses DisableRuntimeMarshalling, so .NET cannot hand over this IOther.")]
    [InlineData("HRESULT M()", "DllImport(\"user32.dll\", PreserveSig = false)", "void M()", "failed", "return", "The project uses DisableRuntimeMarshalling, so .NET refuses PreserveSig = false.")]
    [InlineData("void M([In] HWND a)", Generated, "void M(Window a)", "passed")]
    [InlineData("void M([In] int a)", "DllImport(\"user32.dll\", SetLastError = true)", "void M(int a)", "failed", "setLastError", "The project uses DisableRuntimeMarshalling, so .NET refuses SetLastError.")]
    // Generated code converts by itself, and needs this for a char.
    [InlineData("void M([In] PWSTR a)", Utf16, "void M(string a)", "passed")]
    [InlineData("void M([Out] int* a)", Generated, "void M(out int a)", "passed")]
    [InlineData("void M([In] char a)", Generated, "void M(char a)", "passed")]
    [InlineData("void M([Out] PWSTR a)", Generated, "void M(Span<char> a)", "passed")]
    public void A_project_can_do_without_the_runtime(string native, string import, string managed, string result, string? property = null, string? reason = null) =>
        AssertProperty(Check(native, Import(import, managed), assembly: "[assembly: DisableRuntimeMarshalling]"), property, null, null, reason, result);

    // The import that the source generator of the SDK has written is the one that counts. It becomes metadata, and HAIRS has to
    // read the same from the code.
    [Fact(Timeout = 600000)]
    public void The_source_generator_reads_an_import_like_HAIRS()
    {
        var methods = typeof(ImportSample).GetMethods(BindingFlags.Static | BindingFlags.NonPublic).Where(method => method.Name[0] != '<').ToArray();
        Assert.Equal(13, methods.Length);
        foreach (MethodInfo method in methods)
        {
            // If there is nothing to convert, the method is the import itself.
            MethodInfo import = typeof(ImportSample).GetMethods(BindingFlags.Static | BindingFlags.NonPublic).Single(other => other.GetCustomAttribute<DllImportAttribute>() is not null &&
                (other == method || other.Name.StartsWith($"<{method.Name}>g__", StringComparison.Ordinal)));
            var options = import.GetCustomAttribute<DllImportAttribute>()!;
            string convention = import.GetCustomAttribute<UnmanagedCallConvAttribute>()?.CallConvs is [var stated] ? $", CallingConvention = CallingConvention.{stated.Name["CallConv".Length..]}" : "";
            // .NET gives generated code the last error itself.
            bool savesError = method.GetCustomAttribute<LibraryImportAttribute>() is { SetLastError: true } || method.Name == "Truth";
            var managed = method.GetParameters();
            string native = $"{Written(import.ReturnType, method.ReturnType)} {options.EntryPoint}({string.Join(", ", import.GetParameters().Select((parameter, index) => $"{Written(parameter.ParameterType, managed[index].ParameterType)} p{index}"))})";
            Win32PInvoke.Evidence evidence = CheckSample(native, method.Name, options.EntryPoint!, convention + (savesError ? ", SetLastError = true" : ""));
            Assert.True(evidence.Result == "passed", string.Join(Environment.NewLine, evidence.Properties.Where(property => property.Result != "passed").Select(property => property.ToString()).Prepend($"{native}: {evidence.Problem}")));
        }

        // The type in the metadata that fits what the generator hands over. The metadata has names of its own for a truth value.
        static string Written(Type type, Type managed)
        {
            bool isTruth = managed == typeof(bool) || managed.GetElementType() == typeof(bool) && !managed.IsPointer;
            return managed == typeof(string[]) ? "PWSTR*" : typeof(Delegate).IsAssignableFrom(managed) ? "FARPROC" : type.IsPointer ? Written(type.GetElementType()!, managed) + "*" : type.IsFunctionPointer || type == typeof(void) ? "void" + (type.IsFunctionPointer ? "*" : "")
                : isTruth ? type == typeof(int) ? "BOOL" : type == typeof(short) ? "VARIANT_BOOL" : "BOOLEAN" : type == typeof(bool) ? "byte" : type.Namespace == "System" ? "System." + type.Name : type.Name;
        }
    }

    // The runtime says by itself where the fields of a struct are.
    [Theory(Timeout = 600000)]
    [InlineData(typeof(ImportLayouts.Numbers))]
    [InlineData(typeof(ImportLayouts.Truth))]
    [InlineData(typeof(ImportLayouts.Narrow))]
    [InlineData(typeof(ImportLayouts.Wide))]
    [InlineData(typeof(ImportLayouts.Packed))]
    [InlineData(typeof(ImportLayouts.Sized))]
    [InlineData(typeof(ImportLayouts.Union))]
    [InlineData(typeof(ImportLayouts.Inline))]
    [InlineData(typeof(ImportLayouts.Nested))]
    [InlineData(typeof(ImportLayouts.Reference))]
    public void The_runtime_lays_out_a_struct_like_HAIRS(Type type)
    {
        Win32PInvoke.Evidence evidence = CheckSample("void Layout([In] TIGHT* a)", "Layout", "Layout", "", $"[DllImport(Library)] private static extern void Layout({(type.IsClass ? "" : "in ")}ImportLayouts.{type.Name} a);");
        string layout = Assert.Single(evidence.Properties, property => property.Name == "signature.parameter[0].layout").Actual!;
        var fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public);
        Assert.StartsWith(type.IsExplicitLayout ? "explicit(" : "sequential(", layout);
        Assert.Contains($", bytes={Marshal.SizeOf(type)}, ", layout);
        Assert.Equal(fields.Select(field => Marshal.OffsetOf(type, field.Name).ToInt64()), Offsets(layout[(layout.IndexOf('[') + 1)..]));

        // The places of the fields themselves, without those inside of them.
        static IEnumerable<long> Offsets(string fields)
        {
            int depth = 0, start = 0;
            for (int place = 0; place < fields.Length; place++)
            {
                if (fields[place] == ':' && depth == 0)
                    yield return long.Parse(fields[start..place], CultureInfo.InvariantCulture);
                depth += fields[place] is '[' or '(' ? 1 : fields[place] is ']' or ')' ? -1 : 0;
                if (fields[place] == ',' && depth == 0)
                    start = place + 2;
            }
        }
    }

    private static Win32PInvoke.Evidence CheckSample(string native, string method, string entryPoint, string options, string added = "")
    {
        using var stream = typeof(ImportSample).Assembly.GetManifestResourceStream("ImportSample.cs")!;
        using var reader = new StreamReader(stream);
        // The metadata has the structs of the sample as well.
        string types = "public enum ImportKind { } public enum ImportSmall : byte { } public struct ImportPoint { public int X; public int Y; } ";
        byte[] metadata = Win32ComInterfaceTests.MetadataWith($"IWidget : IUnknown {{ }} {types}public static unsafe class Apis {{ [DllImport(\"sample.dll\", ExactSpelling = true{options})] public static extern {native};");
        using var component = new TemporaryComponent();
        component.WriteBytes("Windows.Win32.winmd", metadata);
        string source = "using System;\n" + reader.ReadToEnd().ReplaceLineEndings("\n").Replace("partial class ImportSample\n{\n", $"partial class ImportSample\n{{\n{added}\n");
        var project = new Win32PInvoke.LayoutProject("Probe.csproj", [("Sample.cs", source, true), ("Other.cs", OtherSample, true)]) { ResolveReferences = () => new(null, [], true, new("Release", "x64", "net10.0")) };
        using var verifier = new Win32PInvoke(component.Root);
        return verifier.Check(project.TreeFor("Sample.cs")!.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(one => one.Identifier.ValueText == method),
            new(new("Windows.Win32.winmd", "test", DeterministicVerification.Fingerprint(metadata)), "Windows.Win32.Com.Apis", entryPoint, null), project, "missing");
    }

    // What the sample uses of the one for COM.
    private const string OtherSample = Win32ComInterfaceTests.Usings + "namespace Hairs.Tests; [GeneratedComInterface, Guid(\"00000005-0000-0000-0000-000000000000\")] public partial interface ISampleOther { void Nothing(); }";

    // What the attributes say can depend on the build, wherever it is declared.
    [Theory(Timeout = 600000)]
    [InlineData("#if DEBUG\npublic static class Names { public const string User = \"user32.dll\"; }\n#else\npublic static class Names { public const string User = \"gdi32.dll\"; }\n#endif\n", null, "incomplete", true)]
    [InlineData("#if DEBUG\npublic static class Names { public const string User = \"user32.dll\"; }\n#else\npublic static class Names { public const string User = \"gdi32.dll\"; }\n#endif\n", "Debug", "passed")]
    [InlineData("#if DEBUG\npublic static class Names { public const string User = \"user32.dll\"; }\n#else\npublic static class Names { public const string User = \"gdi32.dll\"; }\n#endif\n", "Release", "incomplete")]
    [InlineData("public static class Names { public const string User = Prefix + \".dll\";\n#if DEBUG\n    private const string Prefix = \"user32\";\n#else\n    private const string Prefix = \"gdi32\";\n#endif\n}\n", null, "incomplete", true)]
    [InlineData("public static class Names { public const string User = \"user32.dll\"; }\n#if DEBUG\npublic struct Unused { }\n#endif\n", null, "passed")]
    public void A_constant_can_depend_on_the_build(string declaration, string? configuration, string result, bool isOpen = false)
    {
        using var project = new TemporaryComponent();
        project.Write("Names.cs", "namespace Probe;\n" + declaration);
        string output = Report(project, "[LibraryImport(Names.User)] public static partial void M(int a);", configuration);
        Assert.Contains($"Probe.Native.M(int) [win32-pinvoke] {result}", output);
        Assert.Equal(isOpen, output.Contains("    The code depends on the configuration. Select one with --configuration."));
    }

    // An alias can hide that another build has another type.
    [Theory(Timeout = 600000)]
    [InlineData("#if DEBUG\nglobal using Number = System.Int64;\n#else\nglobal using Number = System.Int32;\n#endif\n", "Number", null, "incomplete")]
    [InlineData("#if DEBUG\nglobal using Number = System.Int64;\n#else\nglobal using Number = System.Int32;\n#endif\n", "Number", "Release", "passed")]
    [InlineData("#if DEBUG\nglobal using Number = System.Int64;\n#else\nglobal using Number = System.Int32;\n#endif\n", "Number", "Debug", "failed")]
    [InlineData("#if DEBUG\nglobal using Number = System.Int64;\n#else\nglobal using Number = System.Int32;\n#endif\n", "int", null, "passed")]
    [InlineData("global using Number = System.Int32;\n", "Number", null, "passed")]
    [InlineData("#if DEBUG\nglobal using Number = System.Int32;\n#endif\nnamespace Probe { public enum Number : byte { } }\n", "Number", null, "incomplete")]
    // The alias of a file counts only there.
    [InlineData("#if DEBUG\nusing Number = System.Int64;\n#endif\nnamespace Probe { public enum Number { } }\n", "Number", null, "passed")]
    [InlineData("", "Number", null, "incomplete", "#if DEBUG\nusing Number = System.Int64;\n#else\nusing Number = System.Int32;\n#endif\n")]
    [InlineData("", "Number", "Release", "passed", "#if DEBUG\nusing Number = System.Int64;\n#else\nusing Number = System.Int32;\n#endif\n")]
    public void An_alias_can_depend_on_the_build(string usings, string type, string? configuration, string result, string own = "")
    {
        using var project = new TemporaryComponent();
        project.Write("Usings.cs", usings);
        string output = Report(project, $"[LibraryImport(\"user32.dll\")] public static partial void M({type} a);", configuration, usings: own);
        Assert.Contains($"Probe.Native.M({type}) [win32-pinvoke] {result}", output);
        Assert.Equal(result == "incomplete", output.Contains("    The code depends on the configuration. Select one with --configuration."));
    }

    [Theory(Timeout = 600000)]
    [InlineData("#if DEBUG\n[module: System.Runtime.InteropServices.DefaultCharSet(System.Runtime.InteropServices.CharSet.Unicode)]\n#endif\n", "[DllImport(\"user32.dll\")] public static extern void M([MarshalAs(UnmanagedType.I4)] int a);", null, "incomplete")]
    [InlineData("#if DEBUG\n[assembly: System.Runtime.CompilerServices.DisableRuntimeMarshalling]\n#endif\n", "[DllImport(\"user32.dll\")] public static extern void M(int a);", null, "incomplete")]
    [InlineData("#if DEBUG\n[assembly: System.Runtime.CompilerServices.DisableRuntimeMarshalling]\n#endif\n", "[DllImport(\"user32.dll\")] public static extern void M(int a);", "Debug", "passed")]
    [InlineData("#if DEBUG\n[assembly: System.Reflection.AssemblyTitle(\"Probe\")]\n#endif\n", "[DllImport(\"user32.dll\")] public static extern void M(int a);", null, "passed")]
    public void The_rules_of_the_whole_project_can_depend_on_the_build(string attributes, string method, string? configuration, string result)
    {
        using var project = new TemporaryComponent();
        project.Write("Assembly.cs", attributes);
        Assert.Contains($"Probe.Native.M(int) [win32-pinvoke] {result}", Report(project, method, configuration));
    }

    // An error in another place does not matter. This is what distinguishes HAIRS from a compiler.
    [Theory(Timeout = 600000)]
    [InlineData("public class Broken : Missing { public Missing Value = new Missing(1); }", "passed")]
    [InlineData("public static partial class Other { [GeneratedRegex(\"x\")] private static partial Regex Pattern(); }", "passed")]
    [InlineData("public class Unfinished {", "passed")]
    public void An_error_elsewhere_in_the_project_does_not_matter(string other, string result)
    {
        using var project = new TemporaryComponent();
        project.Write("Other.cs", "namespace Probe;\n" + other);
        Assert.Contains($"Probe.Native.M(int) [win32-pinvoke] {result}", Report(project, "[LibraryImport(\"user32.dll\")] public static partial void M(int a);"));
    }

    // HAIRS reads only UTF-8. Another file leaves open what it declares.
    [Theory(Timeout = 600000)]
    [InlineData("int", "passed")]
    [InlineData("Latin", "incomplete")]
    public void A_file_that_HAIRS_cannot_read_leaves_only_its_own_types_open(string type, string result)
    {
        using var project = new TemporaryComponent();
        Report(project, $"[LibraryImport(\"user32.dll\")] public static partial void M({type} a);");
        project.WriteBytes("Latin.cs", System.Text.Encoding.Latin1.GetBytes("namespace Probe; /* é */ public enum Latin { }"));
        string output = project.Run("check", "--root", project.Root).Output;
        Assert.Contains($"Probe.Native.M({type}) [win32-pinvoke] {result}", output);
        Assert.Equal(result == "incomplete", output.Contains("HAIRS cannot read Latin.cs."));
    }

    // A project that is not covered is reported only where something from it is missing.
    [Theory(Timeout = 600000)]
    [InlineData("[LibraryImport(\"user32.dll\")] public static partial void M(int a);", "passed", false)]
    [InlineData("[LibraryImport(\"user32.dll\", SetLastError = true)] public static partial void M(int a);", "incomplete", false)]
    [InlineData("[LibraryImport(\"user32.dll\")] public static partial void M(Foreign a);", "incomplete", true)]
    [InlineData("[LibraryImport(Foreign.Library)] public static partial void M(int a);", "incomplete", true)]
    public void A_project_that_is_not_covered_leaves_only_its_own_types_open(string method, string result, bool isReported)
    {
        using var project = new TemporaryComponent();
        Report(project, method);
        project.Write("Other/Other.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        project.Write("Probe.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup><ProjectReference Include=\"Other/Other.csproj\" /></ItemGroup></Project>");
        string output = project.Run("check", "--root", project.Root).Output;
        Assert.Contains($"[win32-pinvoke] {result}", output);
        Assert.True(isReported == output.Contains("Other/Other.csproj"), output);
    }

    [Theory(Timeout = 600000)]
    [InlineData("<DisableRuntimeMarshalling>true</DisableRuntimeMarshalling>", "failed")]
    [InlineData("<DisableRuntimeMarshalling>false</DisableRuntimeMarshalling>", "passed")]
    [InlineData("", "passed")]
    public void The_project_file_can_turn_off_runtime_marshalling(string property, string result)
    {
        using var project = new TemporaryComponent();
        string method = "[DllImport(\"user32.dll\")] public static extern void M(bool a);";
        Report(project, method, native: "void M([In] BOOL a)");
        project.Write("Probe.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework>{property}</PropertyGroup></Project>");
        Assert.Contains($"Probe.Native.M(bool) [win32-pinvoke] {result}", project.Run("check", "--root", project.Root).Output);
    }

    [Theory(Timeout = 600000)]
    [InlineData("Windows.Win32.Com.Apis", "Missing", null, "The metadata type Windows.Win32.Com.Apis has no function Missing.")]
    [InlineData("Windows.Win32.Com.Missing", "M", null, "The metadata type Windows.Win32.Com.Missing has no function M.")]
    [InlineData("Windows.Win32.Com.Apis", null, null, "The entry has to name the metadata, a type in it and the function.")]
    [InlineData(null, "M", null, "The entry has to name the metadata, a type in it and the function.")]
    [InlineData("Windows.Win32.Com.Apis", "M", "", "An entry with documentation has to name the place there, and what it says about SetLastError.")]
    public void An_entry_has_to_name_the_function(string? type, string? function, string? place, string problem)
    {
        byte[] metadata = Metadata("void M(int a)");
        using var component = new TemporaryComponent();
        component.WriteBytes("Windows.Win32.winmd", metadata);
        component.Write("docs.md", "Test snapshot.");
        var project = new Win32PInvoke.LayoutProject("Probe.csproj", [("Native.cs", "static class Native { [System.Runtime.InteropServices.DllImport(\"user32\")] static extern void M(int a); }", true)]);
        var reference = new Win32PInvoke.Reference(new("Windows.Win32.winmd", "test", DeterministicVerification.Fingerprint(metadata)), type, function,
            place is null ? null : new("docs.md", "test", DeterministicVerification.Fingerprint(component.ReadBytes("docs.md")), place, null, null));
        using var verifier = new Win32PInvoke(component.Root);
        Win32PInvoke.Evidence evidence = verifier.Check(project.TreeFor("Native.cs")!.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(), reference, project, "missing");
        Assert.Equal(("incomplete", problem), (evidence.Result, evidence.Problem));
    }

    // A draft takes the name as .NET does. But only a person can decide between two functions.
    [Theory(Timeout = 600000)]
    [InlineData("[LibraryImport(\"user32.dll\")] static partial void Plain();", "Plain")]
    [InlineData("[LibraryImport(\"user32.dll\")] static partial void ProbeA();", "ProbeA")]
    [InlineData("[LibraryImport(\"user32.dll\")] static partial void Probe();", "ProbeW")]
    [InlineData("[LibraryImport(\"user32.dll\", EntryPoint = \"ProbeA\")] static partial void Probe();", "ProbeA")]
    [InlineData("[DllImport(\"user32\")] static extern void Probe();", "ProbeA")]
    [InlineData("[DllImport(\"user32\", CharSet = CharSet.Unicode)] static extern void Probe();", "ProbeW")]
    [InlineData("[DllImport(\"user32\", CharSet = CharSet.Auto)] static extern void Plain();", "PlainW")]
    [InlineData("[DllImport(\"user32\", CharSet = CharSet.Auto, ExactSpelling = true)] static extern void Plain();", "Plain")]
    [InlineData("[DllImport(\"user32\", CharSet = CharSet.Ansi)] static extern void OnlyW();", "OnlyW")]
    [InlineData("[DllImport(\"user32\", ExactSpelling = true)] static extern void Only();", "OnlyW")]
    [InlineData("[LibraryImport(Names.User)] static partial void Plain();", "Plain")]
    [InlineData("[Import(\"user32\")] static extern void Plain();", "Plain")]
    [InlineData("[LibraryImport(\"gdi32.dll\")] static partial void Plain();", "Plain")]
    [InlineData("[LibraryImport(\"libprobe\")] static partial void Plain();", null, "Windows has Plain in USER32.dll, and the code names libprobe.")]
    [InlineData("[LibraryImport(\"libprobe\")] static partial void Unknown();", null)]
    [InlineData("[LibraryImport(\"user32.dll\", EntryPoint = Names.Missing)] static partial void Plain();", null, "HAIRS cannot read the name of the function.")]
    // Only the compiler can read these.
    [InlineData("[LibraryImport(\"user32.dll\", EntryPoint = Names.Plain)] static partial void Renamed();", "Plain", null, false)]
    [InlineData("[LibraryImport(Names.Other)] static partial void Plain();", null, "Windows has Plain in USER32.dll, and the code names libprobe.", false)]
    [InlineData("[DllImport(\"user32\", CharSet = Names.Wide)] static extern void Probe();", "ProbeW", null, false)]
    [InlineData("[DllImport(\"user32\", CharSet = (CharSet)3)] static extern void Probe();", "ProbeW", null, false)]
    [InlineData("[Import(\"user32\", CharSet = CharSet.Unicode)] static extern void Probe();", "ProbeW", null, false)]
    public void A_draft_finds_the_function_as_NET_does(string method, string? function, string? reason = null, bool isText = true)
    {
        const string other = "; [DllImport(\"USER32.dll\", ExactSpelling = true)] public static extern void ";
        byte[] metadata = Metadata("void " + string.Join(other, "ProbeA()", "ProbeW()", "Plain()", "PlainW()", "OnlyW()"));
        using var component = new TemporaryComponent();
        component.WriteBytes("Windows.Win32.winmd", metadata);
        using var verifier = new Win32PInvoke(component.Root);
        string source = "using System.Runtime.InteropServices; using Import = System.Runtime.InteropServices.DllImportAttribute; static partial class Native { " + method +
            " } static class Names { public const string User = \"user32.dll\", Other = \"libprobe\", Plain = \"Plain\"; public const CharSet Wide = CharSet.Unicode; }";
        var project = new Win32PInvoke.LayoutProject("Probe.csproj", [("Native.cs", source, true)]);
        foreach (Win32PInvoke.LayoutProject? known in isText ? new[] { project, null } : [project])
        {
            var place = verifier.FindFunction(new("Windows.Win32.winmd", "test", DeterministicVerification.Fingerprint(metadata)),
                project.TreeFor("Native.cs")!.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().First(), known, "Native.cs");
            Assert.Equal((function is null ? null : "Windows.Win32.Com.Apis", function, reason), (place.Reference?.MetadataType, place.Reference?.EntryPoint, place.Unfit));
            Assert.Empty(place.Choices);
        }
    }

    [Theory(Timeout = 600000)]
    [InlineData("", "ProbeA")]
    [InlineData("[module: DefaultCharSet(CharSet.Unicode)]", "ProbeW")]
    public void A_draft_knows_the_default_of_the_module(string module, string function)
    {
        byte[] metadata = Metadata("void ProbeA(); [DllImport(\"USER32.dll\", ExactSpelling = true)] public static extern void ProbeW()");
        using var component = new TemporaryComponent();
        component.WriteBytes("Windows.Win32.winmd", metadata);
        var project = new Win32PInvoke.LayoutProject("Probe.csproj", [("Native.cs", $"using System.Runtime.InteropServices; {module} static class Native {{ [DllImport(\"user32\")] static extern void Probe(); }}", true)]);
        using var verifier = new Win32PInvoke(component.Root);
        Assert.Equal(function, verifier.FindFunction(new("Windows.Win32.winmd", "test", DeterministicVerification.Fingerprint(metadata)),
            project.TreeFor("Native.cs")!.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(), project, "Native.cs").Reference?.EntryPoint);
    }

    // The same check on the real metadata.
    [Theory(Timeout = 600000)]
    [InlineData("UI.WindowsAndMessaging", "SendMessageW", "[LibraryImport(\"user32.dll\", EntryPoint = \"SendMessageW\", SetLastError = true)] static partial nint SendMessage(nint window, uint message, nuint wParam, nint lParam);", "passed")]
    [InlineData("UI.WindowsAndMessaging", "SendMessageW", "[LibraryImport(\"user32.dll\", SetLastError = true)] static partial nint SendMessage(nint window, uint message, nuint wParam, nint lParam);", "failed", "entryPoint")]
    [InlineData("UI.WindowsAndMessaging", "SendMessageW", "[DllImport(\"user32.dll\", CharSet = CharSet.Unicode, SetLastError = true)] static extern int SendMessage(nint window, uint message, nint wParam, nint lParam);", "failed", "signature.return")]
    [InlineData("UI.WindowsAndMessaging", "EnumWindows", "[LibraryImport(\"user32.dll\", SetLastError = true)] static unsafe partial int EnumWindows(delegate* unmanaged<nint, nint, int> callback, nint value);", "passed")]
    [InlineData("UI.WindowsAndMessaging", "EnumWindows", "[DllImport(\"user32.dll\", SetLastError = true)] static extern bool EnumWindows(Callback callback, nint value); delegate bool Callback(nint window, nint value);", "passed")]
    [InlineData("UI.WindowsAndMessaging", "EnumWindows", "[DllImport(\"user32.dll\", SetLastError = true)] static extern bool EnumWindows(Callback callback, nint value); delegate bool Callback(nint window, int value);", "failed", "signature.parameter[0]")]
    [InlineData("UI.WindowsAndMessaging", "GetWindowTextW", "[DllImport(\"user32.dll\", CharSet = CharSet.Unicode, SetLastError = true)] static extern int GetWindowText(nint window, System.Text.StringBuilder text, int length);", "passed")]
    [InlineData("UI.WindowsAndMessaging", "GetWindowTextW", "[DllImport(\"user32.dll\", EntryPoint = \"GetWindowTextW\", SetLastError = true)] static extern int GetWindowText(nint window, System.Text.StringBuilder text, int length);", "failed", "signature.parameter[1]")]
    [InlineData("System.Registry", "RegOpenKeyExW", "[LibraryImport(\"advapi32.dll\", StringMarshalling = StringMarshalling.Utf16)] static partial int RegOpenKeyExW(nint key, string name, uint options, uint access, out nint result);", "passed")]
    [InlineData("System.Registry", "RegOpenKeyExW", "[LibraryImport(\"advapi32.dll\", StringMarshalling = StringMarshalling.Utf16)] static partial int RegOpenKeyExW(nint key, string name, uint options, uint access, nint result);", "passed")]
    [InlineData("System.Registry", "RegOpenKeyExW", "[LibraryImport(\"advapi32.dll\", StringMarshalling = StringMarshalling.Utf16)] static partial int RegOpenKeyExW(nint key, string name, uint options, uint access, out int result);", "failed", "signature.parameter[4]")]
    [InlineData("Graphics.Gdi", "GetMonitorInfoW", "[DllImport(\"user32.dll\", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool GetMonitorInfo(nint monitor, ref Info info); " + Monitor + "} struct Rect { int Left, Top, Right, Bottom; }", "passed")]
    [InlineData("Graphics.Gdi", "GetMonitorInfoW", "[DllImport(\"user32.dll\", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool GetMonitorInfo(nint monitor, ref Info info); " + Monitor + "[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] string Device; } struct Rect { int Left, Top, Right, Bottom; }", "incomplete", "signature.parameter[1].layout")]
    [InlineData("UI.WindowsAndMessaging", "wsprintfW", "[DllImport(\"user32.dll\", CharSet = CharSet.Unicode, SetLastError = true, CallingConvention = CallingConvention.Cdecl)] static extern int wsprintfW(System.Text.StringBuilder text, string format, int value);", "incomplete", "signature.parameterCount")]
    [InlineData("System.Diagnostics.Debug", "RtlLookupFunctionEntry", "[LibraryImport(\"kernel32.dll\")] static partial nint RtlLookupFunctionEntry(ulong place, out ulong start, nint table);", "passed")]
    public void The_pinned_metadata_confirms_or_refutes_an_import(string type, string function, string import, string result, string? property = null)
    {
        string? snapshots = Environment.GetEnvironmentVariable("HAIRS_CLOSEHANDLE_REFERENCE_ROOT");
        Assert.SkipWhen(string.IsNullOrEmpty(snapshots), "Set HAIRS_CLOSEHANDLE_REFERENCE_ROOT to the pinned WinMD and documentation directory.");
        byte[] metadata = File.ReadAllBytes(Path.Combine(snapshots!, "Windows.Win32.winmd"));
        using var component = new TemporaryComponent();
        component.WriteBytes("Windows.Win32.winmd", metadata);
        var project = new Win32PInvoke.LayoutProject("Probe.csproj", [("Native.cs", $"using System.Runtime.InteropServices; static partial class Native {{ {import} }}", true)])
            { ResolveReferences = () => new(null, [], true, new("Release", "x64", "net10.0")) };
        using var verifier = new Win32PInvoke(component.Root);
        Win32PInvoke.Evidence evidence = verifier.Check(project.TreeFor("Native.cs")!.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().First(),
            new(new("Windows.Win32.winmd", "test", DeterministicVerification.Fingerprint(metadata)), $"Windows.Win32.{type}.Apis", function, null), project, "missing");
        Assert.True(result == evidence.Result, string.Join(Environment.NewLine, evidence.Properties.Where(found => found.Result != "passed").Select(found => found.ToString()).Prepend(evidence.Problem ?? "")));
        Assert.Equal(property, evidence.Properties.FirstOrDefault(found => found.Result != "passed")?.Name);
    }

    private const string Monitor = "[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct Info { int Size; Rect Monitor; Rect Work; uint Flags; ";

    private static MethodDeclarationSyntax Parsed(string method) =>
        Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText($"partial class Native {{ {method} }}").GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().First();

    private static string Report(TemporaryComponent project, string method, string? configuration = null, string native = "void M(int a)", string usings = "")
    {
        byte[] metadata = Metadata(native);
        project.WriteBytes("Windows.Win32.winmd", metadata);
        string subject = $"Probe.Native.M({Parsed(method).ParameterList.Parameters[0].Type})";
        DeterministicVerificationTests.Verify(project, $"using System.Runtime.InteropServices;\n{usings}namespace Probe;\n    {DeterministicVerificationTests.Pending}\npublic static partial class Native\n{{\n    {DeterministicVerificationTests.Pending}\n    {method}\n}}\n", new
        {
            file = "Constants.cs", assembly = "Probe", subject, scope = "win32-pinvoke", locator = "M",
            win32 = new
            {
                metadata = new { file = "Windows.Win32.winmd", version = "test", fingerprint = DeterministicVerification.Fingerprint(metadata) },
                metadataType = "Windows.Win32.Com.Apis", entryPoint = "M",
            },
        });
        return project.Run(["check", "--root", project.Root, .. configuration is null ? [] : new[] { "--configuration", configuration }]).Output;
    }

    /// <summary>Puts a method into an import, such as <c>void M(int a)</c>.</summary>
    private static string Import(string import, string managed)
    {
        var (attributes, method) = Split(managed);
        return $"[{import}] {attributes}public static {(import.StartsWith("LibraryImport", StringComparison.Ordinal) ? "partial" : "extern")} {method};";
    }

    private static (string Attributes, string Declaration) Split(string declaration)
    {
        int start = declaration.StartsWith('[') ? declaration.IndexOf("] ", StringComparison.Ordinal) + 2 : 0;
        return (declaration[..start], declaration[start..]);
    }

    private static void Compare(string native, string import, string result, string? property, string? expected, string? actual, string? reason) =>
        AssertProperty(Check(native, import), property, expected, actual, reason, result);

    /// <param name="name">The property that differs, or null if there is none.</param>
    /// <param name="expected">What the metadata has there, or null if the test is not about it.</param>
    private static void AssertProperty(Win32PInvoke.Evidence evidence, string? name, string? expected, string? actual, string? reason, string result)
    {
        Assert.True(result == evidence.Result, string.Join(Environment.NewLine, evidence.Properties.Select(found => found.ToString()).Prepend(evidence.Problem ?? "")));
        if (name is null)
        {
            Assert.All(evidence.Properties, found => Assert.Equal((found.Name, "passed"), (found.Name, found.Result)));
            return;
        }

        string full = name is "library" or "entryPoint" or "callingConvention" or "setLastError" or "platform" ? name : "signature." + name;
        Win32PInvoke.Property property = Assert.Single(evidence.Properties, property => property.Name == full);
        Assert.Equal((result, expected ?? property.Expected, actual ?? property.Actual, reason), (property.Result, property.Expected, property.Actual, property.Reason));
    }

    /// <param name="native">The function in the metadata, such as <c>void M([In] int a)</c>.</param>
    /// <param name="import">The method in C#, with its attributes.</param>
    /// <param name="options">More options for the import in the metadata.</param>
    /// <param name="assembly">Attributes for the assembly or the module.</param>
    private static Win32PInvoke.Evidence Check(string native, string import, string options = "", string attributes = "", string? platform = null, string entryPoint = "M",
        bool? lastError = null, string assembly = "")
    {
        byte[] metadata = Metadata(native, options, attributes);
        using var component = new TemporaryComponent();
        component.WriteBytes("Windows.Win32.winmd", metadata);
        component.Write("docs.md", "Test snapshot.");
        string source = Win32ComInterfaceTests.Usings + "using System.Runtime.CompilerServices;\nusing System.Text;\n" + assembly + "\nnamespace Probe;\n" +
            $"public static unsafe partial class Native {{ {import} }}\n" + Types;
        var project = new Win32PInvoke.LayoutProject("Probe.csproj", [("Native.cs", source, true)]) { ResolveReferences = () => new(null, [], true, new("Release", platform, "net10.0")) };
        var reference = new Win32PInvoke.Reference(new("Windows.Win32.winmd", "test", DeterministicVerification.Fingerprint(metadata)), "Windows.Win32.Com.Apis", entryPoint,
            lastError is null ? null : new("docs.md", "test", DeterministicVerification.Fingerprint(component.ReadBytes("docs.md")), "docs.md#-returns", lastError, null));
        using var verifier = new Win32PInvoke(component.Root);
        return verifier.Check(project.TreeFor("Native.cs")!.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().First(), reference, project, "missing");
    }

    private static byte[] Metadata(string native, string options = "", string attributes = "")
    {
        var (own, function) = Split(native);
        return Win32ComInterfaceTests.MetadataWith($"IWidget : IUnknown {{ }} public static unsafe class Apis {{ [DllImport(\"USER32.dll\", ExactSpelling = true{options})] {attributes}{own}public static extern {function};");
    }
}
