// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Hairs.Assurance;
using Hairs.Cli.Assurance;
using static Hairs.Tests.AssurancePlanning;

namespace Hairs.Tests;

/// <summary>
/// Signatures of older versions with six characters of the fingerprint: what they still count for, and how
/// <c>assurance migrate</c> completes them with the Git history.
/// </summary>
public sealed class SignatureMigrationTests
{
    /// <summary>Code that somebody signed, and other code with the same six characters. Finding it took three seconds.</summary>
    private const string Signed = "4096", Prepared = "1075799247", Six = "2D2700";

    private const string SecondMethod = "public static int Twice(int size) { return size * 2; }";

    private static readonly string Whole = Fingerprint(Gate("PENDING"), ".IsAllowed(int)");

    private static readonly string Second = Fingerprint($"class C {{ {SecondMethod} }}", ".Twice(int)");

    private static string Gate(string human, string limit = Signed, string machine = Six, string marker = "Hairs") =>
        "namespace Probe;\n" +
        "\n" +
        "public static class Gate\n" +
        "{\n" +
        $"    // {marker}-AI:           Origin=AI; IP=Low; Security=Low; Resources=1; Fingerprint={machine}\n" +
        $"    // {marker}-Human:        {human}\n" +
        "    public static bool IsAllowed(int size)\n" +
        "    {\n" +
        $"        return size > 0 && size < {limit};\n" +
        "    }\n" +
        "}\n";

    private static string Human(string text) => LineWith(text, "// Hairs-Human:").Trim()["// Hairs-Human:".Length..].Trim();

    [Fact(Timeout = 600000)]
    public void Six_Characters_Do_Not_Tell_Prepared_Code_Apart_And_The_Whole_Fingerprint_Does()
    {
        string prepared = Fingerprint(Gate("PENDING", Prepared), ".IsAllowed(int)");

        Assert.StartsWith(Six, Whole);
        Assert.StartsWith(Six, prepared);
        Assert.NotEqual(Whole, prepared);
        Assert.Equal(AssuranceUnitState.Stale, After(Plan(("x.cs", Gate($"EB; Fingerprint={Whole}", Prepared))), ".IsAllowed(int)").State);
    }

    [Theory(Timeout = 600000)]
    // A signature of this version.
    [InlineData("EB; Fingerprint=<whole>", "<whole>", "EB; Fingerprint=<whole>", AssuranceUnitState.Verified)]
    [InlineData("EB", "<whole>", "EB; Fingerprint=<whole>", AssuranceUnitState.Verified)]
    // One of an older version stays what it is: it fits, but that proves nothing.
    [InlineData("EB; Fingerprint=2D2700", "2D2700", "EB; Fingerprint=2D2700", AssuranceUnitState.HumanApprovedPendingFingerprint)]
    [InlineData("EB; Security=High; Fingerprint=2D2700", "<whole>", "EB; Security=High; Fingerprint=2D2700", AssuranceUnitState.HumanApprovedPendingFingerprint)]
    // The reviewer saw six characters in the machine line. The next generation must not turn them into more.
    [InlineData("EB", "2D2700", "EB; Fingerprint=2D2700", AssuranceUnitState.HumanApprovedPendingFingerprint)]
    [InlineData("EB; Fingerprint=TBF; CS=1", "2D2700", "EB; CS=1; Fingerprint=2D2700", AssuranceUnitState.HumanApprovedPendingFingerprint)]
    // The code has changed since.
    [InlineData("EB; Fingerprint=112233", "112233", "STALE; Previous=EB@112233", AssuranceUnitState.Stale)]
    [InlineData("EB", "112233", "STALE; Previous=EB@112233", AssuranceUnitState.Stale)]
    [InlineData("EB; Fingerprint=2D27", "2D2700", "STALE; Previous=EB@2D27", AssuranceUnitState.Stale)]
    [InlineData("EB; Fingerprint=2d2700", "2D2700", "STALE; Previous=EB@2d2700", AssuranceUnitState.Stale)]
    [InlineData("EB; Fingerprint=2D27000", "2D2700", "STALE; Previous=EB@2D27000", AssuranceUnitState.Stale)]
    public void The_Generator_Keeps_What_Was_Signed(string human, string machine, string expected, AssuranceUnitState state)
    {
        string text = Gate(human.Replace("<whole>", Whole), machine: machine.Replace("<whole>", Whole));
        AssurancePlan plan = Plan(("x.cs", text));
        AssurancePlan again = Replan(plan, Config());

        Assert.Equal(expected.Replace("<whole>", Whole), Human(Desired(plan, "x.cs")));
        Assert.EndsWith($"Fingerprint={Whole}", LineWith(Desired(plan, "x.cs"), "// Hairs-AI:"));
        Assert.Equal(state, After(plan, ".IsAllowed(int)").State);
        Assert.Equal(state, After(again, ".IsAllowed(int)").State);
        Assert.Empty(again.Changes);
    }

    [Fact(Timeout = 600000)]
    public void The_Check_Reports_Each_Short_Signature_And_Everything_Else_Of_An_Older_Version_Once()
    {
        string text = Gate($"EB; Fingerprint={Six}");
        string two = Gate("PENDING").Replace("Gate", "Other").Replace("}\n}\n", "}\n\n" +
            $"    // Hairs-AI:           Origin=AI; IP=Low; Security=Low; Resources=1; Fingerprint={Second[..6]}\n" +
            $"    // Hairs-Human:        PENDING\n    {SecondMethod}\n}}\n");
        AssurancePlan plan = Plan(("x.cs", text), ("y.cs", two));
        AssuranceViolation[] found = [.. AssuranceChecks.Run(plan, Config(), new AssuranceCheckOptions())];

        Assert.Equal(
            [
                ("x.cs has 1 machine line with a fingerprint of six characters, as older versions of HAIRS wrote it", "hairs assurance generate"),
                ("x.cs(7): Probe.Gate.IsAllowed(int) approves Fingerprint=2D2700, which has only six characters. Other code with the " +
                    "same six is easy to find, so they do not show which version was approved", "hairs assurance migrate"),
                ("y.cs has 2 machine lines with a fingerprint of six characters, as older versions of HAIRS wrote it", "hairs assurance generate"),
            ],
            found.Where(static violation => violation.Rule == "J3").Select(static violation => (violation.Message, violation.Remedy)));

        // Such a line is out of date, but not unreadable.
        Assert.DoesNotContain(found, static violation => violation.Rule == "J2" && violation.Message.Contains("IsAllowed"));

        AssurancePlan current = Replan(plan, Config());
        AssuranceArtefact manifest = current.Artefacts.Single(static artefact => artefact.Kind == AssuranceArtefactKind.Manifest);
        string older = current.UnitsAfter.Select(static unit => unit.Fingerprint)
            .Concat(current.Files.Select(static file => file.FileFingerprint))
            .Aggregate(manifest.Current, static (json, whole) => json.Replace(whole, whole[..6]));

        AssuranceViolation once = Assert.Single(AssuranceManifest.Violations(
            manifest.RelativePath,
            current.Files.Select(static file => new AssuranceManifestFile(file.Source.RelativePath, file.FileFingerprint)),
            current.UnitsAfter,
            older,
            "hairs assurance generate"));
        Assert.Equal("hairs.manifest.json has fingerprints of six characters, as older versions of HAIRS wrote them", once.Message);

        // For a release, such a signature does not count.
        Assert.Contains(
            AssuranceChecks.Run(current, Config(), new AssuranceCheckOptions(Release: true)),
            static violation => violation.Rule == "J11" && violation.Message.Contains("Probe.Gate.IsAllowed(int) is HUMAN_APPROVED_PENDING_FINGERPRINT"));
    }

    [Fact(Timeout = 600000)]
    public void A_Message_Shows_More_If_Two_Fingerprints_Begin_Alike()
    {
        string alike = Whole[..63] + (Whole[63] == '0' ? '1' : '0');
        string[] found = [.. AssuranceChecks.Run(Plan(("x.cs", Gate($"EB; Fingerprint={alike}", machine: alike))), Config(), new AssuranceCheckOptions())
            .Where(static violation => violation.Rule == "J3")
            .Select(static violation => violation.Message)];

        Assert.Equal(
            [
                $"x.cs(7): Probe.Gate.IsAllowed(int) records Fingerprint={alike} and the current code computes {Whole}",
                $"x.cs(7): Probe.Gate.IsAllowed(int) approves Fingerprint={alike}, which is neither the current {Whole} nor preserved as Previous",
            ],
            found);
    }

    [Fact(Timeout = 600000)]
    public void Signing_Again_Leaves_The_Short_Fingerprint_Behind()
    {
        AssuranceDocument document = AssuranceDocument.Read(Gate($"EB; Security=High; Fingerprint={Six}"));
        AssuranceUnit unit = document.Units.Single(static unit => unit.Annotation is not null);

        Assert.Equal("EB; Security=High", AssuranceDocument.ApprovalBody(unit, "EB"));
        Assert.Equal("RV", AssuranceDocument.ApprovalBody(unit, "RV"));
    }

    [Theory(Timeout = 600000)]
    [InlineData("EB; Fingerprint=2D2700", "2D2700")]
    [InlineData("EB; Security=High; CS=3; Fingerprint=2D2700", "2D2700")]
    [InlineData("EB", "2D2700")]
    [InlineData("EB; Fingerprint=TBF", "2D2700")]
    public void A_Signature_In_The_History_Is_Completed(string human, string machine)
    {
        using var component = Create();
        component.Write("src/Gate.cs", Gate("PENDING"));
        component.Commit();
        component.Write("src/Gate.cs", Gate(human, machine: machine));
        component.Commit();

        // A later version has other lines, another file name and another class, but the same method.
        File.Delete(component.PathOf("src/Gate.cs"));
        component.Write("src/Limits.cs", Gate(human, machine: machine).Replace("class Gate", "class Limits").Replace("&& size", "&&\n            size"));
        component.Commit();

        string before = component.Read("src/Limits.cs");
        (int exit, string output, string error) = component.Run("migrate", "--root", component.Root, "--dry-run");
        Assert.Equal((0, string.Empty), (exit, error));
        Assert.Contains("Would complete 1 signature with the Git history. To review again: 0. Not committed yet: 0.", output);
        Assert.Equal(before, component.Read("src/Limits.cs"));

        (exit, output, error) = component.Run("migrate", "--root", component.Root);
        Assert.Equal((0, string.Empty), (exit, error));
        Assert.Contains("Completed 1 signature with the Git history.", output);
        string body = string.Join("; ", human.Split("; ").Where(static part => !part.StartsWith("Fingerprint", StringComparison.Ordinal)));
        Assert.Equal($"{body}; Fingerprint={Whole}", Human(component.Read("src/Limits.cs")));
        Assert.Equal(before.Replace(human, $"{body}; Fingerprint={Whole}"), component.Read("src/Limits.cs"));

        // Nothing is left to do, and the signature counts.
        Assert.Equal(0, component.Run("generate", "--root", component.Root).Exit);
        Assert.Contains("Human-reviewed:  1 of 2", component.Run("status", "--root", component.Root).Output);
        Assert.DoesNotContain("signature", component.Run("migrate", "--root", component.Root).Output);
    }

    [Theory(Timeout = 600000)]
    [InlineData("later")]
    [InlineData("with another signature")]
    [InlineData("in a merge")]
    [InlineData("below a whole signature")]
    public void Exchanged_Code_Needs_A_New_Review(string when)
    {
        using var component = Create();
        component.Write("src/Gate.cs", Gate($"EB; Fingerprint={(when == "below a whole signature" ? Whole : Six)}"));
        component.Write("src/Other.cs", Gate("PENDING").Replace("Gate", "Other").Replace(Signed, "7"));
        component.Commit();

        string exchanged = Gate($"EB; Fingerprint={Six}", Prepared);
        if (when == "in a merge")
        {
            component.Git("checkout", "-q", "-b", "side");
            component.Write("src/Third.cs", "namespace Probe;\n\npublic static class Third;\n");
            component.Commit();
            component.Git("checkout", "-q", "-");
            component.Write("src/Fourth.cs", "namespace Probe;\n\npublic static class Fourth;\n");
            component.Commit();
            component.Git("merge", "-q", "--no-commit", "side");
        }

        component.Write("src/Gate.cs", when == "with another signature"
            ? exchanged.Replace("public static class Gate", "// Hairs-AI: Origin=AI; IP=Low; Security=Low; Resources=0; Fingerprint=TBF\n// Hairs-Human: RV\npublic static class Gate")
            : exchanged);
        component.Commit();

        (int exit, string output, string error) = component.Run("migrate", "--root", component.Root);

        Assert.Equal(1, exit);
        Assert.Contains("Probe.Gate.IsAllowed(int): EB signed other code with the same six characters in commit ", error);
        Assert.Contains("Completed 0 signatures with the Git history. To review again: 1. Not committed yet: 0.", output);
        Assert.Contains($"// Hairs-Human:        STALE; Previous=EB@{Six}", component.Read("src/Gate.cs"));
    }

    [Theory(Timeout = 600000)]
    [InlineData("in Latin-1")]
    [InlineData("in UTF-16")]
    [InlineData("below an unusual line break")]
    [InlineData("in code that is switched off")]
    [InlineData("above code that had changed already")]
    [InlineData("in a file that is too large")]
    [InlineData("in UTF-16, in a file with another name")]
    [InlineData("with an unusual line break behind it")]
    public void A_Signature_That_Nobody_Can_Read_Any_More_Needs_A_New_Review(string where)
    {
        using var component = Create();
        string signed = Gate($"EB; Fingerprint={Six}");
        string text = where switch
        {
            "in Latin-1" or "in UTF-16" => "// \u00FC\n" + signed,
            "below an unusual line break" => signed.Replace("namespace Probe;\n", "namespace Probe; // a\u2028// b\n"),
            "in code that is switched off" => signed.Replace("    // Hairs-AI", "#if NEVER\n    // Hairs-AI").Replace("    }\n}\n", "    }\n#endif\n}\n"),
            "above code that had changed already" => Gate($"EB; Fingerprint={Six}", "5"),
            "in UTF-16, in a file with another name" => signed,
            "with an unusual line break behind it" => signed.Replace($"EB; Fingerprint={Six}\n", $"EB; Fingerprint={Six}\u2028\n"),
            _ => signed + "// " + new string('x', 3000000),
        };
        component.WriteBytes("src/Gate.cs", where switch
        {
            "in Latin-1" => System.Text.Encoding.Latin1.GetBytes(text),
            "in UTF-16" or "in UTF-16, in a file with another name" => [0xFF, 0xFE, .. System.Text.Encoding.Unicode.GetBytes(text)],
            _ => System.Text.Encoding.UTF8.GetBytes(text),
        });
        if (where.EndsWith("another name"))
            component.Git("mv", "-f", "-k", "src/Gate.cs", "src/Old.cs");

        string commit = component.Commit();
        File.Delete(component.PathOf("src/Old.cs"));

        // The next commit repairs the file, and exchanges the code.
        component.Write("src/Gate.cs", Gate($"EB; Fingerprint={Six}", Prepared));
        component.Commit();

        (int exit, _, string error) = component.Run("migrate", "--root", component.Root);

        Assert.Equal(1, exit);
        Assert.Contains($"Probe.Gate.IsAllowed(int): nobody can tell which code EB signed in commit {commit[..7]}. It needs a new review.", error);
        Assert.Equal($"STALE; Previous=EB@{Six}", Human(component.Read("src/Gate.cs")));
    }

    [Fact(Timeout = 600000)]
    public void Each_Completed_Signature_Is_Shown_With_Its_First_Commit_And_Its_Author()
    {
        using var component = Create();
        component.Write("src/Gate.cs", Gate($"EB; Security=High; Fingerprint={Six}"));
        component.Write("src/Text.cs", $"namespace Probe;\n\npublic static class Text\n{{\n    public const string Line = \"// Hairs-Human: EB; Fingerprint={Whole}; CS=1\";\n}}\n");
        component.Git("add", "--all");
        component.Git("commit", "-q", "-m", "a change", "--author", "J\u00F6rg\u202E <j@example.invalid>");
        string commit = component.Git("rev-parse", "HEAD");
        component.Write("src/Gate.cs", "// moved down\n" + component.Read("src/Gate.cs"));
        component.Commit();

        (int exit, string output, string error) = component.Run("migrate", "--root", component.Root);

        Assert.Equal((0, string.Empty), (exit, error));
        Assert.StartsWith($"  src/Gate.cs(8): Probe.Gate.IsAllowed(int): EB; Security=High, since commit {commit[..7]} by J\\u00F6rg\\u202E", output);
    }

    [Fact(Timeout = 600000)]
    public void A_Changed_Assessment_Is_Shown_With_The_Commit_That_Changed_It()
    {
        using var component = Create();
        component.Write("src/Gate.cs", Gate($"EB; Security=Critical; Fingerprint={Six}"));
        component.Commit();
        component.Write("src/Gate.cs", Gate($"EB; Fingerprint={Six}"));
        component.Git("add", "--all");
        component.Git("commit", "-q", "-m", "a change", "--author", "Agent <agent@example.invalid>");
        string commit = component.Git("rev-parse", "HEAD");

        string output = component.Run("migrate", "--root", component.Root, "--dry-run").Output;
        Assert.StartsWith($"  src/Gate.cs(7): Probe.Gate.IsAllowed(int): EB, since commit {commit[..7]} by Agent", output);

        // One that nobody has committed stays as it is.
        component.Write("src/Gate.cs", Gate($"EB; Security=Low; Fingerprint={Six}"));
        Assert.Contains("no commit has this signature of EB.", component.Run("migrate", "--root", component.Root).Error);
    }

    [Fact(Timeout = 600000)]
    public void A_Merge_Cannot_Hide_What_Was_Signed()
    {
        using var component = Create();
        component.Write("src/Gate.cs", Gate("PENDING"));
        component.Commit();
        component.Git("checkout", "-q", "-b", "side");
        component.Write("src/Gate.cs", Gate($"EB; Fingerprint={Six}", Prepared));
        component.Commit();
        component.Git("checkout", "-q", "-");
        component.Write("src/Gate.cs", Gate($"EB; Fingerprint={Six}"));
        component.Commit();

        // The result has the files of one branch, so Git leaves the other one out of the history of these files.
        component.Git("checkout", "-q", "side");
        component.Git("merge", "-q", "-s", "ours", "-m", "merge", "-");

        (int exit, _, string error) = component.Run("migrate", "--root", component.Root);

        Assert.Equal(1, exit);
        Assert.Contains("EB signed other code with the same six characters", error);
        Assert.Equal($"STALE; Previous=EB@{Six}", Human(component.Read("src/Gate.cs")));
    }

    [Fact(Timeout = 600000)]
    public void A_Signature_That_Came_With_A_Merge_Is_Found()
    {
        using var component = Create();
        component.Write("src/Gate.cs", Gate("PENDING"));
        component.Commit();
        component.Git("checkout", "-q", "-b", "side");
        component.Write("src/Third.cs", "namespace Probe;\n\npublic static class Third;\n");
        component.Commit();
        component.Git("checkout", "-q", "-");
        component.Write("src/Fourth.cs", "namespace Probe;\n\npublic static class Fourth;\n");
        component.Commit();
        component.Git("merge", "-q", "--no-commit", "side");
        component.Write("src/Gate.cs", Gate($"EB; Fingerprint={Six}"));
        component.Commit();
        component.Git("config", "log.diffMerges", "off");

        (int exit, _, string error) = component.Run("migrate", "--root", component.Root);

        Assert.Equal((0, string.Empty), (exit, error));
        Assert.Equal($"EB; Fingerprint={Whole}", Human(component.Read("src/Gate.cs")));
    }

    [Theory(Timeout = 600000)]
    [InlineData(false)]
    [InlineData(true)]
    public void A_Component_In_A_Subfolder_With_Unusual_Names_Is_Found(bool isExchanged)
    {
        using var repository = Create();
        repository.Write("parts/Prüfung 1/hairs.config.json", repository.Read("hairs.config.json"));
        repository.Project("parts/Prüfung 1/src/Probe.csproj");
        string text = Gate($"EB; Fingerprint={Six}");
        repository.Write("old/notes.txt", text);
        repository.Write("old/Tür & \u6771 (1).CS", text);
        repository.Commit();
        repository.Git("mv", "old/Tür & \u6771 (1).CS", "parts/Prüfung 1/src/Gate.cs");
        if (isExchanged)
            repository.Write("parts/Prüfung 1/src/Gate.cs", Gate($"EB; Fingerprint={Six}", Prepared));
        repository.Commit();
        repository.Git("config", "diff.relative", "true");

        (int exit, _, string error) = repository.Run("migrate", "--root", repository.PathOf("parts/Prüfung 1"));

        if (isExchanged)
            Assert.Contains("EB signed other code with the same six characters", error);
        Assert.Equal(isExchanged ? 1 : 0, exit);
        Assert.Equal(isExchanged ? $"STALE; Previous=EB@{Six}" : $"EB; Fingerprint={Whole}", Human(repository.Read("parts/Prüfung 1/src/Gate.cs")));
    }

    [Fact(Timeout = 600000)]
    public void The_Markers_Of_Broiler_Count_In_The_History_And_Are_Renamed()
    {
        using var component = Create();
        component.Write("src/Gate.cs", Gate($"EB; Fingerprint={Six}", marker: "Broiler"));
        component.Commit();

        (int exit, string output, string error) = component.Run("migrate", "--root", component.Root);

        Assert.Equal((0, string.Empty), (exit, error));
        Assert.Contains("Migrated 2 tags in 1 files. 0 files failed.", output);
        Assert.Contains("Completed 1 signature with the Git history.", output);
        Assert.Equal(Gate($"EB; Fingerprint={Whole}"), component.Read("src/Gate.cs"));
    }

    [Fact(Timeout = 600000)]
    public void A_Signature_That_Nobody_Committed_Stays_As_It_Is()
    {
        using var component = Create();
        component.Write("src/Gate.cs", Gate("PENDING"));
        component.Commit();
        string text = Gate($"EB; Fingerprint={Six}");
        component.Write("src/Gate.cs", text);

        (int exit, string output, string error) = component.Run("migrate", "--root", component.Root);

        Assert.Equal(1, exit);
        Assert.Contains("src/Gate.cs(7): Probe.Gate.IsAllowed(int): no commit has this signature of EB. Commit it, and run this again.", error);
        Assert.Contains("Completed 0 signatures with the Git history. To review again: 0. Not committed yet: 1.", output);
        Assert.Equal(text, component.Read("src/Gate.cs"));

        // The signature of somebody else does not help.
        component.Write("src/Gate.cs", Gate($"RV; Fingerprint={Six}"));
        component.Commit();
        component.Write("src/Gate.cs", text);
        Assert.Equal(1, component.Run("migrate", "--root", component.Root).Exit);
        Assert.Equal(text, component.Read("src/Gate.cs"));
    }

    [Theory(Timeout = 600000)]
    [InlineData(false)]
    [InlineData(true)]
    public void Without_The_Complete_History_Nothing_Is_Proven(bool shallow)
    {
        using var origin = Create(repository: shallow);
        string text = Gate($"EB; Fingerprint={Six}", marker: "Broiler");
        origin.Write("src/Gate.cs", text);
        using var clone = new TemporaryComponent();
        if (shallow)
        {
            origin.Commit();
            origin.Write("src/Other.cs", "namespace Probe;\n\npublic static class Other;\n");
            origin.Commit();
            clone.Git("clone", "-q", "--depth", "1", new Uri(origin.Root).AbsoluteUri, "copy");
        }

        string root = shallow ? clone.PathOf("copy") : origin.Root;
        (int exit, string output, string error) = origin.Run("migrate", "--root", root);

        Assert.Equal(1, exit);
        Assert.Contains("1 signature with six characters cannot be completed. Only the whole Git history shows what was signed, but ", error);
        Assert.Contains(shallow ? "but this clone is shallow. Run 'git fetch --unshallow'" : "but git says: fatal: not a git repository", error);

        // The markers do not depend on it.
        Assert.Contains("Migrated 2 tags in 1 files.", output);
        Assert.Equal(Gate($"EB; Fingerprint={Six}"), File.ReadAllText(Path.Combine(root, "src", "Gate.cs")));
    }

    [Fact(Timeout = 600000)]
    public void Without_Short_Signatures_No_History_Is_Needed()
    {
        using var component = Create(repository: false);
        string text = Gate($"EB; Fingerprint={Whole}").Replace("public static class Gate",
            $"// Hairs-AI: Origin=AI; IP=Low; Security=Low; Resources=0; Fingerprint={Six}\n// Hairs-Human: STALE; Previous=EB@{Six}\npublic static class Gate");
        component.Write("src/Gate.cs", text);

        (int exit, string output, string error) = component.Run("migrate", "--root", component.Root);

        Assert.Equal((0, $"Migrated 0 tags in 0 files. 0 files failed.{Environment.NewLine}", string.Empty), (exit, output, error));
        Assert.Equal(text, component.Read("src/Gate.cs"));
    }

    [Fact(Timeout = 600000)]
    public void Generate_And_Status_Say_That_Signatures_Are_Left()
    {
        using var component = Create(repository: false);
        component.Write("src/Gate.cs", Gate($"EB; Fingerprint={Six}"));

        Assert.Contains("1 signature with six characters. Run 'hairs assurance migrate' to complete what the Git history proves.",
            component.Run("generate", "--root", component.Root).Output);
        Assert.Contains("Human line:      0 PENDING, 0 STALE, 1 signed with six characters ('migrate' completes them)",
            component.Run("status", "--root", component.Root).Output);
    }

    [Fact(Timeout = 600000)]
    public void The_Wizard_Asks_Again_And_Writes_The_Whole_Fingerprint()
    {
        using var component = Create(repository: false);
        component.Write("src/Gate.cs", Gate($"EB; Fingerprint={Six}"));

        Assert.Equal(0, Wizard(component, "--prepare").Exit);
        Assert.Equal($"EB; Fingerprint={Six}", Human(component.Read("src/Gate.cs")));

        string review = Wizard(component, "--review", "d\nEB\n\na\nread it again\n").Output;
        Assert.Contains($"Probe.Gate.IsAllowed(int) [HUMAN_APPROVED_PENDING_FINGERPRINT, {Whole[..12]}]", review);
        string finalized = Wizard(component, "--finalize").Output;
        Assert.Contains($"[{Whole[..12]}]", finalized);
        Assert.DoesNotContain("git commit -S", finalized);
        Assert.Equal($"EB; Fingerprint={Whole}", Human(component.Read("src/Gate.cs")));
    }

    [Fact(Timeout = 600000)]
    public void A_Session_Of_An_Older_Version_Is_Not_Continued()
    {
        using var component = Create(repository: false);
        component.Write("src/Gate.cs", Gate("PENDING"));
        const string Session = """{"Schema":1,"Component":"Probe","ConfigurationHash":"","Queue":[]}""";
        component.Write(".hairs-wizard/session.json", Session);

        foreach (string mode in new[] { "--prepare", "--review", "--finalize" })
        {
            (int exit, _, string error) = Wizard(component, mode);
            Assert.Equal(2, exit);
            Assert.Contains("an older version of HAIRS prepared this session, with fingerprints of six characters; finalize it with that version", error);
        }

        Assert.Equal(Session, component.Read(".hairs-wizard/session.json"));
        component.Write(".hairs-wizard/session.json", Session.Replace("1", "3"));
        Assert.Contains("unsupported review session format", Wizard(component, "--review").Error);
    }

    private static (int Exit, string Output, string Error) Wizard(TemporaryComponent component, string mode, string input = "")
    {
        using var reader = new StringReader(input);
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exit = AssuranceCommand.RunWizard([mode, "--root", component.Root], reader, output, error);
        return (exit, output.ToString(), error.ToString());
    }

    private static TemporaryComponent Create(bool repository = true)
    {
        var component = new TemporaryComponent();
        component.Project("src/Probe.csproj");
        component.Write("hairs.config.json",
            """{"schema":1,"component":"Probe","projects":["src/Probe.csproj"],"spdx":{"copyright":["2026 HAIRS contributors"],"license":"Apache-2.0"}}""");
        if (repository)
            component.Git("init", "-q");

        return component;
    }
}
