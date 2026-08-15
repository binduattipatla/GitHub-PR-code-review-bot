using System.Text.Json.Serialization;

namespace ReviewBot.Reviews;

/// <summary>The structured review Claude returns (shape enforced by a JSON schema on the request).</summary>
public sealed record ModelReview(
    [property: JsonPropertyName("summary")] string Summary,
    [property: JsonPropertyName("comments")] IReadOnlyList<ModelComment> Comments);

public sealed record ModelComment(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("start_line")] int? StartLine,
    [property: JsonPropertyName("line")] int Line,
    [property: JsonPropertyName("severity")] string Severity,
    [property: JsonPropertyName("body")] string Body,
    [property: JsonPropertyName("suggestion")] string? Suggestion);

public static class ModelReviewSchema
{
    /// <summary>JSON schema for structured outputs. Every property is required and additionalProperties is false, as structured outputs expect.</summary>
    public const string Json = """
    {
      "type": "object",
      "additionalProperties": false,
      "required": ["summary", "comments"],
      "properties": {
        "summary": {
          "type": "string",
          "description": "Markdown overview of the change and the most important findings. 2-8 sentences or a short bullet list."
        },
        "comments": {
          "type": "array",
          "items": {
            "type": "object",
            "additionalProperties": false,
            "required": ["path", "start_line", "line", "severity", "body", "suggestion"],
            "properties": {
              "path": { "type": "string", "description": "File path exactly as given in the <file path=...> tag." },
              "start_line": { "type": ["integer", "null"], "description": "First line of a multi-line range, or null for a single line." },
              "line": { "type": "integer", "description": "New-file line number shown in the left column of the diff (last line of the range)." },
              "severity": { "type": "string", "enum": ["critical", "major", "minor", "nit"] },
              "body": { "type": "string", "description": "Markdown explanation: what is wrong, why it matters, how to fix it." },
              "suggestion": { "type": ["string", "null"], "description": "Exact replacement code for lines start_line..line (or line), or null. No code fences." }
            }
          }
        }
      }
    }
    """;
}
