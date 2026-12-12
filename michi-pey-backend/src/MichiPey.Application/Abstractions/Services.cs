namespace MichiPey.Application.Abstractions;

/// <summary>
/// Port to Pey's CoDi API (https://docs.pey.mx). Only the backend talks to Pey; the Flutter app only
/// draws the QR text this backend returns (D21).
/// </summary>
public interface IPeyClient
{
    /// <summary><c>POST /codi/qr</c>. Not retried automatically: a retry could create two QRs.</summary>
    /// <param name="request">QR data.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <exception cref="PeyException">Pey rejected the request or is unavailable.</exception>
    Task<PeyCreatedQr> CreateCodiQrAsync(PeyCreateQrRequest request, CancellationToken cancellationToken);

    /// <summary><c>GET /transaction/codi/qr/{id}</c>: every transaction of a QR (all pages).</summary>
    /// <param name="peyCodiQrId">IDC of the QR.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <exception cref="PeyException">Pey rejected the request or is unavailable.</exception>
    Task<IReadOnlyList<PeyQrTransaction>> GetQrTransactionsAsync(string peyCodiQrId, CancellationToken cancellationToken);
}

/// <summary>Data to create a CoDi QR.</summary>
/// <param name="Amount">Amount in MXN.</param>
/// <param name="Concept">Text shown to the payer by their bank app.</param>
/// <param name="ExpirationSeconds">QR lifetime (D15: 1200).</param>
/// <param name="NumRef">Reference number, 1 to 7 digits.</param>
/// <param name="PeyBankAccountId">Receiving account (<c>bankAccountId</c>).</param>
/// <param name="Metadata">Our identifiers, returned by Pey as <c>externalMetadata</c>. No personal data.</param>
public sealed record PeyCreateQrRequest(
    decimal Amount, string Concept, int ExpirationSeconds, string NumRef, string PeyBankAccountId, IReadOnlyDictionary<string, string> Metadata);

/// <summary>Pey's response to a QR creation.</summary>
/// <param name="PeyCodiQrId">IDC assigned by Banxico (<c>id</c>).</param>
/// <param name="QrString">Text to encode in the QR, used verbatim.</param>
public sealed record PeyCreatedQr(string PeyCodiQrId, string QrString);

/// <summary>One transaction of a QR as reported by Pey.</summary>
/// <param name="TransactionId">Pey transaction identifier (ULID).</param>
/// <param name="IsPaid">True when Pey reports status PAID.</param>
/// <param name="Amount">Amount.</param>
/// <param name="CurrencyCode">ISO 4217 code.</param>
/// <param name="PaidAt">Payment time, when paid.</param>
public sealed record PeyQrTransaction(string TransactionId, bool IsPaid, decimal Amount, string CurrencyCode, DateTimeOffset? PaidAt);

/// <summary>Pey returned an error or could not be reached.</summary>
public sealed class PeyException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="message">Description without secrets.</param>
    /// <param name="statusCode">HTTP status, or null when Pey was unreachable.</param>
    /// <param name="errorCode">Pey error code, e.g. <c>INVALID_AMOUNT</c>.</param>
    /// <param name="innerException">Cause.</param>
    public PeyException(string message, int? statusCode, string? errorCode, Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
        ErrorCode = errorCode;
    }

    /// <summary>HTTP status returned by Pey, or null when unreachable.</summary>
    public int? StatusCode { get; }

    /// <summary>Pey error code.</summary>
    public string? ErrorCode { get; }

    /// <summary>Error code used when the API key is missing in the configuration.</summary>
    public const string NotConfigured = "NOT_CONFIGURED";

    /// <summary>True for timeouts, network errors and 5xx: worth retrying later. A missing API key is not.</summary>
    public bool IsTransient => StatusCode >= 500 || (StatusCode is null && ErrorCode != NotConfigured);
}

/// <summary>Reads the payload of Pey's <c>codi.qr.payment_received</c> webhook.</summary>
public interface IPeyWebhookPayloadReader
{
    /// <summary>Extracts the event type of any Pey webhook body.</summary>
    /// <param name="json">Raw body.</param>
    /// <returns>The <c>type</c> value, or null when the body is not valid.</returns>
    string? ReadEventType(string json);

    /// <summary>Parses a payment notice.</summary>
    /// <param name="json">Raw body.</param>
    /// <returns>The notice, or null when the body is not a valid payment event.</returns>
    PaymentNotice? ReadPaymentReceived(string json);
}

/// <summary>A payment reported by Pey (webhook or transaction query).</summary>
/// <param name="PeyTransactionId">Pey transaction identifier.</param>
/// <param name="PeyCodiQrId">IDC of the QR paid.</param>
/// <param name="Amount">Amount paid.</param>
/// <param name="CurrencyCode">ISO 4217 code.</param>
/// <param name="PaidAt">Payment time.</param>
/// <param name="TrackingKey">SPEI tracking key, if any.</param>
/// <param name="PayerBankCode">Payer's bank code, if any. The payer's CLABE is never read (D20).</param>
public sealed record PaymentNotice(
    string PeyTransactionId, string PeyCodiQrId, decimal Amount, string CurrencyCode, DateTimeOffset PaidAt, string? TrackingKey, int? PayerBankCode);

/// <summary>Publishes integration messages through the transactional outbox of the current unit of work.</summary>
public interface IIntegrationEventPublisher
{
    /// <summary>Queues a message; it is sent only if the transaction commits.</summary>
    /// <typeparam name="T">Message type from <c>MichiPey.Application.Messages</c>.</typeparam>
    /// <param name="message">Message.</param>
    ValueTask PublishAsync<T>(T message)
        where T : class;
}

/// <summary>Argon2id password hashing.</summary>
public interface IPasswordHasher
{
    /// <summary>Hashes a password with a random salt, in PHC string format.</summary>
    /// <param name="password">Password.</param>
    string Hash(string password);

    /// <summary>Verifies a password in constant time.</summary>
    /// <param name="password">Password.</param>
    /// <param name="encodedHash">PHC string.</param>
    bool Verify(string password, string encodedHash);

    /// <summary>Spends the same time as a verification, for unknown users (no user enumeration by timing).</summary>
    /// <param name="password">Password.</param>
    void VerifyDummy(string password);
}

/// <summary>Issues short-lived JWT access tokens (ES256).</summary>
public interface IAccessTokenIssuer
{
    /// <summary>Creates an access token for the user.</summary>
    /// <param name="user">User.</param>
    /// <param name="sessionId">Session (phone) of the token; goes in the <c>sid</c> claim and stays the same across refreshes.</param>
    /// <param name="now">Current time.</param>
    AccessToken Issue(StaffUser user, Guid sessionId, DateTimeOffset now);
}

/// <summary>A signed access token.</summary>
/// <param name="Token">Compact JWT.</param>
/// <param name="ExpiresAt">Expiry time.</param>
public sealed record AccessToken(string Token, DateTimeOffset ExpiresAt);

/// <summary>Creates opaque refresh tokens and their hashes.</summary>
public interface IRefreshTokenFactory
{
    /// <summary>Creates a random 256-bit token.</summary>
    /// <returns>The token for the client and its SHA-256 hash for the database.</returns>
    (string Token, byte[] Hash) Create();

    /// <summary>Hashes a token received from a client.</summary>
    /// <param name="token">Token.</param>
    byte[] Hash(string token);
}
