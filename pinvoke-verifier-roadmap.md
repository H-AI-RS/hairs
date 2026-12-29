# HAIRS P/Invoke verifier roadmap

The Windows baseline covers `CloseHandle`, `CreateFileW`, `ReadFile`, `EnumWindows`, `WriteFile`, and the change-notification handle APIs with the pinned Microsoft.Windows.SDK.Win32Metadata package (`71.0.60-preview`) and commit-pinned Microsoft documentation. The `Release` and `net10.0` fixture covers x86, x64, and ARM64. Each platform has 15 pending human-review findings (`J11`). See the [verification workflow](workflow.md#deterministic-verification) for the supported project expressions and current limits.

The items under "Next" were inferred in December 2026 from those limits and from test runs. A maintainer has not confirmed them yet. The overall plan is in the [roadmap](roadmap.md).

## Done

- **Pinned validation runner added.** `validate-pinned-winmd.ps1` prepares a fresh fixture, checks the snapshot hashes, and writes the JSON report. It requires the caller to supply the reviewed verifier fingerprint before accepting automated results. See the [reproduction steps](workflow.md#reproduce-the-pinned-winmd-validation).
- **Incomplete-result diagnostics added.** Project and import context now accompanies blocking item operations and expressions. Regression coverage includes invalid culture arguments, incompatible comparison modes, reference cycles, and missing reference packs.
- **Layout culture evidence added.** Each evaluated project records the active .NET culture. Regression tests verify identical named-culture selection under `en-US` and `tr-TR` and confirm the evidence preserves the culture active during evaluation.
- **Architecture coverage added.** The pinned fixture runs on the x86, x64, and ARM64 layout models. Regression tests check size, alignment, and offsets, and cover incorrect packing, explicit offsets, and calling conventions.
- **Representative Win32 APIs added.** `EnumWindows` covers callbacks, `WriteFile` covers byte buffers and count-linked marshalling, and the change-notification APIs cover ownership and release. Pinned tests exercise declaration mismatches and missing documentation.
- **Installed SDK comparison added.** Controlled fixtures compare Compile items, output-bearing project references, effective build properties, compiler defines, and nearest compatible framework selection. HAIRS selects and propagates the nearest supported plain .NET framework, legacy .NET Core target, or .NET Standard fallback and surfaces unsupported selections or conflicting reference builds as incomplete.

## Next

### 1. Make the verifier fingerprint reproducible

A policy pins the fingerprint of the verifier, but that value depends on where the verifier was built. Two builds of the same commit in two directories gave different fingerprints, because each assembly embeds the full path of its symbol file. With `ContinuousIntegrationBuild=true`, both builds were identical.

- [ ] Set `ContinuousIntegrationBuild=true` in `validate-pinned-winmd.ps1` and in the NuGet workflow.
- [ ] Publish the fingerprint with each package version, so that a reviewer can compare it with the installed tool.
- [ ] Add a test that builds the verifier in two directories and compares the results.

### 2. Run the pinned validation automatically

The 15 test cases for the pinned metadata are skipped unless `HAIRS_CLOSEHANDLE_REFERENCE_ROOT` is set, and no workflow sets it.

- [ ] Download the snapshots in CI, check their hashes, and run the skipped cases.
- [ ] Run `validate-pinned-winmd.ps1` for all three platforms. The script also works on Linux with PowerShell 7.6.

### 3. Cover more interop declarations

Declarations in the right column come back as incomplete today and fall back to human review. Pick the next ones by what real components need.

| Area | Supported today | Incomplete today |
|---|---|---|
| Import | `DllImport` on `static extern` methods | `LibraryImport` |
| Parameters | By value | `ref`, `in`, `out` |
| Strings | `char*`, and input strings as `LPWStr` | ANSI strings, output buffers other than `char*` |
| Arrays | Input `byte[]` with `SizeParamIndex` | Output arrays, other element types |
| Callbacks | Function pointer for `WNDENUMPROC` | Other callback types, delegates |
| Owned handles | `SafeHandleMinusOneIsInvalid`, released through `kernel32.dll` | Other `SafeHandle` base classes and libraries |
| Windows types | `BOOL`, `HANDLE`, `HWND`, `LPARAM`, `PWSTR` | `WPARAM`, `LRESULT`, `HRESULT`, `HMODULE`, `PSTR` |
| Structs behind pointers | `SECURITY_ATTRIBUTES`, `OVERLAPPED` | Other structs |

- [ ] Count the declarations in Broiler.Native that come back as incomplete, and start with the most frequent reason.
- [ ] Read callbacks, handle releases and struct types from the metadata instead of matching fixed names.

### 4. Decide what a passed check is worth

Every P/Invoke result asks for a human review, even when all properties pass. Decide whether a policy may let some of them satisfy `J11`, and which ones. Handle ownership, buffer lifetime and call-site bounds would still need a person.

## Known limits

The workflow documents these limits, and no work on them is proposed here: struct layouts for .NET Core 1.x and 2.x and .NET Standard 1.x, item lists that come from the SDK, and running build targets.
