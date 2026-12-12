using System.Text.Json;
using System.Text.Json.Serialization;
using Dapper;
using MichiPey.Application.Abstractions;
using MichiPey.Infrastructure.Security;

namespace MichiPey.Infrastructure.Persistence;

// Static, parameterised SQL only (no dynamic SQL).

internal sealed class PaymentRepository(DbSession db) : IPaymentRepository
{
    private const string Exists = "SELECT EXISTS (SELECT 1 FROM michipey.payment WHERE pey_transaction_id = @PeyTransactionId)";

    private const string Insert = """
        INSERT INTO michipey.payment (id, codi_qr_attempt_id, webhook_event_id, source, pey_transaction_id, currency_code, amount,
                                      paid_at, pey_tracking_key, payer_bank_code, is_unexpected, unexpected_reason)
        VALUES (@Id, @CodiQrAttemptId, @WebhookEventId, @Source, @PeyTransactionId, @CurrencyCode, @Amount,
                @PaidAt, @PeyTrackingKey, @PayerBankCode, @IsUnexpected, @UnexpectedReason)
        ON CONFLICT (pey_transaction_id) DO NOTHING
        """;

    // Uses ix_payment_unexpected; payments of unknown QRs have no bill, so they never reach a staff user.
    private const string SelectAlerts = """
        SELECT pay.id, b.id AS bill_id, b.title AS bill_title, p.label AS participant_label, pay.unexpected_reason AS reason,
               pay.amount AS amount_paid, p.share_amount AS amount_expected, pay.paid_at
        FROM michipey.payment pay
        JOIN michipey.codi_qr_attempt a ON a.id = pay.codi_qr_attempt_id
        JOIN michipey.bill_participant p ON p.id = a.participant_id
        JOIN michipey.bill b ON b.id = p.bill_id
        WHERE pay.is_unexpected AND pay.created_at > @Since AND b.created_by_user_id = @StaffUserId
        ORDER BY pay.created_at DESC
        LIMIT @Limit
        """;

    public async Task<IReadOnlyList<PaymentAlert>> ListAlertsAsync(Guid staffUserId, DateTimeOffset since, int limit, CancellationToken cancellationToken) =>
        [.. (await db.Connection.QueryAsync<PaymentAlertRow>(new CommandDefinition(
            SelectAlerts, new { StaffUserId = staffUserId, Since = since, Limit = limit }, db.Transaction, cancellationToken: cancellationToken)))
            .Select(r => new PaymentAlert(
                r.Id, r.BillId, r.BillTitle, r.ParticipantLabel, r.Reason, r.AmountPaid, r.AmountExpected, Db.Utc(r.PaidAt)))];

    public Task<bool> ExistsAsync(string peyTransactionId, CancellationToken cancellationToken) =>
        db.Connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            Exists, new { PeyTransactionId = peyTransactionId }, db.Transaction, cancellationToken: cancellationToken));

    public async Task<bool> TryAddAsync(PaymentRecord payment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payment);
        var rows = await db.Connection.ExecuteAsync(new CommandDefinition(Insert, new
        {
            payment.Id,
            payment.CodiQrAttemptId,
            payment.WebhookEventId,
            Source = Db.Text(payment.Source),
            payment.PeyTransactionId,
            payment.CurrencyCode,
            payment.Amount,
            payment.PaidAt,
            payment.PeyTrackingKey,
            payment.PayerBankCode,
            IsUnexpected = payment.UnexpectedReason is not null,
            UnexpectedReason = Db.Text(payment.UnexpectedReason),
        }, db.Transaction, cancellationToken: cancellationToken));
        return rows == 1;
    }
}

internal sealed class WebhookEventRepository(DbSession db, FieldEncryptor encryptor) : IWebhookEventRepository
{
    internal const string PayloadPurpose = "webhook_event.payload";

    private const string Insert = """
        INSERT INTO michipey.webhook_event (id, provider_message_id, event_type, payload_encrypted, encryption_key_version,
                                            provider_timestamp, received_at, status)
        VALUES (@Id, @ProviderMessageId, @EventType, @PayloadEncrypted, @EncryptionKeyVersion, @ProviderTimestamp, @ReceivedAt, @Status)
        ON CONFLICT (provider_message_id) DO NOTHING
        RETURNING id
        """;

    private const string SelectId = "SELECT id FROM michipey.webhook_event WHERE provider_message_id = @ProviderMessageId";

    private const string SelectForUpdate = """
        SELECT id, event_type, payload_encrypted, encryption_key_version, status
        FROM michipey.webhook_event WHERE id = @Id FOR UPDATE
        """;

    private const string Mark = """
        UPDATE michipey.webhook_event
        SET status = @Status,
            attempts = attempts + 1,
            processed_at = CASE WHEN @Status = 'PROCESSED' THEN @Now ELSE processed_at END,
            last_error = @Error
        WHERE id = @Id
        """;

    public async Task<(Guid Id, bool IsNew)> AddIfNewAsync(IncomingWebhook webhook, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(webhook);
        var encrypted = encryptor.Encrypt(webhook.Payload, PayloadPurpose);
        var inserted = await db.Connection.ExecuteScalarAsync<Guid?>(new CommandDefinition(Insert, new
        {
            webhook.Id,
            webhook.ProviderMessageId,
            webhook.EventType,
            PayloadEncrypted = encrypted.Data,
            EncryptionKeyVersion = encrypted.KeyVersion,
            webhook.ProviderTimestamp,
            webhook.ReceivedAt,
            Status = Db.Text(webhook.Status),
        }, db.Transaction, cancellationToken: cancellationToken));
        if (inserted is { } id)
        {
            return (id, true);
        }

        var existing = await db.Connection.ExecuteScalarAsync<Guid>(new CommandDefinition(
            SelectId, new { webhook.ProviderMessageId }, db.Transaction, cancellationToken: cancellationToken));
        return (existing, false);
    }

    public async Task<StoredWebhook?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await db.Connection.QuerySingleOrDefaultAsync<WebhookRow>(new CommandDefinition(
            SelectForUpdate, new { Id = id }, db.Transaction, cancellationToken: cancellationToken));
        return row is null
            ? null
            : new StoredWebhook(row.Id, row.EventType, encryptor.Decrypt(new EncryptedValue(row.PayloadEncrypted, row.EncryptionKeyVersion), PayloadPurpose),
                Db.Parse<WebhookEventStatus>(row.Status));
    }

    public Task MarkAsync(Guid id, WebhookEventStatus status, DateTimeOffset now, string? error, CancellationToken cancellationToken) =>
        db.Connection.ExecuteAsync(new CommandDefinition(Mark, new
        {
            Id = id,
            Status = Db.Text(status),
            Now = now,
            Error = error is { Length: > 500 } ? error[..500] : error,
        }, db.Transaction, cancellationToken: cancellationToken));
}

internal sealed class BankAccountRepository(DbSession db) : IBankAccountRepository
{
    private const string Columns = "id, pey_bank_account_id, alias, clabe_last4, codi_status, is_default";

    private const string SelectDefault = "SELECT " + Columns + " FROM michipey.business_bank_account WHERE is_default";

    private const string SelectById = "SELECT " + Columns + " FROM michipey.business_bank_account WHERE id = @Id";

    private const string SelectAll = "SELECT " + Columns + " FROM michipey.business_bank_account ORDER BY is_default DESC, alias";

    public async Task<BankAccount?> GetDefaultAsync(CancellationToken cancellationToken) =>
        (await db.Connection.QuerySingleOrDefaultAsync<BankAccountRow>(new CommandDefinition(
            SelectDefault, transaction: db.Transaction, cancellationToken: cancellationToken)))?.ToModel();

    public async Task<BankAccount?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        (await db.Connection.QuerySingleOrDefaultAsync<BankAccountRow>(new CommandDefinition(
            SelectById, new { Id = id }, db.Transaction, cancellationToken: cancellationToken)))?.ToModel();

    public async Task<IReadOnlyList<BankAccount>> ListAsync(CancellationToken cancellationToken) =>
        [.. (await db.Connection.QueryAsync<BankAccountRow>(new CommandDefinition(
            SelectAll, transaction: db.Transaction, cancellationToken: cancellationToken))).Select(r => r.ToModel())];
}

internal sealed class StaffUserRepository(DbSession db, FieldEncryptor encryptor, KeyedHasher hasher) : IStaffUserRepository
{
    internal const string EmailPurpose = "staff_user.email";

    private const string Columns = "id, display_name, password_hash, status, deleted_at";

    private const string SelectByHash = "SELECT " + Columns + " FROM michipey.staff_user WHERE email_hash = @EmailHash";

    private const string SelectById = "SELECT " + Columns + " FROM michipey.staff_user WHERE id = @Id";

    private const string Insert = """
        INSERT INTO michipey.staff_user (id, email_encrypted, email_hash, display_name, password_hash, encryption_key_version, status,
                                         terms_accepted, terms_accepted_at)
        VALUES (@Id, @EmailEncrypted, @EmailHash, @DisplayName, @PasswordHash, @EncryptionKeyVersion, 'ACTIVE',
                @TermsAcceptedAt IS NOT NULL, @TermsAcceptedAt)
        """;

    private const string InsertConsent = """
        INSERT INTO michipey.privacy_consent (id, staff_user_id, accepted_at, ip_hash)
        VALUES (@Id, @StaffUserId, @AcceptedAt, @IpHash)
        """;

    private const string SelectProfile = """
        SELECT id, display_name, email_encrypted, encryption_key_version, terms_accepted
        FROM michipey.staff_user WHERE id = @Id AND status = 'ACTIVE' AND deleted_at IS NULL
        """;

    private const string AcceptTerms = """
        UPDATE michipey.staff_user SET terms_accepted = true, terms_accepted_at = @AcceptedAt, updated_at = now()
        WHERE id = @Id AND NOT terms_accepted AND status = 'ACTIVE' AND deleted_at IS NULL
        """;

    private const string SelectTermsAccepted = """
        SELECT terms_accepted FROM michipey.staff_user WHERE id = @Id AND status = 'ACTIVE' AND deleted_at IS NULL
        """;

    private const string UpdateName = """
        UPDATE michipey.staff_user SET display_name = @DisplayName, updated_at = now() WHERE id = @Id
        """;

    private const string UpdatePassword = """
        UPDATE michipey.staff_user SET password_hash = @PasswordHash, updated_at = now() WHERE id = @Id
        """;

    private const string UpdateEmailSql = """
        UPDATE michipey.staff_user
        SET email_encrypted = @EmailEncrypted, email_hash = @EmailHash, encryption_key_version = @EncryptionKeyVersion, updated_at = now()
        WHERE id = @Id
        """;

    public async Task<StaffUser?> FindByEmailAsync(string email, CancellationToken cancellationToken) =>
        (await db.Connection.QuerySingleOrDefaultAsync<StaffUserRow>(new CommandDefinition(
            SelectByHash, new { EmailHash = hasher.HashEmail(email) }, db.Transaction, cancellationToken: cancellationToken)))?.ToModel();

    public async Task<StaffUser?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        (await db.Connection.QuerySingleOrDefaultAsync<StaffUserRow>(new CommandDefinition(
            SelectById, new { Id = id }, db.Transaction, cancellationToken: cancellationToken)))?.ToModel();

    public Task AddAsync(StaffUser user, string email, DateTimeOffset? termsAcceptedAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        var encrypted = encryptor.Encrypt(email.Trim(), EmailPurpose);
        return db.Connection.ExecuteAsync(new CommandDefinition(Insert, new
        {
            user.Id,
            EmailEncrypted = encrypted.Data,
            EmailHash = hasher.HashEmail(email),
            user.DisplayName,
            user.PasswordHash,
            EncryptionKeyVersion = encrypted.KeyVersion,
            TermsAcceptedAt = termsAcceptedAt,
        }, db.Transaction, cancellationToken: cancellationToken));
    }

    public Task AddPrivacyConsentAsync(Guid userId, DateTimeOffset acceptedAt, string? clientIp, CancellationToken cancellationToken) =>
        db.Connection.ExecuteAsync(new CommandDefinition(InsertConsent, new
        {
            Id = Guid.CreateVersion7(),
            StaffUserId = userId,
            AcceptedAt = acceptedAt,
            IpHash = hasher.HashIp(clientIp),
        }, db.Transaction, cancellationToken: cancellationToken));

    public async Task<bool> AcceptTermsAsync(Guid id, DateTimeOffset acceptedAt, CancellationToken cancellationToken) =>
        await db.Connection.ExecuteAsync(new CommandDefinition(
            AcceptTerms, new { Id = id, AcceptedAt = acceptedAt }, db.Transaction, cancellationToken: cancellationToken)) == 1;

    public Task<bool?> GetTermsAcceptedAsync(Guid id, CancellationToken cancellationToken) =>
        db.Connection.ExecuteScalarAsync<bool?>(new CommandDefinition(
            SelectTermsAccepted, new { Id = id }, db.Transaction, cancellationToken: cancellationToken));

    public async Task<StaffProfile?> GetProfileAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await db.Connection.QuerySingleOrDefaultAsync<StaffProfileRow>(new CommandDefinition(
            SelectProfile, new { Id = id }, db.Transaction, cancellationToken: cancellationToken));
        return row is null
            ? null
            : new StaffProfile(
                row.Id, row.DisplayName, encryptor.Decrypt(new EncryptedValue(row.EmailEncrypted, row.EncryptionKeyVersion), EmailPurpose),
                row.TermsAccepted);
    }

    public Task UpdateDisplayNameAsync(Guid id, string displayName, CancellationToken cancellationToken) =>
        db.Connection.ExecuteAsync(new CommandDefinition(
            UpdateName, new { Id = id, DisplayName = displayName }, db.Transaction, cancellationToken: cancellationToken));

    public Task UpdatePasswordHashAsync(Guid id, string passwordHash, CancellationToken cancellationToken) =>
        db.Connection.ExecuteAsync(new CommandDefinition(
            UpdatePassword, new { Id = id, PasswordHash = passwordHash }, db.Transaction, cancellationToken: cancellationToken));

    public Task UpdateEmailAsync(Guid id, string email, CancellationToken cancellationToken)
    {
        var encrypted = encryptor.Encrypt(email.Trim(), EmailPurpose);
        return db.Connection.ExecuteAsync(new CommandDefinition(UpdateEmailSql, new
        {
            Id = id,
            EmailEncrypted = encrypted.Data,
            EmailHash = hasher.HashEmail(email),
            EncryptionKeyVersion = encrypted.KeyVersion,
        }, db.Transaction, cancellationToken: cancellationToken));
    }
}

internal sealed class RefreshTokenRepository(DbSession db) : IRefreshTokenRepository
{
    private const string Insert = """
        INSERT INTO michipey.refresh_token (id, staff_user_id, token_hash, issued_at, expires_at, session_id)
        VALUES (@Id, @StaffUserId, @TokenHash, @IssuedAt, @ExpiresAt, @SessionId)
        """;

    private const string SelectByHash = """
        SELECT id, staff_user_id, token_hash, issued_at, expires_at, revoked_at, session_id, replaced_by_id
        FROM michipey.refresh_token WHERE token_hash = @TokenHash FOR UPDATE
        """;

    private const string Revoke = """
        UPDATE michipey.refresh_token SET revoked_at = @Now, replaced_by_id = @ReplacedById
        WHERE id = @Id AND revoked_at IS NULL
        """;

    public Task AddAsync(RefreshTokenRecord token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        return db.Connection.ExecuteAsync(new CommandDefinition(Insert, new
        {
            token.Id,
            token.StaffUserId,
            token.TokenHash,
            token.IssuedAt,
            token.ExpiresAt,
            token.SessionId,
        }, db.Transaction, cancellationToken: cancellationToken));
    }

    public async Task<RefreshTokenRecord?> GetByHashForUpdateAsync(byte[] tokenHash, CancellationToken cancellationToken) =>
        (await db.Connection.QuerySingleOrDefaultAsync<RefreshTokenRow>(new CommandDefinition(
            SelectByHash, new { TokenHash = tokenHash }, db.Transaction, cancellationToken: cancellationToken)))?.ToModel();

    public Task RevokeAsync(Guid id, DateTimeOffset now, Guid? replacedById, CancellationToken cancellationToken) =>
        db.Connection.ExecuteAsync(new CommandDefinition(
            Revoke, new { Id = id, Now = now, ReplacedById = replacedById }, db.Transaction, cancellationToken: cancellationToken));

}

internal sealed class StaffSessionRepository(DbSession db, KeyedHasher hasher) : IStaffSessionRepository
{
    private const string Insert = """
        INSERT INTO michipey.staff_session (id, staff_user_id, device_key_hash, device_label, created_at, last_seen_at)
        VALUES (@Id, @StaffUserId, @DeviceKeyHash, @DeviceLabel, @CreatedAt, @CreatedAt)
        """;

    // Each revocation closes the sessions and then their refresh tokens, in one round trip.
    private const string RevokeDevice = """
        WITH closed AS (
            UPDATE michipey.staff_session SET revoked_at = @Now
            WHERE staff_user_id = @StaffUserId AND device_key_hash = @DeviceKeyHash AND revoked_at IS NULL
            RETURNING id)
        UPDATE michipey.refresh_token SET revoked_at = @Now
        WHERE revoked_at IS NULL AND session_id IN (SELECT id FROM closed)
        """;

    private const string Touch = "UPDATE michipey.staff_session SET last_seen_at = @Now WHERE id = @Id AND revoked_at IS NULL";

    private const string RevokeOne = """
        WITH closed AS (
            UPDATE michipey.staff_session SET revoked_at = @Now WHERE id = @Id AND revoked_at IS NULL RETURNING id)
        UPDATE michipey.refresh_token SET revoked_at = @Now
        WHERE revoked_at IS NULL AND session_id = @Id
        """;

    private const string RevokeAll = """
        WITH closed AS (
            UPDATE michipey.staff_session SET revoked_at = @Now
            WHERE staff_user_id = @StaffUserId AND revoked_at IS NULL RETURNING id)
        UPDATE michipey.refresh_token SET revoked_at = @Now
        WHERE staff_user_id = @StaffUserId AND revoked_at IS NULL
        """;

    private const string RevokeAllExcept = """
        WITH closed AS (
            UPDATE michipey.staff_session SET revoked_at = @Now
            WHERE staff_user_id = @StaffUserId AND revoked_at IS NULL AND id <> @KeepId RETURNING id)
        UPDATE michipey.refresh_token SET revoked_at = @Now
        WHERE staff_user_id = @StaffUserId AND revoked_at IS NULL AND session_id IS DISTINCT FROM @KeepId
        """;

    public Task AddAsync(StaffSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        return db.Connection.ExecuteAsync(new CommandDefinition(Insert, new
        {
            session.Id,
            session.StaffUserId,
            DeviceKeyHash = hasher.HashDevice(session.DeviceKey),
            session.DeviceLabel,
            session.CreatedAt,
        }, db.Transaction, cancellationToken: cancellationToken));
    }

    public Task RevokeDeviceAsync(Guid staffUserId, string deviceKey, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Connection.ExecuteAsync(new CommandDefinition(RevokeDevice, new
        {
            StaffUserId = staffUserId,
            DeviceKeyHash = hasher.HashDevice(deviceKey),
            Now = now,
        }, db.Transaction, cancellationToken: cancellationToken));

    public Task TouchAsync(Guid sessionId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Connection.ExecuteAsync(new CommandDefinition(
            Touch, new { Id = sessionId, Now = now }, db.Transaction, cancellationToken: cancellationToken));

    public Task RevokeAsync(Guid sessionId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Connection.ExecuteAsync(new CommandDefinition(
            RevokeOne, new { Id = sessionId, Now = now }, db.Transaction, cancellationToken: cancellationToken));

    public Task RevokeAllAsync(Guid staffUserId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Connection.ExecuteAsync(new CommandDefinition(
            RevokeAll, new { StaffUserId = staffUserId, Now = now }, db.Transaction, cancellationToken: cancellationToken));

    public Task RevokeAllExceptAsync(Guid staffUserId, Guid keepSessionId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Connection.ExecuteAsync(new CommandDefinition(
            RevokeAllExcept, new { StaffUserId = staffUserId, KeepId = keepSessionId, Now = now }, db.Transaction, cancellationToken: cancellationToken));
}

internal sealed class LoginFailureRepository(DbSession db, KeyedHasher hasher) : ILoginFailureRepository
{
    private const string SelectStats = """
        SELECT (count(*) FILTER (WHERE device_key_hash = @DeviceKeyHash))::int AS device_failures,
               max(failed_at) FILTER (WHERE device_key_hash = @DeviceKeyHash) AS device_last_failure,
               count(*)::int AS email_failures,
               max(failed_at) AS email_last_failure
        FROM michipey.login_failure
        WHERE email_hash = @EmailHash AND failed_at > @Since
        """;

    // Also deletes a bounded batch of day-old failures, so the table never grows without limit.
    private const string Insert = """
        INSERT INTO michipey.login_failure (id, email_hash, device_key_hash, failed_at)
        VALUES (@Id, @EmailHash, @DeviceKeyHash, @FailedAt);
        DELETE FROM michipey.login_failure
        WHERE id IN (SELECT id FROM michipey.login_failure WHERE failed_at < @Cutoff ORDER BY failed_at LIMIT 100);
        """;

    private const string Clear = "DELETE FROM michipey.login_failure WHERE email_hash = @EmailHash AND device_key_hash = @DeviceKeyHash";

    public async Task<LoginFailureStats> GetStatsAsync(string email, string deviceKey, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var row = await db.Connection.QuerySingleAsync<LoginFailureStatsRow>(new CommandDefinition(SelectStats, new
        {
            EmailHash = hasher.HashEmail(email),
            DeviceKeyHash = hasher.HashDevice(deviceKey),
            Since = since,
        }, db.Transaction, cancellationToken: cancellationToken));
        return new LoginFailureStats(row.DeviceFailures, Db.Utc(row.DeviceLastFailure), row.EmailFailures, Db.Utc(row.EmailLastFailure));
    }

    public Task AddAsync(string email, string deviceKey, DateTimeOffset failedAt, CancellationToken cancellationToken) =>
        db.Connection.ExecuteAsync(new CommandDefinition(Insert, new
        {
            Id = Guid.CreateVersion7(),
            EmailHash = hasher.HashEmail(email),
            DeviceKeyHash = hasher.HashDevice(deviceKey),
            FailedAt = failedAt,
            Cutoff = failedAt.AddDays(-1),
        }, db.Transaction, cancellationToken: cancellationToken));

    public Task ClearAsync(string email, string deviceKey, CancellationToken cancellationToken) =>
        db.Connection.ExecuteAsync(new CommandDefinition(Clear, new
        {
            EmailHash = hasher.HashEmail(email),
            DeviceKeyHash = hasher.HashDevice(deviceKey),
        }, db.Transaction, cancellationToken: cancellationToken));
}

internal sealed class AuditLog(DbSession db, KeyedHasher hasher) : IAuditLog
{
    private const string Insert = """
        INSERT INTO michipey.audit_log (id, actor_user_id, action, entity_type, entity_id, ip_hash, details)
        VALUES (@Id, @ActorUserId, @Action, @EntityType, @EntityId, @IpHash, CAST(@Details AS jsonb))
        """;

    public Task WriteAsync(AuditEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return db.Connection.ExecuteAsync(new CommandDefinition(Insert, new
        {
            Id = Guid.CreateVersion7(),
            entry.ActorUserId,
            entry.Action,
            entry.EntityType,
            entry.EntityId,
            IpHash = hasher.HashIp(entry.ClientIp),
            Details = entry.Details is null ? null : JsonSerializer.Serialize(entry.Details, AuditJsonContext.Default.IReadOnlyDictionaryStringString),
        }, db.Transaction, cancellationToken: cancellationToken));
    }
}

[JsonSerializable(typeof(IReadOnlyDictionary<string, string>))]
internal sealed partial class AuditJsonContext : JsonSerializerContext;
