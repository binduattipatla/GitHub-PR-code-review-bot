using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ReviewBot.Reviews;
using ReviewBot.Webhooks;

namespace ReviewBot.Tests;

public class WebhookEndpointTests : IClassFixture<WebhookEndpointTests.Factory>
{
    private const string Secret = "test-secret";
    private readonly Factory _factory;

    public WebhookEndpointTests(Factory factory) => _factory = factory;

    public sealed class Factory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("GitHub:WebhookSecret", Secret);
            builder.UseSetting("GitHub:Token", "ghp_test");
            builder.UseSetting("ANTHROPIC_API_KEY", "test");
            builder.ConfigureServices(services =>
            {
                // Keep jobs in the queue so tests can inspect them instead of calling GitHub/Claude.
                var worker = services.Single(d => d.ImplementationType == typeof(ReviewWorker));
                services.Remove(worker);
            });
        }
    }

    private static string Payload(int number, string sha = "sha1", string action = "opened", bool draft = false) =>
        JsonSerializer.Serialize(new
        {
            action,
            number,
            pull_request = new
            {
                title = "Fix things",
                body = "desc",
                draft,
                state = "open",
                head = new { sha, @ref = "feature" },
                @base = new { sha = "base", @ref = "main" },
            },
            repository = new { name = "repo", full_name = "octo/repo", owner = new { login = "octo" } },
            installation = new { id = 42 },
        });

    private async Task<HttpResponseMessage> Send(string payload, string eventName = "pull_request", string? signature = null)
    {
        var bytes = Encoding.UTF8.GetBytes(payload);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/github/webhook")
        {
            Content = new ByteArrayContent(bytes),
        };
        request.Content.Headers.ContentType = new("application/json");
        request.Headers.Add("X-GitHub-Event", eventName);
        request.Headers.Add("X-GitHub-Delivery", Guid.NewGuid().ToString());
        request.Headers.Add("X-Hub-Signature-256", signature ?? WebhookSignature.Compute(bytes, Secret));
        return await _factory.CreateClient().SendAsync(request);
    }

    [Fact]
    public async Task Rejects_bad_signature()
    {
        var response = await Send(Payload(1), signature: "sha256=" + new string('0', 64));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Answers_ping()
    {
        var response = await Send("{\"zen\":\"hi\"}", eventName: "ping");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("pong", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Queues_opened_pull_request_once_per_head_sha()
    {
        var first = await Send(Payload(101, "deadbeef"));
        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Contains("queued", await first.Content.ReadAsStringAsync());

        var duplicate = await Send(Payload(101, "deadbeef", action: "synchronize"));
        Assert.Contains("duplicate", await duplicate.Content.ReadAsStringAsync());

        var queue = _factory.Services.GetRequiredService<ReviewQueue>();
        Assert.True(queue.Reader.TryRead(out var job));
        Assert.Equal(("octo", "repo", 101, "deadbeef", 42L), (job.Owner, job.Repo, job.Number, job.HeadSha, job.InstallationId));
    }

    [Theory]
    [InlineData("closed", false)]
    [InlineData("labeled", false)]
    [InlineData("opened", true)]
    public async Task Ignores_irrelevant_actions_and_drafts(string action, bool draft)
    {
        var response = await Send(Payload(200, action: action, draft: draft));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("ignored", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Ignores_other_events()
    {
        var response = await Send("{}", eventName: "issues");
        Assert.Contains("ignored", await response.Content.ReadAsStringAsync());
    }
}
