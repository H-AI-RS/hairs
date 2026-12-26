# Human Review: Hairs

GENERATED - DO NOT EDIT MANUALLY. Regenerate with
`hairs assurance generate --root .`, which rewrites this file,
`CODE-ASSURANCE.md`, `hairs.manifest.json` and every generated source header from the
product tree.

> **Status: PENDING.** Human-reviewed: 0 of 753 relevant units. `hairs assurance check --root . --release`
> fails while any relevant unit is without a decision bound to its current fingerprint.

## 1. How To Use This File

Read it; do not edit it. A decision about a code unit is the `// Hairs-Human:` line on that
unit's declaration, and every table below is read out of those lines. There is nothing here
to fill in and nothing here to leave blank.

## 2. How A Review Is Recorded

In one place: the `// Hairs-Human:` line of the assurance annotation that sits on the
declaration being read. Nothing in this file is edited by hand, no second document carries a
per-item checklist, and no list of permitted aliases exists to be added to.

```csharp
// Hairs-AI:           Origin=AI; IP=Low; Security=High; Resources=2; Fingerprint=4A3BFD
// Hairs-Falsified-If: a negative value reaches the running total
// Hairs-Human:        PENDING
```

The last line has four shapes. A human writes three of them; the generator writes the fourth
and may never invent an alias, which the check asserts in both directions.

| Line | Meaning |
|---|---|
| `PENDING` | Nobody has recorded a decision for this unit. The generator leaves it exactly as it stands. |
| `<alias>` | A human states their own alias and leaves the machine field to the generator, which fills it with the declaration's fingerprint at the next run. |
| `<alias>; Fingerprint=<six hex>` | A decision bound to one exact version of one declaration. |
| `STALE; Previous=<alias>@<fingerprint>` | Written by the generator when the code moved after a decision. Only a human clears it, by stating their alias again. |

A human may state their own `IP=`, `Security=`, `Resources=`, `CS=` and `CL=` assessment beside their alias,
which is how a reader disagrees with the machine assessment on the line above: an assessment is
a comment and moves no fingerprint, so there is nowhere else to say it.

**No branch, commit or tag is recorded in this file.** Each decision names the fingerprint of
the declaration it was made against, and the state machine compares that value with the
declaration as it now stands. A commit says a tree moved; a fingerprint says whether this unit
did, which is the narrower and the more useful of the two.

## 3. Summary

| Metric | Value |
|---|---:|
| Files scanned | 57 |
| Code units | 971 |
| Relevant | 753 |
| Exempt | 218 |
| Assessed | 285 of 753 (38%) |
| Human reviewed | 0 of 753 (0%) |
| Unverified | 753 |
| Aliases naming a decision | 0 |

## 4. Review States

One row per state of the machine that reads the two lines. The states are computed from the
annotations and the current fingerprints; nothing stores them.

| State | Units |
|---|---:|
| NEW | 468 |
| AI_ASSESSED | 0 |
| HUMAN_PENDING | 285 |
| HUMAN_APPROVED_PENDING_FINGERPRINT | 0 |
| VERIFIED | 0 |
| STALE | 0 |
| EXEMPT | 218 |

## 5. Aliases In The Tree

No alias appears on a human line anywhere in the product tree. Nobody has recorded a
decision about any unit of this component.

## 6. Coverage By File

One row per covered file, carrying that file's generated header. `Unverified` counts the
relevant units in a state that blocks a release.

| File | Units | Relevant | Exempt | Unverified | IP risk | Security risk | Criteria |
|---|---:|---:|---:|---:|---|---|---:|
| `src/Hairs.Cli/Assurance/AssuranceCommand.cs` | 35 | 35 | 0 | 35 | not assessed | not assessed | 0/0 |
| `src/Hairs.Cli/Assurance/AssuranceGateCommands.cs` | 15 | 15 | 0 | 15 | not assessed | not assessed | 0/0 |
| `src/Hairs.Cli/Assurance/AssuranceJson.cs` | 19 | 19 | 0 | 19 | not assessed | not assessed | 0/0 |
| `src/Hairs.Cli/Assurance/AssurancePruneCommand.cs` | 6 | 6 | 0 | 6 | not assessed | not assessed | 0/0 |
| `src/Hairs.Cli/Assurance/AssuranceSourceText.cs` | 12 | 8 | 4 | 8 | not assessed | not assessed | 0/0 |
| `src/Hairs.Cli/Assurance/ComponentCorpus.cs` | 14 | 8 | 6 | 8 | not assessed | not assessed | 0/0 |
| `src/Hairs.Cli/Assurance/ComponentSources.cs` | 31 | 31 | 0 | 31 | not assessed | not assessed | 0/0 |
| `src/Hairs.Cli/Program.cs` | 2 | 2 | 0 | 2 | not assessed | not assessed | 0/0 |
| `src/Hairs.Cli/ReviewReport.cs` | 8 | 8 | 0 | 8 | not assessed | not assessed | 0/0 |
| `src/Hairs.Cli/SourceInventory.cs` | 11 | 7 | 4 | 7 | not assessed | not assessed | 0/0 |
| `src/Hairs/Assurance/AssuranceAnnotation.cs` | 34 | 26 | 8 | 26 | not assessed | not assessed | 0/0 |
| `src/Hairs/Assurance/AssuranceBanner.cs` | 22 | 21 | 1 | 21 | not assessed | not assessed | 0/0 |
| `src/Hairs/Assurance/AssuranceCandidates.cs` | 24 | 14 | 10 | 14 | Low | High | 7/4 |
| `src/Hairs/Assurance/AssuranceChecks.cs` | 15 | 15 | 0 | 15 | Low | High | 14/12 |
| `src/Hairs/Assurance/AssuranceComponentConfig.cs` | 66 | 35 | 31 | 35 | not assessed | not assessed | 0/0 |
| `src/Hairs/Assurance/AssuranceComponentReport.cs` | 5 | 5 | 0 | 5 | Low | Medium | 3/0 |
| `src/Hairs/Assurance/AssuranceCorpus.cs` | 16 | 8 | 8 | 8 | None | High | 2/2 |
| `src/Hairs/Assurance/AssuranceDocument.cs` | 37 | 24 | 13 | 24 | Low | High | 22/13 |
| `src/Hairs/Assurance/AssuranceGenerator.cs` | 24 | 20 | 4 | 20 | Low | High | 17/14 |
| `src/Hairs/Assurance/AssuranceGlob.cs` | 9 | 5 | 4 | 5 | not assessed | not assessed | 0/0 |
| `src/Hairs/Assurance/AssuranceHeader.cs` | 20 | 20 | 0 | 20 | Low | High | 20/15 |
| `src/Hairs/Assurance/AssuranceHumanLine.cs` | 11 | 11 | 0 | 11 | not assessed | not assessed | 0/0 |
| `src/Hairs/Assurance/AssuranceHumanReviewRecord.cs` | 14 | 14 | 0 | 14 | Low | Medium | 11/0 |
| `src/Hairs/Assurance/AssuranceInsertion.cs` | 30 | 17 | 13 | 17 | Low | High | 15/8 |
| `src/Hairs/Assurance/AssuranceLines.cs` | 14 | 11 | 3 | 11 | not assessed | not assessed | 0/0 |
| `src/Hairs/Assurance/AssuranceManifest.cs` | 21 | 21 | 0 | 21 | Low | High | 15/10 |
| `src/Hairs/Assurance/AssurancePruning.cs` | 13 | 11 | 2 | 11 | Low | High | 6/6 |
| `src/Hairs/Assurance/AssuranceReportContext.cs` | 13 | 10 | 3 | 10 | Low | Low | 7/0 |
| `src/Hairs/Assurance/AssuranceReviewClaims.cs` | 9 | 9 | 0 | 9 | Low | High | 7/7 |
| `src/Hairs/Assurance/AssuranceRules.cs` | 16 | 15 | 1 | 15 | Low | High | 15/13 |
| `src/Hairs/Assurance/AssuranceScannedFile.cs` | 7 | 6 | 1 | 6 | not assessed | not assessed | 0/0 |
| `src/Hairs/Assurance/AssuranceUnit.cs` | 19 | 7 | 12 | 7 | not assessed | not assessed | 0/0 |
| `src/Hairs/Assurance/AssuranceUnitState.cs` | 14 | 6 | 8 | 6 | not assessed | not assessed | 0/0 |
| `src/Hairs/Assurance/AssuranceVocabulary.cs` | 35 | 35 | 0 | 35 | not assessed | not assessed | 0/0 |
| `src/Hairs/FileReview.cs` | 18 | 10 | 8 | 10 | not assessed | not assessed | 0/0 |
| `src/Hairs/GitRevisionProvider.cs` | 10 | 9 | 1 | 9 | not assessed | not assessed | 0/0 |
| `src/Hairs/IRevisionProvider.cs` | 5 | 4 | 1 | 4 | not assessed | not assessed | 0/0 |
| `src/Hairs/Language/CSharp/CSharpAssuranceFileScanner.cs` | 15 | 12 | 3 | 12 | Low | High | 12/9 |
| `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` | 75 | 62 | 13 | 62 | Low | High | 61/50 |
| `src/Hairs/Language/CSharp/CSharpComponentAssuranceScanner.cs` | 14 | 10 | 4 | 10 | Low | High | 9/9 |
| `src/Hairs/NoteAnchoring.cs` | 6 | 6 | 0 | 6 | not assessed | not assessed | 0/0 |
| `src/Hairs/ReviewContentHash.cs` | 7 | 7 | 0 | 7 | not assessed | not assessed | 0/0 |
| `src/Hairs/ReviewCoverage.cs` | 12 | 12 | 0 | 12 | not assessed | not assessed | 0/0 |
| `src/Hairs/ReviewJson.cs` | 15 | 15 | 0 | 15 | not assessed | not assessed | 0/0 |
| `src/Hairs/ReviewNote.cs` | 27 | 11 | 16 | 11 | not assessed | not assessed | 0/0 |
| `src/Hairs/ReviewStateEvaluator.cs` | 3 | 3 | 0 | 3 | not assessed | not assessed | 0/0 |
| `src/Hairs/ReviewStatus.cs` | 17 | 8 | 9 | 8 | not assessed | not assessed | 0/0 |
| `src/Hairs/ReviewStore.cs` | 14 | 13 | 1 | 13 | not assessed | not assessed | 0/0 |
| `src/Hairs/Storage/FileSystemHairsStorage.cs` | 19 | 16 | 3 | 16 | not assessed | not assessed | 0/0 |
| `src/Hairs/Storage/HairsPath.cs` | 5 | 5 | 0 | 5 | not assessed | not assessed | 0/0 |
| `src/Hairs/Storage/IHairsStorage.cs` | 9 | 7 | 2 | 7 | not assessed | not assessed | 0/0 |
| `src/Hairs/Storage/StorageCapabilities.cs` | 10 | 1 | 9 | 1 | not assessed | not assessed | 0/0 |
| `src/Hairs/Storage/StorageResult.cs` | 17 | 10 | 7 | 10 | not assessed | not assessed | 0/0 |
| `src/Hairs/SupplyChain/SupplyChainAsset.cs` | 4 | 4 | 0 | 4 | not assessed | not assessed | 0/0 |
| `src/Hairs/SupplyChain/SupplyChainAssetType.cs` | 5 | 1 | 4 | 1 | not assessed | not assessed | 0/0 |
| `src/Hairs/SupplyChain/SupplyChainAuditReport.cs` | 13 | 12 | 1 | 12 | not assessed | not assessed | 0/0 |
| `src/Hairs/SupplyChain/SupplyChainAuditor.cs` | 10 | 10 | 0 | 10 | not assessed | not assessed | 0/0 |

## 7. Decisions Recorded

No unit in this component carries a decision on its human line. Every one of them reads
`PENDING`.

## 8. Decisions The Code Has Outrun

No unit carries a decision that the code has since moved past.

## 9. Where A Decision Is Required First

The units at the top of the security vocabulary, with the observation that would show each
one wrong and the human line it carries. The set is read from the assessments rather than
written out, so a unit that becomes `High` joins it at the next generation.

- `Hairs.Assurance.AssuranceCandidates` in `src/Hairs/Assurance/AssuranceCandidates.cs` - Security=High, Spec=none cited, `19D2C6`, PENDING
  - Falsified if: a unit's state is resolved against the fingerprint or block of another unit in the same file, so a changed method stops blocking release under its neighbour's block
- `Hairs.Assurance.AssuranceCandidates.None` in `src/Hairs/Assurance/AssuranceCandidates.cs` - Security=High, Spec=none cited, `E3A72F`, PENDING
  - Falsified if: another reason constant carries the same text, so a unit with a malformed or half block is marked insertable
- `Hairs.Assurance.AssuranceCandidates.Classify(AssuranceLines, AssuranceScannedFile)` in `src/Hairs/Assurance/AssuranceCandidates.cs` - Security=High, Spec=none cited, `B22316`, PENDING
  - Falsified if: a unit's state is resolved against the fingerprint or block of another unit in the same file, so a changed method stops blocking release under its neighbour's block
- `Hairs.Assurance.AssuranceCandidates.ReasonFor(AssuranceFileUnit, AssuranceCandidate, AssuranceScannedFile, bool)` in `src/Hairs/Assurance/AssuranceCandidates.cs` - Security=High, Spec=none cited, `42E451`, PENDING
  - Falsified if: a unit whose leading trivia holds a stray human line with no machine line above it is reported insertable
- `Hairs.Assurance.AssuranceChecks` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, Spec=none cited, `896DF1`, PENDING
  - Falsified if: a covered file whose annotation blocks or generated header differ from what generate would write passes Run with no violation
- `Hairs.Assurance.AssuranceChecks.Run(AssurancePlan, AssuranceComponentConfig, AssuranceCheckOptions)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, Spec=none cited, `BFB66A`, PENDING
  - Falsified if: a relevant unit that carries no block in an indexable covered file produces no J1 violation
- `Hairs.Assurance.AssuranceChecks.MissingCriteria(IEnumerable<AssuranceCorpusUnit>)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, Spec=none cited, `293283`, PENDING
  - Falsified if: a unit assessed Critical with no criterion line is absent from the returned messages
- `Hairs.Assurance.AssuranceChecks.MissingCriteriaOf(IEnumerable<AssuranceCorpusUnit>)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, Spec=none cited, `24C868`, PENDING
  - Falsified if: a block that is not an exemption and assesses security as High with no criterion line is not yielded
- `Hairs.Assurance.AssuranceChecks.CriteriaBelowHighOf(IEnumerable<AssuranceCorpusUnit>)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, Spec=none cited, `4BF82B`, PENDING
  - Falsified if: a block assessed Medium that carries a criterion line is not yielded, so a component that refuses one passes the check
- `Hairs.Assurance.AssuranceChecks.Orphans(AssurancePlannedFile)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, Spec=none cited, `306FF8`, PENDING
  - Falsified if: a criterion comment that stands under no attached AI line produces no J2 violation
- `Hairs.Assurance.AssuranceChecks.SpecViolations(IEnumerable<AssuranceCorpusUnit>, IReadOnlySet<string>, string)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, Spec=none cited, `4AAEE2`, PENDING
  - Falsified if: a Spec citation of ADR-0042 when the records hold no 0042 produces no J2 violation
- `Hairs.Assurance.AssuranceChecks.FingerprintViolations(IEnumerable<AssuranceCorpusUnit>)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, Spec=none cited, `ABAE2C`, PENDING
  - Falsified if: a block whose recorded fingerprint differs from the one the unit's current tokens compute produces no J3 violation
- `Hairs.Assurance.AssuranceChecks.InventedApprovals(AssurancePlan)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, Spec=none cited, `AB77B2`, PENDING
  - Falsified if: an alias that a generated artefact prints on a human line, and no human line in the source files carries, produces no J4 violation
- `Hairs.Assurance.AssuranceChecks.StaleArtefacts(AssurancePlan, bool)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, Spec=none cited, `329817`, PENDING
  - Falsified if: with sources-only off, a report or manifest whose text differs from what the generator would write produces no J5 violation
- `Hairs.Assurance.AssuranceChecks.ReviewClaims(AssurancePlan, bool)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, Spec=none cited, `DAAAF2`, PENDING
  - Falsified if: with sources-only on, a review claim written into the manifest comment on disk produces no J9 violation
- `Hairs.Assurance.AssuranceChecks.Unresolved(AssurancePlan)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, Spec=none cited, `74A884`, PENDING
  - Falsified if: with the release option on, a relevant unit left in a state that blocks a release produces no J11 violation
- `Hairs.Assurance.AssuranceCorpusUnit` in `src/Hairs/Assurance/AssuranceCorpus.cs` - Security=High, Spec=none cited, `492720`, PENDING
  - Falsified if: a candidate the exemption predicate does not exempt reads as not relevant, so the J1 and J11 rules skip it
- `Hairs.Assurance.AssuranceCorpusUnit.IsRelevant` in `src/Hairs/Assurance/AssuranceCorpus.cs` - Security=High, Spec=none cited, `DC666B`, PENDING
  - Falsified if: a candidate the exemption predicate does not exempt reads as not relevant, so the J1 and J11 rules skip it
- `Hairs.Assurance.AssuranceDocument` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, Spec=none cited, `59E35A`, PENDING
  - Falsified if: signing a unit writes a body carrying a fingerprint part that the unit's human line did not already hold
- `Hairs.Assurance.AssuranceDocument.AssuranceDocument(AssuranceLines, IReadOnlyList<AssuranceUnit>, int, IAssuranceUnitScanner?, string)` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, Spec=none cited, `112B63`, PENDING
  - Falsified if: a document constructed with a null scanner reports HasUnitScanner true
- `Hairs.Assurance.AssuranceDocument.Read(string, IAssuranceUnitScanner?, string)` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, Spec=none cited, `EB72F1`, PENDING
  - Falsified if: Read with no scanner yields a Summary or sets BannerIsReproducible true
- `Hairs.Assurance.AssuranceDocument.ApprovalBody(AssuranceUnit, string)` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, Spec=none cited, `7D6D15`, PENDING
  - Falsified if: for a unit whose line names a different alias beside a fingerprint part, the returned body still carries a fingerprint part
- `Hairs.Assurance.AssuranceDocument.Approve(AssuranceUnit, string)` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, Spec=none cited, `D1F2FB`, PENDING
  - Falsified if: signing an exempt unit, or signing with a placeholder name such as TODO, returns Applied
- `Hairs.Assurance.AssuranceDocument.Withdraw(AssuranceUnit)` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, Spec=none cited, `C57ABC`, PENDING
  - Falsified if: Withdraw leaves a name or a fingerprint part on the human line instead of the bare pending word
- `Hairs.Assurance.AssuranceDocument.Rewrite(AssuranceUnit, AssuranceAnnotation, string, string)` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, Spec=none cited, `614506`, PENDING
  - Falsified if: a rewrite changes a line other than the annotation's human line and the header's own lines
- `Hairs.Assurance.AssuranceDocument.RecountBanner()` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, Spec=none cited, `6D4DDE`, PENDING
  - Falsified if: header lines are replaced in a document whose header did not reproduce when it was read
- `Hairs.Assurance.AssuranceDocument.Summarize()` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, Spec=none cited, `707900`, PENDING
  - Falsified if: a unit whose criterion line is present but empty is left out of the Criteria count that AssuranceSummary.Of includes it in
- `Hairs.Assurance.AssuranceDocument.ReproducesBanner(AssuranceSummary)` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, Spec=none cited, `08F3BE`, PENDING
  - Falsified if: a header that differs from the rendered block in one row, or carries a second copyright line, is reported as reproduced
- `Hairs.Assurance.AssuranceDocument.FromScanner(AssuranceLines, IAssuranceUnitScanner, string, string)` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, Spec=none cited, `75DC54`, PENDING
  - Falsified if: a unit whose block is an exemption line is returned with IsExempt false
- `Hairs.Assurance.AssuranceDocument.FromAnnotations(AssuranceLines)` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, Spec=none cited, `63D0DF`, PENDING
  - Falsified if: a machine line with no human line under it, directly or after one criterion line, is returned as a unit
- `Hairs.Assurance.AssuranceDocument.AnnotationAbove(AssuranceLines, int)` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, Spec=none cited, `65ECB4`, PENDING
  - Falsified if: a block separated from the declaration by an attribute line that is not the declaration's own, such as an assembly attribute, is attached to that declaration
- `Hairs.Assurance.AssuranceArtefact` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, Spec=none cited, `C97211`, PENDING
  - Falsified if: an artefact that does not exist on disk reports IsCurrent true
- `Hairs.Assurance.AssuranceArtefact.IsCurrent` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, Spec=none cited, `3794DB`, PENDING
  - Falsified if: an artefact whose text on disk differs from the desired text only in its line endings reports IsCurrent true
- `Hairs.Assurance.AssurancePlan` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, Spec=none cited, `938B0D`, PENDING
  - Falsified if: a plan with a refused file lists that file among Changes
- `Hairs.Assurance.AssurancePlan.Changes` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, Spec=none cited, `3E9313`, PENDING
  - Falsified if: an artefact whose text on disk differs from its desired text is left out of Changes
- `Hairs.Assurance.AssuranceGenerator` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, Spec=none cited, `049625`, PENDING
  - Falsified if: Plan gives a file a desired text whose human line names an alias the line as read did not carry
- `Hairs.Assurance.AssuranceGenerator.GeneratedNotice` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, Spec=none cited, `D36857`, PENDING
  - Falsified if: the notice is not how the report, record and manifest renderers open their text, so a regenerated artefact reads as hand-written to IsGenerated
- `Hairs.Assurance.AssuranceGenerator.Plan(AssuranceCorpus, IAssuranceFileScanner, AssuranceComponentConfig)` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, Spec=none cited, `1558C3`, PENDING
  - Falsified if: a plan in which a file was refused carries for that file a desired text other than the text as read
- `Hairs.Assurance.AssuranceGenerator.IsGenerated(string)` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, Spec=none cited, `25C109`, PENDING
  - Falsified if: a text whose only notice line is its eleventh line is reported as generated
- `Hairs.Assurance.AssuranceGenerator.Artefact(AssuranceCorpus, string, AssuranceArtefactKind, string)` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, Spec=none cited, `CF0CB4`, PENDING
  - Falsified if: a component artefact absent from the corpus is built with Exists true, or with the desired text as its current text
- `Hairs.Assurance.AssuranceGenerator.PlanFile(AssuranceSource, IAssuranceFileScanner, AssuranceComponentConfig, List<AssuranceViolation>)` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, Spec=none cited, `50FC57`, PENDING
  - Falsified if: a file whose code units or file fingerprint differ between the text as read and the desired text is planned with that desired text instead of refused
- `Hairs.Assurance.AssuranceGenerator.Refresh(string, IReadOnlyList<AssuranceCorpusUnit>, List<AssuranceViolation>)` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, Spec=none cited, `FF9BF1`, PENDING
  - Falsified if: a file with a human line that Refreshed or RefuseInventedApproval refuses comes back as text instead of null
- `Hairs.Assurance.AssuranceGenerator.RefreshedFields(AssuranceAnnotation, string)` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, Spec=none cited, `C74CFD`, PENDING
  - Falsified if: a machine line with no fingerprint field comes back with one added
- `Hairs.Assurance.AssuranceGenerator.Units(AssuranceSource, AssuranceLines, AssuranceScannedFile)` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, Spec=none cited, `57D97E`, PENDING
  - Falsified if: a returned unit carries a file path or assembly other than the source's
- `Hairs.Assurance.AssuranceGenerator.ChangedCode(AssuranceScannedFile, AssuranceScannedFile, AssuranceLines)` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, Spec=none cited, `EE73F6`, PENDING
  - Falsified if: two scans whose units match in name and fingerprint but differ in exemption return null
- `Hairs.Assurance.AssuranceHeader` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, Spec=none cited, `6ED41D`, PENDING
  - Falsified if: Strip deletes a copyright line that the configuration does not state for the file without returning a refusal
- `Hairs.Assurance.AssuranceHeader.NormalizedRowLabels` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, Spec=none cited, `4415CB`, PENDING
  - Falsified if: a normalized label keeps its trailing colon or its upper case, so a comment opening 'relevant units : 3' below the header is not reported
- `Hairs.Assurance.AssuranceHeader.StrictVocabulary` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, Spec=none cited, `3D36BB`, PENDING
  - Falsified if: a term holds an upper-case letter, so IsSummaryComment, which compares terms ordinally against lower-cased text, never matches it
- `Hairs.Assurance.AssuranceHeader.NarrowOpenings` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, Spec=none cited, `AA4C2E`, PENDING
  - Falsified if: an opening keeps the leading slashes and space of the banner or the marker, so a line whose comment body opens with the banner text is not accepted by IsSummaryLine
- `Hairs.Assurance.AssuranceHeader.IsSummaryLine(string, AssuranceForgeryVocabulary)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, Spec=none cited, `35AD38`, PENDING
  - Falsified if: under the narrow vocabulary a '//' line whose body opens with 'unverified:' in lower case is not accepted as a summary line
- `Hairs.Assurance.AssuranceHeader.BannerCount(string)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, Spec=none cited, `25B548`, PENDING
  - Falsified if: an indented or lower-case copy of the banner line is not counted
- `Hairs.Assurance.AssuranceHeader.DuplicateBanners(string, string)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, Spec=none cited, `9E099B`, PENDING
  - Falsified if: a text carrying two banner lines returns null
- `Hairs.Assurance.AssuranceHeader.IsSummaryComment(string, AssuranceForgeryVocabulary)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, Spec=none cited, `3A1280`, PENDING
  - Falsified if: a comment 'Relevant-Units : 3', with a hyphen and a space before the colon, is not reported under the narrow vocabulary
- `Hairs.Assurance.AssuranceHeader.ForgedSummary(string, string, IReadOnlyList<AssuranceCommentLine>, AssuranceForgeryVocabulary)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, Spec=none cited, `F41069`, PENDING
  - Falsified if: a row-label comment inside a documentation comment below the generated marker returns null
- `Hairs.Assurance.AssuranceHeader.CommentContent(string)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, Spec=none cited, `54B271`, PENDING
  - Falsified if: a block-comment line ' * Exempt: 3 */' comes back still holding its asterisks or closing delimiter, so the label check misses it
- `Hairs.Assurance.AssuranceHeader.WordsOf(string)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, Spec=none cited, `9B9031`, PENDING
  - Falsified if: a run of two or more characters that are neither letters nor digits between two words comes back as more than one space
- `Hairs.Assurance.AssuranceHeader.GeneratedHeaderLines(string)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, Spec=none cited, `A8E833`, PENDING
  - Falsified if: a text that opens with a complete generated header is returned without its marker line
- `Hairs.Assurance.AssuranceHeader.Strip(AssuranceLines, IReadOnlyList<string>, AssuranceForgeryVocabulary, string, out IReadOnlyList<string>)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, Spec=none cited, `64DCF0`, PENDING
  - Falsified if: a second header under the first, whose copyright line names a holder the configuration does not state, is removed without a refusal
- `Hairs.Assurance.AssuranceHeader.IsHeaderShaped(string)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, Spec=none cited, `FBBD80`, PENDING
  - Falsified if: a documentation line, or the machine line of an assurance block, counts as header-shaped
- `Hairs.Assurance.AssuranceHeader.LeadingRunIsGeneratedCopy(AssuranceLines)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, Spec=none cited, `BCE73F`, PENDING
  - Falsified if: a leading run that holds a documentation line or an assurance block line before its own marker is reported as a copy
- `Hairs.Assurance.AssuranceInsertion` in `src/Hairs/Assurance/AssuranceInsertion.cs` - Security=High, Spec=none cited, `160B8B`, PENDING
  - Falsified if: text returned by Apply holds a newly inserted human line that reads anything other than PENDING
- `Hairs.Assurance.AssuranceInsertion.Validate(AssuranceAssessment)` in `src/Hairs/Assurance/AssuranceInsertion.cs` - Security=High, Spec=none cited, `B1A5EC`, PENDING
  - Falsified if: an entry assessed High or Critical whose falsification criterion is only whitespace is returned with no problem
- `Hairs.Assurance.AssuranceInsertion.Render(AssuranceAssessment, string)` in `src/Hairs/Assurance/AssuranceInsertion.cs` - Security=High, Spec=none cited, `56DCA7`, PENDING
  - Falsified if: a rendered block's last line is anything other than the human marker followed by PENDING, whatever the entry holds
- `Hairs.Assurance.AssuranceInsertion.Apply(string, string, IAssuranceFileScanner, IReadOnlyList<AssuranceAssessment>, bool, string?)` in `src/Hairs/Assurance/AssuranceInsertion.cs` - Security=High, Spec=none cited, `E5D891`, PENDING
  - Falsified if: two entries naming the same unit of one file are applied, or one of them is, instead of both being refused
- `Hairs.Assurance.AssuranceInsertion.Resolve(IReadOnlyList<AssuranceCandidate>, AssuranceAssessment)` in `src/Hairs/Assurance/AssuranceInsertion.cs` - Security=High, Spec=none cited, `34BB23`, PENDING
  - Falsified if: an entry whose fingerprint matches none of the units of that name is resolved to one of them instead of being refused as stale
- `Hairs.Assurance.AssuranceInsertion.Verify(string, string, string, IAssuranceFileScanner, AssuranceScannedFile, IReadOnlyList<AssuranceCandidate>, Dictionary<int, IReadOnlyList<string>>)` in `src/Hairs/Assurance/AssuranceInsertion.cs` - Security=High, Spec=none cited, `BA8C95`, PENDING
  - Falsified if: an inserted text that differs from the original in a character outside the inserted lines is answered with null
- `Hairs.Assurance.AssuranceInsertion.Closed(string, string?, string[], List<string>)` in `src/Hairs/Assurance/AssuranceInsertion.cs` - Security=High, Spec=none cited, `84F930`, PENDING
  - Falsified if: a vocabulary value that differs from an allowed one only in letter case, such as 'high', adds no problem
- `Hairs.Assurance.AssuranceInsertion.IsOneLine(string)` in `src/Hairs/Assurance/AssuranceInsertion.cs` - Security=High, Spec=none cited, `79917E`, PENDING
  - Falsified if: a value holding a U+2028 line separator or a lone carriage return is reported as one line
- `Hairs.Assurance.AssuranceManifest` in `src/Hairs/Assurance/AssuranceManifest.cs` - Security=High, Spec=none cited, `2C1E3B`, PENDING
  - Falsified if: a manifest whose recorded unit or file fingerprint differs from the value the tree computes now produces no J7 violation
- `Hairs.Assurance.AssuranceManifest.FilesArrayOpening` in `src/Hairs/Assurance/AssuranceManifest.cs` - Security=High, Spec=none cited, `1EED07`, PENDING
  - Falsified if: the opening text matches a generated manifest at a position other than the start of its files array
- `Hairs.Assurance.AssuranceManifest.ArraysOf(string)` in `src/Hairs/Assurance/AssuranceManifest.cs` - Security=High, Spec=none cited, `D5575B`, PENDING
  - Falsified if: two manifests whose files or units arrays differ return equal strings
- `Hairs.Assurance.AssuranceManifest.Violations(string, IEnumerable<AssuranceManifestFile>, IEnumerable<AssuranceCorpusUnit>, string, string?)` in `src/Hairs/Assurance/AssuranceManifest.cs` - Security=High, Spec=none cited, `4AFDF1`, PENDING
  - Falsified if: a manifest entry whose fingerprint differs from the one its unit computes now produces no J7 violation
- `Hairs.Assurance.AssuranceManifest.Entry(AssuranceCorpusUnit)` in `src/Hairs/Assurance/AssuranceManifest.cs` - Security=High, Spec=none cited, `CD42F7`, PENDING
  - Falsified if: the expected entry for a unit carries a fingerprint, exempt flag or exemption other than the unit's own, so a changed unit matches its old manifest entry
- `Hairs.Assurance.AssuranceManifest.ShapeViolations(string, string)` in `src/Hairs/Assurance/AssuranceManifest.cs` - Security=High, Spec=none cited, `0489BC`, PENDING
  - Falsified if: a manifest with a fourth top-level property, or with its three properties in another order, yields no shape message
- `Hairs.Assurance.AssuranceManifest.FileViolations(string, IEnumerable<AssuranceManifestFile>, string)` in `src/Hairs/Assurance/AssuranceManifest.cs` - Security=High, Spec=none cited, `FAEA34`, PENDING
  - Falsified if: a covered file whose recorded file fingerprint differs from the one it computes now produces no message
- `Hairs.Assurance.AssuranceManifest.ReadUnits(string, string, List<string>)` in `src/Hairs/Assurance/AssuranceManifest.cs` - Security=High, Spec=none cited, `4C8862`, PENDING
  - Falsified if: a manifest whose units member is missing or is not an array is read as an empty list of entries instead of being reported
- `Hairs.Assurance.AssuranceManifest.ReadFiles(string, string, List<string>)` in `src/Hairs/Assurance/AssuranceManifest.cs` - Security=High, Spec=none cited, `EC7686`, PENDING
  - Falsified if: a manifest whose files member is missing or is not an array is read as an empty list of file entries instead of being reported
- `Hairs.Assurance.AssuranceManifest.Text(JsonElement, string)` in `src/Hairs/Assurance/AssuranceManifest.cs` - Security=High, Spec=none cited, `C812A6`, PENDING
  - Falsified if: a property holding a JSON number, null, array or object is read as anything other than the empty string
- `Hairs.Assurance.AssurancePruning` in `src/Hairs/Assurance/AssurancePruning.cs` - Security=High, Spec=none cited, `A23C54`, PENDING
  - Falsified if: the text Apply returns differs from the text as read in a line other than an assurance comment of a block whose human line reads exactly PENDING
- `Hairs.Assurance.AssurancePruning.Apply(string, string, IAssuranceFileScanner)` in `src/Hairs/Assurance/AssurancePruning.cs` - Security=High, Spec=none cited, `D0807E`, PENDING
  - Falsified if: a block whose human line reads anything other than exactly PENDING, such as PENDING followed by a fingerprint part, loses a line in the text Apply returns
- `Hairs.Assurance.AssurancePruning.CodeDifference(AssuranceScannedFile, AssuranceScannedFile)` in `src/Hairs/Assurance/AssurancePruning.cs` - Security=High, Spec=none cited, `B9CB54`, PENDING
  - Falsified if: two scans whose units match in name and fingerprint but differ in exemption are answered with null
- `Hairs.Assurance.AssurancePruning.RemovalFor(AssuranceCandidate, AssuranceAnnotation)` in `src/Hairs/Assurance/AssurancePruning.cs` - Security=High, Spec=none cited, `4FB20A`, PENDING
  - Falsified if: a block assessed High or Critical, or a block whose own exemption reason is what exempts its unit, is given lines to remove
- `Hairs.Assurance.AssurancePruning.Verify(string, string, string, IAssuranceFileScanner, AssuranceScannedFile, IReadOnlyList<AssuranceCandidate>, IReadOnlyDictionary<int, (int First, int Count, AssurancePruneKind Kind)>, IReadOnlyList<(int Line, string Text, string Separator)>)` in `src/Hairs/Assurance/AssurancePruning.cs` - Security=High, Spec=none cited, `94EC85`, PENDING
  - Falsified if: a pruned text that differs from the original outside the removed lines, or whose remaining block lost its criterion or changed a field, is answered with null
- `Hairs.Assurance.AssurancePruning.SameAssessment(AssuranceAnnotation, AssuranceAnnotation)` in `src/Hairs/Assurance/AssurancePruning.cs` - Security=High, Spec=none cited, `EE93FA`, PENDING
  - Falsified if: two blocks whose human lines differ, or whose machine fields differ in order, are answered the same assessment
- `Hairs.Assurance.AssuranceReviewClaims` in `src/Hairs/Assurance/AssuranceReviewClaims.cs` - Security=High, Spec=none cited, `E4AB3C`, PENDING
  - Falsified if: a generated line stating a claim term with a count other than the annotations' count, and no negation before it in its clause, yields no J9 violation
- `Hairs.Assurance.AssuranceReviewClaims.Violations(string, IReadOnlyList<string>, IReadOnlyList<AssuranceCorpusUnit>)` in `src/Hairs/Assurance/AssuranceReviewClaims.cs` - Security=High, Spec=none cited, `59C6E3`, PENDING
  - Falsified if: a line stating a claim term with a number after it that differs from the annotations' count, and no negation before it in its clause, yields no violation
- `Hairs.Assurance.AssuranceReviewClaims.WholeWord(string, string)` in `src/Hairs/Assurance/AssuranceReviewClaims.cs` - Security=High, Spec=none cited, `85E526`, PENDING
  - Falsified if: a claim term standing alone between spaces is not found, so its line is never judged
- `Hairs.Assurance.AssuranceReviewClaims.IsSupported(string, int, string, IReadOnlyList<AssuranceCorpusUnit>)` in `src/Hairs/Assurance/AssuranceReviewClaims.cs` - Security=High, Spec=none cited, `C3BA8D`, PENDING
  - Falsified if: a claim term with no negation before it in its clause and a number after it that differs from the annotations' count is treated as supported
- `Hairs.Assurance.AssuranceReviewClaims.IsWordBefore(string, string, int)` in `src/Hairs/Assurance/AssuranceReviewClaims.cs` - Security=High, Spec=none cited, `BB5B2C`, PENDING
  - Falsified if: a negation standing after the claim term, or only inside a longer word such as cannot, is taken as denying it
- `Hairs.Assurance.AssuranceReviewClaims.Supported(string, IReadOnlyList<AssuranceCorpusUnit>)` in `src/Hairs/Assurance/AssuranceReviewClaims.cs` - Security=High, Spec=none cited, `6CF914`, PENDING
  - Falsified if: the count returned for the terms naming the current signed state includes a Stale, Unknown or exempt unit
- `Hairs.Assurance.AssuranceReviewClaims.FirstNumberAfter(string, int)` in `src/Hairs/Assurance/AssuranceReviewClaims.cs` - Security=High, Spec=none cited, `2D1281`, PENDING
  - Falsified if: a number standing before the claim term is returned as the count stated after it
- `Hairs.Assurance.AssuranceRules` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, Spec=none cited, `BBF1D1`, PENDING
  - Falsified if: a criterion, exemption reason or Spec value containing a claim phrase passes VocabularyProblems with no problem
- `Hairs.Assurance.AssuranceRules.ReviewClaimTerms` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, Spec=none cited, `C1DD35`, PENDING
  - Falsified if: a term of the J9 list is missing here, so a generated line using it passes this tool's check
- `Hairs.Assurance.AssuranceRules.SecurityRequiringACriterion` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, Spec=none cited, `DE9342`, PENDING
  - Falsified if: the list lacks High or Critical, so a block at that level passes without a criterion line
- `Hairs.Assurance.AssuranceRules.SecurityWritingNoCriterion` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, Spec=none cited, `8B2E2B`, PENDING
  - Falsified if: the list holds High or Critical, so prune takes the criterion off a block at the top of the vocabulary and insert refuses one there
- `Hairs.Assurance.AssuranceRules.CriterionProblems(string?)` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, Spec=none cited, `1B72D8`, PENDING
  - Falsified if: a criterion stating one of the format's field names followed by an equals sign and a value yields no problem
- `Hairs.Assurance.AssuranceRules.ExemptionReasonProblems(string?)` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, Spec=none cited, `320DC4`, PENDING
  - Falsified if: an exemption reason containing a claim phrase yields no problem
- `Hairs.Assurance.AssuranceRules.SpecProblems(string?)` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, Spec=none cited, `19E322`, PENDING
  - Falsified if: a Spec value containing a claim phrase yields no problem
- `Hairs.Assurance.AssuranceRules.ReviewClaimsIn(string)` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, Spec=none cited, `0C28B4`, PENDING
  - Falsified if: a claim phrase the expression matches is left out of the returned list, so the text carrying it is accepted
- `Hairs.Assurance.AssuranceRules.VocabularyProblems(AssuranceAnnotation)` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, Spec=none cited, `FDC4E0`, PENDING
  - Falsified if: a non-exempt block missing one of the five required fields yields no problem
- `Hairs.Assurance.AssuranceRules.RequiresFalsificationCriterion(AssuranceAnnotation)` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, Spec=none cited, `1B1FA3`, PENDING
  - Falsified if: a non-exempt block whose security value is High or Critical returns false
- `Hairs.Assurance.AssuranceRules.CarriesCriterionBelowHigh(AssuranceAnnotation)` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, Spec=none cited, `C3A4FA`, PENDING
  - Falsified if: a block that states an exemption, or one assessed High, is answered true, so prune takes its criterion line
- `Hairs.Assurance.AssuranceRules.FieldOnACriterion()` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, Spec=none cited, `C35448`, PENDING
  - Falsified if: a format field name followed by an equals sign and a value, written in lower case or with spaces around the sign, is not matched
- `Hairs.Assurance.AssuranceRules.ReviewClaim()` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, Spec=none cited, `897B3A`, PENDING
  - Falsified if: a claim phrase written in mixed case, or with a tab between its two words, is not matched
- `Hairs.Language.CSharp.CSharpAssuranceFileScanner` in `src/Hairs/Language/CSharp/CSharpAssuranceFileScanner.cs` - Security=High, Spec=none cited, `FCB453`, PENDING
  - Falsified if: an AI marker line in one declaration's leading trivia is reported as the AnnotationLine of a different declaration
- `Hairs.Language.CSharp.CSharpAssuranceFileScanner.Markers` in `src/Hairs/Language/CSharp/CSharpAssuranceFileScanner.cs` - Security=High, Spec=none cited, `D17683`, PENDING
  - Falsified if: a stray criterion-marker or human-line-marker comment that opens its own line is missing from AssuranceCommentLines, so the orphan rule never reports it
- `Hairs.Language.CSharp.CSharpAssuranceFileScanner.CSharpAssuranceFileScanner(IEnumerable<string>?, AssuranceExemptionPredicate, AssuranceNamedValues)` in `src/Hairs/Language/CSharp/CSharpAssuranceFileScanner.cs` - Security=High, Spec=none cited, `3FD07D`, PENDING
  - Falsified if: a scanner built with its own preprocessor symbols or the strict predicate scans under the default symbols or the owning-component predicate instead
- `Hairs.Language.CSharp.CSharpAssuranceFileScanner.ScanFile(string, string)` in `src/Hairs/Language/CSharp/CSharpAssuranceFileScanner.cs` - Security=High, Spec=none cited, `50D96B`, PENDING
  - Falsified if: an AI marker written inside a raw string literal or #if-disabled code is reported as a unit's AnnotationLine or among AssuranceCommentLines
- `Hairs.Language.CSharp.CSharpAssuranceFileScanner.IsCommentLike(SyntaxTrivia)` in `src/Hairs/Language/CSharp/CSharpAssuranceFileScanner.cs` - Security=High, Spec=none cited, `C9EB4E`, PENDING
  - Falsified if: a forged summary line written in a block comment, a documentation comment or #if-disabled text is absent from CommentLines and so escapes the forged-summary rule
- `Hairs.Language.CSharp.CSharpAssuranceFileScanner.LinesOf(SourceText, SyntaxTrivia)` in `src/Hairs/Language/CSharp/CSharpAssuranceFileScanner.cs` - Security=High, Spec=none cited, `941D43`, PENDING
  - Falsified if: a block comment spanning three physical lines yields other than three entries, or an entry numbered with a line its text is not on
- `Hairs.Language.CSharp.CSharpAssuranceFileScanner.OpensWithMarker(string)` in `src/Hairs/Language/CSharp/CSharpAssuranceFileScanner.cs` - Security=High, Spec=none cited, `B604BB`, PENDING
  - Falsified if: a comment that carries a marker later in its text rather than at its start is taken for an assurance line, or one opening with the human-line marker is not
- `Hairs.Language.CSharp.CSharpAssuranceFileScanner.LineOf(SyntaxTree, TextSpan)` in `src/Hairs/Language/CSharp/CSharpAssuranceFileScanner.cs` - Security=High, Spec=none cited, `B90CE4`, PENDING
  - Falsified if: a #line directive above a declaration moves the line reported for its block or for a directive away from the physical line
- `Hairs.Language.CSharp.CSharpAssuranceFileScanner.IsBlank(string)` in `src/Hairs/Language/CSharp/CSharpAssuranceFileScanner.cs` - Security=High, Spec=none cited, `A65D8A`, PENDING
  - Falsified if: a marker comment preceded on its line only by U+FEFF or U+001A, which the C# parser skips as whitespace, is left out of AssuranceCommentLines and escapes the orphan and below-declaration rules
- `Hairs.Language.CSharp.CSharpAssuranceScanner` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `BB1981`, PENDING
  - Falsified if: under the owning component's predicate, a file with no directive, top-level statement, multi-line literal or repeated name yields a unit whose name, exemption answer or fingerprint differs from what the owning component's scanner reports for it
- `Hairs.Language.CSharp.CSharpAssuranceScanner.DefaultSymbols` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `75F133`, PENDING
  - Falsified if: a symbol a net10.0 build defines, or one of DEBUG, RELEASE and TRACE, is missing from the list, so code under it scans as disabled text that belongs to no unit
- `Hairs.Language.CSharp.CSharpAssuranceScanner.DefaultParseOptions` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `B30BF9`, PENDING
  - Falsified if: the parameterless scanner or FingerprintOfFile parses under preprocessor symbols other than DefaultSymbols
- `Hairs.Language.CSharp.CSharpAssuranceScanner.CSharpAssuranceScanner()` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `B10EBD`, PENDING
  - Falsified if: the parameterless scanner applies the strict predicate instead of the owning component's
- `Hairs.Language.CSharp.CSharpAssuranceScanner.CSharpAssuranceScanner(IEnumerable<string>?, AssuranceExemptionPredicate, AssuranceNamedValues)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `99A0BA`, PENDING
  - Falsified if: an empty symbol list is treated like null and parses under the default symbols instead of under none
- `Hairs.Language.CSharp.CSharpAssuranceScanner.DefaultPreprocessorSymbols` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `81A57E`, PENDING
  - Falsified if: the list it returns differs from the symbols the default parse options were built from
- `Hairs.Language.CSharp.CSharpAssuranceScanner.Scan(string, string)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `6F5C93`, PENDING
  - Falsified if: a file of about 20,000 nested parentheses ends the process with a stack overflow while it is parsed instead of returning units or throwing
- `Hairs.Language.CSharp.CSharpAssuranceScanner.OptionsFor(IEnumerable<string>)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `C3F494`, PENDING
  - Falsified if: the options it returns parse under a language version other than Latest, so a file using current syntax loses declarations to error recovery
- `Hairs.Language.CSharp.CSharpAssuranceScanner.CodeUnits(SyntaxNode)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `FAC37C`, PENDING
  - Falsified if: a member of a nested type, or a declaration inside a file-scoped namespace, is not yielded and so belongs to no unit
- `Hairs.Language.CSharp.CSharpAssuranceScanner.Units(SyntaxTree, AssuranceExemptionPredicate, AssuranceNamedValues)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `0A09EC`, PENDING
  - Falsified if: two units of one file are returned under the same name
- `Hairs.Language.CSharp.CSharpAssuranceScanner.Describe(SyntaxTree, MemberDeclarationSyntax, AssuranceExemptionPredicate, AssuranceNamedValues)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `EA9465`, PENDING
  - Falsified if: a declaration with attributes reports its start line at its first modifier or keyword instead of at its first attribute, so its block would land between the attribute and the declaration
- `Hairs.Language.CSharp.CSharpAssuranceScanner.TopLevel(SyntaxTree, IReadOnlyList<GlobalStatementSyntax>)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `93C0F6`, PENDING
  - Falsified if: editing a local function declared among a file's top-level statements leaves the top-level unit's fingerprint unchanged
- `Hairs.Language.CSharp.CSharpAssuranceScanner.Fingerprint(SyntaxNode)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `F25577`, PENDING
  - Falsified if: changing any token of a declaration, or code under an inactive #if branch inside it, leaves its fingerprint unchanged
- `Hairs.Language.CSharp.CSharpAssuranceScanner.TokenStream(SyntaxNode)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `F05AC3`, PENDING
  - Falsified if: editing only a comment, whitespace or the annotation block above a declaration changes its token stream
- `Hairs.Language.CSharp.CSharpAssuranceScanner.FingerprintOfFile(string, string)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `2EDB57`, PENDING
  - Falsified if: one file checked out with CRLF line endings and with LF line endings gets two different file fingerprints
- `Hairs.Language.CSharp.CSharpAssuranceScanner.Hash(string)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `992CC1`, PENDING
  - Falsified if: an edited declaration found by trying on average about 17 million token-level variants, such as a changed numeric literal, hashes to the same six characters as the original, so the decision recorded against that value still applies
- `Hairs.Language.CSharp.CSharpAssuranceScanner.StreamOf(IEnumerable<SyntaxToken>, bool)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `76B8D7`, PENDING
  - Falsified if: a directive or disabled text in the leading trivia of a declaration's second or later token is left out of its stream
- `Hairs.Language.CSharp.CSharpAssuranceScanner.HiddenCode(SyntaxTriviaList)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `3C5CFB`, PENDING
  - Falsified if: rewriting code inside an inactive #else branch within a method leaves the method's fingerprint unchanged
- `Hairs.Language.CSharp.CSharpAssuranceScanner.Normalized(string)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `B4B560`, PENDING
  - Falsified if: a verbatim or raw string that spans lines gets a different fingerprint in a CRLF checkout than in an LF checkout of the same commit
- `Hairs.Language.CSharp.CSharpAssuranceScanner.Tokens(SyntaxNode)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `7FD968`, PENDING
  - Falsified if: adding, removing or renaming a member of an enum leaves the enum's fingerprint unchanged
- `Hairs.Language.CSharp.CSharpAssuranceScanner.HeaderTokens(TypeDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `B6F075`, PENDING
  - Falsified if: changing a type's attributes, base list or type-parameter constraints leaves the type's fingerprint unchanged
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsCodeUnit(MemberDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `33CB75`, PENDING
  - Falsified if: a declaration kind that carries executable code (a method, constructor, operator, conversion, indexer or event with accessors) is answered false and so belongs to no unit
- `Hairs.Language.CSharp.CSharpAssuranceScanner.ExemptionFor(MemberDeclarationSyntax, bool, bool)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `15A7B2`, PENDING
  - Falsified if: an expression-bodied method that calls another member of its type with a literal argument, such as Run(true), is reported exempt
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsNamedValue(MemberDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `C5F526`, PENDING
  - Falsified if: a static readonly field of a type other than Guid, IntPtr, UIntPtr, nint or nuint, such as a Regex built from one string literal, is answered a named value and so needs no block
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsStatedByLiterals(ExpressionSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `065A01`, PENDING
  - Falsified if: an initializer that calls something, such as Guid.NewGuid() or Guid.Parse of a literal, or passes an array to a constructor, is answered stated by literals
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsLiteral(ExpressionSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `8CB2D6`, PENDING
  - Falsified if: a name or an arithmetic expression over literals, such as (IntPtr)(1 + 2), is answered a literal
- `Hairs.Language.CSharp.CSharpAssuranceScanner.SystemTypeName(ExpressionSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `F5BE9D`, PENDING
  - Falsified if: a type of the same name under another namespace, such as Vendor.Interop.Guid, is returned as Guid
- `Hairs.Language.CSharp.CSharpAssuranceScanner.DottedName(ExpressionSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `0CF67D`, PENDING
  - Falsified if: a generic name or an invocation inside the chain, such as Factory().Guid, yields a dotted name instead of null
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsFixedValue(FieldDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `EA2CF4`, PENDING
  - Falsified if: a const or static readonly field with an initializer is answered not fixed and reported exempt as storage
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsInert(ExpressionSyntax?)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `224F23`, PENDING
  - Falsified if: under the strict predicate, an instance field whose initializer is a chain of about 20,000 binary operators ends the process with a stack overflow instead of being answered
- `Hairs.Language.CSharp.CSharpAssuranceScanner.ThrowsInertly(ExpressionSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `CFDF20`, PENDING
  - Falsified if: a throw expression whose exception is built from a call, such as throw new X(Describe()), is answered inert
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsTrivialProperty(BasePropertyDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `4CF9C4`, PENDING
  - Falsified if: a property whose accessors return or assign a field whose name does not correspond to the property, such as Count returning _total, is answered trivial
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsCorrespondingMemberAccess(ExpressionSyntax, string?)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `3D126E`, PENDING
  - Falsified if: an expression that calls, indexes or applies an operator to the corresponding member, such as _count + 1 or _items[0], is answered a corresponding member access
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsFieldAssignmentFromValue(ExpressionSyntax, string?)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `F310E9`, PENDING
  - Falsified if: a setter that assigns anything other than the implicit value to the corresponding field, such as _count = value + 1, is answered a plain assignment
- `Hairs.Language.CSharp.CSharpAssuranceScanner.SimpleNameOf(MemberDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `0537AB`, PENDING
  - Falsified if: a constructor, operator, indexer or destructor is given a simple name, so a body returning a same-named member is answered trivial
- `Hairs.Language.CSharp.CSharpAssuranceScanner.AssignsParametersOnly(ConstructorDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `F5A703`, PENDING
  - Falsified if: a constructor that assigns a parameter to a member whose name does not correspond to it, such as _count = total, is answered parameter-assigning
- `Hairs.Language.CSharp.CSharpAssuranceScanner.AssignedMemberName(ExpressionSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `40A850`, PENDING
  - Falsified if: for x, this.x or A.B.x it yields something other than the last identifier x
- `Hairs.Language.CSharp.CSharpAssuranceScanner.Corresponds(string, string)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `2203E1`, PENDING
  - Falsified if: a property FooBar returning _foobar is answered corresponding although only a leading underscore and the first letter's case are the convention, so a property re-pointed at a field that differs only in inner letter case stays exempt
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsSingleMemberAccess(ExpressionSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `7FC203`, PENDING
  - Falsified if: an expression-bodied property returning a member access chain of about 20,000 segments ends the process with a stack overflow instead of being answered
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsDelegationToOwnMember(ExpressionSyntax, SyntaxNode)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `ABA696`, PENDING
  - Falsified if: an expression body forwarding its parameters to a method imported with using static, such as Kill(string path) calling Delete(path) from System.IO.File, is answered a delegation to its own type and reported exempt
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsForwardedParameter(ExpressionSyntax, SyntaxNode)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `6BF7D2`, PENDING
  - Falsified if: a literal argument, or an expression over a parameter such as path + suffix, is answered a forwarded parameter
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsConstant(ExpressionSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `CAE7B9`, PENDING
  - Falsified if: an expression body returning a field or a computed value, such as _limit * 2, is answered constant
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsThrowNew(ExpressionSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `08E5C9`, PENDING
  - Falsified if: an expression body that throws an existing exception object, such as throw _error, is answered a throw of a new exception
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsOverrideOrOperator(MemberDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `271DCC`, PENDING
  - Falsified if: a method named other than ToString, GetHashCode or Equals, and not an operator or conversion, is answered true
- `Hairs.Language.CSharp.CSharpAssuranceScanner.OnlyDelegates(MemberDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `4206CB`, PENDING
  - Falsified if: a ToString or GetHashCode whose expression body calls an outside API with a literal argument, such as Process.Start of a literal command followed by ToString(), is answered only-delegating and reported exempt
- `Hairs.Language.CSharp.CSharpAssuranceScanner.ArrowBody(MemberDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `19406A`, PENDING
  - Falsified if: a block-bodied member is given an arrow body, so a body of several statements is judged as a single expression
- `Hairs.Language.CSharp.CSharpAssuranceScanner.SingleReturnedExpression(MemberDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `7B4228`, PENDING
  - Falsified if: a block body with any statement before its return is answered as that return's expression
- `Hairs.Language.CSharp.CSharpAssuranceScanner.SuppliesAnImplementation(MemberDeclarationSyntax, bool)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `3436F1`, PENDING
  - Falsified if: a record property with a block-bodied or expression-bodied accessor is answered compiler-supplied and reported exempt
- `Hairs.Language.CSharp.CSharpAssuranceScanner.Unwrap(ExpressionSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `941528`, PENDING
  - Falsified if: an expression other than a parenthesized one, such as a cast or a checked expression, is unwrapped to its operand
- `Hairs.Language.CSharp.CSharpAssuranceScanner.ContainingTypes(SyntaxNode)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, Spec=none cited, `4ECA50`, PENDING
  - Falsified if: a declaration's containing types are yielded outermost first, so the record-member case judges a member by its outermost type
- `Hairs.Language.CSharp.CSharpComponentAssuranceScanner` in `src/Hairs/Language/CSharp/CSharpComponentAssuranceScanner.cs` - Security=High, Spec=none cited, `557605`, PENDING
  - Falsified if: an assurance.config.json outside the granted root, reached through a '..' segment, a link below the root or a sibling directory whose name begins with the root's, decides how a file is scanned
- `Hairs.Language.CSharp.CSharpComponentAssuranceScanner.MaxConfigurationBytes` in `src/Hairs/Language/CSharp/CSharpComponentAssuranceScanner.cs` - Security=High, Spec=none cited, `6152DB`, PENDING
  - Falsified if: a configuration file of several megabytes is read and parsed on the thread that rescans the open file
- `Hairs.Language.CSharp.CSharpComponentAssuranceScanner.CSharpComponentAssuranceScanner(string)` in `src/Hairs/Language/CSharp/CSharpComponentAssuranceScanner.cs` - Security=High, Spec=none cited, `6F6F0F`, PENDING
  - Falsified if: the root prefix is built without a trailing separator, so a sibling directory such as work2 beside the root work counts as inside it
- `Hairs.Language.CSharp.CSharpComponentAssuranceScanner.Scan(string, string)` in `src/Hairs/Language/CSharp/CSharpComponentAssuranceScanner.cs` - Security=High, Spec=none cited, `6236D4`, PENDING
  - Falsified if: a file under a configuration that watches named values is scanned with the default scanner, so its named values are listed as relevant units with no block
- `Hairs.Language.CSharp.CSharpComponentAssuranceScanner.ConfigurationFor(string)` in `src/Hairs/Language/CSharp/CSharpComponentAssuranceScanner.cs` - Security=High, Spec=none cited, `C93A51`, PENDING
  - Falsified if: a relative path whose '..' segments leave the root, or whose directory below the root is a link, yields a configuration file outside the root
- `Hairs.Language.CSharp.CSharpComponentAssuranceScanner.ScannerFor(string)` in `src/Hairs/Language/CSharp/CSharpComponentAssuranceScanner.cs` - Security=High, Spec=none cited, `ECF614`, PENDING
  - Falsified if: a configuration file that is a link, or one larger than MaxConfigurationBytes, is read and parsed
- `Hairs.Language.CSharp.CSharpComponentAssuranceScanner.IsRoot(string)` in `src/Hairs/Language/CSharp/CSharpComponentAssuranceScanner.cs` - Security=High, Spec=none cited, `D160B2`, PENDING
  - Falsified if: a directory above the root is answered as the root, so the walk reads the configuration there
- `Hairs.Language.CSharp.CSharpComponentAssuranceScanner.IsUnderRoot(string)` in `src/Hairs/Language/CSharp/CSharpComponentAssuranceScanner.cs` - Security=High, Spec=none cited, `FE85CC`, PENDING
  - Falsified if: a path in a sibling directory whose name begins with the root's, such as work2 beside the root work, is answered as under the root
- `Hairs.Language.CSharp.CSharpComponentAssuranceScanner.IsLink(FileSystemInfo)` in `src/Hairs/Language/CSharp/CSharpComponentAssuranceScanner.cs` - Security=High, Spec=none cited, `AD21F3`, PENDING
  - Falsified if: a directory junction or a symbolic link is answered false, so the walk follows it out of the root

## 10. What This Record Does Not Say

It is not an approval of the component, and a full table above would not be one either. It
records which declarations somebody stated a decision about, and against which version of
each. It does not record what they read, how long they spent, or whether they were right.

A fingerprint is six hex characters of SHA-256 over a declaration's token texts. It answers
whether a unit changed since a decision was recorded against it. It is not a collision-free
identifier across units and it is not a cryptographic commitment, so it detects a change and
does not resist a forger with commit access.

An assessment is a comment, so changing one moves no fingerprint anywhere, and nothing
mechanical checks that it is right; the check holds its values to their vocabularies and no
further.

285 of the 285 assessed units declare `Origin=AI`. Reading a declaration is the only thing
that makes it read.
