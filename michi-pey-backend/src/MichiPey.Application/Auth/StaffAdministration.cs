using MichiPey.Application.Abstractions;
using MichiPey.Domain.Common;

namespace MichiPey.Application.Auth;

/// <summary>Creates staff users (used by <c>MichiPey.Tools seed-staff</c>).</summary>
/// <param name="uow">Unit of work.</param>
/// <param name="users">Staff users.</param>
/// <param name="hasher">Password hasher.</param>
/// <param name="audit">Audit log.</param>
/// <param name="clock">Clock.</param>
public sealed class StaffAdministration(IUnitOfWork uow, IStaffUserRepository users, IPasswordHasher hasher, IAuditLog audit, TimeProvider clock)
{
    /// <summary>Version of the privacy notice accepted when the account is created (LFPDPPP).</summary>
    public const string PrivacyNoticeVersion = StaffRules.PrivacyNoticeVersion;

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

        if (!StaffRules.IsAcceptablePassword(password))
        {
            throw new ArgumentException(
                $"The password needs {StaffRules.MinPasswordLength} to {StaffRules.MaxPasswordLength} characters, without line breaks or tabs.",
                nameof(password));
        }

        var name = TextRules.Require(string.IsNullOrWhiteSpace(displayName) ? email.Split('@')[0] : displayName, 100, "display name");

        await uow.BeginAsync(cancellationToken);
        if (await users.FindByEmailAsync(email, cancellationToken) is not null)
        {
            await uow.RollbackAsync(cancellationToken);
            return false;
        }

        var user = new StaffUser(IdGenerator.New(clock), name, hasher.Hash(password), true);
        await users.AddAsync(user, email, cancellationToken);
        await users.AddPrivacyConsentAsync(user.Id, PrivacyNoticeVersion, clock.GetUtcNow(), null, cancellationToken);
        await audit.WriteAsync(new AuditEntry(null, "STAFF_CREATED", "staff_user", user.Id, null), cancellationToken);
        await uow.CommitAsync(cancellationToken);
        return true;
    }
}
