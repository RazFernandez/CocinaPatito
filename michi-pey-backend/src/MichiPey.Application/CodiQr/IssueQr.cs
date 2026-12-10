using System.Globalization;
using MichiPey.Application.Abstractions;
using MichiPey.Application.Bills;
using MichiPey.Application.Messages;
using MichiPey.Application.Payments;
using MichiPey.Domain.CodiQr;
using MichiPey.Domain.Common;
using MichiPey.Domain.Payments;

namespace MichiPey.Application.CodiQr;

/// <summary>Input of <see cref="IssueQrHandler.HandleAsync"/>.</summary>
/// <param name="StaffUserId">Authenticated staff user.</param>
/// <param name="BillId">Bill.</param>
/// <param name="ParticipantId">Participant to charge.</param>
/// <param name="ClientIp">Client IP for the audit log.</param>
public sealed record IssueQrCommand(Guid StaffUserId, Guid BillId, Guid ParticipantId, string? ClientIp);

/// <summary>Outcome of issuing a QR.</summary>
public enum IssueQrOutcome
{
    /// <summary>A new QR is active.</summary>
    Issued = 1,

    /// <summary>D17: the previous QR of this person is too recent; see <see cref="IssueQrResult.RetryAfterSeconds"/>.</summary>
    TooSoon = 2,

    /// <summary>Checking the previous QR with Pey showed the person already paid.</summary>
    AlreadyPaid = 3,
}

/// <summary>Result of issuing a QR.</summary>
/// <param name="Outcome">What happened.</param>
/// <param name="Qr">The new QR when issued.</param>
/// <param name="RetryAfterSeconds">Seconds to wait when too soon.</param>
public sealed record IssueQrResult(IssueQrOutcome Outcome, QrView? Qr, int RetryAfterSeconds);

/// <summary>
/// Issues a CoDi QR for one participant (flow 4.2 of the design document):
/// lock the participant, apply the 15-second rule (D17), check the previous active QR with Pey before
/// replacing it (it may have been paid), create the QR in Pey with a 20-minute expiration counted from
/// the moment the request is sent (D15), and store it encrypted.
/// </summary>
/// <param name="uow">Unit of work.</param>
/// <param name="bills">Bills.</param>
/// <param name="attempts">QR attempts.</param>
/// <param name="bankAccounts">Bank accounts.</param>
/// <param name="pey">Pey client.</param>
/// <param name="recorder">Payment recorder.</param>
/// <param name="audit">Audit log.</param>
/// <param name="events">Outbox publisher.</param>
/// <param name="timings">QR timings.</param>
/// <param name="clock">Clock.</param>
public sealed class IssueQrHandler(
    IUnitOfWork uow, IBillRepository bills, ICodiQrAttemptRepository attempts, IBankAccountRepository bankAccounts, IPeyClient pey,
    PaymentRecorder recorder, IAuditLog audit, IIntegrationEventPublisher events, QrTimings timings, TimeProvider clock)
{
    /// <summary>Maximum length of the concept shown by the payer's bank.</summary>
    public const int MaxConceptLength = 40;

    /// <summary>Issues the QR.</summary>
    /// <param name="command">Who and for whom.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <exception cref="NotFoundException">
    /// <c>BILL_NOT_FOUND</c> (it does not exist or another user created it) or <c>PARTICIPANT_NOT_FOUND</c>.
    /// </exception>
    /// <exception cref="DomainException">Bill not open or participant already paid.</exception>
    /// <exception cref="PeyException">Pey rejected the request or is unavailable.</exception>
    public async Task<IssueQrResult> HandleAsync(IssueQrCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        await uow.BeginAsync(cancellationToken);

        // Each staff user only charges their own bills. The creator never changes, so this goes before the locks.
        if (!await bills.IsCreatedByAsync(command.BillId, command.StaffUserId, cancellationToken))
        {
            await uow.RollbackAsync(cancellationToken);
            throw new NotFoundException("BILL_NOT_FOUND", "The bill does not exist.");
        }

        if (!await bills.LockParticipantAsync(command.BillId, command.ParticipantId, cancellationToken))
        {
            throw new NotFoundException("PARTICIPANT_NOT_FOUND", "The bill or the participant does not exist.");
        }

        var bill = await bills.GetAsync(command.BillId, cancellationToken)
            ?? throw new NotFoundException("BILL_NOT_FOUND", "The bill does not exist.");
        var participant = bill.EnsureCanCharge(command.ParticipantId);

        var wait = QrIssuePolicy.RemainingWait(
            await attempts.GetLatestIssuedAtAsync(participant.Id, cancellationToken), clock.GetUtcNow(), timings.MinReissueInterval);
        if (wait > TimeSpan.Zero)
        {
            await uow.RollbackAsync(cancellationToken);
            return new IssueQrResult(IssueQrOutcome.TooSoon, null, QrIssuePolicy.RetryAfterSeconds(wait));
        }

        if (await attempts.GetActiveForUpdateAsync(participant.Id, cancellationToken) is { } previous)
        {
            // The person may have paid the previous QR a moment ago: ask Pey before burning it.
            var paidAlready = false;
            foreach (var tx in (await pey.GetQrTransactionsAsync(previous.PeyCodiQrId, cancellationToken)).Where(t => t.IsPaid))
            {
                var result = await recorder.RecordAsync(PaymentRecorder.ToNotice(tx, previous.PeyCodiQrId, clock.GetUtcNow()),
                    PaymentSource.Reconciliation, null, cancellationToken);
                paidAlready |= result.CountsAsPaid;
            }

            if (paidAlready)
            {
                await uow.CommitAsync(cancellationToken);
                return new IssueQrResult(IssueQrOutcome.AlreadyPaid, null, 0);
            }

            if (await attempts.GetActiveForUpdateAsync(participant.Id, cancellationToken) is { } stillActive)
            {
                stillActive.Burn(QrAttemptStatus.Replaced, clock.GetUtcNow());
                await attempts.UpdateAsync(stillActive, cancellationToken);
            }
        }

        var account = await bankAccounts.GetAsync(bill.ReceivingBankAccountId, cancellationToken)
            ?? throw new NotFoundException("BANK_ACCOUNT_NOT_FOUND", "The receiving bank account no longer exists.");
        var numRef = PeyNumRef.FromSequence(await attempts.NextNumRefSequenceAsync(cancellationToken));
        var attemptId = IdGenerator.New(clock);
        var metadata = new Dictionary<string, string>
        {
            ["billId"] = bill.Id.ToString(),
            ["participantId"] = participant.Id.ToString(),
            ["attemptId"] = attemptId.ToString(),
        };

        // D15: the 20 minutes count from the moment the request is sent to Pey.
        var sentAt = clock.GetUtcNow();
        var created = await pey.CreateCodiQrAsync(
            new PeyCreateQrRequest(participant.ShareAmount, BuildConcept(bill.Title, participant.Position, bill.Participants.Count),
                timings.LifetimeSeconds, numRef.ToPeyValue(), account.PeyBankAccountId, metadata),
            cancellationToken);

        var attempt = CodiQrAttempt.Issue(attemptId, participant.Id, created.PeyCodiQrId, created.QrString, participant.ShareAmount, numRef, sentAt, timings);
        await attempts.AddAsync(attempt, cancellationToken);
        await audit.WriteAsync(new AuditEntry(command.StaffUserId, "QR_ISSUED", "codi_qr_attempt", attempt.Id, command.ClientIp), cancellationToken);
        await events.PublishAsync(new BillChanged(bill.Id, BillChanges.QrIssued, participant.Id, sentAt));
        await uow.CommitAsync(cancellationToken);

        return new IssueQrResult(IssueQrOutcome.Issued, BillViewBuilder.ToView(attempt), 0);
    }

    /// <summary>
    /// Concept shown by the payer's bank: the bill title and the position, never the label, so no
    /// personal data travels to Pey or the bank.
    /// </summary>
    /// <param name="title">Bill title.</param>
    /// <param name="position">Participant position.</param>
    /// <param name="count">Number of participants.</param>
    /// <example><code>IssueQrHandler.BuildConcept("Mesa 4", 2, 3); // "Mesa 4 (2/3)"</code></example>
    public static string BuildConcept(string title, int position, int count)
    {
        ArgumentNullException.ThrowIfNull(title);
        var suffix = string.Create(CultureInfo.InvariantCulture, $" ({position}/{count})");
        var room = MaxConceptLength - suffix.Length;
        var head = title.Length > room ? title[..room].TrimEnd() : title;
        return head + suffix;
    }
}
