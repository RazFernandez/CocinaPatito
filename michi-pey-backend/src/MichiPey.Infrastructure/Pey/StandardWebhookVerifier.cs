using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace MichiPey.Infrastructure.Pey;

/// <summary>Result of a webhook signature check.</summary>
public enum WebhookVerification
{
    /// <summary>Signature and timestamp are valid.</summary>
    Valid = 1,

    /// <summary>A header is missing or malformed.</summary>
    MissingHeaders = 2,

    /// <summary>Timestamp older or newer than the tolerance (replay protection, D7).</summary>
    TimestampOutOfRange = 3,

    /// <summary>No signature matches.</summary>
    InvalidSignature = 4,

    /// <summary>The webhook secret is not configured.</summary>
    NotConfigured = 5,
}

/// <summary>
/// Verifies Pey's webhooks with the Standard Webhooks scheme (https://www.standardwebhooks.com):
/// <c>base64(HMAC-SHA256(secret, "{webhook-id}.{webhook-timestamp}.{body}"))</c> compared in constant time
/// with every <c>v1,…</c> entry of <c>webhook-signature</c>, and a timestamp within ±5 minutes.
/// </summary>
/// <example>
/// <code>
/// var result = verifier.Verify(id, timestamp, signatureHeader, rawBody, DateTimeOffset.UtcNow);
/// if (result != WebhookVerification.Valid) return Results.Unauthorized();
/// </code>
/// </example>
public sealed class StandardWebhookVerifier(IOptions<PeyOptions> options)
{
    private const string SecretPrefix = "whsec_";

    /// <summary>Checks the three headers against the raw body.</summary>
    /// <param name="messageId">Header <c>webhook-id</c>.</param>
    /// <param name="timestamp">Header <c>webhook-timestamp</c> (Unix seconds).</param>
    /// <param name="signatureHeader">Header <c>webhook-signature</c>.</param>
    /// <param name="body">Raw request body, exactly as received.</param>
    /// <param name="now">Current time.</param>
    public WebhookVerification Verify(string? messageId, string? timestamp, string? signatureHeader, string body, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(body);
        var secret = options.Value.WebhookSecret;
        if (string.IsNullOrWhiteSpace(secret))
        {
            return WebhookVerification.NotConfigured;
        }

        if (string.IsNullOrWhiteSpace(messageId) || string.IsNullOrWhiteSpace(signatureHeader)
            || !long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var unixSeconds))
        {
            return WebhookVerification.MissingHeaders;
        }

        var sentAt = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        if ((now - sentAt).Duration() > options.Value.WebhookTolerance)
        {
            return WebhookVerification.TimestampOutOfRange;
        }

        byte[] key;
        try
        {
            key = Convert.FromBase64String(secret.StartsWith(SecretPrefix, StringComparison.Ordinal) ? secret[SecretPrefix.Length..] : secret);
        }
        catch (FormatException)
        {
            return WebhookVerification.NotConfigured;
        }

        var expected = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{messageId}.{timestamp}.{body}"));
        foreach (var entry in signatureHeader.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var comma = entry.IndexOf(',', StringComparison.Ordinal);
            if (comma <= 0 || entry[..comma] != "v1")
            {
                continue;
            }

            byte[] candidate;
            try
            {
                candidate = Convert.FromBase64String(entry[(comma + 1)..]);
            }
            catch (FormatException)
            {
                continue;
            }

            if (CryptographicOperations.FixedTimeEquals(candidate, expected))
            {
                return WebhookVerification.Valid;
            }
        }

        return WebhookVerification.InvalidSignature;
    }
}
