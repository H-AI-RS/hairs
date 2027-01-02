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
- **Zero Host Coupling:** No UI, terminal emulator, or windowing dependencies. Storage is abstracted through `IHairsStorage` with standard `FileSystemHairsStorage`. A few built-in defaults still come from the original host, such as directory names that the coverage inventory skips. The [roadmap](roadmap.md#5-remove-defaults-from-the-original-host) lists them.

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
- A human approves the rules, the reference catalogs and the verifier by pinning their fingerprints. A change to any of them fails the check until a human approves it again.
- Only a constant assessed `None` or `Low` for security and IP can satisfy the release gate. Enums, GUIDs, handles and every P/Invoke result still need a human review.
- Apart from the installed .NET reference assemblies, the verifier reads only files inside the component root. It does not download anything, run the component's build, or load its assemblies.
- Whatever it cannot evaluate or judge is reported as incomplete, not as passed or failed.
- A contradiction fails the check even if a human has signed the declaration. Correct the code, or approve a corrected reference.

---

## 6. Signatures

A signature says that one person has approved one version of a declaration. Both halves need more than a line of text:
- **The fingerprint is the whole SHA-256 value.** A shorter one stops somebody who searches for other code below an existing signature, but not somebody who prepares two versions in advance and shows the reviewer only the harmless one. That takes far fewer attempts.
- **An older signature is never completed on trust.** The Git history has to show that the code is the one that was signed. Otherwise a person decides again.
- **The commit has to show the decision.** It has to write the alias and the whole fingerprint above that code. What a commit only carries along says nothing about the person who signs it: a copied file, a revert, or a commit of somebody else after a rebase. A merge does not count either, because Git can combine a signature from one branch with code from another one.
- **Taking back counts.** Otherwise, anybody could bring back a signature or a policy that its reviewer replaced long ago.
- **One commit must not stop the check for good.** The history keeps everything, also a file of 300 bytes that keeps the C# parser busy for hours. HAIRS searches old versions as text. It reads the code of one only if an answer depends on it, and not longer than ten seconds.
- **A signature of GitHub itself does not count.** It looks the same whether the reviewer edits a line on the website or a program does it with their token.
- **No answer is no confirmation.** If the history is incomplete or GitHub does not answer, the check fails.
- **HAIRS never sees a token.** It asks with the GitHub CLI, which knows how to log in.

---

## 7. Test Verification Summary

The HAIRS test suite (`tests/Hairs.Tests/`) covers:
1. File review hashing, storage, coverage arithmetic, and note anchoring.
2. Roslyn C# AST scanning, raw literals, multiline directives, and top-level statements.
3. Component discovery, symlink security, and build output exclusions.
4. Consistency rule enforcement (J1 to J7, J9 to J12) and release gating.
5. In-source insertion, dry-running, CRLF/BOM preservation, and rubric pruning.
6. Supply chain asset classification and audit reports.
7. The review wizard, from preparation to repeated finalization.
8. Deterministic and P/Invoke verification, including a comparison with the installed .NET SDK.

[Test counts and what each class covers](implementation.md#test-suite-testshairstests)
