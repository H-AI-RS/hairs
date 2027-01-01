// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hairs.Cli.Assurance;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Hairs.Tests;

public sealed class Win32PInvokeTests
{
    private const string PublishedVersion = "71.0.60-preview";
    private const string DocumentationCommit = "887907145c7e22dbbfdebe4f20cdaecc123e9bea";
    private const string MetadataPin = "sha256:20af70cbd82b2c7e85940bcd88b0ebd05d9b762e71c8f2ad551f157e72ebe3f8";
    private const string DocumentationPin = "sha256:c0cd1b25e7d35a8f4fb020cfba13b9ee5b3643a332e7c1f592b507746e1e794b";

    private const string Source = """
        namespace Probe;

        // Hairs-AI: Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=TBF
        // Hairs-Human: PENDING
        public static class Native
        {
            // Hairs-AI: Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=TBF
            // Hairs-Human: PENDING
            [global::System.Runtime.InteropServices.DllImport("KERNEL32.dll", EntryPoint = "CloseHandle",
                ExactSpelling = true, SetLastError = true)]
            [return: global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.Bool)]
            internal static extern bool Close(nint handle);
        }
        """;

    // Emit ECMA-335 metadata with the same import and typedef shapes as the
    // catalog expects. The resulting image is read as data and never loaded.
    internal static readonly Lazy<byte[]> Metadata = new(() =>
    {
        const string sdk = """
            using System.Runtime.InteropServices;
            namespace Windows.Win32.Foundation
            {
                public struct BOOL { public int Value; }
                public unsafe struct HANDLE { public void* Value; }
                public unsafe struct PWSTR { public char* Value; }
                public unsafe struct HWND { public void* Value; }
                public struct LPARAM { public nint Value; }
                public static class Apis
                {
                    [DllImport("kernel32.dll", SetLastError = true)]
                    public static extern BOOL CloseHandle(HANDLE handle);

                    [DllImport("kernel32.dll", SetLastError = true)]
                    public static extern BOOL ProbeA(HANDLE handle);

                    [DllImport("kernel32.dll", SetLastError = true)]
                    public static extern unsafe BOOL Slots(HWND window, LPARAM value, void* any, byte* bytes, uint* number, nuint size, nuint* written);

                    [DllImport("kernel32.dll", SetLastError = true)]
                    public static extern unsafe BOOL Save([In, Metadata.MemorySize(BytesParamIndex = 1)] byte* data, uint size);
                }
            }
            namespace Windows.Win32.Foundation.Metadata
            {
                public sealed class RAIIFreeAttribute : global::System.Attribute { public RAIIFreeAttribute(string release) { } }
                public sealed class MemorySizeAttribute : global::System.Attribute { public short BytesParamIndex; }
            }
            namespace Windows.Win32.Security
            {
                public unsafe struct SECURITY_ATTRIBUTES
                {
                    public uint Size;
                    public void* Descriptor;
                    public Foundation.BOOL Inherit;
                }
            }
            namespace Windows.Win32.System.IO
            {
                public struct OVERLAPPED
                {
                    public nuint Internal;
                    public nuint InternalHigh;
                    public OffsetUnion OffsetOrPointer;
                    public Foundation.HANDLE Event;

                    [StructLayout(LayoutKind.Explicit)]
                    public unsafe struct OffsetUnion
                    {
                        [FieldOffset(0)] public Offsets Parts;
                        [FieldOffset(0)] public void* Pointer;
                    }

                    public struct Offsets { public uint Low; public uint High; }
                }
            }
            namespace Windows.Win32.Storage.FileSystem
            {
                using Foundation;
                using Windows.Win32.Security;
                using Windows.Win32.System.IO;

                public enum FileMode : uint { Default }
                public static unsafe class Apis
                {
                    [DllImport("kernel32.dll", SetLastError = true)]
                    [return: Windows.Win32.Foundation.Metadata.RAIIFree("CloseHandle")]
                    public static extern HANDLE CreateFileW([In] PWSTR name, uint access, FileMode share,
                        SECURITY_ATTRIBUTES* security, FileMode disposition, FileMode flags, HANDLE template);

                    [DllImport("kernel32.dll", SetLastError = true)]
                    public static extern BOOL ReadFile(HANDLE file, [Out] byte* buffer, uint count,
                        [Out] uint* read, [In, Out] OVERLAPPED* overlapped);
                }
            }
            """;

        var compilation = CSharpCompilation.Create("Windows.Win32",
            [CSharpSyntaxTree.ParseText(sdk)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        using var buffer = new MemoryStream();
        var emitted = compilation.Emit(buffer);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        return buffer.ToArray();
    });

    [Theory(Timeout = 600000)]
    [InlineData("CreateFileW", "passed", null, null, null)]
    [InlineData("CreateFileW", "failed", "signature.parameter[0]", "LPWStr", "LPStr")]
    [InlineData("CreateFileW", "failed", "signature.parameter[2]", "uint share", "ulong share")]
    [InlineData("CreateFileW", "failed", "signature.parameter[3]", "void* security", "uint security")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null)]
    [InlineData("CreateFileW", "failed", "signature.parameter[3].layout", "public int Inherit;", "public short Inherit;")]
    [InlineData("CreateFileW", "failed", "signature.parameter[3].layout", "LayoutKind.Sequential)]", "LayoutKind.Sequential, Pack = 1)]")]
    // Behind a pointer, a bool has a single byte.
    [InlineData("CreateFileW", "failed", "signature.parameter[3].layout", "public int Inherit;", "public bool Inherit;")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", "public unsafe struct SecurityAttributes", "public unsafe struct DifferentType")]
    // .NET converts an object, so it is no pointer in the struct. An enum is a number.
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", "public void* Descriptor;", "public IThing Descriptor; public interface IThing { }")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", "public int Inherit;", "public Choice Inherit; public enum Choice { No, Yes }")]
    [InlineData("ReadFile", "passed", null, null, null)]
    [InlineData("ReadFile", "failed", "signature.parameter[3]", "uint* read", "ulong* read")]
    // Windows writes the whole struct there.
    [InlineData("ReadFile", "failed", "signature.parameter[4]", "void* overlapped", "out nint overlapped")]
    [InlineData("ReadFile", "passed", "signature.parameter[1]", "byte* buffer", "nint buffer")]
    [InlineData("ReadFile", "passed", "signature.parameter[1]", "byte* buffer", "void* buffer")]
    [InlineData("ReadFile", "passed", "signature.parameter[3]", "uint* read", "int* read")]
    [InlineData("ReadFile", "passed", "signature.parameter[2]", "uint count", "int count")]
    [InlineData("CreateFileW", "passed", "signature.parameter[0]", "[global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.LPWStr)] string name", "nint name")]
    [InlineData("CreateFileW", "passed", "signature.parameter[0]", "[global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.LPWStr)] string name", "ushort* name")]
    [InlineData("CreateFileW", "passed", "signature.parameter[0]", "[global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.LPWStr)] string name", "char* name")]
    [InlineData("CreateFileW", "failed", "signature.parameter[0]", "[global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.LPWStr)] string name", "string name")]
    [InlineData("CreateFileW", "passed", "signature.parameter[0]", "string name", "string? name")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[0]", "[global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.LPWStr)] string name", "byte* name")]
    [InlineData("CreateFileW", "failed", "signature.parameter[0]", "[global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.LPWStr)] string name", "uint* name")]
    [InlineData("CreateFileW", "passed", "library", "Kernel32.dll", "kernel32")]
    // Another library can have the function as well.
    [InlineData("CreateFileW", "incomplete", "library", "Kernel32.dll", "kernel32.drv")]
    [InlineData("CreateFileW", "passed", "signature.parameter[0]", "LPWStr", "LPTStr")]
    [InlineData("CreateFileW", "passed", "signature.parameter[1]", "uint access", "[global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.U4)] uint access")]
    [InlineData("CreateFileW", "failed", "signature.parameter[1]", "uint access", "[global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.U2)] uint access")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", "public uint Size;\n    public void* Descriptor;\n    public int Inherit;", "public int Size; public nint Descriptor; public uint Inherit;")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", "LayoutKind.Sequential)]", "LayoutKind.Sequential, Size = 24)]", "referenced", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", "LayoutKind.Sequential)]", "LayoutKind.Sequential, Size = 24)]")]
    // A name for the padding moves nothing, and neither does a field that is left out. A number that is read together with its padding
    // can be wrong, but only if the code uses it.
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", "public uint Size;", "public uint Size; public uint Padding;", "referenced", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "failed", "signature.parameter[3].layout", "public uint Size;", "public uint Size; public uint Padding;", "referenced", "Release", "x86", "net10.0")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", "LayoutKind.Sequential)]\npublic unsafe struct SecurityAttributes\n{\n    public uint Size;\n    public void* Descriptor;\n    public int Inherit;",
        "LayoutKind.Sequential, Size = 24)]\npublic unsafe struct SecurityAttributes\n{\n    public uint Size;\n    public void* Descriptor;", "referenced", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", "public uint Size;", "public ulong Size;", "referenced", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", "public OffsetUnion OffsetOrPointer;", "public uint Offset; public uint OffsetHigh;")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", "public OffsetUnion OffsetOrPointer;", "public uint Offset; public uint OffsetHigh;", "referenced", "Release", "x86", "net10.0")]
    [InlineData("ReadFile", "failed", "signature.parameter[4].layout", "public OffsetUnion OffsetOrPointer;", "public uint Offset;")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", "public OffsetUnion OffsetOrPointer;", "public ulong Offset;", "referenced", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", "public OffsetUnion OffsetOrPointer;", "public float Offset; public uint OffsetHigh;")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", "public nuint Internal;", "public ulong Internal;", "referenced", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "failed", "signature.parameter[4].layout", "public nuint Internal;", "public ulong Internal;", "referenced", "Release", "x86", "net10.0")]
    [InlineData("ReadFile", "passed", "signature.parameter[1]", "byte* buffer", "nuint buffer")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[0]", "nint file", "long file", "referenced", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "failed", "signature.parameter[0]", "nint file", "long file", "referenced", "Release", "x86", "net10.0")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[0]", "nint file", "long file")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", "public uint Low; public uint High;", "public Pair Both; [System.Runtime.CompilerServices.InlineArray(2)] public struct Pair { public uint First; }")]
    [InlineData("ReadFile", "failed", "signature.parameter[4].layout", "public uint Low; public uint High;", "public Pair Both; [System.Runtime.CompilerServices.InlineArray(3)] public struct Pair { public uint First; }")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", "public struct Offsets { public uint Low; public uint High; }", "public unsafe struct Offsets { public fixed uint Both[2]; }")]
    [InlineData("ReadFile", "failed", "signature.parameter[1]", "byte* buffer", "uint buffer")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[1]", "byte* buffer", "ushort* buffer")]
    [InlineData("ReadFile", "failed", "signature.parameter[2]", "uint count", "nint count")]
    [InlineData("ReadFile", "failed", "setLastError", "SetLastError = true", "SetLastError = false")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null)]
    [InlineData("ReadFile", "failed", "signature.parameter[4].layout", "FieldOffset(0)] public void* Pointer;", "FieldOffset(4)] public void* Pointer;")]
    [InlineData("ReadFile", "failed", "signature.parameter[4].layout", "public uint Low; public uint High;", "public ulong Low; public uint High;")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "referenced", "Release", "x86", "net10.0")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "referenced", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "referenced", "Release", "ARM64", "net10.0")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "referenced", "Release", "x86", "net10.0")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "referenced", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "referenced", "Release", "ARM64", "net10.0")]
    // There, every field has four bytes, so packing moves nothing.
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", "LayoutKind.Sequential)]", "LayoutKind.Sequential, Pack = 1)]", "referenced", "Release", "x86", "net10.0")]
    [InlineData("ReadFile", "failed", "signature.parameter[4].layout", "FieldOffset(0)] public void* Pointer;", "FieldOffset(4)] public void* Pointer;", "referenced", "Release", "ARM64", "net10.0")]
    [InlineData("ReadFile", "failed", "callingConvention", "ExactSpelling = true", "CallingConvention = global::System.Runtime.InteropServices.CallingConvention.Cdecl", "same", "Release", "x86", "net10.0")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "referenced")]
    [InlineData("CreateFileW", "failed", "signature.parameter[3].layout", "public int Inherit;", "public short Inherit;", "referenced")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "transitive")]
    [InlineData("ReadFile", "failed", "signature.parameter[4].layout", "public uint Low; public uint High;", "public ulong Low; public uint High;", "transitive")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", null, null, "uncovered")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "cycle")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "conditional")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "conditional", "DEBUG")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "conditional", "Release")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "conditional-group", "Release")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", null, null, "conditional-group", "Debug")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "conditional-platform", "Debug")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "conditional-transitive", "Release")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "conditional-transitive", "Debug")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "conditional-output", "Release")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", null, null, "conditional-output", "Debug")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "configuration-platform", "Release", "x64")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "configuration-platform", "release", "X64")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", null, null, "configuration-platform", "Release", "x86")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "configuration-platform", "Debug", "x64")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "configuration-platform", "Release")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "conditional-platform", null, "x64")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "configuration-platform-and", "Release", "x64")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "configuration-platform-and", "Release", "x86")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "configuration-platform-framework", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "configuration-platform-framework", "Release", "x64", "net9.0")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", null, null, "configuration-platform-framework", "Release", "x64")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "framework-only", null, null, "NET10.0")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "framework-and", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "framework-and", "Release", "x64", "net10.0-windows")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "framework-pack", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "framework-pack", "Release", "x64", "net99.0")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "symbols", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "symbols", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "failed", "signature.parameter[4].layout", null, null, "symbols", "Debug", "x64", "net10.0")]
    [InlineData("CreateFileW", "failed", "signature.parameter[3].layout", null, null, "symbols-no-framework", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", null, null, "symbols-unsupported", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "symbols-imports", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "symbols-imports", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "failed", "signature.parameter[4].layout", null, null, "symbols-imports", "Debug", "x64", "net10.0")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", null, null, "symbols-import-cycle", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "compile-include", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "failed", "signature.parameter[4].layout", null, null, "compile-include", "Release", "x86", "net10.0")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "compile-remove", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "failed", "signature.parameter[3].layout", null, null, "compile-remove", "Debug", "x64", "net10.0")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", null, null, "compile-missing", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "directory-reference", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "directory-reference", "Release", "x86", "net10.0")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "imported-reference", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", null, null, "imported-reference", "Debug", "x64", "net10.0")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "imported-reference-removed", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "choose-import", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "choose-import", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "failed", "signature.parameter[4].layout", null, null, "choose-import", "Debug", "x64", "net10.0")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", null, null, "choose-import", "Release", "x86", "net10.0")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", null, null, "choose-unknown", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "choose-or-precedence", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "choose-or-grouped-false", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "choose-or-nested", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "choose-or-short-circuit", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "choose-or-exists", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", null, null, "choose-or-malformed", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "path-functions", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "path-functions", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", null, null, "path-function-outside", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "path-function-unsupported", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "string-functions", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "string-functions", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "string-function-unsupported", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "system-path-functions", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "system-path-functions", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", null, null, "system-path-outside", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "wildcard-import", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "wildcard-import", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "wildcard-import", "Debug", "x64", "net10.0")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", null, null, "wildcard-import-outside", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "wildcard-import-escaped", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "wildcard-reference", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "wildcard-reference", "Release", "x64", "net10.0")]
    // Nobody covers one of the other projects, but the struct is there.
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "wildcard-reference", "Debug", "x64", "net10.0")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", null, null, "wildcard-reference-outside", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "wildcard-remove-outside", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "wildcard-exclude-update", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "wildcard-exclude-update", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "wildcard-exclude-update", "Debug", "x64", "net10.0")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", null, null, "wildcard-exclude-outside", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "wildcard-update-outside", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", null, null, "reference-invalid-culture", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", null, null, "reference-incompatible-culture", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "reference-metadata", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "reference-metadata", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "reference-metadata-missing-pack", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", null, null, "reference-metadata-invalid", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "reference-metadata-conflict", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "passed", "signature.parameter[3].layout", null, null, "global-remove", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "passed", "signature.parameter[4].layout", null, null, "global-remove-transitive", "Release", "x64", "net10.0")]
    [InlineData("ReadFile", "incomplete", "signature.parameter[4].layout", null, null, "global-remove-missing-framework", "Release", "x64", "net10.0")]
    [InlineData("CreateFileW", "incomplete", "signature.parameter[3].layout", null, null, "global-remove-invalid", "Release", "x64", "net10.0")]
    public void File_api_projections_match_win32_signatures(
        string export, string outcome, string? property, string? from, string? to, string mode = "same",
        string? configuration = null, string? platform = null, string? targetFramework = null)
    {
        const string import = """
            [global::System.Runtime.InteropServices.DllImport("Kernel32.dll", ExactSpelling = true, SetLastError = true)]
            """;
        const string createFile = """
            internal static extern unsafe nint CreateFileW(
                [global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.LPWStr)] string name,
                uint access, uint share, void* security, uint disposition, uint flags, nint template);
            """;
        const string readFile = """
            [return: global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.Bool)]
            internal static extern unsafe bool ReadFile(nint file, byte* buffer, uint count, uint* read, void* overlapped);
            """;
        bool create = export == "CreateFileW";
        string declaration = import + "\n" + (create ? createFile : readFile);
        bool typed = property?.EndsWith(".layout", StringComparison.Ordinal) == true;
        if (typed)
        {
            declaration = declaration.Replace("void* security", "SecurityAttributes* security")
                .Replace("void* overlapped", "Overlapped* overlapped");
        }

        const string layoutTypes = """
            using System.Runtime.InteropServices;

            [StructLayout(LayoutKind.Sequential)]
            public unsafe struct SecurityAttributes
            {
                public uint Size;
                public void* Descriptor;
                public int Inherit;
            }

            public struct Overlapped
            {
                public nuint Internal;
                public nuint InternalHigh;
                public OffsetUnion OffsetOrPointer;
                public nint Event;

                [StructLayout(LayoutKind.Explicit)]
                public unsafe struct OffsetUnion
                {
                    [FieldOffset(0)] public Offsets Parts;
                    [FieldOffset(0)] public void* Pointer;
                }

                public struct Offsets { public uint Low; public uint High; }
            }
            """;
        string source = "public static class Native {\n" + declaration + "\n}";
        if (mode == "framework-pack")
            source += "\ninternal static class FrameworkApi { internal static int Width => global::System.Console.WindowWidth; }";
        string types = layoutTypes;
        if (mode.StartsWith("reference-metadata", StringComparison.Ordinal))
            types = "#if PROJECT_OVERRIDE\n" + types + "\n#endif";
        if (mode.StartsWith("global-remove", StringComparison.Ordinal))
            types = "#if LOCAL_SELECTION\n" + types + "\n#endif";
        if (mode == "string-functions")
            types = "#if LAYOUT_RELEASE && FRAMEWORK_NET10_0\n" + types + "\n#endif";
        if (mode.StartsWith("symbols", StringComparison.Ordinal))
        {
            const string enabled = "LAYOUT_BASE && LAYOUT_RELEASE && RELEASE && NET && NETCOREAPP && NET10_0 && NET8_0_OR_GREATER && NETCOREAPP3_1_OR_GREATER && !NET11_0 && !IMPORTER";
            types = types.Replace("public int Inherit;", $"\n#if {enabled}\npublic int Inherit;\n#else\npublic short Inherit;\n#endif\n")
                .Replace("public nint Event;", $"\n#if {enabled}\npublic nint Event;\n#else\npublic short Event;\n#endif\n");
        }
        if (from is not null)
        {
            source = source.Replace(from, to!);
            types = types.Replace(from, to!);
        }

        using var project = new TemporaryComponent();
        Win32PInvoke.LayoutProject layoutProject;
        if (mode == "same")
        {
            layoutProject = new("Probe.csproj", [("Native.cs", source, true), ("Layouts.cs", types, true)]);
        }
        else
        {
            string item = mode switch
            {
                "uncovered" => """<ProjectReference Include="Other.csproj" />""",
                "conditional" => """<ProjectReference Include="Layouts.csproj" Condition="'$(Configuration)' == 'Debug'" />""",
                "conditional-platform" => """<ProjectReference Include="Layouts.csproj" Condition="'$(Platform)' == 'x64'" />""",
                "configuration-platform" => """
                    <ProjectReference Include="Layouts.csproj" Condition="'Release|x64' == '$(Configuration)|$(Platform)'" />
                    """,
                "configuration-platform-and" => """
                    <ProjectReference Include="Layouts.csproj" Condition="'$(Configuration)' == 'Release' And '$(Platform)' != 'x86'" />
                    """,
                "configuration-platform-framework" => """
                    <ProjectReference Include="Layouts.csproj" Condition="'$(Configuration)|$(Platform)|$(TargetFramework)' == 'Release|x64|net10.0'" />
                    """,
                "framework-only" => """<ProjectReference Include="Layouts.csproj" Condition="'$(TargetFramework)' == 'net10.0'" />""",
                "framework-and" => """
                    <ProjectReference Include="Layouts.csproj" Condition="'net10.0' == '$(TargetFramework)' And '$(Configuration)|$(Platform)' == 'Release|x64'" />
                    """,
                "conditional-output" => """
                    <ProjectReference Include="Layouts.csproj">
                      <ReferenceOutputAssembly Condition="'$(Configuration)' == 'Debug'">false</ReferenceOutputAssembly>
                    </ProjectReference>
                    """,
                _ => """<ProjectReference Include="Layouts.csproj" />""",
            };
            project.Write("Probe.csproj", mode == "conditional-group" ? """
                <Project>
                  <ItemGroup Condition="'Debug' != '$(Configuration)'">
                    <ProjectReference Include="Layouts.csproj" Condition="'$(Configuration)' == 'Release'" />
                  </ItemGroup>
                  <ItemGroup Condition="'$(Configuration)' == 'Unused'">
                    <ProjectReference Include="$(UnsupportedPath)" />
                  </ItemGroup>
                </Project>
                """ : $"<Project><PropertyGroup><DefineConstants>IMPORTER</DefineConstants></PropertyGroup><ItemGroup>{item}</ItemGroup></Project>");
            if (mode == "directory-reference")
            {
                project.Write("Probe.csproj", """
                    <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><LayoutProject>Layouts.csproj</LayoutProject></PropertyGroup></Project>
                    """);
                project.Write("Directory.Build.props", """
                    <Project>
                      <ItemGroup Condition="'$(MSBuildProjectName)' == 'Probe'">
                        <ProjectReference Include="$(LayoutProject)" Condition="'$(Configuration)|$(Platform)|$(TargetFramework)' == 'Release|x64|net10.0'" />
                      </ItemGroup>
                    </Project>
                    """);
            }
            if (mode is "imported-reference" or "imported-reference-removed")
            {
                project.Write("Probe.csproj", """
                    <Project>
                      <Import Project="build/Outer.props" />
                      <ItemGroup Condition="'$(Configuration)' == 'Release'"><ProjectReference Remove="Uncovered.csproj" /></ItemGroup>
                    </Project>
                    """);
                project.Write("build/Outer.props", """<Project><Import Project="Refs.props" /></Project>""");
                const string imported = """
                    <Project>
                      <ItemGroup Condition="'$(Configuration)|$(Platform)|$(TargetFramework)' == 'Release|x64|net10.0'">
                        <ProjectReference Include="Layouts.csproj" />
                      </ItemGroup>
                      <ItemGroup>
                        <ProjectReference Include="Uncovered.csproj" ReferenceOutputAssembly="false" />
                      </ItemGroup>
                    </Project>
                    """;
                project.Write("build/Refs.props", mode == "imported-reference-removed"
                    ? imported.Replace(""" ReferenceOutputAssembly="false" """.TrimEnd(), "") : imported);
            }
            if (mode.StartsWith("choose-", StringComparison.Ordinal))
            {
                project.Write("Probe.csproj", """
                    <Project>
                      <Import Project="build/ChooseReferences.props" />
                      <PropertyGroup><UseChoice>true</UseChoice></PropertyGroup>
                    </Project>
                    """);
                const string chooseReferences = """
                    <Project>
                      <Choose>
                        <When Condition="'$(Configuration)|$(Platform)|$(TargetFramework)' == 'Release|x64|net10.0'">
                          <PropertyGroup><SelectedLayout>Layouts.csproj</SelectedLayout></PropertyGroup>
                          <ItemGroup Condition="'$(UseChoice)' == 'true'"><ProjectReference Include="$(SelectedLayout)" /></ItemGroup>
                        </When>
                        <When Condition="'$(Configuration)' == 'Release'">
                          <ItemGroup><ProjectReference Include="Uncovered.csproj" /></ItemGroup>
                        </When>
                        <Otherwise><ItemGroup><ProjectReference Include="Layouts.csproj" /></ItemGroup></Otherwise>
                      </Choose>
                    </Project>
                    """;
                string condition = mode switch
                {
                    "choose-unknown" => "'$(UnavailableProperty)' == 'Release|x64|net10.0'",
                    "choose-or-precedence" => "'$(Configuration)' == 'Release' Or '$(Configuration)' == 'Debug' And '$(Platform)' == 'x86'",
                    "choose-or-grouped-false" => "('$(Configuration)' == 'Release' Or '$(Configuration)' == 'Debug') And '$(Platform)' == 'x86'",
                    "choose-or-nested" => "(('$(Configuration)' == 'Release' Or '$(Configuration)' == 'Debug') And ('$(Platform)' == 'x64' And '$(TargetFramework)' == 'net10.0'))",
                    "choose-or-short-circuit" => "('$(Configuration)' == 'Release' oR '$(UnavailableProperty)' == 'true') And ('$(Platform)' == 'x64' Or '$(UnavailableProperty)' != '')",
                    "choose-or-exists" => "(Exists('$(MSBuildThisFileDirectory)Missing.props') Or !Exists('$(MSBuildThisFileDirectory)Missing.props')) And '$(Configuration)' == 'Release'",
                    "choose-or-malformed" => "'$(Configuration)' == 'Release' Or ('$(Platform)' == 'x86'",
                    _ => "'$(Configuration)|$(Platform)|$(TargetFramework)' == 'Release|x64|net10.0'",
                };
                project.Write("build/ChooseReferences.props", chooseReferences.Replace(
                    "'$(Configuration)|$(Platform)|$(TargetFramework)' == 'Release|x64|net10.0'", condition));
                project.Write("build/ChooseCompile.props", """
                    <Project>
                      <Choose>
                        <When Condition="'$(Configuration)' == 'Release'">
                          <PropertyGroup><CompileSelected>true</CompileSelected></PropertyGroup>
                          <Choose>
                            <When Condition="'$(CompileSelected)|$(Platform)' == 'true|x64'">
                              <PropertyGroup><DefineConstants>$(DefineConstants);CHOSEN</DefineConstants></PropertyGroup>
                              <ItemGroup><Compile Include="Layouts.cs" /></ItemGroup>
                            </When>
                          </Choose>
                        </When>
                        <Otherwise><ItemGroup><Compile Include="Alternatives/Wrong.cs" /></ItemGroup></Otherwise>
                      </Choose>
                    </Project>
                    """);
            }
            if (mode.StartsWith("path-function", StringComparison.Ordinal))
            {
                string pathFunction = mode switch
                {
                    "path-function-outside" => "$([MSBuild]::GetPathOfFileAbove('SharedRefs.props', '$(MSBuildThisFileDirectory)../../../'))",
                    "path-function-unsupported" => "$([System.IO.Path]::GetPathRoot('build/SharedRefs.props'))",
                    _ => "$([MSBuild]::GetPathOfFileAbove('SharedRefs.props'))",
                };
                project.Write("Probe.csproj", """
                    <Project><Import Project="$([MSBuild]::NormalizePath('$(MSBuildThisFileDirectory)', 'build', 'nested', 'Start.props'))" /></Project>
                    """);
                project.Write("build/nested/Start.props", """
                    <Project>
                      <Import Project="$([MSBuild]::GetPathOfFileAbove('Missing.props'))"
                              Condition="$([MSBuild]::GetPathOfFileAbove('Missing.props')) != ''" />
                      <Import Project="PATH_FUNCTION" Condition="PATH_FUNCTION != ''" />
                    </Project>
                    """.Replace("PATH_FUNCTION", pathFunction));
                project.Write("SharedRefs.props", """<Project><ItemGroup><ProjectReference Include="Uncovered.csproj" /></ItemGroup></Project>""");
                project.Write("build/SharedRefs.props", """
                    <Project>
                      <PropertyGroup>
                        <Root>$([MSBuild]::EnsureTrailingSlash($([MSBuild]::GetDirectoryNameOfFileAbove('$(MSBuildThisFileDirectory)', 'Probe.csproj'))))</Root>
                      </PropertyGroup>
                      <Import Project="$([MSBuild]::NormalizeDirectory('$(Root)', 'build'))ReleaseRefs.props"
                              Condition="Exists($([MSBuild]::NormalizePath('$(Root)', 'build', 'ReleaseRefs.props')))" />
                    </Project>
                    """);
                project.Write("build/ReleaseRefs.props", """<Project><ItemGroup><ProjectReference Include="Layouts.csproj" /></ItemGroup></Project>""");
            }
            if (mode.StartsWith("string-function", StringComparison.Ordinal))
            {
                const string functionProject = """
                    <Project>
                      <PropertyGroup><ImportName>BUILD/REF.PROPS</ImportName></PropertyGroup>
                      <Import Project="$(ImportName.ToLowerInvariant().Replace('ref', 'refs'))" />
                    </Project>
                    """;
                project.Write("Probe.csproj", mode == "string-function-unsupported"
                    ? functionProject.Replace("ToLowerInvariant()", "ToLower()") : functionProject);
                project.Write("build/refs.props", """
                    <Project>
                      <PropertyGroup>
                        <LayoutReference>$([System.String]::Copy(' Layouts-CSPROJ ').Trim().Replace('-', '.').Replace('CSPROJ', 'csproj'))</LayoutReference>
                      </PropertyGroup>
                      <ItemGroup Condition="$(Configuration.ToUpperInvariant()) == 'RELEASE' And '$(Platform)' == 'x64'">
                        <ProjectReference Include="$(LayoutReference)" />
                      </ItemGroup>
                    </Project>
                    """);
            }
            if (mode.StartsWith("system-path-", StringComparison.Ordinal))
            {
                project.Write("Probe.csproj", mode == "system-path-outside" ? """
                    <Project><Import Project="$([System.IO.Path]::GetFullPath('../Outside.props', '$(MSBuildProjectDirectory)'))" /></Project>
                    """ : """
                    <Project><Import Project="$([System.IO.Path]::Combine('$(MSBuildProjectDirectory)', 'build', 'Refs.props'))" /></Project>
                    """);
                project.Write("build/Refs.props", """
                    <Project>
                      <PropertyGroup>
                        <Root>$([System.IO.Path]::GetFullPath('..', '$(MSBuildThisFileDirectory)'))</Root>
                        <LayoutName>$([System.IO.Path]::GetFileName('other/Layouts.PROJ').Replace('PROJ', 'proj'))</LayoutName>
                        <LayoutProject>$([System.IO.Path]::ChangeExtension($(LayoutName), '.csproj'))</LayoutProject>
                      </PropertyGroup>
                      <ItemGroup Condition="$([System.IO.Path]::GetExtension($(LayoutProject))) == '.csproj'">
                        <ProjectReference Include="$([System.IO.Path]::Combine($(Root), $(LayoutProject)))" />
                      </ItemGroup>
                    </Project>
                    """);
            }
            if (mode.StartsWith("wildcard-import", StringComparison.Ordinal))
            {
                project.Write("Probe.csproj", mode switch
                {
                    "wildcard-import-outside" => """<Project><Import Project="../outside/*.props" /></Project>""",
                    "wildcard-import-escaped" => """
                        <Project><Import Project="$([System.IO.Path]::Combine('$(MSBuildThisFileDirectory)', 'build', '?.props'))" /></Project>
                        """,
                    _ => """<Project><Import Project="build/Start.props" /></Project>""",
                });
                project.Write("build/Start.props", """
                    <Project>
                      <Import Project="$([System.IO.Path]::Combine('$(MSBuildThisFileDirectory)', ''))/?.props;deep/**/*.props;missing/*.props" />
                      <Import Project="?.props" />
                    </Project>
                    """);
                project.Write("build/B.props", """
                    <Project><PropertyGroup><Candidate>$(LayoutName).csproj</Candidate></PropertyGroup></Project>
                    """);
                project.Write("build/a.props", """
                    <Project><PropertyGroup><LayoutName>Layouts</LayoutName></PropertyGroup></Project>
                    """);
                project.Write("build/Ignore.props", """
                    <Project><ItemGroup><ProjectReference Include="Uncovered.csproj" /></ItemGroup></Project>
                    """);
                project.Write("build/deep/base.props", """
                    <Project><PropertyGroup><SelectedLayout>$(Candidate)</SelectedLayout></PropertyGroup></Project>
                    """);
                project.Write("build/deep/nested/refs.props", """
                    <Project>
                      <ItemGroup Condition="'$(Configuration)|$(Platform)|$(TargetFramework)' == 'Release|x64|net10.0'">
                        <ProjectReference Include="$(SelectedLayout)" />
                      </ItemGroup>
                    </Project>
                    """);
            }
            if (mode is "wildcard-reference" or "wildcard-reference-outside" or "wildcard-remove-outside")
            {
                project.Write("Probe.csproj", """<Project><Import Project="build/WildcardRefs.props" /></Project>""");
                project.Write("Decoys/nested/Uncovered.csproj", "<Project />");
                project.Write("build/WildcardRefs.props", mode switch
                {
                    "wildcard-reference-outside" => """
                        <Project><ItemGroup><ProjectReference Include="Layouts.csproj;../*/*.csproj" /></ItemGroup></Project>
                        """,
                    "wildcard-remove-outside" => """
                        <Project><ItemGroup><ProjectReference Include="Layouts.csproj" /><ProjectReference Remove="../*/*.csproj" /></ItemGroup></Project>
                        """,
                    _ => """
                        <Project>
                          <ItemGroup>
                            <ProjectReference Include="L?youts.csproj;Decoys/**/*.csproj;Decoys/stale/Absent.csproj;missing/*.csproj" />
                            <ProjectReference Remove="Decoys/**/*.csproj" Condition="'$(Configuration)|$(Platform)|$(TargetFramework)' == 'Release|x64|net10.0'" />
                          </ItemGroup>
                        </Project>
                        """,
                });
            }
            if (mode is "reference-invalid-culture" or "reference-incompatible-culture")
            {
                project.Write("Probe.csproj", """<Project><Import Project="build/References.props" /></Project>""");
                string arguments = mode == "reference-invalid-culture" ? "'Culture='" : "System.StringComparison.Ordinal,'Culture=tr-TR'";
                project.Write("build/References.props", $$"""
                    <Project><ItemGroup>
                      <Candidate Include="Layouts.csproj" />
                      <ProjectReference Include="@(Candidate->SplitLiteral('!',{{arguments}}))" />
                    </ItemGroup></Project>
                    """);
            }
            if (mode is "wildcard-exclude-update" or "wildcard-exclude-outside" or "wildcard-update-outside")
            {
                project.Write("Probe.csproj", """<Project><Import Project="build/ReferenceMetadata.props" /></Project>""");
                project.Write("Decoys/nested/Excluded.csproj", "<Project />");
                project.Write("Decoys/nested/BuildOnly.csproj", "<Project />");
                project.Write("build/ReferenceMetadata.props", mode switch
                {
                    "wildcard-exclude-outside" => """
                        <Project><ItemGroup><ProjectReference Include="Layouts.csproj" Exclude="../*/*.csproj" /></ItemGroup></Project>
                        """,
                    "wildcard-update-outside" => """
                        <Project><ItemGroup><ProjectReference Include="Layouts.csproj" /><ProjectReference Update="../*/*.csproj" ReferenceOutputAssembly="false" /></ItemGroup></Project>
                        """,
                    _ => """
                        <Project>
                          <ItemGroup>
                            <ProjectReference Include="L?youts.csproj;Decoys/**/*.csproj;Decoys/Missing.csproj"
                                              Exclude="Decoys/**/Excluded*.csproj;Decoys/Missing*.csproj"
                                              ReferenceOutputAssembly="false" />
                            <ProjectReference Include="Decoys/**/*.csproj" Exclude="Decoys/**/Excluded*.csproj" />
                            <ProjectReference Update="L?youts.csproj">
                              <ReferenceOutputAssembly Condition="'$(Configuration)|$(Platform)|$(TargetFramework)' == 'Release|x64|net10.0'">true</ReferenceOutputAssembly>
                            </ProjectReference>
                            <ProjectReference Update="Decoys/**/Build*.csproj" ReferenceOutputAssembly="false" />
                            <ProjectReference Update="Decoys/**/Excluded*.csproj;Missing/**/*.csproj" ReferenceOutputAssembly="true" />
                          </ItemGroup>
                        </Project>
                        """,
                });
            }
            if (mode.StartsWith("reference-metadata", StringComparison.Ordinal))
            {
                string additional = mode switch
                {
                    "reference-metadata-missing-pack" => "LayoutFlavor=Native;Configuration=Debug;Platform=x86",
                    "reference-metadata-invalid" => "LayoutFlavor",
                    _ => "LayoutFlavor=Native;Configuration=Debug;Platform=x86;TargetFramework=net10.0",
                };
                project.Write("Probe.csproj", """
                    <Project><Import Project="build/ReferenceOverrides.props" /></Project>
                    """);
                string conflict = mode == "reference-metadata-conflict"
                    ? """<ProjectReference Include="Layouts.csproj" AdditionalProperties="LayoutFlavor=Other" />""" : "";
                project.Write("build/ReferenceOverrides.props", $$"""
                    <Project>
                      <ItemGroup>
                        <ProjectReference Include="Layouts.csproj" SetTargetFramework="TargetFramework=net99.0" />
                        <ProjectReference Update="Layout*.csproj">
                          <AdditionalProperties Condition="'$(Configuration)' == 'Release'">{{additional}}</AdditionalProperties>
                        </ProjectReference>
                        {{conflict}}
                      </ItemGroup>
                    </Project>
                    """);
            }
            if (mode.StartsWith("global-remove", StringComparison.Ordinal))
            {
                string remove = mode == "global-remove-invalid"
                    ? "Configuration;Bad*Name"
                    : " configuration ; targetFramework ; layoutFlavor ";
                project.Write("Probe.csproj", """
                    <Project><Import Project="build/RemoveGlobals.props" /></Project>
                    """);
                project.Write("build/references/IncludeLayouts.props", """
                    <Project>
                      <PropertyGroup>
                        <LayoutIncludeDirectory>$(MSBuildThisFileDirectory)</LayoutIncludeDirectory>
                        <LayoutIncludeFile>$(LayoutIncludeDirectory)IncludeLayouts.props</LayoutIncludeFile>
                        <JoinInput>A||B%3bC</JoinInput>
                        <OverlapInput>A---B--C-D</OverlapInput>
                        <CaseSplitInput>XAbYabCZ</CaseSplitInput>
                        <CurrentCultureSplitInput>XıYiZIQ</CurrentCultureSplitInput>
                        <CultureSplitInput>Xe&#x301;YÉZ</CultureSplitInput>
                        <LiteralJoinInput>A--B-C----%20D%20</LiteralJoinInput>
                        <JoinOptionsInput>A| | B ||C</JoinOptionsInput>
                      </PropertyGroup>
                      <ItemGroup>
                        <LayoutCandidate Include="Layouts.seed" Role="layout" ReferenceOutputAssembly="invalid" />
                        <LayoutCandidate Include="Layouts.seed" Role="LAYOUT"
                            AdditionalProperties="TargetFramework=net99.0;LayoutFlavor=Wrong;Configuration=Wrong;Platform=x86" />
                        <LayoutCandidate Include="MissingBefore.seed" Role="layout" />
                        <LayoutCandidate Include="MissingFiltered.seed" Role="decoy" />
                        <ProjectReference Include="@(LayoutCandidate->WithMetadataValue('Role', 'layout')->'%(Filename).csproj'->Exists()->Reverse()->Distinct())"
                            SetTargetFramework="TargetFramework=net99.0" />
                        <LayoutCandidate Include="MissingLater.seed" />
                      </ItemGroup>
                    </Project>
                    """);
                project.Write("build/RemoveGlobals.props", $$"""
                    <Project>
                      <Import Project="references/IncludeLayouts.props" />
                      <ItemGroup Condition="'@(ProjectReference->Count())' == '1' And 'prefix:@(ProjectReference->'%(Filename)', '|'):end' == 'prefix:Layouts:end'">
                        <EscapedReference Include="$([MSBuild]::Escape('Layout*.csproj'))" />
                        <ProjectReference Include="@(EscapedReference);Gone%3bPart.csproj;Gone%3f.csproj;Gone%2a*.csproj" />
                        <ProjectReference Update="Layout%2A.csproj" ReferenceOutputAssembly="false" />
                        <ProjectReference Remove="$([MSBuild]::Escape('Gone;Part.csproj'));$([MSBuild]::Unescape('Gone%25253f.csproj%3bGone%25252a*.csproj'))" />
                        <ProjectReference Include="Drop%3f.csproj;Drop%3bPart.csproj"
                            Exclude="Drop%3F.csproj;Drop%3BPart.csproj" />
                        <ExcludedReference Include="ExcludedLayout.seed;csproj.seed" Action="EXCLUDE" />
                        <ExcludedReference Include="Layouts.seed" Action="Keep" />
                        <RemovedReference Include="Absent/Sub/RemovedLayout.seed;Absent/Sub/RemovedLayout.seed" Action="REMOVE" />
                        <RemovedReference Include="Layouts.seed" Action="Keep" />
                        <ProjectReference Include="ExcludedLayout.csproj;RemovedLayout.csproj"
                            Exclude="@(ExcludedReference->WithMetadataValue('Action','Exclude')->'%(Filename)'->Distinct(), '.')" />
                        <ProjectReference Remove="@(RemovedReference->WithMetadataValue('Action','Remove')->GetPathsOfAllDirectoriesAbove()->Combine('RemovedLayout.csproj'))" />
                        <EscapedCombineBase Include="Unused%3bDir" />
                        <ProjectReference Include="Unused%3bDir/Gone%253bPart.csproj" />
                        <ProjectReference Remove="@(EscapedCombineBase->Combine('Gone%3bPart.csproj'))" />
                        <MissingLayoutParts Include="MissingLayout;csproj" />
                        <ProjectReference Include="@(MissingLayoutParts, '%2e')" />
                        <ProjectReference Update="@(MissingLayoutParts, '%2e')">
                          <ReferenceOutputAssembly Condition="'%(ModifiedTime)|%(CreatedTime)|%(AccessedTime)' == '||'">false</ReferenceOutputAssembly>
                        </ProjectReference>
                        <LayoutUpdate Include="Case.seed" Match="Unused/MissingLater.csproj" />
                        <LayoutUpdate Include="case.seed" Match="Layouts.csproj" EncodedRole="Selected%3bCase" />
                        <LayoutUpdate Include="case.seed" Match="Unused/MissingDuplicate.csproj" />
                        <LayoutUpdate Include="Empty.seed" Match="" />
                        <TrimCandidate Include="%20%20CASE%20;%20" />
                        <TrimCharacterCandidate Include="XXSECONDYY" />
                        <TrimSideCandidate Include="%20LEFT%20" />
                        <BoundaryCandidate Include="One%3bPart.seed;two.SEED" />
                        <PaddingCandidate Include="A%3bB;Longer" />
                        <ComparisonCandidate Include="A%3bB;a%3bB;B;0" />
                        <OrderingCandidate Include="A%3bB;B;0" />
                        <SplitCandidate Include="A%7c%7cB;C%20D" />
                        <OptionCandidate Include="A%7c%20%7c%20B%20%7c%7cC" />
                        <DelimiterCandidate Include="A--B-C--D" />
                        <CurrentCultureSplitCandidate Include="XıYiZIQ" />
                        <CultureSplitCandidate Include="Xe&#x301;YÉZ" />
                        <CaseSplitCandidate Include="XAb%20abc%20YabCZ" />
                        <OverlapCandidate Include="A---B--C-D" />
                        <MultiDelimiterCandidate Include="A--%20~%7c%20B-C%20--D" />
                        <LiteralOptionsCandidate Include="A--%20--%20B-C%20--D" />
                        <ProjectReference Update="@(LayoutUpdate->HasMetadata('Match')->DistinctWithCase()->Metadata('Match')->DirectoryName()->'%(Identity)/Layouts.csproj')" SetConfiguration="Configuration=Wrong"
                            Condition="$([MSBuild]::Unescape($([MSBuild]::Escape(&quot;@(LayoutUpdate->AnyHaveMetadataValue('Match','Layouts.csproj'))&quot;)))) And @(LayoutUpdate->Count()) &gt; 3 And @(LayoutUpdate->HasMetadata('Match')->DistinctWithCase()->'%(Filename)') == 'Case;case'"
                            LayoutCount="selected%2d@(LayoutUpdate->HasMetadata('Match')->DistinctWithCase()->Count())"
                            EscapedStamp="left%3bRight%252a">
                          <LayoutMatch>%(LayoutCount)-@(LayoutUpdate->AnyHaveMetadataValue('Match','Layouts.csproj'))</LayoutMatch>
                          <SelectedNames>names:@(LayoutUpdate->HasMetadata('Match')->DistinctWithCase()->'%(Filename)', '%7c'):end</SelectedNames>
                          <RoundTrip>%(EscapedStamp)</RoundTrip>
                          <IntrinsicIdentity>$([MSBuild]::Escape(%(Identity)))</IntrinsicIdentity>
                          <IntrinsicRound>$([MSBuild]::Unescape('%(EscapedStamp)'))</IntrinsicRound>
                          <ShieldedList>$([MSBuild]::Escape('prefix-%(Filename)-@(LayoutUpdate->'%(Filename)')'))</ShieldedList>
                          <ExpandedList>$([MSBuild]::Unescape($([MSBuild]::Escape("@(LayoutUpdate->HasMetadata('Match')->DistinctWithCase()->'%(Filename)', '|')"))))</ExpandedList>
                          <ReescapedList>$([MSBuild]::Escape($([MSBuild]::Unescape("@(LayoutUpdate->'%(Filename)')"))))</ReescapedList>
                          <TransformedNames>@(LayoutUpdate->HasMetadata('Match')->DistinctWithCase()->'$([MSBuild]::Unescape($([MSBuild]::Escape("%(Filename)"))))', '|')</TransformedNames>
                          <LiteralNames>@(LayoutUpdate->HasMetadata('Match')->DistinctWithCase()->'$([MSBuild]::Escape($([MSBuild]::Unescape("%(Filename)"))))', '|')</LiteralNames>
                          <TrimmedNames>@(TrimCandidate->Trim()->ToLowerInvariant()->Replace('case','matched'), '|')</TrimmedNames>
                          <CharacterTrimmed>@(TrimCharacterCandidate->Trim('%58%59')->ToLowerInvariant())</CharacterTrimmed>
                          <SideTrimmed>@(TrimSideCandidate->TrimStart())|@(TrimSideCandidate->TrimEnd())|@(TrimCharacterCandidate->TrimStart('%58')->TrimEnd('%59'))</SideTrimmed>
                          <StartResults>@(BoundaryCandidate->StartsWith('One%3b')->Replace('True','matched'), '|')</StartResults>
                          <EndResults>@(BoundaryCandidate->EndsWith('.seed')->Replace('True','matched'), '|')</EndResults>
                          <ContainsResults>@(BoundaryCandidate->Contains('%3b'), '|')</ContainsResults>
                          <IndexResults>@(BoundaryCandidate->IndexOf('.seed'), '|')|@(BoundaryCandidate->IndexOf('e', 3), '|')|@(BoundaryCandidate->IndexOf('e', 3, 5), '|')</IndexResults>
                          <LastResults>@(BoundaryCandidate->LastIndexOf('e'), '|')|@(BoundaryCandidate->LastIndexOf('e', 5), '|')|@(BoundaryCandidate->LastIndexOf('e', 5, 6), '|')</LastResults>
                          <SliceResults>@(BoundaryCandidate->Substring(3), '|')|@(BoundaryCandidate->Substring(3, 2), '|')</SliceResults>
                          <EditResults>@(BoundaryCandidate->Insert(3,'%3b'), '|')|@(BoundaryCandidate->Remove(3), '|')|@(BoundaryCandidate->Remove(3, 1), '|')</EditResults>
                          <PaddingResults>@(PaddingCandidate->PadLeft(5), '|')|@(PaddingCandidate->PadRight(5, '%3b'), '|')|@(PaddingCandidate->PadLeft(2, '0'), '|')</PaddingResults>
                          <ComparisonResults>@(ComparisonCandidate->Equals('A%3bB'), '|')|@(OrderingCandidate->CompareTo('A%3bB'), '|')</ComparisonResults>
                          <SplitResults>@(SplitCandidate->Split('%7c', 2), ':')|@(SplitCandidate->Split(), ':')</SplitResults>
                          <JoinResults>@(SplitCandidate->'$([System.String]::Join("%2d","A","B"))', '|')</JoinResults>
                          <DirectJoin>@(SplitCandidate->'$([System.String]::Join("-", $(JoinInput.Split("|", 2))))', '|')</DirectJoin>
                          <LiteralJoin>@(SplitCandidate->'$([System.String]::Join("|", $(LiteralJoinInput.SplitLiteral("%2d%2d"))))', ':')</LiteralJoin>
                          <LiteralJoinWithoutEmpty>@(SplitCandidate->'$([System.String]::Join("|", $(LiteralJoinInput.SplitLiteral("--", System.StringSplitOptions.RemoveEmptyEntries))))', ':')</LiteralJoinWithoutEmpty>
                          <LiteralJoinTrimmed>@(SplitCandidate->'$([System.String]::Join("|", $(LiteralJoinInput.SplitLiteral("--", System.StringSplitOptions.TrimEntries))))', ':')</LiteralJoinTrimmed>
                          <LiteralJoinOptions>@(SplitCandidate->'$([System.String]::Join("|", $(LiteralJoinInput.SplitLiteral("--", 3, "System.StringSplitOptions.TrimEntries, RemoveEmptyEntries"))))', ':')</LiteralJoinOptions>
                          <FilteredJoin>@(SplitCandidate->'$([System.String]::Join("-", $(JoinOptionsInput.Split("|", System.StringSplitOptions.RemoveEmptyEntries))))', '|')</FilteredJoin>
                          <TrimmedJoin>@(SplitCandidate->'$([System.String]::Join("-", $(JoinOptionsInput.Split("|", System.StringSplitOptions.TrimEntries))))', '|')</TrimmedJoin>
                          <BoundedJoin>@(SplitCandidate->'$([System.String]::Join("-", $(JoinOptionsInput.Split("|", 2, "System.StringSplitOptions.TrimEntries, System.StringSplitOptions.RemoveEmptyEntries"))))', '|')</BoundedJoin>
                          <StandaloneOptions>@(OptionCandidate->Split('%7c', System.StringSplitOptions.RemoveEmptyEntries))|@(OptionCandidate->Split('|', System.StringSplitOptions.TrimEntries))|@(OptionCandidate->Split('|', 'System.StringSplitOptions.TrimEntries, RemoveEmptyEntries'))|@(OptionCandidate->Split('|', 2, 'System.StringSplitOptions.TrimEntries, RemoveEmptyEntries'))</StandaloneOptions>
                          <DelimiterResults>@(DelimiterCandidate->Split('--'))|@(DelimiterCandidate->Replace('--','~')->Split('~'))</DelimiterResults>
                          <CaseSplit>@(CaseSplitCandidate->SplitLiteral('ab','abc'))|@(CaseSplitCandidate->SplitLiteral('ab','abc',System.StringComparison.OrdinalIgnoreCase))|@(CaseSplitCandidate->SplitLiteral('ab','abc',2,'System.StringSplitOptions.TrimEntries, RemoveEmptyEntries',System.StringComparison.OrdinalIgnoreCase))</CaseSplit>
                          <NamedCultureSplit>@(CurrentCultureSplitCandidate->SplitLiteral('I','Culture=tr-TR'))|@(CurrentCultureSplitCandidate->SplitLiteral('I',System.StringComparison.CurrentCultureIgnoreCase,'Culture=en-US'))</NamedCultureSplit>
                          <NamedCultureSplitJoin>@(SplitCandidate->'$([System.String]::Join("+", $(CurrentCultureSplitInput.SplitLiteral("I", 2, System.StringSplitOptions.TrimEntries, System.StringComparison.CurrentCultureIgnoreCase, "Culture=en-US"))))', ':')</NamedCultureSplitJoin>
                          <CurrentCultureSplit>@(CurrentCultureSplitCandidate->SplitLiteral('I',System.StringComparison.CurrentCulture))|@(CurrentCultureSplitCandidate->SplitLiteral('I',System.StringComparison.CurrentCultureIgnoreCase))</CurrentCultureSplit>
                          <CurrentCultureSplitJoin>@(SplitCandidate->'$([System.String]::Join("+", $(CurrentCultureSplitInput.SplitLiteral("I", System.StringComparison.CurrentCultureIgnoreCase))))', ':')</CurrentCultureSplitJoin>
                          <CultureSplit>@(CultureSplitCandidate->SplitLiteral('é',System.StringComparison.InvariantCulture))|@(CultureSplitCandidate->SplitLiteral('é','éY',System.StringComparison.InvariantCultureIgnoreCase))</CultureSplit>
                          <CultureSplitJoin>@(SplitCandidate->'$([System.String]::Join("+", $(CultureSplitInput.SplitLiteral("é", 2, System.StringSplitOptions.TrimEntries, System.StringComparison.InvariantCultureIgnoreCase))))', ':')</CultureSplitJoin>
                          <OrdinalSplit>@(CaseSplitCandidate->SplitLiteral('ab','abc',System.StringComparison.Ordinal))|@(CaseSplitCandidate->SplitLiteral('ab','abc',2,System.StringSplitOptions.TrimEntries,System.StringComparison.Ordinal))</OrdinalSplit>
                          <OrdinalSplitJoin>@(SplitCandidate->'$([System.String]::Join("+", $(CaseSplitInput.SplitLiteral("ab", "abc", System.StringComparison.Ordinal))))', ':')</OrdinalSplitJoin>
                          <CaseSplitJoin>@(SplitCandidate->'$([System.String]::Join("+", $(CaseSplitInput.SplitLiteral("ab", "abc", System.StringComparison.OrdinalIgnoreCase))))', ':')</CaseSplitJoin>
                          <OverlappingDelimiters>@(OverlapCandidate->SplitLiteral('-','--','---'))|@(OverlapCandidate->SplitLiteral('---','--','-'))|@(OverlapCandidate->SplitLiteral('-','---',2))</OverlappingDelimiters>
                          <OverlappingJoin>@(SplitCandidate->'$([System.String]::Join("+", $(OverlapInput.SplitLiteral("-", "--", "---"))))', ':')</OverlappingJoin>
                          <MultiDelimiterResults>@(MultiDelimiterCandidate->SplitLiteral('--','~%7c','System.StringSplitOptions.TrimEntries, RemoveEmptyEntries'))|@(MultiDelimiterCandidate->SplitLiteral('--','~%7c',2,'System.StringSplitOptions.TrimEntries, RemoveEmptyEntries'))</MultiDelimiterResults>
                          <StandaloneLiteralOptions>@(LiteralOptionsCandidate->SplitLiteral('--', System.StringSplitOptions.RemoveEmptyEntries))|@(LiteralOptionsCandidate->SplitLiteral('--', System.StringSplitOptions.TrimEntries))|@(LiteralOptionsCandidate->SplitLiteral('--', 2, 'System.StringSplitOptions.TrimEntries, RemoveEmptyEntries'))</StandaloneLiteralOptions>
                          <LiteralDelimiterResults>@(DelimiterCandidate->SplitLiteral('%2d%2d'))|@(LiteralOptionsCandidate->SplitLiteral('--', 'System.StringSplitOptions.TrimEntries, RemoveEmptyEntries'))|@(DelimiterCandidate->SplitLiteral('--', 2))</LiteralDelimiterResults>
                          <UpperNames>@(LayoutUpdate->HasMetadata('Match')->DistinctWithCase()->Replace('.seed','%2ecsproj')->ToUpperInvariant(), '|')</UpperNames>
                          <EncodedRoleMatch>@(LayoutUpdate->AnyHaveMetadataValue('EncodedRole','Selected%3BCase'))</EncodedRoleMatch>
                          <EscapedNameMatch>@(LayoutUpdate->AnyHaveMetadataValue('EncodedR%6fle','Selected%3bCase'))</EscapedNameMatch>
                          <GlobalPropertiesToRemove Condition="Exists('Layouts%2ecsproj') And '%(RoundTrip)' == 'left;Right%252a' And '%(IntrinsicIdentity)|%(IntrinsicRound)' == 'Layouts.csproj|left;Right*' And '%(ShieldedList)' == 'prefix-Layouts-%40%28LayoutUpdate-%3e%27%25%28Filename%29%27%29' And '%(ExpandedList)|%(TransformedNames)' == 'Case|case|Case|case' And '%(LiteralNames)' == '%25%28Filename%29|%25%28Filename%29' And '%(UpperNames)' == 'CASE.CSPROJ|CASE.CSPROJ' And '%(TrimmedNames)|%(CharacterTrimmed)' == 'matched||second' And '%(SideTrimmed)' == 'LEFT | LEFT|SECOND' And '%(StartResults)|%(EndResults)' == 'matched|False|matched|False' And '%(ContainsResults)|%(IndexResults)' == 'True|False|8|-1|10|-1|-1|-1' And '%(LastResults)|%(SliceResults)' == '11|-1|2|-1|2|-1|;Part.seed|.SEED|;P|.S' And '%(EditResults)' == 'One;;Part.seed|two;.SEED|One|two|OnePart.seed|twoSEED' And '%(PaddingResults)' == '  A;B|Longer|A;B;;|Longer|A;B|Longer' And '%(ComparisonResults)' == 'True|False|False|False|0|1|-1' And '%(SplitResults)|%(JoinResults)' == 'A;|B:C D|A||B:C;D|A-B|A-B' And '%(DirectJoin)' == 'A-|B;C|A-|B;C' And '%(LiteralJoin)' == 'A|B-C|| D :A|B-C|| D ' And '%(LiteralJoinWithoutEmpty)' == 'A|B-C| D :A|B-C| D ' And '%(LiteralJoinTrimmed)' == 'A|B-C||D:A|B-C||D' And '%(LiteralJoinOptions)' == 'A|B-C|D:A|B-C|D' And '%(FilteredJoin)' == 'A- - B -C|A- - B -C' And '%(TrimmedJoin)' == 'A--B--C|A--B--C' And '%(BoundedJoin)' == 'A-B ||C|A-B ||C' And '%(StandaloneOptions)' == 'A; ; B ;C|A;;B;;C|A;B;C|A;B ||C' And '%(DelimiterResults)' == 'A;;B;C;;D|A;B-C;D' And '%(CaseSplit)' == 'XAb ; Y;CZ|X; ; Y;Z|X;YabCZ' And '%(NamedCultureSplit)' == 'XıYiZ;Q|XıY;Z;Q' And '%(NamedCultureSplitJoin)' == 'XıY+ZIQ:XıY+ZIQ' And '%(CurrentCultureSplit)' == 'XıYiZ;Q|X;YiZ;Q' And '%(CurrentCultureSplitJoin)' == 'X+YiZ+Q:X+YiZ+Q' And '%(CultureSplit)' == 'X;YÉZ|X;;Z' And '%(CultureSplitJoin)' == 'X+YÉZ:X+YÉZ' And '%(OrdinalSplit)' == 'XAb ; Y;CZ|XAb;YabCZ' And '%(OrdinalSplitJoin)' == 'XAbY+CZ:XAbY+CZ' And '%(CaseSplitJoin)' == 'X+Y+Z:X+Y+Z' And '%(OverlappingDelimiters)' == 'A;B;C;D|A;B;C;D|A;B--C-D' And '%(OverlappingJoin)' == 'A+B+C+D:A+B+C+D' And '%(MultiDelimiterResults)' == 'A;B-C;D|A;B-C --D' And '%(StandaloneLiteralOptions)' == 'A; ; B-C ;D|A;;B-C;D|A;B-C --D' And '%(LiteralDelimiterResults)' == 'A;B-C;D|A;B-C;D|A;B-C--D' And '%(ReescapedList)' == '%40%28LayoutUpdate-%3e%27%25%28Filename%29%27%29' And '%(EncodedRoleMatch)|%(EscapedNameMatch)' == 'true|false' And Exists('@(ProjectReference->WithMetadataValue('Filename','Layouts')->'%(Identity)')') And '%(LayoutMatch)' == 'selected-2-true' And '%(SelectedNames)' == 'names:Case|case:end' And @(LayoutUpdate->HasMetadata('Match')->DistinctWithCase()->Count()) == 2 And '%(Identity)|%(RelativeDir)|%(RecursiveDir)' == 'Layouts.csproj||' And '%(DefiningProjectFullPath)' == '$(LayoutIncludeFile)' And '%(ProjectReference.DefiningProjectDirectory)' == '$(LayoutIncludeDirectory)' And '%(ProjectReference.DefiningProjectName)%(DefiningProjectExtension)' == 'IncludeLayouts.props' And '%(RootDir)' != '' And '%(ProjectReference.RootDir)%(Directory)%(Filename)%(Extension)' == '%(FullPath)' And '%(ModifiedTime)' != '' And '%(CreatedTime)' != '' And '%(ProjectReference.AccessedTime)' != ''">%(ProjectReference.GlobalPropertiesToRemove);Platform</GlobalPropertiesToRemove>
                        </ProjectReference>
                      </ItemGroup>
                      <ItemDefinitionGroup Condition="'$(Configuration)' == 'Release'">
                        <ProjectReference Condition="'$(Platform)' == 'x64'">
                          <LayoutPropertiesToRemove>{{remove}}</LayoutPropertiesToRemove>
                          <GlobalPropertiesToRemove Condition="'$(TargetFramework)' == 'net10.0' And '%(LayoutPropertiesToRemove)' != ''">%(LayoutPropertiesToRemove)</GlobalPropertiesToRemove>
                          <SetPlatform>Platform=x86</SetPlatform>
                        </ProjectReference>
                      </ItemDefinitionGroup>
                      <ItemDefinitionGroup Condition="'$(Configuration)' == 'Debug'">
                        <ProjectReference>
                          <GlobalPropertiesToRemove>Bad*Name</GlobalPropertiesToRemove>
                        </ProjectReference>
                      </ItemDefinitionGroup>
                    </Project>
                    """);
            }
            const string symbolProject = """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><DefineConstants>LAYOUT_BASE</DefineConstants></PropertyGroup>
                  <PropertyGroup Condition="'$(Configuration)|$(Platform)|$(TargetFramework)' == 'Release|x64|net10.0'">
                    <DefineConstants>$(DefineConstants);LAYOUT_RELEASE</DefineConstants>
                  </PropertyGroup>
                </Project>
                """;
            if (mode is "symbols-imports" or "symbols-import-cycle")
            {
                project.Write("Directory.Build.props", """
                    <Project>
                      <Import Project="build/Common.props" />
                      <Import Project="build/Optional.props" Condition="Exists('$(MSBuildThisFileDirectory)build/Optional.props')" />
                    </Project>
                    """);
                project.Write("build/Common.props", mode == "symbols-import-cycle" ? """
                    <Project><Import Project="../Directory.Build.props" /></Project>
                    """ : """
                    <Project><PropertyGroup><DefineConstants>LAYOUT_BASE</DefineConstants><LayoutRelease>DISCARDED</LayoutRelease></PropertyGroup></Project>
                    """);
                project.Write("build/Release.props", """
                    <Project>
                      <PropertyGroup>
                        <LayoutRelease Condition="'$(LayoutRelease)' == 'DISCARDED'">LAYOUT_RELEASE</LayoutRelease>
                        <DefineConstants>$(DefineConstants);$(LayoutRelease)</DefineConstants>
                      </PropertyGroup>
                    </Project>
                    """);
            }
            if (mode == "compile-missing")
            {
                project.Write("build/Compile.props", """
                    <Project><ItemGroup Condition="'$(Configuration)' == 'Release'">
                      <Compile Include="Uncovered.cs" />
                    </ItemGroup></Project>
                    """);
            }
            if (mode == "compile-include")
            {
                project.Write("build/Compile.props", """
                    <Project>
                      <ItemGroup Condition="'$(Configuration)|$(Platform)|$(TargetFramework)' == 'Release|x64|net10.0'">
                        <Compile Include="Layouts.cs" />
                      </ItemGroup>
                      <ItemGroup Condition="'$(Platform)' != 'x64'">
                        <Compile Include="Alternatives/**/*.cs" Exclude="Alternatives/Ignored.cs" />
                      </ItemGroup>
                    </Project>
                    """);
            }
            project.Write("Layouts.csproj", mode switch
            {
                "transitive" => """<Project><ItemGroup><ProjectReference Include="Fields.csproj" /></ItemGroup></Project>""",
                "conditional-transitive" => """
                    <Project><ItemGroup>
                      <ProjectReference Include="Fields.csproj" Condition="'$(Configuration)' == 'Release'" />
                    </ItemGroup></Project>
                    """,
                "cycle" => """<Project><ItemGroup><ProjectReference Include="Probe.csproj" /></ItemGroup></Project>""",
                "symbols" => symbolProject,
                "symbols-no-framework" => symbolProject.Replace("</Project>",
                    "<PropertyGroup><DisableImplicitFrameworkDefines>true</DisableImplicitFrameworkDefines></PropertyGroup></Project>"),
                "symbols-unsupported" => symbolProject.Replace("LAYOUT_BASE", "$(OtherProperty)"),
                "symbols-imports" or "symbols-import-cycle" => """
                    <Project Sdk="Microsoft.NET.Sdk">
                      <PropertyGroup><DefineConstants>$(DefineConstants);PROJECT_LOCAL</DefineConstants></PropertyGroup>
                      <ImportGroup Condition="'$(Configuration)|$(Platform)|$(TargetFramework)' == 'Release|x64|net10.0'">
                        <Import Project="$(MSBuildProjectDirectory)/build/Release.props" />
                      </ImportGroup>
                    </Project>
                    """,
                "compile-include" => """
                    <Project Sdk="Microsoft.NET.Sdk">
                      <PropertyGroup><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup>
                      <Import Project="build/Compile.props" />
                    </Project>
                    """,
                "compile-remove" => """
                    <Project Sdk="Microsoft.NET.Sdk">
                      <ItemGroup>
                        <Compile Remove="Alternatives/**/*.cs" Condition="'$(Configuration)|$(Platform)|$(TargetFramework)' == 'Release|x64|net10.0'" />
                        <Compile Remove="Layouts.cs;Alternatives/Ignored.cs" Condition="'$(Configuration)' != 'Release'" />
                      </ItemGroup>
                    </Project>
                    """,
                "compile-missing" => """
                    <Project Sdk="Microsoft.NET.Sdk">
                      <Import Project="build/Compile.props" />
                    </Project>
                    """,
                "string-functions" => """
                    <Project Sdk="Microsoft.NET.Sdk">
                      <PropertyGroup>
                        <DefineConstants>$(DefineConstants);LAYOUT_$(Configuration.ToUpperInvariant());$([System.String]::Concat('FRAMEWORK-', $(TargetFramework)).Replace('-', '_').Replace('.', '_').ToUpperInvariant())</DefineConstants>
                      </PropertyGroup>
                    </Project>
                    """,
                var name when name.StartsWith("reference-metadata", StringComparison.Ordinal) => """
                    <Project Sdk="Microsoft.NET.Sdk">
                      <PropertyGroup>
                        <LayoutFlavor>Fallback</LayoutFlavor>
                        <Configuration>Release</Configuration>
                      </PropertyGroup>
                      <PropertyGroup Condition="'$(LayoutFlavor)|$(Configuration)|$(Platform)|$(TargetFramework)' == 'Native|Debug|x86|net10.0'">
                        <DefineConstants>$(DefineConstants);PROJECT_OVERRIDE</DefineConstants>
                      </PropertyGroup>
                    </Project>
                    """,
                var name when name.StartsWith("global-remove", StringComparison.Ordinal) => $"""
                    <Project Sdk="Microsoft.NET.Sdk">
                      <PropertyGroup>
                        {(mode == "global-remove-missing-framework" ? "" : "<TargetFramework>net10.0</TargetFramework>")}
                        <LayoutFlavor>Native</LayoutFlavor>
                        <Configuration>LocalLayout</Configuration>
                      </PropertyGroup>
                      <PropertyGroup Condition="'$(LayoutFlavor)|$(Configuration)|$(Platform)|$(TargetFramework)' == 'Native|LocalLayout|AnyCPU|net10.0'">
                        <DefineConstants>$(DefineConstants);LOCAL_SELECTION</DefineConstants>
                      </PropertyGroup>
                      {(mode == "global-remove-transitive" ? """
                          <ItemGroup>
                            <ProjectReference Include="Fields.csproj" AdditionalProperties="LayoutFlavor=Nested;TargetFramework=net10.0" />
                          </ItemGroup>
                          """ : "")}
                    </Project>
                    """,
                var choice when choice.StartsWith("choose-", StringComparison.Ordinal) => """
                    <Project Sdk="Microsoft.NET.Sdk">
                      <PropertyGroup><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup>
                      <Import Project="build/ChooseCompile.props" />
                    </Project>
                    """,
                _ => "<Project />",
            });
            layoutProject = new("Probe.csproj", [("Native.cs", source, true)]);
            var projects = new Dictionary<string, Win32PInvoke.LayoutProject> { [layoutProject.Path] = layoutProject };
            bool transitive = mode is "transitive" or "conditional-transitive" or "global-remove-transitive";
            if (transitive)
            {
                const string offsets = "public struct Offsets {";
                int start = types.IndexOf(offsets, StringComparison.Ordinal);
                int end = types.IndexOf('}', start) + 1;
                string fields = types[start..end];
                types = types.Remove(start, end - start);
                if (mode == "global-remove-transitive")
                {
                    fields = "#if NESTED_SELECTION\n" + fields + "\n#endif";
                    project.Write("Fields.csproj", """
                        <Project Sdk="Microsoft.NET.Sdk">
                          <PropertyGroup><LayoutFlavor>Wrong</LayoutFlavor></PropertyGroup>
                          <PropertyGroup Condition="'$(LayoutFlavor)|$(Configuration)|$(Platform)|$(TargetFramework)' == 'Nested|Debug|AnyCPU|net10.0'">
                            <DefineConstants>$(DefineConstants);NESTED_SELECTION</DefineConstants>
                          </PropertyGroup>
                        </Project>
                        """);
                }
                else
                {
                    project.Write("Fields.csproj", "<Project />");
                }
                projects.Add("Fields.csproj", new("Fields.csproj", [("Fields.cs", fields, true)]));
            }

            var layoutSources = new List<(string Path, string? Text, bool Usable)> { ("Layouts.cs", types, true) };
            if (mode is "compile-include" or "compile-remove")
            {
                layoutSources.Add(("Alternatives/Wrong.cs", types.Replace("public int Inherit;", "public short Inherit;")
                    .Replace("public nint Event;", "public short Event;"), true));
                layoutSources.Add(("Alternatives/Ignored.cs", "this source must not be compiled", true));
            }
            if (mode.StartsWith("choose-", StringComparison.Ordinal))
            {
                layoutSources[0] = ("Layouts.cs", "#if CHOSEN\n" + types + "\n#endif", true);
                layoutSources.Add(("Alternatives/Wrong.cs", types.Replace("public nint Event;", "public short Event;"), true));
            }
            projects.Add("Layouts.csproj", new("Layouts.csproj", layoutSources));
            var graph = new Win32PInvoke.LayoutProjectGraph(project.Root, projects);
            layoutProject = graph.Resolve(layoutProject.Path, new(configuration, platform, targetFramework))!;
        }

        var method = WithProjectCulture(() => layoutProject.TreeFor("Native.cs")?.GetRoot().DescendantNodes()
            .OfType<MethodDeclarationSyntax>().Single());

        const string metadataFile = "Windows.Win32.winmd";
        string docsFile = export.ToLowerInvariant() + ".md";
        string? publishedRoot = Environment.GetEnvironmentVariable("HAIRS_CLOSEHANDLE_REFERENCE_ROOT");
        bool published = !string.IsNullOrEmpty(publishedRoot);
        if (published)
        {
            byte[] metadata = File.ReadAllBytes(Path.Combine(publishedRoot!, metadataFile));
            byte[] docs = File.ReadAllBytes(Path.Combine(publishedRoot!, docsFile));
            Assert.Equal(MetadataPin, DeterministicVerification.Fingerprint(metadata));
            Assert.Equal(create ? "sha256:35e9a263e8ed4be43673ae0ac97e1f1a3d262eb7fcd95d483c4b920b9ba9e02d"
                : "sha256:4e87c9ba87389e4057d97aaff584084873df2a9595fd60e38e24d9f7a8263ed2",
                DeterministicVerification.Fingerprint(docs));
            project.WriteBytes(metadataFile, metadata);
            project.WriteBytes(docsFile, docs);
        }
        else
        {
            project.WriteBytes(metadataFile, Metadata.Value);
            project.Write(docsFile, "Test snapshot: last error is available on failure.");
        }

        var reference = new Win32PInvoke.Reference(
            new(metadataFile, published ? PublishedVersion : "test", Pin(metadataFile)),
            "Windows.Win32.Storage.FileSystem.Apis", export,
            new(docsFile, published ? DocumentationCommit : "test", Pin(docsFile), docsFile + "#-returns", true));
        using var verifier = new Win32PInvoke(project.Root);
        Win32PInvoke.Evidence result = WithProjectCulture(() => verifier.Check(method, reference, layoutProject, layoutProject.References.Problem ?? "missing"));
        Assert.Equal(outcome, result.Result);
        string[] diagnostic = mode switch
        {
            "compile-missing" => ["Layouts.csproj", "build/Compile.props", "Compile Include", "Uncovered.cs"],
            "wildcard-update-outside" => ["Probe.csproj", "ProjectReference Update", "../*/*.csproj"],
            "wildcard-import-outside" => ["Import Project", "../outside/*.props"],
            "reference-invalid-culture" => ["Probe.csproj", "build/References.props", "ProjectReference Include", "SplitLiteral('!','Culture=')"],
            "reference-incompatible-culture" => ["build/References.props", "ProjectReference Include", "System.StringComparison.Ordinal,'Culture=tr-TR'"],
            "reference-metadata-invalid" => ["build/ReferenceOverrides.props", "ProjectReference Update metadata AdditionalProperties", "LayoutFlavor"],
            "reference-metadata-missing-pack" => ["Layouts.csproj", "reference pack", "net99.0"],
            "symbols-import-cycle" => ["Directory.Build.props", "Import cycle"],
            _ => []
        };
        Assert.All(diagnostic, expected => Assert.Contains(expected, result.Problem));
        if (mode is "choose-unknown" or "choose-or-malformed" or "path-function-outside" or
            "path-function-unsupported" or "string-function-unsupported" or "system-path-outside" or
            "wildcard-import-outside" or "wildcard-import-escaped")
        {
            Assert.Null(method);
            Assert.Contains("could not be evaluated", result.Problem);
            return;
        }

        if (typed)
        {
            Assert.NotNull(result.LayoutInputs);
            Assert.Equal(mode.StartsWith("global-remove", StringComparison.Ordinal) ? "tr-TR" : CultureInfo.CurrentCulture.Name,
                result.LayoutInputs.Culture);
            Assert.Equal("Probe.csproj", result.LayoutInputs.Project);
            Assert.Equal(configuration, result.LayoutInputs.Configuration);
            Assert.Equal(platform, result.LayoutInputs.Platform);
            Assert.Equal(targetFramework, result.LayoutInputs.TargetFramework);
            if ((mode is "global-remove" or "global-remove-transitive") && outcome == "passed")
            {
                var dependency = result.LayoutInputs.ProjectReferences![0];
                Assert.Equal(["CONFIGURATION", "LAYOUTFLAVOR", "PLATFORM", "TARGETFRAMEWORK"], dependency.RemovedGlobalProperties);
                Assert.Equal("LocalLayout", dependency.Configuration);
                Assert.Equal("AnyCPU", dependency.Platform);
                Assert.Equal("net10.0", dependency.TargetFramework);
                Assert.Contains("LOCAL_SELECTION", dependency.PreprocessorSymbols!);
                if (mode == "global-remove-transitive")
                {
                    var fields = result.LayoutInputs.ProjectReferences[1];
                    Assert.Equal(["CONFIGURATION", "PLATFORM"], fields.RemovedGlobalProperties);
                    Assert.Equal("Debug", fields.Configuration);
                    Assert.Contains("NESTED_SELECTION", fields.PreprocessorSymbols!);
                }
            }
            if (mode is "reference-metadata" or "reference-metadata-missing-pack")
            {
                var dependency = Assert.Single(result.LayoutInputs.ProjectReferences!);
                Assert.Equal("Debug", dependency.Configuration);
                Assert.Equal("x86", dependency.Platform);
                Assert.StartsWith("sha256:", dependency.GlobalPropertiesFingerprint);
                Assert.Equal(outcome == "passed" ? "net10.0" : "net99.0", dependency.TargetFramework);
                if (outcome == "passed")
                {
                    Assert.Contains("PROJECT_OVERRIDE", dependency.PreprocessorSymbols!);
                    Assert.StartsWith("10.0.", dependency.FrameworkPack!.Version);
                }
                else
                {
                    Assert.Null(dependency.FrameworkPack);
                }
            }
            if (mode == "directory-reference")
                Assert.Equal("Directory.Build.props", Assert.Single(result.LayoutInputs.SymbolImports!).File);
            if (mode is "imported-reference" or "imported-reference-removed")
                Assert.Equal(["build/Outer.props", "build/Refs.props"], result.LayoutInputs.SymbolImports!.Select(import => import.File));
            if (mode == "path-functions")
                Assert.Equal(["build/nested/Start.props", "build/SharedRefs.props", "build/ReleaseRefs.props"],
                    result.LayoutInputs.SymbolImports!.Select(import => import.File));
            if (mode == "string-functions")
            {
                Assert.Equal("build/refs.props", Assert.Single(result.LayoutInputs.SymbolImports!).File);
                var dependency = Assert.Single(result.LayoutInputs.ProjectReferences!);
                Assert.Contains("LAYOUT_RELEASE", dependency.PreprocessorSymbols!);
                Assert.Contains("FRAMEWORK_NET10_0", dependency.PreprocessorSymbols!);
            }
            if (mode == "system-path-functions")
                Assert.Equal("build/Refs.props", Assert.Single(result.LayoutInputs.SymbolImports!).File);
            if (mode == "wildcard-import")
                Assert.Equal(["build/Start.props", "build/a.props", "build/B.props", "build/deep/base.props",
                    "build/deep/nested/refs.props"], result.LayoutInputs.SymbolImports!.Select(import => import.File));
            if (mode == "wildcard-reference")
            {
                Assert.Equal("build/WildcardRefs.props", Assert.Single(result.LayoutInputs.SymbolImports!).File);
                Assert.Equal("Layouts.csproj", Assert.Single(result.LayoutInputs.ProjectReferences!).Project);
            }
            if (mode == "wildcard-exclude-update")
            {
                Assert.Equal("build/ReferenceMetadata.props", Assert.Single(result.LayoutInputs.SymbolImports!).File);
                if (outcome == "passed")
                    Assert.Equal("Layouts.csproj", Assert.Single(result.LayoutInputs.ProjectReferences!).Project);
                else
                    Assert.Null(result.LayoutInputs.ProjectReferences);
            }
            if (mode.StartsWith("choose-", StringComparison.Ordinal) && outcome != "incomplete")
            {
                var dependency = Assert.Single(result.LayoutInputs.ProjectReferences!);
                Assert.Equal(outcome == "passed" ? "Layouts.cs" : "Alternatives/Wrong.cs", Assert.Single(dependency.Sources).File);
                Assert.Equal(outcome == "passed", dependency.PreprocessorSymbols!.Contains("CHOSEN"));
            }
            if (mode is "compile-include" or "compile-remove")
            {
                var dependency = Assert.Single(result.LayoutInputs.ProjectReferences!);
                Assert.Equal(outcome == "passed" ? "Layouts.cs" : "Alternatives/Wrong.cs",
                    Assert.Single(dependency.Sources).File);
            }
            if (mode == "symbols" && outcome == "passed")
            {
                Assert.Equal(["IMPORTER"], result.LayoutInputs.PreprocessorSymbols);
                var dependency = Assert.Single(result.LayoutInputs.ProjectReferences!);
                Assert.Contains("NET10_0", dependency.PreprocessorSymbols!);
                Assert.Contains("LAYOUT_RELEASE", dependency.PreprocessorSymbols!);
                Assert.DoesNotContain("IMPORTER", dependency.PreprocessorSymbols!);
            }
            if (mode == "symbols-imports" && outcome == "passed")
            {
                var dependency = Assert.Single(result.LayoutInputs.ProjectReferences!);
                Assert.Equal(["Directory.Build.props", "build/Common.props", "build/Release.props"],
                    dependency.SymbolImports!.Select(import => import.File));
                Assert.Contains("LAYOUT_RELEASE", dependency.PreprocessorSymbols!);
                Assert.Contains("PROJECT_LOCAL", dependency.PreprocessorSymbols!);
                Assert.DoesNotContain("DISCARDED", dependency.PreprocessorSymbols!);
            }
            if (mode == "framework-pack" && outcome == "incomplete")
            {
                Assert.Null(result.LayoutInputs.FrameworkPack);
                Assert.Contains("No installed stable Microsoft.NETCore.App.Ref reference pack", result.Problem);
            }
            if (targetFramework is not null && outcome == "passed")
            {
                Assert.NotNull(result.LayoutInputs.FrameworkPack);
                Assert.Equal("Microsoft.NETCore.App.Ref", result.LayoutInputs.FrameworkPack.Name);
                Assert.StartsWith("10.0.", result.LayoutInputs.FrameworkPack.Version);
                Assert.StartsWith("sha256:", result.LayoutInputs.FrameworkPack.Fingerprint);
                Assert.True(result.LayoutInputs.FrameworkPack.AssemblyCount > 1);
            }
            Assert.Equal(mode == "same" ? ["Layouts.cs", "Native.cs"] : ["Native.cs"],
                result.LayoutInputs.Sources.Select(input => input.File));
            if (mode is "referenced" or "transitive" ||
                ((configuration is not null || platform is not null || targetFramework is not null) && outcome == "passed"))
            {
                Assert.StartsWith("sha256:", result.LayoutInputs.ProjectFingerprint);
                Assert.Equal(mode is "transitive" or "conditional-transitive" or "global-remove-transitive"
                    ? ["Layouts.csproj", "Fields.csproj"] : ["Layouts.csproj"],
                    result.LayoutInputs.ProjectReferences!.Select(input => input.Project));
                Assert.All(result.LayoutInputs.ProjectReferences!, input => Assert.StartsWith("sha256:", input.ProjectFingerprint));
            }
        }
        if (mode == "referenced" && typed && outcome == "passed" && platform is "x86" or "x64" or "ARM64")
        {
            var layout = Assert.Single(result.Properties, item => item.Name == property);
            bool x86 = platform == "x86";
            string dimensions = create
                ? (x86 ? "bytes=12, align=4" : "bytes=24, align=8")
                : (x86 ? "bytes=20, align=4" : "bytes=32, align=8");
            string offsets = create
                ? (x86 ? "[0:u4, 4:pointer-sized, 8:i4]" : "[0:u4, 8:pointer-sized, 16:i4]")
                : (x86 ? "[0:pointer-sized, 4:pointer-sized, 8:explicit" : "[0:pointer-sized, 8:pointer-sized, 16:explicit");
            Assert.Contains(dimensions, layout.Expected);
            Assert.Contains(offsets, layout.Expected);
            if (!create)
                Assert.EndsWith(x86 ? "16:pointer-sized]" : "24:pointer-sized]", layout.Expected);
            if (from is null)
                Assert.Equal(layout.Expected, layout.Actual);
        }
        if (property is not null)
        {
            // If HAIRS cannot tell which code the project has, it compares nothing. And without the type, there is no layout.
            if (outcome == "incomplete" && result.Properties.Count == 0)
                Assert.NotNull(result.Problem);
            else
                Assert.Contains(result.Properties, item => (item.Name == property || outcome == "incomplete" && item.Name + ".layout" == property) && item.Result == outcome);
        }
        else
        {
            Assert.Equal(create ? 12 : 10, result.Properties.Count);
            Assert.All(result.Properties, item => Assert.Equal("passed", item.Result));
        }

        T WithProjectCulture<T>(Func<T> evaluate)
        {
            if (!mode.StartsWith("global-remove", StringComparison.Ordinal))
                return evaluate();

            CultureInfo previousCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
                return evaluate();
            }
            finally
            {
                CultureInfo.CurrentCulture = previousCulture;
            }
        }

        string Pin(string path) => DeterministicVerification.Fingerprint(project.ReadBytes(path));
    }

    [Theory]
    [InlineData("EnumWindows", "signature.parameter[0]", "passed")]
    [InlineData("EnumWindows", "signature.parameter[0]", "failed", "unmanaged[Stdcall]", "unmanaged[Cdecl]")]
    [InlineData("EnumWindows", "signature.parameter[0]", "failed", "<nint, nint, int>", "<nint, nint, byte>")]
    [InlineData("EnumWindows", "signature.parameter[0]", "passed", "delegate* unmanaged[Stdcall]<nint, nint, int> callback", "nint callback")]
    [InlineData("WriteFile", "signature.parameter[1]", "passed")]
    [InlineData("WriteFile", "signature.parameter[1].length", "failed", "SizeParamIndex = 2", "SizeParamIndex = 3")]
    [InlineData("WriteFile", "signature.parameter[1]", "passed", "UnmanagedType.U1", "UnmanagedType.I1")]
    [InlineData("WriteFile", "signature.parameter[1].direction", "incomplete", "InteropServices.In]", "InteropServices.Out]")]
    [InlineData("FindFirstChangeNotificationW", "ownership.release", "passed")]
    [InlineData("FindFirstChangeNotificationW", "ownership.release", "failed", "Native.FindCloseChangeNotification(handle)", "Native.CloseHandle(handle)")]
    [InlineData("FindFirstChangeNotificationW", "ownership.release", "incomplete", "extern ChangeNotificationHandle", "extern nint")]
    [InlineData("FindFirstChangeNotificationW", "ownership.release", "incomplete", ": base(true)", ": base(false)")]
    [InlineData("FindFirstChangeNotificationW", "ownership.release", "incomplete", "release-pin")]
    [InlineData("FindCloseChangeNotification", "signature.parameter[0]", "passed")]
    [InlineData("FindCloseChangeNotification", "signature.parameter[0]", "passed", "FindCloseChangeNotification(nint", "FindCloseChangeNotification(nuint")]
    [InlineData("FindCloseChangeNotification", "signature.parameter[0]", "failed", "FindCloseChangeNotification(nint", "FindCloseChangeNotification(uint")]
    [InlineData("EnumWindows", null, "incomplete", "missing-doc")]
    public void Representative_apis_match_pinned_signatures(string export, string? property, string outcome,
        string? from = null, string? to = null)
    {
        string? snapshots = Environment.GetEnvironmentVariable("HAIRS_CLOSEHANDLE_REFERENCE_ROOT");
        Assert.SkipWhen(string.IsNullOrEmpty(snapshots), "Set HAIRS_CLOSEHANDLE_REFERENCE_ROOT to the pinned WinMD and documentation directory.");
        using var catalog = JsonDocument.Parse(Fixture("reference.json"));
        var entry = catalog.RootElement.GetProperty("entries").EnumerateArray().Single(item =>
            item.GetProperty("win32").GetProperty("entryPoint").GetString() == export);
        var reference = entry.GetProperty("win32").Deserialize<Win32PInvoke.Reference>(new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        })!;
        using var component = new TemporaryComponent();
        component.Write("Probe.csproj", "<Project />");
        string native = Fixture("Native.cs");
        if (from is not null && to is not null)
        {
            Assert.Contains(from, native);
            native = native.Replace(from, to, StringComparison.Ordinal);
        }
        foreach (var snapshot in new[] { (reference.Metadata!.File!, reference.Metadata.Fingerprint!),
            (reference.Documentation!.File!, reference.Documentation.Fingerprint!) })
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(snapshots!, snapshot.Item1));
            Assert.Equal(snapshot.Item2, DeterministicVerification.Fingerprint(bytes));
            if (from != "missing-doc" || snapshot.Item1 == reference.Metadata.File)
                component.WriteBytes(snapshot.Item1, bytes);
        }
        if (from == "release-pin")
            reference = reference with { Documentation = reference.Documentation with { ReleaseMethod = "CloseHandle" } };

        var graph = new Win32PInvoke.LayoutProjectGraph(component.Root, new Dictionary<string, Win32PInvoke.LayoutProject>
        {
            ["Probe.csproj"] = new("Probe.csproj", [("Native.cs", native, true),
                ("Overlapped.cs", Fixture("Overlapped.cs"), true),
                ("SecurityAttributes.cs", Fixture("SecurityAttributes.cs"), true)])
        });
        var project = Assert.IsType<Win32PInvoke.LayoutProject>(graph.Resolve("Probe.csproj", new("Release", "x64", "net10.0")));
        var method = project.TreeFor("Native.cs")!.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(candidate => candidate.Identifier.ValueText == export);
        using var verifier = new Win32PInvoke(component.Root);
        Win32PInvoke.Evidence result = verifier.Check(method, reference, project, "missing");
        Assert.Equal(outcome, result.Result);
        if (property is not null)
            Assert.Equal(outcome, Assert.Single(result.Properties, item => item.Name == property).Result);
        else
            Assert.Contains(reference.Documentation.File!, result.Problem);

        static string Fixture(string file)
        {
            using var stream = typeof(Win32PInvokeTests).Assembly.GetManifestResourceStream("PinnedWinMd." + file)!;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }

    [Theory(Timeout = 600000)]
    [InlineData("[DllImport(\"kernel32.dll\")] static extern int CloseHandle(nint handle);", "HAIRS does not find the attribute DllImport, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("[I.DllImport(Library)] static extern int CloseHandle(nint handle);", "HAIRS does not find Library in the attribute DllImport, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("[I.LibraryImport(Library)] static partial int CloseHandle(nint handle);", "HAIRS does not find Library in the attribute LibraryImport, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("[I.LibraryImport(\"kernel32.dll\", EntryPoint = Name)] static partial int CloseHandle(nint handle);", "HAIRS does not find Name in the attribute LibraryImport, so it cannot tell what .NET does. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("[I.LibraryImport(\"kernel32.dll\")] static int CloseHandle(nint handle) => 0;", "With LibraryImport, only a static partial method without a body can be compared.")]
    [InlineData("[I.DllImport(\"kernel32.dll\")] extern int CloseHandle(nint handle);", "Only a static method with LibraryImport or DllImport can be compared.")]
    [InlineData("[System.Obsolete] static extern int CloseHandle(nint handle);", "Only a static method with LibraryImport or DllImport can be compared.")]
    [InlineData("static int CloseHandle(nint handle) => 0;", "Only a static method with LibraryImport or DllImport can be compared.")]
    public void An_import_that_cannot_be_read_says_why(string declaration, string reason)
    {
        using var component = new TemporaryComponent();
        string source = "partial class Native { " + declaration.Replace("I.", "global::System.Runtime.InteropServices.") + " }";
        var result = CheckTestMetadata(component, "Windows.Win32.Foundation.Apis", "CloseHandle",
            CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single());
        Assert.Equal(("incomplete", reason), (result.Result, result.Problem));
    }

    // A difference fails only if the bytes cannot be the same. What stands behind a name of other code is not known.
    [Theory(Timeout = 600000)]
    [InlineData(0, "nint", "passed")]
    [InlineData(0, "void*", "passed")]
    [InlineData(0, "nuint", "passed")]
    [InlineData(0, "int*", "incomplete")]
    [InlineData(0, "uint", "failed")]
    [InlineData(1, "[global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.LPWStr)] string", "incomplete")]
    [InlineData(1, "byte[]", "incomplete")]
    [InlineData(2, "[global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.LPWStr)] string", "passed")]
    [InlineData(2, "byte[]", "passed")]
    [InlineData(2, "[global::System.Runtime.InteropServices.In] byte[]", "passed")]
    [InlineData(2, "ExitCode*", "passed")]
    [InlineData(2, "uint*", "passed")]
    [InlineData(2, "delegate* unmanaged[Stdcall]<nint, int>", "passed")]
    [InlineData(2, "int", "failed")]
    [InlineData(3, "byte[]", "passed")]
    [InlineData(3, "byte[]?", "passed")]
    [InlineData(3, "[global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.LPStr)] string", "passed")]
    [InlineData(3, "string", "passed")]
    [InlineData(3, "[global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.LPWStr)] string", "incomplete")]
    [InlineData(3, "sbyte*", "passed")]
    [InlineData(3, "ushort*", "incomplete")]
    [InlineData(3, "uint", "failed")]
    [InlineData(3, "delegate* unmanaged[Stdcall]<nint, int>", "failed")]
    [InlineData(4, "global::System.UInt32*", "passed")]
    [InlineData(4, "int*", "passed")]
    [InlineData(4, "nuint", "passed")]
    [InlineData(4, "void*", "passed")]
    [InlineData(4, "ExitCode*", "passed")]
    [InlineData(4, "i8*", "incomplete")]
    // A name in the code can look like one of the codes in the report.
    [InlineData(4, "u4*", "incomplete")]
    [InlineData(4, "ulong*", "failed")]
    [InlineData(4, "byte[]", "incomplete")]
    [InlineData(4, "byte*", "incomplete")]
    [InlineData(5, "nint", "passed")]
    [InlineData(5, "Size", "passed")]
    [InlineData(5, "double", "failed")]
    [InlineData(6, "nint*", "passed")]
    [InlineData(6, "uint*", "failed")]
    [InlineData(6, "uint*", "incomplete", "x86")]
    [InlineData(6, "uint*", "failed", "x64")]
    [InlineData(6, "ulong*", "incomplete", "x64")]
    [InlineData(6, "ulong*", "incomplete")]
    [InlineData(6, "ulong*", "failed", "x86")]
    public void A_parameter_fails_only_if_its_storage_differs(int index, string type, string expected, string? platform = null)
    {
        string[] types = ["nint", "nint", "void*", "byte*", "uint*", "nuint", "nuint*"];
        types[index] = type;
        using var component = new TemporaryComponent();
        string source = "using i8 = System.SByte; using Size = System.UIntPtr; enum ExitCode : uint { } struct u4 { long Value; } static unsafe class Native { " +
            "[global::System.Runtime.InteropServices.DllImport(\"kernel32.dll\", SetLastError = true)] static extern int Slots(" +
            string.Join(", ", types.Select((text, position) => $"{text} p{position}")) + "); }";
        var project = new Win32PInvoke.LayoutProject("Probe.csproj", [("Native.cs", source, true)]) { ResolveReferences = () => new(null, [], true, new("Release", platform, "net10.0")) };
        var result = CheckTestMetadata(component, "Windows.Win32.Foundation.Apis", "Slots",
            project.TreeFor("Native.cs")!.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(), project);

        string name = $"signature.parameter[{index}]";
        Assert.All(result.Properties.Where(item => item.Name != name), item => Assert.Equal("passed", item.Result));
        Win32PInvoke.Property property = Assert.Single(result.Properties, item => item.Name == name);
        Assert.Equal((expected, expected), (property.Result, result.Result));
        // A contradiction needs a reason only if the names do not show it.
        if (expected == "failed")
            Assert.StartsWith("Windows has ", property.Reason ?? "Windows has ", StringComparison.Ordinal);
        else
            Assert.Equal(expected == "incomplete", property.Reason is not null);
    }

    // What counts is what the function gets, not how the attribute is written.
    [Theory(Timeout = 600000)]
    [InlineData("", "passed")]
    [InlineData("[I.In, I.MarshalAs(LPArray, ArraySubType = U1, SizeParamIndex = 1)]", "passed")]
    [InlineData("[I.MarshalAs(LPArray, ArraySubType = U1, SizeParamIndex = 1)]", "passed")]
    [InlineData("[I.MarshalAs(LPArray, ArraySubType = I1, SizeParamIndex = 1)]", "passed")]
    // Copying it back as well does no harm.
    [InlineData("[I.In, I.Out, I.MarshalAs(LPArray, ArraySubType = U1, SizeParamIndex = 1)]", "passed")]
    [InlineData("[I.Out, I.MarshalAs(LPArray, ArraySubType = U1, SizeParamIndex = 1)]", "incomplete", ".direction", "Windows reads here. With [Out] alone, .NET may not hand over what is there.")]
    [InlineData("[I.MarshalAs(LPArray, ArraySubType = U1, SizeParamIndex = 0)]", "failed", ".length", "Windows counts in parameter[1], but the code names parameter[0].")]
    // The runtime looks at ArraySubType only for a type that can become several ones.
    [InlineData("[I.MarshalAs(LPArray, ArraySubType = U2, SizeParamIndex = 1)]", "passed")]
    public void An_input_array_is_compared_by_what_it_passes(string attributes, string expected, string? property = null, string? reason = null)
    {
        using var component = new TemporaryComponent();
        string list = attributes.Replace("LPArray", "I.UnmanagedType.LPArray").Replace(" = U", " = I.UnmanagedType.U").Replace(" = I1", " = I.UnmanagedType.I1")
            .Replace("I.", "global::System.Runtime.InteropServices.");
        var result = CheckTestMetadata(component, "Windows.Win32.Foundation.Apis", "Save",
            Assert.IsType<MethodDeclarationSyntax>(SyntaxFactory.ParseMemberDeclaration(
                "[global::System.Runtime.InteropServices.DllImport(\"kernel32.dll\", SetLastError = true)] " +
                $"static extern int Save({list} byte[] data, uint size);")));
        Assert.Equal(expected, result.Result);
        if (property is null)
            Assert.All(result.Properties, item => Assert.Equal("passed", item.Result));
        else
            Assert.Equal((expected, reason), Assert.Single(result.Properties, item => item.Name == "signature.parameter[0]" + property) is var found ? (found.Result, found.Reason) : default);
    }

    // Both attributes count for a whole project, and the SDK writes the second one if the project file asks for it.
    [Theory(Timeout = 600000)]
    [InlineData("", "", "passed")]
    // With MarshalAs, it is a BOOL for every kind of text. Without runtime marshalling, it has a single byte, whatever MarshalAs says.
    [InlineData("[module: System.Runtime.InteropServices.DefaultCharSet(System.Runtime.InteropServices.CharSet.Unicode)]", "", "passed")]
    [InlineData("[assembly: System.Runtime.CompilerServices.DisableRuntimeMarshalling]", "", "failed")]
    [InlineData("", "<DisableRuntimeMarshalling>true</DisableRuntimeMarshalling>", "failed")]
    [InlineData("", "<DisableRuntimeMarshalling>false</DisableRuntimeMarshalling>", "passed")]
    public void A_project_can_change_how_text_and_bool_are_passed(string attribute, string property, string expected)
    {
        const string interop = "global::System.Runtime.InteropServices.";
        using var component = new TemporaryComponent();
        component.Write("Probe.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework>{property}</PropertyGroup></Project>");
        string native = $"static class Native {{ [{interop}DllImport(\"kernel32.dll\", SetLastError = true)] " +
            $"[return: {interop}MarshalAs({interop}UnmanagedType.Bool)] static extern bool CloseHandle(nint handle); }}";
        var graph = new Win32PInvoke.LayoutProjectGraph(component.Root, new Dictionary<string, Win32PInvoke.LayoutProject>
        {
            ["Probe.csproj"] = new("Probe.csproj", [("Native.cs", native, true), ("Assembly.cs", attribute, true)]),
        });
        Win32PInvoke.LayoutProject project = graph.Resolve("Probe.csproj", new("Release", "x64", "net10.0"))!;
        var result = CheckTestMetadata(component, "Windows.Win32.Foundation.Apis", "CloseHandle",
            project.TreeFor("Native.cs")!.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(), project);

        Assert.Equal(expected, result.Result);
        // The runtime does not keep an error either then, but throws an exception.
        Assert.Equal((expected, expected, "passed"), (Result("signature.return"), Result("setLastError"), Result("signature.parameter[0]")));
        string Result(string name) => Assert.Single(result.Properties, item => item.Name == name).Result;
    }

    [Fact(Timeout = 600000)]
    public void A_raw_handle_does_not_say_who_releases_it()
    {
        using var component = new TemporaryComponent();
        Win32PInvoke.LayoutProject project = FileProject("nint", "nint", "");
        var result = CheckTestMetadata(component, "Windows.Win32.Storage.FileSystem.Apis", "CreateFileW",
            project.TreeFor("Native.cs")!.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().First(), project, "CloseHandle");
        Assert.Equal(new Win32PInvoke.Property("ownership.release", "incomplete", "CloseHandle", "nint", "A raw handle does not say who releases it."),
            Assert.Single(result.Properties, item => item.Name == "ownership.release"));
        Assert.Equal("incomplete", result.Result);
    }

    // .NET can make a bool of four bytes, of two or of one. A float comes in another register.
    [Theory(Timeout = 600000)]
    [InlineData("int", "", "passed")]
    [InlineData("uint", "", "passed")]
    [InlineData("bool", "Bool", "passed")]
    [InlineData("bool", "", "passed")]
    [InlineData("bool", "U1", "failed")]
    [InlineData("bool", "VariantBool", "failed")]
    [InlineData("byte", "", "failed")]
    [InlineData("float", "", "failed")]
    public void A_BOOL_takes_four_bytes(string type, string marshalling, string expected)
    {
        const string interop = "global::System.Runtime.InteropServices.";
        using var component = new TemporaryComponent();
        var result = CheckTestMetadata(component, "Windows.Win32.Foundation.Apis", "CloseHandle",
            Assert.IsType<MethodDeclarationSyntax>(SyntaxFactory.ParseMemberDeclaration($"[{interop}DllImport(\"kernel32.dll\", SetLastError = true)] " +
                (marshalling.Length == 0 ? "" : $"[return: {interop}MarshalAs({interop}UnmanagedType.{marshalling})] ") +
                $"static extern {type} CloseHandle(nint handle);")));
        Assert.Equal(expected, Assert.Single(result.Properties, item => item.Name == "signature.return").Result);
        Assert.Equal(expected, result.Result);
    }

    // Without exact spelling, .NET finds the function with an A as well. With it, some libraries have the name without the A too.
    [Theory(Timeout = 600000)]
    [InlineData("ProbeA", "", "passed", "passed")]
    [InlineData("Probe", "", "passed", "passed")]
    [InlineData("Probe", ", ExactSpelling = true", "incomplete", "incomplete")]
    [InlineData("ProbeW", "", "failed", "failed")]
    [InlineData("Renamed", ", EntryPoint = \"Probe\"", "passed", "passed")]
    [InlineData("ProbeA", ", EntryPoint = \"#12\"", "incomplete", "incomplete")]
    public void An_entry_point_may_leave_out_the_letter_that_the_runtime_adds(string method, string options, string outcome, string entryPoint)
    {
        using var component = new TemporaryComponent();
        string source = "static class Native { [global::System.Runtime.InteropServices.DllImport(\"kernel32\", SetLastError = true" + options +
            ")] static extern int " + method + "(nint handle); }";
        var result = CheckTestMetadata(component, "Windows.Win32.Foundation.Apis", "ProbeA",
            CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single());
        Assert.Equal((outcome, entryPoint), (result.Result, Assert.Single(result.Properties, item => item.Name == "entryPoint").Result));
    }

    // The SDK adds these usings to every file.
    [Theory(Timeout = 600000)]
    [InlineData(true, "passed")]
    [InlineData(false, "incomplete")]
    public void A_struct_can_rely_on_the_usings_of_the_SDK(bool hasUsings, string result)
    {
        using var component = new TemporaryComponent();
        Win32PInvoke.LayoutProject project = FileProject("SecurityAttributes*", "nint", "", "public int Inherit;", "public Int32 Inherit;");
        project.ResolveReferences = () => new(null, [], true) { Usings = hasUsings ? [new("System"), new("System.Collections.Generic"), new("System.Linq")] : [] };
        var evidence = CheckTestMetadata(component, "Windows.Win32.Storage.FileSystem.Apis", "CreateFileW",
            project.TreeFor("Native.cs")!.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().First(), project);
        Assert.Equal((result, result), (evidence.Result, Assert.Single(evidence.Properties, item => item.Name == "signature.parameter[3].layout").Result));
    }

    // Source generators do not run, and packages are not there, so most projects do not compile as they are.
    [Theory(Timeout = 600000)]
    [InlineData("SecurityAttributes*", "nint", null)]
    [InlineData("nint", "FileHandle", "CloseHandle")]
    public void An_error_elsewhere_in_the_project_makes_no_difference(string security, string handle, string? release)
    {
        using var component = new TemporaryComponent();
        Win32PInvoke.LayoutProject project = FileProject(security, handle, "public partial class Other { public List<int> Items; public Absent Field; public partial int Generated(); }");
        var result = CheckTestMetadata(component, "Windows.Win32.Storage.FileSystem.Apis", "CreateFileW",
            project.TreeFor("Native.cs")!.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().First(), project, release);
        Assert.Equal(("passed", null), (result.Result, result.Problem));
        Assert.NotNull(result.LayoutInputs);
    }

    [Theory(Timeout = 600000)]
    [InlineData("base(true)", "base(true)", "passed", null)]
    [InlineData("base(true)", "base(false)", "incomplete", "The class FileHandle cannot be compared.")]
    [InlineData("SafeHandleMinusOneIsInvalid", "SafeHandleZeroOrMinusOneIsInvalid", "incomplete", "The class FileHandle cannot be compared.")]
    public void A_handle_class_that_cannot_be_read_says_what_is_supported(string from, string to, string outcome, string? reason)
    {
        using var component = new TemporaryComponent();
        Win32PInvoke.LayoutProject project = FileProject("nint", "FileHandle", "", from, to);
        var result = CheckTestMetadata(component, "Windows.Win32.Storage.FileSystem.Apis", "CreateFileW",
            project.TreeFor("Native.cs")!.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().First(), project, "CloseHandle");
        Assert.Equal(outcome, result.Result);
        Assert.NotNull(result.LayoutInputs);
        string? found = Assert.Single(result.Properties, item => item.Name == "ownership.release").Reason;
        if (reason is null)
            Assert.Null(found);
        else
            Assert.StartsWith(reason, found);
    }

    // Nobody has selected a configuration, so the real build may have another struct or another handle class.
    [Theory(Timeout = 600000)]
    [InlineData("SecurityAttributes*", "public int Inherit;", "\n#if DEBUG\npublic short Flags;\n#endif\npublic int Inherit;", "", true)]
    [InlineData("SecurityAttributes*", "public unsafe struct", "\n#if DEBUG\n[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Pack = 1)]\n#endif\npublic unsafe struct", "", true)]
    [InlineData("SecurityAttributes*", "int Inherit;", "Flag Inherit;", "\n#if DEBUG\npublic struct Flag { public byte Value; }\n#else\npublic struct Flag { public int Value; }\n#endif\n", true)]
    [InlineData("SecurityAttributes*", "int Inherit;", "Flag Inherit;", "\n#if DEBUG\nglobal using Flag = byte;\n#else\nglobal using Flag = int;\n#endif\n", true)]
    [InlineData("SecurityAttributes*", "public unsafe struct", "[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Pack = Other.Packing)] public unsafe struct",
        "public class Other {\n#if DEBUG\npublic const int Packing = 1;\n#else\npublic const int Packing = 8;\n#endif\n}", true)]
    [InlineData("SecurityAttributes*", "", "", "public class Other {\n#if DEBUG\nconst bool Tracing = true; static int count; void Log() { }\n#endif\n}\n#if DEBUG\nclass Debugging { }\n#endif\n", false)]
    [InlineData("SecurityAttributes*", "public int Inherit;", "public int Inherit;\n#if DEBUG\npublic override string ToString() => \"\";\n#endif\n", "", false)]
    [InlineData("FileHandle", "base(true)", "\n#if !DEBUG\nbase(true)\n#endif\n", "", true)]
    [InlineData("FileHandle", "Native.CloseHandle(handle)", "Closing.CloseHandle(handle)", "public static class Closing {\n#if DEBUG\n[global::System.Runtime.InteropServices.DllImport(\"other.dll\")]\n#else\n" +
        "[global::System.Runtime.InteropServices.DllImport(\"kernel32.dll\")]\n#endif\n[return: global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.Bool)] internal static extern bool CloseHandle(nint handle); }", true)]
    [InlineData("FileHandle", "=> Native.CloseHandle(handle)", "{\n#if DEBUG\nSystem.Console.WriteLine();\n#endif\nreturn Native.CloseHandle(handle); }", "", true)]
    [InlineData("FileHandle", "", "", "\n#if DEBUG\npublic struct Flag { public byte Value; }\n#endif\n", false)]
    public void Types_that_differ_between_the_possible_builds_are_not_compared(string type, string from, string to, string other, bool affected)
    {
        using var component = new TemporaryComponent();
        bool handle = type == "FileHandle";
        Win32PInvoke.LayoutProject project = FileProject(handle ? "nint" : type, handle ? type : "nint", other, from, to);
        project.ResolveReferences = () => new(null, [], true, Symbols: []) { OtherBuilds = [new(["DEBUG"], "Select a configuration.")] };
        var result = CheckTestMetadata(component, "Windows.Win32.Storage.FileSystem.Apis", "CreateFileW",
            project.TreeFor("Native.cs")!.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().First(), project, handle ? "CloseHandle" : null);
        Assert.Equal(affected ? "incomplete" : "passed", result.Result);
        Assert.Equal(affected, result.Properties.Select(item => item.Reason).Append(result.Problem).Contains("Select a configuration."));
    }

    // The struct can also come from a project that this one uses, and that project can have several frameworks.
    [Theory(Timeout = 600000)]
    [InlineData("<TargetFrameworks>net8.0;netstandard2.0</TargetFrameworks>", "NET8_0_OR_GREATER",
        "The code depends on the target framework, and Types.csproj does not say which one is used. Select one with --target-framework.")]
    [InlineData("<TargetFrameworks>net8.0;netstandard2.0</TargetFrameworks>", "NETFRAMEWORK", null)]
    [InlineData("<TargetFramework>net8.0</TargetFramework>", "DEBUG", "The code depends on the configuration. Select one with --configuration.")]
    public void A_struct_of_another_project_is_read_as_that_project_builds_it(string properties, string symbol, string? reason)
    {
        using var component = new TemporaryComponent();
        component.Write("Probe.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>" +
            "<ItemGroup><ProjectReference Include=\"Types.csproj\" /></ItemGroup></Project>");
        component.Write("Types.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>{properties}</PropertyGroup></Project>");
        Win32PInvoke.LayoutProject whole = FileProject("SecurityAttributes*", "nint", "", "int Inherit;", $"\n#if !{symbol}\nint Inherit;\n#else\nbyte Inherit;\n#endif\n");
        string Source(string file) => whole.TreeFor(file)!.GetText().ToString();
        var projects = new Dictionary<string, Win32PInvoke.LayoutProject>
        {
            ["Probe.csproj"] = new("Probe.csproj", [("Native.cs", Source("Native.cs"), true)]),
            ["Types.csproj"] = new("Types.csproj", [("Types.cs", Source("Types.cs").Replace("Native.CloseHandle(handle)", "true"), true)]),
        };
        Win32PInvoke.LayoutProject project = new Win32PInvoke.LayoutProjectGraph(component.Root, projects).Resolve("Probe.csproj", default)!;
        var result = CheckTestMetadata(component, "Windows.Win32.Storage.FileSystem.Apis", "CreateFileW",
            project.TreeFor("Native.cs")!.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().First(), project);
        Assert.Equal((reason is null ? "passed" : "incomplete", reason), (result.Result, result.Problem));
    }

    [Theory(Timeout = 600000)]
    [InlineData("SecurityAttributes*", "public int Inherit", "public Missing Inherit", "incomplete", "HAIRS cannot tell the layout of SecurityAttributes because of its field SecurityAttributes.Inherit. HAIRS does not find the type Missing. It reads the source files of the project, but no packages and no generated code.")]
    [InlineData("SecurityAttributes*", "uint Size;", "uint SizeLow; public float SizeHigh;", "failed", "The struct has 16 bytes in the code, and 12 in Windows. This is so for pointers of four bytes. If the code is not for them, select a platform with --platform.")]
    [InlineData("System.Guid*", "", "", "failed", "The struct has 16 bytes in the code, and 12 in Windows.")]
    public void A_layout_that_cannot_be_compared_says_why(string security, string from, string to, string outcome, string reason)
    {
        using var component = new TemporaryComponent();
        Win32PInvoke.LayoutProject project = FileProject(security, "nint", "", from, to);
        var result = CheckTestMetadata(component, "Windows.Win32.Storage.FileSystem.Apis", "CreateFileW",
            project.TreeFor("Native.cs")!.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().First(), project);
        Win32PInvoke.Property layout = Assert.Single(result.Properties, item => item.Name == "signature.parameter[3].layout");
        Assert.Equal((outcome, outcome, reason), (result.Result, layout.Result, layout.Reason));
    }

    [Fact(Timeout = 600000)]
    public void File_times_used_in_a_project_are_recorded()
    {
        using var component = new TemporaryComponent();
        component.Write("Layouts.csproj", "<Project />");
        component.Write("Probe.csproj", """
            <Project><ItemGroup><ProjectReference Include="Layouts.csproj">
              <ReferenceOutputAssembly Condition="'%(ModifiedTime)' == '2000-01-01 00:00:00.0000000'">false</ReferenceOutputAssembly>
            </ProjectReference></ItemGroup></Project>
            """);
        File.SetLastWriteTime(component.PathOf("Layouts.csproj"), new DateTime(2020, 2, 3, 4, 5, 6));
        var graph = new Win32PInvoke.LayoutProjectGraph(component.Root, new Dictionary<string, Win32PInvoke.LayoutProject>
        {
            ["Probe.csproj"] = new("Probe.csproj", []),
            ["Layouts.csproj"] = new("Layouts.csproj", []),
        });
        Win32PInvoke.LayoutProject project = graph.Resolve("Probe.csproj", default)!;

        Assert.Equal("Layouts.csproj", Assert.Single(project.References.Projects).Path);
        Assert.Equal(new Win32PInvoke.LayoutFileTime("Layouts.csproj", "ModifiedTime", "2020-02-03 04:05:06.0000000"),
            Assert.Single(project.Inputs.FileTimes!));
        Assert.Null(graph.Resolve("Layouts.csproj", default)!.Inputs.FileTimes);
    }

    /// <summary>A project whose import returns a handle and takes a structure.</summary>
    private static Win32PInvoke.LayoutProject FileProject(string security, string handle, string other, string from = "", string to = "")
    {
        const string interop = "global::System.Runtime.InteropServices.";
        string native = $$"""
            public static class Native
            {
                [{{interop}}DllImport("kernel32.dll", SetLastError = true)]
                internal static extern unsafe {{handle}} CreateFileW(
                    [{{interop}}MarshalAs({{interop}}UnmanagedType.LPWStr)] string name,
                    uint access, uint share, {{security}} security, uint disposition, uint flags, nint template);

                [{{interop}}DllImport("kernel32.dll", SetLastError = true)]
                [return: {{interop}}MarshalAs({{interop}}UnmanagedType.Bool)]
                internal static extern bool CloseHandle(nint handle);
            }
            """;
        string types = """
            public unsafe struct SecurityAttributes { public uint Size; public void* Descriptor; public int Inherit; }
            public sealed class FileHandle : Microsoft.Win32.SafeHandles.SafeHandleMinusOneIsInvalid
            {
                public FileHandle() : base(true) { }
                protected override bool ReleaseHandle() => Native.CloseHandle(handle);
            }
            """;
        return new("Probe.csproj", [("Native.cs", native, true),
            ("Types.cs", from.Length == 0 ? types : types.Replace(from, to), true), ("Other.cs", other, true)]);
    }

    private static Win32PInvoke.Evidence CheckTestMetadata(TemporaryComponent component, string type, string export,
        MethodDeclarationSyntax method, Win32PInvoke.LayoutProject? project = null, string? release = null)
    {
        component.WriteBytes("Windows.Win32.winmd", Metadata.Value);
        component.Write("docs.md", "Test snapshot: last error is available on failure.");
        var reference = new Win32PInvoke.Reference(new("Windows.Win32.winmd", "test", Pin("Windows.Win32.winmd")), type, export,
            new("docs.md", "test", Pin("docs.md"), "docs.md#-returns", true, release));
        // Without a project, the file of the method is the only one in it.
        project ??= new("Probe.csproj", [("Native.cs", method.Parent is null ? $"static unsafe partial class Native {{ {method} }}" : method.SyntaxTree.ToString(), true)]);
        if (project.TreeFor(method.SyntaxTree.FilePath) != method.SyntaxTree)
            method = project.TreeFor("Native.cs")!.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(other => other.Identifier.ValueText == method.Identifier.ValueText);
        using var verifier = new Win32PInvoke(component.Root);
        return verifier.Check(method, reference, project, "missing");

        string Pin(string path) => DeterministicVerification.Fingerprint(component.ReadBytes(path));
    }

    [Theory]
    [InlineData("en-US", "tr-TR")]
    [InlineData("tr-TR", "en-US")]
    public void Named_culture_layout_is_independent_of_active_culture(string activeCulture, string reportingCulture)
    {
        using var component = new TemporaryComponent();
        component.Write("Probe.csproj", """
            <Project>
              <ItemGroup>
                <Candidate Include="X&#x131;YiZIQ" />
                <ProjectReference Include="Layout.csproj"
                  Condition="'@(Candidate->SplitLiteral('I','Culture=tr-TR'))' == 'X&#x131;YiZ;Q'
                    And '@(Candidate->SplitLiteral('I',System.StringComparison.CurrentCultureIgnoreCase,'Culture=tr-TR'))' == 'X;YiZ;Q'" />
              </ItemGroup>
            </Project>
            """);
        component.Write("Layout.csproj", "<Project />");

        var graph = new Win32PInvoke.LayoutProjectGraph(component.Root, new Dictionary<string, Win32PInvoke.LayoutProject>
        {
            ["Probe.csproj"] = new("Probe.csproj", []),
            ["Layout.csproj"] = new("Layout.csproj", [])
        });
        var project = Assert.IsType<Win32PInvoke.LayoutProject>(graph.Resolve("Probe.csproj", new("Release", "x64", "net10.0")));

        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(activeCulture);
            Assert.True(project.References.Supported, project.References.Problem);
            Assert.Equal("Layout.csproj", Assert.Single(project.References.Projects).Path);

            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(reportingCulture);
            Assert.Equal(activeCulture, project.Inputs.Culture);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory(Timeout = 600000)]
    [InlineData("passed", null, null, null)]
    [InlineData("failed", "signature.parameter[0]", "nint handle", "uint handle")]
    [InlineData("failed", "signature.return", "extern bool", "extern short")]
    [InlineData("failed", "signature.parameterCount", "nint handle", "")]
    [InlineData("failed", "callingConvention", "ExactSpelling = true", "CallingConvention = global::System.Runtime.InteropServices.CallingConvention.Cdecl")]
    [InlineData("failed", "signature.return", "UnmanagedType.Bool", "UnmanagedType.U1")]
    [InlineData("failed", "setLastError", "SetLastError = true", "SetLastError = false")]
    [InlineData("failed", "entryPoint", "EntryPoint = \"CloseHandle\"", "EntryPoint = \"CloseOther\"")]
    [InlineData("incomplete", "library", "KERNEL32.dll", "other.dll")]
    [InlineData("incomplete", "signature.parameter[0]", "nint handle", "ref nint handle")]
    // The documentation in the entry says something else than the metadata.
    [InlineData("incomplete", "setLastError", null, null)]
    [InlineData("incomplete", "documentation pin", null, null)]
    [InlineData("incomplete", "metadata pin", null, null)]
    [InlineData("incomplete", "malformed metadata", null, null)]
    public void Win32_checks_report_properties_and_require_pinned_inputs(
        string outcome, string? property, string? from, string? to)
    {
        using var project = new TemporaryComponent();
        project.Project("Probe.csproj");
        string source = from is null ? Source : Source.Replace(from, to!);
        project.Write("Native.cs", source);
        project.Write("hairs.config.json", """
            {
              "schema": 1,
              "projects": ["Probe.csproj"],
              "verificationPolicy": "verification.json",
              "spdx": {"copyright": ["2026 HAIRS contributors"], "license": "Apache-2.0"}
            }
            """);
        Assert.Equal(0, project.Run("generate", "--root", project.Root).Exit);

        const string metadataFile = "Windows.Win32.winmd";
        const string docsFile = "CloseHandle.md";
        string? publishedRoot = Environment.GetEnvironmentVariable("HAIRS_CLOSEHANDLE_REFERENCE_ROOT");
        bool published = !string.IsNullOrEmpty(publishedRoot);
        if (published)
        {
            byte[] metadata = File.ReadAllBytes(Path.Combine(publishedRoot!, metadataFile));
            byte[] documentation = File.ReadAllBytes(Path.Combine(publishedRoot!, docsFile));
            Assert.Equal(MetadataPin, DeterministicVerification.Fingerprint(metadata));
            Assert.Equal(DocumentationPin, DeterministicVerification.Fingerprint(documentation));
            project.WriteBytes(metadataFile, metadata);
            project.WriteBytes(docsFile, documentation);
        }
        else
        {
            project.WriteBytes(metadataFile, Metadata.Value);
            project.Write(docsFile, "Test snapshot: last error is available on failure.");
        }

        if (property == "malformed metadata")
            project.WriteBytes(metadataFile, [0x00]);

        project.Write("reference.json", JsonSerializer.Serialize(new
        {
            schema = 1,
            reference = "SDK test catalog",
            version = "1",
            tier = 2,
            entries = new[]
            {
                new
                {
                    file = "Native.cs",
                    assembly = "Probe",
                    subject = AssurancePlanning.Scanner.ScanFile(source, "Native.cs").Units
                        .Single(unit => unit.Unit.Name.StartsWith("Probe.Native.Close(", StringComparison.Ordinal)).Unit.Name,
                    scope = "win32-pinvoke",
                    locator = "SDK test catalog: CloseHandle",
                    win32 = new
                    {
                        metadata = new { file = metadataFile, version = published ? PublishedVersion : "test", fingerprint = Pin(metadataFile) },
                        metadataType = "Windows.Win32.Foundation.Apis",
                        entryPoint = "CloseHandle",
                        documentation = new
                        {
                            file = docsFile,
                            version = published ? DocumentationCommit : "test",
                            fingerprint = Pin(docsFile),
                            locator = "CloseHandle.md#return-value",
                            setLastError = (outcome, property) != ("incomplete", "setLastError"),
                        },
                    },
                },
            },
        }));
        var policy = new JsonObject
        {
            ["schema"] = 1,
            ["reviewer"] = "Test Reviewer",
            ["rulesetVersion"] = DeterministicVerification.RulesetVersion,
            ["referenceFile"] = "reference.json",
            ["referenceFingerprint"] = Pin("reference.json"),
        };
        project.Write("verification.json", policy.ToJsonString());
        policy["verifierFingerprint"] = Check()["deterministicVerification"]!["verifierFingerprint"]!.GetValue<string>();
        project.Write("verification.json", policy.ToJsonString());
        if (property == "documentation pin")
            project.Write(docsFile, "Changed documentation.");
        if (property == "metadata pin")
            project.Write(metadataFile, "Changed metadata.");

        JsonNode check = Check();
        Assert.Equal(2, check["rules"]!["J11"]!.GetValue<int>());
        bool changed = property is "documentation pin" or "metadata pin";
        Assert.Equal(outcome == "failed" || changed ? 1 : null, check["rules"]!["J12"]?.GetValue<int>());
        if (changed)
        {
            JsonNode violation = Assert.Single(check["violations"]!.AsArray(), item => item!["rule"]!.GetValue<string>() == "J12")!;
            Assert.Equal("reference.json", violation["file"]!.GetValue<string>());
            Assert.Contains(property == "metadata pin" ? metadataFile : docsFile, violation["message"]!.GetValue<string>());
        }
        JsonNode evidence = Assert.Single(check["deterministicVerification"]!["results"]!.AsArray())!;
        Assert.True(evidence["humanReviewRequired"]!.GetValue<bool>());
        Assert.Equal(outcome, evidence["result"]!.GetValue<string>());
        JsonNode detail = evidence["win32"]!;
        if (property is "documentation pin" or "metadata pin")
            Assert.Contains("differs from its pin", detail["problem"]!.GetValue<string>());
        else if (property == "malformed metadata")
            Assert.NotNull(detail["problem"]);
        else if (property is not null)
            Assert.Contains(detail["properties"]!.AsArray(),
                item => item!["name"]!.GetValue<string>() == property && item["result"]!.GetValue<string>() == outcome);
        else
        {
            Assert.Equal(6, detail["properties"]!.AsArray().Count);
            Assert.All(detail["properties"]!.AsArray(), item => Assert.Equal("passed", item!["result"]!.GetValue<string>()));
        }

        string Pin(string path) => DeterministicVerification.Fingerprint(project.ReadBytes(path));

        JsonNode Check()
        {
            var result = project.Run("check", "--root", project.Root, "--release", "--json", "-");
            Assert.Equal(1, result.Exit);
            return JsonNode.Parse(result.Output)!;
        }
    }
}
