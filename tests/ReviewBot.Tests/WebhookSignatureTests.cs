using System.Text;
using ReviewBot.Webhooks;

namespace ReviewBot.Tests;

public class WebhookSignatureTests
{
    // Example from GitHub's "Validating webhook deliveries" docs.
    [Fact]
    public void Matches_GitHub_documented_example()
    {
        var body = Encoding.UTF8.GetBytes("Hello, World!");
        const string header = "sha256=757107ea0eb2509fc211221cce984b8a37570b6d7586c22c46f4379c8b043e17";
        Assert.True(WebhookSignature.IsValid(body, header, "It's a Secret to Everybody"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sha1=abc")]
    [InlineData("sha256=not-hex")]
    [InlineData("sha256=757107ea0eb2509fc211221cce984b8a37570b6d7586c22c46f4379c8b043e18")]
    public void Rejects_missing_or_wrong_signatures(string? header)
    {
        var body = Encoding.UTF8.GetBytes("Hello, World!");
        Assert.False(WebhookSignature.IsValid(body, header, "It's a Secret to Everybody"));
    }

    [Fact]
    public void Rejects_when_secret_not_configured()
    {
        var body = Encoding.UTF8.GetBytes("{}");
        Assert.False(WebhookSignature.IsValid(body, WebhookSignature.Compute(body, ""), ""));
    }
}
