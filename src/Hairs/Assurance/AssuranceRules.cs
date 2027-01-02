// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0
//
// HAIRS Code Assurance
// --------------------
// Relevant units:   15
// Annotated:        15/15
// Exempt:           1
// Human-reviewed:   0/15
// IP risk:          Low
// Security risk:    High
// Criteria:         15/13
// Resource impact:  5/10 max
// Unverified:       15
//
// GENERATED - DO NOT EDIT MANUALLY

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hairs.Assurance;

/// <summary>
/// The checks the owning component applies to one annotation block, ported with
/// its problem strings word for word.
///
/// They are here rather than in the command-line tool because they are part of
/// the format, not of any one tool. A block that fails them is one the owning
/// component reports, so a tool that writes a block must run them over what it
/// is about to write.
/// </summary>
// Hairs-AI:           Origin=AI; IP=Low; Security=High; Resources=5; Fingerprint=BBF1D1
// Hairs-Falsified-If: a criterion, exemption reason or Spec value containing a claim phrase passes VocabularyProblems with no problem
// Hairs-Human:        PENDING
public static partial class AssuranceRules
{
    /// <summary>
    /// The words of a review claim, matched case-insensitively. Bare
    /// <c>reviewed</c> is deliberately absent: "since it was reviewed" describes
    /// what a fingerprint is for and is not a claim that anything was.
    /// </summary>
    // Hairs-AI:           Origin=AI; IP=None; Security=High; Resources=0; Fingerprint=C1DD35
    // Hairs-Falsified-If: a term of the J9 list is missing here, so a generated line using it passes this tool's check
    // Hairs-Human:        PENDING
    public static readonly IReadOnlyList<string> ReviewClaimTerms =
    [
        "verified",
        "approved",
        "approval",
        "reviewer",
        "reviewed by",
        "reviewed-by",
        "human reviewed",
        "human-reviewed",
        "humanreviewed",
        "eligible for release",
        "signed off",
        "sign-off",
        "certified",
        "attested",
    ];

    /// <summary>The security values that oblige a unit to carry a falsification criterion.</summary>
    // Hairs-AI:           Origin=AI; IP=None; Security=High; Resources=0; Fingerprint=DE9342
    // Hairs-Falsified-If: the list lacks High or Critical, so a block at that level passes without a criterion line
    // Hairs-Human:        PENDING
    public static readonly IReadOnlyList<string> SecurityRequiringACriterion = ["High", "Critical"];

    /// <summary>
    /// The security values below High, whose blocks the rubric writes without a
    /// criterion: below High, the observation that would prove a unit wrong is
    /// rarely more than the unit restated.
    /// </summary>
    // Hairs-AI:           Origin=AI; IP=None; Security=High; Resources=0; Fingerprint=8B2E2B
    // Hairs-Falsified-If: the list holds High or Critical, so prune takes the criterion off a block at the top of the vocabulary and insert refuses one there
    // Hairs-Human:        PENDING
    public static readonly IReadOnlyList<string> SecurityWritingNoCriterion = ["None", "Low", "Medium"];

    /// <summary>
    /// Every problem with a falsification criterion, or nothing when it is
    /// well formed or absent.
    ///
    /// A criterion names one observation that would make the unit wrong. It is
    /// prose: one of this format's own fields written there (<c>Security=Low</c>,
    /// <c>Fingerprint=...</c>) would be an unchecked claim sitting where a
    /// reader takes it for a checked one, so it is refused. Comparisons written
    /// with <c>==</c>, <c>!=</c>, <c>&lt;=</c> or <c>&gt;=</c> are prose.
    /// A criterion also never says that somebody looked (<see cref="ReviewClaimsIn"/>).
    /// </summary>
    // Hairs-AI:           Origin=AI; IP=Low; Security=High; Resources=5; Fingerprint=1B72D8
    // Hairs-Falsified-If: a criterion stating one of the format's field names followed by an equals sign and a value yields no problem
    // Hairs-Human:        PENDING
    public static IEnumerable<string> CriterionProblems(string? criterion)
    {
        if (criterion is null)
            yield break;

        if (criterion.Length == 0)
        {
            yield return $"{AssuranceVocabulary.FalsifiedIfMarker} carries no criterion";
            yield break;
        }

        Match field = FieldOnACriterion().Match(criterion);
        if (field.Success)
        {
            yield return $"{AssuranceVocabulary.FalsifiedIfMarker} states the field {field.Value}, " +
                "and a falsification criterion is prose, not data";
        }

        foreach (string term in ReviewClaimsIn(criterion))
        {
            yield return $"{AssuranceVocabulary.FalsifiedIfMarker} claims a review by saying '{term}', " +
                "and a falsification criterion states what would make the unit wrong, never that anyone read it";
        }
    }

    /// <summary>
    /// Every problem with the reason of an <c>EXEMPT=</c> field beyond its
    /// shape: a reason says why a unit needs no review, and never that it had
    /// one. The report prints every reason, so a claim here would be printed
    /// there as though the record held it.
    /// </summary>
    // Hairs-AI:           Origin=AI; IP=Low; Security=High; Resources=5; Fingerprint=320DC4
    // Hairs-Falsified-If: an exemption reason containing a claim phrase yields no problem
    // Hairs-Human:        PENDING
    public static IEnumerable<string> ExemptionReasonProblems(string? reason)
    {
        if (reason is null)
            yield break;

        foreach (string term in ReviewClaimsIn(reason))
        {
            yield return $"EXEMPT={reason} claims a review by saying '{term}', and an exemption states why a unit " +
                "needs no review, never that it had one";
        }
    }

    /// <summary>
    /// Every problem with a <c>Spec=</c> value beyond its shape: it cites what
    /// the unit implements, and never who read it.
    /// </summary>
    // Hairs-AI:           Origin=AI; IP=Low; Security=High; Resources=5; Fingerprint=19E322
    // Hairs-Falsified-If: a Spec value containing a claim phrase yields no problem
    // Hairs-Human:        PENDING
    public static IEnumerable<string> SpecProblems(string? spec)
    {
        if (spec is null)
            yield break;

        foreach (string term in ReviewClaimsIn(spec))
        {
            yield return $"Spec={spec} claims a review by saying '{term}', and a Spec cites what the unit " +
                "implements, never who read it";
        }
    }

    /// <summary>
    /// The review claims a piece of assessment prose makes, each once, in lower
    /// case, in the order they appear.
    /// Matched as whole words, so <c>unverified</c> and <c>verification</c>
    /// are not claims.
    /// </summary>
    // Hairs-AI:           Origin=AI; IP=Low; Security=High; Resources=5; Fingerprint=0C28B4
    // Hairs-Falsified-If: a claim phrase the expression matches is left out of the returned list, so the text carrying it is accepted
    // Hairs-Human:        PENDING
    public static IReadOnlyList<string> ReviewClaimsIn(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var terms = new List<string>();
        foreach (Match match in ReviewClaim().Matches(text))
        {
            string term = WhitespaceRun().Replace(match.Value.ToLowerInvariant(), " ");
            if (!terms.Contains(term, StringComparer.Ordinal))
                terms.Add(term);
        }

        return terms;
    }

    /// <summary>
    /// Every problem with a parsed block's values, criterion first. Empty means
    /// well formed. The block must have been read with
    /// <see cref="AssuranceAnnotation.TryParseStrict"/>; the lenient parse keeps
    /// shapes this would misreport.
    /// </summary>
    // Hairs-AI:           Origin=AI; IP=Low; Security=High; Resources=5; Fingerprint=FDC4E0
    // Hairs-Falsified-If: a non-exempt block missing one of the five required fields yields no problem
    // Hairs-Human:        PENDING
    public static IEnumerable<string> VocabularyProblems(AssuranceAnnotation annotation)
    {
        ArgumentNullException.ThrowIfNull(annotation);

        foreach (string problem in CriterionProblems(annotation.HasCriterionLine ? annotation.Criterion : null))
            yield return problem;

        if (annotation.ExemptReason is { } reason)
        {
            if (reason.Length == 0)
                yield return "EXEMPT carries no reason";

            if (annotation.Fields.Count > 1)
                yield return "EXEMPT is stated beside other fields; an exemption is not an assessment";

            foreach (string problem in ExemptionReasonProblems(reason))
                yield return problem;

            yield break;
        }

        foreach (string required in AssuranceVocabulary.RequiredFields)
        {
            if (annotation.Field(required) is null)
                yield return $"no {required} field";
        }

        foreach (AssuranceField field in annotation.Fields)
        {
            string? problem = field.Key switch
            {
                "Origin" => Closed(field.Value, AssuranceVocabulary.OriginValues),
                "IP" => Closed(field.Value, AssuranceVocabulary.IpRiskValues),
                "Security" => Closed(field.Value, AssuranceVocabulary.SecurityRiskValues),
                "Resources" => TryParseResources(field.Value, out _) ? null : "is not an integer 0 to 10",
                "CS" => TryParseScore(field.Value, out _) ? null : "is not an integer 0 to 10",
                "CL" => TryParseScore(field.Value, out _) ? null : "is not an integer 0 to 10",
                "Fingerprint" => string.Equals(field.Value, AssuranceVocabulary.ToBeFilled, StringComparison.Ordinal) ||
                    AssuranceVocabulary.IsWellFormedFingerprint(field.Value) || AssuranceVocabulary.IsShortFingerprint(field.Value)
                    ? null
                    : $"is neither {AssuranceVocabulary.ToBeFilled} nor {AssuranceVocabulary.FingerprintWidth} uppercase hex characters",
                "Spec" => field.Value.Length == 0 ? "is empty" : null,
                _ => "is not a field this system defines",
            };

            if (problem is not null)
                yield return $"{field.Key}={field.Value} {problem}";
        }

        foreach (string problem in SpecProblems(annotation.Field("Spec")))
            yield return problem;

        static string? Closed(string value, string[] allowed) =>
            allowed.Contains(value, StringComparer.Ordinal)
                ? null
                : $"is outside its vocabulary ({string.Join(", ", allowed)})";
    }

    /// <summary>
    /// True when a block that is not an exemption states a security risk that
    /// obliges it to carry a criterion.
    /// </summary>
    // Hairs-AI:           Origin=AI; IP=Low; Security=High; Resources=1; Fingerprint=1B1FA3
    // Hairs-Falsified-If: a non-exempt block whose security value is High or Critical returns false
    // Hairs-Human:        PENDING
    public static bool RequiresFalsificationCriterion(AssuranceAnnotation annotation)
    {
        ArgumentNullException.ThrowIfNull(annotation);

        return annotation.ExemptReason is null &&
            annotation.Field("Security") is { } security &&
            SecurityRequiringACriterion.Contains(security, StringComparer.Ordinal);
    }

    /// <summary>
    /// True when a block that is not an exemption is assessed below High and
    /// carries a criterion line all the same.
    /// </summary>
    // Hairs-AI:           Origin=AI; IP=Low; Security=High; Resources=1; Fingerprint=C3A4FA
    // Hairs-Falsified-If: a block that states an exemption, or one assessed High, is answered true, so prune takes its criterion line
    // Hairs-Human:        PENDING
    public static bool CarriesCriterionBelowHigh(AssuranceAnnotation annotation)
    {
        ArgumentNullException.ThrowIfNull(annotation);

        return annotation.ExemptReason is null &&
            annotation.HasCriterionLine &&
            annotation.Field("Security") is { } security &&
            SecurityWritingNoCriterion.Contains(security, StringComparer.Ordinal);
    }

    /// <summary>Reads an assessment score: an integer from 0 to 10.</summary>
    // Hairs-AI:           Origin=AI; IP=None; Security=Medium; Resources=1; Fingerprint=F643F9
    // Hairs-Human:        PENDING
    public static bool TryParseScore(string? value, out int score)
    {
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out score) &&
            score is >= 0 and <= 10)
        {
            return true;
        }

        score = 0;
        return false;
    }

    /// <summary>Reads a <c>Resources</c> value: an integer from 0 to 10.</summary>
    // Hairs-AI:           Origin=AI; IP=Low; Security=Medium; Resources=1; Fingerprint=8249CA
    // Hairs-Falsified-If: a value of 11 or -1 is accepted, or the answer for 7 changes with the machine's current culture
    // Hairs-Human:        PENDING
    public static bool TryParseResources(string? value, out int resources) =>
        TryParseScore(value, out resources);

    /// <summary>
    /// One of this format's fields written as <c>Key=Value</c>: a field name of
    /// the machine or the human line, in any case, an <c>=</c> that is not part
    /// of a comparison operator, and a value.
    /// </summary>
    // Hairs-AI:           Origin=AI; IP=Low; Security=High; Resources=3; Fingerprint=C35448
    // Hairs-Falsified-If: a format field name followed by an equals sign and a value, written in lower case or with spaces around the sign, is not matched
    // Hairs-Human:        PENDING
    [GeneratedRegex(
        @"(?<![=!<>\w.-])\b(?:Origin|Spec|IP|Security|Resources|CS|CL|Fingerprint|EXEMPT|Previous)\s*=\s*(?![=])\S+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FieldOnACriterion();

    /// <summary>A review claim as a whole word or phrase. See <see cref="ReviewClaimsIn"/>.</summary>
    // Hairs-AI:           Origin=AI; IP=Low; Security=High; Resources=3; Fingerprint=897B3A
    // Hairs-Falsified-If: a claim phrase written in mixed case, or with a tab between its two words, is not matched
    // Hairs-Human:        PENDING
    [GeneratedRegex(
        @"\b(?:verified|approv(?:e|es|ed|al|als|ing)|reviewers?|reviewed[\s-]+by|human[\s-]*review(?:ed|s)?|eligible\s+for\s+release|sign(?:ed)?[\s-]*off|certified|attested|lgtm|looks\s+good\s+to\s+me|checked[\s-]+by)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReviewClaim();

    // Hairs-AI:           Origin=AI; IP=None; Security=Low; Resources=3; Fingerprint=799B4C
    // Hairs-Falsified-If: a tab or line break inside a matched claim phrase survives normalisation, so one claim is listed under two spellings
    // Hairs-Human:        PENDING
    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRun();

    /// <summary>One relevant member of a type declaration, for checking type-level falsification criteria.</summary>
    public readonly record struct AssuranceMemberCriterion(string SimpleName, string? FalsifiedIf);

    /// <summary>True when <paramref name="kind"/> names a type declaration (<c>class</c>, <c>struct</c>, <c>interface</c>, <c>record</c>).</summary>
    public static bool IsTypeKind(string kind) =>
        kind is "class" or "struct" or "interface" or "record" or "record struct";

    /// <summary>
    /// Extracts the direct or nested members of <paramref name="typeName"/> from <paramref name="units"/>,
    /// pairing each with its simple identifier and criterion.
    /// </summary>
    public static IReadOnlyList<AssuranceMemberCriterion> MemberCriteriaFor<T>(
        string typeName,
        IEnumerable<T> units,
        Func<T, string> nameOf,
        Func<T, bool> isRelevantOf,
        Func<T, string?> criterionOf)
    {
        ArgumentNullException.ThrowIfNull(typeName);
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(nameOf);
        ArgumentNullException.ThrowIfNull(isRelevantOf);
        ArgumentNullException.ThrowIfNull(criterionOf);

        string stripped = StripTypeSuffix(typeName);
        string exactPrefix = StripDisambiguation(typeName) + ".";
        string strippedPrefix = stripped + ".";

        var members = new List<AssuranceMemberCriterion>();
        foreach (T unit in units)
        {
            if (!isRelevantOf(unit))
                continue;

            string name = nameOf(unit);
            string? relative = name.StartsWith(exactPrefix, StringComparison.Ordinal)
                ? name[exactPrefix.Length..]
                : name.StartsWith(strippedPrefix, StringComparison.Ordinal)
                    ? name[strippedPrefix.Length..]
                    : null;

            if (relative is null)
                continue;

            string simple = SimpleMemberName(relative);
            if (simple.Length > 0)
                members.Add(new AssuranceMemberCriterion(simple, criterionOf(unit)));
        }

        return members;
    }

    /// <summary>
    /// Problems with a type declaration's falsification criterion when it merely copies or scopes
    /// itself to one of the type's own members despite declaring multiple relevant members.
    /// </summary>
    public static IEnumerable<string> TypeCriterionProblems(
        string typeName,
        string typeKind,
        string? criterion,
        IReadOnlyList<AssuranceMemberCriterion> members)
    {
        ArgumentNullException.ThrowIfNull(typeName);
        ArgumentNullException.ThrowIfNull(typeKind);
        ArgumentNullException.ThrowIfNull(members);

        if (string.IsNullOrWhiteSpace(criterion) || !IsTypeKind(typeKind) || members.Count < 2)
            yield break;

        string trimmed = criterion.Trim();
        string typeSimpleName = SimpleTypeName(typeName);
        int membersWithCriteria = members.Count(static member => !string.IsNullOrWhiteSpace(member.FalsifiedIf));

        if (membersWithCriteria >= 2)
        {
            foreach (AssuranceMemberCriterion member in members)
            {
                if (!string.IsNullOrWhiteSpace(member.FalsifiedIf) &&
                    string.Equals(trimmed, member.FalsifiedIf.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    yield return $"{AssuranceVocabulary.FalsifiedIfMarker} copies member '{member.SimpleName}' onto " +
                        $"{typeKind} '{typeSimpleName}', which declares {membersWithCriteria.ToString(CultureInfo.InvariantCulture)} " +
                        $"members with criteria; state a {typeKind}-level invariant";
                    yield break;
                }
            }
        }

        foreach (AssuranceMemberCriterion member in members)
        {
            if (!StartsWithMemberName(trimmed, member.SimpleName, typeSimpleName, out string remainder))
                continue;

            string afterTrimmed = remainder.TrimStart();
            bool hasSignature = remainder.Length > 0 && remainder[0] == '(';
            bool isSingleMemberForm =
                afterTrimmed.StartsWith("differs from ", StringComparison.OrdinalIgnoreCase) ||
                afterTrimmed.StartsWith("is not slot ", StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(member.FalsifiedIf) &&
                 string.Equals(afterTrimmed, member.FalsifiedIf.Trim(), StringComparison.OrdinalIgnoreCase));

            if ((hasSignature || isSingleMemberForm) &&
                !MentionsAnotherMember(trimmed, member.SimpleName, typeSimpleName, members))
            {
                yield return $"{AssuranceVocabulary.FalsifiedIfMarker} names only member '{member.SimpleName}' on " +
                    $"{typeKind} '{typeSimpleName}', which declares {members.Count.ToString(CultureInfo.InvariantCulture)} " +
                    $"relevant members; state a {typeKind}-level invariant";
                yield break;
            }
        }
    }

    private static string StripDisambiguation(string name)
    {
        int hash = name.LastIndexOf('#');
        if (hash > 0 && int.TryParse(name[(hash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out _))
            return name[..hash];

        return name;
    }

    private static string StripTypeSuffix(string name)
    {
        string bare = StripDisambiguation(name);
        int angle = bare.IndexOf('<');
        return angle >= 0 ? bare[..angle] : bare;
    }

    private static string SimpleTypeName(string qualifiedName)
    {
        string bare = StripTypeSuffix(qualifiedName);
        int dot = bare.LastIndexOf('.');
        return dot >= 0 ? bare[(dot + 1)..] : bare;
    }

    private static string SimpleMemberName(string relativeName)
    {
        int cut = relativeName.IndexOfAny(['(', '<', '[', '#']);
        string head = cut >= 0 ? relativeName[..cut] : relativeName;
        int dot = head.LastIndexOf('.');
        string simple = dot >= 0 ? head[(dot + 1)..] : head;
        return simple.Length > 0 && (char.IsLetter(simple[0]) || simple[0] == '_') ? simple : string.Empty;
    }

    private static bool StartsWithMemberName(
        string criterion, string memberSimpleName, string typeSimpleName, out string remainder)
    {
        remainder = string.Empty;
        if (!criterion.StartsWith(memberSimpleName, StringComparison.Ordinal) ||
            criterion.Length <= memberSimpleName.Length)
        {
            return false;
        }

        char next = criterion[memberSimpleName.Length];
        if (string.Equals(memberSimpleName, typeSimpleName, StringComparison.Ordinal))
        {
            if (next != '(')
                return false;
        }
        else if (next != '(' && !char.IsWhiteSpace(next))
        {
            return false;
        }

        remainder = criterion[memberSimpleName.Length..];
        return true;
    }

    private static bool MentionsAnotherMember(
        string criterion,
        string primaryMember,
        string typeSimpleName,
        IReadOnlyList<AssuranceMemberCriterion> members)
    {
        foreach (AssuranceMemberCriterion other in members)
        {
            if (string.Equals(other.SimpleName, primaryMember, StringComparison.Ordinal) ||
                string.Equals(other.SimpleName, typeSimpleName, StringComparison.Ordinal))
            {
                continue;
            }

            if (Regex.IsMatch(criterion, $@"\b{Regex.Escape(other.SimpleName)}\b", RegexOptions.CultureInvariant))
                return true;
        }

        return false;
    }
}
