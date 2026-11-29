namespace MichiPey.Domain.CodiQr;

/// <summary>
/// The four configurable QR times (D15, D17). Defaults are the agreed values; they can be changed in
/// configuration (section <c>MichiPey:Qr</c>) without touching code.
/// </summary>
/// <example>
/// <code>
/// var timings = QrTimings.Default;   // 20 min, 5 min, 60 s, 15 s
/// timings.Validate();
/// </code>
/// </example>
public sealed record QrTimings
{
    /// <summary>Pey rejects expirations under 360 seconds.</summary>
    public static readonly TimeSpan PeyMinimumLifetime = TimeSpan.FromSeconds(360);

    /// <summary>The agreed values.</summary>
    public static QrTimings Default { get; } = new();

    /// <summary>QR life, sent to Pey as <c>expiration</c> and used by the backend (default 20 min).</summary>
    public TimeSpan Lifetime { get; init; } = TimeSpan.FromMinutes(20);

    /// <summary>After expiry, how long the Worker keeps asking Pey (default 5 min, same as the webhook tolerance).</summary>
    public TimeSpan LateNoticeWindow { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>How often the Worker asks Pey about a watched QR (default 60 s).</summary>
    public TimeSpan CheckInterval { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Minimum time between two QRs of the same person (default 15 s, D17).</summary>
    public TimeSpan MinReissueInterval { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Lifetime in whole seconds, as Pey expects it.</summary>
    public int LifetimeSeconds => (int)Lifetime.TotalSeconds;

    /// <summary>Throws when a value is out of range.</summary>
    /// <exception cref="InvalidOperationException">Invalid configuration.</exception>
    public void Validate()
    {
        if (Lifetime < PeyMinimumLifetime || Lifetime > TimeSpan.FromHours(24) || Lifetime.Milliseconds != 0)
        {
            throw new InvalidOperationException("Qr:Lifetime must be whole seconds between 6 minutes and 24 hours.");
        }

        if (LateNoticeWindow < TimeSpan.Zero || CheckInterval <= TimeSpan.Zero || MinReissueInterval < TimeSpan.Zero)
        {
            throw new InvalidOperationException("Qr:LateNoticeWindow, Qr:CheckInterval and Qr:MinReissueInterval must not be negative.");
        }
    }
}
