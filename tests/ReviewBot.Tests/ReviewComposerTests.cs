using ReviewBot.Diff;
using ReviewBot.Reviews;

namespace ReviewBot.Tests;

public class ReviewComposerTests
{
    private static readonly IReadOnlyList<FileDiff> Files =
    [
        DiffParser.Parse("src/a.cs", "modified",
            "@@ -1,3 +1,4 @@\n line1\n+line2\n+line3\n line4\n@@ -50,2 +51,2 @@\n x\n+y"),
    ];

    private static ModelComment Comment(string path, int line, int? start = null, string? suggestion = null, string severity = "major") =>
        new(path, start, line, severity, "Something is off.", suggestion);

    [Fact]
    public void Anchors_comments_on_lines_in_the_diff()
    {
        var review = new ModelReview("Summary.", [Comment("src/a.cs", 2)]);
        var composed = ReviewComposer.Compose(review, Files, [], "claude-opus-5-5", 25);

        var c = Assert.Single(composed.Comments);
        Assert.Equal(("src/a.cs", 2, "RIGHT"), (c.Path, c.Line, c.Side));
        Assert.Null(c.StartLine);
        Assert.StartsWith("🟠 **Major**: Something is off.", c.Body);
        Assert.Empty(composed.Unanchored);
    }

    [Theory]
    [InlineData("src/other.cs", 2)]   // file not in diff
    [InlineData("src/a.cs", 10)]      // line not in any hunk
    public void Moves_unanchorable_comments_to_the_body(string path, int line)
    {
        var review = new ModelReview("Summary.", [Comment(path, line)]);
        var composed = ReviewComposer.Compose(review, Files, [], "m", 25);

        Assert.Empty(composed.Comments);
        Assert.Single(composed.Unanchored);
        Assert.Contains("### Additional notes", composed.Body);
        Assert.Contains($"`{path}:{line}`", composed.Body);
    }

    [Fact]
    public void Keeps_valid_multi_line_range_with_suggestion()
    {
        var review = new ModelReview("S", [Comment("src/a.cs", 3, start: 2, suggestion: "fixed2\nfixed3")]);
        var c = Assert.Single(ReviewComposer.Compose(review, Files, [], "m", 25).Comments);

        Assert.Equal((2, "RIGHT", 3), (c.StartLine, c.StartSide, c.Line));
        Assert.Contains("```suggestion\nfixed2\nfixed3\n```", c.Body.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Drops_range_spanning_hunks_and_its_suggestion()
    {
        var review = new ModelReview("S", [Comment("src/a.cs", 52, start: 2, suggestion: "replacement")]);
        var c = Assert.Single(ReviewComposer.Compose(review, Files, [], "m", 25).Comments);

        Assert.Null(c.StartLine);
        Assert.Equal(52, c.Line);
        Assert.DoesNotContain("```suggestion", c.Body);
    }

    [Fact]
    public void Respects_max_comments_and_lists_skipped_files()
    {
        var review = new ModelReview("S", [Comment("src/a.cs", 1), Comment("src/a.cs", 2), Comment("src/a.cs", 3)]);
        var composed = ReviewComposer.Compose(review, Files, ["big.json (diff too large)"], "m", 2);

        Assert.Equal(2, composed.Comments.Count);
        Assert.Contains("Files not reviewed (1)", composed.Body);
        Assert.Contains("big.json (diff too large)", composed.Body);
        Assert.EndsWith(ReviewComposer.Marker, composed.Body);
    }

    [Fact]
    public void Fallback_body_includes_every_comment()
    {
        var review = new ModelReview("S", [Comment("src/a.cs", 2, severity: "critical")]);
        var body = ReviewComposer.FormatFallbackBody(review, [], "m", 25);
        Assert.Contains("🔴 **Critical** `src/a.cs:2`", body);
    }
}
