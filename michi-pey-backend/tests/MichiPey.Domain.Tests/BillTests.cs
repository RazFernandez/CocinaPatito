using MichiPey.Domain.Bills;
using MichiPey.Domain.Common;
using MichiPey.Domain.Splitting;

namespace MichiPey.Domain.Tests;

public sealed class BillTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 18, 0, 0, TimeSpan.Zero);
    private static readonly Guid Staff = Guid.CreateVersion7();
    private static readonly Guid Account = Guid.CreateVersion7();

    internal static Bill NewBill(decimal total = 1000m, int people = 3, SplitMethod method = SplitMethod.Equal, decimal?[]? amounts = null, string?[]? labels = null)
    {
        var drafts = Enumerable.Range(0, people).Select(i => new ParticipantDraft(labels?[i], amounts?[i])).ToList();
        return Bill.Create(new NewBill(Staff, Account, "MXN", "Mesa 4", total, method, drafts), Now, Guid.CreateVersion7);
    }

    [Fact]
    public void Create_computes_shares_and_default_labels()
    {
        var bill = NewBill(labels: [null, "  Ana ", ""]);

        bill.Status.ShouldBe(BillStatus.Open);
        bill.Participants.Select(p => p.ShareAmount).ShouldBe([333.34m, 333.33m, 333.33m]);
        bill.Participants.Select(p => p.Label).ShouldBe(["Persona 1", "Ana", "Persona 3"]);
        bill.Participants.Select(p => p.Position).ShouldBe([1, 2, 3]);
        bill.Participants.ShouldAllBe(p => p.Status == ParticipantStatus.Pending);
    }

    [Fact]
    public void Create_custom_split_uses_given_amounts()
    {
        var bill = NewBill(total: 100m, people: 2, method: SplitMethod.Custom, amounts: [70m, 30m]);

        bill.Participants.Select(p => p.ShareAmount).ShouldBe([70m, 30m]);
    }

    [Fact]
    public void Create_rejects_amounts_in_an_equal_split()
    {
        Should.Throw<DomainException>(() => NewBill(total: 100m, people: 2, amounts: [70m, 30m])).Code.ShouldBe(DomainErrors.InvalidSplitInput);
    }

    [Fact]
    public void Create_rejects_missing_amounts_in_a_custom_split()
    {
        Should.Throw<DomainException>(() => NewBill(total: 100m, people: 2, method: SplitMethod.Custom, amounts: [70m, null]))
            .Code.ShouldBe(DomainErrors.InvalidSplitInput);
    }

    [Theory]
    [InlineData("USD")]
    [InlineData("")]
    public void Create_rejects_currencies_other_than_mxn(string currency)
    {
        Should.Throw<DomainException>(() => Bill.Create(
            new NewBill(Staff, Account, currency, "Mesa", 100m, SplitMethod.Equal, [new(null, null)]), Now, Guid.CreateVersion7))
            .Code.ShouldBe(DomainErrors.UnsupportedCurrency);
    }

    [Fact]
    public void Create_rejects_labels_longer_than_40_characters()
    {
        Should.Throw<DomainException>(() => NewBill(people: 1, total: 10m, labels: [new string('a', 41)])).Code.ShouldBe(DomainErrors.InvalidText);
    }

    [Fact]
    public void Paying_everybody_settles_the_bill()
    {
        var bill = NewBill(total: 100m, people: 2);
        var later = Now.AddMinutes(5);

        bill.MarkParticipantPaid(bill.Participants[0].Id, later, later).ShouldBeFalse();
        bill.Status.ShouldBe(BillStatus.Open);
        bill.PaidAmount.ShouldBe(50m);

        bill.MarkParticipantPaid(bill.Participants[1].Id, later, later).ShouldBeTrue();
        bill.Status.ShouldBe(BillStatus.Settled);
        bill.SettledAt.ShouldBe(later);
    }

    [Fact]
    public void A_participant_cannot_pay_twice()
    {
        var bill = NewBill(total: 100m, people: 2);
        bill.MarkParticipantPaid(bill.Participants[0].Id, Now, Now);

        Should.Throw<DomainException>(() => bill.MarkParticipantPaid(bill.Participants[0].Id, Now, Now)).Code.ShouldBe(DomainErrors.ParticipantAlreadyPaid);
    }

    [Fact]
    public void Cancel_is_only_allowed_without_payments()
    {
        var bill = NewBill(total: 100m, people: 2);
        bill.MarkParticipantPaid(bill.Participants[0].Id, Now, Now);

        Should.Throw<DomainException>(() => bill.Cancel(Now)).Code.ShouldBe(DomainErrors.BillHasPayments);
    }

    [Fact]
    public void A_cancelled_bill_cannot_be_charged()
    {
        var bill = NewBill(total: 100m, people: 2);
        bill.Cancel(Now);

        bill.Status.ShouldBe(BillStatus.Cancelled);
        Should.Throw<DomainException>(() => bill.EnsureCanCharge(bill.Participants[0].Id)).Code.ShouldBe(DomainErrors.BillNotOpen);
    }

    [Fact]
    public void Closing_keeps_the_payments_and_the_pending_amount()
    {
        var bill = NewBill(total: 100m, people: 2);
        bill.MarkParticipantPaid(bill.Participants[0].Id, Now, Now);
        var later = Now.AddMinutes(30);

        bill.Close(later);

        bill.Status.ShouldBe(BillStatus.Closed);
        bill.ClosedAt.ShouldBe(later);
        bill.PaidAmount.ShouldBe(50m);
        bill.Participants[1].Status.ShouldBe(ParticipantStatus.Pending, "nobody is marked as paid by closing");
        Should.Throw<DomainException>(() => bill.EnsureCanCharge(bill.Participants[1].Id)).Code.ShouldBe(DomainErrors.BillNotOpen);
        Should.Throw<DomainException>(() => bill.Close(later)).Code.ShouldBe(DomainErrors.BillNotOpen);
    }

    [Fact]
    public void A_bill_without_payments_is_cancelled_not_closed()
    {
        var bill = NewBill(total: 100m, people: 2);

        Should.Throw<DomainException>(() => bill.Close(Now)).Code.ShouldBe(DomainErrors.BillHasNoPayments);
        bill.IsOpen.ShouldBeTrue();
    }

    [Fact]
    public void Unknown_participant_is_reported()
    {
        Should.Throw<DomainException>(() => NewBill().GetParticipant(Guid.NewGuid())).Code.ShouldBe(DomainErrors.ParticipantNotFound);
    }
}
