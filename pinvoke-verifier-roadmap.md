# HAIRS P/Invoke verifier roadmap

The Windows baseline covers `CloseHandle`, `CreateFileW`, `ReadFile`, `EnumWindows`, `WriteFile`, and the change-notification handle APIs with the pinned Microsoft.Windows.SDK.Win32Metadata package (`71.0.60-preview`) and commit-pinned Microsoft documentation. The `Release` and `net10.0` fixture covers x86, x64, and ARM64. Each platform has 15 pending human-review findings (`J11`). See the [verification workflow](workflow.md#deterministic-verification) for the supported project expressions and current limits.

The items under "Next" were inferred in December 2026 from those limits and from test runs. A maintainer has not confirmed them yet. This verifier is one part of [deterministic verification](deterministic-verification-roadmap.md), whose roadmap covers constants, COM interfaces, other sources and what a result is worth. The overall plan is in the [roadmap](roadmap.md).

## Done

- **Pinned validation runner added.** `validate-pinned-winmd.ps1` prepares a fresh fixture, checks the snapshot hashes, and writes the JSON report. It requires the caller to supply the reviewed verifier fingerprint before accepting automated results. See the [reproduction steps](workflow.md#reproduce-the-pinned-winmd-validation).
- **Incomplete-result diagnostics added.** Project and import context now accompanies blocking item operations and expressions. Regression coverage includes invalid culture arguments, incompatible comparison modes, reference cycles, and missing reference packs.
- **Layout culture evidence added.** Each evaluated project records the active .NET culture. Regression tests verify identical named-culture selection under `en-US` and `tr-TR` and confirm the evidence preserves the culture active during evaluation.
- **Architecture coverage added.** The pinned fixture runs on the x86, x64, and ARM64 layout models. Regression tests check size, alignment, and offsets, and cover incorrect packing, explicit offsets, and calling conventions.
- **Representative Win32 APIs added.** `EnumWindows` covers callbacks, `WriteFile` covers byte buffers and count-linked marshalling, and the change-notification APIs cover ownership and release. Pinned tests exercise declaration mismatches and missing documentation.
- **Installed SDK comparison added.** Controlled fixtures compare Compile items, output-bearing project references, effective build properties, compiler defines, and nearest compatible framework selection. HAIRS selects and propagates the nearest supported plain .NET framework, legacy .NET Core target, or .NET Standard fallback and surfaces unsupported selections or conflicting reference builds as incomplete.

- **Equal declarations no longer fail.** The checks compare what is stored where: an integer may have the other sign, `nint` can stand for a pointer, `kernel32` for `kernel32.dll`, and a struct may leave out an alternative of a union, as `NativeOverlapped` does. A type that HAIRS cannot judge, such as one that the code defines itself, is incomplete. In a test, 9 of 12 correct ways to write the same import used to fail. That matters more now, because a contradiction stops the check ([step 1](deterministic-verification-roadmap.md#1-make-every-result-count)).
- **Conditional code follows the project.** Without `--target-framework`, HAIRS uses the frameworks that the project names. If the possible builds read an import or a struct differently, the result is incomplete and says which option helps. Before, HAIRS could compare code that the project never compiles. [How it works](workflow.md#symbols-and-project-files)
- **Every incomplete result has a reason.** The report names the attribute, option or spelling that HAIRS cannot read, and shows the first compiler errors if a project does not compile for a layout check.

## Next

### 1. Make the verifier fingerprint reproducible

A policy pins the fingerprint of the verifier, but that value depends on where the verifier was built. Two builds of the same commit in two directories gave different fingerprints, because each assembly embeds the full path of its symbol file. With `ContinuousIntegrationBuild=true`, both builds were identical.

- [ ] Set `ContinuousIntegrationBuild=true` in `validate-pinned-winmd.ps1` and in the NuGet workflow.
- [ ] Publish the fingerprint with each package version, so that a reviewer can compare it with the installed tool.
- [ ] Add a test that builds the verifier in two directories and compares the results.

### 2. Run the pinned validation automatically

The 33 test cases for the pinned metadata are skipped unless `HAIRS_CLOSEHANDLE_REFERENCE_ROOT` is set, and no workflow sets it.

- [ ] Download the snapshots in CI, check their hashes, and run the skipped cases.
- [ ] Run `validate-pinned-winmd.ps1` for all three platforms. The script also works on Linux with PowerShell 7.6.

### 3. Cover more interop declarations

Declarations in the right column come back as incomplete today and fall back to human review.

| Area | Supported today | Incomplete today |
|---|---|---|
| Import | `DllImport` on `static extern` methods | `LibraryImport` |
| Attribute names | Fully qualified, starting with `global::` | Short names with a `using` directive |
| Other attributes on the method | None | Any, such as `DefaultDllImportSearchPaths` or `SupportedOSPlatform` |
| Import options | `EntryPoint`, `CallingConvention`, `SetLastError`, `ExactSpelling`, `PreserveSig = true` | Any other, such as `CharSet` |
| Parameters | By value | `ref`, `in`, `out` |
| Strings | `char*`, `ushort*`, and input strings as `LPWStr` | ANSI strings, other output buffers |
| Arrays | Input `byte[]` with `SizeParamIndex` | Output arrays, other element types |
| Callbacks | Function pointer for `WNDENUMPROC` | Other callback types, delegates |
| Owned handles | `SafeHandleMinusOneIsInvalid`, released through `kernel32.dll` | Raw handles, other `SafeHandle` base classes and libraries |
| Windows types | `BOOL`, `HANDLE`, `HWND`, `LPARAM`, `PWSTR` | `WPARAM`, `LRESULT`, `HRESULT`, `HMODULE`, `PSTR` |
| Structs behind pointers | `SECURITY_ATTRIBUTES`, `OVERLAPPED` | Other structs, inline arrays, fixed buffers |

**Measured need.** Broiler.Native (commit `837aec7`) has 191 Windows imports, and the pinned metadata knows 190 of them. All 190 come back as incomplete, because 188 use `LibraryImport` and two use short attribute names. To see what is needed after that, the imports were rewritten in a copy to the form that HAIRS reads. 37 of them then passed. The others need one or more of these:

| Needed | Imports |
|---|---:|
| `LibraryImport` and short attribute names | 190 |
| Handle types such as `HDC` and `HGLOBAL`, and `WPARAM` and `LRESULT` | 68 |
| `ref`, `in` and `out` parameters | 55 |
| `HRESULT` | 52 |
| Other structs behind pointers | 47 |
| A decision on `SetLastError` where the code differs from the metadata | 41 |
| COM interface pointers | 19 |
| Pointers to pointers | 18 |
| Enums as parameters | 14 |

A different `SetLastError` counts as a contradiction, so these 41 imports would stop the check. 26 of them ask for an error code that the metadata does not mention, and 15 do not ask for one that it does. The second kind is harmless as long as the code never reads the error. Decide whether it should stop a release.

- [x] Count the imports in Broiler.Native that come back as incomplete, and find the most frequent reason.
- [ ] Read `LibraryImport` and short attribute names. A `LibraryImport` method has no body until a source generator adds one, so the layout check also has to compile without it. Today one such method makes all layout checks of its project incomplete.
- [ ] Work through the rest of the table from top to bottom.
- [ ] Read callbacks, handle releases and struct types from the metadata instead of matching fixed names.
- [ ] Check every build. A project can have several frameworks, configurations and platforms, and several projects can compile one file. HAIRS reads one build at a time. If it does not know which one counts, it reports what differs as incomplete. Checking all of them in one run would find an error that only one of them has.
- [ ] Notice swapped parameters and fields. HAIRS compares only their types, so two of the same type can change places. The metadata has their names, and the review wizard could show both lists.
- [ ] Compare the minimum Windows version and the processor architecture. The metadata gives the first for 11,021 of its 18,364 functions and the second for 224, such as `SetWindowLongPtrW`.
- [ ] Report imports that do not say where to look for their library. By default, .NET also searches the current directory, where someone could plant another DLL ([CA5392](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/quality-rules/ca5392)). None of the imports in Broiler.Native sets `DefaultDllImportSearchPaths`.

### 4. Decide what a passed check is worth

Every P/Invoke result asks for a human review, even when all properties pass. Decide whether a policy may let some of them satisfy `J11`, and which ones. Handle ownership, buffer lifetime and call-site bounds would still need a person. This is part of a [wider decision](deterministic-verification-roadmap.md#decisions-to-make).

## Known limits

The workflow documents these limits, and no work on them is proposed here: struct layouts for .NET Core 1.x and 2.x and .NET Standard 1.x, item lists that come from the SDK, and running build targets.
