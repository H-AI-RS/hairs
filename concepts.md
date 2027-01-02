# HAIRS Concepts and Trust Model

HAIRS operates on a foundational invariant:

> **Automation may assess, measure, calculate fingerprints, and invalidate stale records; automation may NEVER invent or forge a human decision.**

---

## Why HAIRS?

Modern software development increasingly relies on automation, AI-assisted coding, and contributions from distributed teams.

At the same time, incidents such as the xz Utils backdoor (2024), the event-stream compromise (2018), and the SolarWinds supply-chain attack (2020) have demonstrated how difficult it can be to maintain trust across source code, dependencies, build processes, and software releases.

These incidents were not caused by AI-generated code. However, they highlight broader challenges involving code provenance, review accountability, and release integrity.

HAIRS (Human–AI Review System) is designed to address these challenges through traceable, source-bound human reviews, risk classification, and automated release validation.

Its goal is not to guarantee that software is free of vulnerabilities, but to make review coverage measurable, changes traceable, and release decisions accountable.

> **AI can accelerate development. Human accountability must remain verifiable.**

---

## The Three Layers of Evidence

1. **Component Record (`HUMAN_REVIEW.md`):** Generated from the human lines in the source: which declarations carry a decision, by whom, and for which version. It is not edited by hand.
2. **File Review (`.hairs-review/<path>.review.json`):** Content-addressed decision over an entire source file based on normalized full-text SHA-256 (`sha256-nlf:`), or on its raw bytes (`sha256-raw:`) if normalizing could hide a change.
3. **Declaration Code Assurance (In-source `// Hairs-*`):** Fine-grained unit-level assessment and human review attached directly to code symbols (classes, methods, properties).

A release engineer who also wants to attest the scope and conditions of a release writes that down in a separate document. To keep it at `HUMAN_REVIEW.md`, point `artefacts.humanReview` in `hairs.config.json` at another file. The generated `CODE-ASSURANCE.md` then names the hand-written record and says that it is not counted.

### Deterministic Evidence

Some facts need no judgement. Whether a file has changed, or whether a constant equals the value in a specification, has one answer, and a machine finds the same answer every time. HAIRS checks these facts itself:

| Fact | Compared with | Effect |
|---|---|---|
| A declaration has not changed | The fingerprint in its signature | The signature becomes stale |
| A file has not changed | The hash in its review record | The review becomes stale |
| Generated headers, reports and the manifest are current | What `generate` would write | `assurance check` fails |
| An excluded file has not changed | Its hash in the manifest | `assurance check` fails until `generate` runs |
| A constant is correct | A C# declaration that a person approved | A contradiction fails `assurance check`. A match can satisfy the release gate. |
| A constant, an enum or a GUID has the value that Windows uses | Pinned Windows metadata | A contradiction fails `assurance check`. A constant with the same name and type can satisfy the release gate. |
| A COM interface has the ID, the methods and the order that Windows uses | Pinned Windows metadata | A contradiction fails `assurance check`. A match does not replace a signature. |
| An imported function has the parameters that Windows expects, and so do the structs and callbacks behind it | Pinned Windows metadata, or a C# declaration that a person approved | A contradiction fails `assurance check`. A match does not replace a signature. |
| A struct has its fields where Windows has them, and a delegate has the parameters of the function that it stands for | Pinned Windows metadata | A contradiction fails `assurance check`. A match does not replace a signature. |
| A signature comes from its reviewer | The account that signed the commit, as GitHub knows it | `assurance check` fails |

The first four are always on. The last one needs a [list of reviewers](workflow.md#who-wrote-a-signature). The others need a [verification policy](workflow.md#deterministic-verification), in which a person approves the rules, the references and the verifier once. Even then, a match counts for a release only for a constant assessed `None` or `Low` for both security and IP.

A contradiction stops the check whoever has signed the declaration, because a signature cannot make a wrong value right. If HAIRS cannot judge a difference, it says so and leaves the decision to a person. If the policy cannot be applied, the check fails as well, because otherwise nobody would notice that nothing is compared.

> **Known limits:** HAIRS compares only declarations that a catalog mentions. It counts the imports, COM interfaces, structs, delegates and constants without an entry, but does not require one. [What is planned](deterministic-verification-roadmap.md)

---

## Supply Chain Integrity Review

Software supply-chain integrity extends verification beyond application source code into the automation, build recipes, and dependencies that produce software releases.

HAIRS categorizes and audits four distinct supply chain asset classes:

| Asset Type | Target Assets | Vulnerability Vector (Historical Precedent) |
|---|---|---|
| **`BuildPipeline`** | `*.yml` and `*.yaml` under `.github/`; `*.ps1`, `*.sh`, `*.cmd`, `*.bat` outside `tests/`; `Dockerfile*`, `Containerfile*` | Malicious workflow actions, build-script injections (*SolarWinds, xz Utils*) |
| **`PackageManifest`** | `Directory.Packages.props`, `Directory.Build.props`, `Directory.Build.targets`, `*.csproj`, `*.fsproj`, `*.sln`, `*.slnx`, `packages.lock.json`, `package.json`, `package-lock.json`, `Cargo.toml`, `Cargo.lock` | Dependency confusion, malicious version bumps, compromised maintainership (*event-stream*) |
| **`Configuration`** | `hairs.config.json`, `assurance.config.json`, `.gitattributes`, `.gitignore`, `nuget.config`, `global.json`; the verification policy, reference catalogs and pinned files that a configuration leads to | Silently disabling review gates, weakening verification rules |
| **`ThirdPartyCode`** | Everything in `vendor/` and `third_party/` at the repository root | Backdoored external modules, unvetted imported libraries |

Assets are recognized by path and file name, except for the inputs of a [verification policy](workflow.md#deterministic-verification), which have no telling names. The audit follows each configuration to them. A source file whose declarations say `Origin=ThirdParty` is not picked up unless it also sits in one of those two directories.

### Content-Addressed Supply Chain Tracking

All supply chain assets are tracked with the same content-addressed SHA-256 mechanism as source code (see [File Content Hash](#file-content-hash-sha256-nlf-and-sha256-raw)):
- Stored as human review records under `.hairs-review/<path>.review.json`.
- Any edit to a CI/CD workflow, build script, package version, or tool configuration alters the content hash and moves the asset from `Current` to `Stale`. So does any changed byte in a vendored binary or a shell script. In other text, converting all line endings between LF and CRLF is ignored, because Git does that on Windows.
- An asset that cannot be read is reported as unreadable. No review of it can be confirmed, so it never counts as verified.
- An asset marked `in-review` counts as unreviewed until its review is finished.
- Directories named `bin`, `obj`, `artifacts`, `.vs` or `node_modules` are left out as build output, except below `vendor/` and `third_party/`, where binaries are often shipped in them.
- `hairs supply-chain --fail-on-stale` exits with code 1 unless every asset is reviewed and current, so a pipeline that runs it stops there.

> **Known limits:** A build script that the repository keeps in one of the directories above, such as `bin/deploy.sh`, is not audited ([roadmap](roadmap.md#1-close-the-gaps-in-the-supply-chain-audit)). A Dockerfile keeps its review when all its line endings are converted to CRLF, although that changes a here-document that bash runs.

---

## Content Identity and Fingerprinting

### File Content Hash (`sha256-nlf:` and `sha256-raw:`)

File reviews compute SHA-256 over the file. The prefix of the recorded value names the method.

A file that is valid UTF-8 is hashed over normalized content (`sha256-nlf:`):
- Strips any leading Byte Order Mark (BOM).
- Normalizes Windows line endings (`\r\n`) to standard Unix line feeds (`\n`), so Windows and Linux checkouts have the same hash.
- Retains all other whitespace, comments, and character tokens verbatim.

If a file is edited and later reverted to its exact previous normalized content, HAIRS recognizes that the review is current again without human intervention.

Any other file, such as a binary or a UTF-16 or Windows-1252 source, is hashed over its raw bytes (`sha256-raw:`). The value equals the output of `sha256sum`. Line endings count here, so a review holds only for checkouts that use the same ones.

Text is hashed that way too when normalizing could hide a change in what it does:
- **Any file that mixes line endings**, or has a carriage return that no line feed follows. Git converts either all line endings of a file or none, so these come from an edit. Behind a comment, a lone carriage return makes the next line part of that comment for a shell, Git, make and Perl.
- **A shell script with a carriage return or a BOM.** Even if every line ending is converted, bash ignores `set -e` and continues after a failed check. A shell script is recognized by its extension (`.sh`, `.bash`, `.zsh`, `.ksh`, `.dash`, `.ash`, `.mksh`, `.csh`, `.tcsh`) or by a `#!` line that names one of these shells.

For existing and future reviews, this means:
- **Shell scripts on Windows:** Check them out with LF there too, or their reviews are stale. The line `*.sh text eol=lf` in `.gitattributes` does this. Scripts with another name need a line of their own.
- **Older records:** Earlier versions recorded `sha256-nlf:` for every file. That value cannot confirm a file that is now hashed over its raw bytes, so such a review is stale until a human renews it. For text, it is enough to convert all line endings to LF and remove the BOM, because then the old value applies again.
- **Limitation:** A binary that happens to be valid UTF-8, for example one with only ASCII bytes, is hashed as text. Converting all its line endings or adding a leading BOM goes undetected.

### Unit Structural Fingerprints

Code declarations use SHA-256 fingerprints computed by Roslyn AST parsing, written as 64 uppercase hexadecimal characters:
- Hashes meaningful language tokens, identifiers, operators, types, and bodies.
- Token-based: Re-formatting whitespace, adding benign line wraps or editing comments does not alter the fingerprint.
- A type's fingerprint covers its header only, because its members have fingerprints of their own. An enum's covers its members too.
- Preprocessor directives inside a declaration count, and so does all code that they switch off. If an `#if` begins above a declaration and ends inside, its first branch counts as well.
- What a name stands for is not covered. A `#define` or a `using` alias at the top of the file, or a symbol of the build, can change what the code does.
- Acts as a staleness detector: a change to the declaration's tokens produces a different fingerprint and invalidates any prior human signature on that unit.

Nobody can prepare other code with the same fingerprint, so a signature stays with the code it was made for. Until `0.1.0-preview.4`, HAIRS kept only the first six characters. Other code with the same six is found in seconds, so they no longer count for a release. [How to complete them](workflow.md#updating-from-six-characters)

The fingerprint does not cover where a declaration stands. Two methods with the same text have the same one, even in different classes.

---

## Assurance State Machine

Each code unit exists in exactly one state, evaluated in strict guard order:

| State | Condition | Blocks Release? |
|---|---|---|
| `EXEMPT` | Unit is exempt by scanner predicate or explicit declaration | No |
| `NEW` | Declaration carries no assurance annotation block | **Yes** |
| `STALE` | Human line explicitly records `STALE` | **Yes** |
| `AI_ASSESSED` | Machine block is present, but fingerprint is unsealed (`TBF`) | **Yes** |
| `HUMAN_PENDING` | Machine fingerprint is sealed, but human line is `PENDING` | **Yes** |
| `HUMAN_APPROVED_PENDING_FINGERPRINT` | Human alias signed, but not yet sealed by generator, or sealed with only six characters | **Yes** |
| `VERIFIED` | Sealed human fingerprint exactly matches current AST fingerprint | **No** |
| `STALE` | Sealed human fingerprint differs from current AST fingerprint | **Yes** |

A `HUMAN_PENDING` unit stops blocking a release if [deterministic evidence](#deterministic-evidence) covers it. Its state stays `HUMAN_PENDING`.

### Exemptions

A unit is relevant unless one of these cases exempts it. Exempt units need no annotation, but `hairs.manifest.json` still records their fingerprints, so a change to one shows up in a diff.

| Case | What it covers |
|---|---|
| `TrivialPropertyOrAccessor` | Auto-properties, and accessors that only return or assign their own field |
| `ParameterAssigningConstructor` | Constructors that only assign each parameter to its member |
| `TrivialExpressionBodiedMember` | Expression bodies that return their own field or a constant, forward to a member of the same type, or throw a new exception |
| `CompilerSuppliedRecordOrEnumMember` | Record members without an implementation of their own |
| `DelegatingOverrideOrOperator` | `ToString`, `GetHashCode`, `Equals` and operators that only call another member |
| `FieldDeclaringStorage` | Fields that are neither `const` nor an initialized `static readonly` |
| `EnumMemberOfADeclaredVocabulary` | Enum members (the enum itself is a unit) |
| `InsideAssemblyMarker` | Members of a type named `AssemblyMarker`, only with `"exemptionPredicate": "owning-component"` |
| `NamedValue` | Constants, enums and literal handle values, only with `"namedValues": "watched"` |
| `DeclaredInSource` | A unit whose machine line reads `EXEMPT=<reason>` |

The default predicate, `strict`, does not exempt a field, property initializer or `throw` that runs code. `owning-component` does.

---

## In-Source Annotation Syntax

```csharp
// Hairs-AI:           Origin=AI; IP=Low; Security=High; Resources=2; Fingerprint=4A3BFD…
// Hairs-Falsified-If: an unauthorized user can read protected memory
// Hairs-Human:        EB; Fingerprint=4A3BFD…
```

The fingerprints are shortened here. HAIRS writes all 64 characters, and shows 12 in its output for people.

### Rubric Fields

- **Origin:** Provenance of the code (`AI`, `Original`, `Specification`, `Derived`, `Ported`, `ThirdParty`).
- **IP:** Intellectual property risk assessment (`None`, `Low`, `Medium`, `High`, `Unknown`).
- **Security:** Security impact of defects (`None`, `Low`, `Medium`, `High`, `Critical`).
- **Resources:** CPU and memory cost rating under adversary load (integer `0` to `10`).
- **CS / CL (Optional):** Conceptual Stability (`0` to `10`) and Change Likelihood (`0` to `10`).
- **Spec (Optional):** What the unit implements. A reference such as `ADR-0004` must match a decision record in `adrDirectory`.
- **Falsified-If:** High and Critical security units **require** an observable falsification criterion sentence explaining under what condition the implementation would be proven flawed. A criterion on a type has to describe the type as a whole; repeating one member's criterion is reported.

### The Human Line

| Line | Meaning | Written by |
|---|---|---|
| `PENDING` | Nobody has recorded a decision | `assurance insert` |
| `EB` | A reviewer signed; the fingerprint is not filled in yet | A human |
| `EB; Fingerprint=4A3BFD…` | A decision bound to one version of the declaration | `generate` completing the line above, the review wizard after an approval, or a human |
| `STALE; Previous=EB@4A3BFD…` | The code moved after the decision | `generate` |

A reviewer can add their own `IP=`, `Security=`, `Resources=`, `CS=` or `CL=` after the alias to disagree with the machine assessment. An alias starts with a letter, has at most 64 characters, and cannot be a placeholder such as `TODO` or `REVIEWED`. Anybody can write a name there. With a [list of reviewers](workflow.md#who-wrote-a-signature), HAIRS asks GitHub who signed the commit that wrote it. Without one, the repository has to make sure that only the reviewer can commit a signature.

---

## Review Notes & Relocation

Review notes represent structured questions, concerns, todos, and observations attached to code:
- **Anchoring:** Notes anchor to exact code fragments rather than fragile line numbers.
- **Relocation States:**
  - `Anchored`: Text found at exact recorded offset.
  - `Moved`: Text moved elsewhere in the file uniquely.
  - `Ambiguous`: Text appears multiple times in new positions.
  - `Orphaned`: Text deleted or completely rewritten.
  - `FileLevel`: The note is about the whole file and has no anchor.
