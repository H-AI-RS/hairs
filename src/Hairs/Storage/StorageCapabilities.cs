// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0
//
// HAIRS Code Assurance
// --------------------
// Relevant units:   1
// Annotated:        0/1
// Exempt:           9
// Human-reviewed:   0/1
// IP risk:          not assessed
// Security risk:    not assessed
// Criteria:         0/0
// Resource impact:  not assessed
// Unverified:       1
//
// GENERATED - DO NOT EDIT MANUALLY

using System;

namespace Hairs.Storage;

/// <summary>
/// Capabilities that a storage provider can support.
/// </summary>
[Flags]
public enum StorageCapabilities
{
    None = 0,
    Read = 1,
    Write = 2,
    Modify = 4,
    Rename = 8,
    AtomicWrite = 16,
    DurableFileIds = 32,
    ChangeNotification = 64,
    CaseInsensitivePaths = 128,
}
