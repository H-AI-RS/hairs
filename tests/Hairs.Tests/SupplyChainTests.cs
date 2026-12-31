// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Hairs.Assurance;
using Hairs.Storage;
using Hairs.SupplyChain;
using Xunit;

namespace Hairs.Tests;

public sealed class SupplyChainTests
{
    private static readonly DateTimeOffset Stamp = DateTimeOffset.Parse("2026-11-04T12:00:00Z");

    [Theory]
    [InlineData(".github/workflows/ci.yml", SupplyChainAssetType.BuildPipeline)]
    [InlineData(".github/workflows/release.yaml", SupplyChainAssetType.BuildPipeline)]
    [InlineData("pack.ps1", SupplyChainAssetType.BuildPipeline)]
    [InlineData("build.sh", SupplyChainAssetType.BuildPipeline)]
    [InlineData("Directory.Packages.props", SupplyChainAssetType.PackageManifest)]
    [InlineData("Directory.Build.props", SupplyChainAssetType.PackageManifest)]
    [InlineData("src/MyLib/MyLib.csproj", SupplyChainAssetType.PackageManifest)]
    [InlineData("packages.lock.json", SupplyChainAssetType.PackageManifest)]
    [InlineData("hairs.config.json", SupplyChainAssetType.Configuration)]
    [InlineData(".gitattributes", SupplyChainAssetType.Configuration)]
    [InlineData("vendor/external.c", SupplyChainAssetType.ThirdPartyCode)]
    public void Classifies_Supply_Chain_Assets_Correctly(string path, SupplyChainAssetType expectedType)
    {
        Assert.True(SupplyChainAuditor.TryClassify(path, out SupplyChainAssetType actualType, out string desc));
        Assert.Equal(expectedType, actualType);
        Assert.False(string.IsNullOrWhiteSpace(desc));
    }

    [Theory]
    [InlineData("src/MyLib/Engine.cs")]
    [InlineData("tests/MyLib.Tests/UnitTest1.cs")]
    [InlineData("docs/index.md")]
    public void Non_Supply_Chain_Assets_Are_Not_Classified(string path)
    {
        Assert.False(SupplyChainAuditor.TryClassify(path, out _, out _));
        Assert.False(SupplyChainAuditor.IsSupplyChainAsset(path));
    }

    [Fact]
    public async Task Audits_Unreviewed_Supply_Chain_Asset()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "hairs-sc-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string workflowDir = Path.Combine(tempDir, ".github", "workflows");
            Directory.CreateDirectory(workflowDir);
            File.WriteAllText(Path.Combine(workflowDir, "ci.yml"), "name: CI\non: push\n");

            var storage = new FileSystemHairsStorage(tempDir);
            SupplyChainAuditReport report = await SupplyChainAuditor.AuditAsync(
                storage, [".github/workflows/ci.yml"]);

            Assert.Equal(1, report.TotalAssets);
            Assert.Equal(0, report.VerifiedCount);
            Assert.Equal(1, report.UnreviewedCount);
            Assert.False(report.IsCompliant);
            Assert.Equal(0.0, report.CoveragePercent);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task Audits_Verified_And_Stale_Supply_Chain_Assets()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "hairs-sc-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string scriptPath = Path.Combine(tempDir, "pack.ps1");
            const string originalContent = "Write-Host 'Building'\n";
            File.WriteAllText(scriptPath, originalContent);

            var storage = new FileSystemHairsStorage(tempDir);
            var store = new ReviewStore(storage);

            // Record human review
            FileReview review = FileReview.Empty("pack.ps1")
                .WithDecision(ReviewStatus.Reviewed, "Alice", originalContent, Stamp);
            await store.WriteAsync(review);

            // 1. Audit before change -> Verified
            SupplyChainAuditReport report1 = await SupplyChainAuditor.AuditAsync(
                storage, ["pack.ps1"]);

            Assert.Equal(1, report1.TotalAssets);
            Assert.Equal(1, report1.VerifiedCount);
            Assert.Equal(0, report1.StaleCount);
            Assert.True(report1.IsCompliant);
            Assert.Equal(100.0, report1.CoveragePercent);

            // 2. Tamper/change script content -> Stale!
            File.WriteAllText(scriptPath, "Write-Host 'Tampered script'\n");

            SupplyChainAuditReport report2 = await SupplyChainAuditor.AuditAsync(
                storage, ["pack.ps1"]);

            Assert.Equal(1, report2.TotalAssets);
            Assert.Equal(0, report2.VerifiedCount);
            Assert.Equal(1, report2.StaleCount);
            Assert.False(report2.IsCompliant);
            Assert.Equal(0.0, report2.CoveragePercent);
            Assert.True(report2.Assets[0].IsStale);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task An_Unchanged_Binary_Stays_Verified()
    {
        byte[] tool = [0x4D, 0x5A, 0x90, 0x00, 0x80, 0x81, 0x82, .. "payload"u8];

        using var repository = new TemporaryComponent();
        repository.WriteBytes("vendor/tool.bin", tool);
        await RecordAsync(repository, FileReview.Empty("vendor/tool.bin")
            .WithDecision(ReviewStatus.Reviewed, "Alice", tool, Stamp));

        SupplyChainAuditReport report = await AuditAsync(repository, "vendor/tool.bin");

        SupplyChainAsset asset = Assert.Single(report.Assets);
        Assert.True(asset.IsVerified);
        Assert.True(report.IsCompliant);

        // The plain SHA-256 of the file, as any other tool computes it.
        Assert.Equal("sha256-raw:2136d732039bddfc4756d41863214e1d3114e28fa28b5d72105fd460d3c506a8", asset.ContentHash);
    }

    [Theory]
    [InlineData(new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x80, 0x81, 0x82 }, new byte[] { 0x4D, 0x5A, 0x91, 0x00, 0xFF, 0xFE, 0xC0 })]
    [InlineData(new byte[] { 0x4D, 0x5A, 0x90, 0x0D, 0x0A }, new byte[] { 0x4D, 0x5A, 0x90, 0x0A })]
    public async Task A_Changed_Binary_Is_Stale(byte[] reviewed, byte[] changed)
    {
        // Decoded and normalized, the two cannot be told apart.
        Assert.Equal(
            ReviewContentHash.Normalize(Encoding.UTF8.GetString(reviewed)),
            ReviewContentHash.Normalize(Encoding.UTF8.GetString(changed)));

        using var repository = new TemporaryComponent();
        repository.WriteBytes("vendor/tool.bin", reviewed);
        await RecordAsync(repository, FileReview.Empty("vendor/tool.bin")
            .WithDecision(ReviewStatus.Reviewed, "Alice", reviewed, Stamp));

        repository.WriteBytes("vendor/tool.bin", changed);
        SupplyChainAuditReport report = await AuditAsync(repository, "vendor/tool.bin");

        Assert.True(Assert.Single(report.Assets).IsStale);
        Assert.False(report.IsCompliant);
    }

    [Theory]
    [InlineData("Write-Host 'Building'\nexit 0\n", false)]
    [InlineData("Write-Host 'Building'\r\nexit 0\r\n", false)]
    [InlineData("Write-Host 'Building'\r\nexit 0\r\n", true)]
    public async Task A_Text_Asset_Keeps_Its_Existing_Review_Across_Line_Endings(string checkout, bool byteOrderMark)
    {
        using var repository = new TemporaryComponent();
        repository.Write("pack.ps1", checkout, byteOrderMark);

        // Recorded by a version that hashed every file as text.
        await RecordAsync(repository, new FileReview
        {
            Path = "pack.ps1",
            Status = ReviewStatus.Reviewed,
            Reviewer = "Alice",
            ReviewedAt = Stamp,
            ReviewedContentHash = "sha256-nlf:b8bbf8ad26c045260343a2d9ca796f7cc13846667a92904e1ef2e1e5ba3a494e",
        });

        SupplyChainAuditReport report = await AuditAsync(repository, "pack.ps1");

        Assert.True(Assert.Single(report.Assets).IsVerified);
        Assert.True(report.IsCompliant);
    }

    [Theory]
    [InlineData("build.ps1", "a\nb\n", "a\r\nb\r\n", true)]
    [InlineData("build.ps1", "a\nb\n", "a\r\nb\n", false)]
    [InlineData("build.ps1", "# verify\n./verify\n", "# verify\r./verify\n", false)]
    [InlineData("build.sh", "set -e\n./verify\n", "set -e\r\n./verify\r\n", false)]
    public async Task Only_A_Checkout_May_Change_Line_Endings_And_Not_Those_Of_A_Shell_Script(
        string path, string reviewed, string current, bool verified)
    {
        using var repository = new TemporaryComponent();
        repository.Write(path, current);
        await RecordAsync(repository, FileReview.Empty(path)
            .WithDecision(ReviewStatus.Reviewed, "Alice", Encoding.UTF8.GetBytes(reviewed), Stamp));

        SupplyChainAuditReport report = await AuditAsync(repository, path);

        Assert.Equal(verified, Assert.Single(report.Assets).IsVerified);
        Assert.Equal(verified, report.IsCompliant);
    }

    [Theory]
    [InlineData("vendor/tool/bin/tool.exe", true)]
    [InlineData("vendor/obj/tool.exe", true)]
    [InlineData("vendor/tool/.vs/tool.exe", true)]
    [InlineData("vendor/tool/node_modules/tool.js", true)]
    [InlineData("vendor/tool/.hairs-review/tool.sh", true)]
    [InlineData("third_party/tool/artifacts/tool.exe", true)]
    [InlineData("vendor/tool/.git/config", false)]
    [InlineData("src/App/obj/App.csproj", false)]
    [InlineData("bin/Directory.Build.props", false)]
    public async Task Directories_Named_Like_Build_Output_Are_Audited_Only_Below_Vendored_Code(string path, bool audited)
    {
        using var repository = new TemporaryComponent();
        repository.Write(path, "content");

        Assert.Equal(audited ? [path] : [], await AuditedPathsAsync(repository));
    }

    [Fact]
    public async Task A_Link_Back_Up_Is_Not_Followed_Without_End()
    {
        using var repository = new TemporaryComponent();
        repository.Write("vendor/a/one.c", "int x;");
        Assert.True(repository.TryLinkDirectory("vendor/a/up", repository.PathOf("vendor")), "no link could be made");
        Assert.True(repository.TryLinkDirectory("vendor/a/top", repository.Root), "no link could be made");

        Assert.Equal(["vendor/a/one.c"], await AuditedPathsAsync(repository));
    }

    [Fact]
    public async Task Any_Other_Link_Is_Followed_To_Files_That_Are_Assets_Only_Behind_It()
    {
        using var repository = new TemporaryComponent();
        repository.Write("shared/tool/x.bin", "tool");
        repository.Write("top.bin", "top");
        Assert.True(repository.TryLinkDirectory("vendor/tool", repository.PathOf("shared/tool")), "no link could be made");
        Assert.True(repository.TryLinkDirectory("vendor/top", repository.Root), "no link could be made");

        Assert.Equal(
            ["vendor/tool/x.bin", "vendor/top/shared/tool/x.bin", "vendor/top/top.bin"],
            await AuditedPathsAsync(repository));
    }

    [Fact]
    public async Task A_Link_Cannot_Pass_For_One_That_Leads_Back_Up()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating a relative link needs a privilege there.");

        using var repository = new TemporaryComponent();
        repository.Write("hidden/vendor/x.bin", "payload");
        repository.Folder("hidden/a/b");
        repository.Folder("vendor");

        // Read as text, x/../../vendor is the vendor directory itself. Behind the link x, it is hidden/vendor.
        Directory.CreateSymbolicLink(repository.PathOf("vendor/x"), "../hidden/a/b");
        Directory.CreateSymbolicLink(repository.PathOf("vendor/y"), "x/../../vendor");

        Assert.Equal(["vendor/y/x.bin"], await AuditedPathsAsync(repository));
    }

    [Fact]
    public void Every_Asset_Is_In_One_Count_And_Only_A_Verified_One_Complies()
    {
        foreach (ReviewStatus status in Enum.GetValues<ReviewStatus>())
        {
            foreach (bool isFresh in (bool[])[true, false])
            {
                foreach (StorageFailure? failure in (StorageFailure?[])[null, new(StorageFailureKind.Unknown, "locked")])
                {
                    var asset = new SupplyChainAsset(
                        "pack.ps1", SupplyChainAssetType.BuildPipeline, "Build script", status, isFresh, ReadFailure: failure);
                    var report = new SupplyChainAuditReport { Assets = [asset] };

                    Assert.Equal(1, report.VerifiedCount + report.StaleCount + report.FlaggedCount +
                        report.UnreviewedCount + report.UnreadableCount);
                    Assert.Equal(status == ReviewStatus.Reviewed && isFresh && failure is null, report.IsCompliant);
                    Assert.Equal(!report.IsCompliant, asset.NeedsReview);
                }
            }
        }
    }

    [Theory]
    [InlineData(ReviewStatus.Unreviewed)]
    [InlineData(ReviewStatus.InReview)]
    [InlineData(ReviewStatus.Reviewed)]
    [InlineData(ReviewStatus.NeedsChange)]
    public async Task An_Unreadable_Asset_Is_Reported_And_Not_Compliant(ReviewStatus recorded)
    {
        using var repository = new TemporaryComponent();
        repository.Write("vendor/tool.bin", "tool");

        // Without a recorded hash, so that "no hash" on both sides must not pass for a match.
        await RecordAsync(repository, new FileReview
        {
            Path = "vendor/tool.bin",
            Status = recorded,
            Reviewer = "Alice",
            ReviewedAt = Stamp,
        });

        SupplyChainAuditReport report;
        using (new FileStream(repository.PathOf("vendor/tool.bin"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            report = await AuditAsync(repository, "vendor/tool.bin");

        SupplyChainAsset asset = Assert.Single(report.Assets);
        Assert.True(asset.IsUnreadable);
        Assert.True(asset.NeedsReview);
        Assert.False(asset.IsFresh);
        Assert.Equal(recorded, asset.Status);

        Assert.Equal(1, report.UnreadableCount);
        Assert.Equal(0, report.VerifiedCount + report.StaleCount + report.FlaggedCount + report.UnreviewedCount);
        Assert.Equal(0.0, report.CoveragePercent);
        Assert.False(report.IsCompliant);

        string markdown = report.ToMarkdown();
        Assert.Contains("| Unreadable | 1 | 100.0 % |", markdown);
        Assert.Contains($"| {recorded} | **UNREADABLE** |", markdown);

        using JsonDocument json = JsonDocument.Parse(report.ToJson());
        Assert.Equal(1, json.RootElement.GetProperty("unreadable").GetInt32());
        JsonElement entry = json.RootElement.GetProperty("assets")[0];
        Assert.Equal(asset.ReadFailure!.Kind.ToString(), entry.GetProperty("readFailure").GetString());
        Assert.False(entry.TryGetProperty("contentHash", out _));
    }

    [Theory]
    [InlineData("vendor/tool.bin", StorageFailureKind.NotFound)]
    [InlineData("vendor/aux.c", StorageFailureKind.OutsideGrant)] // A name Windows reserves.
    public async Task A_Candidate_The_Storage_Cannot_Serve_Is_Unreadable(string path, StorageFailureKind expected)
    {
        using var repository = new TemporaryComponent();

        SupplyChainAuditReport report = await AuditAsync(repository, path);

        Assert.Equal(expected, Assert.Single(report.Assets).ReadFailure!.Kind);
        Assert.False(report.IsCompliant);
    }

    [Theory]
    [InlineData("int x; // \u00FC\r\n", "utf-8", true)]
    [InlineData("int x; // \uFFFD\n", "utf-8", false)]
    [InlineData("int x; // \u00FC\n", "windows-1252", false)]
    public async Task A_Storage_That_Only_Reads_Text_Serves_Utf8_And_Nothing_Else(
        string text, string encoding, bool readable)
    {
        SupplyChainAuditReport report = await SupplyChainAuditor.AuditAsync(
            new TextOnlyStorage(text, encoding), ["vendor/external.c"]);

        SupplyChainAsset asset = Assert.Single(report.Assets);
        Assert.Equal(!readable, asset.IsUnreadable);
        Assert.Equal(
            readable ? ReviewContentHash.Compute(Encoding.UTF8.GetBytes(text), asset.Path) : null,
            asset.ContentHash);
    }

    [Fact]
    public async Task A_Directory_That_Cannot_Be_Listed_Does_Not_Pass_For_Empty()
    {
        SupplyChainAuditReport report = await SupplyChainAuditor.AuditAsync(
            new TextOnlyStorage(string.Empty, "utf-8"));

        SupplyChainAsset directory = Assert.Single(report.Assets);
        Assert.Equal("vendor", directory.Path);
        Assert.Equal(SupplyChainAssetType.ThirdPartyCode, directory.AssetType);
        Assert.Equal(StorageFailureKind.PermissionDenied, directory.ReadFailure!.Kind);
        Assert.False(report.IsCompliant);
    }

    // A catalog can name the metadata once for all its entries.
    [Fact]
    public async Task An_Audit_Finds_The_Metadata_Of_A_Whole_Catalog()
    {
        using var repository = new TemporaryComponent();
        repository.Write("hairs.config.json", """{"schema":1,"projects":["Probe.csproj"],"verificationPolicy":"verification.json"}""");
        repository.Write("verification.json", """{"schema":1,"referenceFile":"windows.json"}""");
        repository.Write("windows.json", """{"schema":1,"metadata":{"file":"references/Windows.Win32.winmd"},"entries":[{"win32":{"metadataType":"Windows.Win32.UI.Apis"}}]}""");
        repository.WriteBytes("references/Windows.Win32.winmd", [0x4D, 0x5A, 0xFF, 0x00]);
        SupplyChainAuditReport report = await SupplyChainAuditor.AuditRepositoryAsync(repository.Root);
        Assert.Contains(report.Assets, asset => asset.Path == "references/Windows.Win32.winmd");
    }

    private const string Policy = """{"schema":1,"references":[{"file":"references/limits.json"},{"file":"references/windows.json"}]}""";

    private const string WindowsCatalog = """
        {"schema":1,"entries":[
          {"file":"Native.cs","win32":{"metadata":{"file":"references/Windows.Win32.winmd"},"documentation":{"file":"references/CloseHandle.md"}}},
          {"file":"Native.cs","win32":{"metadata":{"file":"references/Windows.Win32.winmd"},"documentation":{"file":"references/Missing.md"}}}
        ]}
        """;

    [Theory]
    [InlineData("hairs.config.json", "")]
    [InlineData("components/native/hairs.config.json", "components/native/")]
    [InlineData("components/native/assurance.config.json", "components/native/")]
    public async Task An_Audit_Covers_Everything_A_Verification_Policy_Relies_On(string configuration, string component)
    {
        using var repository = new TemporaryComponent();
        repository.Write(configuration, """{"schema":1,/* comments are allowed */"projects":["Probe.csproj"],"verificationPolicy":"policies/verification.json",}""");
        repository.Write(component + "policies/verification.json", Policy);
        repository.Write(component + "references/limits.json", """{"schema":1,"entries":[{"file":"Limits.cs","declaration":"const int Limit = 1;"}]}""");
        repository.Write(component + "references/windows.json", WindowsCatalog);
        repository.WriteBytes(component + "references/Windows.Win32.winmd", [0x4D, 0x5A, 0xFF, 0x00]);
        repository.Write(component + "references/CloseHandle.md", "# CloseHandle");
        repository.Write(component + "references/unrelated.json", "{}");

        SupplyChainAuditReport report = await SupplyChainAuditor.AuditRepositoryAsync(repository.Root);

        Assert.Equal(
            new (string, string)[]
            {
                (configuration, "Repository security, assurance, or environment configuration"),
                (component + "policies/verification.json", "Deterministic verification policy"),
                (component + "references/CloseHandle.md", "Pinned source of a reference catalog"),
                (component + "references/Windows.Win32.winmd", "Pinned source of a reference catalog"),
                (component + "references/limits.json", "Reference catalog of a verification policy"),
                (component + "references/windows.json", "Reference catalog of a verification policy"),
            }.OrderBy(asset => asset.Item1, StringComparer.Ordinal),
            report.Assets.Select(asset => (asset.Path, asset.Description)).OrderBy(asset => asset.Path, StringComparer.Ordinal));
        Assert.All(report.Assets, asset => Assert.Equal((SupplyChainAssetType.Configuration, ReviewStatus.Unreviewed), (asset.AssetType, asset.Status)));

        // A review of a pinned file ends when the file changes.
        string pinned = component + "references/Windows.Win32.winmd";
        await RecordAsync(repository, new FileReview
        {
            Path = pinned, Status = ReviewStatus.Reviewed, Reviewer = "Alice", ReviewedAt = Stamp,
            ReviewedContentHash = ReviewContentHash.Compute(repository.ReadBytes(pinned), pinned),
        });
        Assert.True((await AuditAsync(repository, configuration)).Assets.Single(asset => asset.Path == pinned).IsFresh);
        repository.WriteBytes(pinned, [0x4D, 0x5A, 0xFF, 0x01]);
        Assert.False((await AuditAsync(repository, configuration)).Assets.Single(asset => asset.Path == pinned).IsFresh);
    }

    [Fact]
    public async Task The_Short_Policy_Form_Is_Followed_And_No_File_Is_Listed_Twice()
    {
        using var repository = new TemporaryComponent();
        repository.Write("hairs.config.json", """{"schema":1,"projects":["Probe.csproj"],"verificationPolicy":"vendor/verification.json"}""");
        repository.Write("vendor/verification.json", """{"schema":1,"referenceFile":"reference.json","referenceFingerprint":"sha256:0"}""");
        repository.Write("reference.json", """{"schema":1,"entries":[{"win32":{"metadata":{"file":"vendor/verification.json"}}}]}""");

        SupplyChainAuditReport report = await SupplyChainAuditor.AuditRepositoryAsync(repository.Root);
        Assert.Equal(["hairs.config.json", "reference.json", "vendor/verification.json"], report.Assets.Select(asset => asset.Path).Order(StringComparer.Ordinal));
        Assert.Equal(SupplyChainAssetType.ThirdPartyCode, report.Assets.Single(asset => asset.Path.StartsWith("vendor/", StringComparison.Ordinal)).AssetType);
    }

    [Theory]
    [InlineData("""{"verificationPolicy":"missing.json"}""", null)]
    [InlineData("""{"verificationPolicy":"../outside.json"}""", null)]
    [InlineData("""{"verificationPolicy":7}""", null)]
    [InlineData("not json", null)]
    [InlineData("[]", null)]
    [InlineData("""{"verificationPolicy":"policy.json"}""", "not json")]
    [InlineData("""{"verificationPolicy":"policy.json"}""", """{"referenceFile":"a\u0000b.json","references":[{"file":"\ud800.json"},{"file":"a\nb.json"}]}""")]
    [InlineData("""{"verificationPolicy":"policy.json"}""", """{"references":[7,{"file":8},{"file":"/etc/hostname"},{"file":"missing.json"}],"referenceFile":{}}""")]
    public async Task Inputs_That_Cannot_Be_Followed_Do_Not_Stop_An_Audit(string configuration, string? policy)
    {
        using var repository = new TemporaryComponent();
        repository.Write("hairs.config.json", configuration.Replace("{\"", "{\"projects\":[\"Probe.csproj\"],\""));
        if (policy is not null)
            repository.Write("policy.json", policy);
        SupplyChainAuditReport report = await SupplyChainAuditor.AuditRepositoryAsync(repository.Root);
        Assert.Equal(policy is null ? ["hairs.config.json"] : ["hairs.config.json", "policy.json"], report.Assets.Select(asset => asset.Path));
    }

    [Fact]
    public void Markdown_And_Json_Reports_Render_Properly()
    {
        var assets = new List<SupplyChainAsset>
        {
            new("pack.ps1", SupplyChainAssetType.BuildPipeline, "Build script", ReviewStatus.Reviewed, true, "Alice", Stamp, "hash1"),
            new("Directory.Packages.props", SupplyChainAssetType.PackageManifest, "CPM props", ReviewStatus.Reviewed, false, "Bob", Stamp, "hash2"),
            new("hairs.config.json", SupplyChainAssetType.Configuration, "Assurance config", ReviewStatus.Unreviewed, false),
        };

        var report = new SupplyChainAuditReport { Assets = assets };

        Assert.Equal(3, report.TotalAssets);
        Assert.Equal(1, report.VerifiedCount);
        Assert.Equal(1, report.StaleCount);
        Assert.Equal(1, report.UnreviewedCount);
        Assert.Equal(33.33, report.CoveragePercent);
        Assert.False(report.IsCompliant);

        string md = report.ToMarkdown();
        Assert.Contains("## Supply Chain Integrity Audit", md);
        Assert.Contains("`pack.ps1`", md);
        Assert.Contains("`Directory.Packages.props`", md);
        Assert.Contains("**STALE**", md);

        string json = report.ToJson();
        Assert.Contains("\"totalAssets\": 3", json);
        Assert.Contains("\"verified\": 1", json);
        Assert.Contains("\"stale\": 1", json);
        Assert.Contains("\"coveragePercent\": 33.33", json);
    }

    [Fact]
    public async Task A_Policy_In_Another_Encoding_Does_Not_Stop_An_Audit()
    {
        using var repository = new TemporaryComponent();
        repository.Write("hairs.config.json", """{"projects":["Probe.csproj"],"verificationPolicy":"policy.json"}""");
        repository.WriteBytes("policy.json", Encoding.Latin1.GetBytes("""{"referenceFile":"prüfung.json"}"""));
        SupplyChainAuditReport report = await SupplyChainAuditor.AuditRepositoryAsync(repository.Root);
        Assert.Equal(["hairs.config.json", "policy.json"], report.Assets.Select(asset => asset.Path));
    }

    // If only the check could read a configuration, nobody would notice a changed reference.
    [Theory]
    [InlineData("us-ascii", "policy.json")]
    [InlineData("iso-8859-1", "policy.json")]
    [InlineData("utf-8", "policy.json")]
    [InlineData("utf-16", "policy.json")]
    [InlineData("us-ascii", " policy.json")]
    [InlineData("us-ascii", "\\tpolicy.json ")]
    public async Task An_Audit_Reads_A_Configuration_As_The_Check_Does(string encoding, string policy)
    {
        using var repository = new TemporaryComponent();
        Encoding format = Encoding.GetEncoding(encoding);
        string json = $$"""{"projects":["Probe.csproj"],"verificationPolicy":"{{policy}}"} // geprüft""";
        repository.WriteBytes("hairs.config.json", [.. format.GetPreamble(), .. format.GetBytes(json)]);
        repository.Write("policy.json", "{}");

        Assert.Equal("policy.json", AssuranceComponentConfig.Parse(System.IO.File.ReadAllText(repository.PathOf("hairs.config.json"))).VerificationPolicy);
        SupplyChainAuditReport report = await SupplyChainAuditor.AuditRepositoryAsync(repository.Root);
        Assert.Equal(["hairs.config.json", "policy.json"], report.Assets.Select(asset => asset.Path));
    }

    private static async Task RecordAsync(TemporaryComponent repository, FileReview review) =>
        Assert.True((await new ReviewStore(new FileSystemHairsStorage(repository.Root)).WriteAsync(review)).Succeeded);

    /// <summary>What an audit of the whole repository lists, unless it does not come to an end.</summary>
    private static async Task<IEnumerable<string>> AuditedPathsAsync(TemporaryComponent repository)
    {
        SupplyChainAuditReport report = await Task
            .Run(async () => await SupplyChainAuditor.AuditRepositoryAsync(repository.Root))
            .WaitAsync(TimeSpan.FromSeconds(30));

        return report.Assets.Select(asset => asset.Path).Order(StringComparer.Ordinal);
    }

    private static async Task<SupplyChainAuditReport> AuditAsync(TemporaryComponent repository, string path) =>
        await SupplyChainAuditor.AuditAsync(new FileSystemHairsStorage(repository.Root), [path]);

    /// <summary>
    /// A storage written before <see cref="IHairsStorage.ReadBytesAsync"/> existed. It holds a
    /// vendor directory that it may not list, and a src directory that vanishes meanwhile.
    /// </summary>
    private sealed class TextOnlyStorage(string text, string encoding) : IHairsStorage
    {
        public StorageCapabilities Capabilities => StorageCapabilities.Read;

        public IReadOnlyList<string> GrantedRoots => [];

        public ValueTask<StorageResult<StorageTextContent>> ReadTextAsync(
            string relativePath, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(StorageResult<StorageTextContent>.Ok(
                new StorageTextContent(text, new TextEncodingInfo(encoding, HasByteOrderMark: false), null, null)));

        public ValueTask<StorageResult<IReadOnlyList<StorageEntry>>> ListAsync(
            string relativeDirectory, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(relativeDirectory switch
            {
                "" => StorageResult<IReadOnlyList<StorageEntry>>.Ok(
                    [new StorageEntry("src", true, 0, null, null), new StorageEntry("vendor", true, 0, null, null)]),
                "vendor" => StorageResult<IReadOnlyList<StorageEntry>>.Fail(StorageFailureKind.PermissionDenied, "denied"),
                _ => StorageResult<IReadOnlyList<StorageEntry>>.Fail(StorageFailureKind.NotFound, relativeDirectory),
            });

        public ValueTask<StorageResult<string>> WriteTextAsync(
            string relativePath, string text, TextEncodingInfo encoding, string? expectedRevision,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public ValueTask<StorageResult<StorageEntry>> StatAsync(
            string relativePath, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public ValueTask<StorageResult<bool>> DeleteAsync(
            string relativePath, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public ValueTask<StorageResult<StorageEntry>> RenameAsync(
            string fromRelativePath, string toRelativePath, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
