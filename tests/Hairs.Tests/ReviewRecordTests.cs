// SPDX-FileCopyrightText: 2026 HAIRS contributors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Globalization;
using System.Text;
using Hairs;
using Hairs.Storage;

namespace Hairs.Tests;

/// <summary>
/// What the review record promises, asserted rather than described.
/// </summary>
public sealed class ReviewRecordTests
{
    private const string Source = "class A\n{\n    void M() { }\n}\n";

    private static readonly byte[] Binary = [0x4D, 0x5A, 0x90, 0x00, 0x80, 0x81, 0x82];

    [Fact(Timeout = 600000)]
    public void A_File_With_No_Record_Is_Unreviewed()
    {
        ReviewState state = ReviewStateEvaluator.Evaluate(null, Source);

        Assert.Equal(ReviewStatus.Unreviewed, state.Status);
        Assert.Equal(ReviewFreshness.NotReviewed, state.Freshness);
        Assert.False(state.IsVerified);
        Assert.Equal("needs review", state.ToDisplayString());
    }

    [Fact(Timeout = 600000)]
    public void A_Review_Of_The_Current_Content_Is_Verified()
    {
        FileReview review = FileReview.Empty("a.cs")
            .WithDecision(ReviewStatus.Reviewed, "Enrico", Source, Stamp);

        ReviewState state = ReviewStateEvaluator.Evaluate(review, Source);

        Assert.True(state.IsVerified);
        Assert.Equal(ReviewFreshness.Current, state.Freshness);
        Assert.Equal("reviewed", state.ToDisplayString());
    }

    [Fact(Timeout = 600000)]
    public void An_Edit_After_A_Review_Makes_It_Stale()
    {
        FileReview review = FileReview.Empty("a.cs")
            .WithDecision(ReviewStatus.Reviewed, "Enrico", Source, Stamp);

        ReviewState state = ReviewStateEvaluator.Evaluate(review, Source.Replace("void M()", "int M()"));

        Assert.Equal(ReviewFreshness.Stale, state.Freshness);
        Assert.False(state.IsVerified);
        Assert.True(state.IsStaleApproval);
        Assert.Equal("reviewed, then modified", state.ToDisplayString());

        Assert.Equal("Enrico", review.Reviewer);
        Assert.NotNull(review.ReviewedAt);
    }

    [Fact(Timeout = 600000)]
    public void Reverting_An_Edit_Makes_The_Review_Current_Again()
    {
        FileReview review = FileReview.Empty("a.cs")
            .WithDecision(ReviewStatus.Reviewed, "Enrico", Source, Stamp);

        Assert.Equal(
            ReviewFreshness.Stale,
            ReviewStateEvaluator.Evaluate(review, Source + "\n// changed\n").Freshness);

        Assert.Equal(ReviewFreshness.Current, ReviewStateEvaluator.Evaluate(review, Source).Freshness);
    }

    [Theory(Timeout = 600000)]
    [InlineData("a\r\nb\r\n")]
    [InlineData("﻿a\nb\n")]
    public void Converting_All_Line_Endings_Or_Adding_A_Byte_Order_Mark_Does_Not_Invalidate_A_Review(string variant)
    {
        FileReview review = FileReview.Empty("a.cs")
            .WithDecision(ReviewStatus.Reviewed, "Enrico", "a\nb\n", Stamp);

        Assert.Equal(ReviewFreshness.Current, ReviewStateEvaluator.Evaluate(review, variant).Freshness);
    }

    [Fact(Timeout = 600000)]
    public void Reindenting_Does_Invalidate_A_Review()
    {
        FileReview review = FileReview.Empty("a.cs")
            .WithDecision(ReviewStatus.Reviewed, "Enrico", "class A\n{\n    void M();\n}\n", Stamp);

        Assert.Equal(
            ReviewFreshness.Stale,
            ReviewStateEvaluator.Evaluate(review, "class A\n{\n\tvoid M();\n}\n").Freshness);
    }

    [Theory(Timeout = 600000)]
    [InlineData("a\nb\n", "911169ddaaf146aff539f58c26c489af3b892dff0fe283c1c264c65ae5aa59a2")]
    [InlineData("a\r\nb\r\n", "911169ddaaf146aff539f58c26c489af3b892dff0fe283c1c264c65ae5aa59a2")]
    [InlineData("\uFEFFa\r\nb\r\n", "911169ddaaf146aff539f58c26c489af3b892dff0fe283c1c264c65ae5aa59a2")]
    [InlineData("\uFEFF\uFEFFa\nb\n", "911169ddaaf146aff539f58c26c489af3b892dff0fe283c1c264c65ae5aa59a2")]
    [InlineData("\uFFFD\n", "8d75cfafa290dea108e554948eae67ba5c418cad73059f9452ff6fc652d5c869")]
    [InlineData("", "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855")]
    public void A_Utf8_File_Keeps_The_Hash_It_Had_Before_Binaries_Were_Told_Apart(string text, string expected) =>
        Assert.Equal("sha256-nlf:" + expected, ReviewContentHash.Compute(Encoding.UTF8.GetBytes(text), "a.cs"));

    [Theory(Timeout = 600000)]
    [InlineData("a.txt", "# verify\r./verify\n")]
    [InlineData("a.txt", "a\rb\r")]
    [InlineData("a.txt", "a\r\r\nb\r\n")]
    [InlineData("a.txt", "a\r\nb\n")]
    [InlineData("a.txt", "a\nb\r\n")]
    [InlineData("a.sh", "set -e\r\n./verify\r\n")]
    [InlineData("a.BASH", "set -e\r\n./verify\r\n")]
    [InlineData("a.sh", "\uFEFFset -e\n./verify\n")]
    [InlineData("a", "#!/bin/sh\r\nset -e\r\n./verify")]
    [InlineData("a", "#! /usr/bin/env -S bash -e\r\n./verify\r\n")]
    [InlineData("a", "\uFEFF#!/bin/sh\nset -e\n./verify\n")]
    public void A_Carriage_Return_Or_Mark_That_Can_Change_What_A_File_Does_Is_Hashed(string path, string text) =>
        Assert.StartsWith(
            "sha256-raw:",
            ReviewContentHash.Compute(Encoding.UTF8.GetBytes(text), path),
            StringComparison.Ordinal);

    [Theory(Timeout = 600000)]
    [InlineData("a.ps1", "a\r\nb\r\n")]
    [InlineData("a.cs", "\uFEFFa\r\nb\r\n")]
    [InlineData("a", "#!/usr/bin/env python3\r\nprint(1)\r\n")]
    [InlineData("a", "#!/usr/bin/env pwsh\r\nWrite-Host 1\r\n")]
    [InlineData("README", "Start it with\r\n#!/bin/sh\r\n")]
    public void Any_Other_Line_Ending_Or_Mark_Is_Ignored(string path, string text)
    {
        string hash = ReviewContentHash.Compute(Encoding.UTF8.GetBytes(text), path);
        string normalized = ReviewContentHash.Normalize(text);

        Assert.StartsWith("sha256-nlf:", hash, StringComparison.Ordinal);
        Assert.Equal(ReviewContentHash.Compute(Encoding.UTF8.GetBytes(normalized), path), hash);
    }

    [Theory(Timeout = 600000)]
    [InlineData("a.sh", "a\nb\n", "sha256-nlf:911169ddaaf146aff539f58c26c489af3b892dff0fe283c1c264c65ae5aa59a2")] // As before, so its review stays valid.
    [InlineData("a.sh", "a\r\nb\r\n", "sha256-raw:58055bdcc73787eb88c78d36f0b4939e9c5dc1c3ad17e25cc85a6833cf1a0cab")]
    [InlineData("a.txt", "a\r\nb\n", "sha256-raw:953bba9ac9726eaea07e844abcf144a0afe998039257c7a88b6665819597f39d")]
    public void Text_Hashed_Byte_For_Byte_Has_The_Plain_Sha256_Of_The_File(string path, string text, string expected) =>
        Assert.Equal(expected, ReviewContentHash.Compute(Encoding.UTF8.GetBytes(text), path));

    [Theory(Timeout = 600000)]
    [InlineData("build.sh", "set -e\n./verify\n")]
    [InlineData("vendor/tool/configure", "#!/bin/sh\nset -e\n./verify\n")]
    public void A_Shell_Script_Is_Compared_Byte_For_Byte(string path, string script)
    {
        string[] variants =
        [
            script,
            script.Replace("\n", "\r\n"),
            script.Replace("set -e\n", "set -e\r\n"),
            "\uFEFF" + script,
        ];

        foreach (string reviewed in variants)
        {
            FileReview review = FileReview.Empty(path)
                .WithDecision(ReviewStatus.Reviewed, "Enrico", reviewed, Stamp);

            foreach (string current in variants)
                Assert.Equal(reviewed == current, ReviewStateEvaluator.Evaluate(review, current).IsVerified);
        }
    }

    [Fact(Timeout = 600000)]
    public void A_Review_Of_An_Unchanged_Binary_Is_Verified()
    {
        FileReview review = FileReview.Empty("tool.bin")
            .WithDecision(ReviewStatus.Reviewed, "Enrico", Binary, Stamp);

        Assert.StartsWith("sha256-raw:", review.ReviewedContentHash, StringComparison.Ordinal);
        Assert.True(ReviewContentHash.IsKnownAlgorithm(review.ReviewedContentHash));
        Assert.True(ReviewStateEvaluator.Evaluate(review, StorageResult<byte[]>.Ok([.. Binary])).IsVerified);
    }

    [Theory(Timeout = 600000)]
    [InlineData(new byte[] { 0x4D, 0x5A, 0x91, 0x00, 0xFF, 0xFE, 0xC0 })]
    [InlineData(new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x80, 0x81, 0x82, 0x0A })]
    [InlineData(new byte[] { 0x4D, 0x5A })]
    public void A_Changed_Binary_Makes_Its_Review_Stale(byte[] changed)
    {
        FileReview review = FileReview.Empty("tool.bin")
            .WithDecision(ReviewStatus.Reviewed, "Enrico", Binary, Stamp);

        Assert.True(ReviewStateEvaluator.Evaluate(review, StorageResult<byte[]>.Ok(changed)).IsStaleApproval);
    }

    [Fact(Timeout = 600000)]
    public void A_Hash_Of_Decoded_Text_Does_Not_Confirm_A_Binary()
    {
        // What a version that hashed every file as text recorded for this binary.
        FileReview review = FileReview.Empty("tool.bin")
            .WithDecision(ReviewStatus.Reviewed, "Enrico", Encoding.UTF8.GetString(Binary), Stamp);

        Assert.True(ReviewStateEvaluator.Evaluate(review, StorageResult<byte[]>.Ok(Binary)).IsStaleApproval);
    }

    [Fact(Timeout = 600000)]
    public void A_File_That_Cannot_Be_Read_Is_Unknown()
    {
        FileReview review = FileReview.Empty("tool.bin")
            .WithDecision(ReviewStatus.Reviewed, "Enrico", Binary, Stamp);

        ReviewState state = ReviewStateEvaluator.Evaluate(
            review, StorageResult<byte[]>.Fail(StorageFailureKind.PermissionDenied, "denied"));

        Assert.Equal(ReviewFreshness.Unknown, state.Freshness);
        Assert.False(state.IsVerified);
    }

    [Fact(Timeout = 600000)]
    public void An_Unrecognized_Hash_Algorithm_Is_Unknown_Not_Stale()
    {
        var review = new FileReview
        {
            Path = "a.cs",
            Status = ReviewStatus.Reviewed,
            Reviewer = "Enrico",
            ReviewedAt = Stamp,
            ReviewedContentHash = "blake3:deadbeef",
        };

        ReviewState state = ReviewStateEvaluator.Evaluate(review, Source);

        Assert.Equal(ReviewFreshness.Unknown, state.Freshness);
        Assert.False(state.IsVerified);
    }

    [Fact(Timeout = 600000)]
    public void A_Missing_File_Is_Unknown()
    {
        FileReview review = FileReview.Empty("a.cs")
            .WithDecision(ReviewStatus.Reviewed, "Enrico", Source, Stamp);

        Assert.Equal(ReviewFreshness.Unknown, ReviewStateEvaluator.Evaluate(review, null).Freshness);
    }

    [Fact(Timeout = 600000)]
    public void Open_Notes_Are_Reported_On_An_Unreviewed_File()
    {
        FileReview review = FileReview.Empty("a.cs").AddNote(new ReviewNote
        {
            Id = "n1",
            Kind = ReviewNoteKind.Question,
            Text = "Is ToPrimitive required here?",
            Author = "Enrico",
            CreatedAt = Stamp,
        });

        ReviewState state = ReviewStateEvaluator.Evaluate(review, Source);

        Assert.Equal(ReviewStatus.Unreviewed, state.Status);
        Assert.Equal(1, state.OpenNotes);
    }

    [Fact(Timeout = 600000)]
    public void An_Observation_Is_Never_Open()
    {
        var note = new ReviewNote
        {
            Id = "n1",
            Kind = ReviewNoteKind.Observation,
            Text = "Mirrors the spec's wording.",
            Author = "Enrico",
            CreatedAt = Stamp,
        };

        Assert.False(note.IsOpen);
        Assert.True((note with { Kind = ReviewNoteKind.Question }).IsOpen);
    }

    [Fact(Timeout = 600000)]
    public void Note_Ids_Do_Not_Repeat()
    {
        FileReview review = FileReview.Empty("a.cs");

        for (int i = 1; i <= 3; i++)
        {
            string id = review.NextNoteId();
            Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"n{i}"), id);
            review = review.AddNote(new ReviewNote
            {
                Id = id,
                Kind = ReviewNoteKind.Question,
                Text = "?",
                Author = "Enrico",
                CreatedAt = Stamp,
            });
        }

        review = review.RemoveNote("n2");
        Assert.Equal("n4", review.NextNoteId());
    }

    [Fact(Timeout = 600000)]
    public void Clearing_A_Review_Drops_The_Reviewer_And_The_Hash()
    {
        FileReview cleared = FileReview.Empty("a.cs")
            .WithDecision(ReviewStatus.Reviewed, "Enrico", Source, Stamp)
            .WithDecision(ReviewStatus.Unreviewed, "Enrico", Source, Stamp);

        Assert.Equal(ReviewStatus.Unreviewed, cleared.Status);
        Assert.Equal(string.Empty, cleared.Reviewer);
        Assert.Null(cleared.ReviewedContentHash);
        Assert.Null(cleared.ReviewedAt);
        Assert.True(cleared.IsEmpty);
    }

    private static DateTimeOffset Stamp => new(2026, 9, 4, 9, 14, 0, TimeSpan.Zero);
}
