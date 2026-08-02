using System.Security.Cryptography;
using System.Text;

namespace ReviewBot.Webhooks;

public static class WebhookSignature
{
    private const string Prefix = "sha256=";

    /// <summary>Verifies GitHub's X-Hub-Signature-256 header (HMAC-SHA256 of the raw body) in constant time.</summary>
    public static bool IsValid(ReadOnlySpan<byte> body, string? signatureHeader, string secret)
    {
        if (string.IsNullOrEmpty(secret) || string.IsNullOrEmpty(signatureHeader)) return false;
        if (!signatureHeader.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return false;

        byte[] expected;
        try
        {
            expected = Convert.FromHexString(signatureHeader.AsSpan(Prefix.Length));
        }
        catch (FormatException)
        {
            return false;
        }

        Span<byte> actual = stackalloc byte[HMACSHA256.HashSizeInBytes];
        HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body, actual);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    public static string Compute(ReadOnlySpan<byte> body, string secret) =>
        Prefix + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));
}
