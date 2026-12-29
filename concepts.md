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
2. **File Review (`.hairs-review/<path>.review.json`):** Content-addressed decision over an entire source file based on normalized full-text SHA-256 (`sha256-nlf:`).
3. **Declaration Code Assurance (In-source `// Hairs-*`):** Fine-grained unit-level assessment and human review attached directly to code symbols (classes, methods, properties).

A release engineer who also wants to attest the scope and conditions of a release writes that down in a separate document. To keep it at `HUMAN_REVIEW.md`, point `artefacts.humanReview` in `hairs.config.json` at another file. The generated `CODE-ASSURANCE.md` then names the hand-written record and says that it is not counted.

### Deterministic Evidence

A component can also approve a fixed rule once and let HAIRS apply it. Under a [verification policy](workflow.md#deterministic-verification), an exact match with a pinned, human-approved reference counts as release evidence for a literal constant assessed `None` or `Low` for both security and IP. Other checks, such as those on P/Invoke declarations, are reported but do not replace a human review.

---

## Supply Chain Integrity Review

Software supply-chain integrity extends verification beyond application source code into the automation, build recipes, and dependencies that produce software releases.

HAIRS categorizes and audits four distinct supply chain asset classes:

| Asset Type | Target Assets | Vulnerability Vector (Historical Precedent) |
|---|---|---|
| **`BuildPipeline`** | `*.yml` and `*.yaml` under `.github/`; `*.ps1`, `*.sh`, `*.cmd`, `*.bat` outside `tests/`; `Dockerfile*`, `Containerfile*` | Malicious workflow actions, build-script injections (*SolarWinds, xz Utils*) |
| **`PackageManifest`** | `Directory.Packages.props`, `Directory.Build.props`, `Directory.Build.targets`, `*.csproj`, `*.fsproj`, `*.sln`, `*.slnx`, `packages.lock.json`, `package.json`, `package-lock.json`, `Cargo.toml`, `Cargo.lock` | Dependency confusion, malicious version bumps, compromised maintainership (*event-stream*) |
| **`Configuration`** | `hairs.config.json`, `assurance.config.json`, `.gitattributes`, `.gitignore`, `nuget.config`, `global.json` | Silently disabling review gates, weakening verification rules |
| **`ThirdPartyCode`** | Everything in `vendor/` and `third_party/` at the repository root | Backdoored external modules, unvetted imported libraries |

Assets are recognized by path and file name only. A source file whose declarations say `Origin=ThirdParty` is not picked up unless it also sits in one of those two directories.

### Content-Addressed Supply Chain Tracking

All supply chain assets are tracked with the same content-addressed normalized SHA-256 (`sha256-nlf:`) mechanism as source code:
- Stored as human review records under `.hairs-review/<path>.review.json`.
- Any edit to a CI/CD workflow, build script, package version, or tool configuration immediately alters the content hash, transitioning the asset from `Current` to `Stale`.
- `hairs supply-chain --fail-on-stale` exits with code 1 when any asset is unreviewed, modified or flagged, so a pipeline that runs it stops there.

> **Known limitation:** The hash is taken over the file decoded as UTF-8. Bytes that are not valid UTF-8 all decode to the same replacement character, so a vendored binary can change without its hash moving, and its review stays current. Pin binaries another way until this is fixed. See the [roadmap](roadmap.md#1-hash-binary-files-by-their-bytes).

---

## Content Identity and Fingerprinting

### File Content Hash (`sha256-nlf:`)

File reviews compute SHA-256 over normalized content:
- Reads the file as UTF-8 text. Binary files are a [known limitation](#content-addressed-supply-chain-tracking).
- Strips any leading Byte Order Mark (BOM).
- Normalizes all line endings (`\r\n`, `\r`) to standard Unix line feeds (`\n`).
- Retains all other whitespace, comments, and character tokens verbatim.

If a file is edited and later reverted to its exact previous normalized content, HAIRS recognizes that the review is current again without human intervention.

### Unit Structural Fingerprints

Code declarations use 6-character uppercase hexadecimal fingerprints computed by Roslyn AST parsing:
- Hashes meaningful language tokens, identifiers, operators, types, and bodies with SHA-256 and keeps the first six hex characters.
- Token-based: Re-formatting whitespace, adding benign line wraps or editing comments does not alter the fingerprint.
- A type's fingerprint covers its header only, because its members have fingerprints of their own. An enum's covers its members too.
- Directives (`#if`, `#else`, `#endif`) and conditional blocks inside a declaration are tracked, including the branch that is not compiled.
- Acts as a staleness detector: a change to the declaration's tokens produces a different fingerprint and invalidates any prior human signature on that unit.

Six hex characters are 24 bits. That is enough to notice that a unit changed, but it is not a cryptographic commitment: it does not stop someone with commit access who searches for a matching edit.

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
| `HUMAN_APPROVED_PENDING_FINGERPRINT` | Human alias signed, but not yet sealed by generator | **Yes** |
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
// Hairs-AI:           Origin=AI; IP=Low; Security=High; Resources=2; Fingerprint=4A3BFD
// Hairs-Falsified-If: an unauthorized user can read protected memory
// Hairs-Human:        EB; Fingerprint=4A3BFD
```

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
| `EB; Fingerprint=4A3BFD` | A decision bound to one version of the declaration | `generate` completing the line above, the review wizard after an approval, or a human |
| `STALE; Previous=EB@4A3BFD` | The code moved after the decision | `generate` |

A reviewer can add their own `IP=`, `Security=`, `Resources=`, `CS=` or `CL=` after the alias to disagree with the machine assessment. An alias starts with a letter, has at most 64 characters, and cannot be a placeholder such as `TODO` or `REVIEWED`.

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
