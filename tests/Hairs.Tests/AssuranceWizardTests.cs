// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System.IO;
using System;
using System.Linq;
using Hairs.Assurance;
using Hairs.Cli.Assurance;
using Xunit;

namespace Hairs.Tests;

public sealed class AssuranceWizardTests
{
    private const string Session = ".hairs-wizard/session.json";

    [Fact]
    public void PreviewAndRepeatedPreparationPreserveTheTreeAndQueue()
    {
        using var component = CreateComponent();
        string source = component.Read("Z.cs");
        var preview = Run(component, "--preview");
        Assert.Equal(0, preview.Exit);
        Assert.Contains("Unassessed", preview.Output);
        Assert.Equal(source, component.Read("Z.cs"));
        Assert.False(File.Exists(component.PathOf(Session)));
        Assert.False(File.Exists(component.PathOf("hairs.manifest.json")));

        component.Write("assessment.json",
            """{"schema":1,"assessments":[{"file":"Z.cs","unit":"Z","origin":"AI","ip":"Low","security":"Low","resources":1}]}""");
        var invalid = Run(component, "--prepare", args: ["--assessments", component.PathOf("assessment.json")]);
        Assert.Equal(2, invalid.Exit);
        Assert.Contains("require a valid declaration fingerprint", invalid.Error);
        Assert.Equal(source, component.Read("Z.cs"));

        var prepared = Run(component, "--prepare");
        Assert.Equal(0, prepared.Exit);
        Assert.Contains("Missing assessment:", prepared.Output);
        string saved = component.Read(Session);
        Assert.True(saved.IndexOf("A.cs", System.StringComparison.Ordinal) <
            saved.IndexOf("Z.cs", System.StringComparison.Ordinal));
        string generated = component.Read("Z.cs");
        Assert.Equal(0, Run(component, "--prepare").Exit);
        Assert.Equal(saved, component.Read(Session));
        Assert.Equal(generated, component.Read("Z.cs"));
        Assert.Contains("ExistingReviewer", generated);
        Assert.DoesNotContain("ExistingReviewer; Fingerprint=", generated);
    }

    [Fact]
    public void ChangedApprovalRequiresReviewAndFinalizationRecoversArtifacts()
    {
        using var component = CreateComponent();
        Assert.Equal(0, Run(component, "--prepare").Exit);
        string manifestBeforeEditing = component.Read("hairs.manifest.json");
        Assert.Equal(0, Run(component, "--review", "d\nPilotReviewer\nLater\na\nLooks good\nq\nRetain this question\n").Exit);
        var resumed = Run(component, "--review", "x\n");
        Assert.Contains("Approve: 1", resumed.Output);
        Assert.Contains("Retain this question", resumed.Output);

        component.Write("A.cs", component.Read("A.cs").Replace("WriteLine(1)", "WriteLine(2)", System.StringComparison.Ordinal));
        var stale = Run(component, "--finalize");
        Assert.Equal(1, stale.Exit);
        Assert.Contains("Review again:", stale.Error);
        Assert.DoesNotContain("PilotReviewer", component.Read("A.cs"));

        var refreshed = Run(component, "--review", "a\nPilotReviewer\nReviewed the edit\nx\n");
        Assert.Contains("Decision invalidated:", refreshed.Output);
        Assert.Contains("Retain this question", refreshed.Output);
        var finalized = Run(component, "--finalize");
        Assert.Equal(1, finalized.Exit);
        Assert.Contains("1 newly signed", finalized.Output);
        Assert.Contains("PilotReviewer; Fingerprint=", component.Read("A.cs"));
        Assert.DoesNotContain("ExistingReviewer; Fingerprint=", component.Read("Z.cs"));
        string signed = component.Read("A.cs");

        // Recreate the state after a signature write completed and the manifest write was interrupted.
        component.Write("hairs.manifest.json", manifestBeforeEditing);
        Assert.Contains("0 newly signed, 1 already signed", Run(component, "--finalize").Output);
        Assert.Equal(signed, component.Read("A.cs"));
        Assert.NotEqual(manifestBeforeEditing, component.Read("hairs.manifest.json"));
        Assert.Contains("0 written, 0 failed.", Run(component, "--finalize").Output);
    }

    [Fact]
    public void PreparationRetriesMatchingAssessmentsAfterSourceWrite()
    {
        using var component = CreateComponent();
        var scanner = AssuranceCommand.ScannerFor(null);
        string fingerprint = scanner.ScanFile(component.Read("Z.cs"), "Z.cs").Units
            .Single(unit => unit.Unit.Name.Contains("Unassessed", StringComparison.Ordinal)).Unit.Fingerprint;
        component.Write("assessment.json",
            $$"""{"schema":1,"assessments":[{"file":"Z.cs","unit":"Z.Unassessed()","fingerprint":"{{fingerprint}}","origin":"AI","ip":"Low","security":"Low","resources":1}]}""");
        string[] args = ["--assessments", component.PathOf("assessment.json")];
        var preview = Run(component, "--preview", args: args);
        Assert.True(preview.Exit == 0, preview.Output + preview.Error);
        Assert.Contains("would write hairs.manifest.json", preview.Output);
        Assert.False(File.Exists(component.PathOf(Session)));

        component.Write("CODE-ASSURANCE.md", "Hand-written review");
        string original = component.Read("Z.cs");
        Assert.Equal(1, Run(component, "--prepare", args: args).Exit);
        Assert.Equal(original, component.Read("Z.cs"));
        File.Delete(component.PathOf("CODE-ASSURANCE.md"));
        var prepared = Run(component, "--prepare", args: args);
        Assert.True(prepared.Exit == 0, prepared.Output + prepared.Error);
        string source = component.Read("Z.cs");

        File.Delete(component.PathOf(Session));
        File.Delete(component.PathOf("hairs.manifest.json"));
        var retried = Run(component, "--prepare", args: args);
        Assert.True(retried.Exit == 0, retried.Output + retried.Error);
        Assert.Equal(source, component.Read("Z.cs"));
        Assert.True(File.Exists(component.PathOf("hairs.manifest.json")));
        Assert.True(File.Exists(component.PathOf(Session)));
    }

    [Fact]
    public void ReturningFromEditorInvalidatesTheChangedApproval()
    {
        using var component = CreateComponent();
        Assert.Equal(0, Run(component, "--prepare").Exit);
        var result = Run(component, "--review",
            "d\nPilotReviewer\nLater\na\nLooks good\ne\nx\n",
            ["--editor", "test-editor"],
            (editor, path, _) =>
            {
                Assert.Equal("test-editor", editor);
                Assert.Equal(component.PathOf("Z.cs"), path);
                component.Write("A.cs", component.Read("A.cs").Replace("WriteLine(1)", "WriteLine(2)", StringComparison.Ordinal));
                return true;
            });
        Assert.Equal(0, result.Exit);
        Assert.Contains("Decision invalidated:", result.Output);
        Assert.Contains("Approve: 0", result.Output);
    }

    [Fact]
    public void ChangedConfigurationRequiresRefreshingTheQueueBeforeFinalization()
    {
        using var component = CreateComponent();
        Assert.Equal(0, Run(component, "--prepare").Exit);
        Assert.Equal(0, Run(component, "--review", "a\nPilotReviewer\nLooks good\nx\n").Exit);
        string config = component.Read("hairs.config.json");
        component.Write("hairs.config.json", config.Insert(1, "\"exclude\":[\"Z.cs\"],"));

        var refused = Run(component, "--finalize");
        Assert.Equal(2, refused.Exit);
        Assert.Contains("run --review to rebuild the queue", refused.Error);

        var refreshed = Run(component, "--review", "x\n");
        Assert.Equal(0, refreshed.Exit);
        Assert.Contains("queue was rebuilt", refreshed.Output);
        Assert.Contains("Decision invalidated:", refreshed.Output);
        Assert.DoesNotContain("Z.cs", component.Read(Session));
        Assert.Contains("Approve: 0", refreshed.Output);
    }

    private static TemporaryComponent CreateComponent()
    {
        var component = new TemporaryComponent();
        component.Project("Pilot.csproj");
        component.Write("hairs.config.json",
            """{"schema":1,"component":"Pilot","projects":["Pilot.csproj"],"spdx":{"copyright":["2026 Pilot"],"license":"Apache-2.0"}}""");
        component.Write("A.cs", """
            // Hairs-AI: Origin=AI; IP=Low; Security=Low; Resources=1
            // Hairs-Human: PENDING
            public class A
            {
                // Hairs-AI: Origin=AI; IP=Low; Security=Low; Resources=1
                // Hairs-Human: PENDING
                public void Number() { System.Console.WriteLine(1); }
            }
            """);
        component.Write("Z.cs", """
            // Hairs-AI: Origin=AI; IP=Low; Security=Low; Resources=1
            // Hairs-Human: ExistingReviewer
            public class Z
            {
                public void Unassessed() { System.Console.WriteLine(0); }
            }
            """);
        return component;
    }

    private static (int Exit, string Output, string Error) Run(
        TemporaryComponent component, string mode, string input = "", string[]? args = null,
        Func<string?, string, TextWriter, bool>? openEditor = null)
    {
        using var reader = new StringReader(input);
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exit = AssuranceCommand.RunWizard([mode, "--root", component.Root, .. args ?? []], reader, output, error, openEditor);
        return (exit, output.ToString(), error.ToString());
    }
}
