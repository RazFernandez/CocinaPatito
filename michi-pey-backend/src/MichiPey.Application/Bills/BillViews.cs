using MichiPey.Application.Abstractions;
using MichiPey.Domain.Bills;
using MichiPey.Domain.CodiQr;

namespace MichiPey.Application.Bills;

/// <summary>Read model of a bill returned by the API and pushed over SSE.</summary>
/// <param name="Id">Bill identifier.</param>
/// <param name="Title">Title.</param>
/// <param name="Status">OPEN, SETTLED, CANCELLED or CLOSED.</param>
/// <param name="CurrencyCode">Currency.</param>
/// <param name="TotalAmount">Total.</param>
/// <param name="PaidAmount">Sum of paid shares.</param>
/// <param name="PendingAmount">Sum of pending shares.</param>
/// <param name="SplitMethod">EQUAL or CUSTOM.</param>
/// <param name="CreatedAt">Creation time.</param>
/// <param name="SettledAt">Settlement time.</param>
/// <param name="CancelledAt">Cancellation time.</param>
/// <param name="ClosedAt">When the staff closed it with somebody still pending.</param>
/// <param name="Participants">Participants by position.</param>
public sealed record BillView(
    Guid Id, string Title, string Status, string CurrencyCode, decimal TotalAmount, decimal PaidAmount, decimal PendingAmount,
    string SplitMethod, DateTimeOffset CreatedAt, DateTimeOffset? SettledAt, DateTimeOffset? CancelledAt,
    DateTimeOffset? ClosedAt, IReadOnlyList<ParticipantView> Participants);

/// <summary>A participant in <see cref="BillView"/>.</summary>
/// <param name="Id">Participant identifier.</param>
/// <param name="Position">Position 1 to 20.</param>
/// <param name="Label">Label.</param>
/// <param name="ShareAmount">Share.</param>
/// <param name="Status">PENDING or PAID.</param>
/// <param name="PaidAt">Payment time.</param>
/// <param name="ActiveQr">QR that can be scanned now, if any.</param>
/// <param name="NextQrAvailableAt">Earliest time a new QR can be requested (D17).</param>
public sealed record ParticipantView(
    Guid Id, int Position, string Label, decimal ShareAmount, string Status, DateTimeOffset? PaidAt, QrView? ActiveQr,
    DateTimeOffset? NextQrAvailableAt);

/// <summary>An active CoDi QR. The app draws <see cref="QrString"/> verbatim as a QR code (D21).</summary>
/// <param name="AttemptId">Attempt identifier.</param>
/// <param name="QrString">Text to encode.</param>
/// <param name="Amount">Amount.</param>
/// <param name="IssuedAt">Issue time.</param>
/// <param name="ExpiresAt">Expiry time.</param>
public sealed record QrView(Guid AttemptId, string QrString, decimal Amount, DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt);

/// <summary>Builds <see cref="BillView"/> from the domain.</summary>
public static class BillViewBuilder
{
    /// <summary>Wire value of a status enum (upper case, as stored in the database).</summary>
    /// <param name="status">Status.</param>
    public static string ToWire(BillStatus status) => status.ToString().ToUpperInvariant();

    /// <summary>Builds the read model.</summary>
    /// <param name="bill">Bill.</param>
    /// <param name="activeAttempts">Active QR attempts of the bill.</param>
    /// <param name="latestIssuedAt">Latest issue time per participant.</param>
    /// <param name="timings">QR timings.</param>
    /// <param name="now">Current time.</param>
    public static BillView Build(
        Bill bill, IReadOnlyList<CodiQrAttempt> activeAttempts, IReadOnlyDictionary<Guid, DateTimeOffset> latestIssuedAt, QrTimings timings,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(bill);
        ArgumentNullException.ThrowIfNull(activeAttempts);
        ArgumentNullException.ThrowIfNull(latestIssuedAt);
        ArgumentNullException.ThrowIfNull(timings);

        var participants = bill.Participants.Select(p =>
        {
            var active = activeAttempts.FirstOrDefault(a => a.ParticipantId == p.Id && a.IsActive && !a.HasExpired(now));
            DateTimeOffset? nextQr = null;
            if (!p.IsPaid && bill.IsOpen && latestIssuedAt.TryGetValue(p.Id, out var last))
            {
                var candidate = last + timings.MinReissueInterval;
                nextQr = candidate > now ? candidate : null;
            }

            return new ParticipantView(
                p.Id, p.Position, p.Label, p.ShareAmount, p.Status.ToString().ToUpperInvariant(), p.PaidAt,
                active is { QrString: not null } ? ToView(active) : null, nextQr);
        }).ToList();

        return new BillView(
            bill.Id, bill.Title, ToWire(bill.Status), bill.CurrencyCode, bill.TotalAmount, bill.PaidAmount, bill.TotalAmount - bill.PaidAmount,
            bill.SplitMethod.ToString().ToUpperInvariant(), bill.CreatedAt, bill.SettledAt, bill.CancelledAt, bill.ClosedAt,
            participants);
    }

    /// <summary>Read model of an active attempt.</summary>
    /// <param name="attempt">Active attempt with its QR text.</param>
    public static QrView ToView(CodiQrAttempt attempt)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        return new QrView(attempt.Id, attempt.QrString ?? string.Empty, attempt.AmountRequested, attempt.IssuedAt, attempt.ExpiresAt);
    }
}

/// <summary>
/// Reads bills for the API (read-only transaction, always rolled back). Each staff user only sees the bills they
/// created (decided 10-dec-2026): another user's bill reads as if it did not exist.
/// </summary>
/// <param name="uow">Unit of work.</param>
/// <param name="bills">Bill repository.</param>
/// <param name="attempts">QR attempt repository.</param>
/// <param name="timings">QR timings.</param>
/// <param name="clock">Clock.</param>
public sealed class BillQueries(IUnitOfWork uow, IBillRepository bills, ICodiQrAttemptRepository attempts, QrTimings timings, TimeProvider clock)
{
    /// <summary>Largest number of bills returned by <see cref="ListOpenAsync"/>.</summary>
    public const int MaxListed = 50;

    /// <summary>Returns the bill with its participants and active QRs.</summary>
    /// <param name="billId">Bill identifier.</param>
    /// <param name="staffUserId">Authenticated staff user.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The bill, or null when it does not exist or another user created it.</returns>
    public async Task<BillView?> GetAsync(Guid billId, Guid staffUserId, CancellationToken cancellationToken)
    {
        await uow.BeginAsync(cancellationToken);
        try
        {
            var bill = await bills.GetAsync(billId, cancellationToken);
            if (bill is null || bill.CreatedByUserId != staffUserId)
            {
                return null;
            }

            var active = await attempts.ListActiveByBillAsync(billId, cancellationToken);
            var latest = await attempts.GetLatestIssuedAtByBillAsync(billId, cancellationToken);
            return BillViewBuilder.Build(bill, active, latest, timings, clock.GetUtcNow());
        }
        finally
        {
            await uow.RollbackAsync(cancellationToken);
        }
    }

    /// <summary>Open bills of the user, newest first, at most <see cref="MaxListed"/>.</summary>
    /// <param name="staffUserId">Authenticated staff user.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public async Task<IReadOnlyList<BillSummary>> ListOpenAsync(Guid staffUserId, CancellationToken cancellationToken)
    {
        await uow.BeginAsync(cancellationToken);
        try
        {
            return await bills.ListOpenByCreatorAsync(staffUserId, MaxListed, cancellationToken);
        }
        finally
        {
            await uow.RollbackAsync(cancellationToken);
        }
    }
}
