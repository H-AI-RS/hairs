// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text.Json;
using Hairs.Cli.Assurance;

namespace Hairs.Tests;

public sealed class Win32ProjectEvaluationTests
{
    private static readonly Win32PInvoke.BuildSelection Selection = new("Release", "x64", "net10.0");
    private const string SelectedProperties = "-getProperty:Configuration,Platform,TargetFramework,DefineConstants";
    private const string ResolveReferences = "-target:PrepareProjectReferences";
    private const string PreparedReferences = "-getItem:_MSBuildProjectReferenceExistent";

    [Fact]
    public async Task Compile_items_references_and_effective_properties_match_the_installed_sdk()
    {
        using var component = new TemporaryComponent();
        component.Write("Directory.Build.props", """
            <Project>
              <PropertyGroup>
                <BaseOutputPath>output/</BaseOutputPath>
                <DefaultItemExcludes>$(DefaultItemExcludes);Discarded/**/*.cs</DefaultItemExcludes>
                <DefineConstants>$(DefineConstants);SHARED</DefineConstants>
              </PropertyGroup>
            </Project>
            """);
        component.Write("Probe.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <DefineConstants>$(DefineConstants);ROOT</DefineConstants>
              </PropertyGroup>
              <Import Project="build/Selection.props" />
            </Project>
            """);
        component.Write("build/Selection.props", """
            <Project>
              <ItemGroup Condition="'$(Configuration)|$(Platform)|$(TargetFramework)' == 'Release|x64|net10.0'">
                <Compile Remove="Removed.cs;Refs/**/*.cs" />
                <Compile Include=".private/Explicit.cs" Link="Linked.cs" />
                <Compile Update="Default.cs" DependentUpon="Parent.cs"><SubType>Code</SubType></Compile>
                <ProjectReference Include="Refs/Layout/Layout.csproj" SetConfiguration="Configuration=Debug"
                                  SetPlatform="Platform=x86" SetTargetFramework="TargetFramework=net10.0"
                                  AdditionalProperties="LayoutFlavor=NATIVE" />
                <ProjectReference Include="Refs/BuildOnly/BuildOnly.csproj" ReferenceOutputAssembly="false" />
              </ItemGroup>
            </Project>
            """);
        component.Write("Refs/Layout/Layout.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <DefineConstants>$(DefineConstants);CHILD;$(LayoutFlavor)</DefineConstants>
              </PropertyGroup>
            </Project>
            """);
        WriteSdkProject(component, "Refs/BuildOnly/BuildOnly.csproj", "<TargetFramework>net10.0</TargetFramework>");
        string[] captured = ["Default.cs", "Removed.cs", "Discarded/Excluded.cs", ".private/Hidden.cs",
            ".private/Explicit.cs", "output/Ignored.cs", "obj/Ignored.cs", "bin/WithCustomOutput.cs", "Refs/Layout/Types.cs"];
        foreach (string file in captured)
            component.Write(file, "");
        var graph = new Win32PInvoke.LayoutProjectGraph(component.Root, new Dictionary<string, Win32PInvoke.LayoutProject>
        {
            ["Probe.csproj"] = new("Probe.csproj", captured.Select(file => (file, (string?)"", true))),
            ["Refs/Layout/Layout.csproj"] = new("Refs/Layout/Layout.csproj", [("Refs/Layout/Types.cs", "", true)])
        });
        var root = graph.Resolve("Probe.csproj", Selection)!;
        Assert.True(root.References.Supported, root.References.Problem);

        using var sdk = await Query(component, "Probe.csproj", GlobalProperties(Selection),
            "-target:AddImplicitDefineConstants", SelectedProperties, "-getItem:Compile,ProjectReference");
        string[] sdkSources = Items(sdk, "Compile").Select(item => RelativeFile(component, item)).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal([".private/Explicit.cs", "Default.cs", "bin/WithCustomOutput.cs"], sdkSources);
        Assert.Equal(sdkSources, root.Inputs.Sources.Select(file => file.File));
        AssertProperties(sdk, root);

        var sdkReferences = Items(sdk, "ProjectReference");
        Assert.Equal(2, sdkReferences.Count());
        JsonElement sdkReference = Assert.Single(sdkReferences, item =>
            !item.TryGetProperty("ReferenceOutputAssembly", out var enabled) || enabled.GetString() != "false");
        var child = Assert.Single(root.References.Projects);
        Assert.Equal(RelativeFile(component, sdkReference), child.Path);
        string[] overrides = ["SetConfiguration", "SetPlatform", "SetTargetFramework", "AdditionalProperties"];
        string[] childProperties = overrides.Select(name => "-property:" + sdkReference.GetProperty(name).GetString()).ToArray();
        using var childSdk = await Query(component, child.Path, childProperties, "-target:AddImplicitDefineConstants",
            SelectedProperties, "-getItem:Compile");
        Assert.True(child.References.Supported, child.References.Problem);
        AssertProperties(childSdk, child);
        Assert.Contains("NATIVE", child.Inputs.PreprocessorSymbols!);
        Assert.Equal(Items(childSdk, "Compile").Select(item => RelativeFile(component, item)), child.Inputs.Sources.Select(file => file.File));
    }

    // If nothing is selected, the framework of the project counts. One of the builds that HAIRS holds possible has to be the
    // real one, apart from symbols that it does not know.
    [Theory]
    [InlineData("net10.0-windows10.0.19041.0", "WINDOWS", "WINDOWS10_0_18362_0_OR_GREATER")]
    [InlineData("net48", "NET472_OR_GREATER", null)]
    public async Task Symbols_without_a_selected_build_match_the_installed_sdk(string framework, string known, string? unknown)
    {
        using var component = new TemporaryComponent();
        WriteSdkProject(component, "Probe.csproj", $"<TargetFramework>{framework}</TargetFramework><EnableWindowsTargeting>true</EnableWindowsTargeting>");
        // This comes too late for the SDK.
        component.Write("Directory.Build.targets", "<Project><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>");
        var graph = new Win32PInvoke.LayoutProjectGraph(component.Root, new Dictionary<string, Win32PInvoke.LayoutProject>
        {
            ["Probe.csproj"] = new("Probe.csproj", [])
        });
        var references = graph.Resolve("Probe.csproj", default)!.References;
        Assert.True(references.Supported, references.Problem);

        using var sdk = await Query(component, "Probe.csproj", [], "-target:AddImplicitDefineConstants", SelectedProperties);
        string[] symbols = sdk.RootElement.GetProperty("Properties").GetProperty("DefineConstants").GetString()!.Split(';', StringSplitOptions.RemoveEmptyEntries);
        Win32PInvoke.OtherBuild build = Assert.Single(references.OtherBuilds, build => build.Symbols.Contains("DEBUG"));
        Assert.Contains(known, build.Symbols);
        Assert.Subset(symbols.ToHashSet(), build.Symbols.ToHashSet());
        string[] others = [.. symbols.Except(build.Symbols)];
        Assert.Equal(unknown is not null, others.Contains(unknown));
        Assert.All(others, symbol => Assert.True(references.UnknownSymbols!.Include(symbol), symbol));
    }

    // The usings of the SDK come first, so a project can remove one of them.
    [Theory]
    [InlineData("<ImplicitUsings>enable</ImplicitUsings>")]
    [InlineData("<ImplicitUsings>true</ImplicitUsings><Shared>System.Text;System.Reflection</Shared>")]
    [InlineData("")]
    public async Task Usings_match_the_installed_sdk(string property)
    {
        using var component = new TemporaryComponent();
        component.Write("Directory.Build.props", """<Project><ItemGroup><Using Include="System.Xml" /></ItemGroup></Project>""");
        WriteSdkProject(component, "Probe.csproj", "<TargetFramework>net10.0</TargetFramework>" + property, """
            <ItemGroup>
              <Using Remove="System.Net.Http" />
              <Using Include="$(Shared)" Condition="'$(Shared)' != ''" />
              <Using Include="System.Math" Static="true" />
              <Using Include="System.Console" Alias="Output" />
              <Using Include="System.Text.Json"><Alias>Json</Alias></Using>
              <Using Include="Unused" Condition="'$(Configuration)' == 'Debug'" />
            </ItemGroup>
            <ItemGroup Condition="'$(Configuration)' == 'Debug'"><Using Include="Unused.Too" /></ItemGroup>
            """);
        var graph = new Win32PInvoke.LayoutProjectGraph(component.Root, new Dictionary<string, Win32PInvoke.LayoutProject> { ["Probe.csproj"] = new("Probe.csproj", []) });
        var references = graph.Resolve("Probe.csproj", Selection)!.References;
        Assert.True(references.Supported, references.Problem);

        using var sdk = await Query(component, "Probe.csproj", GlobalProperties(Selection), "-getItem:Using");
        Assert.Equal(Items(sdk, "Using").Select(item => new Win32PInvoke.GlobalUsing(item.GetProperty("Identity").GetString()!,
                item.TryGetProperty("Static", out var isStatic) && isStatic.GetString() == "true", item.TryGetProperty("Alias", out var alias) ? alias.GetString() : null)).OrderBy(item => item.Name, StringComparer.Ordinal),
            references.Usings.OrderBy(item => item.Name, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("net10.0", "net8.0;net10.0", "net10.0")]
    [InlineData("net10.0", "net9.0;net8.0", "net9.0")]
    [InlineData("net9.0", "net10.0;net8.0", "net8.0")]
    [InlineData("net10.0", "netstandard2.0;net8.0", "net8.0")]
    [InlineData("net10.0", "netstandard2.0", "netstandard2.0")]
    [InlineData("net10.0", "netstandard2.1;netstandard2.0", "netstandard2.1")]
    [InlineData("net9.0", "net10.0;netstandard2.1", "netstandard2.1")]
    [InlineData("netstandard2.1", "net10.0;netstandard2.0", "netstandard2.0")]
    [InlineData("net10.0", "net8.0", "net8.0")]
    [InlineData("net10.0", "netcoreapp3.1;net8.0;netstandard2.1", "net8.0")]
    [InlineData("net10.0", "netcoreapp3.0;netstandard2.1;netcoreapp3.1", "netcoreapp3.1")]
    [InlineData("net10.0", "netcoreapp3.1", "netcoreapp3.1")]
    [InlineData("netcoreapp3.1", "net5.0;netstandard2.1;netcoreapp3.0", "netcoreapp3.0")]
    [InlineData("netcoreapp2.2", "netcoreapp2.0;netcoreapp3.1;netstandard2.0", "netcoreapp2.0")]
    [InlineData("netcoreapp2.2", "netstandard2.1;netstandard2.0", "netstandard2.0")]
    [InlineData("netcoreapp1.1", "netstandard2.0;netstandard1.6", "netstandard1.6")]
    [InlineData("net10.0-windows", "net8.0;net10.0", "net10.0")]
    [InlineData("net9.0-windows10.0.19041.0", "net10.0;netstandard2.0", "netstandard2.0")]
    public async Task Framework_negotiation_matches_the_sdk_for_supported_targets(
        string requested, string declared, string nearest)
    {
        using var component = new TemporaryComponent();
        var selection = Selection with { TargetFramework = requested };
        WriteSdkProject(component, "Probe.csproj", $"<TargetFramework>{requested}</TargetFramework><EnableWindowsTargeting>true</EnableWindowsTargeting>",
            """<ItemGroup><ProjectReference Include="Layouts/Layouts.csproj" /></ItemGroup>""");
        string frameworks = declared.Contains(';') ? $"<TargetFrameworks>{declared}</TargetFrameworks>" :
            $"""<TargetFramework Condition="'$(TargetFramework)' == ''">{declared}</TargetFramework>""";
        WriteSdkProject(component, "Layouts/Layouts.csproj", frameworks + """
            <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
            <DefineConstants>$(DefineConstants);LAYOUT_$(TargetFramework.Replace('.', '_'))</DefineConstants>
            """, """
            <ItemGroup>
              <Compile Include="Layout.$(TargetFramework).cs" />
              <ProjectReference Include="../Shared/Shared.csproj" />
            </ItemGroup>
            """);
        WriteSdkProject(component, "Shared/Shared.csproj",
            "<TargetFrameworks>netstandard1.6;netstandard2.0;netstandard2.1;netcoreapp3.0;net8.0;net10.0</TargetFrameworks>");
        string[] captured = [$"Layouts/Layout.{nearest}.cs"];
        foreach (string file in captured)
            component.Write(file, "");

        using var sdk = await PrepareReferences(component, "Probe.csproj", selection);
        JsonElement selected = Assert.Single(Items(sdk, "_MSBuildProjectReferenceExistent"));
        Assert.Equal(nearest, selected.GetProperty("NearestTargetFramework").GetString());

        var graph = new Win32PInvoke.LayoutProjectGraph(component.Root, new Dictionary<string, Win32PInvoke.LayoutProject>
        {
            ["Probe.csproj"] = new("Probe.csproj", []),
            ["Layouts/Layouts.csproj"] = new("Layouts/Layouts.csproj", captured.Select(file => (file, (string?)"", true))),
            ["Shared/Shared.csproj"] = new("Shared/Shared.csproj", [])
        });
        var root = graph.Resolve("Probe.csproj", selection)!;
        var child = Assert.Single(root.References.Projects);
        Assert.Equal(RelativeFile(component, selected), child.Path);
        Assert.True(child.References.Supported, child.References.Problem);

        var childSelection = selection with { TargetFramework = nearest };
        using var childSdk = await Query(component, child.Path, GlobalProperties(childSelection),
            "-target:AddImplicitDefineConstants", SelectedProperties, "-getItem:Compile");
        AssertProperties(childSdk, child);
        Assert.Equal(nearest, child.Inputs.TargetFramework);
        Assert.Equal($"Layouts/Layout.{nearest}.cs", Assert.Single(child.Inputs.Sources).File);
        Assert.Equal(RelativeFile(component, Assert.Single(Items(childSdk, "Compile"))), Assert.Single(child.Inputs.Sources).File);

        using var transitiveSdk = await PrepareReferences(component, child.Path, childSelection);
        var shared = Assert.Single(child.References.Projects);
        Assert.True(shared.References.Supported, shared.References.Problem);
        JsonElement transitive = Assert.Single(Items(transitiveSdk, "_MSBuildProjectReferenceExistent"));
        Assert.Equal(RelativeFile(component, transitive), shared.Path);
        Assert.Equal(transitive.GetProperty("NearestTargetFramework").GetString(), shared.Inputs.TargetFramework);
    }

    [Theory]
    [InlineData("netcoreapp2.2", "netcoreapp3.1", null, "no compatible target framework was found")]
    [InlineData("netstandard2.0", "netstandard2.1", null, "no compatible target framework was found")]
    [InlineData("net9.0", "net10.0", null, "no compatible target framework was found")]
    public async Task Unavailable_framework_selection_is_incomplete(
        string requested, string declared, string? sdkNearest, string diagnostic)
    {
        using var component = new TemporaryComponent();
        var selection = Selection with { TargetFramework = requested };
        WriteSdkProject(component, "Probe.csproj", $"<TargetFramework>{requested}</TargetFramework>",
            """<ItemGroup><ProjectReference Include="Layouts/Layouts.csproj" /></ItemGroup>""");
        WriteSdkProject(component, "Layouts/Layouts.csproj", $"<TargetFramework>{declared}</TargetFramework>");

        using var sdk = await PrepareReferences(component, "Probe.csproj", selection, sdkNearest is null ? 1 : 0);
        JsonElement selected = Assert.Single(Items(sdk, "_MSBuildProjectReferenceExistent"));
        Assert.Equal(sdkNearest, selected.TryGetProperty("NearestTargetFramework", out var nearest) ? nearest.GetString() : null);

        var root = Graph(component).Resolve("Probe.csproj", selection)!;
        var child = Assert.Single(root.References.Projects);
        Assert.False(child.References.Supported);
        Assert.Null(child.CompilationTrees());
        Assert.Contains(diagnostic, child.References.Problem);
        Assert.Contains(declared, child.References.Problem);
    }

    [Fact]
    public async Task Conflicting_child_builds_remain_incomplete_for_HAIRS()
    {
        using var component = new TemporaryComponent();
        WriteSdkProject(component, "Probe.csproj", "<TargetFramework>net10.0</TargetFramework>", """
            <ItemGroup>
              <ProjectReference Include="Layouts/Layouts.csproj" SetTargetFramework="TargetFramework=net10.0" />
              <ProjectReference Include="Layouts/Layouts.csproj" SetTargetFramework="TargetFramework=net8.0" />
            </ItemGroup>
            """);
        WriteSdkProject(component, "Layouts/Layouts.csproj", "<TargetFrameworks>net8.0;net10.0</TargetFrameworks>");

        using var sdk = await Query(component, "Probe.csproj", GlobalProperties(Selection), ResolveReferences,
            PreparedReferences, "-property:SkipResolvePackageAssets=true");
        JsonElement[] references = Items(sdk, "_MSBuildProjectReferenceExistent").ToArray();
        Assert.Equal(2, references.Length);
        Assert.All(references, item => Assert.Equal("Layouts/Layouts.csproj", RelativeFile(component, item)));
        Assert.Equal(["TargetFramework=net10.0", "TargetFramework=net8.0"],
            references.Select(item => item.GetProperty("SetTargetFramework").GetString()).Order(StringComparer.Ordinal));

        var root = Graph(component).Resolve("Probe.csproj", Selection)!;
        Assert.False(root.References.Supported);
        Assert.Contains("conflicting builds of 'Layouts/Layouts.csproj'", root.References.Problem);
    }

    private static Win32PInvoke.LayoutProjectGraph Graph(TemporaryComponent component) =>
        new(component.Root, new Dictionary<string, Win32PInvoke.LayoutProject>
        {
            ["Probe.csproj"] = new("Probe.csproj", []),
            ["Layouts/Layouts.csproj"] = new("Layouts/Layouts.csproj", [])
        });

    private static void WriteSdkProject(TemporaryComponent component, string path, string properties, string items = "") =>
        component.Write(path, $"""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>{properties}</PropertyGroup>{items}</Project>""");

    private static Task<JsonDocument> PrepareReferences(TemporaryComponent component, string project,
        Win32PInvoke.BuildSelection build, int expectedExit = 0) =>
        Query(component, project, expectedExit, GlobalProperties(build), ResolveReferences,
            PreparedReferences, "-property:SkipResolvePackageAssets=true");

    private static string[] GlobalProperties(Win32PInvoke.BuildSelection selection) =>
        [$"-property:Configuration={selection.Configuration}", $"-property:Platform={selection.Platform}",
            $"-property:TargetFramework={selection.TargetFramework}"];

    private static void AssertProperties(JsonDocument sdk, Win32PInvoke.LayoutProject project)
    {
        var properties = sdk.RootElement.GetProperty("Properties");
        Assert.Equal(properties.GetProperty("Configuration").GetString(), project.Inputs.Configuration);
        Assert.Equal(properties.GetProperty("Platform").GetString(), project.Inputs.Platform);
        Assert.Equal(properties.GetProperty("TargetFramework").GetString(), project.Inputs.TargetFramework);
        Assert.Equal(properties.GetProperty("DefineConstants").GetString()!.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal), project.Inputs.PreprocessorSymbols);
    }

    private static JsonElement.ArrayEnumerator Items(JsonDocument document, string name) =>
        document.RootElement.GetProperty("Items").GetProperty(name).EnumerateArray();

    private static string RelativeFile(TemporaryComponent component, JsonElement item) =>
        Path.GetRelativePath(component.Root, item.GetProperty("FullPath").GetString()!).Replace('\\', '/');

    private static Task<JsonDocument> Query(TemporaryComponent component, string project, string[] properties,
        params string[] query) => Query(component, project, 0, properties, query);

    private static async Task<JsonDocument> Query(TemporaryComponent component, string project, int expectedExit,
        string[] properties, params string[] query)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = component.Root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        foreach (string arg in new[] { "msbuild", component.PathOf(project), "-nologo", "-noAutoResponse", "-m:1", "-nr:false" }
            .Concat(properties).Concat(query))
            start.ArgumentList.Add(arg);

        using var process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            throw;
        }

        string stdout = await output;
        string stderr = await errors;
        Assert.True(process.ExitCode == expectedExit,
            $"MSBuild {project} exited with {process.ExitCode}. Expected {expectedExit}.\n{stdout}\n{stderr}");
        return JsonDocument.Parse(stdout);
    }
}
