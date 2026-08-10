using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace ReviewBot.GitHub;

public interface IGitHubTokenProvider
{
    /// <summary>Returns a token usable against the REST API for the given App installation (ignored in PAT mode).</summary>
    Task<string> GetTokenAsync(long? installationId, CancellationToken ct);
}

/// <summary>
/// PAT mode: returns the configured token.
/// App mode: signs an RS256 JWT as the App and exchanges it for a cached installation access token.
/// </summary>
public sealed class GitHubTokenProvider(
    IOptions<GitHubOptions> options,
    IHttpClientFactory httpClientFactory,
    TimeProvider time) : IGitHubTokenProvider
{
    private readonly ConcurrentDictionary<long, (string Token, DateTimeOffset ExpiresAt)> _cache = new();
    private readonly SemaphoreSlim _lock = new(1, 1);

    public async Task<string> GetTokenAsync(long? installationId, CancellationToken ct)
    {
        var opts = options.Value;
        if (!opts.UsesApp)
        {
            if (string.IsNullOrWhiteSpace(opts.Token))
                throw new InvalidOperationException("Configure GitHub:Token, or GitHub:AppId plus GitHub:PrivateKey/PrivateKeyPath.");
            return opts.Token;
        }

        if (installationId is null)
            throw new InvalidOperationException("Webhook payload has no installation id; install the GitHub App on the repository.");

        var id = installationId.Value;
        if (TryCached(id, out var cached)) return cached;

        await _lock.WaitAsync(ct);
        try
        {
            if (TryCached(id, out cached)) return cached;

            using var request = new HttpRequestMessage(HttpMethod.Post, $"app/installations/{id}/access_tokens");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateAppJwt(opts));

            var client = httpClientFactory.CreateClient(GitHubApi.HttpClientName);
            using var response = await client.SendAsync(request, ct);
            await GitHubApi.EnsureSuccessAsync(response, ct);

            var body = await response.Content.ReadFromJsonAsync<InstallationToken>(ct)
                       ?? throw new InvalidOperationException("Empty installation token response.");
            _cache[id] = (body.Token, body.ExpiresAt);
            return body.Token;
        }
        finally
        {
            _lock.Release();
        }
    }

    private bool TryCached(long id, out string token)
    {
        if (_cache.TryGetValue(id, out var entry) && entry.ExpiresAt - time.GetUtcNow() > TimeSpan.FromMinutes(5))
        {
            token = entry.Token;
            return true;
        }
        token = "";
        return false;
    }

    internal string CreateAppJwt(GitHubOptions opts)
    {
        var pem = !string.IsNullOrWhiteSpace(opts.PrivateKey)
            ? opts.PrivateKey.Replace("\\n", "\n")
            : File.ReadAllText(opts.PrivateKeyPath!);

        var now = time.GetUtcNow().ToUnixTimeSeconds();
        var header = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT" }));
        // iat is backdated 60s for clock drift; GitHub caps exp at 10 minutes.
        var payload = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new { iat = now - 60, exp = now + 540, iss = opts.AppId!.Value.ToString() }));
        var signingInput = $"{header}.{payload}";

        using var rsa = RSA.Create();
        rsa.ImportFromPem(pem);
        var signature = rsa.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{signingInput}.{Base64Url(signature)}";
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed record InstallationToken(
        [property: JsonPropertyName("token")] string Token,
        [property: JsonPropertyName("expires_at")] DateTimeOffset ExpiresAt);
}
