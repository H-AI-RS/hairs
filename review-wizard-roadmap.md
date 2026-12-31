# Hairs CLI review wizard roadmap

The wizard guides a reviewer from automated preparation through a human decision to verification of the exact revision reviewed. Broiler.Native is the first pilot. Use its existing declaration assurance configuration as the source of scope and policy.

**Status:** Milestones 1 to 4 are complete. Milestones 5 and 6 are open. They were inferred in December 2026 from the source and the follow-up work noted here, and a maintainer has not confirmed them yet. The commands are described in the [workflow](workflow.md#review-wizard), and the overall plan is in the [roadmap](roadmap.md).

## Milestone 1 — Prepare the review automatically

- Provide `hairs review wizard` as the entry point, with one mode per run: `--preview`, `--prepare`, `--review` or `--finalize`. Show the component, configured projects, output paths and counts of pending, stale and watched units before applying changes.
- Reuse the scanner and the logic behind `assurance list`, `insert` and `generate`. Prepare annotations from supplied or configured assessment input, preserve existing decisions, and leave new units pending. Surface missing assessments as preparation gaps.
- Prepare the configured external-to-source artifacts, `CODE-ASSURANCE.md`, `HUMAN_REVIEW.md` and `hairs.manifest.json`. Keep a resumable session containing the review queue, source identities and baseline fingerprints. Capture the baseline after preparation so it matches what the reviewer sees.
- Pilot against the configured product projects. The references-only All project adds no source units, and the tests project is outside the configured declaration scope. Preserve watched named values and the component's falsification criteria policy. Whole-file and supply-chain review queues follow in milestone 5.

## Milestone 2 — Guide the human review

- Present one declaration at a time with its file and line, source and surrounding context, prepared assessment, and any previous review state. Support opening the file in the reviewer’s editor.
- Let the reviewer approve, record a finding or question, or defer. Capture their alias and notes, persist decisions as they work, and resume at the next unresolved item. Keep findings, questions and deferred items visible in the session summary.
- Bind each draft decision to the source shown. On resume or after editor changes, invalidate affected decisions and return those units to the queue. Require the reviewer to explicitly approve each item.

## Milestone 3 — Verify and fingerprint

- Before writing sign-offs, rescan the configured scope and compare each approved unit with the session baseline using the existing fingerprint semantics. Guard against edits during finalization. Return changed or missing units to the queue for review.
- Apply approved human signatures and generate the review artifacts through the existing assurance pipeline. Ensure generation cannot stamp unrelated signatures outside the wizard session. Keep unresolved items pending and make finalization safe to retry after an interrupted write.
- Run `assurance check` after generation and use `assurance check --release` for the release result. Report what was signed and which remaining items block release. A failed gate leaves the session available to resume.

## Milestone 4 — Pilot acceptance

Use a disposable Broiler.Native checkout. Prepare a review, approve a declaration, record a question on another and resume after exiting. Edit the approved declaration before finalizing and confirm its approval is invalidated. Review the edited declaration and confirm its stored signature matches its current fingerprint. Confirm the outstanding question remains visible, that required pending reviews block release, and that rerunning preparation or finalization preserves fresh decisions without duplicating annotations.

## Milestone 5 — Review whole files and supply-chain assets

- Let the CLI record a file review. It reads the records in `.hairs-review/`, but `ReviewStore.WriteAsync` has no caller outside the tests. `GitIdentity` and `GitRevisionProvider` can already supply the reviewer's name and the commit.
- Offer whole files and supply-chain assets as review queues, using `SourceInventory`, `SupplyChainAuditor` and `ReviewStore`.
- Keep the rules of the declaration wizard. Bind each decision to the content shown, drop it when the content changes, and record only explicit decisions.
- Pass the bytes that were shown to `FileReview.WithDecision`. Binary files are hashed over their bytes, so a decision is bound to exactly what was reviewed.

## Milestone 6 — Make large reviews practical

- Let the reviewer choose what comes first. The queue is ordered by path and line only. The pilot had 846 declarations, and HAIRS itself has 1,055.
- Keep findings and questions beyond the session. They exist only in `.hairs-wizard/session.json`. `ReviewNote` already models questions, concerns and to-dos with an anchor in the code.
- Let the reviewer state their own assessment. The human line supports `IP=`, `Security=`, `Resources=`, `CS=` and `CL=`, but finalization writes only the alias and the fingerprint.
- Accept arguments for the editor. `--editor` takes only a program, so an editor that needs an option to wait, such as `code --wait`, cannot be used directly.
- Start without a mode. The original plan was one interactive entry point, but `hairs review wizard` without a mode is a usage error.
- Show what the deterministic checks found next to the declaration, so that the reviewer can concentrate on the rest. The [deterministic verification roadmap](deterministic-verification-roadmap.md#1-make-every-result-count) tracks this.

## Implementation checklist

### 1. Prepare

- [x] **1.1 Wire the CLI entry point.** Register the proposed command in `Program.cs`. Define help, root resolution, assessment input, and a read-only preview. Reject ambiguous or unsupported component configuration before writing. Keep orchestration in Hairs.CLI and reuse the domain logic in Hairs.
- [x] **1.2 Build the preparation plan.** Reuse the component source loader and assurance scanner to classify fresh, pending, stale, unannotated, exempt and watched units. Sort the queue by repository-relative path and source position. Show why watched and exempt entries are outside the approval queue.
- [x] **1.3 Validate and apply assessments.** Match supplied assessments to the scanned file and declaration, using the fingerprint to reject stale or ambiguous inputs. Report missing assessments by declaration. Plan annotation and artifact writes, validate existing artifact ownership, and reuse the configured report paths. Ensure preparation cannot bind previously unstamped human aliases.
- [x] **1.4 Save the prepared session.** Define a versioned local session format with component and configuration identity, queue entries, declaration locators, baseline fingerprints, decisions and progress. Use atomic session writes and reject an incompatible session with a recovery message. Capture the baseline from a fresh scan after preparation.
- [x] **1.5 Test preparation.** Cover a read-only preview, invalid or missing assessments, preservation of existing sign-offs, deterministic queue ordering and a second preparation run without duplicate annotations.

### 2. Review

- [x] **2.1 Implement the terminal interaction.** Display the current file, line, declaration, assessment and previous review status. Provide approve, finding, question, defer, open-in-editor and save-and-exit actions. Show queue position and remaining counts.
- [x] **2.2 Persist explicit decisions.** Record the reviewer alias, selected outcome, notes and fingerprint shown. Require notes for findings and questions. Persist each action before advancing, and restore the queue on restart. Show unresolved notes in the session summary.
- [x] **2.3 Refresh changed entries.** Rescan when resuming and when returning from the editor. Refresh locations after line shifts. If a declaration changes, disappears or becomes ambiguous, flag its previous decision and require fresh review before it can be signed. Rebuild the queue if the configured scope changes.
- [x] **2.4 Test the reviewer flow.** Exercise the prompts with scripted input. Cover interrupted sessions, retained notes, editor changes, and approval invalidation when a declaration changes.

### 3. Verify and fingerprint

- [x] **3.1 Plan sign-offs from explicit approvals.** Resolve each approved declaration against a fresh scan. Compare its fingerprint with the approved fingerprint and confirm that the review state still permits the planned edit. Report mismatches and return affected items to the queue.
- [x] **3.2 Apply and recover writes.** Reuse the existing source-edit and artifact generation logic. Scope signature binding to verified approvals in the session. Revalidate the expected source immediately before writing and verify the persisted fingerprint afterward. If a write is interrupted, reconcile already-applied sign-offs against the session and regenerate artifacts on retry.
- [x] **3.3 Run gates and report the outcome.** Run the normal assurance check and report the release check separately. Include signed, stale, pending, deferred and unresolved counts and list actionable failures by file and declaration. Preserve progress when a gate fails.
- [x] **3.4 Test finalization.** Cover an edit between approval and signing, an unrelated unstamped alias, an interrupted write followed by a retry, and a second finalization that produces no additional edits.

### 4. Run and document the pilot

- [x] **4.1 Record the starting state.** In a disposable Broiler.Native checkout, record the configured project list, pending and stale counts, watched values and current gate results.
- [x] **4.2 Run the acceptance scenario above.** Compare the resulting diff with the planned changes. Verify that watched values remain covered by the manifest and that generated reports, source signatures and gate output agree.
- [x] **4.3 Publish the workflow.** Update `workflow.md` with the implemented commands, the assessment input format, the session location, and the steps to resume or recover. Track whole-file and supply-chain queues as follow-up work.

### 5. Whole files and supply-chain assets

- [ ] **5.1 Record a file review.** Add a command that writes a decision and optional notes for one file. Require a reviewer, and refuse a file that changed since it was shown.
- [ ] **5.2 Build the queues.** List unreviewed, stale and flagged files and assets with their previous review. Keep them separate from the declaration queue.
- [ ] **5.3 Review and persist.** Reuse the terminal interaction and write each decision to `.hairs-review/` as it is made.
- [ ] **5.4 Test the queues.** Cover edits between display and decision, a revert to reviewed content, binary assets and resuming.

### 6. Large reviews

- [ ] **6.1 Filter and order the queue.** Select by file, project or security rating, and offer `High` and `Critical` units first.
- [ ] **6.2 Export findings and questions.** Write them as review notes anchored to the declaration, so that they survive the session.
- [ ] **6.3 Record the reviewer's assessment.** Offer the optional fields of the human line and check them against the vocabulary.
- [ ] **6.4 Improve the entry point.** Continue at the right step when no mode is given, and accept editor arguments.

## Implementation status

The CLI supports preview, preparation, interactive review and finalization. A disposable Broiler.Native checkout covered 52 files and queued 846 declarations. The pilot saved and resumed an approval and question, refused the approval after a source edit, signed fingerprint 4159F5 after re-review, and retained the question while pending work blocked release. A second finalization recognized the existing signature and wrote zero files.

The baseline covered the core, Windows, Linux, Android and All projects. It had 846 pending units, zero stale units and 723 watched manifest entries. The regular gate passed, and the release gate reported 846 pending reviews. After signing, the regular gate still passed, the release gate reported 845 pending reviews, and all 723 watched entries matched the baseline. The tracked diff covered one source file and its three generated artifacts.

All 16 declaration wizard tasks are complete. Regression tests cover unified preparation and retry after source writes, scripted resume, queue rebuild after configuration changes, approval invalidation after returning from an editor, preservation of unrelated unstamped approvals, and finalization retry. Whole-file and supply-chain queues are milestone 5.
