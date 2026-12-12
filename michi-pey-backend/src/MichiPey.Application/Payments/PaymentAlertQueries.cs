using MichiPey.Application.Abstractions;

namespace MichiPey.Application.Payments;

/// <summary>
/// Reads the payments that arrived but do not match their bill (read-only transaction, always rolled back). The app
/// asks for them because the live stream of a bill ends when it is settled, cancelled or closed, and money can
/// still arrive later. Each staff user only sees the payments of their own bills.
/// </summary>
/// <param name="uow">Unit of work.</param>
/// <param name="payments">Payments.</param>
/// <param name="clock">Clock.</param>
public sealed class PaymentAlertQueries(IUnitOfWork uow, IPaymentRepository payments, TimeProvider clock)
{
    /// <summary>Largest number of alerts returned.</summary>
    public const int MaxListed = 50;

    /// <summary>How long a flagged payment is listed.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromDays(7);

    /// <summary>Flagged payments of the last <see cref="Window"/>, newest first.</summary>
    /// <param name="staffUserId">Authenticated staff user.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public async Task<IReadOnlyList<PaymentAlert>> ListAsync(Guid staffUserId, CancellationToken cancellationToken)
    {
        await uow.BeginAsync(cancellationToken);
        try
        {
            return await payments.ListAlertsAsync(staffUserId, clock.GetUtcNow() - Window, MaxListed, cancellationToken);
        }
        finally
        {
            await uow.RollbackAsync(cancellationToken);
        }
    }
}
