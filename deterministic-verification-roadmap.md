# HAIRS Deterministic Verification Roadmap

Some facts about code need no judgement. Whether a constant equals the value in a specification has one answer, and a machine finds the same answer every time. A person approves the rule and its source once, and HAIRS then applies it to every declaration. The [concepts](concepts.md#deterministic-evidence) explain how this fits next to human and AI review, and the [workflow](workflow.md#deterministic-verification) explains how to use it.

Checking Windows imports (P/Invoke) is one part of this and has a [roadmap of its own](pinvoke-verifier-roadmap.md). This document covers the rest. The items and their order are based on the source, test runs and the measurements below, all from December 2026. The overall plan is in the [roadmap](roadmap.md).

## Where It Stands

| Checked today | Compared with | A match counts for a release |
|---|---|---|
| Constants | A C# declaration that a person approved | Yes, if rated `None` or `Low` for security and IP |
| Constants, enums, GUIDs, handles and the slot numbers of COM methods | Pinned Windows metadata | Constants with the same name and type as in Windows, with the same limit |
| COM interfaces and their methods | Pinned Windows metadata | No |
| Imports, with the structs and callbacks that they use | Pinned Windows metadata | No |
| Other structs and delegates | Pinned Windows metadata | No |
| `DllImport` methods as a whole | A C# declaration that a person approved | No |

A contradiction stops the check in every case, even if a person has signed the declaration or if it is exempt.

### What a Real Component Needs

[Broiler.Native](https://github.com/Broiler-Platform/Broiler.Native), the pilot component, contains bindings for Windows, Linux and Android with 1,008 relevant units. Throwaway scripts compared its commit `837aec7` with the Windows metadata that HAIRS already pins. The results decide the order below.

- **None of its imports could be verified.** 326 of 329 use `LibraryImport`, and the other three use short attribute names. HAIRS could read neither before step 2. Its constants are exempt, so the only rule that counts for a release applies to none of its units.
- **Most of its reviews are comparisons.** 723 of its 768 falsification criteria name a platform header that the declaration has to match, for example "is not slot 3 of IStream". 350 of them are about COM interfaces. About 110 add a condition on buffers or lifetimes that still needs a person.
- **Four of its Windows constants and GUIDs are wrong.** For example, `UiaItemStatusPropertyId` is 30028, but the Windows SDK says 30026. All four are exempt, so nobody is asked to review them. One of the GUIDs is also on a COM interface, and the AI assessment there repeats the wrong value in its criterion.

## Done

### 1. Make every result count

More checks only help if a bad result stops something. Before this step, it could go unnoticed. [How it works now](workflow.md#scopes-and-results)

- [x] **A contradiction stops the check** with the new rule `J12`, whoever has signed the declaration.
- [x] **So does a policy that cannot be applied**, for example after a HAIRS update, and a pinned file that is missing or has changed.
- [x] **Values are compared, not spelling.** `0x2A` equals `42`, and `nint` can stand for a pointer. A difference that HAIRS cannot judge is incomplete, not failed. In a test, 9 of 12 correct ways to write the same Windows import used to fail.
- [x] **Reviewers see the results.** The review wizard shows them next to each declaration, and `assurance status` counts them. The generated reports only say that there is a policy, because a result can depend on the machine.
- [x] **Declarations without a reference are listed**: imports, COM interfaces, structs, delegates and constants.
- [x] **The inputs are watched.** `hairs supply-chain` lists the policy, the catalogs and the pinned files. The manifest records the content of files that are left out with `exclude`.
- [x] **A policy can use several catalogs**, for example Windows metadata and an RFC.
- [x] **Incomplete results say why**, for example with the first compiler errors. The report also records the .NET version, which the verifier fingerprint does not cover, and file times used in project conditions, which differ between machines.

### 2. Read more from the Windows metadata

The pinned metadata also describes constants, COM interfaces, structs and callbacks, so these checks needed no additional source.

- [x] **Constants, enums and GUIDs.** The new scope `win32-constant` compares them, and handles as well. [How it works](workflow.md#compare-constants-enums-and-guids-with-windows)
- [x] **Draft the catalog.** `hairs assurance draft-catalog` writes the entries, because nobody wants to write hundreds of them by hand. It finds the places by name only, and a person still has to approve the file. [How it works](workflow.md#draft-the-entries) For the constants of the pilot, it drafts 502 entries. 494 match, and HAIRS cannot judge four. Four contradict Windows: three of the wrong values, and `E_NOTFOUND`, which has another meaning there. The fourth wrong value has another name than in Windows, so a person has to write its entry. For two more names, a person has to choose the right constant.
- [x] **COM interfaces.** The new scope `win32-com-interface` compares the ID, the base, and each method in its slot, for `GeneratedComInterface` and for `ComImport`. [How it works](workflow.md#compare-com-interfaces-with-windows) `draft-catalog` writes these entries as well. Of the pilot's 41 interfaces with 313 methods, 33 match, and HAIRS cannot judge seven. The last one has the wrong ID, which is one of the four errors above.
- [x] **Imports as people write them.** HAIRS reads `LibraryImport` and `DllImport` as .NET does, with the structs and callbacks that they use. [How it works](workflow.md#compare-imports-with-windows) `draft-catalog` writes these entries as well, and they no longer need a fact from the documentation. Of the pilot's 191 Windows imports, 147 match, and none contradicts Windows. In 40 others, a person has to decide whether the last error matters, and four need a look. The [P/Invoke roadmap](pinvoke-verifier-roadmap.md#3-cover-more-interop-declarations) has the details.
- [x] **Structs and delegates on their own.** The new scopes `win32-struct` and `win32-delegate` compare those that are not part of an import or an interface. A struct can come from a buffer. A delegate can stand for a function that Windows calls, for a method behind a slot, or for a function that the code looks up. [How it works](workflow.md#compare-structs-and-delegates-with-windows) `draft-catalog` writes these entries as well. If a name fits several places, the falsification criterion often decides. HAIRS also compares the names of fields now, here and for imports and interfaces, because two fields of the same size can change places without a trace in the layout. The pilot has 57 structs and 54 delegates for Windows. 108 of them get an entry, and 107 match. Only the names show that the last one is wrong: `RawMouse` has the state of the mouse buttons at bytes 2 and 4, and Windows has it at 4 and 6, so whoever uses it reads other values. The remaining three are parts of a `VARIANT`, whose entries a person has to write.
- [x] **Slot numbers.** Some code calls a COM method by its number, without an interface in C#. An entry for a constant or an enum can now name the interface and the method. [How it works](workflow.md#slot-numbers) `draft-catalog` finds the method by the name and by the comment, such as `ID2D1RenderTarget::SetTransform`. All 50 of the pilot's constants get an entry, and all of them match. The slots in the metadata were checked as well: [TerraFX](https://github.com/terrafx/terrafx.interop.windows) derives them from the Windows headers, and for all 3,462 interfaces that both have in full, no slot is different.

### 3. Secure the signature

The release gate trusts lines such as `// Hairs-Human: EB; Fingerprint=4A3BFD…`. Before this step, a machine could check neither half.

- [x] **Bind it to the whole fingerprint.** HAIRS kept only six characters, and other code with the same six was found in three seconds. After `generate`, the old signature covered the new code, and the release gate passed. The fingerprint is the whole SHA-256 value now. `assurance migrate` completes older signatures if the Git history shows what was signed. It can do that for all 130 signatures of the pilot. [How it works](workflow.md#updating-from-six-characters)
- [x] **Check who wrote it.** HAIRS accepted any valid alias, no matter whether the reviewer, someone else or an AI agent wrote it. A component can now list its reviewers. Then GitHub has to confirm that the account of the reviewer signed the commit that wrote the signature. The idea comes from [a check of the Broiler projects](https://github.com/Broiler-Platform/Broiler/blob/main/docs/human-review-identity.md). None of the pilot's 130 signatures would pass yet, because nobody signed their commits. [How it works](workflow.md#who-wrote-a-signature)

## Next

| Step | Why it is here |
|---|---|
| [4. Catch what a review cannot show](#4-catch-what-a-review-cannot-show) | Mostly small checks that no reviewer can replace |
| [5. Add other sources](#5-add-other-sources) | Needed for Linux, Android, tables and generated files |
| [6. Take over rules that components enforce themselves](#6-take-over-rules-that-components-enforce-themselves) | Useful for all components, but already checked in some |
| [7. Use test results](#7-use-test-results) | Needs a decision first |

### 4. Catch what a review cannot show

- [ ] **Who wrote a file review.** The records in `.hairs-review` name a reviewer as well, and nobody checks that yet. Ask who signed their commits, as for declarations. Before that, [the CLI has to write them](roadmap.md#4-record-file-reviews-from-the-cli).
- [ ] **Reviewers without GitHub.** So far, only GitHub can say whose key signed a commit. With the public keys of the reviewers in the configuration, the check would work on other hosts, and without a network.
- [ ] **Signatures on twins.** In the pilot, 120 of 1,026 relevant declarations have the same text as another one, such as methods of different COM interfaces. A signature for one of them is valid for the other. Bind a signature to its place as well, without losing it when somebody renames a class.
- [ ] **What a name stands for.** The fingerprint covers the text of a declaration. A `using` alias or a `#define` at the top of the file can change what signed code does, and the signature stays valid. Compare what the names in signed code stand for, or at least report such a change.
- [ ] **Hidden characters.** Characters that change the reading direction, and letters that only look the same, make code [read differently from what it does](https://trojansource.codes). A test file with both passes `assurance check`.
- [ ] **Versions that can move.** `uses: actions/checkout@v5` runs whatever the tag points to on that day, while the review of the workflow stays current. In 2025, attackers [moved the tags of a popular action](https://nvd.nist.gov/vuln/detail/CVE-2025-30066). Require commit hashes for actions and digests for container images. This repository uses tags in all seven places.
- [ ] **Outside input in scripts.** A workflow that pastes `${{ github.event… }}` into a script lets that text run as code. The NuGet workflow of HAIRS does this with three inputs, which only people with write access can set.
- [ ] **Key files.** Report keystores and private keys in the repository. `hairs supply-chain` does not list them today, and a reviewer cannot read what a binary file contains.
- [ ] **More excluded files.** The manifest does not record excluded files in `bin` and `obj` directories or behind links that lead out of the component, and nothing in `external` mode. The compiler can still read them.
- [ ] **Packages without a lock.** Require lock files, so that a restore cannot bring in other content than before. This repository has none.
- [ ] **Packages that differ from the source.** Build a published package again from its commit and compare the two. This is aimed at attacks on the build itself, such as SolarWinds. It needs [reproducible builds](pinvoke-verifier-roadmap.md#1-make-the-verifier-fingerprint-reproducible) first.

### 5. Add other sources

- [ ] **Generated files.** `exclude` takes a file out of the review without any proof that it is generated. HAIRS only notices when its content changes. Broiler.Unicode excludes a table file of 29,000 lines, because a test of its own generates it again and compares every byte. Make this a HAIRS check: pin the inputs, the generator and the result.
- [ ] **Tables from standards.** Broiler.Media asks reviewers to confirm the JPEG and MP3 tables, one of them with more than 2,000 numbers. Compare them with a file that was checked once.
- [ ] **Direct3D 12.** The Windows metadata does not contain it. Microsoft describes it in [a package of its own](https://www.nuget.org/packages/Microsoft.Direct3D.D3D12), whose file refers to types in the Windows one. HAIRS reads one file for each entry. So it can compare constants, enums and simple structs from there, but no interfaces, slot numbers or imports.
- [ ] **OpenGL, EGL and Vulkan.** Khronos publishes these interfaces as XML files. They cover 63 of the pilot's 138 imports for Linux and Android.
- [ ] **C libraries.** The other 75 imports come from X11, SANE, CUPS, libc and Android. HAIRS cannot read C headers, so pin a description that a known tool has made from them.
- [ ] **Ported and vendored code.** Broiler.Unicode marks 232 units as `Ported` and names their source. Compare such code with a pinned version of the original and report only what differs.

### 6. Take over rules that components enforce themselves

[Broiler.VM](https://github.com/Broiler-Platform/Broiler.VM/blob/main/src/tests/Broiler.VM.Architecture.Tests/rules.register.json) and [Broiler.Unicode](https://github.com/Broiler-Platform/Broiler.Unicode/blob/main/tests/Unicode.Architecture.Tests/rules.register.json) define 140 rules in test projects of their own. Both have the first four of these:

- [ ] **Public API.** It equals a list in the repository, and any difference is reported.
- [ ] **Dependencies.** Project and package references equal an approved list.
- [ ] **Forbidden APIs.** The code does not use listed types or members, for example for reflection, file access or the current culture.
- [ ] **Shared state.** No static field can change after it is set.
- [ ] **Duplicate declarations.** Every native function and interface ID is declared once, or all its declarations agree. Broiler.Native tests this itself.
- [ ] **Ratings that the code contradicts.** Report a unit rated `None` or `Low` that starts a process, loads code or writes to memory directly. This is last, because it is rare: apart from imports, it would report 6 of 2,650 such units in five components.

### 7. Use test results

- [ ] **Link a criterion to a test.** Name the test that would fail, and check that it exists and has passed for this version of the code.
- [ ] **Official test data.** Record that a component passes pinned test files, such as the Unicode normalization tests that Broiler.Unicode already runs.
- [ ] **Every possible input.** If a function takes a single byte or character, compare all its results with a table from the standard.

## Decisions to Make

- **Which results may replace a signature?** Today only constants rated `None` or `Low` can. Enums and GUIDs that match the metadata could count in the same way. 768 of the pilot's 1,008 relevant units are rated `High` or `Critical`. With today's limit, most of its imports, structs and COM interfaces would always need a person. A careful first step could be imports that use only numbers, enums and handles. These are 78 of its 190 Windows imports.
- **May HAIRS run code?** Generating a file again, rebuilding a package and running a test all execute code, which HAIRS avoids today. It could keep doing so and only read results that another CI step has recorded.

## Rules for a New Check

1. It gives the same answer on every machine. It does not depend on the clock, the network, language settings or the order of files. The only exception is the question of who signed a commit, because only GitHub knows which key belongs to which account. Without an answer, that check fails.
2. If it compares with a source, it names the version, the place and the hash. The source is official or derived from an official one (tier 1 or 2).
3. It reports `incomplete` when it cannot decide, never `passed`. It reports `failed` only for a contradiction, because that stops the release.
4. It comes with an example that it has to reject, because a check that never fails proves nothing.
5. It says what it does not cover, so that nobody takes a match for a review.

## What Stays With People

Whether the code does the right thing, whether a design is safe, how buffers and handles are used, whether a source can be trusted, and whether a remaining risk is acceptable. An AI assessment is not deterministic evidence either, because the same question can get two answers.
