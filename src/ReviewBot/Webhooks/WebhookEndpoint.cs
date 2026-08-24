using System.Text.Json;
using Microsoft.Extensions.Options;
using ReviewBot.Reviews;

namespace ReviewBot.Webhooks;

public static class WebhookEndpoint
{
    private static readonly HashSet<string> ReviewActions = ["opened", "reopened", "synchronize", "ready_for_review"];
    private const int MaxBodyBytes = 25 * 1024 * 1024; // GitHub caps payloads at 25 MB

    public static IEndpointRouteBuilder MapGitHubWebhook(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/github/webhook", HandleAsync);
        return app;
    }

    internal static async Task<IResult> HandleAsync(
        HttpRequest request,
        IOptions<GitHubOptions> github,
        IOptions<ReviewOptions> review,
        ReviewQueue queue,
        ILoggerFactory loggers,
        CancellationToken ct)
    {
        var logger = loggers.CreateLogger("ReviewBot.Webhook");

        if (request.ContentLength > MaxBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

        // The signature covers the raw bytes, so read them before any JSON parsing.
        using var buffer = new MemoryStream();
        await request.Body.CopyToAsync(buffer, ct);
        var body = buffer.ToArray();

        var signature = request.Headers["X-Hub-Signature-256"].ToString();
        if (!WebhookSignature.IsValid(body, signature, github.Value.WebhookSecret))
        {
            logger.LogWarning("Rejected webhook with missing or invalid signature");
            return Results.Unauthorized();
        }

        var eventName = request.Headers["X-GitHub-Event"].ToString();
        var delivery = request.Headers["X-GitHub-Delivery"].ToString();

        if (eventName == "ping") return Results.Ok(new { status = "pong" });
        if (eventName != "pull_request") return Ignored($"event '{eventName}'");

        PullRequestEvent? evt;
        try
        {
            evt = JsonSerializer.Deserialize<PullRequestEvent>(body);
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Malformed pull_request payload {Delivery}", delivery);
            return Results.BadRequest(new { error = "malformed payload" });
        }
        if (evt?.PullRequest is null || evt.Repository is null) return Results.BadRequest(new { error = "malformed payload" });

        if (!ReviewActions.Contains(evt.Action)) return Ignored($"action '{evt.Action}'");
        if (evt.PullRequest.State != "open") return Ignored("pull request is not open");
        if (evt.PullRequest.Draft && review.Value.SkipDraftPullRequests) return Ignored("draft pull request");

        var job = new ReviewJob(
            evt.Repository.Owner.Login,
            evt.Repository.Name,
            evt.Number,
            evt.PullRequest.Head.Sha,
            evt.PullRequest.Title,
            evt.PullRequest.Body,
            evt.Installation?.Id,
            delivery);

        if (!queue.TryEnqueue(job))
        {
            logger.LogInformation("Skipping {Job}: already queued or reviewed", job.Key);
            return Results.Accepted(value: new { status = "duplicate", job = job.Key });
        }

        logger.LogInformation("Queued review {Job} (delivery {Delivery}, action {Action})", job.Key, delivery, evt.Action);
        return Results.Accepted(value: new { status = "queued", job = job.Key });
    }

    private static IResult Ignored(string reason) => Results.Ok(new { status = "ignored", reason });
}
