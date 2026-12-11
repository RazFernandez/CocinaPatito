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

/// <summary>
/// Login, refresh and logout of staff users. Registered as <b>scoped</b> (never singleton): every request
/// gets its own instance, unit of work and repositories.
/// Refresh tokens rotate on every use; presenting a revoked token is treated as theft and revokes every
/// session of that user (OWASP A07).
/// </summary>
/// <param name="uow">Unit of work.</param>
/// <param name="users">Staff users.</param>
/// <param name="refreshTokens">Refresh tokens.</param>
/// <param name="hasher">Password hasher.</param>
/// <param name="accessTokens">JWT issuer.</param>
/// <param name="tokenFactory">Refresh token factory.</param>
/// <param name="audit">Audit log.</param>
/// <param name="options">Lifetimes.</param>
/// <param name="clock">Clock.</param>
public sealed class AuthService(
    IUnitOfWork uow, IStaffUserRepository users, IRefreshTokenRepository refreshTokens, IPasswordHasher hasher, IAccessTokenIssuer accessTokens,
    IRefreshTokenFactory tokenFactory, IAuditLog audit, AuthOptions options, TimeProvider clock)
{
    /// <summary>Checks the credentials and opens a session.</summary>
    /// <param name="email">E-mail.</param>
    /// <param name="password">Password.</param>
    /// <param name="clientIp">Client IP for the audit log.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The tokens, or null for wrong credentials (same answer whether the user exists or not).</returns>
    public async Task<SessionTokens?> LoginAsync(string email, string password, string? clientIp, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(email);
        ArgumentNullException.ThrowIfNull(password);
        await uow.BeginAsync(cancellationToken);
        var user = await users.FindByEmailAsync(email, cancellationToken);
        if (user is null || !user.IsActive)
        {
            hasher.VerifyDummy(password);
            await audit.WriteAsync(new AuditEntry(null, "LOGIN_FAILED", "staff_user", user?.Id, clientIp), cancellationToken);
            await uow.CommitAsync(cancellationToken);
            return null;
        }

        if (!hasher.Verify(password, user.PasswordHash))
        {
            await audit.WriteAsync(new AuditEntry(user.Id, "LOGIN_FAILED", "staff_user", user.Id, clientIp), cancellationToken);
            await uow.CommitAsync(cancellationToken);
            return null;
        }

        var tokens = await OpenSessionAsync(user, cancellationToken);
        await audit.WriteAsync(new AuditEntry(user.Id, "LOGIN_SUCCEEDED", "staff_user", user.Id, clientIp), cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return tokens;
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

        if (stored.RevokedAt is not null)
        {
            await refreshTokens.RevokeAllAsync(stored.StaffUserId, now, cancellationToken);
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

        var (tokens, newId) = await CreateTokensAsync(user, cancellationToken);
        await refreshTokens.RevokeAsync(stored.Id, now, newId, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return tokens;
    }

    /// <summary>Revokes the refresh token of the current session. Always succeeds (no information leak).</summary>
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
            await refreshTokens.RevokeAsync(stored.Id, clock.GetUtcNow(), null, cancellationToken);
            await audit.WriteAsync(new AuditEntry(staffUserId, "LOGOUT", "staff_user", staffUserId, clientIp), cancellationToken);
        }

        await uow.CommitAsync(cancellationToken);
    }

    private async Task<SessionTokens> OpenSessionAsync(StaffUser user, CancellationToken cancellationToken) =>
        (await CreateTokensAsync(user, cancellationToken)).Tokens;

    private async Task<(SessionTokens Tokens, Guid RefreshTokenId)> CreateTokensAsync(StaffUser user, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var (token, hash) = tokenFactory.Create();
        var record = new RefreshTokenRecord(IdGenerator.New(clock), user.Id, hash, now, now + options.RefreshTokenLifetime, null);
        var access = accessTokens.Issue(user, record.Id, now);
        await refreshTokens.AddAsync(record, cancellationToken);
        return (new SessionTokens(access.Token, access.ExpiresAt, token, record.ExpiresAt, user.DisplayName), record.Id);
    }
}
