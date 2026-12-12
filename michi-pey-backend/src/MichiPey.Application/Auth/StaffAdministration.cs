using MichiPey.Application.Abstractions;
using MichiPey.Domain.Common;

namespace MichiPey.Application.Auth;

/// <summary>Creates staff users and resets passwords (used by <c>MichiPey.Tools seed-staff</c> and <c>reset-password</c>).</summary>
/// <param name="uow">Unit of work.</param>
/// <param name="users">Staff users.</param>
/// <param name="sessions">Sessions, closed when the password is reset.</param>
/// <param name="hasher">Password hasher.</param>
/// <param name="audit">Audit log.</param>
/// <param name="clock">Clock.</param>
public sealed class StaffAdministration(
    IUnitOfWork uow, IStaffUserRepository users, IStaffSessionRepository sessions, IPasswordHasher hasher, IAuditLog audit, TimeProvider clock)
{
    /// <summary>Minimum password length.</summary>
    public const int MinPasswordLength = StaffRules.MinPasswordLength;

    /// <summary>Creates the user unless the e-mail is already registered.</summary>
    /// <param name="email">E-mail.</param>
    /// <param name="displayName">Display name.</param>
    /// <param name="password">Password, at least 12 characters.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>True when created, false when it already existed.</returns>
    /// <exception cref="ArgumentException">Invalid e-mail, name or password.</exception>
    public async Task<bool> CreateIfMissingAsync(string email, string displayName, string password, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentNullException.ThrowIfNull(password);
        if (!email.Contains('@', StringComparison.Ordinal) || email.Length > 254)
        {
            throw new ArgumentException("The e-mail address is not valid.", nameof(email));
        }

        EnsureAcceptable(password);
        var name = TextRules.Require(string.IsNullOrWhiteSpace(displayName) ? email.Split('@')[0] : displayName, 100, "display name");

        await uow.BeginAsync(cancellationToken);
        if (await users.FindByEmailAsync(email, cancellationToken) is not null)
        {
            await uow.RollbackAsync(cancellationToken);
            return false;
        }

        var user = new StaffUser(IdGenerator.New(clock), name, hasher.Hash(password), true);
        // Created from the command line: the person accepts the terms in the app on their first login.
        await users.AddAsync(user, email, null, cancellationToken);
        await audit.WriteAsync(new AuditEntry(null, "STAFF_CREATED", "staff_user", user.Id, null), cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// Sets a new password for somebody who forgot it and closes the sessions on all their phones, so nobody stays
    /// in with the old one. The app has no "forgot my password": an administrator runs this command.
    /// </summary>
    /// <param name="email">E-mail of the user.</param>
    /// <param name="newPassword">New password, 12 to 128 characters.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>False when no active user has that e-mail.</returns>
    /// <exception cref="ArgumentException">Password not acceptable.</exception>
    public async Task<bool> ResetPasswordAsync(string email, string newPassword, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentNullException.ThrowIfNull(newPassword);
        EnsureAcceptable(newPassword);

        await uow.BeginAsync(cancellationToken);
        if (await users.FindByEmailAsync(email, cancellationToken) is not { IsActive: true } user)
        {
            await uow.RollbackAsync(cancellationToken);
            return false;
        }

        await users.UpdatePasswordHashAsync(user.Id, hasher.Hash(newPassword), cancellationToken);
        await sessions.RevokeAllAsync(user.Id, clock.GetUtcNow(), cancellationToken);
        await audit.WriteAsync(new AuditEntry(null, "PASSWORD_RESET", "staff_user", user.Id, null), cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return true;
    }

    private static void EnsureAcceptable(string password)
    {
        if (!StaffRules.IsAcceptablePassword(password))
        {
            throw new ArgumentException(
                $"The password needs {StaffRules.MinPasswordLength} to {StaffRules.MaxPasswordLength} characters, without line breaks or tabs.",
                nameof(password));
        }
    }
}
