// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Text;
using Hairs.Cli.Assurance;

namespace Hairs.Tests;

/// <summary>
/// A component root on disk for one test, deleted afterwards.
/// </summary>
internal sealed class TemporaryComponent : IDisposable
{
    public TemporaryComponent()
    {
        Root = Path.Combine(Path.GetTempPath(), "hairs-assurance-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string PathOf(string relative) =>
        Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    public void Write(string relative, string text, bool byteOrderMark = false) =>
        WriteBytes(relative, AssuranceSourceText.Encode(text, byteOrderMark));

    public void WriteBytes(string relative, byte[] bytes)
    {
        string path = PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    public void Folder(string relative) => Directory.CreateDirectory(PathOf(relative));

    public bool TryLinkDirectory(string relative, string target)
    {
        string link = PathOf(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);

        try
        {
            Directory.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (!OperatingSystem.IsWindows())
                return false;
        }

        var start = new System.Diagnostics.ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (string argument in new[] { "/c", "mklink", "/J", link, target })
            start.ArgumentList.Add(argument);

        using var process = System.Diagnostics.Process.Start(start);
        process?.StandardOutput.ReadToEnd();
        process?.WaitForExit();
        return Directory.Exists(link);
    }

    public byte[] ReadBytes(string relative) => File.ReadAllBytes(PathOf(relative));

    public string Read(string relative) => Encoding.UTF8.GetString(ReadBytes(relative));

    public void Project(string relative, string? assemblyName = null, bool isTest = false)
    {
        var properties = new StringBuilder();
        if (assemblyName is not null)
            properties.Append("<AssemblyName>").Append(assemblyName).Append("</AssemblyName>");

        if (isTest)
            properties.Append("<IsTestProject>true</IsTestProject>");

        Write(relative,
            $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup>{properties}</PropertyGroup></Project>\n");
    }

    public (int Exit, string Output, string Error) Run(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int exit = AssuranceCommand.Run(args, output, error);
        return (exit, output.ToString(), error.ToString());
    }

    /// <summary>Runs Git here, without the settings of the machine that matter for a test.</summary>
    public string Git(params string[] arguments)
    {
        var start = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory = Root, RedirectStandardOutput = true, RedirectStandardError = true };
        string[] settings = ["user.name=Somebody", "user.email=somebody@example.invalid", "commit.gpgSign=false", "core.autocrlf=false", "init.defaultBranch=main"];
        foreach (string argument in settings.SelectMany(static setting => new[] { "-c", setting }).Concat(arguments))
            start.ArgumentList.Add(argument);

        using System.Diagnostics.Process process = System.Diagnostics.Process.Start(start)!;
        System.Threading.Tasks.Task<string> error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0 ? output.Trim() : throw new InvalidOperationException($"git {string.Join(' ', arguments)}: {error.Result}");
    }

    /// <summary>Commits everything, and returns the ID of the commit.</summary>
    public string Commit()
    {
        Git("add", "--all");
        Git("commit", "-q", "--allow-empty", "-m", "a change");
        return Git("rev-parse", "HEAD");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch
        {
        }
    }
}
