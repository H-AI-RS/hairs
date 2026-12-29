# HAIRS P/Invoke verifier roadmap

The Windows baseline covers `CloseHandle`, `CreateFileW`, `ReadFile`, `EnumWindows`, `WriteFile`, and the change-notification handle APIs with the pinned Microsoft.Windows.SDK.Win32Metadata package (`71.0.60-preview`) and commit-pinned Microsoft documentation. The `Release` and `net10.0` fixture covers x86, x64, and ARM64. Each platform has 15 pending human-review findings (`J11`). See the [verification workflow](workflow.md) for the supported project expressions and current limits.

## Next

- **Pinned validation runner added.** `validate-pinned-winmd.ps1` prepares a fresh fixture, checks the snapshot hashes, and writes the JSON report. It requires the caller to supply the reviewed verifier fingerprint before accepting automated results. See the [reproduction steps](workflow.md#reproduce-the-pinned-winmd-validation).
- **Incomplete-result diagnostics added.** Project and import context now accompanies blocking item operations and expressions. Regression coverage includes invalid culture arguments, incompatible comparison modes, reference cycles, and missing reference packs.
- **Layout culture evidence added.** Each evaluated project records the active .NET culture. Regression tests verify identical named-culture selection under `en-US` and `tr-TR` and confirm the evidence preserves the culture active during evaluation.

## Broaden validation

- **Architecture coverage added.** The pinned fixture runs on the x86, x64, and ARM64 layout models. Regression tests check size, alignment, and offsets, and cover incorrect packing, explicit offsets, and calling conventions.
- **Representative Win32 APIs added.** `EnumWindows` covers callbacks, `WriteFile` covers byte buffers and count-linked marshalling, and the change-notification APIs cover ownership and release. Pinned tests exercise declaration mismatches and missing documentation.
- **Installed SDK comparison added.** Controlled fixtures compare Compile items, output-bearing project references, effective build properties, compiler defines, and nearest compatible framework selection. HAIRS selects and propagates the nearest supported plain .NET framework, legacy .NET Core target, or .NET Standard fallback and surfaces unsupported selections or conflicting reference builds as incomplete.
