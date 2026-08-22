using System.Net;
using Microsoft.Extensions.FileSystemGlobbing;
using Microsoft.Extensions.Options;
using ReviewBot.Diff;
using ReviewBot.GitHub;

namespace ReviewBot.Reviews;

public sealed class ReviewService(
    IGitHubApi github,
    IReviewer reviewer,
    IOptions<ReviewOptions> options,
    ILogger<ReviewService> logger)
{
    public async Task RunAsync(ReviewJob job, CancellationToken ct)
    {
        var opts = options.Value;
        var repoFullName = $"{job.Owner}/{job.Repo}";

        var files = await github.GetPullRequestFilesAsync(job.Owner, job.Repo, job.Number, job.InstallationId, ct);
        var (included, skipped) = SelectFiles(files, opts);

        if (included.Count == 0)
        {
            logger.LogInformation("{Job}: nothing reviewable ({Skipped} files skipped)", job.Key, skipped.Count);
            return;
        }

        logger.LogInformation("{Job}: reviewing {Count} files ({Skipped} skipped)", job.Key, included.Count, skipped.Count);

        var system = ReviewPrompt.System(opts);
        var user = ReviewPrompt.User(repoFullName, job.Title, job.Body, included, skipped);
        var review = await reviewer.ReviewAsync(system, user, ct);

        // If new commits were pushed while Claude was working, a newer job will review them; don't post stale comments.
        var currentHead = await github.GetPullRequestHeadShaAsync(job.Owner, job.Repo, job.Number, job.InstallationId, ct);
        if (!string.IsNullOrEmpty(currentHead) && currentHead != job.HeadSha)
        {
            logger.LogInformation("{Job}: head moved to {Head}; discarding review", job.Key, currentHead);
            return;
        }

        var composed = ReviewComposer.Compose(review, included, skipped, opts.Model, opts.MaxComments);
        try
        {
            await github.CreateReviewAsync(job.Owner, job.Repo, job.Number,
                new CreateReviewRequest(job.HeadSha, composed.Body, "COMMENT", composed.Comments), job.InstallationId, ct);
        }
        catch (GitHubApiException ex) when (ex.StatusCode == HttpStatusCode.UnprocessableEntity && composed.Comments.Count > 0)
        {
            logger.LogWarning(ex, "{Job}: GitHub rejected inline comments; posting them in the review body instead", job.Key);
            var body = ReviewComposer.FormatFallbackBody(review, skipped, opts.Model, opts.MaxComments);
            await github.CreateReviewAsync(job.Owner, job.Repo, job.Number,
                new CreateReviewRequest(job.HeadSha, body, "COMMENT", []), job.InstallationId, ct);
        }

        logger.LogInformation("{Job}: posted review with {Inline} inline comments and {Notes} notes",
            job.Key, composed.Comments.Count, composed.Unanchored.Count);
    }

    /// <summary>Picks the files to send to Claude, honoring ignore patterns and size budgets.</summary>
    public static (List<FileDiff> Included, List<string> Skipped) SelectFiles(IReadOnlyList<PullRequestFile> files, ReviewOptions opts)
    {
        var matcher = new Matcher(StringComparison.OrdinalIgnoreCase);
        matcher.AddIncludePatterns(opts.IgnorePatterns);

        var included = new List<FileDiff>();
        var skipped = new List<string>();
        var budget = opts.MaxDiffCharacters;

        // Smaller files first, so one huge file doesn't crowd out many small ones.
        foreach (var f in files.OrderBy(f => f.Patch?.Length ?? 0))
        {
            if (f.Status == "removed") { skipped.Add($"{f.Filename} (deleted)"); continue; }
            if (matcher.Match(f.Filename).HasMatches) { skipped.Add($"{f.Filename} (ignored by pattern)"); continue; }
            if (string.IsNullOrEmpty(f.Patch)) { skipped.Add($"{f.Filename} (binary or no textual diff)"); continue; }
            if (f.Patch.Length > opts.MaxFilePatchCharacters) { skipped.Add($"{f.Filename} (diff too large)"); continue; }

            var diff = DiffParser.Parse(f.Filename, f.Status, f.Patch, f.PreviousFilename);
            var rendered = DiffParser.Render(diff).Length;
            if (rendered > budget) { skipped.Add($"{f.Filename} (over total diff budget)"); continue; }

            budget -= rendered;
            included.Add(diff);
        }

        // Present files to the model in path order.
        included.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        return (included, skipped);
    }
}
