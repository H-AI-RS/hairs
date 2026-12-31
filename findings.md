# HAIRS Findings, Resolution, and Standalone Design

This document details the architectural decisions made during the evolution of HAIRS into a complete, standalone code assurance project.

---

## 1. Clean Separation from Host Repositories

### The Standalone Mandate
Previously, review tools and code assurance routines were embedded within specific editor harnesses, workspaces, and application shells. This created tight coupling to UI frameworks, proprietary workspaces, and host-specific naming.

### Resolution
HAIRS is now completely standalone:
- **Solution:** Owns `Hairs.slnx` at the project root.
- **Core Library (`Hairs`):** Contains the storage abstraction, review store, coverage engine, assurance state machine, and Roslyn AST scanner.
- **CLI (`Hairs.Cli`):** Executable as `hairs` via `Hairs.Cli.exe` or `dotnet tool run hairs`.
- **Zero Host Coupling:** No UI, terminal emulator, or windowing dependencies. Storage is abstracted through `IHairsStorage` with standard `FileSystemHairsStorage`. A few built-in defaults still come from the original host, such as directory names that the coverage inventory skips. The [roadmap](roadmap.md#6-remove-defaults-from-the-original-host) lists them.

---

## 2. Naming and Identity

All types, namespaces, CLI commands, and annotation tags strictly use **HAIRS**:
- **Namespaces:** `Hairs`, `Hairs.Storage`, `Hairs.SupplyChain`, `Hairs.Assurance`, `Hairs.Language.CSharp`, `Hairs.Cli`, `Hairs.Cli.Assurance`, `Hairs.Tests`.
- **Command:** `hairs` (with subcommands `coverage`, `check`, `list`, `supply-chain`, `review wizard`, `assurance`).
- **Annotations:** `// Hairs-AI:`, `// Hairs-Human:`, `// Hairs-Falsified-If:`.
- **Artifacts:** `hairs.config.json`, `hairs.manifest.json`, `CODE-ASSURANCE.md`, `HUMAN_REVIEW.md`.
- **Banner:** `// HAIRS Code Assurance` with matching 20-character underline rule `// --------------------`.
- **Migration:** `hairs assurance migrate` renames the `// Broiler-*` markers that annotations used before the split.

---

## 3. Formatting and Header Alignment

`HAIRS Code Assurance` is 20 characters long. HAIRS aligns the underline rule to 20 dashes (`// --------------------`) with clean generated headers and reports.

---

## 4. Review Wizard Safety

The wizard changes source files on a reviewer's behalf, so it follows these rules:
- It signs only approvals recorded in its own session. An alias that someone typed by hand stays unbound.
- Each decision belongs to the fingerprint that was on screen. If the declaration changes, the decision is dropped and the unit returns to the queue.
- A signature is scanned back from the edited text before the file is written. Files are replaced atomically, and only if they have not changed on disk since they were read.
- Finalization can be repeated. Signatures already in place are recognized and not written again.

---

## 5. Deterministic Verification Boundaries

Deterministic checks add evidence without widening what automation may decide:
- A human approves the rules, the reference catalog and the verifier by pinning their fingerprints. A change to any of them switches all checks off until a human approves it again.
- Only a literal constant assessed `None` or `Low` for security and IP can satisfy the release gate. Every P/Invoke result still needs a human review.
- Apart from the installed .NET reference assemblies, the verifier reads only files inside the component root. It does not download anything, run the component's build, or load its assemblies.
- Whatever it cannot evaluate is reported as incomplete, not as passed.
- The checks inform the human review but do not overrule it yet: a failed or skipped check does not stop a release if the declaration is signed. The [roadmap](deterministic-verification-roadmap.md#1-make-every-result-count) starts there.

---

## 6. Test Verification Summary

The HAIRS test suite (`tests/Hairs.Tests/`) covers:
1. File review hashing, storage, coverage arithmetic, and note anchoring.
2. Roslyn C# AST scanning, raw literals, multiline directives, and top-level statements.
3. Component discovery, symlink security, and build output exclusions.
4. Consistency rule enforcement (J1 to J7, J9 to J11) and release gating.
5. In-source insertion, dry-running, CRLF/BOM preservation, and rubric pruning.
6. Supply chain asset classification and audit reports.
7. The review wizard, from preparation to repeated finalization.
8. Deterministic and P/Invoke verification, including a comparison with the installed .NET SDK.

[Test counts and what each class covers](implementation.md#test-suite-testshairstests)
