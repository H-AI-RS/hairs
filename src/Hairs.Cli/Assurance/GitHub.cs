// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;

namespace Hairs.Cli.Assurance;

/// <summary>What GitHub says about the signature of a commit.</summary>
/// <param name="Reason">Its word for the result, such as <c>valid</c> or <c>unsigned</c>.</param>
/// <param name="Account">The account of the committer. If the signature is valid, its key belongs to this account.</param>
internal sealed record CommitSignature(bool IsVerified, string Reason, string? Account);

/// <summary>Who signed a commit of the repository at <paramref name="root"/>, or null and the reason why nobody can tell.</summary>
internal delegate CommitSignature? CommitLookup(string root, string commit, out string? problem);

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

    internal static CommitSignature? SignatureOf(string root, string commit, out string? problem)
    {
        if (Git.Run("gh", root, out problem, ["api", $"repos/{{owner}}/{{repo}}/commits/{commit}?per_page=1"]) is { } answer)
            return Read(answer, commit, out problem);

        if (problem!.Contains("No commit found", System.StringComparison.Ordinal))
            problem = $"GitHub does not know commit {commit[..7]}. It has to be pushed first";

        return null;
    }

    internal static CommitSignature? Read(byte[] answer, string commit, out string? problem)
    {
        problem = null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(answer);
            JsonElement root = document.RootElement;
            JsonElement verification = root.GetProperty("commit").GetProperty("verification");
            if (root.GetProperty("sha").GetString() == commit)
            {
                return new CommitSignature(
                    verification.GetProperty("verified").GetBoolean(),
                    verification.GetProperty("reason").GetString() ?? string.Empty,
                    root.TryGetProperty("committer", out JsonElement committer) && committer.ValueKind == JsonValueKind.Object
                        ? committer.GetProperty("login").GetString()
                        : null);
            }

            problem = $"GitHub gave an answer about another commit than {commit}";
        }
        catch (System.Exception exception) when (exception is JsonException or System.Collections.Generic.KeyNotFoundException or System.InvalidOperationException)
        {
            problem = $"GitHub gave an unexpected answer about commit {commit}: {exception.Message}";
        }

        return null;
    }
}
