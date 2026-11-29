using MichiPey.Domain.Common;

namespace MichiPey.Domain.Splitting;

/// <summary>
/// Computes and validates the share of each participant. Pure and deterministic: the same input
/// always produces the same shares, and the shares always add up exactly to the total.
/// </summary>
public static class SplitCalculator
{
    /// <summary>
    /// Equal split (D13): every participant gets <c>floor(total / n)</c> to the cent, and the leftover
    /// cents are given one by one starting at position 1.
    /// </summary>
    /// <param name="total">Bill total, positive, at most two decimals.</param>
    /// <param name="participantCount">Number of people, 1 to 20.</param>
    /// <returns>Shares ordered by position (index 0 is position 1).</returns>
    /// <exception cref="DomainException">Invalid total or count, or a share below the minimum of D12.</exception>
    /// <example>
    /// <code>
    /// SplitCalculator.Equal(100.00m, 3); // [33.34, 33.33, 33.33]
    /// SplitCalculator.Equal(100.02m, 4); // [25.01, 25.01, 25.00, 25.00]
    /// SplitCalculator.Equal(100.00m, 7); // throws SHARE_BELOW_MINIMUM (14.28 &lt; 20.00)
    /// </code>
    /// </example>
    public static IReadOnlyList<decimal> Equal(decimal total, int participantCount)
    {
        total = Money.EnsureValidAmount(total);
        EnsureCount(participantCount);

        var totalCents = (long)(total * 100m);
        var baseCents = totalCents / participantCount;
        var leftoverCents = totalCents % participantCount;

        var shares = new decimal[participantCount];
        for (var i = 0; i < participantCount; i++)
        {
            var cents = baseCents + (i < leftoverCents ? 1 : 0);
            shares[i] = cents / 100m;
        }

        EnsureMinimum(shares, participantCount);
        return shares;
    }

    /// <summary>
    /// Validates custom amounts: one per participant, each valid and at least the minimum of D12, and
    /// all of them adding up exactly to the total.
    /// </summary>
    /// <param name="total">Bill total.</param>
    /// <param name="shares">Amount per participant, ordered by position.</param>
    /// <returns>The shares normalised to two decimals.</returns>
    /// <exception cref="DomainException">Any rule fails.</exception>
    /// <example>
    /// <code>
    /// SplitCalculator.Custom(100m, [60m, 40m]); // ok
    /// SplitCalculator.Custom(100m, [60m, 30m]); // throws SHARES_DO_NOT_MATCH_TOTAL
    /// </code>
    /// </example>
    public static IReadOnlyList<decimal> Custom(decimal total, IReadOnlyList<decimal> shares)
    {
        ArgumentNullException.ThrowIfNull(shares);
        total = Money.EnsureValidAmount(total);
        EnsureCount(shares.Count);

        var normalised = shares.Select(Money.EnsureValidAmount).ToArray();
        EnsureMinimum(normalised, normalised.Length);

        if (normalised.Sum() != total)
        {
            throw new DomainException(DomainErrors.SharesDoNotMatchTotal, "Custom shares must add up exactly to the bill total.");
        }

        return normalised;
    }

    private static void EnsureCount(int participantCount)
    {
        if (!SplitPolicy.IsValidCount(participantCount))
        {
            throw new DomainException(DomainErrors.InvalidParticipantCount, "A bill has 1 to 20 participants.");
        }
    }

    private static void EnsureMinimum(IReadOnlyList<decimal> shares, int participantCount)
    {
        var minimum = SplitPolicy.MinimumShare(participantCount);
        if (shares.Any(share => share < minimum))
        {
            throw new DomainException(
                DomainErrors.ShareBelowMinimum,
                $"With {participantCount} participant(s) every share must be at least {minimum:0.00} MXN.");
        }
    }
}
