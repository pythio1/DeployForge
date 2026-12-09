using System.Security.Cryptography;
using System.Text;

namespace DeployForge.Application.Webhooks;

public static class GitHubWebhookSignatureVerifier
{
    private const string Prefix = "sha256=";

    public static bool Verify(
        ReadOnlySpan<byte> payload,
        string signature,
        string secret)
    {
        if (string.IsNullOrWhiteSpace(signature) ||
            string.IsNullOrEmpty(secret) ||
            !signature.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        byte[] suppliedHash;

        try
        {
            suppliedHash = Convert.FromHexString(signature[Prefix.Length..]);
        }
        catch (FormatException)
        {
            return false;
        }

        if (suppliedHash.Length != 32)
            return false;

        var expectedHash = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(secret),
            payload);

        return CryptographicOperations.FixedTimeEquals(
            suppliedHash,
            expectedHash);
    }
}
