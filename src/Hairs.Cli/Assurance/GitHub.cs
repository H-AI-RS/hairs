// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Hairs.Cli.Assurance;

/// <summary>What GitHub says about the signature of a commit.</summary>
/// <param name="Reason">Its word for the result, such as <c>valid</c> or <c>unsigned</c>.</param>
/// <param name="Account">The account of the committer. If the signature is valid, its key belongs to this account.</param>
internal sealed record CommitSignature(bool IsVerified, string Reason, string? Account);

/// <summary>
/// Who signed commits of the repository at <paramref name="root"/>, or null and the reason why nobody can tell.
/// </summary>
/// <param name="commits">The commits to ask about, newest first.</param>
internal delegate IReadOnlyDictionary<string, CommitSignature>? CommitLookup(
    string root, IReadOnlyList<string> commits, out string? problem);

/// <summary>
/// Asks GitHub about commits, with its command line tool. That one knows the repository of a folder and how to log in,
/// so HAIRS never sees a token.
/// </summary>
internal static class GitHub
{
    /// <summary>
    /// The account that signs for GitHub itself. It stands for an edit on the website, for a merge there, and for
    /// everything that a program does with somebody's token.
    /// </summary>
    internal const string Itself = "web-flow";

    /// <summary>What the API answers to a request, or null and the reason.</summary>
    internal delegate byte[]? Request(string root, string path, out string? problem);

    internal static IReadOnlyDictionary<string, CommitSignature>? SignaturesOf(string root, IReadOnlyList<string> commits, out string? problem) =>
        SignaturesOf(root, commits, static (string root, string path, out string? problem) => Git.Run("gh", root, out problem, ["api", path]), out problem);

    /// <summary>
    /// One answer has a commit and up to 99 before it. So a few requests are enough for a long history, and a busy
    /// repository stays below the limit that GitHub has for each hour.
    /// </summary>
    internal static IReadOnlyDictionary<string, CommitSignature>? SignaturesOf(
        string root, IReadOnlyList<string> commits, Request request, out string? problem)
    {
        problem = null;
        var known = new Dictionary<string, CommitSignature>(StringComparer.Ordinal);
        foreach (string commit in commits)
        {
            if (known.ContainsKey(commit))
                continue;

            if (request(root, $"repos/{{owner}}/{{repo}}/commits?sha={commit}&per_page=100", out problem) is not { } answer)
            {
                // The list says "Not Found" for everything. A single commit tells whether the repository is the problem.
                if (request(root, $"repos/{{owner}}/{{repo}}/commits/{commit}?per_page=1", out string? reason) is null &&
                    reason!.Contains("No commit found", StringComparison.Ordinal))
                {
                    problem = $"GitHub does not know commit {commit[..7]}. It has to be pushed first";
                }

                return null;
            }

            if (!Read(answer, known, out problem))
                return null;

            if (!known.ContainsKey(commit))
            {
                problem = $"the answer of GitHub does not have commit {commit[..7]}";
                return null;
            }
        }

        return known;
    }

    private static bool Read(byte[] answer, Dictionary<string, CommitSignature> known, out string? problem)
    {
        problem = null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(answer);
            foreach (JsonElement commit in document.RootElement.EnumerateArray())
            {
                JsonElement verification = commit.GetProperty("commit").GetProperty("verification");
                known[commit.GetProperty("sha").GetString() ?? string.Empty] = new CommitSignature(
                    verification.GetProperty("verified").GetBoolean(),
                    verification.GetProperty("reason").GetString() ?? string.Empty,
                    // It is null if GitHub knows no account for the mail address in the commit.
                    commit.TryGetProperty("committer", out JsonElement committer) && committer.ValueKind == JsonValueKind.Object &&
                    committer.TryGetProperty("login", out JsonElement login)
                        ? login.GetString()
                        : null);
            }

            return true;
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            problem = $"the answer of GitHub cannot be read: {exception.Message}";
            return false;
        }
    }
}
