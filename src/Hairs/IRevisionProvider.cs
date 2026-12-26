// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0
//
// HAIRS Code Assurance
// --------------------
// Relevant units:   4
// Annotated:        0/4
// Exempt:           1
// Human-reviewed:   0/4
// IP risk:          not assessed
// Security risk:    not assessed
// Criteria:         0/0
// Resource impact:  not assessed
// Unverified:       4
//
// GENERATED - DO NOT EDIT MANUALLY

using System.Threading;
using System.Threading.Tasks;

namespace Hairs;

public interface IRevisionProvider
{
    ValueTask<string?> GetCurrentRevisionAsync(CancellationToken cancellationToken = default);
}

public sealed class NoRevisionProvider : IRevisionProvider
{
    public static NoRevisionProvider Instance { get; } = new();

    public ValueTask<string?> GetCurrentRevisionAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<string?>(null);
}
