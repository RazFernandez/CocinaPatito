using MichiPey.Domain.Common;
using MichiPey.Domain.Payments;

namespace MichiPey.Domain.CodiQr;

/// <summary>Status of one QR attempt (D16).</summary>
public enum QrAttemptStatus
{
    /// <summary>Can be scanned and paid. Only one per participant.</summary>
    Active = 1,

    /// <summary>Paid. Burned.</summary>
    Paid = 2,

    /// <summary>Its 20 minutes ran out. Burned.</summary>
    Expired = 3,

    /// <summary>The staff asked for a new QR for the same person. Burned.</summary>
    Replaced = 4,

    /// <summary>The bill was cancelled or closed. Burned.</summary>
    Cancelled = 5,
}

/// <summary>
/// One CoDi QR issued through Pey for a participant. The scannable text exists only while the attempt
/// is <see cref="QrAttemptStatus.Active"/>; burning it erases the text and keeps the history row (D16).
/// </summary>
/// <example>
/// <code>
/// var attempt = CodiQrAttempt.Issue(id, participantId, "35a13c183a", qrString, 333.34m, numRef, sentAt, timings);
/// attempt.ExpiresAt;                     // sentAt + 20 min (D15)
/// attempt.Burn(QrAttemptStatus.Replaced, now);
/// attempt.QrString;                      // null
/// </code>
/// </example>
public sealed class CodiQrAttempt
{
    private CodiQrAttempt(
        Guid id, Guid participantId, string peyCodiQrId, string? qrString, decimal amountRequested, PeyNumRef numRef,
        QrAttemptStatus status, DateTimeOffset issuedAt, DateTimeOffset expiresAt, DateTimeOffset? burnedAt, DateTimeOffset? lastCheckedAt)
    {
        Id = id;
        ParticipantId = participantId;
        PeyCodiQrId = peyCodiQrId;
        QrString = qrString;
        AmountRequested = amountRequested;
        NumRef = numRef;
        Status = status;
        IssuedAt = issuedAt;
        ExpiresAt = expiresAt;
        BurnedAt = burnedAt;
        LastCheckedAt = lastCheckedAt;
    }

    /// <summary>Identifier (UUIDv7); also sent to Pey in the QR metadata.</summary>
    public Guid Id { get; }

    /// <summary>Participant this QR charges.</summary>
    public Guid ParticipantId { get; }

    /// <summary>IDC assigned by Banxico and returned by Pey as <c>id</c>.</summary>
    public string PeyCodiQrId { get; }

    /// <summary>Text to encode in the QR, exactly as Pey returned it. Null once burned.</summary>
    public string? QrString { get; private set; }

    /// <summary>Amount requested in the QR.</summary>
    public decimal AmountRequested { get; }

    /// <summary>Reference number sent to Pey.</summary>
    public PeyNumRef NumRef { get; }

    /// <summary>Current status.</summary>
    public QrAttemptStatus Status { get; private set; }

    /// <summary>When the request to Pey was sent; the 20 minutes count from here (D15).</summary>
    public DateTimeOffset IssuedAt { get; }

    /// <summary><see cref="IssuedAt"/> plus the QR lifetime.</summary>
    public DateTimeOffset ExpiresAt { get; }

    /// <summary>When the scannable text was erased.</summary>
    public DateTimeOffset? BurnedAt { get; private set; }

    /// <summary>Last time the Worker asked Pey about this QR.</summary>
    public DateTimeOffset? LastCheckedAt { get; private set; }

    /// <summary>True while it can be scanned.</summary>
    public bool IsActive => Status == QrAttemptStatus.Active;

    /// <summary>Creates an active attempt from Pey's response.</summary>
    /// <param name="id">Attempt identifier, generated before calling Pey.</param>
    /// <param name="participantId">Participant charged.</param>
    /// <param name="peyCodiQrId">IDC returned by Pey.</param>
    /// <param name="qrString">QR text returned by Pey, used verbatim.</param>
    /// <param name="amountRequested">Amount of the QR.</param>
    /// <param name="numRef">Reference number sent to Pey.</param>
    /// <param name="requestSentAt">When the request to Pey was sent.</param>
    /// <param name="timings">QR timing settings.</param>
    public static CodiQrAttempt Issue(
        Guid id, Guid participantId, string peyCodiQrId, string qrString, decimal amountRequested, PeyNumRef numRef,
        DateTimeOffset requestSentAt, QrTimings timings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(peyCodiQrId);
        ArgumentException.ThrowIfNullOrWhiteSpace(qrString);
        ArgumentNullException.ThrowIfNull(timings);
        return new CodiQrAttempt(id, participantId, peyCodiQrId, qrString, Money.EnsureValidAmount(amountRequested), numRef,
            QrAttemptStatus.Active, requestSentAt, requestSentAt + timings.Lifetime, null, null);
    }

    /// <summary>Rebuilds an attempt read from the database.</summary>
    /// <param name="state">Persisted values.</param>
    public static CodiQrAttempt Rehydrate(CodiQrAttemptState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new CodiQrAttempt(state.Id, state.ParticipantId, state.PeyCodiQrId, state.QrString, state.AmountRequested, state.NumRef,
            state.Status, state.IssuedAt, state.ExpiresAt, state.BurnedAt, state.LastCheckedAt);
    }

    /// <summary>True when the lifetime is over at <paramref name="now"/>.</summary>
    /// <param name="now">Current time.</param>
    public bool HasExpired(DateTimeOffset now) => now >= ExpiresAt;

    /// <summary>
    /// True while the Worker must keep asking Pey about this QR: until the late-notice window after its expiry
    /// ends (D15). It includes replaced and cancelled QRs: Pey cannot revoke a QR, so somebody who already had it
    /// on the phone can still pay it.
    /// </summary>
    /// <param name="now">Current time.</param>
    /// <param name="timings">QR timing settings.</param>
    public bool IsWatched(DateTimeOffset now, QrTimings timings)
    {
        ArgumentNullException.ThrowIfNull(timings);
        return Status == QrAttemptStatus.Active
            || (Status != QrAttemptStatus.Paid && now < ExpiresAt + timings.LateNoticeWindow);
    }

    /// <summary>Burns an active attempt: erases the scannable text and records why.</summary>
    /// <param name="reason">Paid, Expired, Replaced or Cancelled.</param>
    /// <param name="now">Current time.</param>
    /// <exception cref="DomainException"><c>QR_ATTEMPT_NOT_ACTIVE</c>.</exception>
    public void Burn(QrAttemptStatus reason, DateTimeOffset now)
    {
        if (reason == QrAttemptStatus.Active)
        {
            throw new ArgumentOutOfRangeException(nameof(reason), reason, "A QR cannot be burned as active.");
        }

        if (!IsActive)
        {
            throw new DomainException(DomainErrors.QrAttemptNotActive, "Only an active QR can be burned.");
        }

        Status = reason;
        QrString = null;
        BurnedAt = now;
    }

    /// <summary>
    /// Records that this QR was paid. An active QR is burned; an already burned one (expired, replaced,
    /// cancelled) keeps its burn time and only changes status, because the money did arrive.
    /// </summary>
    /// <param name="now">Current time.</param>
    public void MarkPaid(DateTimeOffset now)
    {
        if (IsActive)
        {
            Burn(QrAttemptStatus.Paid, now);
        }
        else
        {
            Status = QrAttemptStatus.Paid;
        }
    }

    /// <summary>Records a check with Pey.</summary>
    /// <param name="now">Current time.</param>
    public void MarkChecked(DateTimeOffset now) => LastCheckedAt = now;
}

/// <summary>Persisted values of a QR attempt.</summary>
/// <param name="Id">Identifier.</param>
/// <param name="ParticipantId">Participant.</param>
/// <param name="PeyCodiQrId">IDC.</param>
/// <param name="QrString">Decrypted QR text, or null when burned.</param>
/// <param name="AmountRequested">Amount.</param>
/// <param name="NumRef">Reference number.</param>
/// <param name="Status">Status.</param>
/// <param name="IssuedAt">Issue time.</param>
/// <param name="ExpiresAt">Expiry time.</param>
/// <param name="BurnedAt">Burn time.</param>
/// <param name="LastCheckedAt">Last check with Pey.</param>
public sealed record CodiQrAttemptState(
    Guid Id, Guid ParticipantId, string PeyCodiQrId, string? QrString, decimal AmountRequested, PeyNumRef NumRef,
    QrAttemptStatus Status, DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt, DateTimeOffset? BurnedAt, DateTimeOffset? LastCheckedAt);
