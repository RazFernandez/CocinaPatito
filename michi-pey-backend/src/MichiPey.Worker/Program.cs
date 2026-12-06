using MichiPey.Application;
using MichiPey.Application.CodiQr;
using MichiPey.Application.Messages;
using MichiPey.Application.Webhooks;
using MichiPey.Domain.CodiQr;
using MichiPey.Infrastructure;
using MichiPey.Infrastructure.Messaging;
using Wolverine;

var builder = Host.CreateApplicationBuilder(args);
var configuration = builder.Configuration;

builder.Services
    .AddMichiPeyApplication(configuration)
    .AddMichiPeyInfrastructure(configuration, "michipey-worker", withMessaging: true);
builder.Services.AddScoped<QrMaintenance>();
builder.Services.AddScoped<IQrScopeRunner, ScopedQrRunner>();
builder.Services.AddHostedService<QrMaintenanceService>();

builder.UseWolverine(opts => WolverineSetup.Configure(
    opts, MessagingRole.Worker,
    configuration.GetOptions<DatabaseOptions>("MichiPey:Database"),
    configuration.GetOptions<RabbitMqOptions>("MichiPey:RabbitMq")));

await builder.Build().RunAsync();

/// <summary>Wolverine handler (Worker): applies a stored Pey webhook. Retried on transient failures.</summary>
public static class WebhookEventReceivedHandler
{
    /// <summary>Processes the webhook in its own DI scope and transaction.</summary>
    /// <param name="message">Message from the API.</param>
    /// <param name="scopes">Scope factory.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    public static async Task Handle(WebhookEventReceived message, IServiceScopeFactory scopes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(scopes);
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ProcessWebhookHandler>().HandleAsync(message.WebhookEventId, cancellationToken);
    }
}

/// <summary>Runs each QR of the maintenance pass in a fresh scope, so each has its own transaction.</summary>
internal sealed class ScopedQrRunner(IServiceScopeFactory scopes) : IQrScopeRunner
{
    public async Task<int> RunAsync(Func<QrMaintenanceJob, CancellationToken, Task<int>> work, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<QrMaintenanceJob>(), cancellationToken);
    }
}

/// <summary>Runs <see cref="QrMaintenance"/> every <see cref="QrTimings.CheckInterval"/> (default 60 s).</summary>
internal sealed partial class QrMaintenanceService(IServiceScopeFactory scopes, QrTimings timings, ILogger<QrMaintenanceService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let Wolverine finish starting (outbox and RabbitMQ) before the first pass.
        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        LogStarted(logger, timings.CheckInterval, timings.LateNoticeWindow);
        using var timer = new PeriodicTimer(timings.CheckInterval);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var report = await scope.ServiceProvider.GetRequiredService<QrMaintenance>().RunOnceAsync(stoppingToken);
                if (report.Expired + report.PaymentsFound + report.Errors > 0)
                {
                    LogReport(logger, report.Expired, report.Checked, report.PaymentsFound, report.Errors);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogPassFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "QR maintenance every {Interval}, late-notice window {Window}")]
    private static partial void LogStarted(ILogger logger, TimeSpan interval, TimeSpan window);

    [LoggerMessage(Level = LogLevel.Information, Message = "QR maintenance: {Expired} expired, {Checked} checked with Pey, {Found} payments found, {Errors} errors")]
    private static partial void LogReport(ILogger logger, int expired, int @checked, int found, int errors);

    [LoggerMessage(Level = LogLevel.Error, Message = "QR maintenance pass failed; retrying next interval")]
    private static partial void LogPassFailed(ILogger logger, Exception exception);
}
