// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0
//
// HAIRS Code Assurance
// --------------------
// Relevant units:   1
// Annotated:        1/1
// Exempt:           3
// Human-reviewed:   0/1
// IP risk:          None
// Security risk:    Low
// Criteria:         0/0
// Resource impact:  0/10 max
// Unverified:       1
//
// GENERATED - DO NOT EDIT MANUALLY

namespace Probe;

// Hairs-AI:           Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=493E55
// Hairs-Human:        PENDING
[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
public unsafe struct SecurityAttributes
{
    public uint Length;
    public void* Descriptor;
    public int InheritHandle;
}
