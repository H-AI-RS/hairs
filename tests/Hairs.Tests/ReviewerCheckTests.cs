// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Hairs.Assurance;
using Hairs.Cli.Assurance;
using static Hairs.Tests.AssurancePlanning;

namespace Hairs.Tests;

/// <summary>
/// Who wrote a signature: the commit that wrote it has to be signed by the GitHub account of the reviewer (J13).
/// GitHub is a list of answers here.
/// </summary>
public sealed class ReviewerCheckTests
{
    private const string Reviewers = """["RV", {"alias": "EB", "github": "eb-account"}]""";

    private static readonly CommitSignature
        ByReviewer = new(true, "valid", "EB-Account"),
        ByAgent = new(true, "valid", "claude"),
        Unsigned = new(false, "unsigned", "eb-account"),
        ByGitHub = new(true, "valid", "web-flow");

    private readonly ConcurrentDictionary<string, CommitSignature> _gitHub = new();
    private IReadOnlyList<string> _asked = [];

    private static string Code(string human, string limit = "4096", string? machine = null, string name = "Gate") =>
        "namespace Probe;\n" +
        "\n" +
        $"public static class {name}\n" +
        "{\n" +
        $"    // Hairs-AI:           Origin=AI; IP=Low; Security=Low; Resources=1; Fingerprint={machine ?? Of(limit)}\n" +
        $"    // Hairs-Human:        {human.Replace("<L>", Of(limit))}\n" +
        "    public static bool IsAllowed(int size)\n" +
        "    {\n" +
        $"        return size > 0 && size < {limit};\n" +
        "    }\n" +
        "}\n";

    private static string Of(string limit) =>
        Fingerprint($"class C {{ public static bool IsAllowed(int size) {{ return size > 0 && size < {limit}; }} }}", ".IsAllowed(int)");

    private static TemporaryComponent Create(string reviewers = Reviewers, string more = "")
    {
        var component = new TemporaryComponent();
        component.Git("init", "-q");
        component.Project("src/Probe.csproj");
        component.Write("hairs.config.json",
            $$"""{"schema":1,"component":"Probe","projects":["src/Probe.csproj"],"spdx":{"copyright":["2026 HAIRS contributors"],"license":"Apache-2.0"},"reviewers":{{reviewers}}{{more}}}""");
        component.Write("src/Gate.cs", Code("PENDING"));
        component.Commit();
        return component;
    }

    private string Commit(TemporaryComponent component, CommitSignature signature)
    {
        string commit = component.Commit();
        _gitHub[commit] = signature;
        return commit;
    }

    private string Commit(TemporaryComponent component, string text, CommitSignature signature, string file = "src/Gate.cs")
    {
        component.Write(file, text);
        return Commit(component, signature);
    }

    /// <summary>The line with the count, and the J13 messages.</summary>
    private (string Count, string[] Findings) Check(TemporaryComponent component, params string[] more)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        AssuranceCommand.Run(["check", "--root", component.Root, .. more], output, error, LookUp);
        string[] lines = output.ToString().Split(Environment.NewLine);
        Assert.Equal(string.Empty, error.ToString());
        return (
            lines.SingleOrDefault(static line => line.Contains(" who wrote ") && !line.StartsWith("::", StringComparison.Ordinal) ||
                line.Contains(": the reviewers signed the commits of ")) ?? string.Empty,
            [.. lines.Where(static line => line.Contains("::J13 ")).Select(static line => line[(line.IndexOf("::J13 ", StringComparison.Ordinal) + 6)..])]);
    }

    private IReadOnlyDictionary<string, CommitSignature>? LookUp(string root, IReadOnlyList<string> commits, out string? problem)
    {
        _asked = commits;
        problem = commits.FirstOrDefault(commit => !_gitHub.ContainsKey(commit)) is { } unknown ? $"gh says: no commit {unknown}" : null;
        return problem is null ? _gitHub : null;
    }

    private static void AssertConfirmed((string Count, string[] Findings) result)
    {
        Assert.Empty(result.Findings);
        Assert.Equal("Probe: the reviewers signed the commits of 1 out of 1 signatures.", result.Count);
    }

    [Theory(Timeout = 600000)]
    [InlineData("EB; Fingerprint=<L>")]
    [InlineData("EB")]
    [InlineData("EB; Fingerprint=TBF")]
    [InlineData("EB; Security=High; Fingerprint=<L>")]
    public void A_Signature_From_A_Commit_Of_The_Reviewer_Is_Confirmed(string human)
    {
        using TemporaryComponent component = Create();
        Commit(component, Code(human), ByReviewer);
        AssertConfirmed(Check(component));

        // The generator completes the line, and somebody else commits that and moves the declaration.
        Assert.Equal(0, component.Run("generate", "--root", component.Root).Exit);
        Commit(component, ByAgent);
        AssertConfirmed(Check(component));
        component.Git("mv", "src/Gate.cs", "src/Limits.cs");
        Commit(component, component.Read("src/Limits.cs").Replace("class Gate", "class Limits"), ByAgent, "src/Limits.cs");
        AssertConfirmed(Check(component));

        // So does a merge that GitHub makes.
        component.Git("checkout", "-q", "-b", "side", "HEAD~1");
        Commit(component, "namespace Probe;\n\npublic static class Third;\n", ByAgent, "src/Third.cs");
        component.Git("merge", "-q", "--no-ff", "-m", "merge", "-");
        _gitHub[component.Git("rev-parse", "HEAD")] = ByGitHub;
        AssertConfirmed(Check(component));
    }

    [Theory(Timeout = 600000)]
    [InlineData("EB; Fingerprint=<L>", 0)]
    [InlineData("PENDING", 1)]
    public void A_Component_With_Reviewers_Can_Pass_The_Release_Check(string human, int expected)
    {
        using TemporaryComponent component = Create();
        string type = Fingerprint(Code("PENDING"), "Probe.Gate");
        Commit(component, Code(human).Replace("public static class Gate",
            $"// Hairs-AI:           Origin=AI; IP=Low; Security=Low; Resources=0; Fingerprint={type}\n" +
            $"// Hairs-Human:        EB; Fingerprint={type}\npublic static class Gate"), ByReviewer);
        Assert.Equal(0, component.Run("generate", "--root", component.Root).Exit);
        Commit(component, ByAgent);

        using var output = new StringWriter();
        int exit = AssuranceCommand.Run(["check", "--root", component.Root, "--release"], output, TextWriter.Null, LookUp);

        string[] lines = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(expected == 0 ? "Probe: no violations (release)." : "Probe: 1 violation (release): J11 1.", lines[^1]);
        Assert.Equal($"Probe: the reviewers signed the commits of {2 - expected} out of {2 - expected} signatures.", lines[^2]);
        Assert.Equal(expected, exit);
    }

    public static TheoryData<string, string, string?, string> Objections => new()
    {
        { "unsigned", "False", "eb-account", "nobody signed that commit." },
        { "unknown_key", "False", "eb-account", "GitHub cannot verify the signature of that commit (unknown_key)." },
        { "valid", "True", "claude", "the GitHub account claude signed that commit, and not eb-account." },
        { "valid", "True", "web-flow", "GitHub itself signed that commit. That happens with an edit on the website, and if a merge squashes or rebases commits." },
        { "no_user", "False", null, "GitHub cannot verify the signature of that commit (no_user)." },
    };

    [Theory(Timeout = 600000)]
    [MemberData(nameof(Objections))]
    public void Every_Other_Commit_Proves_Nothing(string reason, string verified, string? account, string expected)
    {
        using TemporaryComponent component = Create();
        string commit = Commit(component, Code("EB; Fingerprint=<L>"), new CommitSignature(bool.Parse(verified), reason, account));

        (string count, string[] findings) = Check(component);

        Assert.Equal($"src/Gate.cs(7): Probe.Gate.IsAllowed(int): commit {commit[..7]} wrote the signature of EB, but {expected} EB has to write it again in a signed commit.", Assert.Single(findings));
        Assert.Equal("Probe: the reviewers signed the commits of 0 out of 1 signatures.", count);
    }

    [Theory(Timeout = 600000)]
    [InlineData("replaces the line with the alias")]
    [InlineData("takes it back and signs again")]
    [InlineData("completes an old signature with migrate")]
    public void A_Reviewer_Can_Confirm_What_An_Unsigned_Commit_Wrote(string how)
    {
        using TemporaryComponent component = Create();
        bool isOld = how.Contains("old");
        Commit(component, isOld ? Code("EB; Fingerprint=2D2700", machine: "2D2700") : Code("EB; Fingerprint=<L>"), Unsigned);
        Assert.Equal(isOld ? 0 : 1, Check(component).Findings.Length);

        if (isOld)
        {
            Assert.Equal(0, component.Run("migrate", "--root", component.Root).Exit);
            Commit(component, ByReviewer);
        }
        else
        {
            if (how.StartsWith("takes"))
                Commit(component, Code("PENDING"), ByReviewer);
            Commit(component, Code(how.StartsWith("takes") ? "EB; Fingerprint=<L>" : "EB"), ByReviewer);
        }

        AssertConfirmed(Check(component));
        Commit(component, Code("EB; Fingerprint=<L>"), ByAgent);
        AssertConfirmed(Check(component));
    }

    [Fact(Timeout = 600000)]
    public void Code_That_Changes_Below_A_Bare_Alias_Is_Not_What_The_Reviewer_Approved()
    {
        using TemporaryComponent component = Create();
        Commit(component, Code("EB"), ByReviewer);
        // The machine line changes with the code, and the human line stays as it is.
        Commit(component, Code("EB", "9999"), ByAgent);

        const string Expected = "src/Gate.cs(7): Probe.Gate.IsAllowed(int): no commit has the signature of EB for what is there now. " +
            "It is not committed yet, or somebody else changed what EB approved.";
        Assert.Equal(Expected, Assert.Single(Check(component).Findings));

        // The generator completes it, and even the reviewer commits that.
        Assert.Equal(0, component.Run("generate", "--root", component.Root).Exit);
        Assert.Contains($"EB; Fingerprint={Of("9999")}", component.Read("src/Gate.cs"));
        Commit(component, ByReviewer);
        Assert.EndsWith(Expected[(Expected.IndexOf("no commit", StringComparison.Ordinal))..], Assert.Single(Check(component).Findings));
    }

    [Theory(Timeout = 600000)]
    [InlineData("EB", true)]
    [InlineData("EB; Fingerprint=<L>", false)]
    public void What_A_Commit_Of_The_Reviewer_Only_Carries_Along_Does_Not_Count(string forged, bool generates)
    {
        using TemporaryComponent component = Create();
        string commit = Commit(component, Code(forged), ByAgent);
        if (generates)
            Assert.Equal(0, component.Run("generate", "--root", component.Root).Exit);

        // The reviewer moves the file, and does not see what an agent wrote there.
        component.Git("mv", "src/Gate.cs", "src/Moved.cs");
        Commit(component, ByReviewer);

        Assert.Contains($": commit {commit[..7]} wrote the signature of EB, but the GitHub account claude signed that commit", Assert.Single(Check(component).Findings));
    }

    [Fact(Timeout = 600000)]
    public void Nobody_Else_Can_Change_What_A_Reviewer_Assessed()
    {
        using TemporaryComponent component = Create();
        Commit(component, Code("EB; Security=High; Fingerprint=<L>"), ByReviewer);
        AssertConfirmed(Check(component));
        string commit = Commit(component, Code("EB; Security=Low; Fingerprint=<L>"), ByAgent);

        Assert.Contains($"commit {commit[..7]} wrote the signature of EB, but the GitHub account claude signed that commit", Assert.Single(Check(component).Findings));
    }

    [Fact(Timeout = 600000)]
    public void A_Merge_Proves_Nothing_Even_If_The_Reviewer_Makes_It()
    {
        using TemporaryComponent component = Create();
        component.Git("checkout", "-q", "-b", "side");
        Commit(component, "namespace Probe;\n\npublic static class Third;\n", ByAgent, "src/Third.cs");
        component.Git("checkout", "-q", "-");
        Commit(component, "namespace Probe;\n\npublic static class Fourth;\n", ByAgent, "src/Fourth.cs");
        component.Git("merge", "-q", "--no-commit", "side");
        string merge = Commit(component, Code("EB; Fingerprint=<L>"), ByAgent);

        Assert.EndsWith($": commit {merge[..7]} wrote the signature of EB, but that is a merge, and Git can put it above code from another branch. " +
            "EB has to write it again in a signed commit.", Assert.Single(Check(component).Findings));
        _gitHub[merge] = ByReviewer;
        Assert.Single(Check(component).Findings);

        Commit(component, Code("EB"), ByReviewer);
        AssertConfirmed(Check(component));
    }

    [Theory(Timeout = 600000)]
    [InlineData("EB", true)]
    [InlineData("EB; Fingerprint=<old>", false)]
    public void An_Alias_That_A_Merge_Puts_Above_Changed_Code_Is_Not_Confirmed(string human, bool isMoved)
    {
        // The line between the machine line and the human line keeps Git from seeing a conflict.
        static string WithCriterion(string text) => text.Replace("    // Hairs-Human:", "    // Hairs-Falsified-If: a size above the limit is accepted\n    // Hairs-Human:");

        using TemporaryComponent component = Create();
        Commit(component, WithCriterion(Code("PENDING")), ByAgent);
        component.Git("checkout", "-q", "-b", "review");
        Commit(component, WithCriterion(Code(human.Replace("<old>", Of("4096")))), ByReviewer);
        component.Git("checkout", "-q", "-");
        Commit(component, WithCriterion(Code("PENDING", "999999")), ByAgent);
        component.Git("merge", "-q", "-m", "merge", "review");
        _gitHub[component.Git("rev-parse", "HEAD")] = ByReviewer;

        string[] findings = Check(component).Findings;

        // The whole fingerprint does not fit the other code. The alias alone does.
        Assert.Equal(isMoved ? 1 : 0, findings.Length);
        Assert.Contains(isMoved ? "EB" : "STALE", AssurancePlanOf(component));
        if (isMoved)
            Assert.Contains("but that is a merge", findings[0]);

        static string AssurancePlanOf(TemporaryComponent component)
        {
            component.Run("generate", "--root", component.Root);
            return LineWith(component.Read("src/Gate.cs"), "// Hairs-Human:");
        }
    }

    [Theory(Timeout = 600000)]
    [InlineData("the reviewer takes it back", false)]
    [InlineData("the reviewer takes it back and signs again", true)]
    [InlineData("the reviewer changes the assessment", false)]
    [InlineData("the code changes and comes back", true)]
    [InlineData("an older branch brings it back", false)]
    [InlineData("a merge leaves it out", false)]
    public void Taking_A_Signature_Back_Ends_What_Was_Signed_Before(string what, bool isConfirmed)
    {
        using TemporaryComponent component = Create();
        if (what.StartsWith("a merge"))
        {
            component.Git("checkout", "-q", "-b", "side");
            Commit(component, Code("EB; Fingerprint=<L>"), ByReviewer);
            component.Git("checkout", "-q", "-");
            Commit(component, "namespace Probe;\n\npublic static class Third;\n", ByAgent, "src/Third.cs");
            component.Git("merge", "-q", "--no-commit", "side");
        }
        else
        {
            Commit(component, Code("EB; Fingerprint=<L>"), ByReviewer);
        }

        component.Git("branch", "older");
        if (what.StartsWith("the code"))
            Commit(component, Code($"STALE; Previous=EB@{Of("4096")}", "5"), ByAgent);
        else
            Commit(component, Code(what.EndsWith("assessment") ? "EB; Security=High; Fingerprint=<L>" : "PENDING"), ByReviewer);

        string withdrawn = component.Git("rev-parse", "HEAD");
        if (what.EndsWith("signs again"))
            Commit(component, Code("EB; Fingerprint=<L>"), ByReviewer);

        if (what.StartsWith("an older"))
        {
            component.Git("checkout", "-q", "older");
            Commit(component, "namespace Probe;\n\npublic static class Third;\n", ByAgent, "src/Third.cs");
            component.Git("merge", "-q", "--no-commit", "-");
        }

        // Somebody else writes the same line again.
        component.Write("src/Gate.cs", Code("EB; Fingerprint=<L>"));
        Commit(component, ByAgent);

        (string Count, string[] Findings) result = Check(component);
        if (isConfirmed)
            AssertConfirmed(result);
        else
            Assert.EndsWith($": commit {withdrawn[..7]} took the signature of EB back, and EB has not written it again in a signed commit.", Assert.Single(result.Findings));
    }

    [Fact(Timeout = 600000)]
    public void Only_Commits_That_Can_Prove_Something_Are_Asked_About_And_The_Newest_First()
    {
        using TemporaryComponent component = Create();
        string first = Commit(component, Code("EB; Fingerprint=<L>"), ByReviewer);
        string second = Commit(component, Code("EB; Fingerprint=<L>", "7", name: "Other"), ByReviewer, "src/Other.cs");
        Commit(component, Code("PENDING", "8", name: "Third"), ByReviewer, "src/Third.cs");
        component.Git("checkout", "-q", "-b", "side", "HEAD~1");
        Commit(component, "namespace Probe;\n\npublic static class Fourth;\n", ByAgent, "src/Fourth.cs");
        component.Git("merge", "-q", "--no-commit", "-");
        Commit(component, Code("EB; Fingerprint=<L>", "9", name: "Fifth"), ByReviewer, "src/Fifth.cs");

        Assert.Single(Check(component).Findings);
        Assert.Equal([second, first], _asked);
    }

    [Fact(Timeout = 600000)]
    public void Six_Characters_In_A_Commit_Of_The_Reviewer_Do_Not_Say_What_They_Are_For()
    {
        using TemporaryComponent component = Create();
        Commit(component, Code("EB; Fingerprint=2D2700", machine: "2D2700"), ByReviewer);
        string completed = Commit(component, Code("EB; Fingerprint=<L>"), ByAgent);

        Assert.Contains($"commit {completed[..7]} wrote the signature of EB, but the GitHub account claude signed that commit", Assert.Single(Check(component).Findings));
    }

    [Fact(Timeout = 600000)]
    public void A_File_Extension_In_Capitals_Is_Found()
    {
        using TemporaryComponent component = Create();
        Commit(component, Code("EB; Fingerprint=<L>", "7", name: "Other"), ByReviewer, "src/Other.CS");

        AssertConfirmed(Check(component));
    }

    [Fact(Timeout = 600000)]
    public void A_Merge_Of_The_Reviewer_Does_Not_Confirm_What_It_Brings_In()
    {
        using TemporaryComponent component = Create();
        component.Git("checkout", "-q", "-b", "side");
        string forged = Commit(component, Code("EB; Fingerprint=<L>"), ByAgent);
        component.Git("checkout", "-q", "-");
        Commit(component, "namespace Probe;\n\npublic static class Fourth;\n", ByAgent, "src/Fourth.cs");
        component.Git("merge", "-q", "-m", "merge", "side");
        _gitHub[component.Git("rev-parse", "HEAD")] = ByReviewer;

        Assert.Contains($"commit {forged[..7]} wrote the signature of EB, but the GitHub account claude signed that commit", Assert.Single(Check(component).Findings));
    }

    [Fact(Timeout = 600000)]
    public void The_Wizard_Leaves_The_Question_To_The_Check_After_The_Commit()
    {
        using TemporaryComponent component = Create();
        Assert.Equal(0, Wizard("--prepare", string.Empty).Exit);
        Wizard("--review", "d\nEB\n\na\nfine\n");

        string output = Wizard("--finalize", string.Empty).Output;

        Assert.Contains("1 newly signed", output);
        Assert.Contains("Probe: not checked who wrote 1 signature (--offline).", output);
        Assert.DoesNotContain("J13", output);

        (int Exit, string Output) Wizard(string mode, string input)
        {
            using var reader = new StringReader(input);
            using var writer = new StringWriter();
            return (AssuranceCommand.RunWizard([mode, "--root", component.Root], reader, writer, TextWriter.Null), writer.ToString());
        }
    }

    [Fact(Timeout = 600000)]
    public void Only_Listed_Reviewers_Can_Sign_And_One_Cause_Is_Reported_Once()
    {
        using TemporaryComponent component = Create();
        component.Write("src/Other.cs", Code("claude; Fingerprint=<L>", "7", name: "Other"));
        component.Write("src/Third.cs", Code("RV; Fingerprint=<L>", "8", name: "Third"));
        Commit(component, Code("claude; Fingerprint=<L>"), ByAgent);
        _gitHub[component.Git("rev-parse", "HEAD")] = new CommitSignature(true, "valid", "rv");

        (string count, string[] findings) = Check(component);

        Assert.Equal("src/Gate.cs(7): Probe.Gate.IsAllowed(int) and 1 other: claude is not one of the reviewers in hairs.config.json.", Assert.Single(findings));
        Assert.Equal("Probe: the reviewers signed the commits of 1 out of 3 signatures.", count);
    }

    [Fact(Timeout = 600000)]
    public void Signatures_That_Count_For_Nothing_Are_Not_Looked_Up()
    {
        // A short one, one for other code, one on an exempt declaration, and no signature at all.
        using TemporaryComponent component = Create();
        component.Write("src/Short.cs", Code("EB; Fingerprint=2D2700", name: "Short"));
        component.Write("src/Old.cs", Code($"EB; Fingerprint={Of("1")}", name: "Old"));
        string property = Fingerprint("class C { public static int Size { get; set; } }", ".Size");
        component.Write("src/Exempt.cs", "namespace Probe;\n\n// Hairs-AI: EXEMPT=a list of names\n// Hairs-Human: EB\npublic static class Exempt\n{\n" +
            $"    // Hairs-AI: Origin=AI; IP=Low; Security=Low; Resources=0; Fingerprint={property}\n    // Hairs-Human: EB; Fingerprint={property}\n" +
            "    public static int Size { get; set; }\n}\n");
        component.Commit();

        (string count, string[] findings) = Check(component);

        Assert.Empty(findings);
        Assert.Equal("Probe: the reviewers signed the commits of 0 out of 0 signatures.", count);
    }

    [Theory(Timeout = 600000)]
    [InlineData("not committed")]
    [InlineData("shallow")]
    [InlineData("no repository")]
    [InlineData("no answer")]
    public void Without_An_Answer_Nothing_Is_Confirmed(string what)
    {
        using TemporaryComponent component = Create();
        using var copy = new TemporaryComponent();
        component.Write("src/Gate.cs", Code("EB; Fingerprint=<L>"));
        TemporaryComponent checkedOut = component;
        if (what is "shallow" or "no answer")
            component.Commit();
        if (what == "shallow")
        {
            copy.Git("clone", "-q", "--depth", "1", new Uri(component.Root).AbsoluteUri, ".");
            checkedOut = copy;
        }
        else if (what == "no repository")
        {
            foreach (string file in new[] { "hairs.config.json", "src/Probe.csproj", "src/Gate.cs" })
                copy.Write(file, component.Read(file));
            checkedOut = copy;
        }

        string finding = Assert.Single(Check(checkedOut).Findings);

        Assert.StartsWith(what switch
        {
            "not committed" => "src/Gate.cs(7): Probe.Gate.IsAllowed(int): no commit has the signature of EB for what is there now.",
            "shallow" => "Nobody can tell who wrote 1 signature, because this clone is shallow. Run 'git fetch --unshallow'",
            "no repository" => "Nobody can tell who wrote 1 signature, because git says: fatal: not a git repository",
            _ => "Nobody can tell who wrote 1 signature, because gh says: no commit ",
        }, finding);

        // That is for a run on a computer without a network, and says what it left out.
        (string count, string[] findings) = Check(checkedOut, "--offline");
        Assert.Empty(findings);
        Assert.Equal("Probe: not checked who wrote 1 signature (--offline).", count);
    }

    [Theory(Timeout = 600000)]
    [InlineData("EB", "confirmed")]
    [InlineData("EB", "by somebody else")]
    [InlineData("EB", "changed since")]
    [InlineData("EB", "in a merge")]
    [InlineData("Nobody Known", "confirmed")]
    public void The_Approval_Of_A_Verification_Policy_Comes_From_Its_Reviewer_Too(string reviewer, string what)
    {
        using TemporaryComponent component = Create(more: ""","verificationPolicy":"verification.json" """);
        string policy = $$"""{"schema":1,"reviewer":"{{reviewer}}","rulesetVersion":"0","references":[{"file":"references.json"}]}""";
        component.Write("references.json", """{"schema":1,"reference":"R","version":"1","tier":1,"entries":[],"unrelated":[{"file":"src/Gate.cs","assembly":"Probe","subject":"x"}]}""");
        string commit = Commit(component, policy, what == "by somebody else" ? ByAgent : ByReviewer, "verification.json");
        Commit(component, Code("PENDING", "5"), ByAgent);
        if (what == "changed since")
            component.Write("verification.json", policy + "\n");
        if (what == "in a merge")
        {
            component.Git("checkout", "-q", "-b", "side", "HEAD~1");
            Commit(component, "namespace Probe;\n\npublic static class Third;\n", ByAgent, "src/Third.cs");
            component.Git("merge", "-q", "--no-commit", "-");
            Commit(component, policy + "\n", ByReviewer, "verification.json");
        }

        string[] findings = Check(component).Findings;

        string? expected = (reviewer, what) switch
        {
            ("EB", "confirmed") => null,
            ("EB", "in a merge") => $"verification.json: commit {component.Git("rev-parse", "HEAD")[..7]} wrote the approval of EB, but that is a merge, and Git can put it above code from another branch. EB has to write it again in a signed commit.",
            ("EB", "by somebody else") => $"verification.json: commit {commit[..7]} wrote the approval of EB, but the GitHub account claude signed that commit, and not eb-account. EB has to write it again in a signed commit.",
            ("EB", _) => "verification.json: no commit has the approval of EB for what is there now. It is not committed yet, or somebody else changed what EB approved.",
            _ => "verification.json: Nobody Known is not one of the reviewers in hairs.config.json.",
        };
        Assert.Equal(expected is null ? [] : [expected], findings);
    }

    [Fact(Timeout = 600000)]
    public void The_Report_Counts_Them_And_A_Component_Without_Reviewers_Asks_Nobody()
    {
        using TemporaryComponent component = Create();
        Commit(component, Code("EB; Fingerprint=<L>"), ByReviewer);
        using var output = new StringWriter();
        AssuranceCommand.Run(["check", "--root", component.Root, "--json", "-"], output, TextWriter.Null, LookUp);
        using (JsonDocument report = JsonDocument.Parse(output.ToString()))
        {
            JsonElement reviewers = report.RootElement.GetProperty("reviewers");
            Assert.Equal((1, 1), (reviewers.GetProperty("signatures").GetInt32(), reviewers.GetProperty("confirmed").GetInt32()));
        }

        component.Run("generate", "--root", component.Root);
        Assert.Contains("The check asks GitHub whose key signed the commit with the decision.", component.Read("HUMAN_REVIEW.md"));
        Assert.Contains("The check asks\nGitHub whose key signed the commit with the decision.", component.Read("CODE-ASSURANCE.md"));

        component.Write("hairs.config.json", component.Read("hairs.config.json").Replace($",\"reviewers\":{Reviewers}", string.Empty));
        using var quiet = new StringWriter();
        AssuranceCommand.Run(["check", "--root", component.Root, "--json", "-"], quiet, TextWriter.Null,
            static (string _, IReadOnlyList<string> _, out string? _) => throw new InvalidOperationException("nobody may ask"));
        Assert.DoesNotContain("reviewers", quiet.ToString());
        Assert.DoesNotContain("J13", quiet.ToString());
        component.Run("generate", "--root", component.Root);
        Assert.Contains("can still write the alias of\nanother person.", component.Read("HUMAN_REVIEW.md"));
        Assert.Contains("the\ncheck does not either, because the configuration lists no reviewers.", component.Read("CODE-ASSURANCE.md"));
    }

    [Theory(Timeout = 600000)]
    [InlineData("""["EB", "Erika-M"]""", null)]
    [InlineData("""[{"alias": "Erika Muster", "github": "erika"}]""", null)]
    [InlineData("[]", "$.reviewers must be an array with at least one reviewer")]
    [InlineData("\"EB\"", "$.reviewers must be an array with at least one reviewer")]
    [InlineData("[1]", "$.reviewers[0] must be a GitHub account or")]
    [InlineData("""[{"alias": "EB"}]""", "$.reviewers[0] must be a GitHub account or")]
    [InlineData("""[{"github": "eb"}]""", "$.reviewers[0] must be a GitHub account or")]
    [InlineData("""[{"alias": "EB", "github": "eb", "key": "x"}]""", "$.reviewers[0].key is not a property this schema defines")]
    [InlineData("""["EB", "TODO"]""", "$.reviewers[1] has the alias 'TODO', which cannot stand on a human line")]
    [InlineData("""["Erika Muster"]""", "$.reviewers[0] has 'Erika Muster', which is not the name of a GitHub account; write {\"alias\": \"Erika Muster\", \"github\": \"<account>\"}")]
    [InlineData("""[{"alias": "EB", "github": "-eb"}]""", "$.reviewers[0] has '-eb', which is not the name of a GitHub account")]
    [InlineData("""[{"alias": "EB", "github": "a/../b"}]""", "$.reviewers[0] has 'a/../b', which is not the name of a GitHub account")]
    [InlineData("""["EB", {"alias": "EB", "github": "x"}]""", "$.reviewers[1] names EB a second time")]
    public void The_Configuration_Lists_Aliases_And_Accounts(string reviewers, string? problem)
    {
        string json = $$"""{"projects":["a.csproj"],"reviewers":{{reviewers}}}""";
        if (problem is null)
            Assert.NotEmpty(AssuranceComponentConfig.Parse(json).Reviewers);
        else
            Assert.Contains(problem, Assert.Throws<AssuranceConfigException>(() => AssuranceComponentConfig.Parse(json)).Message);
    }

    private const string Good = """[{"sha":"abcdefgh","commit":{"verification":{"verified":true,"reason":"valid"}},"committer":{"login":"eb","type":"User"}}]""";

    [Theory(Timeout = 600000)]
    [InlineData(Good, "True valid eb")]
    [InlineData("""[{"sha":"abcdefgh","commit":{"verification":{"verified":false,"reason":"unsigned"}},"committer":null}]""", "False unsigned ")]
    [InlineData("""[{"sha":"abcdefgh","commit":{"verification":{"verified":false,"reason":"unsigned"}}}]""", "False unsigned ")]
    [InlineData("""[{"sha":"abcdefgh","commit":{"verification":{"verified":false,"reason":"unsigned"}},"committer":{}}]""", "False unsigned ")]
    [InlineData("""[{"sha":"other","commit":{"verification":{"verified":true,"reason":"valid"}},"committer":{"login":"eb"}}]""", "the answer of GitHub does not have commit abcdefg")]
    [InlineData("[]", "the answer of GitHub does not have commit abcdefg")]
    [InlineData("""[{"sha":"abcdefgh","commit":{}}]""", "the answer of GitHub cannot be read: ")]
    [InlineData("""[{"sha":"abcdefgh","commit":{"verification":{"verified":"yes","reason":"valid"}}}]""", "the answer of GitHub cannot be read: ")]
    [InlineData("""{"message":"x"}""", "the answer of GitHub cannot be read: ")]
    [InlineData("<html>", "the answer of GitHub cannot be read: ")]
    public void An_Answer_Of_GitHub_Is_Read_Strictly(string answer, string expected)
    {
        IReadOnlyDictionary<string, CommitSignature>? known = GitHub.SignaturesOf("/", ["abcdefgh"], Answer, out string? problem);

        Assert.StartsWith(expected, known is null ? problem : $"{known["abcdefgh"].IsVerified} {known["abcdefgh"].Reason} {known["abcdefgh"].Account}");

        byte[]? Answer(string root, string path, out string? problem)
        {
            problem = null;
            return Encoding.UTF8.GetBytes(answer);
        }
    }

    [Fact(Timeout = 600000)]
    public void One_Answer_Covers_A_Hundred_Commits()
    {
        string[] history = [.. Enumerable.Range(0, 1000).Select(static number => $"{number:D8}")];
        var asked = new List<string>();

        IReadOnlyDictionary<string, CommitSignature>? known = GitHub.SignaturesOf("/", [.. history.Where(static (_, index) => index % 7 == 0)], Answer, out string? problem);

        Assert.Null(problem);
        Assert.Equal(10, asked.Count);
        Assert.Equal("repos/{owner}/{repo}/commits?sha=00000000&per_page=100", asked[0]);
        Assert.Equal("00000994", known!["00000994"].Account);

        byte[]? Answer(string root, string path, out string? problem)
        {
            problem = null;
            asked.Add(path);
            int first = int.Parse(path.Split("sha=")[1].Split('&')[0]);
            return Encoding.UTF8.GetBytes($"[{string.Join(",", history.Skip(first).Take(100).Select(static commit =>
                $$$"""{"sha":"{{{commit}}}","commit":{"verification":{"verified":true,"reason":"valid"}},"committer":{"login":"{{{commit}}}"}}"""))}]");
        }
    }

    [Theory(Timeout = 600000)]
    [InlineData("gh says: gh: No commit found for SHA: abcdefgh (HTTP 422)", "GitHub does not know commit abcdefg. It has to be pushed first")]
    [InlineData("gh says: gh: Not Found (HTTP 404)", "gh says: gh: Not Found (HTTP 404)")]
    [InlineData("gh cannot be started. It has to be installed", "gh cannot be started. It has to be installed")]
    public void An_Unknown_Commit_Is_Told_From_An_Unknown_Repository(string single, string expected)
    {
        string list = single.Contains("HTTP") ? "gh says: gh: Not Found (HTTP 404)" : single;

        Assert.Null(GitHub.SignaturesOf("/", ["abcdefgh"], Refuse, out string? problem));
        Assert.Equal(expected, problem);

        byte[]? Refuse(string root, string path, out string? problem)
        {
            problem = path.Contains('?') && path.Contains("commits?") ? list : single;
            return null;
        }
    }
}
