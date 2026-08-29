using ReviewBot;

namespace ReviewBot.Tests;

public class LocalReviewTests
{
    [Fact]
    public void Splits_git_diff_into_per_file_patches()
    {
        const string diff = """
            diff --git a/src/a.cs b/src/a.cs
            index 111..222 100644
            --- a/src/a.cs
            +++ b/src/a.cs
            @@ -1,2 +1,2 @@
             keep
            -old
            +new
            diff --git a/src/new.cs b/src/new.cs
            new file mode 100644
            --- /dev/null
            +++ b/src/new.cs
            @@ -0,0 +1 @@
            +hello
            diff --git a/img.png b/img.png
            Binary files a/img.png and b/img.png differ
            """;

        var files = LocalReview.SplitGitDiff(diff);

        Assert.Equal(["src/a.cs", "src/new.cs", "img.png"], files.Select(f => f.Filename));
        Assert.Equal("@@ -1,2 +1,2 @@\n keep\n-old\n+new", files[0].Patch);
        Assert.Equal(("added", "@@ -0,0 +1 @@\n+hello"), (files[1].Status, files[1].Patch));
        Assert.Null(files[2].Patch);
    }
}
