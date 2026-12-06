namespace MichiPey.Domain.Common;

/// <summary>Normalisation of short free-text fields (titles, labels): trimmed, no control characters, bounded length.</summary>
public static class TextRules
{
    /// <summary>Trims the text and validates it.</summary>
    /// <param name="value">Raw text.</param>
    /// <param name="maxLength">Maximum length after trimming.</param>
    /// <param name="field">Field name used in the error message.</param>
    /// <returns>The trimmed text.</returns>
    /// <exception cref="DomainException">Empty, too long or containing control characters (<c>INVALID_TEXT</c>).</exception>
    /// <example><code>TextRules.Require("  Mesa 4 ", 80, "title"); // "Mesa 4"</code></example>
    public static string Require(string? value, int maxLength, string field)
    {
        var trimmed = value?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || trimmed.Length > maxLength || trimmed.Any(char.IsControl))
        {
            throw new DomainException(DomainErrors.InvalidText, $"The {field} must have 1 to {maxLength} printable characters.");
        }

        return trimmed;
    }
}
