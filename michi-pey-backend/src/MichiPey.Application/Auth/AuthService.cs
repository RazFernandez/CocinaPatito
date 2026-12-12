using MichiPey.Application.Abstractions;
using MichiPey.Domain.Common;

namespace MichiPey.Application.Auth;

/// <summary>Session lifetimes (configuration section <c>MichiPey:Auth</c>).</summary>
public sealed class AuthOptions
{
    /// <summary>JWT access token lifetime (default 15 minutes).</summary>
    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Refresh token lifetime (default 7 days).</summary>
    public TimeSpan RefreshTokenLifetime { get; set; } = TimeSpan.FromDays(7);
}

/// <summary>Tokens returned after login or refresh.</summary>
/// <param name="AccessToken">JWT for the <c>Authorization: Bearer</c> header.</param>
/// <param name="AccessTokenExpiresAt">Access token expiry.</param>
/// <param name="RefreshToken">Opaque token to obtain a new pair; single use.</param>
/// <param name="RefreshTokenExpiresAt">Refresh token expiry.</param>
/// <param name="DisplayName">Name of the staff user.</param>
public sealed record SessionTokens(string AccessToken, DateTimeOffset AccessTokenExpiresAt, string RefreshToken, DateTimeOffset RefreshTokenExpiresAt, string DisplayName);

/// <summary>Outcome of a login.</summary>
public enum LoginOutcome
{
    /// <summary>Session opened; see <see cref="LoginResult.Tokens"/>.</summary>
    Succeeded,

    /// <summary>Wrong e-mail or password (same answer whether the user exists or not).</summary>
    InvalidCredentials,

    /// <summary>Too many wrong passwords (<see cref="LoginLockPolicy"/>); see <see cref="LoginResult.RetryAfterSeconds"/>.</summary>
    Locked,
}

/// <summary>Result of <see cref="AuthService.LoginAsync"/>.</summary>
/// <param name="Outcome">What happened.</param>
/// <param name="Tokens">Tokens when the login succeeded.</param>
/// <param name="RetryAfterSeconds">Seconds to wait when locked; 0 otherwise.</param>
public sealed record LoginResult(LoginOutcome Outcome, SessionTokens? Tokens, int RetryAfterSeconds);

/// <summary>
/// Login, refresh and logout of staff users. Registered as <b>scoped</b> (never singleton): every request
/// gets its own instance, unit of work and repositories.
/// Every login opens a session for that phone (<see cref="StaffSession"/>); refresh tokens rotate inside it.
/// Presenting a revoked refresh token is treated as theft and revokes every session of that user (OWASP A07).
/// Wrong passwords lock only the phone that typed them (<see cref="LoginLockPolicy"/>) and never close sessions.
/// </summary>
/// <param name="uow">Unit of work.</param>
/// <param name="users">Staff users.</param>
/// <param name="refreshTokens">Refresh tokens.</param>
/// <param name="sessions">Sessions per phone.</param>
/// <param name="failures">Failed logins.</param>
/// <param name="hasher">Password hasher.</param>
/// <param name="accessTokens">JWT issuer.</param>
/// <param name="tokenFactory">Refresh token factory.</param>
/// <param name="audit">Audit log.</param>
/// <param name="options">Lifetimes.</param>
/// <param name="clock">Clock.</param>
public sealed class AuthService(
    IUnitOfWork uow, IStaffUserRepository users, IRefreshTokenRepository refreshTokens, IStaffSessionRepository sessions,
    ILoginFailureRepository failures, IPasswordHasher hasher, IAccessTokenIssuer accessTokens, IRefreshTokenFactory tokenFactory,
    IAuditLog audit, AuthOptions options, TimeProvider clock)
{
    /// <summary>Checks the credentials and opens a session.</summary>
    /// <param name="email">E-mail.</param>
    /// <param name="password">Password.</param>
    /// <param name="device">Phone that is logging in.</param>
    /// <param name="clientIp">Client IP for the audit log.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>
    /// The tokens; <see cref="LoginOutcome.InvalidCredentials"/> for wrong credentials (same answer whether the user
    /// exists or not); or <see cref="LoginOutcome.Locked"/> after too many wrong passwords from this phone or for this e-mail.
    /// </returns>
    public async Task<LoginResult> LoginAsync(string email, string password, DeviceInfo device, string? clientIp, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(email);
        ArgumentNullException.ThrowIfNull(password);
        ArgumentNullException.ThrowIfNull(device);
        await uow.BeginAsync(cancellationToken);
        var now = clock.GetUtcNow();

        // Checked before the password, so a locked phone cannot keep guessing.
        var stats = await failures.GetStatsAsync(email, device.Key, now - LoginLockPolicy.Window, cancellationToken);
        if (LoginLockPolicy.LockedUntil(stats) is { } until && until > now)
        {
            await audit.WriteAsync(new AuditEntry(null, "LOGIN_LOCKED", "staff_user", null, clientIp), cancellationToken);
            await uow.CommitAsync(cancellationToken);
            return new LoginResult(LoginOutcome.Locked, null, LoginLockPolicy.RetryAfterSeconds(until, now));
        }

        var user = await users.FindByEmailAsync(email, cancellationToken);
        if (user is null || !user.IsActive)
        {
            hasher.VerifyDummy(password);
            await failures.AddAsync(email, device.Key, now, cancellationToken);
            await audit.WriteAsync(new AuditEntry(null, "LOGIN_FAILED", "staff_user", user?.Id, clientIp), cancellationToken);
            await uow.CommitAsync(cancellationToken);
            return new LoginResult(LoginOutcome.InvalidCredentials, null, 0);
        }

        if (!hasher.Verify(password, user.PasswordHash))
        {
            await failures.AddAsync(email, device.Key, now, cancellationToken);
            await audit.WriteAsync(new AuditEntry(user.Id, "LOGIN_FAILED", "staff_user", user.Id, clientIp), cancellationToken);
            await uow.CommitAsync(cancellationToken);
            return new LoginResult(LoginOutcome.InvalidCredentials, null, 0);
        }

        await failures.ClearAsync(email, device.Key, cancellationToken);

        // A new login on the same phone replaces the previous session of that phone; other phones are untouched.
        await sessions.RevokeDeviceAsync(user.Id, device.Key, now, cancellationToken);
        var session = new StaffSession(IdGenerator.New(clock), user.Id, device.Key, device.Label, now);
        await sessions.AddAsync(session, cancellationToken);
        var (tokens, _) = await CreateTokensAsync(user, session.Id, cancellationToken);
        await audit.WriteAsync(new AuditEntry(user.Id, "LOGIN_SUCCEEDED", "staff_user", user.Id, clientIp), cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return new LoginResult(LoginOutcome.Succeeded, tokens, 0);
    }

    /// <summary>Exchanges a refresh token for a new pair (rotation).</summary>
    /// <param name="refreshToken">Refresh token.</param>
    /// <param name="clientIp">Client IP for the audit log.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>New tokens, or null when the token is unknown, expired or revoked.</returns>
    public async Task<SessionTokens?> RefreshAsync(string refreshToken, string? clientIp, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(refreshToken);
        await uow.BeginAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var stored = await refreshTokens.GetByHashForUpdateAsync(tokenFactory.Hash(refreshToken), cancellationToken);
        if (stored is null)
        {
            await uow.RollbackAsync(cancellationToken);
            return null;
        }

        // A token closed by a logout or by a new login on the same phone is just no longer valid. Only a token
        // that was already rotated means two copies exist (theft): then every session of the user is closed.
        if (stored.RevokedAt is not null && stored.ReplacedById is null)
        {
            await uow.RollbackAsync(cancellationToken);
            return null;
        }

        if (stored.RevokedAt is not null)
        {
            await sessions.RevokeAllAsync(stored.StaffUserId, now, cancellationToken);
            await audit.WriteAsync(new AuditEntry(stored.StaffUserId, "REFRESH_TOKEN_REUSED", "staff_user", stored.StaffUserId, clientIp), cancellationToken);
            await uow.CommitAsync(cancellationToken);
            return null;
        }

        var user = await users.GetAsync(stored.StaffUserId, cancellationToken);
        if (stored.ExpiresAt <= now || user is null || !user.IsActive)
        {
            await refreshTokens.RevokeAsync(stored.Id, now, null, cancellationToken);
            await uow.CommitAsync(cancellationToken);
            return null;
        }

        var sessionId = stored.SessionId;
        if (sessionId is { } existing)
        {
            await sessions.TouchAsync(existing, now, cancellationToken);
        }
        else
        {
            // Token issued before sessions existed: it becomes a session keyed by the client address.
            var session = new StaffSession(IdGenerator.New(clock), user.Id, DeviceInfo.From(null, null, clientIp).Key, null, now);
            await sessions.AddAsync(session, cancellationToken);
            sessionId = session.Id;
        }

        var (tokens, newId) = await CreateTokensAsync(user, sessionId.Value, cancellationToken);
        await refreshTokens.RevokeAsync(stored.Id, now, newId, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return tokens;
    }

    /// <summary>Closes the session of this phone (its refresh tokens included). Always succeeds (no information leak).</summary>
    /// <param name="staffUserId">Authenticated user.</param>
    /// <param name="refreshToken">Refresh token of the session.</param>
    /// <param name="clientIp">Client IP for the audit log.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public async Task LogoutAsync(Guid staffUserId, string refreshToken, string? clientIp, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(refreshToken);
        await uow.BeginAsync(cancellationToken);
        var stored = await refreshTokens.GetByHashForUpdateAsync(tokenFactory.Hash(refreshToken), cancellationToken);
        if (stored is not null && stored.StaffUserId == staffUserId && stored.RevokedAt is null)
        {
            var now = clock.GetUtcNow();
            await refreshTokens.RevokeAsync(stored.Id, now, null, cancellationToken);
            if (stored.SessionId is { } sessionId)
            {
                await sessions.RevokeAsync(sessionId, now, cancellationToken);
            }

            await audit.WriteAsync(new AuditEntry(staffUserId, "LOGOUT", "staff_user", staffUserId, clientIp), cancellationToken);
        }

        await uow.CommitAsync(cancellationToken);
    }

    private async Task<(SessionTokens Tokens, Guid RefreshTokenId)> CreateTokensAsync(StaffUser user, Guid sessionId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var (token, hash) = tokenFactory.Create();
        var record = new RefreshTokenRecord(IdGenerator.New(clock), user.Id, hash, now, now + options.RefreshTokenLifetime, null, sessionId);
        var access = accessTokens.Issue(user, sessionId, now);
        await refreshTokens.AddAsync(record, cancellationToken);
        return (new SessionTokens(access.Token, access.ExpiresAt, token, record.ExpiresAt, user.DisplayName), record.Id);
    }
}
