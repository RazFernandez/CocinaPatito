namespace MichiPey.Domain.Common;

/// <summary>
/// Money rules shared by the whole backend: amounts are <see cref="decimal"/> with at most two decimals
/// (stored as <c>numeric(14,2)</c>) and the only supported currency is MXN.
/// </summary>
/// <example>
/// <code>
/// Money.EnsureValidAmount(150.50m); // ok
/// Money.EnsureValidAmount(10.005m); // throws DomainException INVALID_AMOUNT
/// </code>
/// </example>
public static class Money
{
    /// <summary>ISO 4217 code of the Mexican peso, the only currency CoDi supports.</summary>
    public const string Mxn = "MXN";

    /// <summary>Largest amount that fits in <c>numeric(14,2)</c>.</summary>
    public const decimal MaxAmount = 999_999_999_999.99m;

    /// <summary>One cent.</summary>
    public const decimal Cent = 0.01m;

    /// <summary>True when the amount is positive, fits in numeric(14,2) and has at most two decimals.</summary>
    /// <param name="amount">Amount to check.</param>
    public static bool IsValidAmount(decimal amount) =>
        amount > 0m && amount <= MaxAmount && decimal.Round(amount, 2) == amount;

    /// <summary>Throws <see cref="DomainException"/> (<c>INVALID_AMOUNT</c>) when <see cref="IsValidAmount"/> is false.</summary>
    /// <param name="amount">Amount to check.</param>
    /// <returns>The same amount, normalised to scale 2.</returns>
    public static decimal EnsureValidAmount(decimal amount)
    {
        if (!IsValidAmount(amount))
        {
            throw new DomainException(DomainErrors.InvalidAmount, "Amounts must be positive, with at most two decimals.");
        }

        return decimal.Round(amount, 2);
    }

    /// <summary>Throws <see cref="DomainException"/> (<c>UNSUPPORTED_CURRENCY</c>) unless the code is MXN.</summary>
    /// <param name="currencyCode">ISO 4217 code.</param>
    /// <returns>The normalised code (<c>MXN</c>).</returns>
    public static string EnsureSupportedCurrency(string? currencyCode)
    {
        if (!string.Equals(currencyCode?.Trim(), Mxn, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException(DomainErrors.UnsupportedCurrency, "Only MXN is supported by CoDi.");
        }

        return Mxn;
    }
}
