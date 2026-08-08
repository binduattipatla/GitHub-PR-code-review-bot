using System.Text;
using System.Text.RegularExpressions;

namespace ReviewBot.Diff;

public enum DiffLineKind { Context, Added, Removed }

/// <param name="NewLine">Line number in the new (head) file; null for removed lines.</param>
/// <param name="OldLine">Line number in the old (base) file; null for added lines.</param>
public sealed record DiffLine(DiffLineKind Kind, int? OldLine, int? NewLine, string Text);

public sealed record DiffHunk(string Header, IReadOnlyList<DiffLine> Lines);

public sealed class FileDiff
{
    public required string Path { get; init; }
    public required string Status { get; init; }
    public string? PreviousPath { get; init; }
    public required IReadOnlyList<DiffHunk> Hunks { get; init; }

    /// <summary>New-file line numbers that appear in the diff (added or context) – the lines GitHub accepts RIGHT-side comments on.</summary>
    public IReadOnlySet<int> CommentableLines { get; init; } = new HashSet<int>();

    public int AddedLines => Hunks.Sum(h => h.Lines.Count(l => l.Kind == DiffLineKind.Added));
    public int RemovedLines => Hunks.Sum(h => h.Lines.Count(l => l.Kind == DiffLineKind.Removed));
}

public static partial class DiffParser
{
    [GeneratedRegex(@"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@")]
    private static partial Regex HunkHeader();

    /// <summary>Parses the unified-diff `patch` field GitHub returns for each file of a pull request.</summary>
    public static FileDiff Parse(string path, string status, string? patch, string? previousPath = null)
    {
        var hunks = new List<DiffHunk>();
        var commentable = new HashSet<int>();

        if (!string.IsNullOrEmpty(patch))
        {
            List<DiffLine>? current = null;
            string? header = null;
            int oldLine = 0, newLine = 0;

            var rawLines = patch.Split('\n');
            var count = patch.EndsWith('\n') ? rawLines.Length - 1 : rawLines.Length;

            for (var i = 0; i < count; i++)
            {
                var raw = rawLines[i];
                var line = raw.EndsWith('\r') ? raw[..^1] : raw;
                var match = HunkHeader().Match(line);
                if (match.Success)
                {
                    if (current is not null) hunks.Add(new DiffHunk(header!, current));
                    header = line;
                    current = [];
                    oldLine = int.Parse(match.Groups[1].Value);
                    newLine = int.Parse(match.Groups[3].Value);
                    continue;
                }

                if (current is null) continue;

                if (line.StartsWith('\\')) continue; // "\ No newline at end of file"

                var marker = line.Length > 0 ? line[0] : ' ';
                var text = line.Length > 0 ? line[1..] : "";
                switch (marker)
                {
                    case '+':
                        current.Add(new DiffLine(DiffLineKind.Added, null, newLine, text));
                        commentable.Add(newLine++);
                        break;
                    case '-':
                        current.Add(new DiffLine(DiffLineKind.Removed, oldLine++, null, text));
                        break;
                    default:
                        current.Add(new DiffLine(DiffLineKind.Context, oldLine++, newLine, text));
                        commentable.Add(newLine++);
                        break;
                }
            }

            if (current is not null) hunks.Add(new DiffHunk(header!, current));
        }

        return new FileDiff
        {
            Path = path,
            Status = status,
            PreviousPath = previousPath,
            Hunks = hunks,
            CommentableLines = commentable,
        };
    }

    /// <summary>
    /// Renders a file's diff with explicit new-file line numbers so the model can cite exact lines:
    /// <code>
    ///   42 + added line
    ///   43   context line
    ///      - removed line
    /// </code>
    /// </summary>
    public static string Render(FileDiff file)
    {
        var sb = new StringBuilder();
        sb.Append("<file path=\"").Append(file.Path).Append("\" status=\"").Append(file.Status).Append('"');
        if (file.PreviousPath is not null) sb.Append(" previous_path=\"").Append(file.PreviousPath).Append('"');
        sb.AppendLine(">");

        foreach (var hunk in file.Hunks)
        {
            sb.AppendLine(hunk.Header);
            foreach (var l in hunk.Lines)
            {
                var number = l.NewLine?.ToString() ?? "";
                var marker = l.Kind switch { DiffLineKind.Added => '+', DiffLineKind.Removed => '-', _ => ' ' };
                sb.Append(number.PadLeft(6)).Append(' ').Append(marker).Append(' ').AppendLine(l.Text);
            }
        }

        sb.AppendLine("</file>");
        return sb.ToString();
    }
}
