using System.Text.RegularExpressions;
using Anthropic;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using ReviewBot.GitHub;
using ReviewBot.Reviews;

namespace ReviewBot;

/// <summary>
/// `dotnet run -- review-diff changes.diff` reviews a local `git diff` with Claude and prints the result,
/// without GitHub. Useful to try prompts and settings before wiring up the webhook.
/// </summary>
public static partial class LocalReview
{
    [GeneratedRegex(@"^diff --git a/(.+?) b/(.+)$")]
    private static partial Regex DiffHeader();

    public static async Task<int> RunAsync(string diffPath, IConfiguration configuration)
    {
        var options = configuration.GetSection(ReviewOptions.Section).Get<ReviewOptions>() ?? new ReviewOptions();
        var files = SplitGitDiff(await File.ReadAllTextAsync(diffPath));
        var (included, skipped) = ReviewService.SelectFiles(files, options);
        if (included.Count == 0)
        {
            Console.Error.WriteLine("No reviewable files in the diff.");
            return 1;
        }

        Console.Error.WriteLine($"Reviewing {included.Count} file(s) with {options.Model}...");
        var reviewer = new ClaudeReviewer(new AnthropicClient(), Options.Create(options), NullLogger<ClaudeReviewer>.Instance);
        var review = await reviewer.ReviewAsync(
            ReviewPrompt.System(options),
            ReviewPrompt.User("local/diff", Path.GetFileName(diffPath), null, included, skipped),
            CancellationToken.None);

        var composed = ReviewComposer.Compose(review, included, skipped, options.Model, options.MaxComments);
        Console.WriteLine(composed.Body);
        foreach (var c in composed.Comments)
        {
            var range = c.StartLine is int s ? $"{s}-{c.Line}" : c.Line.ToString();
            Console.WriteLine($"\n--- {c.Path}:{range}\n{c.Body}");
        }

        Console.Error.WriteLine($"\n{composed.Comments.Count} inline comment(s), {composed.Unanchored.Count} moved to the summary.");
        return 0;
    }

    /// <summary>Splits a multi-file `git diff` into GitHub-style per-file patches.</summary>
    public static List<PullRequestFile> SplitGitDiff(string diff)
    {
        var files = new List<PullRequestFile>();
        string? oldPath = null, newPath = null, status = null;
        var patch = new List<string>();
        var inHunks = false;

        void Flush()
        {
            if (newPath is null) return;
            var text = patch.Count > 0 ? string.Join('\n', patch) : null;
            files.Add(new PullRequestFile(newPath, status ?? "modified",
                patch.Count(l => l.StartsWith('+')), patch.Count(l => l.StartsWith('-')),
                text, oldPath != newPath ? oldPath : null));
        }

        foreach (var raw in diff.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var header = DiffHeader().Match(line);
            if (header.Success)
            {
                Flush();
                (oldPath, newPath, status, inHunks) = (header.Groups[1].Value, header.Groups[2].Value, null, false);
                patch.Clear();
                if (oldPath != newPath) status = "renamed";
                continue;
            }

            if (!inHunks)
            {
                if (line.StartsWith("new file mode")) status = "added";
                else if (line.StartsWith("deleted file mode")) status = "removed";
                else if (line.StartsWith("@@")) inHunks = true;
                else continue;
            }

            if (inHunks) patch.Add(line);
        }

        Flush();
        return files;
    }
}
