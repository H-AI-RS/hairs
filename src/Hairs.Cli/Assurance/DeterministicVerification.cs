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

internal sealed class DeterministicVerification
{
    internal const string Ruleset = "HAIRS.CSharp.Declaration";
    internal const string RulesetVersion = "1.2.0";
    private const string Constant = "literal-constant-declaration";
    private const string Native = "native-api-declaration-syntax";
    private const string Win32 = "win32-pinvoke";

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

    internal sealed record Catalog(int Schema, string? Reference, string? Version, int Tier, Entry[]? Entries);

    internal sealed record Entry(string? File, string? Assembly, string? Subject, string? Scope,
        string? Locator, string? Declaration, Win32PInvoke.Reference? Win32);

    internal sealed record Evidence(string File, string Assembly, string Subject, string Scope,
        string Locator, string Catalog, string? SourceFingerprint, string Result, bool HumanReviewRequired,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Line = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Problem = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<Win32PInvoke.Property>? Properties = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Win32PInvoke.Evidence? Win32 = null);

    /// <summary>An import or a constant that no catalog mentions.</summary>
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
                Catalog catalog = Read<Catalog>(pin.File!, bytes);
                catalogs.Add((pin.File!, catalog));
                bool pinned = IsPinned(bytes, pin.Fingerprint);
                var source = new Source(pin.File!, catalog.Reference, catalog.Version, catalog.Tier, pinned ? pin.Fingerprint! : PinOf(bytes));
                report.References.Add(source);
                if (!pinned)
                    outdated.Add(source);
            }

            report.Problem = catalogs.Select(item => Unusable(item.File, item.Catalog)).FirstOrDefault(problem => problem is not null)
                ?? report.Unapproved(policy, outdated);
            if (report.Problem is null)
            {
                report.Compare(root, plan, sources, catalogs, build);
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
            IEnumerable<string> differences = (evidence.Win32?.Properties ?? evidence.Properties ?? [])
                .Where(property => property.Result == "failed").Select(property => Difference(Readable(evidence, property)));
            yield return new AssuranceViolation(Rule, evidence.File, evidence.Line,
                $"{evidence.Subject} contradicts its approved reference ({source.Reference} {source.Version}, {evidence.Locator}): " +
                $"{string.Join("; ", differences)}. Correct the declaration, or have a person approve a corrected reference.");
        }
    }

    /// <summary>A property for a person. The report keeps the codes that name the storage of a Windows type.</summary>
    internal static Win32PInvoke.Property Readable(Evidence evidence, Win32PInvoke.Property property) =>
        evidence.Win32 is null || !IsStorage(property) ? property : property with
        {
            Expected = property.Expected is { } expected ? Win32PInvoke.InCSharp(expected) : null,
            Actual = property.Actual is { } actual ? Win32PInvoke.InCSharp(actual) : null,
        };

    /// <summary>Whether a property compares a type or a structure.</summary>
    internal static bool IsStorage(Win32PInvoke.Property property) =>
        property.Name.StartsWith("signature.", StringComparison.Ordinal) || property.Name.StartsWith("layout.", StringComparison.Ordinal);

    private static string Difference(Win32PInvoke.Property property)
    {
        string expected = property.Expected ?? "nothing", actual = property.Actual ?? "nothing";
        int start = 0;
        if (Math.Max(expected.Length, actual.Length) > Shown)
        {
            // Show the place where two long values part, with a little of what comes before.
            int first = expected.Zip(actual).TakeWhile(pair => pair.First == pair.Second).Count();
            start = Math.Max(0, first - Shown / 4);
        }

        return $"{property.Name} is {Part(actual)}, and the reference says {Part(expected)}";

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
        if (catalog.Entries is not { Length: > 0 } entries)
            return $"{path} has no entries.";
        int invalid = Array.FindIndex(entries, static entry => !Valid(entry));
        return invalid < 0 ? null : FormattableString.Invariant($"Entry {invalid + 1} of {path} is incomplete or has an unknown scope.");
    }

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

    private void Compare(string root, AssurancePlan plan, ComponentSourceSet sources,
        IReadOnlyList<(string File, Catalog Catalog)> catalogs, Win32PInvoke.BuildSelection build)
    {
        var credits = new List<(int Result, AssuranceCorpusUnit Unit)>();
        using var win32 = new Win32PInvoke(root);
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
        var projectsByFile = projects.Keys.Select(path => graph.Resolve(path, build)!)
            .SelectMany(project => project.Paths.Select(path => (path, project)))
            .ToDictionary(item => item.path, item => item.project, StringComparer.Ordinal);
        foreach (var group in catalogs.SelectMany(item => item.Catalog.Entries!
            .GroupBy(entry => (entry.File!, entry.Assembly!)).Select(entries => (item.File, Entries: entries))))
        {
            var (catalog, entries) = group;
            files.TryGetValue(entries.Key, out AssurancePlannedFile? file);
            projectsByFile.TryGetValue(entries.Key.Item1, out Win32PInvoke.LayoutProject? project);
            SyntaxTree? tree = file is { Indexable: true } && entries.Any(entry => entry.Scope != Win32)
                ? CSharpSyntaxTree.ParseText(file.Source.Text) : null;
            SyntaxTree? win32Tree = file is { Indexable: true } && entries.Any(entry => entry.Scope == Win32)
                ? project?.TreeFor(file.Source.RelativePath) : null;
            var win32Methods = win32Tree is not null &&
                !win32Tree.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                ? CSharpAssuranceScanner.Units(win32Tree, AssuranceExemptionPredicate.Strict, AssuranceNamedValues.Reviewed)
                    .Where(unit => unit.Declaration is MethodDeclarationSyntax).ToLookup(unit => unit.Unit.Name, StringComparer.Ordinal)
                : null;
            var units = file?.Before.ToLookup(unit => unit.Name, StringComparer.Ordinal);
            var declarations = tree?.GetRoot().DescendantNodes()
                .OfType<MemberDeclarationSyntax>()
                .ToLookup(node => tree.GetLineSpan(node.Span).StartLinePosition);
            string? unusable = tree is null ? Uncovered
                : file!.Scan.Directives.Any(directive => !IsHarmless(directive.Text)) ? "The file has a directive such as #if, which can change the code."
                : tree.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error) ? "The file does not parse."
                : null;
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
                    if (entry.Scope == Win32)
                    {
                        var methods = win32Methods?[targets.Key!].Take(2).ToArray() ?? [];
                        // The scan numbers equal names, but a build may contain only one of them.
                        if (methods.Length == 0 && unit is not null && win32Methods is not null)
                            methods = [.. win32Methods.SelectMany(named => named).Where(method => method.Unit.DeclarationLine == unit.Line - 1 &&
                                method.Unit.DeclarationColumn == unit.Candidate.Unit.DeclarationColumn)];
                        string? several = severalEntries ?? (methods.Length > 1 ? SeveralDeclarations : null);
                        Win32PInvoke.Evidence? details = several is not null ? null
                            : win32.Check(methods.SingleOrDefault()?.Declaration as MethodDeclarationSyntax, entry.Win32!, project,
                                file is not { Indexable: true } || project is null ? Uncovered
                                : win32Tree is null ? $"{project.Path} does not compile this file in the selected build."
                                : win32Methods is null ? "The file does not parse."
                                : "The file has no method with this name in the selected build.");
                        Results.Add(new Evidence(entry.File!, entry.Assembly!, entry.Subject!, entry.Scope!, entry.Locator!, catalog,
                            sourceFingerprint, details?.Result ?? "ambiguous", true,
                            methods is [var compared] ? compared.Unit.DeclarationLine + 1 : unit?.Line, several, Win32: details));
                        continue;
                    }

                    DeclarationFacts expected = DeclarationFacts.Read(SyntaxFactory.ParseMemberDeclaration(entry.Declaration!), entry.Scope == Native, statedOnly: true);
                    DeclarationFacts found = DeclarationFacts.Read(actual, entry.Scope == Native, statedOnly: false);
                    string? ambiguous = severalEntries ?? (matches.Length > 1 ? SeveralDeclarations : null);
                    string? problem = ambiguous ?? unusable ?? (unit is null ? "The file has no declaration with this name." : found.Problem) ??
                        (expected.Problem is { } wrong ? "The declaration in the catalog cannot be used. " + wrong : null);
                    var properties = problem is not null ? null : DeclarationFacts.Compare(expected, found);
                    string result = ambiguous is not null ? "ambiguous" : properties is null ? "incomplete" : Win32PInvoke.Overall(properties);
                    if (properties is not null && result == "incomplete")
                        problem = "HAIRS cannot judge every difference.";
                    bool credit = result == "passed" && entry.Scope == Constant && found.IsUnmistakable && unit is { State: AssuranceUnitState.HumanPending } &&
                        unit.Annotation?.Field("Security") is "None" or "Low" &&
                        unit.Annotation?.Field("IP") is "None" or "Low";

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

    private const string Uncovered = "The file is not covered or cannot be read.";
    private const string SeveralDeclarations = "Several declarations have this name.";

    // A comparison says nothing about the declarations that nobody has listed.
    private void ListWithoutReference(AssurancePlan plan, IReadOnlyList<string>? symbols, IEnumerable<Entry> entries)
    {
        var listed = entries.Select(entry => (entry.File, entry.Assembly, entry.Subject)).ToHashSet();
        CSharpParseOptions options = CSharpAssuranceScanner.OptionsFor(symbols ?? CSharpAssuranceScanner.DefaultPreprocessorSymbols);
        foreach (AssurancePlannedFile file in plan.Files.Where(file => file.Indexable))
        {
            SyntaxTree tree = CSharpSyntaxTree.ParseText(file.Source.Text, options);
            foreach (var (declaration, unit, _) in CSharpAssuranceScanner.Units(tree, AssuranceExemptionPredicate.Strict, AssuranceNamedValues.Reviewed))
            {
                if (DeclarationFacts.KindOf(declaration) is { } kind &&
                    !listed.Contains((file.Source.RelativePath, file.Source.Assembly, unit.Name)))
                    WithoutReference.Add(new(file.Source.RelativePath, file.Source.Assembly, unit.Name, kind, unit.DeclarationLine + 1));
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
            Win32 => entry.Declaration is null && entry.Win32 is not null,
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
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\\') || path.Contains(':') ||
            path.Split('/').Any(part => part is "" or "." or ".." || part.Equals(".git", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Expected a component-relative path with forward slashes.");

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
    /// The fingerprint of a file that a person approves. Git can change the line endings of a text file on
    /// checkout, and neither JSON nor documentation depends on them, so text counts with LF.
    /// </summary>
    internal static string PinOf(byte[] bytes) => Fingerprint(WithLineEnding(bytes, "\n") ?? bytes);

    /// <summary>Whether a file has the approved content. The pin can come from a checkout with other line endings.</summary>
    internal static bool IsPinned(byte[] bytes, string? pin) => pin == Fingerprint(bytes) ||
        new[] { "\n", "\r\n" }.Any(ending => WithLineEnding(bytes, ending) is { } text && pin == Fingerprint(text));

    private static byte[]? WithLineEnding(byte[] bytes, string ending) => !Utf8.IsValid(bytes) ? null
        : Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", ending, StringComparison.Ordinal));
}
