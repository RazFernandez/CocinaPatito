using MichiPey.Application.Abstractions;
using MichiPey.Application.Messages;
using MichiPey.Application.Payments;
using MichiPey.Domain.CodiQr;
using MichiPey.Domain.Payments;
using Microsoft.Extensions.Logging;

namespace MichiPey.Application.CodiQr;

/// <summary>Counters of one maintenance pass.</summary>
/// <param name="Expired">QRs burned as expired.</param>
/// <param name="Checked">QRs checked with Pey.</param>
/// <param name="PaymentsFound">Payments found by reconciliation (lost or late webhooks).</param>
/// <param name="Errors">Checks that failed (Pey unavailable); retried next pass.</param>
public sealed record QrMaintenanceReport(int Expired, int Checked, int PaymentsFound, int Errors);

/// <summary>
/// Worker job (flow 4.5), run every <see cref="QrTimings.CheckInterval"/>:
/// <list type="number">
/// <item>Burns active QRs whose 20 minutes are over (no call to Pey, so it works even if Pey is down).</item>
/// <item>Asks Pey about every watched QR (active, or expired less than 5 minutes ago) not checked in the
/// last interval, and records payments whose webhook was lost or late.</item>
/// </list>
/// Each QR is handled in its own short transaction; a failure on one does not stop the others.
/// </summary>
/// <param name="uow">Unit of work (a new scope per QR is created by the caller via <paramref name="scopeRunner"/>).</param>
/// <param name="attempts">QR attempts.</param>
/// <param name="scopeRunner">Runs one QR in a fresh DI scope.</param>
/// <param name="clock">Clock.</param>
/// <param name="timings">QR timings.</param>
/// <param name="logger">Logger.</param>
public sealed partial class QrMaintenance(
    IUnitOfWork uow, ICodiQrAttemptRepository attempts, IQrScopeRunner scopeRunner, TimeProvider clock, QrTimings timings,
    ILogger<QrMaintenance> logger)
{
    /// <summary>Maximum QRs handled per step and pass.</summary>
    public const int BatchSize = 100;

    /// <summary>Runs one pass.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    public async Task<QrMaintenanceReport> RunOnceAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await uow.BeginAsync(cancellationToken);
        var overdue = await attempts.ListOverdueActiveAsync(now, BatchSize, cancellationToken);
        var due = await attempts.ListDueForCheckAsync(now, timings, BatchSize, cancellationToken);
        await uow.RollbackAsync(cancellationToken);

        int expired = 0, checkedCount = 0, found = 0, errors = 0;
        foreach (var item in due)
        {
            try
            {
                var result = await scopeRunner.RunAsync((job, ct) => job.CheckWithPeyAsync(item, ct), cancellationToken);
                checkedCount++;
                found += result;
            }
            catch (PeyException ex)
            {
                errors++;
                LogCheckFailed(logger, item.AttemptId, ex.StatusCode, ex.ErrorCode ?? "none");
            }
        }

        foreach (var item in overdue)
        {
            expired += await scopeRunner.RunAsync((job, ct) => job.ExpireAsync(item, ct), cancellationToken);
        }

        return new QrMaintenanceReport(expired, checkedCount, found, errors);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Check with Pey failed for QR attempt {AttemptId} (status {StatusCode}, code {ErrorCode}); retried next pass")]
    private static partial void LogCheckFailed(ILogger logger, Guid attemptId, int? statusCode, string errorCode);
}

/// <summary>Runs a function with a <see cref="QrMaintenanceJob"/> resolved from a new DI scope (own transaction).</summary>
public interface IQrScopeRunner
{
    /// <summary>Runs the function in a new scope.</summary>
    /// <param name="work">Work on one QR.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<int> RunAsync(Func<QrMaintenanceJob, CancellationToken, Task<int>> work, CancellationToken cancellationToken);
}

/// <summary>Work on a single QR attempt, each method in its own transaction.</summary>
/// <param name="uow">Unit of work.</param>
/// <param name="bills">Bills.</param>
/// <param name="attempts">QR attempts.</param>
/// <param name="pey">Pey client.</param>
/// <param name="recorder">Payment recorder.</param>
/// <param name="events">Outbox publisher.</param>
/// <param name="timings">QR timings.</param>
/// <param name="clock">Clock.</param>
public sealed class QrMaintenanceJob(
    IUnitOfWork uow, IBillRepository bills, ICodiQrAttemptRepository attempts, IPeyClient pey, PaymentRecorder recorder,
    IIntegrationEventPublisher events, QrTimings timings, TimeProvider clock)
{
    /// <summary>Burns the QR if it is still active and its lifetime is over.</summary>
    /// <param name="item">QR attempt.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>1 when burned, otherwise 0.</returns>
    public async Task<int> ExpireAsync(CodiQrAttemptRef item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        await uow.BeginAsync(cancellationToken);
        await bills.LockParticipantAsync(item.BillId, item.ParticipantId, cancellationToken);
        var attempt = await attempts.GetForUpdateAsync(item.AttemptId, cancellationToken);
        var now = clock.GetUtcNow();
        if (attempt is null || !attempt.IsActive || !attempt.HasExpired(now))
        {
            await uow.RollbackAsync(cancellationToken);
            return 0;
        }

        attempt.Burn(QrAttemptStatus.Expired, now);
        await attempts.UpdateAsync(attempt, cancellationToken);
        await events.PublishAsync(new BillChanged(item.BillId, BillChanges.QrExpired, item.ParticipantId, now));
        await uow.CommitAsync(cancellationToken);
        return 1;
    }

    /// <summary>Asks Pey about the QR and records any paid transaction not recorded yet.</summary>
    /// <param name="item">QR attempt.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Number of new payments found.</returns>
    /// <exception cref="PeyException">Pey unavailable.</exception>
    public async Task<int> CheckWithPeyAsync(CodiQrAttemptRef item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        await uow.BeginAsync(cancellationToken);
        await bills.LockParticipantAsync(item.BillId, item.ParticipantId, cancellationToken);
        var attempt = await attempts.GetForUpdateAsync(item.AttemptId, cancellationToken);
        var now = clock.GetUtcNow();
        if (attempt is null || !attempt.IsWatched(now, timings))
        {
            await uow.RollbackAsync(cancellationToken);
            return 0;
        }

        var found = 0;
        foreach (var tx in (await pey.GetQrTransactionsAsync(attempt.PeyCodiQrId, cancellationToken)).Where(t => t.IsPaid))
        {
            var result = await recorder.RecordAsync(PaymentRecorder.ToNotice(tx, attempt.PeyCodiQrId, now), PaymentSource.Reconciliation, null, cancellationToken);
            found += result.IsNew ? 1 : 0;
        }

        // The recorder may have changed the attempt: read it again before saving the check time.
        attempt = await attempts.GetForUpdateAsync(item.AttemptId, cancellationToken);
        if (attempt is not null)
        {
            attempt.MarkChecked(now);
            await attempts.UpdateAsync(attempt, cancellationToken);
        }

        await uow.CommitAsync(cancellationToken);
        return found;
    }
}
