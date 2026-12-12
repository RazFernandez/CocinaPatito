using MichiPey.Domain.Bills;
using MichiPey.Domain.CodiQr;
using MichiPey.Domain.Payments;

namespace MichiPey.Application.Abstractions;

/// <summary>
/// One database transaction per use case (scoped). Repositories and the outbox publisher work inside
/// the current transaction; <see cref="CommitAsync"/> commits and then hands the outbox messages to
/// the broker. Disposing without committing rolls back.
/// </summary>
/// <example>
/// <code>
/// await uow.BeginAsync(ct);
/// await bills.AddAsync(bill, ct);
/// await events.PublishAsync(new BillChanged(...));
/// await uow.CommitAsync(ct);
/// </code>
/// </example>
public interface IUnitOfWork : IAsyncDisposable
{
    /// <summary>Opens the connection and starts a READ COMMITTED transaction.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    Task BeginAsync(CancellationToken cancellationToken);

    /// <summary>Commits and flushes the outbox.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    Task CommitAsync(CancellationToken cancellationToken);

    /// <summary>Rolls back the transaction and discards pending outbox messages.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    Task RollbackAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Bills and participants. Lock order used by every use case: participant rows, then QR attempts,
/// then the bill row — so concurrent use cases never deadlock each other.
/// </summary>
public interface IBillRepository
{
    /// <summary>Inserts the bill and its participants.</summary>
    /// <param name="bill">New bill.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task AddAsync(Bill bill, CancellationToken cancellationToken);

    /// <summary>Reads a bill with its participants, without locks.</summary>
    /// <param name="billId">Bill identifier.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<Bill?> GetAsync(Guid billId, CancellationToken cancellationToken);

    /// <summary>Locks one participant row (<c>FOR UPDATE</c>).</summary>
    /// <param name="billId">Bill identifier.</param>
    /// <param name="participantId">Participant identifier.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>False when the participant does not belong to the bill.</returns>
    Task<bool> LockParticipantAsync(Guid billId, Guid participantId, CancellationToken cancellationToken);

    /// <summary>Locks every participant row of the bill, by position.</summary>
    /// <param name="billId">Bill identifier.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task LockAllParticipantsAsync(Guid billId, CancellationToken cancellationToken);

    /// <summary>Locks the bill row and reads it with fresh participants. Call after locking participants.</summary>
    /// <param name="billId">Bill identifier.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<Bill?> GetLockedAsync(Guid billId, CancellationToken cancellationToken);

    /// <summary>Finds the bill of a participant.</summary>
    /// <param name="participantId">Participant identifier.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<Guid?> FindBillIdAsync(Guid participantId, CancellationToken cancellationToken);

    /// <summary>Saves status fields of the bill and its participants.</summary>
    /// <param name="bill">Modified bill.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task SaveStateAsync(Bill bill, CancellationToken cancellationToken);

    /// <summary>True when the bill exists and was created by the user (each staff user only sees their own bills).</summary>
    /// <param name="billId">Bill identifier.</param>
    /// <param name="staffUserId">Authenticated staff user.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<bool> IsCreatedByAsync(Guid billId, Guid staffUserId, CancellationToken cancellationToken);

    /// <summary>Open bills created by the user, newest first.</summary>
    /// <param name="staffUserId">Authenticated staff user.</param>
    /// <param name="limit">Maximum number of bills.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<IReadOnlyList<BillSummary>> ListOpenByCreatorAsync(Guid staffUserId, int limit, CancellationToken cancellationToken);
}

/// <summary>One line of the list of open bills (<c>GET /api/bills?status=OPEN</c>).</summary>
/// <param name="Id">Bill identifier.</param>
/// <param name="Title">Title.</param>
/// <param name="Status">Always <c>OPEN</c> in this list.</param>
/// <param name="CurrencyCode">Currency.</param>
/// <param name="TotalAmount">Total.</param>
/// <param name="PaidAmount">Sum of paid shares.</param>
/// <param name="PendingAmount">Total minus paid.</param>
/// <param name="SplitMethod">EQUAL or CUSTOM.</param>
/// <param name="ParticipantCount">Number of people.</param>
/// <param name="PaidCount">People who already paid.</param>
/// <param name="CreatedAt">Creation time.</param>
public sealed record BillSummary(
    Guid Id, string Title, string Status, string CurrencyCode, decimal TotalAmount, decimal PaidAmount, decimal PendingAmount,
    string SplitMethod, int ParticipantCount, int PaidCount, DateTimeOffset CreatedAt);

/// <summary>History of CoDi QR attempts (D16). QR text is encrypted at rest by the implementation.</summary>
public interface ICodiQrAttemptRepository
{
    /// <summary>Inserts an attempt.</summary>
    /// <param name="attempt">New attempt.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task AddAsync(CodiQrAttempt attempt, CancellationToken cancellationToken);

    /// <summary>Saves status, burn and check fields; erases the QR text when burned.</summary>
    /// <param name="attempt">Modified attempt.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task UpdateAsync(CodiQrAttempt attempt, CancellationToken cancellationToken);

    /// <summary>Active attempt of a participant, locked.</summary>
    /// <param name="participantId">Participant identifier.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<CodiQrAttempt?> GetActiveForUpdateAsync(Guid participantId, CancellationToken cancellationToken);

    /// <summary>Active attempts of every participant of a bill, without locks.</summary>
    /// <param name="billId">Bill identifier.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<IReadOnlyList<CodiQrAttempt>> ListActiveByBillAsync(Guid billId, CancellationToken cancellationToken);

    /// <summary>Latest issue time per participant of a bill.</summary>
    /// <param name="billId">Bill identifier.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<IReadOnlyDictionary<Guid, DateTimeOffset>> GetLatestIssuedAtByBillAsync(Guid billId, CancellationToken cancellationToken);

    /// <summary>Issue time of the participant's latest attempt.</summary>
    /// <param name="participantId">Participant identifier.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<DateTimeOffset?> GetLatestIssuedAtAsync(Guid participantId, CancellationToken cancellationToken);

    /// <summary>Finds an attempt by Pey's IDC, without locks.</summary>
    /// <param name="peyCodiQrId">IDC.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<CodiQrAttempt?> FindByPeyIdAsync(string peyCodiQrId, CancellationToken cancellationToken);

    /// <summary>Reads and locks one attempt.</summary>
    /// <param name="attemptId">Attempt identifier.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<CodiQrAttempt?> GetForUpdateAsync(Guid attemptId, CancellationToken cancellationToken);

    /// <summary>Active attempts whose lifetime is over.</summary>
    /// <param name="now">Current time.</param>
    /// <param name="limit">Maximum rows.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<IReadOnlyList<CodiQrAttemptRef>> ListOverdueActiveAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken);

    /// <summary>Attempts the Worker must check with Pey now (active, or expired within the late-notice window, not checked recently).</summary>
    /// <param name="now">Current time.</param>
    /// <param name="timings">QR timings.</param>
    /// <param name="limit">Maximum rows.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<IReadOnlyList<CodiQrAttemptRef>> ListDueForCheckAsync(DateTimeOffset now, QrTimings timings, int limit, CancellationToken cancellationToken);

    /// <summary>Next value of the Pey reference sequence.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<long> NextNumRefSequenceAsync(CancellationToken cancellationToken);
}

/// <summary>Identifies an attempt and its participant, for the Worker's batch jobs.</summary>
/// <param name="AttemptId">Attempt identifier.</param>
/// <param name="ParticipantId">Participant identifier.</param>
/// <param name="BillId">Bill identifier.</param>
public sealed record CodiQrAttemptRef(Guid AttemptId, Guid ParticipantId, Guid BillId);

/// <summary>Immutable payments (insert and read only).</summary>
public interface IPaymentRepository
{
    /// <summary>True when Pey's transaction is already recorded.</summary>
    /// <param name="peyTransactionId">Pey transaction identifier.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<bool> ExistsAsync(string peyTransactionId, CancellationToken cancellationToken);

    /// <summary>Inserts the payment unless the Pey transaction already exists (idempotent).</summary>
    /// <param name="payment">Payment.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>False when it already existed.</returns>
    Task<bool> TryAddAsync(PaymentRecord payment, CancellationToken cancellationToken);

    /// <summary>Flagged payments of the bills created by the user, newest first.</summary>
    /// <param name="staffUserId">Authenticated staff user.</param>
    /// <param name="since">Only payments recorded after this time.</param>
    /// <param name="limit">Maximum rows.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<IReadOnlyList<PaymentAlert>> ListAlertsAsync(Guid staffUserId, DateTimeOffset since, int limit, CancellationToken cancellationToken);
}

/// <summary>A payment that arrived but does not match the bill; the staff must check it (<c>GET /api/payments/alerts</c>).</summary>
/// <param name="Id">Payment identifier.</param>
/// <param name="BillId">Bill.</param>
/// <param name="BillTitle">Title of the bill.</param>
/// <param name="ParticipantLabel">Person whose QR was paid.</param>
/// <param name="Reason">AMOUNT_MISMATCH, OVERPAID, ALREADY_PAID, BILL_CANCELLED or BILL_CLOSED.</param>
/// <param name="AmountPaid">Amount received.</param>
/// <param name="AmountExpected">Share of that person.</param>
/// <param name="PaidAt">Payment time.</param>
public sealed record PaymentAlert(
    Guid Id, Guid BillId, string BillTitle, string ParticipantLabel, string Reason, decimal AmountPaid, decimal AmountExpected,
    DateTimeOffset PaidAt);

/// <summary>A payment row.</summary>
/// <param name="Id">Identifier.</param>
/// <param name="CodiQrAttemptId">QR attempt, null when the QR is unknown.</param>
/// <param name="WebhookEventId">Webhook that reported it, null for reconciliation.</param>
/// <param name="Source">Webhook or reconciliation.</param>
/// <param name="PeyTransactionId">Pey transaction identifier (unique).</param>
/// <param name="CurrencyCode">Currency.</param>
/// <param name="Amount">Amount paid.</param>
/// <param name="PaidAt">Payment time.</param>
/// <param name="PeyTrackingKey">SPEI tracking key, if any.</param>
/// <param name="PayerBankCode">Payer's bank code, if any.</param>
/// <param name="UnexpectedReason">Set when flagged.</param>
public sealed record PaymentRecord(
    Guid Id, Guid? CodiQrAttemptId, Guid? WebhookEventId, PaymentSource Source, string PeyTransactionId, string CurrencyCode,
    decimal Amount, DateTimeOffset PaidAt, string? PeyTrackingKey, int? PayerBankCode, UnexpectedPaymentReason? UnexpectedReason);

/// <summary>Status of a stored webhook.</summary>
public enum WebhookEventStatus
{
    /// <summary>Stored, waiting for the Worker.</summary>
    Received = 1,

    /// <summary>Applied.</summary>
    Processed = 2,

    /// <summary>Event type we do not use.</summary>
    Ignored = 3,

    /// <summary>Could not be applied; see last_error.</summary>
    Failed = 4,
}

/// <summary>Webhook inbox: deduplicates by provider message id; payloads are encrypted at rest.</summary>
public interface IWebhookEventRepository
{
    /// <summary>Stores the webhook unless its message id was already received.</summary>
    /// <param name="webhook">Webhook data.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The stored id and whether it is new.</returns>
    Task<(Guid Id, bool IsNew)> AddIfNewAsync(IncomingWebhook webhook, CancellationToken cancellationToken);

    /// <summary>Reads and locks a stored webhook with its decrypted payload.</summary>
    /// <param name="id">Webhook identifier.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<StoredWebhook?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Updates the status and increments the attempt counter.</summary>
    /// <param name="id">Webhook identifier.</param>
    /// <param name="status">New status.</param>
    /// <param name="now">Current time.</param>
    /// <param name="error">Short error, without personal data.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task MarkAsync(Guid id, WebhookEventStatus status, DateTimeOffset now, string? error, CancellationToken cancellationToken);
}

/// <summary>A verified webhook to store.</summary>
/// <param name="Id">New identifier.</param>
/// <param name="ProviderMessageId">Header <c>webhook-id</c>.</param>
/// <param name="EventType">Payload <c>type</c>.</param>
/// <param name="Payload">Raw JSON body.</param>
/// <param name="ProviderTimestamp">Header <c>webhook-timestamp</c>.</param>
/// <param name="ReceivedAt">Reception time.</param>
/// <param name="Status">Initial status (Received or Ignored).</param>
public sealed record IncomingWebhook(
    Guid Id, string ProviderMessageId, string EventType, string Payload, DateTimeOffset ProviderTimestamp, DateTimeOffset ReceivedAt,
    WebhookEventStatus Status);

/// <summary>A stored webhook.</summary>
/// <param name="Id">Identifier.</param>
/// <param name="EventType">Event type.</param>
/// <param name="Payload">Decrypted JSON body.</param>
/// <param name="Status">Status.</param>
public sealed record StoredWebhook(Guid Id, string EventType, string Payload, WebhookEventStatus Status);

/// <summary>Business bank accounts that receive the money (single business, D10).</summary>
public interface IBankAccountRepository
{
    /// <summary>The default account.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<BankAccount?> GetDefaultAsync(CancellationToken cancellationToken);

    /// <summary>An account by id.</summary>
    /// <param name="id">Account identifier.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<BankAccount?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Every account.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<IReadOnlyList<BankAccount>> ListAsync(CancellationToken cancellationToken);
}

/// <summary>A business bank account registered in Pey.</summary>
/// <param name="Id">Our identifier.</param>
/// <param name="PeyBankAccountId">Pey's <c>bankAccountId</c>.</param>
/// <param name="Alias">Display name.</param>
/// <param name="ClabeLast4">Last four digits of the CLABE, if known.</param>
/// <param name="CodiStatus">CoDi status reported by Pey.</param>
/// <param name="IsDefault">Default account.</param>
public sealed record BankAccount(Guid Id, string PeyBankAccountId, string Alias, string? ClabeLast4, string CodiStatus, bool IsDefault);

/// <summary>Staff users (the only people with an account, D9).</summary>
public interface IStaffUserRepository
{
    /// <summary>Finds a user by e-mail (looked up by its keyed hash; the address itself is encrypted).</summary>
    /// <param name="email">E-mail address.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<StaffUser?> FindByEmailAsync(string email, CancellationToken cancellationToken);

    /// <summary>Finds a user by id.</summary>
    /// <param name="id">User identifier.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<StaffUser?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Inserts a user; the e-mail is encrypted and hashed by the implementation.</summary>
    /// <param name="user">User.</param>
    /// <param name="email">E-mail address.</param>
    /// <param name="termsAcceptedAt">When the user accepted the terms and privacy notice; null when not yet (seeded users).</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task AddAsync(StaffUser user, string email, DateTimeOffset? termsAcceptedAt, CancellationToken cancellationToken);

    /// <summary>Appends one acceptance of the terms and privacy notice to the history (LFPDPPP evidence).</summary>
    /// <param name="userId">User identifier.</param>
    /// <param name="acceptedAt">Acceptance time.</param>
    /// <param name="clientIp">Client IP; stored only as a keyed hash.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task AddPrivacyConsentAsync(Guid userId, DateTimeOffset acceptedAt, string? clientIp, CancellationToken cancellationToken);

    /// <summary>Sets the terms flag of an active user that has not accepted yet.</summary>
    /// <param name="id">User identifier.</param>
    /// <param name="acceptedAt">Acceptance time.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>True when the flag changed; false when it was already set or the user is not active.</returns>
    Task<bool> AcceptTermsAsync(Guid id, DateTimeOffset acceptedAt, CancellationToken cancellationToken);

    /// <summary>Reads the terms flag of an active user.</summary>
    /// <param name="id">User identifier.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The flag, or null when the user does not exist, is disabled or deleted.</returns>
    Task<bool?> GetTermsAcceptedAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Reads the profile of an active user, decrypting the e-mail address.</summary>
    /// <param name="id">User identifier.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The profile, or null when the user does not exist, is disabled or deleted.</returns>
    Task<StaffProfile?> GetProfileAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Changes the display name.</summary>
    /// <param name="id">User identifier.</param>
    /// <param name="displayName">New name, already validated.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task UpdateDisplayNameAsync(Guid id, string displayName, CancellationToken cancellationToken);

    /// <summary>Replaces the password hash (administrator command).</summary>
    /// <param name="id">User identifier.</param>
    /// <param name="passwordHash">Argon2id hash.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task UpdatePasswordHashAsync(Guid id, string passwordHash, CancellationToken cancellationToken);

    /// <summary>Changes the e-mail address; the implementation encrypts it and recomputes its hash.</summary>
    /// <param name="id">User identifier.</param>
    /// <param name="email">New address, already normalised.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task UpdateEmailAsync(Guid id, string email, CancellationToken cancellationToken);
}

/// <summary>What a staff user sees of their own account.</summary>
/// <param name="Id">Identifier.</param>
/// <param name="DisplayName">Name shown in the app.</param>
/// <param name="Email">E-mail address, decrypted.</param>
/// <param name="TermsAccepted">
/// True when the user accepted the terms and privacy notice. While false, the API only answers the profile,
/// the acceptance of the terms, refresh and logout.
/// </param>
public sealed record StaffProfile(Guid Id, string DisplayName, string Email, bool TermsAccepted);

/// <summary>A staff user.</summary>
/// <param name="Id">Identifier.</param>
/// <param name="DisplayName">Name shown in the app.</param>
/// <param name="PasswordHash">Argon2id hash in PHC format.</param>
/// <param name="IsActive">False when disabled or deleted.</param>
public sealed record StaffUser(Guid Id, string DisplayName, string PasswordHash, bool IsActive);

/// <summary>Rotating refresh tokens; only their SHA-256 hash is stored.</summary>
public interface IRefreshTokenRepository
{
    /// <summary>Inserts a token.</summary>
    /// <param name="token">Token row.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task AddAsync(RefreshTokenRecord token, CancellationToken cancellationToken);

    /// <summary>Reads and locks a token by hash.</summary>
    /// <param name="tokenHash">SHA-256 of the token.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<RefreshTokenRecord?> GetByHashForUpdateAsync(byte[] tokenHash, CancellationToken cancellationToken);

    /// <summary>Revokes one token.</summary>
    /// <param name="id">Token identifier.</param>
    /// <param name="now">Revocation time.</param>
    /// <param name="replacedById">New token when rotating.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task RevokeAsync(Guid id, DateTimeOffset now, Guid? replacedById, CancellationToken cancellationToken);

}

/// <summary>A refresh token row.</summary>
/// <param name="Id">Identifier.</param>
/// <param name="StaffUserId">Owner.</param>
/// <param name="TokenHash">SHA-256 of the token.</param>
/// <param name="IssuedAt">Issue time.</param>
/// <param name="ExpiresAt">Expiry time.</param>
/// <param name="RevokedAt">Revocation time.</param>
/// <param name="SessionId">Session (phone) the token belongs to; null for tokens issued before sessions existed.</param>
/// <param name="ReplacedById">Token that replaced it when it was rotated; null when it was closed by a logout or a new login.</param>
public sealed record RefreshTokenRecord(
    Guid Id, Guid StaffUserId, byte[] TokenHash, DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt, DateTimeOffset? RevokedAt,
    Guid? SessionId = null, Guid? ReplacedById = null);

/// <summary>
/// Sessions of staff users, one per phone (decided 10-dec-2026). Revoking a session also revokes its refresh
/// tokens, so one phone can be signed out without touching the others.
/// </summary>
public interface IStaffSessionRepository
{
    /// <summary>Inserts a session; the device key is stored only as a keyed hash.</summary>
    /// <param name="session">New session.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task AddAsync(StaffSession session, CancellationToken cancellationToken);

    /// <summary>Revokes the open sessions of the user on one phone (a new login on that phone replaces them).</summary>
    /// <param name="staffUserId">User identifier.</param>
    /// <param name="deviceKey">Device key (<see cref="Auth.DeviceInfo.Key"/>).</param>
    /// <param name="now">Revocation time.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task RevokeDeviceAsync(Guid staffUserId, string deviceKey, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Records that the session was used (on every refresh).</summary>
    /// <param name="sessionId">Session identifier.</param>
    /// <param name="now">Time of use.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task TouchAsync(Guid sessionId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Revokes one session and its tokens (logout).</summary>
    /// <param name="sessionId">Session identifier.</param>
    /// <param name="now">Revocation time.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task RevokeAsync(Guid sessionId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Revokes every session and token of the user (refresh token reuse detected).</summary>
    /// <param name="staffUserId">User identifier.</param>
    /// <param name="now">Revocation time.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task RevokeAllAsync(Guid staffUserId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Revokes every session and token of the user except one session (e-mail change).</summary>
    /// <param name="staffUserId">User identifier.</param>
    /// <param name="keepSessionId">Session that stays open.</param>
    /// <param name="now">Revocation time.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task RevokeAllExceptAsync(Guid staffUserId, Guid keepSessionId, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>A session of a staff user on one phone.</summary>
/// <param name="Id">Identifier; it is also the <c>sid</c> claim of every access token of the session.</param>
/// <param name="StaffUserId">Owner.</param>
/// <param name="DeviceKey">Device key; stored only as a keyed hash.</param>
/// <param name="DeviceLabel">Model and system the app reported (for example "Samsung SM-A546E - Android 14"), or null.</param>
/// <param name="CreatedAt">Login time.</param>
public sealed record StaffSession(Guid Id, Guid StaffUserId, string DeviceKey, string? DeviceLabel, DateTimeOffset CreatedAt);

/// <summary>Wrong passwords per e-mail and phone (brute-force protection that never closes open sessions).</summary>
public interface ILoginFailureRepository
{
    /// <summary>Counts the recent failures of an e-mail, on one phone and on all phones.</summary>
    /// <param name="email">E-mail typed in the login (hashed by the implementation; it may not belong to anyone).</param>
    /// <param name="deviceKey">Device key.</param>
    /// <param name="since">Start of the window.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<LoginFailureStats> GetStatsAsync(string email, string deviceKey, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>Records one failure and deletes a batch of failures older than a day.</summary>
    /// <param name="email">E-mail typed in the login.</param>
    /// <param name="deviceKey">Device key.</param>
    /// <param name="failedAt">Failure time.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task AddAsync(string email, string deviceKey, DateTimeOffset failedAt, CancellationToken cancellationToken);

    /// <summary>Forgets the failures of an e-mail on one phone (after a successful login there).</summary>
    /// <param name="email">E-mail.</param>
    /// <param name="deviceKey">Device key.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task ClearAsync(string email, string deviceKey, CancellationToken cancellationToken);
}

/// <summary>Recent failed logins of an e-mail.</summary>
/// <param name="DeviceFailures">Failures from this phone.</param>
/// <param name="DeviceLastFailure">Last failure from this phone.</param>
/// <param name="EmailFailures">Failures from any phone.</param>
/// <param name="EmailLastFailure">Last failure from any phone.</param>
public sealed record LoginFailureStats(int DeviceFailures, DateTimeOffset? DeviceLastFailure, int EmailFailures, DateTimeOffset? EmailLastFailure);

/// <summary>Append-only audit trail.</summary>
public interface IAuditLog
{
    /// <summary>Writes an entry in the current transaction.</summary>
    /// <param name="entry">Entry.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task WriteAsync(AuditEntry entry, CancellationToken cancellationToken);
}

/// <summary>An audit entry. The client IP is hashed by the implementation, never stored in clear.</summary>
/// <param name="ActorUserId">Staff user, null for system actions.</param>
/// <param name="Action">Action code, e.g. <c>QR_ISSUED</c>.</param>
/// <param name="EntityType">Entity type, e.g. <c>bill</c>.</param>
/// <param name="EntityId">Entity identifier.</param>
/// <param name="ClientIp">Client IP address, if any.</param>
/// <param name="Details">Small set of non-personal details.</param>
public sealed record AuditEntry(
    Guid? ActorUserId, string Action, string EntityType, Guid? EntityId, string? ClientIp, IReadOnlyDictionary<string, string>? Details = null);
