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
        INSERT INTO michipey.staff_user (id, email_encrypted, email_hash, display_name, password_hash, encryption_key_version, status)
        VALUES (@Id, @EmailEncrypted, @EmailHash, @DisplayName, @PasswordHash, @EncryptionKeyVersion, 'ACTIVE')
        """;

    private const string InsertConsent = """
        INSERT INTO michipey.privacy_consent (id, staff_user_id, notice_version, accepted_at, ip_hash)
        VALUES (@Id, @StaffUserId, @NoticeVersion, @AcceptedAt, @IpHash)
        """;

    private const string SelectProfile = """
        SELECT id, display_name, email_encrypted, encryption_key_version
        FROM michipey.staff_user WHERE id = @Id AND status = 'ACTIVE' AND deleted_at IS NULL
        """;

    private const string UpdateName = """
        UPDATE michipey.staff_user SET display_name = @DisplayName, updated_at = now() WHERE id = @Id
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

    public Task AddAsync(StaffUser user, string email, CancellationToken cancellationToken)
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
        }, db.Transaction, cancellationToken: cancellationToken));
    }

    public Task AddPrivacyConsentAsync(Guid userId, string noticeVersion, DateTimeOffset acceptedAt, string? clientIp, CancellationToken cancellationToken) =>
        db.Connection.ExecuteAsync(new CommandDefinition(InsertConsent, new
        {
            Id = Guid.CreateVersion7(),
            StaffUserId = userId,
            NoticeVersion = noticeVersion,
            AcceptedAt = acceptedAt,
            IpHash = hasher.HashIp(clientIp),
        }, db.Transaction, cancellationToken: cancellationToken));

    public async Task<StaffProfile?> GetProfileAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await db.Connection.QuerySingleOrDefaultAsync<StaffProfileRow>(new CommandDefinition(
            SelectProfile, new { Id = id }, db.Transaction, cancellationToken: cancellationToken));
        return row is null
            ? null
            : new StaffProfile(row.Id, row.DisplayName, encryptor.Decrypt(new EncryptedValue(row.EmailEncrypted, row.EncryptionKeyVersion), EmailPurpose));
    }

    public Task UpdateDisplayNameAsync(Guid id, string displayName, CancellationToken cancellationToken) =>
        db.Connection.ExecuteAsync(new CommandDefinition(
            UpdateName, new { Id = id, DisplayName = displayName }, db.Transaction, cancellationToken: cancellationToken));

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
        INSERT INTO michipey.refresh_token (id, staff_user_id, token_hash, issued_at, expires_at)
        VALUES (@Id, @StaffUserId, @TokenHash, @IssuedAt, @ExpiresAt)
        """;

    private const string SelectByHash = """
        SELECT id, staff_user_id, token_hash, issued_at, expires_at, revoked_at
        FROM michipey.refresh_token WHERE token_hash = @TokenHash FOR UPDATE
        """;

    private const string Revoke = """
        UPDATE michipey.refresh_token SET revoked_at = @Now, replaced_by_id = @ReplacedById
        WHERE id = @Id AND revoked_at IS NULL
        """;

    private const string RevokeAll = """
        UPDATE michipey.refresh_token SET revoked_at = @Now
        WHERE staff_user_id = @StaffUserId AND revoked_at IS NULL
        """;

    private const string RevokeAllExcept = """
        UPDATE michipey.refresh_token SET revoked_at = @Now
        WHERE staff_user_id = @StaffUserId AND revoked_at IS NULL AND id <> @KeepId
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
        }, db.Transaction, cancellationToken: cancellationToken));
    }

    public async Task<RefreshTokenRecord?> GetByHashForUpdateAsync(byte[] tokenHash, CancellationToken cancellationToken) =>
        (await db.Connection.QuerySingleOrDefaultAsync<RefreshTokenRow>(new CommandDefinition(
            SelectByHash, new { TokenHash = tokenHash }, db.Transaction, cancellationToken: cancellationToken)))?.ToModel();

    public Task RevokeAsync(Guid id, DateTimeOffset now, Guid? replacedById, CancellationToken cancellationToken) =>
        db.Connection.ExecuteAsync(new CommandDefinition(
            Revoke, new { Id = id, Now = now, ReplacedById = replacedById }, db.Transaction, cancellationToken: cancellationToken));

    public Task RevokeAllAsync(Guid staffUserId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Connection.ExecuteAsync(new CommandDefinition(
            RevokeAll, new { StaffUserId = staffUserId, Now = now }, db.Transaction, cancellationToken: cancellationToken));

    public Task RevokeAllExceptAsync(Guid staffUserId, Guid keepId, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.Connection.ExecuteAsync(new CommandDefinition(
            RevokeAllExcept, new { StaffUserId = staffUserId, KeepId = keepId, Now = now }, db.Transaction, cancellationToken: cancellationToken));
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
