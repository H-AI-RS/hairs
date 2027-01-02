// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Hairs.Cli.Assurance;

/// <summary>Reads a repository with the installed Git. It never changes one.</summary>
internal static class Git
{
    // The settings of a user must not change what the output says.
    private static readonly string[] Settings =
        ["log.diffMerges=separate", "log.follow=false", "log.showRoot=true", "log.showSignature=false", "diff.relative=false"];

    /// <summary>Output of Git in which a name can have any bytes. What comes back from here goes back to Git unchanged.</summary>
    internal static string Text(byte[] output) => Encoding.Latin1.GetString(output);

    /// <summary>What a command writes, or null and the reason.</summary>
    internal static byte[]? Run(string directory, out string? problem, params string[] arguments) =>
        Run("git", directory, out problem, [.. Global(), .. arguments]);

    /// <summary>
    /// What a command writes that exits with 1 if there is nothing to find, or if the answer is no. Then
    /// <paramref name="isYes"/> is false. Null and the reason if it fails.
    /// </summary>
    internal static byte[]? Ask(string directory, out bool isYes, out string? problem, params string[] arguments)
    {
        (int exit, byte[] output, problem) = Execute("git", directory, [.. Global(), .. arguments]);
        isYes = exit == 0;
        problem = exit is 0 or 1 ? null : problem;
        return problem is null ? output : null;
    }

    /// <summary>What a program writes, or null and the reason.</summary>
    internal static byte[]? Run(string program, string directory, out string? problem, string[] arguments)
    {
        (_, byte[] output, problem) = Execute(program, directory, arguments);
        return problem is null ? output : null;
    }

    private static (int Exit, byte[] Output, string? Problem) Execute(string program, string directory, string[] arguments)
    {
        try
        {
            using Process process = Start(program, directory, arguments);
            process.StandardInput.Close();
            Task<string> messages = process.StandardError.ReadToEndAsync();
            using var content = new MemoryStream();
            process.StandardOutput.BaseStream.CopyTo(content);
            process.WaitForExit();
            return (process.ExitCode, content.ToArray(),
                process.ExitCode == 0 ? null : $"{program} says: {messages.Result.Trim().Split('\n')[0].Trim()}");
        }
        catch (Win32Exception)
        {
            return (-1, [], $"{program} cannot be started. It has to be installed");
        }
    }

    private static string[] Global() => ["--no-replace-objects", .. Settings.SelectMany(static setting => new[] { "-c", setting })];

    private static Process Start(string program, string directory, string[] arguments)
    {
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = directory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);

        return Process.Start(start)!;
    }

    /// <summary>Reads files of any commit with one process, because starting one for each file takes longer than the rest.</summary>
    internal sealed class Objects : IDisposable
    {
        private readonly Process _process;
        private readonly Stream _output;

        internal Objects(string directory)
        {
            _process = Start("git", directory, [.. Global(), "cat-file", "--batch"]);
            _process.ErrorDataReceived += static (_, _) => { };
            _process.BeginErrorReadLine();
            _output = new BufferedStream(_process.StandardOutput.BaseStream, 1 << 16);
        }

        /// <summary>Why something could not be read, although the repository should have it.</summary>
        internal string? Problem { get; private set; }

        /// <summary>The content with this ID, or null if it is no file.</summary>
        internal byte[]? Read(string id)
        {
            if (Problem is not null)
                return null;

            try
            {
                _process.StandardInput.BaseStream.Write(Encoding.ASCII.GetBytes(id + "\n"));
                _process.StandardInput.BaseStream.Flush();
                string header = Header();
                string[] parts = header.Split(' ');
                if (parts.Length != 3 || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int size))
                    throw new IOException($"an unexpected answer '{header}'");

                byte[] content = new byte[size];
                _output.ReadExactly(content);
                _output.ReadByte();
                return parts[1] == "blob" ? content : null;
            }
            catch (IOException exception)
            {
                Problem = $"git stopped while it read the history: {exception.Message}";
                return null;
            }
        }

        private string Header()
        {
            var header = new StringBuilder();
            for (int value = _output.ReadByte(); value != '\n'; value = _output.ReadByte())
                header.Append(value < 0 ? throw new EndOfStreamException("it ended") : (char)value);

            return header.ToString();
        }

        public void Dispose()
        {
            try
            {
                _process.StandardInput.Close();
                _process.WaitForExit();
            }
            catch (IOException)
            {
            }

            _process.Dispose();
        }
    }
}
