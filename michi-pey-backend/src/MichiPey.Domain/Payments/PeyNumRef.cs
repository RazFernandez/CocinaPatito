using System.Globalization;
using MichiPey.Domain.Common;

namespace MichiPey.Domain.Payments;

/// <summary>
/// Reference number sent to Pey as <c>numRef</c>: one to seven digits, stored left-padded to seven.
/// Informational for the payer's bank; it does not need to be unique.
/// </summary>
/// <example>
/// <code>
/// PeyNumRef.Parse("9423").Value;           // "0009423"
/// PeyNumRef.FromSequence(123456789).Value; // "3456789" (last seven digits)
/// </code>
/// </example>
public readonly record struct PeyNumRef
{
    /// <summary>Maximum number of digits accepted by Pey.</summary>
    public const int MaxDigits = 7;

    private const long Modulus = 10_000_000;

    private PeyNumRef(string value) => Value = value;

    /// <summary>Seven-digit reference, left-padded with zeros.</summary>
    public string Value { get; }

    /// <summary>Parses a reference of one to seven digits.</summary>
    /// <param name="raw">Digits.</param>
    /// <exception cref="DomainException"><c>INVALID_NUM_REF</c>.</exception>
    public static PeyNumRef Parse(string raw)
    {
        if (string.IsNullOrEmpty(raw) || raw.Length > MaxDigits || !raw.All(char.IsAsciiDigit))
        {
            throw new DomainException(DomainErrors.InvalidNumRef, "Pey reference number must be one to seven digits.");
        }

        return new PeyNumRef(raw.PadLeft(MaxDigits, '0'));
    }

    /// <summary>Builds a reference from a non-negative counter, keeping its last seven digits.</summary>
    /// <param name="sequence">Counter value, e.g. from a database sequence.</param>
    /// <exception cref="DomainException"><c>INVALID_NUM_REF</c> when negative.</exception>
    public static PeyNumRef FromSequence(long sequence)
    {
        if (sequence < 0)
        {
            throw new DomainException(DomainErrors.InvalidNumRef, "Pey reference sequence cannot be negative.");
        }

        return new PeyNumRef((sequence % Modulus).ToString("D7", CultureInfo.InvariantCulture));
    }

    /// <summary>Value without leading zeros, as sent to Pey (<c>^[0-9]{1,7}$</c>).</summary>
    public string ToPeyValue() => Value.TrimStart('0') is { Length: > 0 } trimmed ? trimmed : "0";

    /// <inheritdoc/>
    public override string ToString() => Value;
}
