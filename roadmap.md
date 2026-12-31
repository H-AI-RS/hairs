# HAIRS Roadmap

This roadmap was inferred in December 2026 from the source, the tests and the existing documents. Every open item names what it is based on. The order is a proposal, and a maintainer has not confirmed it yet.

Three areas have a roadmap of their own: the [review wizard](review-wizard-roadmap.md), [deterministic verification](deterministic-verification-roadmap.md) and, as one part of it, the [P/Invoke verifier](pinvoke-verifier-roadmap.md).

---

## Where HAIRS Stands

| Area | State |
|---|---|
| File reviews | The library records and evaluates reviews. The CLI reports on them but cannot record one. |
| Supply chain audit | Works as a report and as a gate, for assets recognized by path and for everything that a verification policy relies on. Known gaps are listed under item 1. |
| Declaration assurance | Complete: `list`, `insert`, `generate`, `check`, `status`, `prune`, `migrate`. |
| Review wizard | Complete for declarations and piloted on Broiler.Native. |
| Deterministic verification | A declaration that contradicts its approved reference fails the check, and so does a policy that cannot be applied. Constants that match can satisfy the release gate. P/Invoke declarations that match still need a signature. |
| Packages | A manually started workflow publishes `Hairs` and `Hairs.Cli` as `0.1.0` previews. |
| HAIRS checked by HAIRS | The gate fails. 285 of 1,297 relevant units are assessed, and none is human-reviewed. |

---

## Done

- **A changed binary makes its review stale.** A file that is not valid UTF-8 is hashed over its bytes, and an asset that cannot be read is reported and fails the gate. Existing reviews of text files stay valid. A review of a file that is not UTF-8 has to be recorded again.
- **The review gates fail in four cases that used to pass.** These are assets still in review, vendored files in directories named like build output, reviewed source files that cannot be read, and line endings that change what a file does. LF and CRLF checkouts of a file still share one hash, except for shell scripts, which are compared byte for byte. [How files are hashed](concepts.md#file-content-hash-sha256-nlf-and-sha256-raw)
- **Pull requests are tested automatically.** A workflow builds HAIRS and runs its tests on Linux and Windows for every pull request and every push to `main`. Both checks have to pass before a merge, unless an admin bypasses the rule. [How it works](workflow.md#automatic-tests)
- **Deterministic results count.** A declaration that contradicts its reference used to pass the release gate if a person had signed it, and a policy that could not be applied switched all checks off without stopping anything. Both now fail the check. The review wizard shows the results, and another spelling of the same value is no longer a failure. This was [step 1 of the deterministic verification roadmap](deterministic-verification-roadmap.md#1-make-every-result-count).
- **Windows constants are compared with the metadata.** So are enums, GUIDs and handles. The catalog has to name each declaration, and `hairs assurance draft-catalog` [writes the entries](workflow.md#draft-the-entries). For the pilot component, it writes 502, and 494 of them match. Together with one entry that a person has to write, they show four wrong values.
- **Changes to excluded files are noticed.** The manifest records the content of the files that the configuration leaves out ([exceptions](workflow.md#configuration-reference)). Components that use `exclude` have to run `hairs assurance generate` once after the update.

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

`hairs assurance check --root .` reports 1,818 violations. Most exist because the reports, the manifest and many headers were not regenerated after recent changes. `generate` brings the number down to 1,015: 1,012 units without an assessment (635 in the CLI, 377 in the library), two type criteria that repeat a member's, and one comment in `CSharpAssuranceScanner.cs` that J5 mistakes for a generated header.

- [ ] Reassess the seven units in `AssuranceChecks`, `AssuranceGenerator` and `AssuranceInsertion` whose code changed after their assessment. Do this first, because `generate` stamps the new fingerprint on the old assessment.
- [ ] Run `generate`, refresh `unannotated.json`, which lists 468 units, and commit the result.
- [ ] Rewrite the two criteria (`AssuranceCandidates`, `AssuranceComponentReport`) and reword the comment, or narrow the J5 rule.
- [ ] Assess the remaining units, then start the human review with the wizard. 172 of the units assessed so far are rated `High`.

### 3. Check every push and pull request

The tests have to pass before a merge, but HAIRS does not check itself yet.

- [ ] Run `assurance check`, `coverage` and `supply-chain` on HAIRS itself, as information first and as a required check once item 2 is done.
- [ ] Download the pinned Windows metadata so that the 31 test cases that need it are no longer skipped.

### 4. Record file reviews from the CLI

`ReviewStore.WriteAsync` has no caller outside the tests, so the coverage and supply chain gates cannot be satisfied with the CLI alone. This is [milestone 5 of the review wizard](review-wizard-roadmap.md#milestone-5--review-whole-files-and-supply-chain-assets).

### 5. Remove defaults from the original host

- [ ] Make the directories that `coverage`, `check` and `list` skip configurable, and report what was skipped. `SourceInventory` has a fixed list that includes `packages`, `svg/` and `tests/wpt/`.
- [ ] Replace the `Hairs.` name prefix that `SourceInventory` uses to recognize components in nested checkouts. It only fits this repository.
- [ ] Remove the `d:\Broiler` path from `launchSettings.json`.
- [ ] Correct the J6 message. It says that no fingerprint records a directive, but the scanner includes directives inside a declaration.

### 6. Verify more without judgement

In Broiler.Native, the pilot component, 723 of 768 falsification criteria name a platform header that the declaration has to match. HAIRS could check most of that. Today it cannot read any of the component's imports, and it does not compare COM interfaces at all. The [deterministic verification roadmap](deterministic-verification-roadmap.md#next) puts the next checks in this order:

1. [Read more from the Windows metadata](deterministic-verification-roadmap.md#2-read-more-from-the-windows-metadata) that is already pinned. Constants, enums and GUIDs are done. COM interfaces, structs, and [imports as people write them](pinvoke-verifier-roadmap.md#3-cover-more-interop-declarations) follow.
2. [Secure the signature](deterministic-verification-roadmap.md#3-secure-the-signature) with a longer fingerprint and a check of who wrote it.
3. [Catch what a review cannot show](deterministic-verification-roadmap.md#4-catch-what-a-review-cannot-show), such as hidden characters and version tags that can move.
4. [Add other sources](deterministic-verification-roadmap.md#5-add-other-sources) for generated files, tables, Linux, Android and ported code.
5. [Take over rules that components enforce themselves](deterministic-verification-roadmap.md#6-take-over-rules-that-components-enforce-themselves), such as public API and forbidden APIs.
6. [Use test results](deterministic-verification-roadmap.md#7-use-test-results).

### 7. Release a stable 0.1.0

- [ ] Pass the release gate on HAIRS itself (item 2).
- [ ] Settle the [longer fingerprint](deterministic-verification-roadmap.md#3-secure-the-signature) first (item 6), because a later change would affect every signature.
- [ ] Give the verifier the same fingerprint wherever it is built. See the [P/Invoke verifier roadmap](pinvoke-verifier-roadmap.md#1-make-the-verifier-fingerprint-reproducible).
- [ ] Publish symbol packages, or stop looking for them. `pack.ps1` and the workflow expect `.snupkg` files, but no project produces any.

---

## Open Questions

- Which deterministic results may replace a signature, and may a check run code? [What depends on it](deterministic-verification-roadmap.md#decisions-to-make)
- Should HAIRS scan languages other than C#? The scanner interfaces would allow it, but nothing in the repository asks for it yet.
