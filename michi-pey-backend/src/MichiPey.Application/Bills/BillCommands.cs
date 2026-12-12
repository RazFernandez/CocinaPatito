using MichiPey.Application.Abstractions;
using MichiPey.Application.Messages;
using MichiPey.Domain.Bills;
using MichiPey.Domain.CodiQr;
using MichiPey.Domain.Common;
using MichiPey.Domain.Splitting;

namespace MichiPey.Application.Bills;

/// <summary>Input of <see cref="BillCommands.CreateAsync"/>.</summary>
/// <param name="StaffUserId">Authenticated staff user.</param>
/// <param name="Title">Title.</param>
/// <param name="TotalAmount">Total.</param>
/// <param name="CurrencyCode">Currency (MXN).</param>
/// <param name="SplitMethod">Equal or custom.</param>
/// <param name="Participants">Participants in order.</param>
/// <param name="BankAccountId">Receiving account; null uses the default one.</param>
/// <param name="ClientIp">Client IP for the audit log.</param>
public sealed record CreateBillCommand(
    Guid StaffUserId, string Title, decimal TotalAmount, string CurrencyCode, SplitMethod SplitMethod,
    IReadOnlyList<ParticipantDraft> Participants, Guid? BankAccountId, string? ClientIp);

/// <summary>A requested resource does not exist.</summary>
/// <param name="code">Stable code, e.g. <c>BILL_NOT_FOUND</c>.</param>
/// <param name="message">Developer message.</param>
public sealed class NotFoundException(string code, string message) : Exception(message)
{
    /// <summary>Stable code.</summary>
    public string Code { get; } = code;
}

/// <summary>Creates, cancels and closes bills.</summary>
/// <param name="uow">Unit of work.</param>
/// <param name="bills">Bills.</param>
/// <param name="attempts">QR attempts.</param>
/// <param name="bankAccounts">Bank accounts.</param>
/// <param name="audit">Audit log.</param>
/// <param name="events">Outbox publisher.</param>
/// <param name="timings">QR timings.</param>
/// <param name="clock">Clock.</param>
public sealed class BillCommands(
    IUnitOfWork uow, IBillRepository bills, ICodiQrAttemptRepository attempts, IBankAccountRepository bankAccounts, IAuditLog audit,
    IIntegrationEventPublisher events, QrTimings timings, TimeProvider clock)
{
    /// <summary>Validates the split, stores the bill and returns it.</summary>
    /// <param name="command">Bill data.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <exception cref="DomainException">A split rule fails.</exception>
    /// <exception cref="NotFoundException"><c>BANK_ACCOUNT_NOT_FOUND</c>.</exception>
    /// <example>
    /// <code>
    /// var view = await commands.CreateAsync(new CreateBillCommand(staffId, "Mesa 4", 1000m, "MXN", SplitMethod.Equal,
    ///     [new(null, null), new(null, null), new(null, null)], null, ip), ct);
    /// </code>
    /// </example>
    public async Task<BillView> CreateAsync(CreateBillCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        await uow.BeginAsync(cancellationToken);

        var account = command.BankAccountId is { } accountId
            ? await bankAccounts.GetAsync(accountId, cancellationToken)
            : await bankAccounts.GetDefaultAsync(cancellationToken);
        if (account is null)
        {
            throw new NotFoundException("BANK_ACCOUNT_NOT_FOUND", "No receiving bank account is registered (run MichiPey.Tools seed-bank-account).");
        }

        var now = clock.GetUtcNow();
        var bill = Bill.Create(
            new NewBill(command.StaffUserId, account.Id, command.CurrencyCode, command.Title, command.TotalAmount, command.SplitMethod, command.Participants),
            now, () => IdGenerator.New(clock));

        await bills.AddAsync(bill, cancellationToken);
        await audit.WriteAsync(new AuditEntry(command.StaffUserId, "BILL_CREATED", "bill", bill.Id, command.ClientIp,
            new Dictionary<string, string> { ["participants"] = bill.Participants.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) }), cancellationToken);
        await uow.CommitAsync(cancellationToken);

        return BillViewBuilder.Build(bill, [], new Dictionary<Guid, DateTimeOffset>(), timings, now);
    }

    /// <summary>Cancels an open bill without payments and burns its active QRs.</summary>
    /// <param name="billId">Bill identifier.</param>
    /// <param name="staffUserId">Authenticated staff user.</param>
    /// <param name="clientIp">Client IP for the audit log.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <exception cref="NotFoundException"><c>BILL_NOT_FOUND</c>: it does not exist or another user created it.</exception>
    /// <exception cref="DomainException"><c>BILL_NOT_OPEN</c> or <c>BILL_HAS_PAYMENTS</c>.</exception>
    public Task CancelAsync(Guid billId, Guid staffUserId, string? clientIp, CancellationToken cancellationToken) =>
        EndAsync(billId, staffUserId, clientIp, static (bill, now) => bill.Cancel(now), "BILL_CANCELLED", BillChanges.BillCancelled, cancellationToken);

    /// <summary>
    /// Closes an open bill in which somebody paid and somebody did not (cash, or they left), and burns its active
    /// QRs. Payments already received stay. Money that arrives later is recorded and flagged as <c>BILL_CLOSED</c>.
    /// </summary>
    /// <param name="billId">Bill identifier.</param>
    /// <param name="staffUserId">Authenticated staff user.</param>
    /// <param name="clientIp">Client IP for the audit log.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <exception cref="NotFoundException"><c>BILL_NOT_FOUND</c>: it does not exist or another user created it.</exception>
    /// <exception cref="DomainException"><c>BILL_NOT_OPEN</c> or <c>BILL_HAS_NO_PAYMENTS</c>.</exception>
    public Task CloseAsync(Guid billId, Guid staffUserId, string? clientIp, CancellationToken cancellationToken) =>
        EndAsync(billId, staffUserId, clientIp, static (bill, now) => bill.Close(now), "BILL_CLOSED", BillChanges.BillClosed, cancellationToken);

    private async Task EndAsync(
        Guid billId, Guid staffUserId, string? clientIp, Action<Bill, DateTimeOffset> end, string auditAction, string change,
        CancellationToken cancellationToken)
    {
        await uow.BeginAsync(cancellationToken);
        // The creator never changes, so checking it before taking the locks is safe.
        if (!await bills.IsCreatedByAsync(billId, staffUserId, cancellationToken))
        {
            await uow.RollbackAsync(cancellationToken);
            throw new NotFoundException("BILL_NOT_FOUND", "The bill does not exist.");
        }

        await bills.LockAllParticipantsAsync(billId, cancellationToken);
        var active = await attempts.ListActiveByBillAsync(billId, cancellationToken);
        var lockedAttempts = new List<CodiQrAttempt>();
        foreach (var attempt in active)
        {
            if (await attempts.GetForUpdateAsync(attempt.Id, cancellationToken) is { IsActive: true } locked)
            {
                lockedAttempts.Add(locked);
            }
        }

        var bill = await bills.GetLockedAsync(billId, cancellationToken)
            ?? throw new NotFoundException("BILL_NOT_FOUND", "The bill does not exist.");

        var now = clock.GetUtcNow();
        end(bill, now);
        foreach (var attempt in lockedAttempts)
        {
            attempt.Burn(QrAttemptStatus.Cancelled, now);
            await attempts.UpdateAsync(attempt, cancellationToken);
        }

        await bills.SaveStateAsync(bill, cancellationToken);
        await audit.WriteAsync(new AuditEntry(staffUserId, auditAction, "bill", bill.Id, clientIp), cancellationToken);
        await events.PublishAsync(new BillChanged(bill.Id, change, null, now));
        await uow.CommitAsync(cancellationToken);
    }
}
