using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using ReviewBot.GitHub;

namespace ReviewBot.Tests;

public class GitHubTokenProviderTests
{
    [Fact]
    public void App_jwt_is_rs256_signed_with_issuer_and_short_expiry()
    {
        using var rsa = RSA.Create(2048);
        var opts = new GitHubOptions { AppId = 12345, PrivateKey = rsa.ExportRSAPrivateKeyPem().Replace("\n", "\\n") };
        var provider = new GitHubTokenProvider(Options.Create(opts), null!, TimeProvider.System);

        var parts = provider.CreateAppJwt(opts).Split('.');
        Assert.Equal(3, parts.Length);

        using var header = JsonDocument.Parse(FromBase64Url(parts[0]));
        Assert.Equal("RS256", header.RootElement.GetProperty("alg").GetString());

        using var payload = JsonDocument.Parse(FromBase64Url(parts[1]));
        Assert.Equal("12345", payload.RootElement.GetProperty("iss").GetString());
        var lifetime = payload.RootElement.GetProperty("exp").GetInt64() - payload.RootElement.GetProperty("iat").GetInt64();
        Assert.InRange(lifetime, 1, 600);

        Assert.True(rsa.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), FromBase64Url(parts[2]),
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }

    [Fact]
    public async Task Pat_mode_returns_configured_token()
    {
        var provider = new GitHubTokenProvider(Options.Create(new GitHubOptions { Token = "ghp_x" }), null!, TimeProvider.System);
        Assert.Equal("ghp_x", await provider.GetTokenAsync(null, CancellationToken.None));
    }

    private static byte[] FromBase64Url(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }
}
