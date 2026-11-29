namespace MichiPey.Domain.CodiQr;

/// <summary>
/// D17: a person can only receive a new QR if at least <see cref="QrTimings.MinReissueInterval"/> passed
/// since their previous QR was issued. Other people of the same bill are not affected.
/// </summary>
/// <example>
/// <code>
/// QrIssuePolicy.RemainingWait(issuedAt: t, now: t.AddSeconds(10), TimeSpan.FromSeconds(15)); // 00:00:05
/// QrIssuePolicy.RemainingWait(null, now, TimeSpan.FromSeconds(15));                         // 00:00:00
/// </code>
/// </example>
public static class QrIssuePolicy
{
    /// <summary>Time left before a new QR can be issued; <see cref="TimeSpan.Zero"/> when allowed now.</summary>
    /// <param name="previousIssuedAt">Issue time of the person's latest QR, or null if none.</param>
    /// <param name="now">Current time.</param>
    /// <param name="minInterval">Minimum interval.</param>
    public static TimeSpan RemainingWait(DateTimeOffset? previousIssuedAt, DateTimeOffset now, TimeSpan minInterval)
    {
        if (previousIssuedAt is null)
        {
            return TimeSpan.Zero;
        }

        var remaining = previousIssuedAt.Value + minInterval - now;
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    /// <summary>Whole seconds to tell the client (rounded up, at least 1 when waiting).</summary>
    /// <param name="remaining">Result of <see cref="RemainingWait"/>.</param>
    public static int RetryAfterSeconds(TimeSpan remaining) =>
        remaining <= TimeSpan.Zero ? 0 : (int)Math.Ceiling(remaining.TotalSeconds);
}
