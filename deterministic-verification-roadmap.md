# HAIRS Deterministic Verification Roadmap

Some facts about code need no judgement. Whether a constant equals the value in a specification has one answer, and a machine finds the same answer every time. A person approves the rule and its source once, and HAIRS then applies it to every declaration. The [concepts](concepts.md#deterministic-evidence) explain how this fits next to human and AI review, and the [workflow](workflow.md#deterministic-verification) explains how to use it.

Checking Windows imports (P/Invoke) is one part of this and has a [roadmap of its own](pinvoke-verifier-roadmap.md). This document covers the rest. The items and their order are a proposal from December 2026, based on the source, test runs and the measurements below. A maintainer has not confirmed them yet. The overall plan is in the [roadmap](roadmap.md).

## Where It Stands

| Checked today | Compared with | Counts for a release |
|---|---|---|
| Literal constants | A C# declaration that a person approved | Yes, if rated `None` or `Low` for security and IP |
| `DllImport` methods as a whole | A C# declaration that a person approved | No |
| `DllImport` methods, property by property | Pinned Windows metadata and documentation | No |
| The structs `SECURITY_ATTRIBUTES` and `OVERLAPPED` behind an import | Pinned Windows metadata | No |

### What a Real Component Needs

[Broiler.Native](https://github.com/Broiler-Platform/Broiler.Native), the pilot component, contains bindings for Windows, Linux and Android with 1,008 relevant units. Throwaway scripts compared its commit `837aec7` with the Windows metadata that HAIRS already pins. The results decide the order below.

- **None of its imports can be verified today.** 326 of 329 use `LibraryImport`, which HAIRS cannot read, and the other three use short attribute names. Its constants are exempt, so the only rule that counts for a release applies to none of its units.
- **Most of its reviews are comparisons.** 723 of its 768 falsification criteria name a platform header that the declaration has to match, for example "is not slot 3 of IStream". 350 of them are about COM interfaces. About 110 add a condition on buffers or lifetimes that still needs a person.
- **Three of its Windows constants and GUIDs are wrong.** For example, `UiaItemStatusPropertyId` is 30028, but the Windows SDK says 30026. All three are exempt, so nobody is asked to review them. One of the GUIDs is also on a COM interface, and the AI assessment there repeats the wrong value in its criterion.

## Next

| Step | Why it is here |
|---|---|
| [1. Make every result count](#1-make-every-result-count) | A wrong value passes the release gate today |
| [2. Read more from the Windows metadata](#2-read-more-from-the-windows-metadata) | Covers the most units, and HAIRS already reads the source |
| [3. Secure the signature](#3-secure-the-signature) | The release gate relies on it |
| [4. Catch what a review cannot show](#4-catch-what-a-review-cannot-show) | Mostly small checks that no reviewer can replace |
| [5. Add other sources](#5-add-other-sources) | Needed for Linux, Android, tables and generated files |
| [6. Take over rules that components enforce themselves](#6-take-over-rules-that-components-enforce-themselves) | Useful for all components, but already checked in some |
| [7. Use test results](#7-use-test-results) | Needs a decision first |

### 1. Make every result count

More checks only help if a bad result stops something. Today it can go unnoticed.

- [ ] **Compare values, not spelling.** `0x2A` fails against `42`, and `-1`, `1 << 3` and casts cannot be compared at all. In imports, `nint` fails where the metadata says `void*`. This comes first, because the next item would turn such false alarms into errors.
- [ ] **Stop when code contradicts its reference.** A failed comparison is only printed. If a person has signed the declaration, or if it is exempt, `assurance check --release` still reports no violations.
- [ ] **Stop when the policy cannot be applied.** A HAIRS update changes the verifier fingerprint. Until a person approves the new one, every check is skipped, and a signed component still passes.
- [ ] **Show the results to the reviewer.** The review wizard, `assurance status` and the generated reports do not mention them. The wizard also checks without a build configuration, platform or target framework, which some layout checks need.
- [ ] **List what has no reference.** An import or constant without a catalog entry is not mentioned anywhere.
- [ ] **Watch the inputs.** `hairs supply-chain` does not list the policy, the catalog or the pinned files, so it does not notice when they change. Files left out with `exclude` have a similar gap: the report names them, but nothing records their content.
- [ ] **Allow several catalogs per policy.** A catalog has one source, version and tier for all its entries, and a policy names one catalog. Windows metadata and an RFC do not fit into the same one.
- [ ] **Explain incomplete results.** If a project does not compile for a layout check, the report gives no reason. Also record the .NET version, which the verifier fingerprint does not cover, and file times used in project conditions, which differ between machines.

### 2. Read more from the Windows metadata

The pinned metadata also describes constants, COM interfaces, structs and callbacks, so these checks need no additional source.

- [ ] **Constants, enums and GUIDs.** This is the smallest step, and it would have found the three errors. The metadata has an entry with a matching name for 402 of the pilot's 462 Windows constants. A name alone is not enough: `E_NOTFOUND` exists there with a different meaning, so a catalog entry has to name the exact place.
- [ ] **COM interfaces.** Compare the interface ID, the base interface, and the order and signatures of the methods. The metadata knows 40 of the pilot's 41 interface IDs, and the last one is one of the three errors.
- [ ] **Imports as people write them.** `LibraryImport` and short attribute names come first. The [P/Invoke roadmap](pinvoke-verifier-roadmap.md#3-cover-more-interop-declarations) has the measured order.
- [ ] **Structs and callbacks on their own.** HAIRS can already compare layouts, but only for two structs that an import points to. The pilot declares 57 structs with a fixed layout and 54 delegates for Windows.
- [ ] **Draft the catalog.** The pilot would need 190 entries for its Windows imports alone. HAIRS can draft them from the metadata. A person still approves them by pinning the catalog.

### 3. Secure the signature

The release gate trusts lines such as `// Hairs-Human: EB; Fingerprint=4A3BFD`. A machine can check both halves.

- [ ] **Bind it to a longer fingerprint.** Six characters are easy to match on purpose. In a test, a changed method with the same fingerprint was found in five seconds. After `generate`, the old signature covered the new code, and the release gate passed.
- [ ] **Check who wrote it.** HAIRS accepts any valid alias, no matter whether the reviewer, someone else or an AI agent wrote it. The Broiler projects have [a check of their own](https://github.com/Broiler-Platform/Broiler/blob/main/docs/human-review-identity.md): the commit has to be signed, and its GitHub account has to match the alias. Bring this into HAIRS, so that every component can use it.

### 4. Catch what a review cannot show

- [ ] **Hidden characters.** Characters that change the reading direction, and letters that only look the same, make code [read differently from what it does](https://trojansource.codes). A test file with both passes `assurance check`.
- [ ] **Versions that can move.** `uses: actions/checkout@v5` runs whatever the tag points to on that day, while the review of the workflow stays current. In 2025, attackers [moved the tags of a popular action](https://nvd.nist.gov/vuln/detail/CVE-2025-30066). Require commit hashes for actions and digests for container images. This repository uses tags in all seven places.
- [ ] **Outside input in scripts.** A workflow that pastes `${{ github.event… }}` into a script lets that text run as code. The NuGet workflow of HAIRS does this with three inputs, which only people with write access can set.
- [ ] **Key files.** Report keystores and private keys in the repository. `hairs supply-chain` does not list them today, and a reviewer cannot read what a binary file contains.
- [ ] **Packages without a lock.** Require lock files, so that a restore cannot bring in other content than before. This repository has none.
- [ ] **Packages that differ from the source.** Build a published package again from its commit and compare the two. This is aimed at attacks on the build itself, such as SolarWinds. It needs [reproducible builds](pinvoke-verifier-roadmap.md#1-make-the-verifier-fingerprint-reproducible) first.

### 5. Add other sources

- [ ] **Generated files.** `exclude` takes a file out of the review without any proof that it is generated. Broiler.Unicode excludes a table file of 29,000 lines, because a test of its own generates it again and compares every byte. Make this a HAIRS check: pin the inputs, the generator and the result.
- [ ] **Tables from standards.** Broiler.Media asks reviewers to confirm the JPEG and MP3 tables, one of them with more than 2,000 numbers. Compare them with a file that was checked once.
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

- **Which results may replace a signature?** Today only constants rated `None` or `Low` can. 768 of the pilot's 1,008 relevant units are rated `High` or `Critical`. With today's limit, most of its imports, structs and COM interfaces would always need a person. A careful first step could be imports that use only numbers, enums and handles. These are 78 of its 190 Windows imports.
- **May HAIRS run code?** Generating a file again, rebuilding a package and running a test all execute code, which HAIRS avoids today. It could keep doing so and only read results that another CI step has recorded.

## Rules for a New Check

1. It gives the same answer on every machine. It does not depend on the clock, the network, language settings or the order of files.
2. If it compares with a source, it names the version, the place and the hash. The source is official or derived from an official one (tier 1 or 2).
3. It reports `incomplete` when it cannot decide, never `passed`.
4. It comes with an example that it has to reject, because a check that never fails proves nothing.
5. It says what it does not cover, so that nobody takes a match for a review.

## What Stays With People

Whether the code does the right thing, whether a design is safe, how buffers and handles are used, whether a source can be trusted, and whether a remaining risk is acceptable. An AI assessment is not deterministic evidence either, because the same question can get two answers.
