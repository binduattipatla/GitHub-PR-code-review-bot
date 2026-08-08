using ReviewBot.Diff;

namespace ReviewBot.Tests;

public class DiffParserTests
{
    private const string Patch =
        "@@ -1,4 +1,5 @@ namespace Demo\n" +
        " using System;\n" +
        "-int a = 1;\n" +
        "+int a = 2;\n" +
        "+int b = 3;\n" +
        " int c = 4;\n" +
        " int d = 5;\n" +
        "@@ -20,2 +21,3 @@ void M()\n" +
        " x();\n" +
        "+y();\n" +
        " z();\n" +
        "\\ No newline at end of file";

    [Fact]
    public void Assigns_new_and_old_line_numbers()
    {
        var file = DiffParser.Parse("a.cs", "modified", Patch);

        Assert.Equal(2, file.Hunks.Count);
        var first = file.Hunks[0].Lines;
        Assert.Equal(new DiffLine(DiffLineKind.Context, 1, 1, "using System;"), first[0]);
        Assert.Equal(new DiffLine(DiffLineKind.Removed, 2, null, "int a = 1;"), first[1]);
        Assert.Equal(new DiffLine(DiffLineKind.Added, null, 2, "int a = 2;"), first[2]);
        Assert.Equal(new DiffLine(DiffLineKind.Added, null, 3, "int b = 3;"), first[3]);
        Assert.Equal(new DiffLine(DiffLineKind.Context, 3, 4, "int c = 4;"), first[4]);

        var second = file.Hunks[1].Lines;
        Assert.Equal(3, second.Count); // "\ No newline" marker is skipped
        Assert.Equal(new DiffLine(DiffLineKind.Added, null, 22, "y();"), second[1]);
        Assert.Equal(23, second[2].NewLine);
    }

    [Fact]
    public void Commentable_lines_are_added_and_context_lines_only()
    {
        var file = DiffParser.Parse("a.cs", "modified", Patch);
        Assert.Equal([1, 2, 3, 4, 5, 21, 22, 23], file.CommentableLines.Order());
        Assert.Equal(3, file.AddedLines);
        Assert.Equal(1, file.RemovedLines);
    }

    [Fact]
    public void Handles_crlf_trailing_newline_and_empty_patch()
    {
        var file = DiffParser.Parse("a.cs", "added", "@@ -0,0 +1,2 @@\r\n+one\r\n+two\r\n");
        Assert.Equal(["one", "two"], file.Hunks[0].Lines.Select(l => l.Text));
        Assert.Equal([1, 2], file.CommentableLines.Order());

        Assert.Empty(DiffParser.Parse("img.png", "added", null).Hunks);
    }

    [Fact]
    public void Treats_blank_context_line_as_context()
    {
        // GitHub sometimes emits an empty string instead of a single space for blank context lines.
        var file = DiffParser.Parse("a.cs", "modified", "@@ -1,3 +1,3 @@\n a\n\n+b");
        Assert.Equal([1, 2, 3], file.CommentableLines.Order());
    }

    [Fact]
    public void Render_shows_new_line_numbers_and_markers()
    {
        var rendered = DiffParser.Render(DiffParser.Parse("src/a.cs", "modified", Patch));

        Assert.StartsWith("<file path=\"src/a.cs\" status=\"modified\">", rendered);
        Assert.Contains("     2 + int a = 2;", rendered);
        Assert.Contains("       - int a = 1;", rendered);
        Assert.Contains("     1   using System;", rendered);
        Assert.EndsWith("</file>" + Environment.NewLine, rendered);
    }
}
