// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using Hairs.Assurance;
using Hairs.Language.CSharp;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Hairs.Cli.Assurance;

internal sealed partial class DeterministicVerification
{
    internal const string Ruleset = "HAIRS.CSharp.Declaration";
    internal const string RulesetVersion = "1.3.0";
    private const string Constant = "literal-constant-declaration";
    private const string Native = "native-api-declaration-syntax";
    private const string Win32 = "win32-pinvoke";
    private const string Win32Constant = "win32-constant";
    private const string Win32Interface = "win32-com-interface";
    private const string Win32Struct = "win32-struct";
    private const string Win32Delegate = "win32-delegate";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
    };

    /// <param name="ReferenceFile">With <paramref name="ReferenceFingerprint"/>, the short form for a single catalog.</param>
    internal sealed record Policy(
        int Schema, string? Reviewer, string? RulesetVersion, string? ReferenceFile,
        string? ReferenceFingerprint, string? VerifierFingerprint, Pin[]? References = null);

    /// <summary>One catalog, and the content of it that a person approved.</summary>
    internal sealed record Pin(string? File, string? Fingerprint);

    /// <summary>One catalog as it was read.</summary>
    internal sealed record Source(string File, string? Reference, string? Version, int Tier, string Fingerprint);

    /// <param name="Metadata">The metadata for all entries that do not name their own.</param>
    /// <param name="Unrelated">Declarations that only have the name of something in the source, so that a draft leaves them
    /// out. Only the file, the assembly and the subject count here, but a whole entry can be moved to this list.</param>
    internal sealed record Catalog(int Schema, string? Reference, string? Version, int Tier, Entry[]? Entries,
        Win32PInvoke.Snapshot? Metadata = null, Entry[]? Unrelated = null);

    internal sealed record Entry(string? File, string? Assembly, string? Subject, string? Scope,
        string? Locator, string? Declaration, Win32PInvoke.Reference? Win32);

    internal sealed record Evidence(string File, string Assembly, string Subject, string Scope,
        string Locator, string Catalog, string? SourceFingerprint, string Result, bool HumanReviewRequired,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Line = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Problem = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<Win32PInvoke.Property>? Properties = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Win32PInvoke.Evidence? Win32 = null);

    /// <summary>An import, a COM interface, a struct, a delegate or a constant that no catalog mentions.</summary>
    internal sealed record Unreferenced(string File, string Assembly, string Subject, string Kind, int Line);

    /// <summary>The rule for code that contradicts its approved reference, and for a policy that cannot be applied.</summary>
    internal const string Rule = "J12";

    /// <summary>The .NET version HAIRS runs on. The verifier fingerprint does not cover it.</summary>
    internal static string Runtime => RuntimeInformation.FrameworkDescription;

    private readonly string policyPath;

    private DeterministicVerification(string policyPath) => this.policyPath = policyPath;

    internal string? Reviewer { get; private set; }
    internal List<Source> References { get; } = [];
    internal string? VerifierFingerprint { get; private set; }
    internal string? Problem { get; private set; }
    /// <summary>The pinned files that are missing or differ from their pin, with the number of entries that need them.</summary>
    private readonly List<(string Catalog, string Problem, int Entries)> changedPins = [];

    internal List<Evidence> Results { get; } = [];
    internal List<Unreferenced> WithoutReference { get; } = [];
    internal HashSet<AssuranceCorpusUnit> ReleaseCredits { get; } = [];

    /// <param name="symbols">The preprocessor symbols of the component, or null for the default ones.</param>
    internal static DeterministicVerification Run(string root, string policyPath, AssurancePlan plan,
        ComponentSourceSet sources, IReadOnlyList<string>? symbols, Win32PInvoke.BuildSelection build)
    {
        var report = new DeterministicVerification(policyPath);
        try
        {
            report.VerifierFingerprint = FingerprintVerifier();
            Policy policy = Read<Policy>(policyPath, ReadInput(root, policyPath));
            report.Reviewer = policy.Reviewer;
            Pin[] pins = policy.References ?? (policy.ReferenceFile is null ? [] : [new(policy.ReferenceFile, policy.ReferenceFingerprint)]);
            report.Problem = Unusable(policy, pins);
            if (report.Problem is not null)
                return report;

            var catalogs = new List<(string File, Catalog Catalog)>();
            var outdated = new List<Source>();
            foreach (Pin pin in pins)
            {
                byte[] bytes = ReadInput(root, pin.File);
                Catalog catalog = Complete(Read<Catalog>(pin.File!, bytes));
                catalogs.Add((pin.File!, catalog));
                string[] accepted = Pins(bytes);
                bool pinned = accepted.Contains(pin.Fingerprint);
                var source = new Source(pin.File!, catalog.Reference, catalog.Version, catalog.Tier, pinned ? pin.Fingerprint! : accepted[0]);
                report.References.Add(source);
                if (!pinned)
                    outdated.Add(source);
            }

            report.Problem = catalogs.Select(item => Unusable(item.File, item.Catalog)).FirstOrDefault(problem => problem is not null)
                ?? report.Unapproved(policy, outdated);
            if (report.Problem is null)
            {
                using var win32 = new Win32PInvoke(root);
                report.Compare(plan, catalogs, ProjectsOf(root, plan, sources, build), win32);
                report.ListWithoutReference(plan, symbols, catalogs.SelectMany(item => item.Catalog.Entries!));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            report.Problem = exception.Message;
        }

        return report;
    }

    /// <summary>
    /// What nobody may overlook, whoever signed the declaration: a contradiction with an approved
    /// reference, and a policy that compares nothing because it cannot be applied.
    /// </summary>
    internal IEnumerable<AssuranceViolation> Violations()
    {
        if (Problem is { } problem)
        {
            yield return new AssuranceViolation(Rule, policyPath, null,
                $"{policyPath} cannot be applied, so nothing was compared with a reference. {problem}");
        }

        foreach (var (catalog, changed, entries) in changedPins)
        {
            yield return new AssuranceViolation(Rule, catalog, null,
                FormattableString.Invariant($"{catalog} cannot be applied in full, so {entries} of its entries could not be compared. ") +
                $"{changed} Restore the file, or have a person approve the new one.");
        }

        foreach (Evidence evidence in Results.Where(evidence => evidence.Result == "failed"))
        {
            Source source = References.Single(reference => reference.File == evidence.Catalog);
            string[] differences = [.. (evidence.Win32?.Properties ?? evidence.Properties ?? [])
                .Where(property => property.Result == "failed").Select(property => Difference(Readable(evidence, property)))];
            string more = differences.Length > Listed ? FormattableString.Invariant($"; and {differences.Length - Listed} more") : "";
            yield return new AssuranceViolation(Rule, evidence.File, evidence.Line,
                $"{evidence.Subject} contradicts its approved reference ({source.Reference} {source.Version}, {evidence.Locator}): " +
                $"{string.Join("; ", differences.Take(Listed))}{more}. Correct the declaration, or have a person approve a corrected reference.");
        }
    }

    /// <summary>How many differences of one declaration are printed. An enum can have thousands of members.</summary>
    internal const int Listed = 10;

    /// <summary>A property for a person. The report keeps the codes in the layout of a structure.</summary>
    internal static Win32PInvoke.Property Readable(Evidence evidence, Win32PInvoke.Property property) =>
        evidence.Win32 is null || !IsLayout(property) ? property : property with
        {
            Expected = property.Expected is { } expected ? Win32PInvoke.InCSharp(expected) : null,
            Actual = property.Actual is { } actual ? Win32PInvoke.InCSharp(actual) : null,
        };

    private static bool IsLayout(Win32PInvoke.Property property) => property.Name == "layout" || property.Name.EndsWith(".layout", StringComparison.Ordinal);

    private static string Difference(Win32PInvoke.Property property)
    {
        var (expected, actual) = Parts(property.Expected ?? "nothing", property.Actual ?? "nothing");
        return $"{property.Name} is {actual}, and the reference says {expected}" + (property.Reason is { } reason ? $" ({Visible(reason).TrimEnd('.')})" : "");
    }

    /// <summary>Two different values for a person. A layout or a text can be longer than anybody reads.</summary>
    internal static (string Expected, string Actual) Parts(string expected, string actual)
    {
        int start = 0;
        if (Math.Max(expected.Length, actual.Length) > Shown)
        {
            // Show the place where two long values part, with a little of what comes before.
            int first = expected.Zip(actual).TakeWhile(pair => pair.First == pair.Second).Count();
            start = Math.Max(0, first - Shown / 4);
        }

        return (Part(expected), Part(actual));

        string Part(string value) => Visible((start == 0 ? "" : "...") + value[Math.Min(start, value.Length)..Math.Min(start + Shown, value.Length)] +
            (value.Length > start + Shown ? "..." : ""));
    }

    private const int Shown = 200;

    /// <summary>
    /// The text in printable ASCII, because two different letters, or a letter and its accent, can look the same,
    /// and a line break would start a line of its own.
    /// </summary>
    internal static string Visible(string value) =>
        string.Concat(value.Select(character => character is >= ' ' and < (char)0x7F ? character.ToString() : $"\\u{(int)character:X4}"));

    private static string? Unusable(Policy policy, Pin[] pins) =>
        policy.Schema != 1 ? "Its schema must be 1."
        : string.IsNullOrWhiteSpace(policy.Reviewer) ? "It names no reviewer."
        : policy.References is not null && (policy.ReferenceFile ?? policy.ReferenceFingerprint) is not null
            ? "It can use references or referenceFile, but not both."
        : pins.Length == 0 ? "It names no reference catalog."
        : pins.Any(static pin => string.IsNullOrWhiteSpace(pin?.File)) ? "One of its references names no file."
        : pins.GroupBy(static pin => pin.File, StringComparer.Ordinal).FirstOrDefault(static group => group.Count() > 1) is { } repeated
            ? $"It names {repeated.Key} twice."
        : null;

    private static string? Unusable(string path, Catalog catalog)
    {
        if (catalog.Schema != 1)
            return $"The schema of {path} must be 1.";
        if (string.IsNullOrWhiteSpace(catalog.Reference) || string.IsNullOrWhiteSpace(catalog.Version))
            return $"{path} does not name its reference and version.";
        if (catalog.Tier is < 1 or > 2)
            return $"{path} has tier {catalog.Tier}. Only a primary source (tier 1) or an official one derived from it (tier 2) can be used.";
        if (catalog.Entries is not { } entries || entries.Length == 0 && catalog.Unrelated is not { Length: > 0 })
            return $"{path} has no entries.";
        if (catalog.Unrelated?.Any(static entry => string.IsNullOrWhiteSpace(entry?.File) || string.IsNullOrWhiteSpace(entry.Assembly) || string.IsNullOrWhiteSpace(entry.Subject)) == true)
            return $"One of the unrelated declarations in {path} has no file, assembly or subject.";
        int invalid = Array.FindIndex(entries, static entry => !Valid(entry));
        return invalid < 0 ? null : FormattableString.Invariant($"Entry {invalid + 1} of {path} is incomplete or has an unknown scope.");
    }

    // A catalog can name its metadata once for all entries.
    private static Catalog Complete(Catalog catalog) => catalog.Metadata is not { } metadata ? catalog : catalog with
    {
        Entries = catalog.Entries?.Select(entry => entry is { Win32: { Metadata: null } win32 }
            ? entry with { Win32 = win32 with { Metadata = metadata } } : entry).ToArray(),
    };

    // Name each pin that is out of date, with the value a person has to check.
    private string? Unapproved(Policy policy, List<Source> outdated)
    {
        var changed = new List<string>();
        if (policy.RulesetVersion != RulesetVersion)
            changed.Add($"It approves ruleset {policy.RulesetVersion}, and this is ruleset {RulesetVersion}.");
        if (policy.VerifierFingerprint != VerifierFingerprint)
            changed.Add($"It does not approve this build of HAIRS, whose verifier fingerprint is {VerifierFingerprint}.");
        changed.AddRange(outdated.Select(source => $"It does not approve the current content of {source.File}, whose fingerprint is {source.Fingerprint}."));
        return changed.Count == 0 ? null : string.Join(' ', changed) + " A person has to review the change and approve it there.";
    }

    /// <param name="All">The projects of the component, as the selected build sees them.</param>
    /// <param name="ByFile">The project that HAIRS reads a file with.</param>
    private sealed record ProjectSet(IReadOnlyList<Win32PInvoke.LayoutProject> All, IReadOnlyDictionary<string, Win32PInvoke.LayoutProject> ByFile);

    private static ProjectSet ProjectsOf(string root, AssurancePlan plan, ComponentSourceSet sources, Win32PInvoke.BuildSelection build)
    {
        var files = plan.Files.ToDictionary(file => (file.Source.RelativePath, file.Source.Assembly));
        var sourcesByProject = sources.Files.ToLookup(source => source.Project.RelativePath, StringComparer.Ordinal);
        var projects = sources.Projects.DistinctBy(project => project.RelativePath)
            .ToDictionary(project => project.RelativePath, project =>
                new Win32PInvoke.LayoutProject(project.RelativePath, sourcesByProject[project.RelativePath].Select(source =>
            {
                files.TryGetValue((source.RelativePath, source.Project.AssemblyName), out var planned);
                return (source.RelativePath, planned?.Source.Text, planned is { Indexable: true });
            })), OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var graph = new Win32PInvoke.LayoutProjectGraph(root, projects);
        Win32PInvoke.LayoutProject[] selectedProjects = [.. projects.Keys.Select(path => graph.Resolve(path, build)!)];
        return new(selectedProjects, selectedProjects.SelectMany(project => project.Paths.Select(path => (path, project)))
            .ToDictionary(item => item.path, item => item.project, StringComparer.Ordinal));
    }

    private void Compare(AssurancePlan plan, IReadOnlyList<(string File, Catalog Catalog)> catalogs, ProjectSet projects, Win32PInvoke win32)
    {
        var credits = new List<(int Result, AssuranceCorpusUnit Unit)>();
        var files = plan.Files.ToDictionary(file => (file.Source.RelativePath, file.Source.Assembly));
        foreach (var group in catalogs.SelectMany(item => item.Catalog.Entries!
            .GroupBy(entry => (entry.File!, entry.Assembly!)).Select(entries => (item.File, Entries: entries))))
        {
            var (catalog, entries) = group;
            files.TryGetValue(entries.Key, out AssurancePlannedFile? file);
            projects.ByFile.TryGetValue(entries.Key.Item1, out Win32PInvoke.LayoutProject? project);
            SyntaxTree? tree = file is { Indexable: true } && entries.Any(entry => entry.Scope != Win32)
                ? CSharpSyntaxTree.ParseText(file.Source.Text) : null;
            var units = file?.Before.ToLookup(unit => unit.Name, StringComparer.Ordinal);
            var declarations = tree?.GetRoot().DescendantNodes()
                .OfType<MemberDeclarationSyntax>()
                .ToLookup(node => tree.GetLineSpan(node.Span).StartLinePosition);
            // A file that several projects compile belongs to the first of them.
            string uncovered = file is null && plan.Files.FirstOrDefault(other => other.Source.RelativePath == entries.Key.Item1) is { } elsewhere
                ? $"HAIRS reads this file as part of {elsewhere.Source.Assembly}, but the entry names {entries.Key.Item2}." : Uncovered;
            string? unusable = tree is null ? uncovered
                : file!.Scan.Directives.Any(directive => !IsHarmless(directive.Text)) ? "The file has a directive such as #if, which can change the code."
                : tree.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error) ? "The file does not parse."
                : null;
            // What is compared with Windows is read as the selected build sees it, unless every build sees the same.
            SyntaxTree? selected = file is { Indexable: true } &&
                entries.Any(entry => entry.Scope is Win32 or Win32Interface or Win32Struct or Win32Delegate || entry.Scope == Win32Constant && unusable is not null)
                ? project?.TreeFor(file.Source.RelativePath) : null;
            var selectedUnits = selected is not null &&
                !selected.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                ? project!.UnitsOf(selected) : null;
            string? sourceFingerprint = file is null ? null : Fingerprint(Encoding.UTF8.GetBytes(file.Source.Text));

            foreach (var targets in entries.GroupBy(entry => entry.Subject, StringComparer.Ordinal))
            {
                AssuranceCorpusUnit[] matches = units?[targets.Key!].ToArray() ?? [];
                AssuranceCorpusUnit? unit = matches.Length == 1 ? matches[0] : null;
                MemberDeclarationSyntax? actual = null;
                if (unusable is null && unit is not null)
                {
                    var position = new Microsoft.CodeAnalysis.Text.LinePosition(
                        unit.Line - 1, unit.Candidate.Unit.DeclarationColumn);
                    var candidates = declarations![position];
                    actual = candidates.Count() == 1 ? candidates.First() : null;
                }

                foreach (Entry entry in targets)
                {
                    string? severalEntries = targets.Count() > 1 ? $"{catalog} has several entries for this declaration." : null;
                    if (entry.Scope is Win32 or Win32Interface or Win32Struct or Win32Delegate or Win32Constant)
                    {
                        // Every build sees a constant in a file without #if, so no build has to be selected.
                        bool usesBuild = entry.Scope != Win32Constant || unusable is not null;
                        ScannedDeclaration[] declared = usesBuild && selectedUnits is not null ? [.. selectedUnits[targets.Key!].Where(IsKind).Take(2)] : [];
                        // The scan numbers equal names, but a build may contain only one of them.
                        if (declared.Length == 0 && usesBuild && unit is not null && selectedUnits is not null)
                            declared = [.. selectedUnits.SelectMany(named => named).Where(IsKind).Where(other => other.Unit.DeclarationLine == unit.Line - 1 &&
                                other.Unit.DeclarationColumn == unit.Candidate.Unit.DeclarationColumn)];
                        MemberDeclarationSyntax? declaration = usesBuild ? declared.SingleOrDefault()?.Declaration : actual;
                        string? doubt = usesBuild && selected is not null
                            ? project!.DoubtAbout(file!.Source.RelativePath, declared is [var only] ? only.Unit.Name : targets.Key!) : null;
                        if (doubt is not null)
                            declaration = null;
                        string? several = severalEntries ?? ((usesBuild ? declared.Length : matches.Length) > 1 ? SeveralDeclarations : null);
                        string missing = !usesBuild ? NoDeclaration
                            : file is not { Indexable: true } || project is null ? uncovered
                            : selected is null ? project.References.SymbolProblem ?? project.References.CompileProblem ??
                                $"{project.Path} does not compile this file in the selected build."
                            : doubt is not null ? doubt
                            : selectedUnits is null ? "The file does not parse."
                            : $"The file has no {entry.Scope switch { Win32 => "method", Win32Interface => "interface", Win32Struct => "struct", Win32Delegate => "delegate", _ => "declaration" }} with this name in the selected build.";
                        NamedValue? value = entry.Scope != Win32Constant ? null : declaration is null ? NamedValue.Missing(missing) : NamedValue.Read(declaration);
                        Win32PInvoke.Evidence? details = several is not null ? null
                            : value is not null ? win32.CheckConstant(value, entry.Win32!, project)
                            : entry.Scope == Win32Interface ? win32.CheckInterface(declaration as InterfaceDeclarationSyntax, entry.Win32!, project, missing, projects.All)
                            : entry.Scope == Win32Struct ? win32.CheckStruct(declaration as TypeDeclarationSyntax, entry.Win32!, project, missing)
                            : entry.Scope == Win32Delegate ? win32.CheckDelegate(declaration as DelegateDeclarationSyntax, entry.Win32!, project, missing)
                            : win32.Check(declaration as MethodDeclarationSyntax, entry.Win32!, project, missing);
                        // With another type, a person has to see whether the value still means the same where it is used.
                        bool counts = !usesBuild && value is { IsUnmistakable: true } && details is { Result: "passed", IsExact: true } && CanCount(unit);
                        if (counts)
                            credits.Add((Results.Count, unit!));
                        Results.Add(new Evidence(entry.File!, entry.Assembly!, entry.Subject!, entry.Scope!, entry.Locator!, catalog,
                            sourceFingerprint, details?.Result ?? "ambiguous", !counts,
                            declared is [var compared] ? compared.Unit.DeclarationLine + 1 : unit?.Line, several, Win32: details));
                        continue;

                        bool IsKind(ScannedDeclaration other) => entry.Scope switch
                        {
                            Win32 => other.Declaration is MethodDeclarationSyntax,
                            Win32Struct => other.Declaration is TypeDeclarationSyntax and not InterfaceDeclarationSyntax,
                            Win32Delegate => other.Declaration is DelegateDeclarationSyntax,
                            _ => true,
                        };
                    }

                    DeclarationFacts expected = DeclarationFacts.Read(SyntaxFactory.ParseMemberDeclaration(entry.Declaration!), entry.Scope == Native, statedOnly: true);
                    DeclarationFacts found = DeclarationFacts.Read(actual, entry.Scope == Native, statedOnly: false,
                        entry.Scope == Native ? project?.MarshallingDoubt : null);
                    string? ambiguous = severalEntries ?? (matches.Length > 1 ? SeveralDeclarations : null);
                    string? problem = ambiguous ?? unusable ?? (unit is null ? NoDeclaration : found.Problem) ??
                        (expected.Problem is { } wrong ? "The declaration in the catalog cannot be used. " + wrong : null);
                    var properties = problem is not null ? null : DeclarationFacts.Compare(expected, found);
                    string result = ambiguous is not null ? "ambiguous" : properties is null ? "incomplete" : Win32PInvoke.Overall(properties);
                    if (properties is not null && result == "incomplete")
                        problem = found.Doubt ?? "HAIRS cannot judge every difference.";
                    bool credit = result == "passed" && entry.Scope == Constant && found.IsUnmistakable && CanCount(unit);

                    if (credit)
                        credits.Add((Results.Count, unit!));

                    Results.Add(new Evidence(entry.File!, entry.Assembly!, entry.Subject!, entry.Scope!, entry.Locator!, catalog,
                        sourceFingerprint, result, !credit, unit?.Line, problem, properties));
                }
            }
        }

        // One file can be the source of hundreds of entries, and not every entry gets as far as reading it.
        foreach (var (file, catalog) in catalogs)
        {
            changedPins.AddRange(catalog.Entries!.Where(entry => entry.Win32 is not null)
                .SelectMany(entry => win32.ChangedSnapshots(entry.Win32!)).GroupBy(problem => problem, StringComparer.Ordinal)
                .Select(problem => (file, problem.Key, problem.Count())));
        }

        // Several catalogs can describe one declaration. It counts for a release only if all of them agree.
        var results = Results.ToLookup(evidence => (evidence.File, evidence.Assembly, evidence.Subject));
        foreach (var (index, unit) in credits)
        {
            if (results[(unit.File, unit.Assembly, unit.Name)].All(evidence => evidence.Result == "passed"))
                ReleaseCredits.Add(unit);
            else
                Results[index] = Results[index] with { HumanReviewRequired = true };
        }
    }

    /// <summary>Whether a match can count for the release of a unit. A person has to judge a risk above Low.</summary>
    private static bool CanCount(AssuranceCorpusUnit? unit) => unit is { State: AssuranceUnitState.HumanPending } &&
        unit.Annotation?.Field("Security") is "None" or "Low" && unit.Annotation?.Field("IP") is "None" or "Low";

    private const string NoDeclaration = "The file has no declaration with this name.";
    private const string Uncovered = "The file is not covered or cannot be read.";
    private const string SeveralDeclarations = "Several declarations have this name.";

    // A comparison says nothing about the declarations that nobody has listed.
    private void ListWithoutReference(AssurancePlan plan, IReadOnlyList<string>? symbols, IEnumerable<Entry> entries)
    {
        var listed = entries.Select(entry => (entry.File, entry.Assembly, entry.Subject)).ToHashSet();
        WithoutReference.AddRange(NamedDeclarations(plan, symbols)
            .Where(found => found.Kind is "import" or "interface" or "struct" or "delegate" or "constant" && !listed.Contains((found.File.Source.RelativePath, found.File.Source.Assembly, found.Unit.Name)))
            .Select(found => new Unreferenced(found.File.Source.RelativePath, found.File.Source.Assembly, found.Unit.Name, found.Kind, found.Unit.DeclarationLine + 1)));
    }

    /// <summary>
    /// The imports, COM interfaces, structs, delegates, constants and enums of a component, whether a catalog mentions them or
    /// not, and the GUIDs and handles that HAIRS cannot read. A struct or a delegate is "plain" if it does not say that it is for
    /// other code than C#.
    /// </summary>
    private static IEnumerable<(AssurancePlannedFile File, MemberDeclarationSyntax Declaration, AssuranceScannedUnit Unit, string Kind)> NamedDeclarations(
        AssurancePlan plan, IReadOnlyList<string>? symbols)
    {
        CSharpParseOptions options = CSharpAssuranceScanner.OptionsFor(symbols ?? CSharpAssuranceScanner.DefaultPreprocessorSymbols);
        foreach (AssurancePlannedFile file in plan.Files.Where(file => file.Indexable))
        {
            SyntaxTree tree = CSharpSyntaxTree.ParseText(file.Source.Text, options);
            foreach (var (declaration, unit, _) in CSharpAssuranceScanner.Units(tree, AssuranceExemptionPredicate.Strict, AssuranceNamedValues.Watched))
            {
                // A GUID or a handle made of literals is a constant in all but name. Some of them are not exempt.
                string? kind = declaration is EnumDeclarationSyntax ? "enum" : Win32PInvoke.IsComInterface(declaration) ? "interface" : Win32PInvoke.KindOfType(declaration) ?? DeclarationFacts.KindOf(declaration) ?? (declaration is not FieldDeclarationSyntax field ? null
                    : unit.Exemption == AssuranceVocabulary.NamedValue || NamedValue.Read(field).Problem is null ? "constant"
                    : NamedValue.CanBeFromWindows(field) ? "unreadable" : null);
                if (kind is not null)
                    yield return (file, declaration, unit, kind);
            }
        }
    }

    // These directives neither select code nor change what a declaration means.
    private static bool IsHarmless(string directive) =>
        directive.TrimStart('#', ' ', '\t').Split(' ', '\t')[0] is "nullable" or "pragma" or "region" or "endregion" or "line" or "warning";

    private static bool Valid(Entry? entry) =>
        entry is not null &&
        !string.IsNullOrWhiteSpace(entry.File) && !string.IsNullOrWhiteSpace(entry.Assembly) &&
        !string.IsNullOrWhiteSpace(entry.Subject) && !string.IsNullOrWhiteSpace(entry.Locator) &&
        (entry.Scope switch
        {
            Constant or Native => !string.IsNullOrWhiteSpace(entry.Declaration) && entry.Win32 is null,
            Win32 => entry.Declaration is null && entry.Win32 is { Member: null, Members: null },
            Win32Constant => entry.Declaration is null && entry.Win32 is { EntryPoint: null, Documentation: null },
            Win32Interface => entry.Declaration is null && entry.Win32 is { EntryPoint: null, Documentation: null, Member: null },
            Win32Struct => entry.Declaration is null && entry.Win32 is { EntryPoint: null, Documentation: null, Member: null, Members: null },
            // A delegate stands for a method or for an export, or for a type of Windows if it names neither.
            Win32Delegate => entry.Declaration is null && entry.Win32 is { Members: null, Member: null } or { Members: null, EntryPoint: null, Documentation: null },
            _ => false,
        });

    private static T Read<T>(string path, byte[] bytes) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(bytes.AsSpan().StartsWith("\uFEFF"u8) ? bytes.AsSpan(3) : bytes, Json)
                ?? throw new JsonException("Expected a JSON object.");
        }
        catch (JsonException exception)
        {
            throw new JsonException($"{path} is not valid: {exception.Message}");
        }
    }

    private static byte[] ReadInput(string root, string? path)
    {
        try
        {
            return File.ReadAllBytes(LocalSnapshot(root, path));
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new IOException($"'{path}' does not exist.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new IOException($"'{path}' cannot be read. {exception.Message}");
        }
    }

    internal static string LocalSnapshot(string root, string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Any(char.IsControl) || path.Contains('\\') || path.Contains(':') ||
            path.Split('/').Any(part => part is "" or "." or ".." || part.Equals(".git", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Expected a component-relative path with forward slashes and without control characters.");

        string full = root;
        foreach (string part in path.Split('/'))
        {
            full = Path.Combine(full, part);
            if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Verification inputs must be regular files under the component root.");
        }

        return full;
    }

    private static string FingerprintVerifier()
    {
        string[] assemblies =
        [
            typeof(DeterministicVerification).Assembly.Location,
            typeof(AssuranceChecks).Assembly.Location,
            typeof(SyntaxNode).Assembly.Location,
            typeof(CSharpSyntaxTree).Assembly.Location,
        ];
        return Fingerprint(Encoding.UTF8.GetBytes(string.Join("\n",
            assemblies.Select(path => Fingerprint(File.ReadAllBytes(path))))));
    }

    internal static string Fingerprint(byte[] bytes) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>
    /// The fingerprints under which a person can have approved this content. The first is the one to show. Git can
    /// change the line endings of a text file on checkout, and neither JSON nor documentation depends on them.
    /// </summary>
    internal static string[] Pins(byte[] bytes)
    {
        if (!Utf8.IsValid(bytes))
            return [Fingerprint(bytes)];

        string text = Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n", StringComparison.Ordinal);
        return [Fingerprint(Encoding.UTF8.GetBytes(text)), Fingerprint(bytes),
            Fingerprint(Encoding.UTF8.GetBytes(text.Replace("\n", "\r\n", StringComparison.Ordinal)))];
    }
}
