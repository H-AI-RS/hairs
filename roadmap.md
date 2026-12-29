# HAIRS Roadmap

This roadmap was inferred in December 2026 from the source, the tests and the existing documents. Every open item names what in the repository it is based on. The order is a proposal, and a maintainer has not confirmed it yet.

Two areas have a roadmap of their own: the [review wizard](review-wizard-roadmap.md) and the [P/Invoke verifier](pinvoke-verifier-roadmap.md).

---

## Where HAIRS Stands

| Area | State |
|---|---|
| File reviews | The library records and evaluates reviews. The CLI reports on them but cannot record one. |
| Supply chain audit | Works as a report and as a gate, for assets recognized by path. Known gaps are listed under item 1. |
| Declaration assurance | Complete: `list`, `insert`, `generate`, `check`, `status`, `prune`, `migrate`. |
| Review wizard | Complete for declarations and piloted on Broiler.Native. |
| Deterministic verification | Literal constants can satisfy the release gate. P/Invoke checks are advisory. |
| Packages | A manually started workflow publishes `Hairs` and `Hairs.Cli` as `0.1.0` previews. |
| HAIRS checked by HAIRS | The gate fails. 285 of 1,055 relevant units are assessed, and none is human-reviewed. |

---

## Done

- **A changed binary makes its review stale.** A file that is not valid UTF-8 is hashed over its bytes, and an asset that cannot be read is reported and fails the gate. Existing reviews of text files stay valid. A review of a file that is not UTF-8 has to be recorded again.
- **The review gates fail in four cases that used to pass.** These are assets still in review, vendored files in directories named like build output, reviewed source files that cannot be read, and line endings that change what a file does. LF and CRLF checkouts of a file still share one hash, except for shell scripts, which are compared byte for byte. [How files are hashed](concepts.md#file-content-hash-sha256-nlf-and-sha256-raw)
- **Pull requests are tested automatically.** A workflow builds HAIRS and runs its tests on Linux and Windows for every pull request and every push to `main`. [How it works](workflow.md#automatic-tests)

---

## Next

### 1. Close the gaps in the supply chain audit

- [ ] Audit build scripts that the repository keeps in directories named like build output, such as `bin/deploy.sh`. Outside vendored code, the auditor skips these directories at any depth. Asking Git which files it tracks would tell the scripts from real build output.
- [ ] Decide whether Dockerfiles are compared byte for byte, like shell scripts. BuildKit keeps the carriage returns in a here-document, so in a Dockerfile converted to CRLF, bash ignores the `set -e` there.
- [ ] Pick up declarations marked `Origin=ThirdParty` or `Origin=Ported`. The comment on `SupplyChainAssetType.ThirdPartyCode` promises this, but only paths are checked.
- [ ] Recognize `vendor/` and `third_party/` below the repository root.
- [ ] Stop marking assets that nobody has reviewed as `STALE` in the report's last column.
- [ ] Sort the assets in the JSON report. Their order follows the file system, so it differs between machines.
- [ ] Decide whether test fixtures count. Four of the 17 assets in this repository are fixtures.

### 2. Get HAIRS through its own gate

`hairs assurance check --root .` reports 1,257 violations. Most exist because the reports, the manifest and many headers were not regenerated after recent changes. `generate` brings the number down to 773: 770 units without an assessment (412 in the CLI, 358 in the library), two type criteria that repeat a member's, and one comment in `CSharpAssuranceScanner.cs` that J5 mistakes for a generated header.

- [ ] Reassess the seven units in `AssuranceChecks`, `AssuranceGenerator` and `AssuranceInsertion` whose code changed after their assessment. Do this first, because `generate` stamps the new fingerprint on the old assessment.
- [ ] Run `generate`, refresh `unannotated.json`, which lists 468 units, and commit the result.
- [ ] Rewrite the two criteria (`AssuranceCandidates`, `AssuranceComponentReport`) and reword the comment, or narrow the J5 rule.
- [ ] Assess the remaining units, then start the human review with the wizard. 172 of the units assessed so far are rated `High`.

### 3. Check every push and pull request

Tests run on their own, but a failing run does not block a merge yet, and HAIRS does not check itself.

- [ ] Require the checks `Tests on Linux` and `Tests on Windows` before a merge. `main` has no branch rules yet.
- [ ] Run `assurance check`, `coverage` and `supply-chain` on HAIRS itself, as information first and as a required check once item 2 is done.
- [ ] Download the pinned Windows metadata so that the 15 test cases that need it are no longer skipped.

### 4. Record file reviews from the CLI

`ReviewStore.WriteAsync` has no caller outside the tests, so the coverage and supply chain gates cannot be satisfied with the CLI alone. This is [milestone 5 of the review wizard](review-wizard-roadmap.md#milestone-5--review-whole-files-and-supply-chain-assets).

### 5. Remove defaults from the original host

- [ ] Make the directories that `coverage`, `check` and `list` skip configurable, and report what was skipped. `SourceInventory` has a fixed list that includes `packages`, `svg/` and `tests/wpt/`.
- [ ] Replace the `Hairs.` name prefix that `SourceInventory` uses to recognize components in nested checkouts. It only fits this repository.
- [ ] Remove the `d:\Broiler` path from `launchSettings.json`.
- [ ] Correct the J6 message. It says that no fingerprint records a directive, but the scanner includes directives inside a declaration.

### 6. Release a stable 0.1.0

- [ ] Pass the release gate on HAIRS itself (item 2).
- [ ] Give the verifier the same fingerprint wherever it is built. See the [P/Invoke verifier roadmap](pinvoke-verifier-roadmap.md#1-make-the-verifier-fingerprint-reproducible).
- [ ] Publish symbol packages, or stop looking for them. `pack.ps1` and the workflow expect `.snupkg` files, but no project produces any.

---

## Open Questions

- Should a passed P/Invoke check ever count toward the release gate, or stay advisory?
- Should HAIRS scan languages other than C#? The scanner interfaces would allow it, but nothing in the repository asks for it yet.
