# Hairs Code Assurance

GENERATED - DO NOT EDIT MANUALLY. Regenerate with
`hairs assurance generate --root .`, which rewrites this file,
`HUMAN_REVIEW.md`, `hairs.manifest.json` and every generated source header from the
product tree.

**No code unit in this component carries a decision on its human line yet.** This report
records that absence precisely. It is not a claim that the code is reviewed, assured or safe,
and the figures below are the measurement of how far from that claim the per-unit record is.

## Summary

| Metric | Value |
|---|---:|
| Files scanned | 57 |
| Files not covered | 0 |
| Files carrying an annotation | 17 |
| Code units | 971 |
| Relevant | 753 |
| Exempt by predicate | 218 |
| Annotated | 285 of 753 (38%) |
| Human reviewed | 0 of 753 (0%) |
| Unverified | 753 |

## Review states

| State | Count |
|---|---:|
| NEW | 468 |
| AI_ASSESSED | 0 |
| HUMAN_PENDING | 285 |
| HUMAN_APPROVED_PENDING_FINGERPRINT | 0 |
| VERIFIED | 0 |
| STALE | 0 |
| EXEMPT | 218 |

## IP risk

| Value | Units |
|---|---:|
| None | 78 |
| Low | 208 |
| Medium | 0 |
| High | 0 |
| Unknown | 0 |
| *not annotated* | 468 |

## Security risk

| Value | Units |
|---|---:|
| None | 12 |
| Low | 51 |
| Medium | 51 |
| High | 172 |
| Critical | 0 |
| *not annotated* | 468 |

## Resource impact

| Metric | Value |
|---|---:|
| Maximum | 7 / 10 |
| Average over annotated units | 2.7 / 10 |
| Units scored | 285 |

## High-security review areas

- `Hairs.Assurance.AssuranceCandidates` in `src/Hairs/Assurance/AssuranceCandidates.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceCandidates.None` in `src/Hairs/Assurance/AssuranceCandidates.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceCandidates.Classify(AssuranceLines, AssuranceScannedFile)` in `src/Hairs/Assurance/AssuranceCandidates.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceCandidates.ReasonFor(AssuranceFileUnit, AssuranceCandidate, AssuranceScannedFile, bool)` in `src/Hairs/Assurance/AssuranceCandidates.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceChecks` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceChecks.Run(AssurancePlan, AssuranceComponentConfig, AssuranceCheckOptions)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceChecks.MissingCriteria(IEnumerable<AssuranceCorpusUnit>)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceChecks.MissingCriteriaOf(IEnumerable<AssuranceCorpusUnit>)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceChecks.CriteriaBelowHighOf(IEnumerable<AssuranceCorpusUnit>)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceChecks.Orphans(AssurancePlannedFile)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceChecks.SpecViolations(IEnumerable<AssuranceCorpusUnit>, IReadOnlySet<string>, string)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceChecks.FingerprintViolations(IEnumerable<AssuranceCorpusUnit>)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceChecks.InventedApprovals(AssurancePlan)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceChecks.StaleArtefacts(AssurancePlan, bool)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceChecks.ReviewClaims(AssurancePlan, bool)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceChecks.Unresolved(AssurancePlan)` in `src/Hairs/Assurance/AssuranceChecks.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceCorpusUnit` in `src/Hairs/Assurance/AssuranceCorpus.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceCorpusUnit.IsRelevant` in `src/Hairs/Assurance/AssuranceCorpus.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceDocument` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceDocument.AssuranceDocument(AssuranceLines, IReadOnlyList<AssuranceUnit>, int, IAssuranceUnitScanner?, string)` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceDocument.Read(string, IAssuranceUnitScanner?, string)` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceDocument.ApprovalBody(AssuranceUnit, string)` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceDocument.Approve(AssuranceUnit, string)` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceDocument.Withdraw(AssuranceUnit)` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceDocument.Rewrite(AssuranceUnit, AssuranceAnnotation, string, string)` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceDocument.RecountBanner()` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceDocument.Summarize()` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceDocument.ReproducesBanner(AssuranceSummary)` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceDocument.FromScanner(AssuranceLines, IAssuranceUnitScanner, string, string)` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceDocument.FromAnnotations(AssuranceLines)` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceDocument.AnnotationAbove(AssuranceLines, int)` in `src/Hairs/Assurance/AssuranceDocument.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceArtefact` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceArtefact.IsCurrent` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssurancePlan` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssurancePlan.Changes` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceGenerator` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceGenerator.GeneratedNotice` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceGenerator.Plan(AssuranceCorpus, IAssuranceFileScanner, AssuranceComponentConfig)` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceGenerator.IsGenerated(string)` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceGenerator.Artefact(AssuranceCorpus, string, AssuranceArtefactKind, string)` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceGenerator.PlanFile(AssuranceSource, IAssuranceFileScanner, AssuranceComponentConfig, List<AssuranceViolation>)` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceGenerator.Refresh(string, IReadOnlyList<AssuranceCorpusUnit>, List<AssuranceViolation>)` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceGenerator.RefreshedFields(AssuranceAnnotation, string)` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceGenerator.Units(AssuranceSource, AssuranceLines, AssuranceScannedFile)` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceGenerator.ChangedCode(AssuranceScannedFile, AssuranceScannedFile, AssuranceLines)` in `src/Hairs/Assurance/AssuranceGenerator.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceHeader` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceHeader.NormalizedRowLabels` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceHeader.StrictVocabulary` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceHeader.NarrowOpenings` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceHeader.IsSummaryLine(string, AssuranceForgeryVocabulary)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceHeader.BannerCount(string)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceHeader.DuplicateBanners(string, string)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceHeader.IsSummaryComment(string, AssuranceForgeryVocabulary)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceHeader.ForgedSummary(string, string, IReadOnlyList<AssuranceCommentLine>, AssuranceForgeryVocabulary)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceHeader.CommentContent(string)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceHeader.WordsOf(string)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceHeader.GeneratedHeaderLines(string)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceHeader.Strip(AssuranceLines, IReadOnlyList<string>, AssuranceForgeryVocabulary, string, out IReadOnlyList<string>)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceHeader.IsHeaderShaped(string)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceHeader.LeadingRunIsGeneratedCopy(AssuranceLines)` in `src/Hairs/Assurance/AssuranceHeader.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceInsertion` in `src/Hairs/Assurance/AssuranceInsertion.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceInsertion.Validate(AssuranceAssessment)` in `src/Hairs/Assurance/AssuranceInsertion.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceInsertion.Render(AssuranceAssessment, string)` in `src/Hairs/Assurance/AssuranceInsertion.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceInsertion.Apply(string, string, IAssuranceFileScanner, IReadOnlyList<AssuranceAssessment>, bool, string?)` in `src/Hairs/Assurance/AssuranceInsertion.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceInsertion.Resolve(IReadOnlyList<AssuranceCandidate>, AssuranceAssessment)` in `src/Hairs/Assurance/AssuranceInsertion.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceInsertion.Verify(string, string, string, IAssuranceFileScanner, AssuranceScannedFile, IReadOnlyList<AssuranceCandidate>, Dictionary<int, IReadOnlyList<string>>)` in `src/Hairs/Assurance/AssuranceInsertion.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceInsertion.Closed(string, string?, string[], List<string>)` in `src/Hairs/Assurance/AssuranceInsertion.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceInsertion.IsOneLine(string)` in `src/Hairs/Assurance/AssuranceInsertion.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceManifest` in `src/Hairs/Assurance/AssuranceManifest.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceManifest.FilesArrayOpening` in `src/Hairs/Assurance/AssuranceManifest.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceManifest.ArraysOf(string)` in `src/Hairs/Assurance/AssuranceManifest.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceManifest.Violations(string, IEnumerable<AssuranceManifestFile>, IEnumerable<AssuranceCorpusUnit>, string, string?)` in `src/Hairs/Assurance/AssuranceManifest.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceManifest.Entry(AssuranceCorpusUnit)` in `src/Hairs/Assurance/AssuranceManifest.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceManifest.ShapeViolations(string, string)` in `src/Hairs/Assurance/AssuranceManifest.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceManifest.FileViolations(string, IEnumerable<AssuranceManifestFile>, string)` in `src/Hairs/Assurance/AssuranceManifest.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceManifest.ReadUnits(string, string, List<string>)` in `src/Hairs/Assurance/AssuranceManifest.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceManifest.ReadFiles(string, string, List<string>)` in `src/Hairs/Assurance/AssuranceManifest.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceManifest.Text(JsonElement, string)` in `src/Hairs/Assurance/AssuranceManifest.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssurancePruning` in `src/Hairs/Assurance/AssurancePruning.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssurancePruning.Apply(string, string, IAssuranceFileScanner)` in `src/Hairs/Assurance/AssurancePruning.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssurancePruning.CodeDifference(AssuranceScannedFile, AssuranceScannedFile)` in `src/Hairs/Assurance/AssurancePruning.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssurancePruning.RemovalFor(AssuranceCandidate, AssuranceAnnotation)` in `src/Hairs/Assurance/AssurancePruning.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssurancePruning.Verify(string, string, string, IAssuranceFileScanner, AssuranceScannedFile, IReadOnlyList<AssuranceCandidate>, IReadOnlyDictionary<int, (int First, int Count, AssurancePruneKind Kind)>, IReadOnlyList<(int Line, string Text, string Separator)>)` in `src/Hairs/Assurance/AssurancePruning.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssurancePruning.SameAssessment(AssuranceAnnotation, AssuranceAnnotation)` in `src/Hairs/Assurance/AssurancePruning.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceReviewClaims` in `src/Hairs/Assurance/AssuranceReviewClaims.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceReviewClaims.Violations(string, IReadOnlyList<string>, IReadOnlyList<AssuranceCorpusUnit>)` in `src/Hairs/Assurance/AssuranceReviewClaims.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceReviewClaims.WholeWord(string, string)` in `src/Hairs/Assurance/AssuranceReviewClaims.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceReviewClaims.IsSupported(string, int, string, IReadOnlyList<AssuranceCorpusUnit>)` in `src/Hairs/Assurance/AssuranceReviewClaims.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceReviewClaims.IsWordBefore(string, string, int)` in `src/Hairs/Assurance/AssuranceReviewClaims.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceReviewClaims.Supported(string, IReadOnlyList<AssuranceCorpusUnit>)` in `src/Hairs/Assurance/AssuranceReviewClaims.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceReviewClaims.FirstNumberAfter(string, int)` in `src/Hairs/Assurance/AssuranceReviewClaims.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceRules` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceRules.ReviewClaimTerms` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceRules.SecurityRequiringACriterion` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceRules.SecurityWritingNoCriterion` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceRules.CriterionProblems(string?)` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceRules.ExemptionReasonProblems(string?)` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceRules.SpecProblems(string?)` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceRules.ReviewClaimsIn(string)` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceRules.VocabularyProblems(AssuranceAnnotation)` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceRules.RequiresFalsificationCriterion(AssuranceAnnotation)` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceRules.CarriesCriterionBelowHigh(AssuranceAnnotation)` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceRules.FieldOnACriterion()` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, human line PENDING
- `Hairs.Assurance.AssuranceRules.ReviewClaim()` in `src/Hairs/Assurance/AssuranceRules.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceFileScanner` in `src/Hairs/Language/CSharp/CSharpAssuranceFileScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceFileScanner.Markers` in `src/Hairs/Language/CSharp/CSharpAssuranceFileScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceFileScanner.CSharpAssuranceFileScanner(IEnumerable<string>?, AssuranceExemptionPredicate, AssuranceNamedValues)` in `src/Hairs/Language/CSharp/CSharpAssuranceFileScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceFileScanner.ScanFile(string, string)` in `src/Hairs/Language/CSharp/CSharpAssuranceFileScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceFileScanner.IsCommentLike(SyntaxTrivia)` in `src/Hairs/Language/CSharp/CSharpAssuranceFileScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceFileScanner.LinesOf(SourceText, SyntaxTrivia)` in `src/Hairs/Language/CSharp/CSharpAssuranceFileScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceFileScanner.OpensWithMarker(string)` in `src/Hairs/Language/CSharp/CSharpAssuranceFileScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceFileScanner.LineOf(SyntaxTree, TextSpan)` in `src/Hairs/Language/CSharp/CSharpAssuranceFileScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceFileScanner.IsBlank(string)` in `src/Hairs/Language/CSharp/CSharpAssuranceFileScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.DefaultSymbols` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.DefaultParseOptions` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.CSharpAssuranceScanner()` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.CSharpAssuranceScanner(IEnumerable<string>?, AssuranceExemptionPredicate, AssuranceNamedValues)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.DefaultPreprocessorSymbols` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.Scan(string, string)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.OptionsFor(IEnumerable<string>)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.CodeUnits(SyntaxNode)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.Units(SyntaxTree, AssuranceExemptionPredicate, AssuranceNamedValues)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.Describe(SyntaxTree, MemberDeclarationSyntax, AssuranceExemptionPredicate, AssuranceNamedValues)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.TopLevel(SyntaxTree, IReadOnlyList<GlobalStatementSyntax>)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.Fingerprint(SyntaxNode)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.TokenStream(SyntaxNode)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.FingerprintOfFile(string, string)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.Hash(string)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.StreamOf(IEnumerable<SyntaxToken>, bool)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.HiddenCode(SyntaxTriviaList)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.Normalized(string)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.Tokens(SyntaxNode)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.HeaderTokens(TypeDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsCodeUnit(MemberDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.ExemptionFor(MemberDeclarationSyntax, bool, bool)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsNamedValue(MemberDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsStatedByLiterals(ExpressionSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsLiteral(ExpressionSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.SystemTypeName(ExpressionSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.DottedName(ExpressionSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsFixedValue(FieldDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsInert(ExpressionSyntax?)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.ThrowsInertly(ExpressionSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsTrivialProperty(BasePropertyDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsCorrespondingMemberAccess(ExpressionSyntax, string?)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsFieldAssignmentFromValue(ExpressionSyntax, string?)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.SimpleNameOf(MemberDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.AssignsParametersOnly(ConstructorDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.AssignedMemberName(ExpressionSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.Corresponds(string, string)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsSingleMemberAccess(ExpressionSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsDelegationToOwnMember(ExpressionSyntax, SyntaxNode)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsForwardedParameter(ExpressionSyntax, SyntaxNode)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsConstant(ExpressionSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsThrowNew(ExpressionSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.IsOverrideOrOperator(MemberDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.OnlyDelegates(MemberDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.ArrowBody(MemberDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.SingleReturnedExpression(MemberDeclarationSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.SuppliesAnImplementation(MemberDeclarationSyntax, bool)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.Unwrap(ExpressionSyntax)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpAssuranceScanner.ContainingTypes(SyntaxNode)` in `src/Hairs/Language/CSharp/CSharpAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpComponentAssuranceScanner` in `src/Hairs/Language/CSharp/CSharpComponentAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpComponentAssuranceScanner.MaxConfigurationBytes` in `src/Hairs/Language/CSharp/CSharpComponentAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpComponentAssuranceScanner.CSharpComponentAssuranceScanner(string)` in `src/Hairs/Language/CSharp/CSharpComponentAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpComponentAssuranceScanner.Scan(string, string)` in `src/Hairs/Language/CSharp/CSharpComponentAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpComponentAssuranceScanner.ConfigurationFor(string)` in `src/Hairs/Language/CSharp/CSharpComponentAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpComponentAssuranceScanner.ScannerFor(string)` in `src/Hairs/Language/CSharp/CSharpComponentAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpComponentAssuranceScanner.IsRoot(string)` in `src/Hairs/Language/CSharp/CSharpComponentAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpComponentAssuranceScanner.IsUnderRoot(string)` in `src/Hairs/Language/CSharp/CSharpComponentAssuranceScanner.cs` - Security=High, human line PENDING
- `Hairs.Language.CSharp.CSharpComponentAssuranceScanner.IsLink(FileSystemInfo)` in `src/Hairs/Language/CSharp/CSharpComponentAssuranceScanner.cs` - Security=High, human line PENDING

## Falsification criteria

| Metric | Value |
|---|---:|
| Units carrying a criterion | 243 |
| Units required to carry one | 172 |
| Required and missing | 0 |

A `// Hairs-Falsified-If:` line states, at the declaration, the observation that would make
the unit wrong. `Security=High` says a unit is risky, which is a set and not a test; the
criterion is the test. It is required where `Security` is `High` or `Critical`, permitted
elsewhere, and `hairs assurance check --root .` names every unit that owes one and carries none.

The line is a comment, so it is outside every fingerprint by construction: rewording a
criterion moves no recorded value here, in a file header or in
`hairs.manifest.json`, and invalidates nothing. That is the intended reading - a
criterion is an instruction to whoever reads the unit, not part of what a review is bound to.

## Exemption

Exemption is decided by one predicate in `CSharpAssuranceScanner`, not per unit, so
that the rule is reviewable in one place rather than in several hundred.

| Case | Units |
|---|---:|
| TrivialPropertyOrAccessor | 33 |
| ParameterAssigningConstructor | 4 |
| TrivialExpressionBodiedMember | 1 |
| CompilerSuppliedRecordOrEnumMember | 82 |
| DelegatingOverrideOrOperator | 0 |
| InsideAssemblyMarker | 0 |
| FieldDeclaringStorage | 21 |
| EnumMemberOfADeclaredVocabulary | 77 |
| DeclaredInSource | 0 |

## Per-unit exemptions

| Metric | Value |
|---|---:|
| Per-unit exemptions | 0 |

A per-unit `EXEMPT=<reason>` line exempts one unit by a reason a human wrote, for what the
predicate cannot see. Nothing mechanical checks that the reason is true, that it describes
the unit it sits on, or that it says anything at all, so every use is counted and named
here.

No unit in this component states a per-unit exemption.

## Files not covered

No file under a covered project's directory, and no file a covered project compiles in
through a `<Compile Include>` it states, is left out of the record.

## Change detection

`hairs.manifest.json` lists **every** code unit in the 2 covered assemblies -
971 of them, exempt and relevant alike - with the fingerprint of its declaration.
This manifest is a change-detection record, not a review. A unit listed there is watched, not reviewed:
the entry records what the declaration's tokens hashed to when the generator last ran, and
nothing else. What the manifest adds is that a unit the exemption predicate treats as
trivial is no longer invisible: a semantic change to one moves a value in a generated file
the check compares byte for byte. `hairs assurance check --root .` holds the manifest to the tree.

Beside the units it lists **every covered file** - 57 of them - with a
fingerprint over the complete token stream of its compilation unit. A unit entry exists only
for a declaration kind the scanner enumerates, and an enumeration is a whitelist: an
`[assembly: ...]` attribute is a member of nothing and can be in no unit at all.
Nothing in a covered file can change without something moving here, whatever kind of declaration it is. Comments are outside the stream, because a token's
text is its own characters, so the generated header above and the annotation lines below move
no file fingerprint - which is what lets one generation be a fixed point.

## Verification

The generator and the check are one computation: `hairs assurance check --root .` works out what the
generator would write and compares it with the tree byte for byte, so a record edited by
hand, or left behind by code that moved, is reported rather than trusted.

| Mode | Command | Effect |
|---|---|---|
| Generate | `hairs assurance generate --root .` | Fills every `Fingerprint=TBF`, refreshes a decision the code has outrun into `STALE; Previous=...`, rewrites the generated headers, `HUMAN_REVIEW.md`, `hairs.manifest.json` and this file. |
| Check | `hairs assurance check --root .` | Reports every generated artefact that is not byte-identical to what the generator would produce, every relevant unit with no annotation, every annotation this system cannot read, every fingerprint out of date and every unit at the top of the security vocabulary without a criterion. |
| Release | `hairs assurance check --root . --release` | The check, and additionally every relevant unit left in a state that blocks a release. |

The fingerprint is six hex characters - 24 bits - of SHA-256 over the declaration's token
texts, joined by single spaces. Trivia is excluded because a token's text is its own
characters and never the comments or whitespace around it, so `dotnet format` moves no
fingerprint and an annotation is never part of what it describes. The value answers whether a
unit changed since it was reviewed. It is not a collision-free identifier across units and it
is not a cryptographic commitment.
