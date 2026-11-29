using MichiPey.Application.Abstractions;
using MichiPey.Application.Messages;
using MichiPey.Application.Payments;
using MichiPey.Domain.Common;
using MichiPey.Domain.Payments;
using Microsoft.Extensions.Logging;

namespace MichiPey.Application.Webhooks;

/// <summary>A webhook whose Standard Webhooks signature was already verified by the API.</summary>
/// <param name="MessageId">Header <c>webhook-id</c>.</param>
/// <param name="Timestamp">Header <c>webhook-timestamp</c>.</param>
/// <param name="Payload">Raw JSON body.</param>
public sealed record VerifiedWebhook(string MessageId, DateTimeOffset Timestamp, string Payload);

/// <summary>Event type of a CoDi QR payment.</summary>
public static class PeyEventTypes
{
    /// <summary>A CoDi QR received a payment.</summary>
    public const string CodiQrPaymentReceived = "codi.qr.payment_received";
}

/// <summary>
/// API side of a webhook (flow 4.3): store it in the inbox (deduplicated by <c>webhook-id</c>, payload
/// encrypted) and queue <see cref="WebhookEventReceived"/> in the same transaction, then answer 2xx
/// quickly. The Worker does the rest.
/// </summary>
/// <param name="uow">Unit of work.</param>
/// <param name="inbox">Webhook inbox.</param>
/// <param name="reader">Payload reader.</param>
/// <param name="events">Outbox publisher.</param>
/// <param name="clock">Clock.</param>
public sealed class ReceiveWebhookHandler(
    IUnitOfWork uow, IWebhookEventRepository inbox, IPeyWebhookPayloadReader reader, IIntegrationEventPublisher events, TimeProvider clock)
{
    /// <summary>Stores the webhook.</summary>
    /// <param name="webhook">Verified webhook.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>True when it is new; false for a repeated delivery (still answered 2xx).</returns>
    public async Task<bool> HandleAsync(VerifiedWebhook webhook, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(webhook);
        var eventType = reader.ReadEventType(webhook.Payload) ?? "unknown";
        var status = eventType == PeyEventTypes.CodiQrPaymentReceived ? WebhookEventStatus.Received : WebhookEventStatus.Ignored;

        await uow.BeginAsync(cancellationToken);
        var (id, isNew) = await inbox.AddIfNewAsync(
            new IncomingWebhook(IdGenerator.New(clock), webhook.MessageId, eventType, webhook.Payload, webhook.Timestamp, clock.GetUtcNow(), status),
            cancellationToken);
        if (isNew && status == WebhookEventStatus.Received)
        {
            await events.PublishAsync(new WebhookEventReceived(id));
        }

        await uow.CommitAsync(cancellationToken);
        return isNew;
    }
}

/// <summary>
/// Worker side of a webhook: confirm the payment with Pey's transaction query (D8: a webhook alone never
/// marks anybody as paid), record it and mark the inbox row. Safe to run twice.
/// </summary>
/// <param name="uow">Unit of work.</param>
/// <param name="inbox">Webhook inbox.</param>
/// <param name="reader">Payload reader.</param>
/// <param name="pey">Pey client.</param>
/// <param name="recorder">Payment recorder.</param>
/// <param name="clock">Clock.</param>
/// <param name="logger">Logger.</param>
public sealed partial class ProcessWebhookHandler(
    IUnitOfWork uow, IWebhookEventRepository inbox, IPeyWebhookPayloadReader reader, IPeyClient pey, PaymentRecorder recorder,
    TimeProvider clock, ILogger<ProcessWebhookHandler> logger)
{
    /// <summary>Processes one stored webhook.</summary>
    /// <param name="webhookEventId">Inbox row.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <exception cref="PeyException">Pey unavailable (transient): the message is retried by Wolverine.</exception>
    public async Task HandleAsync(Guid webhookEventId, CancellationToken cancellationToken)
    {
        await uow.BeginAsync(cancellationToken);
        var stored = await inbox.GetForUpdateAsync(webhookEventId, cancellationToken);
        if (stored is null || stored.Status is WebhookEventStatus.Processed or WebhookEventStatus.Ignored)
        {
            await uow.RollbackAsync(cancellationToken);
            return;
        }

        var now = clock.GetUtcNow();
        var notice = reader.ReadPaymentReceived(stored.Payload);
        if (notice is null)
        {
            await inbox.MarkAsync(stored.Id, WebhookEventStatus.Failed, now, "INVALID_PAYLOAD", cancellationToken);
            await uow.CommitAsync(cancellationToken);
            LogFailed(logger, stored.Id, "INVALID_PAYLOAD");
            return;
        }

        var confirmed = (await pey.GetQrTransactionsAsync(notice.PeyCodiQrId, cancellationToken))
            .FirstOrDefault(t => t.IsPaid && t.TransactionId == notice.PeyTransactionId);
        if (confirmed is null)
        {
            // Not (yet) confirmed: the Worker's reconciliation keeps checking the QR while it is watched.
            await inbox.MarkAsync(stored.Id, WebhookEventStatus.Failed, now, "NOT_CONFIRMED_BY_PEY", cancellationToken);
            await uow.CommitAsync(cancellationToken);
            LogFailed(logger, stored.Id, "NOT_CONFIRMED_BY_PEY");
            return;
        }

        // Pey's query is the source of truth for the amount.
        var result = await recorder.RecordAsync(notice with { Amount = confirmed.Amount }, PaymentSource.Webhook, stored.Id, cancellationToken);
        await inbox.MarkAsync(stored.Id, WebhookEventStatus.Processed, now, null, cancellationToken);
        await uow.CommitAsync(cancellationToken);
        LogProcessed(logger, stored.Id, result.IsNew, result.CountsAsPaid, result.UnexpectedReason?.ToString() ?? "none");
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Webhook {WebhookEventId} not applied: {Reason}")]
    private static partial void LogFailed(ILogger logger, Guid webhookEventId, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Webhook {WebhookEventId} processed (new payment: {IsNew}, counts as paid: {CountsAsPaid}, flagged: {Unexpected})")]
    private static partial void LogProcessed(ILogger logger, Guid webhookEventId, bool isNew, bool countsAsPaid, string unexpected);
}
