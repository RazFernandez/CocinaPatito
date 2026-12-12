using MichiPey.Domain.Bills;
using MichiPey.Domain.CodiQr;

namespace MichiPey.Domain.Payments;

/// <summary>Where the payment notice came from.</summary>
public enum PaymentSource
{
    /// <summary>Pey's <c>codi.qr.payment_received</c> webhook.</summary>
    Webhook = 1,

    /// <summary>The Worker (or the API before reissuing a QR) asked Pey and found the payment.</summary>
    Reconciliation = 2,
}

/// <summary>Why a payment is flagged for manual review (for example, a refund).</summary>
public enum UnexpectedPaymentReason
{
    /// <summary>The QR is not one of ours.</summary>
    UnknownQr = 1,

    /// <summary>Less money than the share arrived; the person still owes.</summary>
    AmountMismatch = 2,

    /// <summary>More money than the share arrived; counted as paid.</summary>
    Overpaid = 3,

    /// <summary>The person had already paid with another QR.</summary>
    AlreadyPaid = 4,

    /// <summary>The bill was cancelled.</summary>
    BillCancelled = 5,

    /// <summary>The staff had already closed the bill.</summary>
    BillClosed = 6,
}

/// <summary>What to do with a confirmed payment.</summary>
/// <param name="CountsAsPaid">True when the participant must be marked as paid.</param>
/// <param name="UnexpectedReason">Set when the payment needs manual review.</param>
public sealed record PaymentDecision(bool CountsAsPaid, UnexpectedPaymentReason? UnexpectedReason)
{
    /// <summary>True when the payment is flagged.</summary>
    public bool IsUnexpected => UnexpectedReason is not null;
}

/// <summary>
/// Decides how a payment confirmed by Pey affects the bill (D8: each person pays once). Every payment
/// is recorded, even unexpected ones, because the money did arrive.
/// </summary>
/// <example>
/// <code>
/// PaymentRules.Decide(bill, attempt, 333.34m); // CountsAsPaid = true
/// PaymentRules.Decide(bill, attempt, 100.00m); // CountsAsPaid = false, AmountMismatch
/// PaymentRules.Decide(null, null, 50m);         // CountsAsPaid = false, UnknownQr
/// </code>
/// </example>
public static class PaymentRules
{
    /// <summary>Applies the rules in order: unknown QR, cancelled bill, already paid, closed bill, amount.</summary>
    /// <param name="bill">Bill of the QR, or null when the QR is unknown.</param>
    /// <param name="attempt">QR attempt, or null when unknown.</param>
    /// <param name="amount">Amount Pey reports as paid.</param>
    public static PaymentDecision Decide(Bill? bill, CodiQrAttempt? attempt, decimal amount)
    {
        if (bill is null || attempt is null)
        {
            return new PaymentDecision(false, UnexpectedPaymentReason.UnknownQr);
        }

        if (bill.Status == BillStatus.Cancelled)
        {
            return new PaymentDecision(false, UnexpectedPaymentReason.BillCancelled);
        }

        var participant = bill.GetParticipant(attempt.ParticipantId);
        if (participant.IsPaid)
        {
            return new PaymentDecision(false, UnexpectedPaymentReason.AlreadyPaid);
        }

        if (bill.Status == BillStatus.Closed)
        {
            return new PaymentDecision(false, UnexpectedPaymentReason.BillClosed);
        }

        if (amount < participant.ShareAmount)
        {
            return new PaymentDecision(false, UnexpectedPaymentReason.AmountMismatch);
        }

        return amount > participant.ShareAmount
            ? new PaymentDecision(true, UnexpectedPaymentReason.Overpaid)
            : new PaymentDecision(true, null);
    }
}
