# HAIRS P/Invoke verifier roadmap

The Windows baseline covers `CloseHandle`, `CreateFileW`, `ReadFile`, `EnumWindows`, `WriteFile`, and the change-notification handle APIs with the pinned Microsoft.Windows.SDK.Win32Metadata package (`71.0.60-preview`) and commit-pinned Microsoft documentation. The `Release` and `net10.0` fixture covers x86, x64, and ARM64. Each platform has 15 pending human-review findings (`J11`). See the [verification workflow](workflow.md#deterministic-verification) for the supported project expressions and current limits.

The items under "Next" were inferred from those limits and from test runs, most of them in December 2026. A maintainer has not confirmed them yet. This verifier is one part of [deterministic verification](deterministic-verification-roadmap.md), whose roadmap covers constants, COM interfaces, structs and delegates on their own, other sources and what a result is worth. The overall plan is in the [roadmap](roadmap.md).

## Done

- **Pinned validation runner added.** `validate-pinned-winmd.ps1` prepares a fresh fixture, checks the snapshot hashes, and writes the JSON report. It requires the caller to supply the reviewed verifier fingerprint before accepting automated results. See the [reproduction steps](workflow.md#reproduce-the-pinned-winmd-validation).
- **Incomplete-result diagnostics added.** Project and import context now accompanies blocking item operations and expressions. Regression coverage includes invalid culture arguments, incompatible comparison modes, reference cycles, and missing reference packs.
- **Layout culture evidence added.** Each evaluated project records the active .NET culture. Regression tests verify identical named-culture selection under `en-US` and `tr-TR` and confirm the evidence preserves the culture active during evaluation.
- **Architecture coverage added.** The pinned fixture runs on the x86, x64, and ARM64 layout models. Regression tests check size, alignment, and offsets, and cover incorrect packing, explicit offsets, and calling conventions.
- **Representative Win32 APIs added.** `EnumWindows` covers callbacks, `WriteFile` covers byte buffers and count-linked marshalling, and the change-notification APIs cover ownership and release. Pinned tests exercise declaration mismatches and missing documentation.
- **Installed SDK comparison added.** Controlled fixtures compare Compile items, output-bearing project references, effective build properties, compiler defines, and nearest compatible framework selection. HAIRS selects and propagates the nearest supported plain .NET framework, legacy .NET Core target, or .NET Standard fallback and surfaces unsupported selections or conflicting reference builds as incomplete.

- **Equal declarations no longer fail.** The checks compare what is stored where: an integer may have the other sign, `nint` can stand for a pointer, `kernel32` for `kernel32.dll`, and a struct may leave out an alternative of a union, as `NativeOverlapped` does. A type that HAIRS cannot judge, such as one that the code defines itself, is incomplete. In a test, 9 of 12 correct ways to write the same import used to fail. That matters more now, because a contradiction stops the check ([step 1](deterministic-verification-roadmap.md#1-make-every-result-count)).
- **Imports are read as .NET does.** HAIRS used to read the text of an import and knew only one way to write it. Now it reads the symbols of the compiler and applies the rules of the source generator or of the runtime, the same as for COM interfaces. Tests compare it with both: with the imports that the generator writes, and with the struct layouts that the runtime uses. In a test with 18,000 imports made from the metadata, no right one failed. Of 7,316 that were wrong on purpose, 4 passed: three had two swapped fields of the same type, and one took an object by the interface that its own is based on, which works.
- **Conditional code follows the project.** Without `--target-framework`, HAIRS uses the frameworks that the project names. If the possible builds read an import or a struct differently, the result is incomplete and says which option helps. Before, HAIRS could compare code that the project never compiles. [How it works](workflow.md#symbols-and-project-files)
- **Every incomplete result has a reason.** The report names the attribute, option or spelling that HAIRS cannot read, or names the type that it does not find.

## Next

### 1. Make the verifier fingerprint reproducible

A policy pins the fingerprint of the verifier, but that value depends on where the verifier was built. Two builds of the same commit in two directories gave different fingerprints, because each assembly embeds the full path of its symbol file. With `ContinuousIntegrationBuild=true`, both builds were identical.

- [ ] Set `ContinuousIntegrationBuild=true` in `validate-pinned-winmd.ps1` and in the NuGet workflow.
- [ ] Publish the fingerprint with each package version, so that a reviewer can compare it with the installed tool.
- [ ] Add a test that builds the verifier in two directories and compares the results.

### 2. Run the pinned validation automatically

The 55 test cases for the pinned metadata are skipped unless `HAIRS_CLOSEHANDLE_REFERENCE_ROOT` is set, and no workflow sets it.

- [ ] Download the snapshots in CI, check their hashes, and run the skipped cases.
- [ ] Run `validate-pinned-winmd.ps1` for all three platforms. The script also works on Linux with PowerShell 7.6.

### 3. Cover more interop declarations

HAIRS reads imports as people write them now ([how it works](workflow.md#compare-imports-with-windows)). Declarations in the right column still come back as incomplete and fall back to human review.

| Area | Supported today | Incomplete today |
|---|---|---|
| Import | `LibraryImport` and `DllImport` with all their options, and any other attribute | An entry point that is a number |
| Names | Aliases, `using` directives, constants in attributes | What comes from packages or generated code |
| Parameters | Numbers, enums, handles, text, objects, by value or by reference | Types with a marshaller of their own |
| Arrays | Numbers, text and structs, also as spans | Arrays of classes |
| Callbacks | Function pointers and delegates, also in structs | A function that gets another function |
| Structs | Numbers, pointers, text, arrays of a fixed length, and the names of fields | Lists of more than 4,096 numbers |
| Owned handles | Every `SafeHandle` as a handle. Who releases it, for a `SafeHandleMinusOneIsInvalid` with a function of `kernel32.dll` | Who releases other handles |

**Result.** Broiler.Native (commit `837aec7`) has 191 Windows imports. Before, all of them came back as incomplete. Now 147 match on x64, and none contradicts Windows. In 40 others, only the last error differs from the metadata. HAIRS cannot judge the remaining four:

- `WHvTranslateGva` hands over a pointer to 4 bytes, but Windows writes 8. This looks like a mistake. Nothing in the component calls it.
- `StretchDIBits` and `CreateDIBSection` get a `BITMAPINFOHEADER`, which is the beginning of the `BITMAPINFO` that Windows declares. That is common and right for images without a palette.
- `UiaRaiseAutomationPropertyChangedEvent` gets a `VARIANT` whose fields are declared in another way.

**The last error.** 41 imports of the pilot ask for an error code that the metadata does not mention, or do not ask for one that it does. The metadata has this from the documentation: for 165 of the 166 imports with a page of their own, both say the same. But whether it matters depends on the code that calls the function. So a difference is incomplete until a person has settled it in the entry.

- [x] Count the imports in Broiler.Native that come back as incomplete, and find the most frequent reason.
- [x] Read `LibraryImport`, short attribute names and constants in attributes. One `LibraryImport` method no longer makes all layout checks of its project incomplete.
- [x] Read `ref`, `in` and `out`, text, arrays, objects, and every handle and struct of the metadata.
- [x] Compare functions that Windows calls, as delegates and as function pointers.
- [x] Decide what a different `SetLastError` means.
- [x] Notice two parameters that have exchanged their names, and functions that only some processors have.
- [ ] Check every build. A project can have several frameworks, configurations and platforms, and several projects can compile one file. HAIRS reads one build at a time. If it does not know which one counts, it reports what differs as incomplete. Checking all of them in one run would find an error that only one of them has.
- [ ] Report imports that do not say where to look for their library. By default, .NET also searches the current directory, where someone could plant another DLL ([CA5392](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/quality-rules/ca5392)). None of the imports in Broiler.Native sets `DefaultDllImportSearchPaths`.
- [ ] Notice imports inside of methods. C# allows them as local functions. HAIRS neither compares them nor lists them as imports without a reference. The pilot has none.
- [ ] Compare the minimum Windows version. The metadata gives it for 11,021 of its 18,364 functions.
- [x] Notice swapped fields. Two of the same size can change places without a trace in the layout, so HAIRS compares their names as well. [How it works](workflow.md#compare-imports-with-windows)
- [ ] Compare who releases a handle. The metadata names the function for 153 types of handles and for 82 single results and parameters. This is last, because no class in the pilot wraps a handle.

### 4. Decide what a passed check is worth

Every P/Invoke result asks for a human review, even when all properties pass. Decide whether a policy may let some of them satisfy `J11`, and which ones. Handle ownership, buffer lifetime and call-site bounds would still need a person. This is part of a [wider decision](deterministic-verification-roadmap.md#decisions-to-make).

## Known limits

The workflow documents these limits, and no work on them is proposed here: struct layouts for .NET Core 1.x and 2.x and .NET Standard 1.x, item lists that come from the SDK, and running build targets.
