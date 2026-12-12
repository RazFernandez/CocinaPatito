using MichiPey.Application.Abstractions;
using MichiPey.Application.Bills;
using MichiPey.Application.Messages;
using MichiPey.Application.Payments;
using MichiPey.Domain.Bills;
using MichiPey.Domain.CodiQr;
using NSubstitute;

namespace MichiPey.Application.Tests;

/// <summary>Each staff user only sees and operates the bills they created (decided 10-dec-2026).</summary>
public sealed class BillOwnershipTests
{
    private readonly Fixture _f = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private BillQueries Queries() => new(_f.Uow, _f.Bills, _f.Attempts, _f.Timings, _f.Clock);

    private BillCommands Commands() => new(_f.Uow, _f.Bills, _f.Attempts, _f.Accounts, _f.Audit, _f.Events, _f.Timings, _f.Clock);

    [Fact]
    public async Task Creator_reads_the_bill()
    {
        var bill = _f.NewBill();

        (await Queries().GetAsync(bill.Id, bill.CreatedByUserId, Ct)).ShouldNotBeNull().Id.ShouldBe(bill.Id);
    }

    [Fact]
    public async Task Another_user_reads_nothing()
    {
        var bill = _f.NewBill();

        (await Queries().GetAsync(bill.Id, Guid.CreateVersion7(), Ct)).ShouldBeNull();
        await _f.Attempts.DidNotReceiveWithAnyArgs().ListActiveByBillAsync(default, Ct);
    }

    [Fact]
    public async Task Another_user_cannot_cancel_and_nothing_is_locked()
    {
        var bill = _f.NewBill();
        var stranger = Guid.CreateVersion7();
        _f.Bills.IsCreatedByAsync(bill.Id, stranger, Arg.Any<CancellationToken>()).Returns(false);

        var ex = await Should.ThrowAsync<NotFoundException>(() => Commands().CancelAsync(bill.Id, stranger, null, Ct));

        ex.Code.ShouldBe("BILL_NOT_FOUND");
        await _f.Bills.DidNotReceiveWithAnyArgs().LockAllParticipantsAsync(default, Ct);
        bill.IsOpen.ShouldBeTrue();
        _f.Events.Published.ShouldBeEmpty();
    }

    [Fact]
    public async Task Another_user_cannot_close()
    {
        var bill = _f.NewBill();
        var stranger = Guid.CreateVersion7();
        _f.Bills.IsCreatedByAsync(bill.Id, stranger, Arg.Any<CancellationToken>()).Returns(false);

        (await Should.ThrowAsync<NotFoundException>(() => Commands().CloseAsync(bill.Id, stranger, null, Ct))).Code.ShouldBe("BILL_NOT_FOUND");
        await _f.Bills.DidNotReceiveWithAnyArgs().LockAllParticipantsAsync(default, Ct);
    }

    [Fact]
    public async Task Closing_burns_the_active_qrs_and_tells_the_app()
    {
        var bill = _f.NewBill();
        bill.MarkParticipantPaid(bill.Participants[0].Id, Fixture.Start, Fixture.Start);
        var attempt = _f.ActiveAttempt(bill.Participants[1]);
        _f.Attempts.ListActiveByBillAsync(bill.Id, Arg.Any<CancellationToken>()).Returns([attempt]);
        _f.Attempts.GetForUpdateAsync(attempt.Id, Arg.Any<CancellationToken>()).Returns(attempt);

        await Commands().CloseAsync(bill.Id, bill.CreatedByUserId, null, Ct);

        bill.Status.ShouldBe(BillStatus.Closed);
        attempt.Status.ShouldBe(QrAttemptStatus.Cancelled);
        attempt.QrString.ShouldBeNull();
        _f.Events.Changes.Single().Change.ShouldBe(BillChanges.BillClosed);
        await _f.Audit.Received(1).WriteAsync(Arg.Is<AuditEntry>(a => a.Action == "BILL_CLOSED"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Alerts_ask_only_for_the_users_payments_of_the_last_week()
    {
        var user = Guid.CreateVersion7();
        var alert = new PaymentAlert(Guid.CreateVersion7(), Guid.CreateVersion7(), "Mesa 4", "Ana", "OVERPAID", 60m, 50m, Fixture.Start);
        _f.Payments.ListAlertsAsync(user, Fixture.Start.AddDays(-7), PaymentAlertQueries.MaxListed, Arg.Any<CancellationToken>()).Returns([alert]);

        (await new PaymentAlertQueries(_f.Uow, _f.Payments, _f.Clock).ListAsync(user, Ct)).ShouldBe([alert]);
        await _f.Uow.Received(1).RollbackAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task List_asks_only_for_the_users_open_bills_with_a_limit()
    {
        var user = Guid.CreateVersion7();
        var summary = new BillSummary(Guid.CreateVersion7(), "Mesa 4", "OPEN", "MXN", 100m, 50m, 50m, "EQUAL", 2, 1, Fixture.Start);
        _f.Bills.ListOpenByCreatorAsync(user, BillQueries.MaxListed, Arg.Any<CancellationToken>()).Returns([summary]);

        (await Queries().ListOpenAsync(user, Ct)).ShouldBe([summary]);
        await _f.Uow.Received(1).RollbackAsync(Arg.Any<CancellationToken>());
    }
}
