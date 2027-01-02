# HAIRS — Human AI Review System

**HAIRS** is an autonomous, standalone code review and code assurance engineering framework. It provides a formal system for auditing codebases, recording human and AI attestations, tracking content freshness, and enforcing release readiness through deterministic verification gates.

HAIRS stands entirely on its own as a standalone .NET 10 solution (`Hairs.slnx`) with zero dependencies on external editor hosts or platform frameworks.

---

## Why HAIRS?

Modern software development increasingly relies on automation, AI-assisted coding, and contributions from distributed teams.

At the same time, incidents such as the xz Utils backdoor (2024), the event-stream compromise (2018), and the SolarWinds supply-chain attack (2020) have demonstrated how difficult it can be to maintain trust across source code, dependencies, build processes, and software releases.

These incidents were not caused by AI-generated code. However, they highlight broader challenges involving code provenance, review accountability, and release integrity.

HAIRS (Human–AI Review System) is designed to address these challenges through traceable, source-bound human reviews, risk classification, and automated release validation.

Its goal is not to guarantee that software is free of vulnerabilities, but to make review coverage measurable, changes traceable, and release decisions accountable.

> **AI can accelerate development. Human accountability must remain verifiable.**

---

## Highlights & Capabilities

- **Zero Coupling / Pure Standalone:** Owns its solution (`Hairs.slnx`), shared core library (`Hairs`), CLI tool (`Hairs.Cli`), and unit test suite (`Hairs.Tests`).
- **Layered Assurance:**
  - **File Review Engine:** Content-addressed file freshness with SHA-256 hashes (line endings normalized for text, byte for byte for binaries and shell scripts), structured reviewer decisions, and anchored review notes.
  - **Declaration Assurance Gate:** In-source code annotations (`// Hairs-AI:`, `// Hairs-Human:`, `// Hairs-Falsified-If:`) with Roslyn-driven structural fingerprinting, state machines, and release verification gates.
  - **Deterministic Verification:** Opt-in comparison of constants, enums, GUIDs, structs, COM interfaces and P/Invoke declarations with human-approved, fingerprinted references. A contradiction fails the check, and a matching low-risk constant can satisfy the release gate. [Setup and supported scopes](workflow.md#deterministic-verification)
- **Supply Chain Audit:** Review state of workflows, build scripts, package manifests, tool configuration and vendored code. [What is covered](concepts.md#supply-chain-integrity-review)
- **Review Wizard:** A guided, resumable terminal review of a component's declarations, from preparation to signed fingerprints. [How to run it](workflow.md#review-wizard)
- **Strict Verification Standards:** Built with `LangVersion=latest`, `Nullable=enable`, and `TreatWarningsAsErrors=true`.

---

## Solution Structure

```
hairs/
├── Hairs.slnx                  # Standalone solution
├── Directory.Build.props       # LangVersion, Nullable, TreatWarningsAsErrors, version
├── Directory.Packages.props    # Central Package Management (CPM)
├── hairs.config.json           # The assurance configuration HAIRS uses on itself
├── pack.ps1                    # Packs both NuGet packages
├── validate-pinned-winmd.ps1   # Runs the P/Invoke verifier against pinned Windows metadata
├── src/
│   ├── Hairs/                  # Core shared library (Hairs.dll)
│   │   ├── *.cs                # FileReview, ReviewStore, ReviewCoverage, ReviewContentHash
│   │   ├── Storage/            # IHairsStorage, FileSystemHairsStorage, HairsPath
│   │   ├── SupplyChain/        # SupplyChainAuditor, SupplyChainAsset, SupplyChainAuditReport
│   │   ├── Assurance/          # AssuranceUnit, AssuranceAnnotation, AssuranceGenerator, AssuranceChecks
│   │   └── Language/CSharp/    # CSharpAssuranceScanner, CSharpAssuranceFileScanner (Roslyn)
│   └── Hairs.Cli/              # CLI executable & dotnet tool (hairs)
│       ├── Program.cs          # Entry point (coverage, check, list, supply-chain, review wizard, assurance)
│       └── Assurance/          # Assurance commands, review wizard, deterministic and P/Invoke verification
├── tests/
│   ├── Hairs.Tests/            # Unit test suite (xUnit v3)
│   └── fixtures/pinned-winmd/  # Sample component for the P/Invoke verifier
└── *.md                        # Architecture, workflow and roadmap documentation
```

---

## Installation & CLI Usage

### Installing the CLI

`Hairs.Cli` is published to NuGet.org as a preview. With the .NET 10 SDK installed:

```powershell
dotnet tool install --global Hairs.Cli --prerelease
hairs --help
```

### Building

Build the entire solution:

```powershell
dotnet build Hairs.slnx -c Release
```

Run the unit tests:

```powershell
dotnet run --project tests/Hairs.Tests -c Release
```

Some tests compare HAIRS with the installed SDK by starting `dotnet msbuild`, and they take most of the run. A few need [pinned Windows metadata](workflow.md#reproduce-the-pinned-winmd-validation) and are skipped without it.

Every pull request and every push to `main` is built and tested on Linux and Windows by a [workflow](workflow.md#automatic-tests).

### CLI Commands

The CLI executable is `Hairs.Cli.exe` (tool command name `hairs`). All options and exit codes are in the [command reference](workflow.md#7-command-reference).

#### 1. File Review Coverage & Freshness

- **Generate Coverage Report:**
  ```powershell
  hairs coverage --root . --markdown coverage.md --json coverage.json
  ```
- **Check File Freshness against Changed Files:**
  ```powershell
  hairs check --root . --changed changed-files.txt --fail-on-stale
  ```
- **List Every File and Its Review State:**
  ```powershell
  hairs list --root .
  ```

These commands report on review records. The CLI cannot write one yet: [how to record a review](workflow.md#recording-a-review).

#### 2. Supply Chain Integrity Review

Audit repository assets critical to supply chain security (CI/CD workflows, build scripts, CPM package definitions, tool configurations, and third-party code):

- **Audit Supply Chain Assets:**
  ```powershell
  hairs supply-chain --root . --markdown supply-chain.md --json supply-chain.json
  ```
- **Enforce Supply Chain Review Gate in CI (Fail on stale or unreviewed assets):**
  ```powershell
  hairs supply-chain --root . --fail-on-stale --minimum 100
  ```

#### 3. Code Assurance Gate

- **Inspect Current Status:**
  ```powershell
  hairs assurance status --root .
  ```
- **Discover Unannotated Units:**
  ```powershell
  hairs assurance list --root . --json units.json
  ```
- **Insert Machine Assessments:**
  ```powershell
  hairs assurance insert --root . --assessments assessments.json
  ```
- **Prune Obsolete Blocks / Criteria:**
  ```powershell
  hairs assurance prune --root .
  ```
- **Generate Headers, Manifest & Report:**
  ```powershell
  hairs assurance generate --root .
  ```
- **Run Verification Consistency Checks:**
  ```powershell
  hairs assurance check --root .
  ```
- **Draft a Reference Catalog for Windows Constants** ([how it works](workflow.md#draft-the-entries)):
  ```powershell
  hairs assurance draft-catalog --root . --catalog references/windows.json --metadata references/Windows.Win32.winmd --metadata-version 71.0.60-preview
  ```
- **Enforce Release Gate (All relevant units verified):**
  ```powershell
  hairs assurance check --root . --release
  ```
- **Rename Annotations from Before the Split from Broiler:**
  ```powershell
  hairs assurance migrate --root . --dry-run
  ```

#### 4. Review Wizard

Work through a component's declarations one at a time. Each step is its own command, and the review can be stopped and resumed:

```powershell
hairs review wizard --preview
hairs review wizard --prepare
hairs review wizard --review
hairs review wizard --finalize
```

---

## NuGet Packaging & CI/CD Workflow

HAIRS publishes two packages:
- **`Hairs`**: Core shared library for code review, file hashing, and declaration assurance.
- **`Hairs.Cli`**: Standalone .NET CLI tool (`hairs`), packable as a global/local dotnet tool.

### Packaging & Release

The GitHub Actions workflow [`.github/workflows/hairs-nuget.yml`](.github/workflows/hairs-nuget.yml) automates building, testing, packing, and publishing.

- **Manual Trigger (`workflow_dispatch`):**
  Run the workflow manually via GitHub Actions UI / CLI. The `preview_number` defaults to `auto`, which queries NuGet.org and auto-increments to the next preview number (e.g. from `preview.1` to `preview.2`). You can also specify an exact preview number, provide a `version_override`, or check `dry_run`.
- **Local Packaging:**
  Run [`pack.ps1`](pack.ps1) locally:
  ```powershell
  ./pack.ps1 -Preview 1
  ```

---

## Configuration (`hairs.config.json`)

Each component or project opts in by placing a `hairs.config.json` in its directory:

```json
{
  "schema": 1,
  "component": "MyComponent",
  "projects": [
    "src/MyComponent/MyComponent.csproj"
  ],
  "exclude": [
    { "glob": "**/*.g.cs", "reason": "generated code" }
  ],
  "artefacts": {
    "report": "CODE-ASSURANCE.md",
    "humanReview": "HUMAN_REVIEW.md",
    "manifest": "hairs.manifest.json"
  },
  "spdx": {
    "copyright": [ "2026 Contributor Name" ],
    "license": "Apache-2.0"
  }
}
```

The [configuration reference](workflow.md#configuration-reference) lists every property and its default.

---

## In-Source Assurance Format

Above relevant C# declarations (classes, structs, methods, properties), HAIRS records:

```csharp
// Hairs-AI:           Origin=AI; IP=Low; Security=High; Resources=2; Fingerprint=4A3BFD…
// Hairs-Falsified-If: an unauthorized user can read protected memory
// Hairs-Human:        EB; Fingerprint=4A3BFD…
public void Execute(Request request)
{
    // ...
}
```

- `Origin`: `AI`, `Original`, `Specification`, `Derived`, `Ported`, `ThirdParty`.
- `IP`: `None`, `Low`, `Medium`, `High`, `Unknown`.
- `Security`: `None`, `Low`, `Medium`, `High`, `Critical` (`High` and `Critical` require `// Hairs-Falsified-If:`).
- `Resources`: Resource impact rating 0–10.
- `Fingerprint`: SHA-256 of the declaration's tokens, 64 hexadecimal characters (shortened here).
- `// Hairs-Human:`: The human reviewer's signature, bound to the structural fingerprint upon review. HAIRS can [check who wrote it](workflow.md#who-wrote-a-signature).

---

## Detailed Documentation

- [Concepts and Trust Model](concepts.md): Three review layers, evidence types, state machines, and scoring rubric.
- [Workflow and CI](workflow.md): Step-by-step assessment, human signing, and CI release gates.
- [Implementation Map](implementation.md): Complete mapping of types, modules, and architecture in `Hairs`.
- [Findings & Architectural Decisions](findings.md): Resolved differences, clean boundaries, and safety guarantees.
- [Roadmap](roadmap.md): Current state and planned work, with details for the [review wizard](review-wizard-roadmap.md), [deterministic verification](deterministic-verification-roadmap.md) and the [P/Invoke verifier](pinvoke-verifier-roadmap.md).
