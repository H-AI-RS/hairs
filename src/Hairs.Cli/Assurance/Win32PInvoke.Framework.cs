// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace Hairs.Cli.Assurance;

internal sealed partial class Win32PInvoke
{
    private const string CoreReferencePack = "Microsoft.NETCore.App.Ref";
    private const string StandardReferencePack = "NETStandard.Library.Ref";
    private const string Standard20Package = "NETStandard.Library";
    private const string Standard20PackageVersion = "2.0.3";
    private static readonly Version HighestStandardVersion = new(2, 1);
    private static readonly Version[] LegacyCoreVersions =
        [new(1, 0), new(1, 1), new(2, 0), new(2, 1), new(2, 2), new(3, 0), new(3, 1)];
    private readonly Dictionary<string, FrameworkReferences> frameworkReferences = new(StringComparer.OrdinalIgnoreCase);

    internal sealed record FrameworkPackEvidence(string Name, string Version, int AssemblyCount, string Fingerprint);
    private sealed record FrameworkReferences(IReadOnlyList<MetadataReference>? Assemblies, FrameworkPackEvidence? Pack, string? Problem);

    // The core library and the one for interop, of the .NET version that HAIRS runs on.
    private static readonly Lazy<FrameworkReferences> HostReferences = new(() => new([.. new[] { typeof(object), typeof(GeneratedComInterfaceAttribute) }
        .Select(type => MetadataReference.CreateFromFile(type.Assembly.Location))], null, null));

    private FrameworkReferences ReferencesFor(string? framework)
    {
        // What net10.0-windows has in addition comes from packages.
        string key = WithoutPlatform(framework ?? string.Empty);
        if (!frameworkReferences.TryGetValue(key, out FrameworkReferences? references))
        {
            references = framework is null ? HostReferences.Value : LoadFrameworkReferences(key);
            frameworkReferences.Add(key, references);
        }

        return references;
    }

    private static FrameworkReferences LoadFrameworkReferences(string framework)
    {
        bool standard = TryReadStandardFramework(framework, out Version? version);
        bool legacyCore = !standard && TryReadLegacyCoreFramework(framework, out version);
        if (!standard && !legacyCore && !TryReadCoreFramework(framework, out version))
            return Missing($"Target framework '{framework}' is outside the supported .NET reference targets.");

        if (legacyCore && version!.Major < 3)
            return Missing($"Reference assemblies for '{framework}' are outside the supported .NET Core 3.0 and 3.1 reference packs.");
        string packName = standard ? StandardReferencePack : CoreReferencePack;
        if (standard && version!.Major == 1)
            return Missing($"Reference assemblies for '{framework}' are outside the supported .NET Standard 2.0 and 2.1 sets.");
        bool standard20 = standard && version!.Minor == 0;
        if (standard20)
            packName = Standard20Package;
        string tfm = (standard ? "netstandard" : legacyCore ? "netcoreapp" : "net") + version!.ToString(2);

        try
        {
            if (standard20)
                return ReadStandard20Package();

            foreach (string root in ReferencePackRoots(packName))
            {
                if (!Directory.Exists(root))
                    continue;

                var match = Directory.EnumerateDirectories(root)
                    .Select(directory => (Directory: directory, Version: Version.TryParse(Path.GetFileName(directory), out var number) ? number : null))
                    .Where(pack => pack.Version?.Major == version.Major && pack.Version.Minor == version.Minor &&
                        Directory.Exists(Path.Combine(pack.Directory, "ref", tfm)))
                    .OrderByDescending(pack => pack.Version)
                    .FirstOrDefault();
                if (match.Directory is not null)
                    return ReadFrameworkPack(match.Directory, tfm, version, packName, standard);
            }

            return Missing($"No installed stable {packName} reference pack was found for '{framework}'. Restoring the project installs it.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or
            XmlException or BadImageFormatException or NotSupportedException)
        {
            return Missing($"Could not read the {packName} reference pack for '{framework}': {exception.Message}");
        }
    }

    private static FrameworkReferences Missing(string problem) => new(null, null, problem);

    private static FrameworkReferences ReadStandard20Package()
    {
        const string prefix = "build/netstandard2.0/ref/";
        string? packages = NuGetPackagesRoot();
        if (packages is not null)
        {
            string package = Path.Combine(packages, Standard20Package.ToLowerInvariant(), Standard20PackageVersion);
            string references = Path.Combine(package, prefix);
            if (Directory.Exists(references))
            {
                string[] paths = [.. Directory.EnumerateFiles(references, "*.dll")
                    .Select(path => prefix + Path.GetFileName(path)).Order(StringComparer.Ordinal)];
                return ReadAssemblies(package, prefix, paths, Standard20Package, "netstandard.dll");
            }
        }

        return Missing($"No local {Standard20Package} {Standard20PackageVersion} reference assemblies were found for 'netstandard2.0'.");
    }

    private static bool TryReadCoreFramework(string framework, [NotNullWhen(true)] out Version? version)
    {
        version = null;
        return framework.StartsWith("net", StringComparison.OrdinalIgnoreCase) &&
            Version.TryParse(framework[3..], out version) && version.Major is >= 5 and <= 99 &&
            framework[3..] == version.ToString(2);
    }

    private static bool TryReadLegacyCoreFramework(string framework, [NotNullWhen(true)] out Version? version)
    {
        const string prefix = "netcoreapp";
        version = null;
        return framework.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            Version.TryParse(framework[prefix.Length..], out version) &&
            framework[prefix.Length..] == version.ToString(2) &&
            LegacyCoreVersions.Contains(version);
    }

    private static bool TryReadStandardFramework(string framework, [NotNullWhen(true)] out Version? version)
    {
        const string prefix = "netstandard";
        version = null;
        return framework.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            Version.TryParse(framework[prefix.Length..], out version) &&
            framework[prefix.Length..] == version.ToString(2) &&
            (version.Major == 1 && version.Minor <= 6 || version.Major == 2 && version.Minor <= 1);
    }

    private static IEnumerable<string> ReferencePackRoots(string packName)
    {
        string? hostRoot = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(
            Path.TrimEndingDirectorySeparator(RuntimeEnvironment.GetRuntimeDirectory()))));
        string? architectureRoot = Environment.GetEnvironmentVariable(
            "DOTNET_ROOT_" + RuntimeInformation.ProcessArchitecture.ToString().ToUpperInvariant());
        string? configuredRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        string? packages = NuGetPackagesRoot();

        var roots = new List<string>();
        foreach (string? root in new[] { hostRoot, architectureRoot, configuredRoot })
        {
            if (Path.IsPathFullyQualified(root ?? ""))
                roots.Add(Path.Combine(root!, "packs", packName));
        }

        if (Path.IsPathFullyQualified(packages ?? ""))
            roots.Add(Path.Combine(packages!, packName.ToLowerInvariant()));

        return roots.Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }

    private static string? NuGetPackagesRoot()
    {
        string? packages = Environment.GetEnvironmentVariable("NUGET_PACKAGES");
        if (string.IsNullOrWhiteSpace(packages))
        {
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (profile.Length != 0)
                packages = Path.Combine(profile, ".nuget", "packages");
        }

        return Path.IsPathFullyQualified(packages ?? "") ? packages : null;
    }

    private static FrameworkReferences ReadFrameworkPack(string directory, string tfm, Version version, string packName, bool standard)
    {
        XElement? fileList = XDocument.Load(Path.Combine(directory, "data", "FrameworkList.xml")).Root;
        if (fileList?.Attribute("TargetFrameworkIdentifier")?.Value != (standard ? ".NETStandard" : ".NETCoreApp") ||
            fileList.Attribute("TargetFrameworkVersion")?.Value != version.ToString(2))
            throw new BadImageFormatException("The reference pack manifest does not describe the selected framework.");

        string prefix = $"ref/{tfm}/";
        string[] paths = [.. fileList.Elements("File").Where(file => file.Attribute("Type")?.Value == "Managed")
            .Select(file => file.Attribute("Path")?.Value ?? "").Order(StringComparer.Ordinal)];
        return ReadAssemblies(directory, prefix, paths, packName, standard ? "netstandard.dll" : "System.Runtime.dll");
    }

    private static FrameworkReferences ReadAssemblies(string directory, string prefix, string[] paths,
        string packName, string requiredAssembly)
    {
        if (!paths.Contains(prefix + requiredAssembly, StringComparer.Ordinal) ||
            paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != paths.Length ||
            paths.Any(path => !path.StartsWith(prefix, StringComparison.Ordinal) ||
                path[prefix.Length..].IndexOfAny(['/', '\\', ':']) >= 0 || !path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
            throw new BadImageFormatException("The reference pack manifest contains unexpected assembly paths.");

        var references = new List<MetadataReference>(paths.Length);
        var fingerprints = new StringBuilder();
        foreach (string path in paths)
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(directory, path));
            references.Add(MetadataReference.CreateFromImage(ImmutableArray.CreateRange(bytes), filePath: path));
            fingerprints.Append(path).Append('\t').Append(DeterministicVerification.Fingerprint(bytes)).Append('\n');
        }

        return new(references, new FrameworkPackEvidence(packName, Path.GetFileName(directory), paths.Length,
            DeterministicVerification.Fingerprint(Encoding.UTF8.GetBytes(fingerprints.ToString()))), null);
    }
}
