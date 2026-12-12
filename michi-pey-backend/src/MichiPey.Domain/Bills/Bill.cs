using MichiPey.Domain.Common;
using MichiPey.Domain.Splitting;

namespace MichiPey.Domain.Bills;

/// <summary>
/// Aggregate root: a bill split among 1 to 20 people, each paying their share with their own CoDi QR.
/// The bill is settled automatically when the last participant pays.
/// </summary>
/// <example>
/// <code>
/// var bill = Bill.Create(new NewBill(staffId, accountId, "MXN", "Mesa 4", 1000m, SplitMethod.Equal,
///     [new(null, null), new("Ana", null), new(null, null)]), now, newId);
/// bill.Participants[0].ShareAmount; // 333.34
/// bill.Participants[1].Label;       // "Ana"
/// </code>
/// </example>
public sealed class Bill
{
    /// <summary>Maximum title length.</summary>
    public const int MaxTitleLength = 80;

    private readonly List<BillParticipant> _participants;

    private Bill(BillState state, List<BillParticipant> participants)
    {
        Id = state.Id;
        CreatedByUserId = state.CreatedByUserId;
        ReceivingBankAccountId = state.ReceivingBankAccountId;
        CurrencyCode = state.CurrencyCode;
        Title = state.Title;
        TotalAmount = state.TotalAmount;
        SplitMethod = state.SplitMethod;
        Status = state.Status;
        CreatedAt = state.CreatedAt;
        SettledAt = state.SettledAt;
        CancelledAt = state.CancelledAt;
        ClosedAt = state.ClosedAt;
        _participants = participants;
    }

    /// <summary>Identifier (UUIDv7).</summary>
    public Guid Id { get; }

    /// <summary>Staff user who created the bill.</summary>
    public Guid CreatedByUserId { get; }

    /// <summary>Business bank account that receives the money.</summary>
    public Guid ReceivingBankAccountId { get; }

    /// <summary>ISO 4217 code (MXN).</summary>
    public string CurrencyCode { get; }

    /// <summary>Short description, e.g. "Mesa 4".</summary>
    public string Title { get; }

    /// <summary>Bill total; equals the sum of the shares.</summary>
    public decimal TotalAmount { get; }

    /// <summary>How the total was divided.</summary>
    public SplitMethod SplitMethod { get; }

    /// <summary>Life-cycle status.</summary>
    public BillStatus Status { get; private set; }

    /// <summary>Creation time.</summary>
    public DateTimeOffset CreatedAt { get; }

    /// <summary>When the last participant paid.</summary>
    public DateTimeOffset? SettledAt { get; private set; }

    /// <summary>When the bill was cancelled.</summary>
    public DateTimeOffset? CancelledAt { get; private set; }

    /// <summary>When the staff closed the bill with somebody still pending.</summary>
    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>Participants ordered by position.</summary>
    public IReadOnlyList<BillParticipant> Participants => _participants;

    /// <summary>Sum of the shares already paid.</summary>
    public decimal PaidAmount => _participants.Where(p => p.IsPaid).Sum(p => p.ShareAmount);

    /// <summary>True while payments are accepted.</summary>
    public bool IsOpen => Status == BillStatus.Open;

    /// <summary>Creates a bill and computes every share.</summary>
    /// <param name="input">Bill data.</param>
    /// <param name="now">Creation time.</param>
    /// <param name="newId">Identifier factory (UUIDv7).</param>
    /// <exception cref="DomainException">Any split, amount or text rule fails.</exception>
    public static Bill Create(NewBill input, DateTimeOffset now, Func<Guid> newId)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(newId);
        var currency = Money.EnsureSupportedCurrency(input.CurrencyCode);
        var title = TextRules.Require(input.Title, MaxTitleLength, "title");
        var drafts = input.Participants ?? [];
        var shares = ComputeShares(input.SplitMethod, input.TotalAmount, drafts);

        var participants = drafts
            .Select((draft, index) => new BillParticipant(
                newId(), index + 1, BillParticipant.NormaliseLabel(draft.Label, index + 1), shares[index], ParticipantStatus.Pending, null))
            .ToList();

        var state = new BillState(newId(), input.CreatedByUserId, input.ReceivingBankAccountId, currency, title,
            Money.EnsureValidAmount(input.TotalAmount), input.SplitMethod, BillStatus.Open, now, null, null);
        return new Bill(state, participants);
    }

    /// <summary>Rebuilds a bill read from the database (no rule is re-evaluated).</summary>
    /// <param name="state">Persisted values.</param>
    /// <param name="participants">Persisted participants.</param>
    public static Bill Rehydrate(BillState state, IEnumerable<BillParticipant> participants)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(participants);
        return new Bill(state, [.. participants.OrderBy(p => p.Position)]);
    }

    /// <summary>Finds a participant of this bill.</summary>
    /// <param name="participantId">Participant identifier.</param>
    /// <exception cref="DomainException"><c>PARTICIPANT_NOT_FOUND</c>.</exception>
    public BillParticipant GetParticipant(Guid participantId) =>
        _participants.Find(p => p.Id == participantId)
        ?? throw new DomainException(DomainErrors.ParticipantNotFound, "The participant does not belong to this bill.");

    /// <summary>Throws <c>BILL_NOT_OPEN</c> unless the bill accepts payments.</summary>
    public void EnsureOpen()
    {
        if (!IsOpen)
        {
            throw new DomainException(DomainErrors.BillNotOpen, "The bill is settled, cancelled or closed.");
        }
    }

    /// <summary>Checks that a QR can be issued for the participant: bill open and participant pending.</summary>
    /// <param name="participantId">Participant identifier.</param>
    /// <returns>The participant.</returns>
    public BillParticipant EnsureCanCharge(Guid participantId)
    {
        EnsureOpen();
        var participant = GetParticipant(participantId);
        if (participant.IsPaid)
        {
            throw new DomainException(DomainErrors.ParticipantAlreadyPaid, "The participant already paid.");
        }

        return participant;
    }

    /// <summary>Records a confirmed payment; settles the bill when nobody is left to pay.</summary>
    /// <param name="participantId">Who paid.</param>
    /// <param name="paidAt">Payment time reported by Pey.</param>
    /// <param name="now">Current time, used as settlement time.</param>
    /// <returns>True when this payment settled the bill.</returns>
    public bool MarkParticipantPaid(Guid participantId, DateTimeOffset paidAt, DateTimeOffset now)
    {
        var participant = EnsureCanCharge(participantId);
        participant.MarkPaid(paidAt);
        if (_participants.TrueForAll(p => p.IsPaid))
        {
            Status = BillStatus.Settled;
            SettledAt = now;
            return true;
        }

        return false;
    }

    /// <summary>Cancels an open bill that has no payments yet.</summary>
    /// <param name="now">Cancellation time.</param>
    /// <exception cref="DomainException"><c>BILL_NOT_OPEN</c> or <c>BILL_HAS_PAYMENTS</c>.</exception>
    public void Cancel(DateTimeOffset now)
    {
        EnsureOpen();
        if (_participants.Exists(p => p.IsPaid))
        {
            throw new DomainException(DomainErrors.BillHasPayments, "A bill with payments cannot be cancelled.");
        }

        Status = BillStatus.Cancelled;
        CancelledAt = now;
    }

    /// <summary>
    /// Ends an open bill in which somebody paid and somebody did not (they paid in cash or left). The payments
    /// already received do not change and nobody else is marked as paid.
    /// </summary>
    /// <param name="now">Closing time.</param>
    /// <exception cref="DomainException"><c>BILL_NOT_OPEN</c>, or <c>BILL_HAS_NO_PAYMENTS</c>: cancel it instead.</exception>
    /// <example><code>bill.Close(clock.GetUtcNow()); // Status = Closed, PaidAmount unchanged</code></example>
    public void Close(DateTimeOffset now)
    {
        EnsureOpen();
        if (!_participants.Exists(p => p.IsPaid))
        {
            throw new DomainException(DomainErrors.BillHasNoPayments, "A bill without payments is cancelled, not closed.");
        }

        Status = BillStatus.Closed;
        ClosedAt = now;
    }

    private static decimal[] ComputeShares(SplitMethod method, decimal total, IReadOnlyList<ParticipantDraft> drafts)
    {
        switch (method)
        {
            case SplitMethod.Equal:
                if (drafts.Any(d => d.Amount is not null))
                {
                    throw new DomainException(DomainErrors.InvalidSplitInput, "An equal split does not take amounts per participant.");
                }

                return [.. SplitCalculator.Equal(total, drafts.Count)];
            case SplitMethod.Custom:
                if (drafts.Any(d => d.Amount is null))
                {
                    throw new DomainException(DomainErrors.InvalidSplitInput, "A custom split needs an amount for every participant.");
                }

                return [.. SplitCalculator.Custom(total, [.. drafts.Select(d => d.Amount!.Value)])];
            default:
                throw new DomainException(DomainErrors.InvalidSplitInput, "Unknown split method.");
        }
    }
}

/// <summary>Input to <see cref="Bill.Create"/>.</summary>
/// <param name="CreatedByUserId">Staff user creating the bill.</param>
/// <param name="ReceivingBankAccountId">Business account that receives the money.</param>
/// <param name="CurrencyCode">ISO 4217 code; only MXN.</param>
/// <param name="Title">Short description, 1 to 80 characters.</param>
/// <param name="TotalAmount">Total, at most two decimals.</param>
/// <param name="SplitMethod">Equal or custom.</param>
/// <param name="Participants">1 to 20 participants, in order.</param>
public sealed record NewBill(
    Guid CreatedByUserId, Guid ReceivingBankAccountId, string CurrencyCode, string Title, decimal TotalAmount,
    SplitMethod SplitMethod, IReadOnlyList<ParticipantDraft> Participants);

/// <summary>Persisted values of a bill, used by <see cref="Bill.Rehydrate"/>.</summary>
/// <param name="Id">Identifier.</param>
/// <param name="CreatedByUserId">Creator.</param>
/// <param name="ReceivingBankAccountId">Receiving account.</param>
/// <param name="CurrencyCode">Currency.</param>
/// <param name="Title">Title.</param>
/// <param name="TotalAmount">Total.</param>
/// <param name="SplitMethod">Split method.</param>
/// <param name="Status">Status.</param>
/// <param name="CreatedAt">Creation time.</param>
/// <param name="SettledAt">Settlement time.</param>
/// <param name="CancelledAt">Cancellation time.</param>
/// <param name="ClosedAt">Closing time.</param>
public sealed record BillState(
    Guid Id, Guid CreatedByUserId, Guid ReceivingBankAccountId, string CurrencyCode, string Title, decimal TotalAmount,
    SplitMethod SplitMethod, BillStatus Status, DateTimeOffset CreatedAt, DateTimeOffset? SettledAt, DateTimeOffset? CancelledAt,
    DateTimeOffset? ClosedAt = null);
