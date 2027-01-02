# HAIRS Implementation and Architecture Map

The HAIRS project is structured as a standalone multi-project solution in `Hairs.slnx`.

All components are written in modern C# (.NET 10, C# 14, `TreatWarningsAsErrors=true`) and strictly isolated under the `Hairs` namespace hierarchy.

---

## Architecture Overview

```
+-----------------------------------------------------------------+
|                            Hairs.Cli                            |
|                    (hairs tool / executable)                    |
+--------------------------------+--------------------------------+
                                 |
                                 v
+-----------------------------------------------------------------+
|                       Hairs (Core Library)                      |
|                                                                 |
|  +----------------------+         +--------------------------+  |
|  |  Hairs.SupplyChain   |         |  Hairs.Language.CSharp   |  |
|  |  Asset Audit         |         |  Roslyn AST Scanning     |  |
|  +----------+-----------+         +------------+-------------+  |
|             |                                  |                |
|             v                                  v                |
|  +----------------------+         +--------------------------+  |
|  |  Hairs               |         |  Hairs.Assurance         |  |
|  |  File Review Engine  |         |  Declaration Gate        |  |
|  +----------+-----------+         +--------------------------+  |
|             |                                                   |
|             v                                                   |
|  +----------------------+                                       |
|  |  Hairs.Storage       |                                       |
|  +----------------------+                                       |
+-----------------------------------------------------------------+
```

Arrows point to what a part depends on. The file review engine and the declaration gate are independent of each other. Within the library, only `Hairs.Language.CSharp` uses Roslyn. The CLI also uses it directly, for migration and deterministic verification.

---

## Module and Type Map

### 1. Storage Abstraction (`Hairs.Storage`)

Decouples all review and assurance disk operations from specific editor harnesses.

| Type | Path | Purpose |
|---|---|---|
| `IHairsStorage` | [IHairsStorage.cs](src/Hairs/Storage/IHairsStorage.cs) | Pure storage contract (read, write, list, stat, delete, rename). |
| `FileSystemHairsStorage` | [FileSystemHairsStorage.cs](src/Hairs/Storage/FileSystemHairsStorage.cs) | Physical file system implementation of storage. |
| `HairsPath` | [HairsPath.cs](src/Hairs/Storage/HairsPath.cs) | Normalizes root-relative paths and rejects ones that leave the root or use a reserved device name. |
| `StorageResult` | [StorageResult.cs](src/Hairs/Storage/StorageResult.cs) | Safe outcome wrapper for atomic storage operations. |
| `StorageCapabilities` | [StorageCapabilities.cs](src/Hairs/Storage/StorageCapabilities.cs) | Flags for what a storage provider supports. |

### 2. File Review Engine (`Hairs`)

Content-addressed verification and note tracking over entire source files.

| Concern | Primary Source | Description |
|---|---|---|
| Review Decisions | [FileReview.cs](src/Hairs/FileReview.cs) | Decisions (`Reviewed`, `Question`, `NeedsChange`, `InReview`, `Unreviewed`). |
| Review Freshness | [ReviewStatus.cs](src/Hairs/ReviewStatus.cs) | Freshness evaluation (`Current`, `Stale`, `NotReviewed`, `Unknown`). |
| Freshness Evaluator | [ReviewStateEvaluator.cs](src/Hairs/ReviewStateEvaluator.cs) | Compares the current content hash with the recorded review hash. |
| Content Hash | [ReviewContentHash.cs](src/Hairs/ReviewContentHash.cs) | Computes `sha256-nlf:` over normalized LF content (stripping BOM) of UTF-8 files, and `sha256-raw:` over the bytes of any other file and of text in which normalizing could hide a change. |
| Review Persistence | [ReviewStore.cs](src/Hairs/ReviewStore.cs) | JSON serialization under `.hairs-review/`. |
| Deterministic JSON | [ReviewJson.cs](src/Hairs/ReviewJson.cs) | Canonical JSON writer without key sorting differences. |
| Anchored Notes | [ReviewNote.cs](src/Hairs/ReviewNote.cs) | Structured questions, concerns, todos, and observations. |
| Note Relocation | [NoteAnchoring.cs](src/Hairs/NoteAnchoring.cs) | Tracks notes across code edits (`Anchored`, `Moved`, `Ambiguous`, `Orphaned`). |
| Coverage Computation | [ReviewCoverage.cs](src/Hairs/ReviewCoverage.cs) | Computes reviewed, stale, and unreviewed metrics across a tree. |
| Revision & Reviewer | [IRevisionProvider.cs](src/Hairs/IRevisionProvider.cs), [GitRevisionProvider.cs](src/Hairs/GitRevisionProvider.cs) | Reads the current commit and the reviewer's name from git, for applications that record reviews. |

The CLI reads review records but does not write them, so `NoteAnchoring` and the revision providers are used only by applications that build on the library.

### 3. Supply Chain Integrity Engine (`Hairs.SupplyChain`)

Audits repository assets critical to software supply chain security and release integrity.

| Type | Path | Purpose |
|---|---|---|
| `SupplyChainAssetType` | [SupplyChainAssetType.cs](src/Hairs/SupplyChain/SupplyChainAssetType.cs) | Categorization (`BuildPipeline`, `PackageManifest`, `Configuration`, `ThirdPartyCode`). |
| `SupplyChainAsset` | [SupplyChainAsset.cs](src/Hairs/SupplyChain/SupplyChainAsset.cs) | Immutable record representing a supply chain asset and its review freshness. |
| `SupplyChainAuditReport` | [SupplyChainAuditReport.cs](src/Hairs/SupplyChain/SupplyChainAuditReport.cs) | Audit results with totals, compliance checks, and Markdown/JSON reporting. |
| `SupplyChainAuditor` | [SupplyChainAuditor.cs](src/Hairs/SupplyChain/SupplyChainAuditor.cs) | Discovers and audits workflows, build scripts, CPM manifests, and configs. |
| `VerificationInputs` | [VerificationInputs.cs](src/Hairs/SupplyChain/VerificationInputs.cs) | Follows a configuration to its verification policy, reference catalogs, and pinned files. |

### 4. Declaration Code Assurance Engine (`Hairs.Assurance`)

In-source annotation parsing, state machines, rubric rules, and artifact generation.

| Concern | Primary Source | Description |
|---|---|---|
| Vocabulary & Constants | [AssuranceVocabulary.cs](src/Hairs/Assurance/AssuranceVocabulary.cs) | Allowed origins, risks, markers (`// Hairs-AI:`, `// Hairs-Human:`). |
| In-Source Annotation | [AssuranceAnnotation.cs](src/Hairs/Assurance/AssuranceAnnotation.cs) | Strict parser and formatter for machine and human annotation blocks. |
| Human Decision Line | [AssuranceHumanLine.cs](src/Hairs/Assurance/AssuranceHumanLine.cs) | Validates the human line, binds signatures to a fingerprint, and refuses invented approvals. |
| Assurance State Machine | [AssuranceUnitState.cs](src/Hairs/Assurance/AssuranceUnitState.cs) | Resolves each unit to one of seven states and decides which of them block a release. |
| Header Banners | [AssuranceBanner.cs](src/Hairs/Assurance/AssuranceBanner.cs) | Formats and validates the 20-dash generated header banner. |
| Header Manipulation | [AssuranceHeader.cs](src/Hairs/Assurance/AssuranceHeader.cs) | Safely detects, strips, and writes generated top-of-file headers. |
| Rubric Rules & Validation | [AssuranceRules.cs](src/Hairs/Assurance/AssuranceRules.cs) | Checks the vocabulary, criterion obligations for High/Critical risk units, and type criteria that only repeat a member's. |
| Component Configuration | [AssuranceComponentConfig.cs](src/Hairs/Assurance/AssuranceComponentConfig.cs) | Parses and validates `hairs.config.json` schema. |
| Artifact Generation | [AssuranceGenerator.cs](src/Hairs/Assurance/AssuranceGenerator.cs) | Plans what every generated header and artifact should contain, without touching the disk. |
| Component Report | [AssuranceComponentReport.cs](src/Hairs/Assurance/AssuranceComponentReport.cs) | Renders `CODE-ASSURANCE.md`. |
| Human Review Record | [AssuranceHumanReviewRecord.cs](src/Hairs/Assurance/AssuranceHumanReviewRecord.cs) | Renders `HUMAN_REVIEW.md`. |
| Manifest | [AssuranceManifest.cs](src/Hairs/Assurance/AssuranceManifest.cs) | Renders `hairs.manifest.json` and compares it with the tree (J7). |
| Excluded Files | [AssuranceManifestExclusions.cs](src/Hairs/Assurance/AssuranceManifestExclusions.cs) | The part of the manifest that records the content of excluded files. |
| Report Context | [AssuranceReportContext.cs](src/Hairs/Assurance/AssuranceReportContext.cs) | Component facts and command names shared by the renderers. |
| Review Claims | [AssuranceReviewClaims.cs](src/Hairs/Assurance/AssuranceReviewClaims.cs) | Finds generated text that claims a review nobody made (J9). |
| Consistency Checks (J1–J7, J9–J11) | [AssuranceChecks.cs](src/Hairs/Assurance/AssuranceChecks.cs) | Rule validator verifying annotations, headers, manifests, and release gates. |
| Assessment Insertion | [AssuranceInsertion.cs](src/Hairs/Assurance/AssuranceInsertion.cs) | Idempotent insertion of machine blocks above AST declarations. |
| Rubric Pruning | [AssurancePruning.cs](src/Hairs/Assurance/AssurancePruning.cs) | Removes obsolete annotations and below-High criteria safely. |
| Unit Classification | [AssuranceCandidates.cs](src/Hairs/Assurance/AssuranceCandidates.cs) | Decides per unit whether it is exempt, annotated, or open for a new block. |
| Corpus & Units | [AssuranceCorpus.cs](src/Hairs/Assurance/AssuranceCorpus.cs), [AssuranceUnit.cs](src/Hairs/Assurance/AssuranceUnit.cs), [AssuranceScannedFile.cs](src/Hairs/Assurance/AssuranceScannedFile.cs) | Plain data for covered files, units, scan results and violations, plus the scanner interfaces. |
| Text Helpers | [AssuranceLines.cs](src/Hairs/Assurance/AssuranceLines.cs), [AssuranceGlob.cs](src/Hairs/Assurance/AssuranceGlob.cs) | A line model that keeps each line's ending, and the glob syntax of `hairs.config.json`. |
| Document Model | [AssuranceDocument.cs](src/Hairs/Assurance/AssuranceDocument.cs) | One file with its units, for editors that approve or withdraw a decision. Not used by the CLI. |

### 5. Roslyn C# Language Scanner (`Hairs.Language.CSharp`)

Syntax-level AST parsing powered by `Microsoft.CodeAnalysis.CSharp`. The scanners do not use a semantic model.

| Concern | Primary Source | Description |
|---|---|---|
| AST Scanner | [CSharpAssuranceScanner.cs](src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs) | Extracts code units, applies the exemption predicate, and computes fingerprints. |
| File Scanner | [CSharpAssuranceFileScanner.cs](src/Hairs/Language/CSharp/CSharpAssuranceFileScanner.cs) | Maps tokens, leading trivia, doc comments, and attributes per file. |
| Component Scanner | [CSharpComponentAssuranceScanner.cs](src/Hairs/Language/CSharp/CSharpComponentAssuranceScanner.cs) | Resolves the nearest `hairs.config.json` for per-project scanning rules, for editors. Not used by the CLI. |

### 6. Standalone CLI Executable (`Hairs.Cli`)

The command-line interface packed as `hairs`.

| Command / Component | Source | Purpose |
|---|---|---|
| Entry Point & Router | [Program.cs](src/Hairs.Cli/Program.cs) | Top-level dispatcher for `coverage`, `check`, `list`, `supply-chain`, `review wizard`, `assurance`. |
| Supply Chain Audit | [Program.cs](src/Hairs.Cli/Program.cs) | Implements `hairs supply-chain` audit and CI gate. |
| Source Inventory | [SourceInventory.cs](src/Hairs.Cli/SourceInventory.cs) | Discovers project sources and collapses nested checkouts. |
| Coverage Reporting | [ReviewReport.cs](src/Hairs.Cli/ReviewReport.cs) | Renders file review coverage in Markdown and JSON. |
| Project Discovery | [ComponentSources.cs](src/Hairs.Cli/Assurance/ComponentSources.cs) | Evaluates MSBuild project files and compiles item sets without MSBuild exe. |
| Corpus Loader | [ComponentCorpus.cs](src/Hairs.Cli/Assurance/ComponentCorpus.cs) | Loads and scans all covered files in a component. |
| Safe File I/O | [AssuranceSourceText.cs](src/Hairs.Cli/Assurance/AssuranceSourceText.cs) | Strict UTF-8 and BOM reader/writer with change verification. |
| Gate Commands | [AssuranceGateCommands.cs](src/Hairs.Cli/Assurance/AssuranceGateCommands.cs) | Implements `assurance generate`, `assurance check`, and `assurance status`. |
| Draft Command | [AssuranceDraftCommand.cs](src/Hairs.Cli/Assurance/AssuranceDraftCommand.cs) | Implements `assurance draft-catalog` and prints what needs a decision first. |
| Prune Command | [AssurancePruneCommand.cs](src/Hairs.Cli/Assurance/AssurancePruneCommand.cs) | Implements `assurance prune`. |
| CLI Router | [AssuranceCommand.cs](src/Hairs.Cli/Assurance/AssuranceCommand.cs) | Parses command-line options, routes assurance commands, and implements `assurance list` and `assurance insert`. |
| Migration | [AssuranceMigrationCommand.cs](src/Hairs.Cli/Assurance/AssuranceMigrationCommand.cs) | Implements `assurance migrate`: the markers of Broiler, and signatures with six characters. |
| Signature History | [SignatureHistory.cs](src/Hairs.Cli/Assurance/SignatureHistory.cs), [Git.cs](src/Hairs.Cli/Assurance/Git.cs) | Reads from the Git history which version somebody signed, and which commit wrote the signature. |
| Reviewers | [ReviewerCheck.cs](src/Hairs.Cli/Assurance/ReviewerCheck.cs), [GitHub.cs](src/Hairs.Cli/Assurance/GitHub.cs) | Asks GitHub whether the reviewer signed that commit, and reports J13. |
| Assurance JSON | [AssuranceJson.cs](src/Hairs.Cli/Assurance/AssuranceJson.cs) | Reads assessments files and writes the JSON reports. |
| Wizard: Prepare | [AssuranceWizardCommand.cs](src/Hairs.Cli/Assurance/AssuranceWizardCommand.cs) | Wizard modes, preview, preparation, and the session file. |
| Wizard: Review | [AssuranceWizardReview.cs](src/Hairs.Cli/Assurance/AssuranceWizardReview.cs) | The interactive loop, decisions, and refreshing changed entries. |
| Wizard: Finalize | [AssuranceWizardFinalize.cs](src/Hairs.Cli/Assurance/AssuranceWizardFinalize.cs) | Signs verified approvals and runs the gates. |

### 7. Deterministic and P/Invoke Verification (`Hairs.Cli.Assurance`)

Runs inside `assurance check`, `assurance status` and the review wizard when `hairs.config.json` names a `verificationPolicy`. It works from local files and never runs the component's build. See the [verification workflow](workflow.md#deterministic-verification).

| Concern | Source | Purpose |
|---|---|---|
| Policy & Evidence | [DeterministicVerification.cs](src/Hairs.Cli/Assurance/DeterministicVerification.cs) | Checks the approved fingerprints, compares each catalog entry, reports J12, and decides which evidence counts for J11. |
| Constants & Native Declarations | [DeclarationFacts.cs](src/Hairs.Cli/Assurance/DeclarationFacts.cs) | Reads what a C# declaration means, and tells a contradiction from a difference that cannot be judged. |
| Output | [AssuranceVerificationOutput.cs](src/Hairs.Cli/Assurance/AssuranceVerificationOutput.cs) | Shows the results in `check`, `status` and the wizard. |
| Named Values | [NamedValue.cs](src/Hairs.Cli/Assurance/NamedValue.cs) | Evaluates constants, enums, and GUIDs or handles made of literals, each on its own. |
| Windows Values | [Win32PInvoke.Constants.cs](src/Hairs.Cli/Assurance/Win32PInvoke.Constants.cs) | Finds a value in the pinned Windows metadata by the place an entry names, and compares names and values. |
| Drafting | [DeterministicVerification.Draft.cs](src/Hairs.Cli/Assurance/DeterministicVerification.Draft.cs), [Win32PInvoke.Places.cs](src/Hairs.Cli/Assurance/Win32PInvoke.Places.cs) | Writes catalog entries, and finds the places in the metadata by name, never by value. |
| Windows Metadata | [Win32PInvoke.cs](src/Hairs.Cli/Assurance/Win32PInvoke.cs) | Opens the pinned files, and finds functions and types in the metadata. |
| Imports | [Win32PInvoke.Functions.cs](src/Hairs.Cli/Assurance/Win32PInvoke.Functions.cs), [Win32PInvoke.Interop.cs](src/Hairs.Cli/Assurance/Win32PInvoke.Interop.cs) | Compares the library, the entry point, the calling convention, the last error, and who releases a handle. |
| Slot Numbers | [Win32PInvoke.Slots.cs](src/Hairs.Cli/Assurance/Win32PInvoke.Slots.cs), [Win32PInvoke.SlotPlaces.cs](src/Hairs.Cli/Assurance/Win32PInvoke.SlotPlaces.cs) | Compares constants and enums with the slots of COM methods, and finds the interface and the method by the names and the comments. |
| COM Interfaces | [Win32PInvoke.Com.cs](src/Hairs.Cli/Assurance/Win32PInvoke.Com.cs) | Compares IDs, bases and methods in their slots, and finds the classes that Windows can call. |
| Structs and Delegates | [Win32PInvoke.Types.cs](src/Hairs.Cli/Assurance/Win32PInvoke.Types.cs) | Compares those with an entry of their own: both forms of a struct, and a delegate with a function, a method or an export. |
| Signatures | [Win32PInvoke.Signatures.cs](src/Hairs.Cli/Assurance/Win32PInvoke.Signatures.cs), [Win32PInvoke.Abi.cs](src/Hairs.Cli/Assurance/Win32PInvoke.Abi.cs), [Win32PInvoke.Callbacks.cs](src/Hairs.Cli/Assurance/Win32PInvoke.Callbacks.cs) | For all of these: reads what .NET makes of a C# type and what Windows expects, and compares results, parameters and functions that Windows calls. |
| Layouts | [Win32PInvoke.Structs.cs](src/Hairs.Cli/Assurance/Win32PInvoke.Structs.cs), [Win32PInvoke.Layout.cs](src/Hairs.Cli/Assurance/Win32PInvoke.Layout.cs) | For all of these: compares sizes, the bytes that each field covers, the names of fields, and what the fields lead to. Reads the covered sources with the compiler. |
| Reference Assemblies | [Win32PInvoke.Framework.cs](src/Hairs.Cli/Assurance/Win32PInvoke.Framework.cs) | Finds the reference pack for the selected target framework. |
| Project Evaluation | [Win32PInvoke.Symbols.cs](src/Hairs.Cli/Assurance/Win32PInvoke.Symbols.cs), [Win32PInvoke.Imports.cs](src/Hairs.Cli/Assurance/Win32PInvoke.Imports.cs), [Win32PInvoke.CompileItems.cs](src/Hairs.Cli/Assurance/Win32PInvoke.CompileItems.cs), [Win32PInvoke.ProjectReferences.cs](src/Hairs.Cli/Assurance/Win32PInvoke.ProjectReferences.cs), [Win32PInvoke.Conditions.cs](src/Hairs.Cli/Assurance/Win32PInvoke.Conditions.cs) | Evaluates MSBuild properties, imports, items, references, and conditions without running MSBuild. |
| Expressions | [Win32PInvoke.PropertyFunctions.cs](src/Hairs.Cli/Assurance/Win32PInvoke.PropertyFunctions.cs), [Win32PInvoke.StringFunctions.cs](src/Hairs.Cli/Assurance/Win32PInvoke.StringFunctions.cs) | MSBuild property functions and string functions. |

---

## Test Suite (`tests/Hairs.Tests/`)

The test suite runs on the xUnit v3 In-Process Runner. In January 2027 it has 488 test methods, which expand to 3,305 test cases. 61 of those cases need the [pinned Windows metadata](workflow.md#reproduce-the-pinned-winmd-validation) and are skipped unless `HAIRS_CLOSEHANDLE_REFERENCE_ROOT` points to it. One more is skipped on Windows, where creating a relative link needs a privilege.

- `ReviewRecordTests`: Decision recording, timestamps, content hash verification.
- `ReviewStoreTests`: Serialization round-tripping, file deletion.
- `ReviewCoverageTests`: Coverage arithmetic and bucket calculations.
- `SupplyChainTests`: Asset classification, the inputs of a verification policy, audit reports, staleness detection, and Markdown/JSON serialization.
- `NoteAnchoringTests`: Relocation of notes across multiline code modifications.
- `AssuranceScannerTests`: Roslyn AST unit extraction and fingerprint reproducibility.
- `AssuranceFileScannerTests`: Line-level mapping of trivia and declarations.
- `AssuranceScannerComponentTests`: Directives, raw strings, CRLF literals, top-level statements.
- `ComponentAssuranceScannerTests`: Per-component configuration isolation.
- `AssuranceRulesTests`: Falsification criteria, vocabulary validation, and risk inheritance.
- `AssuranceConfigTests`: Schema parsing and validation of `hairs.config.json`.
- `AssuranceGeneratorTests`: Deterministic generation of headers, markdown reports, and manifests.
- `AssuranceCheckTests`: Check rules J1 to J7 and J9 to J11.
- `AssuranceDocumentTests`: Editor document model, human approval recording, and line preservation.
- `AssuranceInsertTests`: Idempotent insertion of assessments and CRLF/BOM preservation.
- `AssurancePruneCommandTests`: Safe pruning of obsolete rubric entries.
- `AssuranceDiscoveryTests`: Project evaluation, linked file exclusions, and file discovery.
- `AssuranceGenerateCommandTests`: CLI-level testing of `generate`, `check`, `status`, the record of excluded files, and GitHub actions formatting.
- `AssuranceWizardTests`: Preview, preparation and retry, scripted review, invalidated approvals, and finalization.
- `SignatureMigrationTests`: What a signature with six characters still counts for, and how the Git history completes it, with exchanged code, merges, renamed files, versions that nobody can read, and incomplete histories.
- `ReviewerCheckTests`: Which commits prove that a reviewer wrote a signature, and the ways around it: an alias alone, a forged line that a reviewer only copies, a commit of somebody else, a signature that was taken back, files that no parser can handle, and answers of GitHub.
- `DeterministicVerificationTests`: What counts for a release, what fails the check (J12), what needs a person, and how check, status and the wizard show it.
- `Win32ConstantTests`: Constants, enums, GUIDs and handles compared with Windows metadata, and which of them count for a release.
- `Win32ComInterfaceTests`: COM interfaces compared with Windows metadata: slots, bases, parameters, structs, classes that Windows can call, and what the wizard shows for each method.
- `Win32ImportTests`: Imports compared with Windows metadata: names, options, types, text, arrays, structs, callbacks, processors, and the rules of the source generator and of the runtime.
- `Win32TypeTests`: Structs and delegates with an entry of their own: names of fields, unions, both forms of a struct, functions, methods behind a slot, exports, and which place a draft finds for them.
- `Win32SlotTests`: Constants and enums with the slot numbers of COM methods: wrong numbers, methods with the same name, and which method a draft finds for them.
- `CatalogDraftTests`: Which place `draft-catalog` finds for a name, when it leaves the choice to a person, that values play no part, and that an existing catalog stays as it is.
- `Win32PInvokeTests`: Struct layouts, project evaluation, and the pinned fixture with Windows metadata and documentation.
- `Win32ProjectEvaluationTests`: Comparison of project evaluation with the installed SDK by running `dotnet msbuild`.

`TemporaryComponent`, `AssuranceFixture` and `AssurancePlanning` are shared helpers. `tests/fixtures/pinned-winmd/` is the component that [`validate-pinned-winmd.ps1`](validate-pinned-winmd.ps1) checks.
