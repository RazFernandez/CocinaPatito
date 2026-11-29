using System.Globalization;
using MichiPey.Application.Abstractions;
using MichiPey.Application.Messages;
using MichiPey.Domain.Bills;
using MichiPey.Domain.CodiQr;
using MichiPey.Domain.Common;
using MichiPey.Domain.Payments;

namespace MichiPey.Application.Payments;

/// <summary>Outcome of <see cref="PaymentRecorder.RecordAsync"/>.</summary>
/// <param name="IsNew">False when the Pey transaction was already recorded (duplicate notice).</param>
/// <param name="BillId">Bill, when the QR is ours.</param>
/// <param name="ParticipantId">Participant, when the QR is ours.</param>
/// <param name="CountsAsPaid">True when the participant was marked as paid.</param>
/// <param name="SettledBill">True when this payment settled the bill.</param>
/// <param name="UnexpectedReason">Set when the payment was flagged for review.</param>
public sealed record RecordPaymentResult(
    bool IsNew, Guid? BillId, Guid? ParticipantId, bool CountsAsPaid, bool SettledBill, UnexpectedPaymentReason? UnexpectedReason);

/// <summary>
/// Records a payment confirmed by Pey, inside the caller's transaction. Used by the webhook processing,
/// the Worker's reconciliation and the QR reissue check. Idempotent: a Pey transaction is recorded once
/// (UNIQUE pey_transaction_id), so duplicate webhooks and overlapping checks are harmless.
/// </summary>
/// <param name="bills">Bills.</param>
/// <param name="attempts">QR attempts.</param>
/// <param name="payments">Payments.</param>
/// <param name="audit">Audit log.</param>
/// <param name="events">Outbox publisher.</param>
/// <param name="clock">Clock.</param>
public sealed class PaymentRecorder(
    IBillRepository bills, ICodiQrAttemptRepository attempts, IPaymentRepository payments, IAuditLog audit,
    IIntegrationEventPublisher events, TimeProvider clock)
{
    /// <summary>Applies the payment. The caller owns the transaction (begin and commit).</summary>
    /// <param name="notice">Payment confirmed by Pey.</param>
    /// <param name="source">Webhook or reconciliation.</param>
    /// <param name="webhookEventId">Inbox row when the source is a webhook.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <example>
    /// <code>
    /// await uow.BeginAsync(ct);
    /// var result = await recorder.RecordAsync(notice, PaymentSource.Webhook, webhookId, ct);
    /// await uow.CommitAsync(ct);
    /// </code>
    /// </example>
    public async Task<RecordPaymentResult> RecordAsync(PaymentNotice notice, PaymentSource source, Guid? webhookEventId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notice);
        if (await payments.ExistsAsync(notice.PeyTransactionId, cancellationToken))
        {
            return new RecordPaymentResult(false, null, null, false, false, null);
        }

        // Lock order: participant, attempt, bill.
        Bill? bill = null;
        CodiQrAttempt? attempt = await attempts.FindByPeyIdAsync(notice.PeyCodiQrId, cancellationToken);
        if (attempt is not null && await bills.FindBillIdAsync(attempt.ParticipantId, cancellationToken) is { } billId)
        {
            await bills.LockParticipantAsync(billId, attempt.ParticipantId, cancellationToken);
            attempt = await attempts.GetForUpdateAsync(attempt.Id, cancellationToken);
            bill = await bills.GetLockedAsync(billId, cancellationToken);
        }

        var decision = PaymentRules.Decide(bill, attempt, notice.Amount);
        var now = clock.GetUtcNow();
        var record = new PaymentRecord(
            IdGenerator.New(clock), attempt?.Id, webhookEventId, source, notice.PeyTransactionId, Money.Mxn, notice.Amount,
            notice.PaidAt, notice.TrackingKey, notice.PayerBankCode, decision.UnexpectedReason);
        if (!await payments.TryAddAsync(record, cancellationToken))
        {
            return new RecordPaymentResult(false, bill?.Id, attempt?.ParticipantId, false, false, null);
        }

        var settled = false;
        if (decision.CountsAsPaid && bill is not null && attempt is not null)
        {
            settled = bill.MarkParticipantPaid(attempt.ParticipantId, notice.PaidAt, now);
            attempt.MarkPaid(now);
            await attempts.UpdateAsync(attempt, cancellationToken);

            // Paid with an older QR while a newer one is active: the newer one is no longer needed.
            if (await attempts.GetActiveForUpdateAsync(attempt.ParticipantId, cancellationToken) is { } other && other.Id != attempt.Id)
            {
                other.Burn(QrAttemptStatus.Cancelled, now);
                await attempts.UpdateAsync(other, cancellationToken);
            }

            await bills.SaveStateAsync(bill, cancellationToken);
        }

        var details = new Dictionary<string, string>
        {
            ["source"] = source.ToString().ToUpperInvariant(),
            ["amount"] = notice.Amount.ToString("0.00", CultureInfo.InvariantCulture),
        };
        if (decision.UnexpectedReason is { } reason)
        {
            details["unexpected"] = reason.ToString();
        }

        await audit.WriteAsync(new AuditEntry(null, "PAYMENT_RECORDED", "payment", record.Id, null, details), cancellationToken);

        if (bill is not null)
        {
            var change = settled ? BillChanges.BillSettled
                : decision.CountsAsPaid ? BillChanges.ParticipantPaid
                : BillChanges.PaymentFlagged;
            await events.PublishAsync(new BillChanged(bill.Id, change, attempt?.ParticipantId, now));
        }

        return new RecordPaymentResult(true, bill?.Id, attempt?.ParticipantId, decision.CountsAsPaid, settled, decision.UnexpectedReason);
    }

    /// <summary>Converts a paid transaction from Pey's query into a notice for <see cref="RecordAsync"/>.</summary>
    /// <param name="transaction">Transaction reported by Pey.</param>
    /// <param name="peyCodiQrId">IDC of the QR.</param>
    /// <param name="now">Fallback payment time.</param>
    public static PaymentNotice ToNotice(PeyQrTransaction transaction, string peyCodiQrId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        return new PaymentNotice(transaction.TransactionId, peyCodiQrId, transaction.Amount, transaction.CurrencyCode, transaction.PaidAt ?? now, null, null);
    }
}
