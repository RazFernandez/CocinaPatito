using MichiPey.Application.Abstractions;
using MichiPey.Application.CodiQr;
using MichiPey.Application.Messages;
using MichiPey.Domain.CodiQr;
using MichiPey.Domain.Common;
using NSubstitute;

namespace MichiPey.Application.Tests;

public sealed class IssueQrHandlerTests
{
    private readonly Fixture _f = new();

    private IssueQrHandler Handler() =>
        new(_f.Uow, _f.Bills, _f.Attempts, _f.Accounts, _f.Pey, _f.Recorder(), _f.Audit, _f.Events, _f.Timings, _f.Clock);

    [Fact]
    public async Task Issues_a_qr_with_twenty_minutes_counted_from_the_request()
    {
        var bill = _f.NewBill();
        var participant = bill.Participants[1];
        var sentAt = _f.Clock.GetUtcNow();
        PeyCreateQrRequest? sent = null;
        _f.Pey.CreateCodiQrAsync(Arg.Do<PeyCreateQrRequest>(r => sent = r), Arg.Any<CancellationToken>())
            .Returns(_ => { _f.Clock.Advance(TimeSpan.FromSeconds(2)); return new PeyCreatedQr("idc-new", "{\"TYP\":19}"); });

        var result = await Handler().HandleAsync(new IssueQrCommand(Guid.NewGuid(), bill.Id, participant.Id, "10.0.0.1"), TestContext.Current.CancellationToken);

        result.Outcome.ShouldBe(IssueQrOutcome.Issued);
        result.Qr!.QrString.ShouldBe("{\"TYP\":19}");
        result.Qr.IssuedAt.ShouldBe(sentAt);
        result.Qr.ExpiresAt.ShouldBe(sentAt.AddMinutes(20));
        sent!.ExpirationSeconds.ShouldBe(1200);
        sent.Amount.ShouldBe(participant.ShareAmount);
        sent.NumRef.ShouldBe("42");
        sent.PeyBankAccountId.ShouldBe(_f.Account.PeyBankAccountId);
        sent.Concept.ShouldBe("Mesa 4 (2/2)");
        sent.Metadata.Keys.ShouldBe(["billId", "participantId", "attemptId"], ignoreOrder: true);
        await _f.Attempts.Received(1).AddAsync(Arg.Is<CodiQrAttempt>(a => a.PeyCodiQrId == "idc-new" && a.IsActive), Arg.Any<CancellationToken>());
        await _f.Uow.Received(1).CommitAsync(Arg.Any<CancellationToken>());
        _f.Events.Changes.Single().Change.ShouldBe(BillChanges.QrIssued);
    }

    [Fact]
    public async Task Refuses_a_second_qr_for_the_same_person_within_fifteen_seconds()
    {
        var bill = _f.NewBill();
        var participant = bill.Participants[0];
        _f.Attempts.GetLatestIssuedAtAsync(participant.Id, Arg.Any<CancellationToken>()).Returns(_f.Clock.GetUtcNow().AddSeconds(-10));

        var result = await Handler().HandleAsync(new IssueQrCommand(Guid.NewGuid(), bill.Id, participant.Id, null), TestContext.Current.CancellationToken);

        result.Outcome.ShouldBe(IssueQrOutcome.TooSoon);
        result.RetryAfterSeconds.ShouldBe(5);
        await _f.Pey.DidNotReceiveWithAnyArgs().CreateCodiQrAsync(default!, TestContext.Current.CancellationToken);
        await _f.Uow.Received(1).RollbackAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Replaces_the_previous_active_qr_after_checking_it_was_not_paid()
    {
        var bill = _f.NewBill();
        var participant = bill.Participants[0];
        var previous = _f.ActiveAttempt(participant, "idc-old");
        _f.Attempts.GetLatestIssuedAtAsync(participant.Id, Arg.Any<CancellationToken>()).Returns(_f.Clock.GetUtcNow().AddMinutes(-3));
        _f.Attempts.GetActiveForUpdateAsync(participant.Id, Arg.Any<CancellationToken>()).Returns(previous);
        _f.Pey.GetQrTransactionsAsync("idc-old", Arg.Any<CancellationToken>()).Returns([]);
        _f.Pey.CreateCodiQrAsync(Arg.Any<PeyCreateQrRequest>(), Arg.Any<CancellationToken>()).Returns(new PeyCreatedQr("idc-new", "qr"));

        var result = await Handler().HandleAsync(new IssueQrCommand(Guid.NewGuid(), bill.Id, participant.Id, null), TestContext.Current.CancellationToken);

        result.Outcome.ShouldBe(IssueQrOutcome.Issued);
        previous.Status.ShouldBe(QrAttemptStatus.Replaced);
        previous.QrString.ShouldBeNull();
        await _f.Attempts.Received(1).UpdateAsync(previous, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Does_not_issue_when_the_previous_qr_turns_out_to_be_paid()
    {
        var bill = _f.NewBill();
        var participant = bill.Participants[0];
        var previous = _f.ActiveAttempt(participant, "idc-old");
        _f.Attempts.GetLatestIssuedAtAsync(participant.Id, Arg.Any<CancellationToken>()).Returns(_f.Clock.GetUtcNow().AddMinutes(-3));
        _f.Attempts.GetActiveForUpdateAsync(participant.Id, Arg.Any<CancellationToken>()).Returns(previous);
        _f.Attempts.FindByPeyIdAsync("idc-old", Arg.Any<CancellationToken>()).Returns(previous);
        _f.Attempts.GetForUpdateAsync(previous.Id, Arg.Any<CancellationToken>()).Returns(previous);
        _f.Pey.GetQrTransactionsAsync("idc-old", Arg.Any<CancellationToken>())
            .Returns([new PeyQrTransaction("tx-1", true, participant.ShareAmount, "MXN", _f.Clock.GetUtcNow())]);

        var result = await Handler().HandleAsync(new IssueQrCommand(Guid.NewGuid(), bill.Id, participant.Id, null), TestContext.Current.CancellationToken);

        result.Outcome.ShouldBe(IssueQrOutcome.AlreadyPaid);
        participant.IsPaid.ShouldBeTrue();
        await _f.Pey.DidNotReceiveWithAnyArgs().CreateCodiQrAsync(default!, TestContext.Current.CancellationToken);
        await _f.Uow.Received(1).CommitAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Rejects_a_participant_that_already_paid()
    {
        var bill = _f.NewBill();
        bill.MarkParticipantPaid(bill.Participants[0].Id, _f.Clock.GetUtcNow(), _f.Clock.GetUtcNow());

        var ex = await Should.ThrowAsync<DomainException>(() =>
            Handler().HandleAsync(new IssueQrCommand(Guid.NewGuid(), bill.Id, bill.Participants[0].Id, null), TestContext.Current.CancellationToken));

        ex.Code.ShouldBe(DomainErrors.ParticipantAlreadyPaid);
    }

    [Fact]
    public async Task Another_users_bill_is_not_found_and_pey_is_not_called()
    {
        var bill = _f.NewBill();
        var stranger = Guid.CreateVersion7();
        _f.Bills.IsCreatedByAsync(bill.Id, stranger, Arg.Any<CancellationToken>()).Returns(false);

        var ex = await Should.ThrowAsync<Bills.NotFoundException>(() =>
            Handler().HandleAsync(new IssueQrCommand(stranger, bill.Id, bill.Participants[0].Id, null), TestContext.Current.CancellationToken));

        ex.Code.ShouldBe("BILL_NOT_FOUND");
        await _f.Bills.DidNotReceiveWithAnyArgs().LockParticipantAsync(default, default, TestContext.Current.CancellationToken);
        await _f.Pey.DidNotReceiveWithAnyArgs().CreateCodiQrAsync(default!, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Unknown_participant_is_not_found()
    {
        _f.Bills.LockParticipantAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(false);

        await Should.ThrowAsync<Bills.NotFoundException>(() =>
            Handler().HandleAsync(new IssueQrCommand(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null), TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("Mesa 4", 2, 3, "Mesa 4 (2/3)")]
    [InlineData("Una cuenta con un nombre larguisimo de verdad", 12, 20, "Una cuenta con un nombre larguis (12/20)")]
    public void Concept_never_includes_labels_and_fits_forty_characters(string title, int position, int count, string expected)
    {
        var concept = IssueQrHandler.BuildConcept(title, position, count);

        concept.ShouldBe(expected);
        concept.Length.ShouldBeLessThanOrEqualTo(IssueQrHandler.MaxConceptLength);
    }
}
