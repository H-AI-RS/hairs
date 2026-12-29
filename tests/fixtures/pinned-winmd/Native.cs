// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0
//
// HAIRS Code Assurance
// --------------------
// Relevant units:   11
// Annotated:        11/11
// Exempt:           0
// Human-reviewed:   0/11
// IP risk:          None
// Security risk:    Low
// Criteria:         0/0
// Resource impact:  0/10 max
// Unverified:       11
//
// GENERATED - DO NOT EDIT MANUALLY

namespace Probe;

// Hairs-AI:           Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=6A8D6B
// Hairs-Human:        PENDING
public static class Native
{
    // Hairs-AI:           Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=955536
    // Hairs-Human:        PENDING
    [global::System.Runtime.InteropServices.DllImport("Kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.Bool)]
    internal static extern bool CloseHandle(nint handle);

    // Hairs-AI:           Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=6F8FC2
    // Hairs-Human:        PENDING
    [global::System.Runtime.InteropServices.DllImport("Kernel32.dll", ExactSpelling = true, SetLastError = true)]
    internal static extern unsafe nint CreateFileW(
        [global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.LPWStr)] string name,
        uint access, uint share, SecurityAttributes* security, uint disposition, uint flags, nint template);

    // Hairs-AI:           Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=0CBAF2
    // Hairs-Human:        PENDING
    [global::System.Runtime.InteropServices.DllImport("Kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.Bool)]
    internal static extern unsafe bool ReadFile(nint file, byte* buffer, uint count, uint* read, Overlapped* overlapped);

    // Hairs-AI:           Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=DCFD24
    // Hairs-Human:        PENDING
    [global::System.Runtime.InteropServices.DllImport("User32.dll", ExactSpelling = true, SetLastError = true)]
    [return: global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.Bool)]
    internal static extern unsafe bool EnumWindows(delegate* unmanaged[Stdcall]<nint, nint, int> callback, nint parameter);

    // Hairs-AI:           Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=452963
    // Hairs-Human:        PENDING
    [global::System.Runtime.InteropServices.DllImport("Kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.Bool)]
    internal static extern unsafe bool WriteFile(nint file,
        [global::System.Runtime.InteropServices.In]
        [global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.LPArray,
            ArraySubType = global::System.Runtime.InteropServices.UnmanagedType.U1, SizeParamIndex = 2)] byte[] buffer,
        uint count, uint* written, Overlapped* overlapped);

    // Hairs-AI:           Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=768FD7
    // Hairs-Human:        PENDING
    [global::System.Runtime.InteropServices.DllImport("Kernel32.dll", ExactSpelling = true, SetLastError = true)]
    internal static extern ChangeNotificationHandle FindFirstChangeNotificationW(
        [global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.LPWStr)] string path,
        [global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.Bool)] bool watchSubtree,
        uint notifyFilter);

    // Hairs-AI:           Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=E0353F
    // Hairs-Human:        PENDING
    [global::System.Runtime.InteropServices.DllImport("Kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.Bool)]
    internal static extern bool FindCloseChangeNotification(nint handle);
}

// Hairs-AI:           Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=7D8F64
// Hairs-Human:        PENDING
internal sealed class ChangeNotificationHandle : global::Microsoft.Win32.SafeHandles.SafeHandleMinusOneIsInvalid
{
    // Hairs-AI:           Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=4865D6
    // Hairs-Human:        PENDING
    public ChangeNotificationHandle() : base(true) { }

    // Hairs-AI:           Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=920C4E
    // Hairs-Human:        PENDING
    protected override bool ReleaseHandle() => Native.FindCloseChangeNotification(handle);
}
