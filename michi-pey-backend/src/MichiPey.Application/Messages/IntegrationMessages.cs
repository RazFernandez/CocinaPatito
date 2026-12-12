namespace MichiPey.Application.Messages;

/// <summary>
/// Sent by the API (through the outbox, to RabbitMQ queue <c>michipey.webhooks</c>) after a verified Pey
/// webhook was stored. The Worker applies it. Carries only the inbox id: the payload stays encrypted
/// in the database.
/// </summary>
/// <param name="WebhookEventId">Row of <c>webhook_event</c>.</param>
public sealed record WebhookEventReceived(Guid WebhookEventId);

/// <summary>
/// Something visible changed in a bill. Published by the API and the Worker to the fan-out exchange
/// <c>michipey.bill-changes</c>; the API pushes it to the apps watching the bill over SSE (D19).
/// </summary>
/// <param name="BillId">Bill.</param>
/// <param name="Change">One of the constants in <see cref="BillChanges"/>.</param>
/// <param name="ParticipantId">Participant concerned, if any.</param>
/// <param name="OccurredAt">When it happened.</param>
public sealed record BillChanged(Guid BillId, string Change, Guid? ParticipantId, DateTimeOffset OccurredAt);

/// <summary>Values of <see cref="BillChanged.Change"/>.</summary>
public static class BillChanges
{
    /// <summary>A QR was issued.</summary>
    public const string QrIssued = "QR_ISSUED";

    /// <summary>A QR expired.</summary>
    public const string QrExpired = "QR_EXPIRED";

    /// <summary>A participant paid.</summary>
    public const string ParticipantPaid = "PARTICIPANT_PAID";

    /// <summary>The last participant paid.</summary>
    public const string BillSettled = "BILL_SETTLED";

    /// <summary>The bill was cancelled.</summary>
    public const string BillCancelled = "BILL_CANCELLED";

    /// <summary>The staff closed the bill with somebody still pending.</summary>
    public const string BillClosed = "BILL_CLOSED";

    /// <summary>A payment needs manual review.</summary>
    public const string PaymentFlagged = "PAYMENT_FLAGGED";
}
