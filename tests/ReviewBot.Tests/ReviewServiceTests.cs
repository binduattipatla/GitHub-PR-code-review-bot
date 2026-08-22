using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ReviewBot.GitHub;
using ReviewBot.Reviews;

namespace ReviewBot.Tests;

public class ReviewServiceTests
{
    private static readonly ReviewJob Job = new("octo", "repo", 7, "abc123", "Add feature", "Body", 99, "delivery-1");

    [Fact]
    public void SelectFiles_skips_removed_ignored_binary_and_oversized_files()
    {
        var opts = new ReviewOptions { MaxFilePatchCharacters = 100 };
        PullRequestFile[] files =
        [
            new("src/b.cs", "modified", 1, 0, "@@ -1 +1,2 @@\n a\n+b", null),
            new("src/a.cs", "added", 1, 0, "@@ -0,0 +1 @@\n+x", null),
            new("old.cs", "removed", 0, 5, "@@ -1 +0,0 @@\n-x", null),
            new("web/package-lock.json", "modified", 1, 1, "@@ -1 +1 @@\n-a\n+b", null),
            new("data.bin", "added", 0, 0, null, null),
            new("huge.cs", "added", 500, 0, "@@ -0,0 +1 @@\n+" + new string('x', 200), null),
        ];

        var (included, skipped) = ReviewService.SelectFiles(files, opts);

        Assert.Equal(["src/a.cs", "src/b.cs"], included.Select(f => f.Path));
        Assert.Equal(4, skipped.Count);
        Assert.Contains("old.cs (deleted)", skipped);
        Assert.Contains("web/package-lock.json (ignored by pattern)", skipped);
        Assert.Contains("data.bin (binary or no textual diff)", skipped);
        Assert.Contains("huge.cs (diff too large)", skipped);
    }

    [Fact]
    public void SelectFiles_enforces_total_budget()
    {
        var opts = new ReviewOptions { MaxDiffCharacters = 150 };
        PullRequestFile[] files =
        [
            new("a.cs", "added", 1, 0, "@@ -0,0 +1 @@\n+a", null),
            new("b.cs", "added", 1, 0, "@@ -0,0 +1 @@\n+" + new string('b', 120), null),
        ];

        var (included, skipped) = ReviewService.SelectFiles(files, opts);

        Assert.Equal(["a.cs"], included.Select(f => f.Path));
        Assert.Equal(["b.cs (over total diff budget)"], skipped);
    }

    [Fact]
    public async Task Posts_review_with_inline_comments_at_head_commit()
    {
        var github = new FakeGitHub();
        var reviewer = new FakeReviewer(new ModelReview("Looks mostly fine.", [new("src/a.cs", null, 2, "major", "Bug here.", null)]));
        await CreateService(github, reviewer).RunAsync(Job, CancellationToken.None);

        var posted = Assert.Single(github.Posted);
        Assert.Equal(("abc123", "COMMENT"), (posted.CommitId, posted.Event));
        Assert.Equal(2, Assert.Single(posted.Comments).Line);
        Assert.Contains("Looks mostly fine.", posted.Body);

        // The prompt carries the numbered diff and treats PR text as data.
        Assert.Contains("     2 + new", reviewer.LastUser);
        Assert.Contains("<title>Add feature</title>", reviewer.LastUser);
        Assert.Contains("untrusted input", reviewer.LastSystem);
    }

    [Fact]
    public async Task Falls_back_to_body_only_review_when_GitHub_rejects_comments()
    {
        var github = new FakeGitHub { RejectInlineComments = true };
        var reviewer = new FakeReviewer(new ModelReview("S", [new("src/a.cs", null, 2, "minor", "Hmm.", null)]));
        await CreateService(github, reviewer).RunAsync(Job, CancellationToken.None);

        var posted = Assert.Single(github.Posted);
        Assert.Empty(posted.Comments);
        Assert.Contains("`src/a.cs:2`", posted.Body);
    }

    [Fact]
    public async Task Discards_review_when_head_moved()
    {
        var github = new FakeGitHub { HeadSha = "newer" };
        await CreateService(github, new FakeReviewer(new ModelReview("S", []))).RunAsync(Job, CancellationToken.None);
        Assert.Empty(github.Posted);
    }

    [Fact]
    public async Task Skips_model_call_when_nothing_is_reviewable()
    {
        var github = new FakeGitHub { Files = [new("logo.png", "added", 0, 0, null, null)] };
        var reviewer = new FakeReviewer(new ModelReview("S", []));
        await CreateService(github, reviewer).RunAsync(Job, CancellationToken.None);

        Assert.Null(reviewer.LastUser);
        Assert.Empty(github.Posted);
    }

    private static ReviewService CreateService(IGitHubApi github, IReviewer reviewer) =>
        new(github, reviewer, Options.Create(new ReviewOptions()), NullLogger<ReviewService>.Instance);

    private sealed class FakeReviewer(ModelReview result) : IReviewer
    {
        public string? LastSystem { get; private set; }
        public string? LastUser { get; private set; }

        public Task<ModelReview> ReviewAsync(string system, string user, CancellationToken ct)
        {
            (LastSystem, LastUser) = (system, user);
            return Task.FromResult(result);
        }
    }

    private sealed class FakeGitHub : IGitHubApi
    {
        public IReadOnlyList<PullRequestFile> Files { get; init; } =
            [new("src/a.cs", "modified", 1, 1, "@@ -1,2 +1,2 @@\n keep\n-old\n+new", null)];
        public string HeadSha { get; init; } = "abc123";
        public bool RejectInlineComments { get; init; }
        public List<CreateReviewRequest> Posted { get; } = [];

        public Task<IReadOnlyList<PullRequestFile>> GetPullRequestFilesAsync(string owner, string repo, int number, long? installationId, CancellationToken ct) =>
            Task.FromResult(Files);

        public Task<string> GetPullRequestHeadShaAsync(string owner, string repo, int number, long? installationId, CancellationToken ct) =>
            Task.FromResult(HeadSha);

        public Task CreateReviewAsync(string owner, string repo, int number, CreateReviewRequest review, long? installationId, CancellationToken ct)
        {
            if (RejectInlineComments && review.Comments.Count > 0)
                throw new GitHubApiException(HttpStatusCode.UnprocessableEntity, "Line could not be resolved");
            Posted.Add(review);
            return Task.CompletedTask;
        }
    }
}
