using System.Net.Mail;
using MichiPey.Domain.Common;

namespace MichiPey.Application.Auth;

/// <summary>
/// Validation of the data of a staff account, shared by registration and profile changes. Every rule raises
/// <see cref="DomainException"/> with a stable code, so the API answers 422 with that code.
/// </summary>
public static class StaffRules
{
    /// <summary>
    /// Version of the privacy notice and terms that the app shows before registering (LFPDPPP). The backend
    /// assigns it: the client cannot claim it accepted another version. Change it when the notice changes.
    /// </summary>
    public const string PrivacyNoticeVersion = "2026-11";

    /// <summary>Minimum password length (OWASP ASVS 6.2.1 asks for at least 8; we use 12).</summary>
    public const int MinPasswordLength = 12;

    /// <summary>Maximum password length; bounds the work of Argon2id per request.</summary>
    public const int MaxPasswordLength = 128;

    /// <summary>Maximum display name length, the same limit as a bill title.</summary>
    public const int MaxDisplayNameLength = 80;

    /// <summary>Maximum e-mail length (RFC 5321).</summary>
    public const int MaxEmailLength = 254;

    /// <summary>Trims and validates the display name.</summary>
    /// <param name="displayName">Raw value.</param>
    /// <returns>The trimmed name.</returns>
    /// <exception cref="DomainException"><c>INVALID_TEXT</c>: empty, longer than 80 characters or with control characters.</exception>
    public static string RequireDisplayName(string? displayName) => TextRules.Require(displayName, MaxDisplayNameLength, "display name");

    /// <summary>Trims, validates and lower-cases an e-mail address.</summary>
    /// <param name="email">Raw value.</param>
    /// <returns>The normalised address, e.g. <c>caja@cocinapatito.mx</c>.</returns>
    /// <exception cref="DomainException"><c>INVALID_EMAIL</c>: not a single plain address of at most 254 characters.</exception>
    /// <example><code>StaffRules.NormalizeEmail("  Caja@CocinaPatito.mx "); // "caja@cocinapatito.mx"</code></example>
    public static string NormalizeEmail(string? email)
    {
        var trimmed = email?.Trim() ?? string.Empty;
        var valid = trimmed.Length is > 0 and <= MaxEmailLength
            && !trimmed.Any(char.IsWhiteSpace)
            && MailAddress.TryCreate(trimmed, out var parsed)
            && parsed.Address == trimmed
            && parsed.Host.Contains('.', StringComparison.Ordinal);
        if (!valid)
        {
            throw new DomainException(DomainErrors.InvalidEmail, "The e-mail address is not valid.");
        }

        return trimmed.ToLowerInvariant();
    }

    /// <summary>Checks the password length policy.</summary>
    /// <param name="password">Password.</param>
    /// <exception cref="DomainException"><c>WEAK_PASSWORD</c>: shorter than 12 or longer than 128 characters.</exception>
    public static void RequirePassword(string? password)
    {
        if (password is null || password.Length < MinPasswordLength || password.Length > MaxPasswordLength)
        {
            throw new DomainException(
                DomainErrors.WeakPassword, $"The password needs {MinPasswordLength} to {MaxPasswordLength} characters.");
        }
    }
}
