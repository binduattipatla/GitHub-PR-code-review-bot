using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace ReviewBot.GitHub;

public sealed record PullRequestFile(
    [property: JsonPropertyName("filename")] string Filename,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("additions")] int Additions,
    [property: JsonPropertyName("deletions")] int Deletions,
    [property: JsonPropertyName("patch")] string? Patch,
    [property: JsonPropertyName("previous_filename")] string? PreviousFilename);

public sealed record ReviewCommentRequest(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("line")] int Line,
    [property: JsonPropertyName("side")] string Side,
    [property: JsonPropertyName("body")] string Body,
    [property: JsonPropertyName("start_line"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? StartLine = null,
    [property: JsonPropertyName("start_side"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StartSide = null);

public sealed record CreateReviewRequest(
    [property: JsonPropertyName("commit_id")] string CommitId,
    [property: JsonPropertyName("body")] string Body,
    [property: JsonPropertyName("event")] string Event,
    [property: JsonPropertyName("comments")] IReadOnlyList<ReviewCommentRequest> Comments);

public sealed class GitHubApiException(HttpStatusCode status, string message) : Exception(message)
{
    public HttpStatusCode StatusCode { get; } = status;
}

public interface IGitHubApi
{
    Task<IReadOnlyList<PullRequestFile>> GetPullRequestFilesAsync(string owner, string repo, int number, long? installationId, CancellationToken ct);
    Task<string> GetPullRequestHeadShaAsync(string owner, string repo, int number, long? installationId, CancellationToken ct);
    Task CreateReviewAsync(string owner, string repo, int number, CreateReviewRequest review, long? installationId, CancellationToken ct);
}

public sealed class GitHubApi(IHttpClientFactory httpClientFactory, IGitHubTokenProvider tokens) : IGitHubApi
{
    public const string HttpClientName = "github";

    // GitHub returns at most 3000 files for a pull request (30 pages of 100).
    private const int MaxPages = 30;

    public async Task<IReadOnlyList<PullRequestFile>> GetPullRequestFilesAsync(
        string owner, string repo, int number, long? installationId, CancellationToken ct)
    {
        var files = new List<PullRequestFile>();
        for (var page = 1; page <= MaxPages; page++)
        {
            using var response = await SendAsync(HttpMethod.Get,
                $"repos/{owner}/{repo}/pulls/{number}/files?per_page=100&page={page}", null, installationId, ct);
            var batch = await response.Content.ReadFromJsonAsync<List<PullRequestFile>>(ct) ?? [];
            files.AddRange(batch);
            if (batch.Count < 100) break;
        }
        return files;
    }

    public async Task<string> GetPullRequestHeadShaAsync(string owner, string repo, int number, long? installationId, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, $"repos/{owner}/{repo}/pulls/{number}", null, installationId, ct);
        var pr = await response.Content.ReadFromJsonAsync<PullRequestHead>(ct);
        return pr?.Head.Sha ?? "";
    }

    public async Task CreateReviewAsync(string owner, string repo, int number, CreateReviewRequest review, long? installationId, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Post, $"repos/{owner}/{repo}/pulls/{number}/reviews",
            JsonContent.Create(review), installationId, ct);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, HttpContent? content, long? installationId, CancellationToken ct)
    {
        var token = await tokens.GetTokenAsync(installationId, ct);
        using var request = new HttpRequestMessage(method, path) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var client = httpClientFactory.CreateClient(HttpClientName);
        var response = await client.SendAsync(request, ct);
        try
        {
            await EnsureSuccessAsync(response, ct);
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    internal static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        var body = await response.Content.ReadAsStringAsync(ct);
        if (body.Length > 2000) body = body[..2000];
        throw new GitHubApiException(response.StatusCode,
            $"GitHub API {(int)response.StatusCode} {response.ReasonPhrase} for {response.RequestMessage?.Method} {response.RequestMessage?.RequestUri}: {body}");
    }

    private sealed record PullRequestHead([property: JsonPropertyName("head")] HeadRef Head);
    private sealed record HeadRef([property: JsonPropertyName("sha")] string Sha);
}
