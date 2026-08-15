using System.Text.Json;
using Anthropic;
using Anthropic.Models.Beta.Messages;
using Microsoft.Extensions.Options;

namespace ReviewBot.Reviews;

public interface IReviewer
{
    Task<ModelReview> ReviewAsync(string system, string user, CancellationToken ct);
}

public sealed class ReviewRefusedException(string message) : Exception(message);

public sealed class ClaudeReviewer(AnthropicClient client, IOptions<ReviewOptions> options, ILogger<ClaudeReviewer> logger) : IReviewer
{
    private static readonly Dictionary<string, JsonElement> Schema =
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(ModelReviewSchema.Json)!;

    public async Task<ModelReview> ReviewAsync(string system, string user, CancellationToken ct)
    {
        var opts = options.Value;

        var parameters = new MessageCreateParams
        {
            Model = opts.Model,
            MaxTokens = opts.MaxOutputTokens,
            System = system,
            Messages = [new BetaUserMessageParam { Content = user }],
            OutputConfig = new BetaOutputConfig
            {
                Effort = ParseEffort(opts.Effort),
                Format = new BetaJsonOutputFormat { Schema = Schema },
            },
            // If a safety classifier declines the request, let the API re-serve it on its recommended fallback model.
            Betas = ["server-side-fallback-2026-07-01"],
            Fallbacks = new Default(),
        };

        var response = await client.Beta.Messages.Create(parameters, ct);

        logger.LogInformation("Claude review done: model={Model} stop={Stop} input_tokens={In} output_tokens={Out}",
            response.Model, response.StopReason, response.Usage.InputTokens, response.Usage.OutputTokens);

        if (response.StopReason == "refusal")
            throw new ReviewRefusedException($"Claude declined to review this change ({response.StopDetails?.Category}).");
        if (response.StopReason == "max_tokens")
            throw new InvalidOperationException("Review output hit the max_tokens limit; raise Review:MaxOutputTokens.");

        var text = string.Concat(response.Content
            .Select(b => b.TryPickText(out var t) ? t.Text : null)
            .Where(t => t is not null));

        return JsonSerializer.Deserialize<ModelReview>(text)
               ?? throw new InvalidOperationException("Claude returned an empty review.");
    }

    private static Effort ParseEffort(string value) => value.ToLowerInvariant() switch
    {
        "low" => Effort.Low,
        "medium" => Effort.Medium,
        "xhigh" => Effort.Xhigh,
        "max" => Effort.Max,
        _ => Effort.High,
    };
}
