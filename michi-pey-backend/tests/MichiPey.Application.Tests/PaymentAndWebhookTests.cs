using MichiPey.Application.Abstractions;
using MichiPey.Application.Messages;
using MichiPey.Application.Webhooks;
using MichiPey.Domain.Bills;
using MichiPey.Domain.CodiQr;
using MichiPey.Domain.Payments;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace MichiPey.Application.Tests;

public sealed class PaymentRecorderTests
{
    private readonly Fixture _f = new();

    private PaymentNotice Notice(string tx, string peyId, decimal amount) =>
        new(tx, peyId, amount, "MXN", _f.Clock.GetUtcNow(), "track", 40012);

    [Fact]
    public async Task Duplicate_notice_is_ignored()
    {
        _f.Payments.ExistsAsync("tx-1", Arg.Any<CancellationToken>()).Returns(true);

        var result = await _f.Recorder().RecordAsync(Notice("tx-1", "idc", 50m), PaymentSource.Webhook, Guid.NewGuid(), TestContext.Current.CancellationToken);

        result.IsNew.ShouldBeFalse();
        await _f.Payments.DidNotReceiveWithAnyArgs().TryAddAsync(default!, TestContext.Current.CancellationToken);
        _f.Events.Published.ShouldBeEmpty();
    }

    [Fact]
    public async Task Payment_of_an_unknown_qr_is_recorded_and_flagged()
    {
        var result = await _f.Recorder().RecordAsync(Notice("tx-1", "not-ours", 50m), PaymentSource.Webhook, Guid.NewGuid(), TestContext.Current.CancellationToken);

        result.UnexpectedReason.ShouldBe(UnexpectedPaymentReason.UnknownQr);
        await _f.Payments.Received(1).TryAddAsync(
            Arg.Is<PaymentRecord>(p => p.CodiQrAttemptId == null && p.UnexpectedReason == UnexpectedPaymentReason.UnknownQr), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Last_payment_settles_the_bill_and_burns_the_qr()
    {
        var bill = _f.NewBill(people: 1, total: 0.01m);
        var participant = bill.Participants[0];
        var attempt = _f.ActiveAttempt(participant);
        _f.Attempts.FindByPeyIdAsync("idc-1", Arg.Any<CancellationToken>()).Returns(attempt);
        _f.Attempts.GetForUpdateAsync(attempt.Id, Arg.Any<CancellationToken>()).Returns(attempt);

        var result = await _f.Recorder().RecordAsync(Notice("tx-1", "idc-1", 0.01m), PaymentSource.Webhook, Guid.NewGuid(), TestContext.Current.CancellationToken);

        result.CountsAsPaid.ShouldBeTrue();
        result.SettledBill.ShouldBeTrue();
        bill.Status.ShouldBe(BillStatus.Settled);
        attempt.Status.ShouldBe(QrAttemptStatus.Paid);
        attempt.QrString.ShouldBeNull();
        await _f.Bills.Received(1).SaveStateAsync(bill, Arg.Any<CancellationToken>());
        _f.Events.Changes.Single().Change.ShouldBe(BillChanges.BillSettled);
    }

    [Fact]
    public async Task Short_payment_is_recorded_but_the_person_still_owes()
    {
        var bill = _f.NewBill();
        var attempt = _f.ActiveAttempt(bill.Participants[0]);
        _f.Attempts.FindByPeyIdAsync("idc-1", Arg.Any<CancellationToken>()).Returns(attempt);
        _f.Attempts.GetForUpdateAsync(attempt.Id, Arg.Any<CancellationToken>()).Returns(attempt);

        var result = await _f.Recorder().RecordAsync(Notice("tx-1", "idc-1", 10m), PaymentSource.Reconciliation, null, TestContext.Current.CancellationToken);

        result.CountsAsPaid.ShouldBeFalse();
        result.UnexpectedReason.ShouldBe(UnexpectedPaymentReason.AmountMismatch);
        bill.Participants[0].IsPaid.ShouldBeFalse();
        _f.Events.Changes.Single().Change.ShouldBe(BillChanges.PaymentFlagged);
    }

    [Fact]
    public async Task Paying_an_old_qr_cancels_the_newer_active_one()
    {
        var bill = _f.NewBill();
        var participant = bill.Participants[0];
        var old = _f.ActiveAttempt(participant, "idc-old");
        old.Burn(QrAttemptStatus.Replaced, _f.Clock.GetUtcNow());
        var newer = _f.ActiveAttempt(participant, "idc-new");
        _f.Attempts.FindByPeyIdAsync("idc-old", Arg.Any<CancellationToken>()).Returns(old);
        _f.Attempts.GetForUpdateAsync(old.Id, Arg.Any<CancellationToken>()).Returns(old);
        _f.Attempts.GetActiveForUpdateAsync(participant.Id, Arg.Any<CancellationToken>()).Returns(newer);

        var result = await _f.Recorder().RecordAsync(Notice("tx-9", "idc-old", participant.ShareAmount), PaymentSource.Webhook, Guid.NewGuid(), TestContext.Current.CancellationToken);

        result.CountsAsPaid.ShouldBeTrue();
        old.Status.ShouldBe(QrAttemptStatus.Paid);
        newer.Status.ShouldBe(QrAttemptStatus.Cancelled);
    }
}

public sealed class WebhookHandlerTests
{
    private readonly Fixture _f = new();
    private readonly IWebhookEventRepository _inbox = Substitute.For<IWebhookEventRepository>();
    private readonly IPeyWebhookPayloadReader _reader = Substitute.For<IPeyWebhookPayloadReader>();

    [Fact]
    public async Task New_payment_webhook_is_stored_and_queued_for_the_worker()
    {
        var id = Guid.NewGuid();
        _reader.ReadEventType("{}").Returns(PeyEventTypes.CodiQrPaymentReceived);
        _inbox.AddIfNewAsync(Arg.Any<IncomingWebhook>(), Arg.Any<CancellationToken>()).Returns((id, true));

        var isNew = await new ReceiveWebhookHandler(_f.Uow, _inbox, _reader, _f.Events, _f.Clock)
            .HandleAsync(new VerifiedWebhook("msg-1", _f.Clock.GetUtcNow(), "{}"), TestContext.Current.CancellationToken);

        isNew.ShouldBeTrue();
        _f.Events.Published.ShouldBe([new WebhookEventReceived(id)]);
    }

    [Fact]
    public async Task Repeated_delivery_is_not_queued_again()
    {
        _reader.ReadEventType("{}").Returns(PeyEventTypes.CodiQrPaymentReceived);
        _inbox.AddIfNewAsync(Arg.Any<IncomingWebhook>(), Arg.Any<CancellationToken>()).Returns((Guid.NewGuid(), false));

        var isNew = await new ReceiveWebhookHandler(_f.Uow, _inbox, _reader, _f.Events, _f.Clock)
            .HandleAsync(new VerifiedWebhook("msg-1", _f.Clock.GetUtcNow(), "{}"), TestContext.Current.CancellationToken);

        isNew.ShouldBeFalse();
        _f.Events.Published.ShouldBeEmpty();
    }

    [Fact]
    public async Task Other_event_types_are_stored_as_ignored()
    {
        _reader.ReadEventType("{}").Returns("bank-account.updated");
        _inbox.AddIfNewAsync(Arg.Any<IncomingWebhook>(), Arg.Any<CancellationToken>()).Returns((Guid.NewGuid(), true));

        await new ReceiveWebhookHandler(_f.Uow, _inbox, _reader, _f.Events, _f.Clock)
            .HandleAsync(new VerifiedWebhook("msg-2", _f.Clock.GetUtcNow(), "{}"), TestContext.Current.CancellationToken);

        await _inbox.Received(1).AddIfNewAsync(Arg.Is<IncomingWebhook>(w => w.Status == WebhookEventStatus.Ignored), Arg.Any<CancellationToken>());
        _f.Events.Published.ShouldBeEmpty();
    }

    [Fact]
    public async Task Worker_does_not_mark_paid_what_pey_does_not_confirm()
    {
        var stored = new StoredWebhook(Guid.NewGuid(), PeyEventTypes.CodiQrPaymentReceived, "{}", WebhookEventStatus.Received);
        _inbox.GetForUpdateAsync(stored.Id, Arg.Any<CancellationToken>()).Returns(stored);
        _reader.ReadPaymentReceived("{}").Returns(new PaymentNotice("tx-1", "idc-1", 50m, "MXN", _f.Clock.GetUtcNow(), null, null));
        _f.Pey.GetQrTransactionsAsync("idc-1", Arg.Any<CancellationToken>()).Returns([]);

        await Handler().HandleAsync(stored.Id, TestContext.Current.CancellationToken);

        await _inbox.Received(1).MarkAsync(stored.Id, WebhookEventStatus.Failed, Arg.Any<DateTimeOffset>(), "NOT_CONFIRMED_BY_PEY", Arg.Any<CancellationToken>());
        await _f.Payments.DidNotReceiveWithAnyArgs().TryAddAsync(default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Worker_records_the_amount_confirmed_by_pey()
    {
        var stored = new StoredWebhook(Guid.NewGuid(), PeyEventTypes.CodiQrPaymentReceived, "{}", WebhookEventStatus.Received);
        _inbox.GetForUpdateAsync(stored.Id, Arg.Any<CancellationToken>()).Returns(stored);
        _reader.ReadPaymentReceived("{}").Returns(new PaymentNotice("tx-1", "idc-1", 999m, "MXN", _f.Clock.GetUtcNow(), null, null));
        _f.Pey.GetQrTransactionsAsync("idc-1", Arg.Any<CancellationToken>())
            .Returns([new PeyQrTransaction("tx-1", true, 50m, "MXN", _f.Clock.GetUtcNow())]);

        await Handler().HandleAsync(stored.Id, TestContext.Current.CancellationToken);

        await _f.Payments.Received(1).TryAddAsync(Arg.Is<PaymentRecord>(p => p.Amount == 50m && p.WebhookEventId == stored.Id), Arg.Any<CancellationToken>());
        await _inbox.Received(1).MarkAsync(stored.Id, WebhookEventStatus.Processed, Arg.Any<DateTimeOffset>(), null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Worker_skips_webhooks_already_processed()
    {
        var stored = new StoredWebhook(Guid.NewGuid(), PeyEventTypes.CodiQrPaymentReceived, "{}", WebhookEventStatus.Processed);
        _inbox.GetForUpdateAsync(stored.Id, Arg.Any<CancellationToken>()).Returns(stored);

        await Handler().HandleAsync(stored.Id, TestContext.Current.CancellationToken);

        await _f.Pey.DidNotReceiveWithAnyArgs().GetQrTransactionsAsync(default!, TestContext.Current.CancellationToken);
    }

    private ProcessWebhookHandler Handler() =>
        new(_f.Uow, _inbox, _reader, _f.Pey, _f.Recorder(), _f.Clock, NullLogger<ProcessWebhookHandler>.Instance);
}
