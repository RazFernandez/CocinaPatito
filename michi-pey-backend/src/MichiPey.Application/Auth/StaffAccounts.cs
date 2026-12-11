using MichiPey.Application.Abstractions;
using MichiPey.Domain.Common;

namespace MichiPey.Application.Auth;

/// <summary>Self-registration from the app (<c>POST /api/auth/register</c>).</summary>
/// <param name="DisplayName">Name shown in the app, 1 to 80 characters.</param>
/// <param name="Email">E-mail address; it becomes the login.</param>
/// <param name="Password">Password, 12 to 128 characters.</param>
/// <param name="AcceptedTerms">Must be true: the person accepted the privacy notice and terms.</param>
/// <param name="ClientIp">Client IP for the consent record and the audit log (stored hashed).</param>
public sealed record RegisterStaffCommand(string DisplayName, string Email, string Password, bool AcceptedTerms, string? ClientIp);

/// <summary>Change of the user's own profile (<c>PATCH /api/auth/me</c>). Null fields stay as they are.</summary>
/// <param name="StaffUserId">Authenticated user (from the access token, never from the body).</param>
/// <param name="SessionId">Refresh token of the current session (<c>sid</c> claim); null for tokens issued before it existed.</param>
/// <param name="DisplayName">New name, or null.</param>
/// <param name="Email">New e-mail address, or null.</param>
/// <param name="CurrentPassword">Required only when the e-mail address changes.</param>
/// <param name="ClientIp">Client IP for the audit log (stored hashed).</param>
public sealed record UpdateProfileCommand(
    Guid StaffUserId, Guid? SessionId, string? DisplayName, string? Email, string? CurrentPassword, string? ClientIp);

/// <summary>
/// Registration and profile of staff users. Registered as <b>scoped</b> (never singleton): every request gets
/// its own instance, unit of work and repositories.
/// </summary>
/// <remarks>
/// Registration is open (decided 10-dec-2026): anyone with the app can create an active staff user of the
/// business. Every staff user can see and operate every bill, so the business must know this.
/// Changing the e-mail address (the login) asks for the current password and closes the user's other sessions,
/// so a stolen access token alone cannot take over the account.
/// </remarks>
/// <param name="uow">Unit of work.</param>
/// <param name="users">Staff users.</param>
/// <param name="refreshTokens">Refresh tokens.</param>
/// <param name="hasher">Password hasher.</param>
/// <param name="audit">Audit log.</param>
/// <param name="clock">Clock.</param>
public sealed class StaffAccounts(
    IUnitOfWork uow, IStaffUserRepository users, IRefreshTokenRepository refreshTokens, IPasswordHasher hasher, IAuditLog audit, TimeProvider clock)
{
    /// <summary>Creates an active staff user and records the accepted privacy notice, in one transaction.</summary>
    /// <param name="command">Registration data.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The new profile.</returns>
    /// <exception cref="DomainException">
    /// <c>TERMS_NOT_ACCEPTED</c>, <c>INVALID_TEXT</c>, <c>INVALID_EMAIL</c>, <c>WEAK_PASSWORD</c> or <c>EMAIL_ALREADY_IN_USE</c>.
    /// </exception>
    public async Task<StaffProfile> RegisterAsync(RegisterStaffCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!command.AcceptedTerms)
        {
            throw new DomainException(DomainErrors.TermsNotAccepted, "The privacy notice and terms must be accepted.");
        }

        var name = StaffRules.RequireDisplayName(command.DisplayName);
        var email = StaffRules.NormalizeEmail(command.Email);
        StaffRules.RequirePassword(command.Password);

        // Argon2id is slow on purpose: hash before opening the transaction so it is not held open meanwhile.
        var passwordHash = hasher.Hash(command.Password);

        await uow.BeginAsync(cancellationToken);
        if (await users.FindByEmailAsync(email, cancellationToken) is not null)
        {
            await uow.RollbackAsync(cancellationToken);
            throw new DomainException(DomainErrors.EmailAlreadyInUse, "This e-mail address is already registered.");
        }

        var user = new StaffUser(IdGenerator.New(clock), name, passwordHash, true);
        await users.AddAsync(user, email, cancellationToken);
        await users.AddPrivacyConsentAsync(user.Id, StaffRules.PrivacyNoticeVersion, clock.GetUtcNow(), command.ClientIp, cancellationToken);
        await audit.WriteAsync(new AuditEntry(user.Id, "STAFF_REGISTERED", "staff_user", user.Id, command.ClientIp), cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return new StaffProfile(user.Id, name, email);
    }

    /// <summary>Reads the profile of the authenticated user.</summary>
    /// <param name="staffUserId">Authenticated user.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The profile, or null when the user was disabled or deleted after the token was issued.</returns>
    public async Task<StaffProfile?> GetProfileAsync(Guid staffUserId, CancellationToken cancellationToken)
    {
        await uow.BeginAsync(cancellationToken);
        var profile = await users.GetProfileAsync(staffUserId, cancellationToken);
        await uow.RollbackAsync(cancellationToken);
        return profile;
    }

    /// <summary>Changes the display name and/or the e-mail address of the authenticated user.</summary>
    /// <param name="command">Changes.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The updated profile, or null when the user was disabled or deleted.</returns>
    /// <exception cref="DomainException">
    /// <c>INVALID_TEXT</c>, <c>INVALID_EMAIL</c>, <c>INVALID_CURRENT_PASSWORD</c> or <c>EMAIL_ALREADY_IN_USE</c>.
    /// </exception>
    public async Task<StaffProfile?> UpdateProfileAsync(UpdateProfileCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var newName = command.DisplayName is null ? null : StaffRules.RequireDisplayName(command.DisplayName);
        var newEmail = command.Email is null ? null : StaffRules.NormalizeEmail(command.Email);
        var id = command.StaffUserId;

        await uow.BeginAsync(cancellationToken);
        var current = await users.GetProfileAsync(id, cancellationToken);
        var user = current is null ? null : await users.GetAsync(id, cancellationToken);
        if (current is null || user is null)
        {
            await uow.RollbackAsync(cancellationToken);
            return null;
        }

        var changed = new List<string>(2);
        var emailChanges = newEmail is not null && !string.Equals(newEmail, current.Email, StringComparison.OrdinalIgnoreCase);
        if (emailChanges)
        {
            if (command.CurrentPassword is null || !hasher.Verify(command.CurrentPassword, user.PasswordHash))
            {
                // Keep the failed attempt in the audit log even though the change is rejected.
                await audit.WriteAsync(new AuditEntry(id, "PROFILE_UPDATE_REJECTED", "staff_user", id, command.ClientIp), cancellationToken);
                await uow.CommitAsync(cancellationToken);
                throw new DomainException(DomainErrors.InvalidCurrentPassword, "The current password is required to change the e-mail address.");
            }

            if (await users.FindByEmailAsync(newEmail!, cancellationToken) is { } owner && owner.Id != id)
            {
                await uow.RollbackAsync(cancellationToken);
                throw new DomainException(DomainErrors.EmailAlreadyInUse, "This e-mail address is already registered.");
            }

            await users.UpdateEmailAsync(id, newEmail!, cancellationToken);
            var now = clock.GetUtcNow();
            if (command.SessionId is { } session)
            {
                await refreshTokens.RevokeAllExceptAsync(id, session, now, cancellationToken);
            }
            else
            {
                await refreshTokens.RevokeAllAsync(id, now, cancellationToken);
            }

            changed.Add("email");
        }

        if (newName is not null && newName != current.DisplayName)
        {
            await users.UpdateDisplayNameAsync(id, newName, cancellationToken);
            changed.Add("displayName");
        }

        if (changed.Count == 0)
        {
            await uow.RollbackAsync(cancellationToken);
            return current;
        }

        // Only the names of the fields: the audit log never stores the address itself.
        await audit.WriteAsync(
            new AuditEntry(id, "PROFILE_UPDATED", "staff_user", id, command.ClientIp,
                new Dictionary<string, string> { ["fields"] = string.Join(',', changed) }),
            cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return new StaffProfile(id, newName ?? current.DisplayName, emailChanges ? newEmail! : current.Email);
    }
}
