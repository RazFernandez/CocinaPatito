using MichiPey.Application.Abstractions;
using MichiPey.Application.Messages;
using MichiPey.Application.Payments;
using MichiPey.Domain.Bills;
using MichiPey.Domain.CodiQr;
using MichiPey.Domain.Payments;
using MichiPey.Domain.Splitting;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace MichiPey.Application.Tests;

/// <summary>Substitutes for every port plus helpers to build domain objects.</summary>
internal sealed class Fixture
{
    public static readonly DateTimeOffset Start = new(2026, 11, 29, 19, 0, 0, TimeSpan.Zero);

    public FakeTimeProvider Clock { get; } = new(Start);
    public IUnitOfWork Uow { get; } = Substitute.For<IUnitOfWork>();
    public IBillRepository Bills { get; } = Substitute.For<IBillRepository>();
    public ICodiQrAttemptRepository Attempts { get; } = Substitute.For<ICodiQrAttemptRepository>();
    public IPaymentRepository Payments { get; } = Substitute.For<IPaymentRepository>();
    public IBankAccountRepository Accounts { get; } = Substitute.For<IBankAccountRepository>();
    public IPeyClient Pey { get; } = Substitute.For<IPeyClient>();
    public IAuditLog Audit { get; } = Substitute.For<IAuditLog>();
    public CapturingPublisher Events { get; } = new();
    public QrTimings Timings { get; } = QrTimings.Default;
    public BankAccount Account { get; } = new(Guid.CreateVersion7(), "01JBAVWE4NS5TGXHWGMX3KH23Q", "Caja", "1234", "ACTIVE", true);

    public Fixture()
    {
        Accounts.GetAsync(Account.Id, Arg.Any<CancellationToken>()).Returns(Account);
        Accounts.GetDefaultAsync(Arg.Any<CancellationToken>()).Returns(Account);
        Payments.TryAddAsync(Arg.Any<PaymentRecord>(), Arg.Any<CancellationToken>()).Returns(true);
        Attempts.NextNumRefSequenceAsync(Arg.Any<CancellationToken>()).Returns(42L);
    }

    public PaymentRecorder Recorder() => new(Bills, Attempts, Payments, Audit, Events, Clock);

    public Bill NewBill(int people = 2, decimal total = 100m)
    {
        var bill = Bill.Create(
            new NewBill(Guid.CreateVersion7(), Account.Id, "MXN", "Mesa 4", total, SplitMethod.Equal,
                [.. Enumerable.Range(0, people).Select(_ => new ParticipantDraft(null, null))]),
            Clock.GetUtcNow(), Guid.CreateVersion7);
        Bills.GetAsync(bill.Id, Arg.Any<CancellationToken>()).Returns(bill);
        Bills.GetLockedAsync(bill.Id, Arg.Any<CancellationToken>()).Returns(bill);
        Bills.FindBillIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(bill.Id);
        Bills.LockParticipantAsync(bill.Id, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        // Tests that do not care about ownership act as the creator; ownership tests override it for one user.
        Bills.IsCreatedByAsync(bill.Id, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        return bill;
    }

    public CodiQrAttempt ActiveAttempt(BillParticipant participant, string peyId = "idc-1") =>
        CodiQrAttempt.Issue(Guid.CreateVersion7(), participant.Id, peyId, "{\"TYP\":19}", participant.ShareAmount, PeyNumRef.Parse("7"),
            Clock.GetUtcNow(), Timings);
}

/// <summary>Records what a use case publishes through the outbox.</summary>
internal sealed class CapturingPublisher : IIntegrationEventPublisher
{
    public List<object> Published { get; } = [];

    public IEnumerable<BillChanged> Changes => Published.OfType<BillChanged>();

    public ValueTask PublishAsync<T>(T message)
        where T : class
    {
        Published.Add(message);
        return ValueTask.CompletedTask;
    }
}
