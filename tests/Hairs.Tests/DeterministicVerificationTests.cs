// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using System.Text.Json.Nodes;
using Hairs.Cli.Assurance;

namespace Hairs.Tests;

public sealed class DeterministicVerificationTests
{
    [Theory(Timeout = 600000)]
    [InlineData("passed", 1, false, false, true)]
    [InlineData("failed", 1, false, false, false)]
    [InlineData("ambiguous", 1, false, false, false)]
    [InlineData(null, 4, false, false, false)]
    [InlineData(null, 1, true, false, false)]
    [InlineData("incomplete", 1, false, true, false)]
    [InlineData("passed", 2, false, false, false)]
    public void Release_checks_use_only_current_unambiguous_scoped_evidence(
        string? expectedResult, int tier, bool changeReference, bool directive, bool credit)
    {
        using var project = new TemporaryComponent();
        bool native = tier == 2;
        project.Project("Probe.csproj");
        project.Write("hairs.config.json", """
            {
              "schema": 1,
              "projects": ["Probe.csproj"],
              "verificationPolicy": "verification.json",
              "spdx": {"copyright": ["2026 HAIRS contributors"], "license": "Apache-2.0"}
            }
            """);
        const string constant = "public const int Limit = 42;";
        const string pinvoke = """
            [global::System.Runtime.InteropServices.DllImportAttribute("kernel32.dll", SetLastError = true)]
            [return: global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.Bool)]
            internal static extern bool CloseHandle(nint handle);
            """;
        string source = """
            namespace Probe;

            // Hairs-AI: Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=TBF
            // Hairs-Human: PENDING
            public static class Constants
            {
                // Hairs-AI: Origin=AI; IP=None; Security=Low; Resources=0; Fingerprint=TBF
                // Hairs-Human: PENDING
                public const int Limit = 42;
            }
            """;
        project.Write("Constants.cs", (directive ? "#define DECLARATIONS\n" : "") +
            (native ? source.Replace(constant, pinvoke.Replace("\n", "\n    ")) : source));
        Assert.Equal(0, project.Run("generate", "--root", project.Root).Exit);

        var entry = new
        {
            file = "Constants.cs",
            assembly = "Probe",
            subject = native ? "Probe.Constants.CloseHandle(nint)" : "Probe.Constants.Limit",
            scope = native ? "native-api-declaration-syntax" : "literal-constant-declaration",
            locator = "test specification, §1",
            declaration = native ? pinvoke : expectedResult == "failed" ? "public const int Limit = 43;" : constant,
        };
        string catalog = JsonSerializer.Serialize(new
        {
            schema = 1,
            reference = "Test specification",
            version = "1",
            tier,
            entries = expectedResult == "ambiguous" ? new[] { entry, entry } : new[] { entry },
        });
        project.Write("reference.json", catalog);
        var policy = new JsonObject
        {
            ["schema"] = 1,
            ["reviewer"] = "Test Reviewer",
            ["rulesetVersion"] = DeterministicVerification.RulesetVersion,
            ["referenceFile"] = "reference.json",
        };
        project.Write("verification.json", policy.ToJsonString());

        JsonObject Check()
        {
            var result = project.Run("check", "--root", project.Root, "--release", "--json", "-");
            Assert.Equal(1, result.Exit);
            return JsonNode.Parse(result.Output)!.AsObject();
        }

        JsonNode proposed = Check()["deterministicVerification"]!;
        policy["referenceFingerprint"] = proposed["referenceFingerprint"]!.GetValue<string>();
        policy["verifierFingerprint"] = proposed["verifierFingerprint"]!.GetValue<string>();
        project.Write("verification.json", policy.ToJsonString());
        if (changeReference)
            project.Write("reference.json", catalog + "\n");

        JsonObject check = Check();
        Assert.Equal(credit ? 1 : 2, check["rules"]!["J11"]!.GetValue<int>());
        Assert.Single(check["rules"]!.AsObject());
        JsonNode verification = check["deterministicVerification"]!;
        if (expectedResult is null)
        {
            Assert.NotNull(verification["problem"]);
            Assert.Empty(verification["results"]!.AsArray());
            return;
        }

        JsonArray results = verification["results"]!.AsArray();
        Assert.Equal(expectedResult == "ambiguous" ? 2 : 1, results.Count);
        Assert.All(results, evidence =>
        {
            Assert.Equal(expectedResult, evidence!["result"]!.GetValue<string>());
            Assert.Equal(!credit, evidence["humanReviewRequired"]!.GetValue<bool>());
            Assert.StartsWith("sha256:", evidence["sourceFingerprint"]!.GetValue<string>());
        });
        Assert.Contains("PENDING", project.Read("Constants.cs"));
    }
}
