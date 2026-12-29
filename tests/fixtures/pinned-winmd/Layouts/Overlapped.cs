// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0
//
// HAIRS Code Assurance
// --------------------
// Relevant units:   3
// Annotated:        3/3
// Exempt:           8
// Human-reviewed:   0/3
// IP risk:          None
// Security risk:    Low
// Criteria:         0/0
// Resource impact:  0/10 max
// Unverified:       3
//
// GENERATED - DO NOT EDIT MANUALLY

namespace Probe;

// Hairs-AI:           Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=290E43
// Hairs-Human:        PENDING
[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Overlapped
{
    public nuint Internal;
    public nuint InternalHigh;
    public OffsetUnion OffsetOrPointer;
    public nint Event;

    // Hairs-AI:           Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=2A8354
    // Hairs-Human:        PENDING
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Explicit)]
    public unsafe struct OffsetUnion
    {
        [global::System.Runtime.InteropServices.FieldOffset(0)]
        public Offsets Offsets;
        [global::System.Runtime.InteropServices.FieldOffset(0)]
        public void* Pointer;
    }

    // Hairs-AI:           Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=1D4C4C
    // Hairs-Human:        PENDING
    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct Offsets
    {
        public uint Low;
        public uint High;
    }
}
