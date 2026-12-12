using MichiPey.Domain.CodiQr;
using MichiPey.Domain.Common;
using MichiPey.Domain.Payments;
using MichiPey.Domain.Splitting;

namespace MichiPey.Domain.Tests;

public sealed class CodiQrAttemptTests
{
    private static readonly DateTimeOffset SentAt = new(2026, 11, 29, 19, 40, 0, TimeSpan.Zero);

    private static CodiQrAttempt NewAttempt() =>
        CodiQrAttempt.Issue(Guid.CreateVersion7(), Guid.CreateVersion7(), "35a13c183a", "{\"TYP\":19}", 333.34m, PeyNumRef.Parse("42"), SentAt, QrTimings.Default);

    [Fact]
    public void Issue_counts_twenty_minutes_from_the_request_to_pey()
    {
        var attempt = NewAttempt();

        attempt.Status.ShouldBe(QrAttemptStatus.Active);
        attempt.ExpiresAt.ShouldBe(SentAt.AddMinutes(20));
        attempt.HasExpired(SentAt.AddMinutes(19).AddSeconds(59)).ShouldBeFalse();
        attempt.HasExpired(SentAt.AddMinutes(20)).ShouldBeTrue();
    }

    [Theory]
    [InlineData(QrAttemptStatus.Paid)]
    [InlineData(QrAttemptStatus.Expired)]
    [InlineData(QrAttemptStatus.Replaced)]
    [InlineData(QrAttemptStatus.Cancelled)]
    public void Burn_erases_the_qr_text(QrAttemptStatus reason)
    {
        var attempt = NewAttempt();
        attempt.Burn(reason, SentAt.AddMinutes(1));

        attempt.Status.ShouldBe(reason);
        attempt.QrString.ShouldBeNull();
        attempt.BurnedAt.ShouldBe(SentAt.AddMinutes(1));
    }

    [Fact]
    public void A_burned_qr_cannot_be_burned_again()
    {
        var attempt = NewAttempt();
        attempt.Burn(QrAttemptStatus.Replaced, SentAt);

        Should.Throw<DomainException>(() => attempt.Burn(QrAttemptStatus.Expired, SentAt)).Code.ShouldBe(DomainErrors.QrAttemptNotActive);
    }

    [Fact]
    public void A_late_payment_on_an_expired_qr_keeps_its_burn_time()
    {
        var attempt = NewAttempt();
        attempt.Burn(QrAttemptStatus.Expired, SentAt.AddMinutes(20));

        attempt.MarkPaid(SentAt.AddMinutes(22));

        attempt.Status.ShouldBe(QrAttemptStatus.Paid);
        attempt.BurnedAt.ShouldBe(SentAt.AddMinutes(20));
    }

    [Fact]
    public void Watched_while_active_and_five_minutes_after_expiry()
    {
        var attempt = NewAttempt();
        attempt.IsWatched(SentAt.AddMinutes(10), QrTimings.Default).ShouldBeTrue();

        attempt.Burn(QrAttemptStatus.Expired, SentAt.AddMinutes(20));
        attempt.IsWatched(SentAt.AddMinutes(24).AddSeconds(59), QrTimings.Default).ShouldBeTrue();
        attempt.IsWatched(SentAt.AddMinutes(25), QrTimings.Default).ShouldBeFalse();
    }

    [Theory]
    [InlineData(QrAttemptStatus.Replaced)]
    [InlineData(QrAttemptStatus.Cancelled)]
    public void Replaced_and_cancelled_qrs_are_watched_while_they_can_be_paid(QrAttemptStatus reason)
    {
        var attempt = NewAttempt();
        attempt.Burn(reason, SentAt.AddMinutes(1));

        attempt.IsWatched(SentAt.AddMinutes(2), QrTimings.Default).ShouldBeTrue("Pey cannot revoke a QR");
        attempt.IsWatched(SentAt.AddMinutes(25), QrTimings.Default).ShouldBeFalse();
    }

    [Fact]
    public void Paid_qrs_are_not_watched()
    {
        var attempt = NewAttempt();
        attempt.MarkPaid(SentAt.AddMinutes(1));

        attempt.IsWatched(SentAt.AddMinutes(2), QrTimings.Default).ShouldBeFalse();
    }

    [Theory]
    [InlineData(0, 15)]
    [InlineData(10, 5)]
    [InlineData(14.2, 1)]
    [InlineData(15, 0)]
    [InlineData(60, 0)]
    public void Reissue_waits_fifteen_seconds_per_person(double secondsSincePrevious, int expectedRetryAfter)
    {
        var wait = QrIssuePolicy.RemainingWait(SentAt, SentAt.AddSeconds(secondsSincePrevious), QrTimings.Default.MinReissueInterval);

        QrIssuePolicy.RetryAfterSeconds(wait).ShouldBe(expectedRetryAfter);
    }

    [Fact]
    public void First_qr_of_a_person_does_not_wait()
    {
        QrIssuePolicy.RemainingWait(null, SentAt, TimeSpan.FromSeconds(15)).ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public void Timings_reject_a_lifetime_shorter_than_peys_minimum()
    {
        Should.Throw<InvalidOperationException>(() => new QrTimings { Lifetime = TimeSpan.FromMinutes(5) }.Validate());
        QrTimings.Default.LifetimeSeconds.ShouldBe(1200);
    }
}

public sealed class PeyNumRefTests
{
    [Theory]
    [InlineData("9423", "0009423", "9423")]
    [InlineData("0", "0000000", "0")]
    [InlineData("1234567", "1234567", "1234567")]
    public void Parse_pads_to_seven_digits(string raw, string stored, string sent)
    {
        var numRef = PeyNumRef.Parse(raw);

        numRef.Value.ShouldBe(stored);
        numRef.ToPeyValue().ShouldBe(sent);
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345678")]
    [InlineData("12a")]
    public void Parse_rejects_invalid_references(string raw)
    {
        Should.Throw<DomainException>(() => PeyNumRef.Parse(raw)).Code.ShouldBe(DomainErrors.InvalidNumRef);
    }

    [Fact]
    public void FromSequence_keeps_the_last_seven_digits()
    {
        PeyNumRef.FromSequence(123456789).Value.ShouldBe("3456789");
    }
}

public sealed class PaymentRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 20, 0, 0, TimeSpan.Zero);

    private static (Bills.Bill Bill, CodiQrAttempt Attempt) Setup(int people = 2, decimal total = 100m)
    {
        var bill = BillTests.NewBill(total, people);
        var attempt = CodiQrAttempt.Issue(Guid.CreateVersion7(), bill.Participants[0].Id, "idc", "qr", bill.Participants[0].ShareAmount,
            PeyNumRef.Parse("1"), Now, QrTimings.Default);
        return (bill, attempt);
    }

    [Fact]
    public void Exact_amount_counts_as_paid()
    {
        var (bill, attempt) = Setup();

        PaymentRules.Decide(bill, attempt, 50m).ShouldBe(new PaymentDecision(true, null));
    }

    [Fact]
    public void Unknown_qr_is_flagged()
    {
        PaymentRules.Decide(null, null, 50m).UnexpectedReason.ShouldBe(UnexpectedPaymentReason.UnknownQr);
    }

    [Fact]
    public void Less_money_does_not_count_and_is_flagged()
    {
        var (bill, attempt) = Setup();

        PaymentRules.Decide(bill, attempt, 49.99m).ShouldBe(new PaymentDecision(false, UnexpectedPaymentReason.AmountMismatch));
    }

    [Fact]
    public void More_money_counts_but_is_flagged()
    {
        var (bill, attempt) = Setup();

        PaymentRules.Decide(bill, attempt, 60m).ShouldBe(new PaymentDecision(true, UnexpectedPaymentReason.Overpaid));
    }

    [Fact]
    public void Second_payment_of_the_same_person_is_flagged()
    {
        var (bill, attempt) = Setup();
        bill.MarkParticipantPaid(attempt.ParticipantId, Now, Now);

        PaymentRules.Decide(bill, attempt, 50m).UnexpectedReason.ShouldBe(UnexpectedPaymentReason.AlreadyPaid);
    }

    [Fact]
    public void Payment_to_a_cancelled_bill_is_flagged()
    {
        var (bill, attempt) = Setup();
        bill.Cancel(Now);

        PaymentRules.Decide(bill, attempt, 50m).UnexpectedReason.ShouldBe(UnexpectedPaymentReason.BillCancelled);
    }

    [Fact]
    public void Payment_of_a_pending_person_after_closing_is_flagged()
    {
        var (bill, attempt) = Setup();
        bill.MarkParticipantPaid(bill.Participants[1].Id, Now, Now);
        bill.Close(Now);

        PaymentRules.Decide(bill, attempt, 50m).ShouldBe(new PaymentDecision(false, UnexpectedPaymentReason.BillClosed));
    }

    [Fact]
    public void Split_with_one_person_accepts_one_cent()
    {
        var bill = BillTests.NewBill(total: 0.01m, people: 1, method: SplitMethod.Equal);

        bill.Participants[0].ShareAmount.ShouldBe(0.01m);
    }
}
