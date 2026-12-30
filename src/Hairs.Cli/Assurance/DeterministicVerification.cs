// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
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

    internal sealed record Policy(
        int Schema, string? Reviewer, string? RulesetVersion, string? ReferenceFile,
        string? ReferenceFingerprint, string? VerifierFingerprint);

    internal sealed record Catalog(int Schema, string? Reference, string? Version, int Tier, Entry[]? Entries);

    internal sealed record Entry(string? File, string? Assembly, string? Subject, string? Scope,
        string? Locator, string? Declaration, Win32PInvoke.Reference? Win32);

    internal sealed record Evidence(string File, string Assembly, string Subject, string Scope,
        string Locator, string? SourceFingerprint, string Result, bool HumanReviewRequired,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Problem = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<Win32PInvoke.Property>? Properties = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Win32PInvoke.Evidence? Win32 = null);

    internal string? Reviewer { get; private set; }
    internal string? Reference { get; private set; }
    internal string? ReferenceVersion { get; private set; }
    internal int? ReferenceTier { get; private set; }
    internal string? ReferenceFingerprint { get; private set; }
    internal string? VerifierFingerprint { get; private set; }
    internal string? Problem { get; private set; }
    internal List<Evidence> Results { get; } = [];
    internal HashSet<AssuranceCorpusUnit> ReleaseCredits { get; } = [];

    internal static DeterministicVerification Run(string root, string policyPath, AssurancePlan plan,
        ComponentSourceSet sources, Win32PInvoke.BuildSelection build)
    {
        var report = new DeterministicVerification();
        try
        {
            report.VerifierFingerprint = FingerprintVerifier();
            Policy policy = Read<Policy>(File.ReadAllBytes(LocalSnapshot(root, policyPath)));
            report.Reviewer = policy.Reviewer;
            byte[] reference = File.ReadAllBytes(LocalSnapshot(root, policy.ReferenceFile));
            report.ReferenceFingerprint = Fingerprint(reference);
            Catalog catalog = Read<Catalog>(reference);
            report.Reference = catalog.Reference;
            report.ReferenceVersion = catalog.Version;
            report.ReferenceTier = catalog.Tier;

            if (policy.Schema != 1 || catalog.Schema != 1 || string.IsNullOrWhiteSpace(policy.Reviewer) ||
                string.IsNullOrWhiteSpace(catalog.Reference) || string.IsNullOrWhiteSpace(catalog.Version) ||
                catalog.Tier is < 1 or > 4 || catalog.Entries is not { Length: > 0 } entries ||
                entries.Any(static entry => !Valid(entry)))
            {
                report.Problem = "The policy or reference catalog is incomplete or invalid.";
                return report;
            }

            if (policy.RulesetVersion != RulesetVersion ||
                policy.ReferenceFingerprint != report.ReferenceFingerprint ||
                policy.VerifierFingerprint != report.VerifierFingerprint)
            {
                report.Problem = "Human approval must bind the current ruleset, reference and verifier fingerprints.";
                return report;
            }

            if (catalog.Tier > 2)
            {
                report.Problem = "This ruleset requires a primary or official derived reference.";
                return report;
            }

            report.Compare(root, plan, sources, entries, build);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            report.Problem = $"Verification inputs are unavailable or invalid: {exception.Message}";
        }

        return report;
    }

    private void Compare(string root, AssurancePlan plan, ComponentSourceSet sources, Entry[] entries,
        Win32PInvoke.BuildSelection build)
    {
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
        foreach (var group in entries.GroupBy(entry => (entry.File!, entry.Assembly!)))
        {
            files.TryGetValue(group.Key, out AssurancePlannedFile? file);
            projectsByFile.TryGetValue(group.Key.Item1, out Win32PInvoke.LayoutProject? project);
            SyntaxTree? tree = file is { Indexable: true } && group.Any(entry => entry.Scope != Win32)
                ? CSharpSyntaxTree.ParseText(file.Source.Text) : null;
            SyntaxTree? win32Tree = file is { Indexable: true } && group.Any(entry => entry.Scope == Win32)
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
            string? unusable = tree is null ? "The file is not covered or cannot be read."
                : file!.Scan.Directives.Any(directive => !IsHarmless(directive.Text)) ? "The file uses conditional compilation."
                : tree.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error) ? "The file does not parse."
                : null;
            string? sourceFingerprint = file is null ? null : Fingerprint(Encoding.UTF8.GetBytes(file.Source.Text));

            foreach (var targets in group.GroupBy(entry => entry.Subject, StringComparer.Ordinal))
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
                    bool ambiguous = targets.Count() > 1 || matches.Length > 1;
                    if (entry.Scope == Win32)
                    {
                        var methods = win32Methods?[targets.Key!].Take(2).ToArray() ?? [];
                        bool win32Ambiguous = targets.Count() > 1 || methods.Length > 1;
                        Win32PInvoke.Evidence? details = win32Ambiguous ? null
                            : win32.Check(methods.SingleOrDefault()?.Declaration as MethodDeclarationSyntax, entry.Win32!, project);
                        Results.Add(new Evidence(entry.File!, entry.Assembly!, entry.Subject!, entry.Scope!, entry.Locator!,
                            sourceFingerprint, details?.Result ?? "ambiguous", true, Win32: details));
                        continue;
                    }

                    var read = entry.Scope == Constant ? (Func<MemberDeclarationSyntax?, bool, DeclarationFacts>)DeclarationFacts.ReadConstant : DeclarationFacts.ReadImport;
                    DeclarationFacts expected = read(SyntaxFactory.ParseMemberDeclaration(entry.Declaration!), true);
                    DeclarationFacts found = read(actual, false);
                    string? problem = ambiguous ? null : unusable ?? found.Problem ??
                        (expected.Problem is { } wrong ? "The declaration in the catalog cannot be used. " + wrong : null);
                    var properties = ambiguous || problem is not null ? null : DeclarationFacts.Compare(expected, found);
                    bool passed = properties?.All(property => property.Result == "passed") == true;
                    bool credit = passed && entry.Scope == Constant && unit is { State: AssuranceUnitState.HumanPending } &&
                        unit.Annotation?.Field("Security") is "None" or "Low" &&
                        unit.Annotation?.Field("IP") is "None" or "Low";

                    if (credit)
                        ReleaseCredits.Add(unit!);

                    string result = ambiguous ? "ambiguous" : properties is null ? "incomplete" : passed ? "passed" : "failed";
                    Results.Add(new Evidence(entry.File!, entry.Assembly!, entry.Subject!, entry.Scope!, entry.Locator!,
                        sourceFingerprint, result, !credit, problem, properties));
                }
            }
        }
    }

    // These directives neither select code nor change what a declaration means.
    private static bool IsHarmless(string directive) =>
        directive.TrimStart('#', ' ', '\t').Split(' ', '\t')[0] is "nullable" or "pragma" or "region" or "endregion" or "line";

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

    private static T Read<T>(byte[] bytes) where T : class =>
        JsonSerializer.Deserialize<T>(bytes.AsSpan().StartsWith("\uFEFF"u8) ? bytes.AsSpan(3) : bytes, Json)
        ?? throw new JsonException("Expected a JSON object.");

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
}
