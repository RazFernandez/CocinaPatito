using MichiPey.Application.Abstractions;

namespace MichiPey.Application.Auth;

/// <summary>
/// Phone that is logging in. The app sends a random installation id (<c>X-Device-Id</c>, a UUID generated once
/// and kept in secure storage) and a readable label (<c>X-Device-Name</c>). No hardware id is used: Android hides
/// the MAC address since version 6 and Google Play forbids non-resettable identifiers.
/// </summary>
/// <param name="Key">
/// <c>device:&lt;uuid&gt;</c> when the app sent a valid installation id; otherwise <c>ip:&lt;address&gt;</c>, so a client
/// that omits the header is throttled by its address instead.
/// </param>
/// <param name="Label">
/// Model and system of the phone (at most 100 printable ASCII characters, for example "Samsung SM-A546E - Android 14"), or null.
/// HTTP headers only carry ASCII: the server rejects the whole request when a header has accents or symbols such as "·".
/// </param>
public sealed record DeviceInfo(string Key, string? Label)
{
    /// <summary>Longest accepted label.</summary>
    public const int MaxLabelLength = 100;

    /// <summary>Builds the device from the request headers.</summary>
    /// <param name="deviceId">Value of <c>X-Device-Id</c>.</param>
    /// <param name="deviceName">Value of <c>X-Device-Name</c>.</param>
    /// <param name="clientIp">Client address, used when the id is missing or not a UUID.</param>
    /// <returns>The device.</returns>
    /// <example><c>DeviceInfo.From("3f2c...", "Pixel 8 - Android 15", "203.0.113.9")</c> has key <c>device:3f2c...</c>.</example>
    public static DeviceInfo From(string? deviceId, string? deviceName, string? clientIp)
    {
        var key = Guid.TryParseExact(deviceId?.Trim(), "D", out var id) && id != Guid.Empty
            ? "device:" + id.ToString("D")
            : "ip:" + (string.IsNullOrWhiteSpace(clientIp) ? "unknown" : clientIp.Trim());
        var label = deviceName?.Trim();
        if (string.IsNullOrEmpty(label) || label.Length > MaxLabelLength || label.Any(c => c is < ' ' or > '~'))
        {
            label = null;
        }

        return new DeviceInfo(key, label);
    }
}

/// <summary>
/// When failed logins lock a phone (decided 10-dec-2026). A lock only stops <b>new</b> logins: sessions that are
/// already open keep working, and nothing is closed.
/// <list type="bullet">
/// <item>5 wrong passwords for one e-mail from one phone in 15 minutes: that phone waits 5 minutes for that e-mail.</item>
/// <item>20 wrong passwords for one e-mail from any phones in 15 minutes: new logins of that e-mail wait 5 minutes.
/// This second barrier exists because the installation id is chosen by the client, so a script could change it on
/// every attempt.</item>
/// </list>
/// Attempts made while locked are rejected before checking the password and are not counted, so the wait ends
/// 5 minutes after the last wrong password. E-mails that belong to no one are counted the same way, so a lock
/// reveals nothing about which e-mails exist.
/// </summary>
public static class LoginLockPolicy
{
    /// <summary>Window in which failures are counted.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    /// <summary>Wait after the last failure once a limit is reached.</summary>
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(5);

    /// <summary>Failures of one e-mail from one phone that lock that phone.</summary>
    public const int DeviceLimit = 5;

    /// <summary>Failures of one e-mail from any phone that pause its new logins.</summary>
    public const int EmailLimit = 20;

    /// <summary>End of the lock, or null when there is none.</summary>
    /// <param name="stats">Failures in the last <see cref="Window"/>.</param>
    /// <returns>Time until which new logins are rejected, or null.</returns>
    public static DateTimeOffset? LockedUntil(LoginFailureStats stats)
    {
        ArgumentNullException.ThrowIfNull(stats);
        DateTimeOffset? until = null;
        if (stats.DeviceFailures >= DeviceLimit && stats.DeviceLastFailure is { } deviceLast)
        {
            until = deviceLast + LockDuration;
        }

        if (stats.EmailFailures >= EmailLimit && stats.EmailLastFailure is { } emailLast && (until is null || emailLast + LockDuration > until))
        {
            until = emailLast + LockDuration;
        }

        return until;
    }

    /// <summary>Whole seconds to wait, at least 1 (value of <c>Retry-After</c>).</summary>
    /// <param name="until">End of the lock.</param>
    /// <param name="now">Current time.</param>
    public static int RetryAfterSeconds(DateTimeOffset until, DateTimeOffset now) =>
        Math.Max(1, (int)Math.Ceiling((until - now).TotalSeconds));
}
