using Anthropic;
using ReviewBot;
using ReviewBot.GitHub;
using ReviewBot.Reviews;
using ReviewBot.Webhooks;

var builder = WebApplication.CreateBuilder(args);

// Local dry run: `dotnet run -- review-diff changes.diff` (no GitHub needed).
if (args is ["review-diff", var diffPath, ..])
    return await LocalReview.RunAsync(diffPath, builder.Configuration);

builder.Services.AddOptions<GitHubOptions>()
    .Bind(builder.Configuration.GetSection(GitHubOptions.Section))
    .Validate(o => !string.IsNullOrWhiteSpace(o.WebhookSecret), "GitHub:WebhookSecret is required.")
    .Validate(o => o.UsesApp || !string.IsNullOrWhiteSpace(o.Token),
        "Configure GitHub:Token, or GitHub:AppId plus GitHub:PrivateKey / GitHub:PrivateKeyPath.")
    .ValidateOnStart();

builder.Services.AddOptions<ReviewOptions>()
    .Bind(builder.Configuration.GetSection(ReviewOptions.Section))
    .Validate(o => o.MaxComments > 0 && o.MaxDiffCharacters > 0 && o.MaxOutputTokens > 0, "Review limits must be positive.")
    .ValidateOnStart();

builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddHttpClient(GitHubApi.HttpClientName, (sp, client) =>
{
    var baseUrl = builder.Configuration[$"{GitHubOptions.Section}:{nameof(GitHubOptions.ApiBaseUrl)}"] ?? "https://api.github.com";
    client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
    client.DefaultRequestHeaders.UserAgent.ParseAdd("claude-review-bot/1.0");
    client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
    client.Timeout = TimeSpan.FromSeconds(60);
});

builder.Services.AddSingleton<IGitHubTokenProvider, GitHubTokenProvider>();
builder.Services.AddSingleton<IGitHubApi, GitHubApi>();

// Reads ANTHROPIC_API_KEY (or an `ant auth login` profile) from the environment.
builder.Services.AddSingleton(_ => new AnthropicClient());
builder.Services.AddSingleton<IReviewer, ClaudeReviewer>();

builder.Services.AddSingleton<ReviewQueue>();
builder.Services.AddScoped<ReviewService>();
builder.Services.AddHostedService<ReviewWorker>();

var app = builder.Build();

app.MapGet("/", () => "Claude review bot is running. POST GitHub webhooks to /api/github/webhook.");
app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));
app.MapGitHubWebhook();

await app.RunAsync();
return 0;

public partial class Program;
