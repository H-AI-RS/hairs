// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0
//
// HAIRS Code Assurance
// --------------------
// Relevant units:   12
// Annotated:        0/12
// Exempt:           0
// Human-reviewed:   0/12
// IP risk:          not assessed
// Security risk:    not assessed
// Criteria:         0/0
// Resource impact:  not assessed
// Unverified:       12
//
// GENERATED - DO NOT EDIT MANUALLY

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Hairs.Storage;

namespace Hairs.SupplyChain;

/// <summary>
/// Audits repository assets critical to software supply chain integrity.
/// Tracks workflows, build scripts, package management manifests, and configurations.
/// </summary>
public static class SupplyChainAuditor
{
    private static readonly string[] BuildPipelineExtensions = [".ps1", ".sh", ".cmd", ".bat"];
    private static readonly string[] PackageManifestFiles =
    [
        "Directory.Packages.props",
        "Directory.Build.props",
        "Directory.Build.targets",
        "packages.lock.json",
        "package.json",
        "package-lock.json",
        "Cargo.toml",
        "Cargo.lock"
    ];

    private static readonly string[] ConfigurationFiles =
    [
        "hairs.config.json",
        "assurance.config.json",
        ".gitattributes",
        ".gitignore",
        "nuget.config",
        "global.json"
    ];

    /// <summary>
    /// Determines whether a given file path is a supply-chain critical asset.
    /// </summary>
    public static bool IsSupplyChainAsset(string relativePath) =>
        TryClassify(relativePath, out _, out _);

    /// <summary>
    /// Classifies a path into its supply chain asset type and descriptive label.
    /// </summary>
    public static bool TryClassify(
        string relativePath,
        out SupplyChainAssetType assetType,
        out string description)
    {
        ArgumentNullException.ThrowIfNull(relativePath);

        string normalized = relativePath.Replace('\\', '/').TrimStart('/');
        string fileName = Path.GetFileName(normalized);
        string extension = Path.GetExtension(normalized);

        // 1. CI/CD & Build Pipelines
        if (normalized.StartsWith(".github/workflows/", StringComparison.OrdinalIgnoreCase) &&
            (extension.Equals(".yml", StringComparison.OrdinalIgnoreCase) || extension.Equals(".yaml", StringComparison.OrdinalIgnoreCase)))
        {
            assetType = SupplyChainAssetType.BuildPipeline;
            description = "GitHub Actions CI/CD workflow definition";
            return true;
        }

        if (normalized.StartsWith(".github/", StringComparison.OrdinalIgnoreCase) &&
            (extension.Equals(".yml", StringComparison.OrdinalIgnoreCase) || extension.Equals(".yaml", StringComparison.OrdinalIgnoreCase)))
        {
            assetType = SupplyChainAssetType.BuildPipeline;
            description = "Repository automation configuration";
            return true;
        }

        if (BuildPipelineExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase) &&
            !normalized.Contains("/tests/", StringComparison.OrdinalIgnoreCase) &&
            !normalized.StartsWith("tests/", StringComparison.OrdinalIgnoreCase))
        {
            assetType = SupplyChainAssetType.BuildPipeline;
            description = "Build and packaging automation script";
            return true;
        }

        if (fileName.StartsWith("Dockerfile", StringComparison.OrdinalIgnoreCase) ||
            fileName.StartsWith("Containerfile", StringComparison.OrdinalIgnoreCase))
        {
            assetType = SupplyChainAssetType.BuildPipeline;
            description = "Container build recipe";
            return true;
        }

        // 2. Package Manifests & Dependencies
        if (PackageManifestFiles.Contains(fileName, StringComparer.OrdinalIgnoreCase))
        {
            assetType = SupplyChainAssetType.PackageManifest;
            description = "Central package management / dependency manifest";
            return true;
        }

        if (extension.Equals(".csproj", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".fsproj", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".slnx", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".sln", StringComparison.OrdinalIgnoreCase))
        {
            assetType = SupplyChainAssetType.PackageManifest;
            description = "Project and solution structure specification";
            return true;
        }

        // 3. Configurations & Health
        if (ConfigurationFiles.Contains(fileName, StringComparer.OrdinalIgnoreCase))
        {
            assetType = SupplyChainAssetType.Configuration;
            description = "Repository security, assurance, or environment configuration";
            return true;
        }

        // 4. Vendored / Third-Party Code Paths
        if (IsVendored(normalized))
        {
            assetType = SupplyChainAssetType.ThirdPartyCode;
            description = "Vendored external code dependency";
            return true;
        }

        assetType = default;
        description = string.Empty;
        return false;
    }

    private static bool IsVendored(string normalized) =>
        normalized.StartsWith("vendor/", StringComparison.OrdinalIgnoreCase) ||
        normalized.StartsWith("third_party/", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Audits all supply-chain assets in the storage against recorded file reviews.
    /// </summary>
    public static async ValueTask<SupplyChainAuditReport> AuditAsync(
        IHairsStorage storage,
        IReadOnlyList<string>? candidatePaths = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(storage);

        var store = new ReviewStore(storage);
        ReviewStore.ReviewRecordSet records = await store.ReadAllAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyDictionary<string, FileReview> reviewMap = records.Reviews;

        var audited = new List<SupplyChainAsset>();
        var paths = candidatePaths ?? await DiscoverAssetsAsync(storage, audited, cancellationToken).ConfigureAwait(false);

        // What a verification policy relies on has no telling name, so follow the configuration to it.
        var inputs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string configuration in paths.Where(VerificationInputs.IsConfiguration))
        {
            foreach ((string input, string description) in await VerificationInputs.FindAsync(storage, configuration, cancellationToken).ConfigureAwait(false))
                inputs.TryAdd(input, description);
        }

        foreach (string path in paths.Concat(inputs.Keys.Except(paths, StringComparer.Ordinal)))
        {
            cancellationToken.ThrowIfCancellationRequested();

            bool isInput = inputs.TryGetValue(path, out string? inputDescription);
            if (!TryClassify(path, out SupplyChainAssetType type, out string desc))
            {
                if (!isInput)
                    continue;

                (type, desc) = (SupplyChainAssetType.Configuration, inputDescription!);
            }

            StorageResult<byte[]> read = await storage.ReadBytesAsync(path, cancellationToken).ConfigureAwait(false);

            // There is nothing to review in an input that does not exist. The assurance check reports it.
            if (isInput && read.Failure?.Kind == StorageFailureKind.NotFound)
                continue;

            string? currentHash = null;
            StorageFailure? readFailure = null;
            if (read.Succeeded && read.Value is not null)
                currentHash = ReviewContentHash.Compute(read.Value, path);
            else
                readFailure = read.Failure ?? new StorageFailure(StorageFailureKind.Unknown, $"'{path}' could not be read.");

            if (reviewMap.TryGetValue(path, out FileReview? review))
            {
                bool isFresh = review.Status == ReviewStatus.Reviewed &&
                               currentHash is not null &&
                               string.Equals(review.ReviewedContentHash, currentHash, StringComparison.Ordinal);

                audited.Add(new SupplyChainAsset(
                    Path: path,
                    AssetType: type,
                    Description: desc,
                    Status: review.Status,
                    IsFresh: isFresh,
                    Reviewer: review.Reviewer,
                    ReviewedAt: review.ReviewedAt,
                    ContentHash: currentHash,
                    ReadFailure: readFailure));
            }
            else
            {
                audited.Add(new SupplyChainAsset(
                    Path: path,
                    AssetType: type,
                    Description: desc,
                    Status: ReviewStatus.Unreviewed,
                    IsFresh: false,
                    ContentHash: currentHash,
                    ReadFailure: readFailure));
            }
        }

        return new SupplyChainAuditReport { Assets = audited };
    }

    /// <summary>
    /// Audits a local filesystem repository for supply chain integrity.
    /// </summary>
    public static async ValueTask<SupplyChainAuditReport> AuditRepositoryAsync(
        string root,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(root);

        var storage = new FileSystemHairsStorage(root);
        IReadOnlyList<string> candidatePaths = EnumeratePhysicalCandidates(root);
        return await AuditAsync(storage, candidatePaths, cancellationToken).ConfigureAwait(false);
    }

    private static IReadOnlyList<string> EnumeratePhysicalCandidates(string root)
    {
        var found = new List<string>();
        string[] ignoredDirs = ["bin", "obj", ".vs", "artifacts", "node_modules", ".hairs-review"];

        string Relative(string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

        // Build output and tool state are not part of the repository. Vendored code ships its
        // binaries in directories with the same names, so there only .git is left out, which Git
        // never tracks.
        bool IsIgnored(string dir)
        {
            string dirName = Path.GetFileName(dir);
            return dirName.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
                   (ignoredDirs.Contains(dirName, StringComparer.OrdinalIgnoreCase) && !IsVendored(Relative(dir)));
        }

        // Links are followed, because the same files can be vendored where a link puts them and not
        // where they are. Only a link back to a directory above it is not: it would repeat the files
        // that are listed there already, without end.
        var above = new HashSet<string>(StringComparer.Ordinal);

        void Walk(string currentDir, string realDir)
        {
            foreach (string dir in Directory.EnumerateDirectories(currentDir))
            {
                if (IsIgnored(dir))
                    continue;

                string real = new DirectoryInfo(dir).LinkTarget is { } target
                    ? ResolveLink(realDir, target)
                    : Path.Combine(realDir, Path.GetFileName(dir));

                if (above.Add(real))
                {
                    Walk(dir, real);
                    above.Remove(real);
                }
            }

            foreach (string file in Directory.EnumerateFiles(currentDir))
            {
                string rel = Relative(file);
                if (IsSupplyChainAsset(rel))
                    found.Add(rel);
            }
        }

        Walk(root, ResolveLink(root, Path.GetFullPath(root)));
        return found;
    }

    /// <summary>
    /// Where a link leads, with every link on the way resolved. It goes from segment to segment
    /// like the operating system, because behind a link ".." is the parent of the link's target.
    /// <see cref="Path.GetFullPath(string)"/> would take the parent of the link itself.
    /// </summary>
    private static string ResolveLink(string directory, string target)
    {
        string root = Path.GetPathRoot(target) ?? string.Empty;
        string real = root.Length > 0 ? root : directory;

        foreach (string segment in target[root.Length..].Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == "..")
            {
                real = Path.GetDirectoryName(real) ?? real;
            }
            else if (segment != ".")
            {
                string next = Path.Combine(real, segment);
                real = new DirectoryInfo(next).LinkTarget is { } link ? ResolveLink(real, link) : next;
            }
        }

        return real;
    }

    private static async ValueTask<IReadOnlyList<string>> DiscoverAssetsAsync(
        IHairsStorage storage,
        List<SupplyChainAsset> unlisted,
        CancellationToken cancellationToken)
    {
        var found = new List<string>();

        async ValueTask WalkAsync(string dir)
        {
            StorageResult<IReadOnlyList<StorageEntry>> list = await storage.ListAsync(dir, cancellationToken).ConfigureAwait(false);
            if (!list.Succeeded || list.Value is null)
            {
                if (list.Failure?.Kind == StorageFailureKind.NotFound)
                    return;

                // Any assets in there would go unaudited, so report the directory in their place.
                TryClassify(dir + "/", out SupplyChainAssetType type, out _);
                unlisted.Add(new SupplyChainAsset(
                    Path: dir,
                    AssetType: type,
                    Description: "Directory that could not be listed",
                    Status: ReviewStatus.Unreviewed,
                    IsFresh: false,
                    ReadFailure: list.Failure ?? new StorageFailure(StorageFailureKind.Unknown, $"'{dir}' could not be listed.")));
                return;
            }

            foreach (StorageEntry entry in list.Value)
            {
                if (entry.IsDirectory)
                {
                    if (entry.RelativePath.Equals(".hairs-review", StringComparison.OrdinalIgnoreCase) ||
                        entry.RelativePath.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
                        entry.RelativePath.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                        entry.RelativePath.Equals("obj", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    await WalkAsync(entry.RelativePath).ConfigureAwait(false);
                }
                else if (IsSupplyChainAsset(entry.RelativePath))
                {
                    found.Add(entry.RelativePath);
                }
            }
        }

        await WalkAsync(string.Empty).ConfigureAwait(false);
        return found;
    }
}
