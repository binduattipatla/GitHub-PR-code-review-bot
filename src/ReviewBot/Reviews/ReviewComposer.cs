using System.Text;
using ReviewBot.Diff;
using ReviewBot.GitHub;

namespace ReviewBot.Reviews;

public sealed record ComposedReview(string Body, IReadOnlyList<ReviewCommentRequest> Comments, IReadOnlyList<ModelComment> Unanchored);

/// <summary>
/// Turns Claude's review into a GitHub review request. Each comment is checked against the parsed diff:
/// GitHub rejects the whole review (422) if any comment points at a line outside the diff, so comments
/// that can't be anchored are moved into the review body instead of being dropped.
/// </summary>
public static class ReviewComposer
{
    public const string Marker = "<!-- claude-review-bot -->";
    private const int MaxBodyLength = 65_000;

    public static ComposedReview Compose(ModelReview review, IReadOnlyList<FileDiff> files, IReadOnlyList<string> skipped, string model, int maxComments)
    {
        var byPath = files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        var anchored = new List<ReviewCommentRequest>();
        var unanchored = new List<ModelComment>();

        foreach (var c in review.Comments.Where(c => !string.IsNullOrWhiteSpace(c.Body)).Take(maxComments))
        {
            var path = c.Path.TrimStart('/');
            if (!byPath.TryGetValue(path, out var file) || !file.CommentableLines.Contains(c.Line))
            {
                unanchored.Add(c);
                continue;
            }

            var rangeOk = c.StartLine is int start && start < c.Line && SameHunk(file, start, c.Line);
            var body = FormatBody(c, includeSuggestion: c.StartLine is null || rangeOk);
            anchored.Add(rangeOk
                ? new ReviewCommentRequest(path, c.Line, "RIGHT", body, c.StartLine, "RIGHT")
                : new ReviewCommentRequest(path, c.Line, "RIGHT", body));
        }

        return new ComposedReview(FormatReviewBody(review.Summary, unanchored, skipped, model), anchored, unanchored);
    }

    /// <summary>Body used when GitHub still rejects inline comments: everything goes into the top-level review.</summary>
    public static string FormatFallbackBody(ModelReview review, IReadOnlyList<string> skipped, string model, int maxComments) =>
        FormatReviewBody(review.Summary, review.Comments.Take(maxComments).ToList(), skipped, model);

    private static bool SameHunk(FileDiff file, int start, int end) =>
        file.Hunks.Any(h =>
        {
            var numbers = h.Lines.Where(l => l.NewLine is not null).Select(l => l.NewLine!.Value).ToList();
            return numbers.Contains(start) && numbers.Contains(end);
        });

    internal static string SeverityBadge(string severity) => severity.ToLowerInvariant() switch
    {
        "critical" => "🔴 **Critical**",
        "major" => "🟠 **Major**",
        "minor" => "🟡 **Minor**",
        _ => "⚪ **Nit**",
    };

    private static string FormatBody(ModelComment c, bool includeSuggestion)
    {
        var sb = new StringBuilder();
        sb.Append(SeverityBadge(c.Severity)).Append(": ").AppendLine(c.Body.Trim());
        if (includeSuggestion && !string.IsNullOrEmpty(c.Suggestion))
        {
            sb.AppendLine().AppendLine("```suggestion").AppendLine(c.Suggestion.TrimEnd('\n', '\r')).AppendLine("```");
        }
        return sb.ToString().TrimEnd();
    }

    private static string FormatReviewBody(string summary, IReadOnlyList<ModelComment> notes, IReadOnlyList<string> skipped, string model)
    {
        var sb = new StringBuilder();
        sb.AppendLine("## 🤖 Claude code review").AppendLine();
        sb.AppendLine(string.IsNullOrWhiteSpace(summary) ? "_No summary provided._" : summary.Trim());

        if (notes.Count > 0)
        {
            sb.AppendLine().AppendLine("### Additional notes");
            foreach (var n in notes)
            {
                var location = n.StartLine is int s && s < n.Line ? $"{n.Path}:{s}-{n.Line}" : $"{n.Path}:{n.Line}";
                sb.Append("- ").Append(SeverityBadge(n.Severity)).Append(" `").Append(location).Append("`: ")
                  .AppendLine(n.Body.Trim().ReplaceLineEndings(" "));
                if (!string.IsNullOrEmpty(n.Suggestion))
                    sb.AppendLine().AppendLine("  ```").AppendLine(Indent(n.Suggestion.TrimEnd(), "  ")).AppendLine("  ```");
            }
        }

        if (skipped.Count > 0)
        {
            sb.AppendLine().AppendLine("<details><summary>Files not reviewed (" + skipped.Count + ")</summary>").AppendLine();
            foreach (var s in skipped) sb.Append("- ").AppendLine(s);
            sb.AppendLine().AppendLine("</details>");
        }

        sb.AppendLine().Append("<sub>Automated review by ").Append(model).AppendLine(". It can be wrong; use your judgment.</sub>");
        sb.Append(Marker);

        var body = sb.ToString();
        return body.Length <= MaxBodyLength ? body : body[..MaxBodyLength] + "\n\n_(truncated)_\n" + Marker;
    }

    private static string Indent(string text, string prefix) =>
        string.Join('\n', text.Split('\n').Select(l => prefix + l.TrimEnd('\r')));
}
