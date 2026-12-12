using MichiPey.Application.Auth;
using MichiPey.Application.Bills;
using MichiPey.Application.CodiQr;
using MichiPey.Application.Payments;
using MichiPey.Application.Webhooks;
using MichiPey.Domain.CodiQr;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace MichiPey.Application;

/// <summary>Registers the use cases.</summary>
public static class DependencyInjection
{
    /// <summary>
    /// Adds every use case as <b>scoped</b> (one per request or message), the QR timings and the session
    /// lifetimes from configuration. No singleton holds state that is saved or that manages sessions.
    /// </summary>
    /// <param name="services">Service collection.</param>
    /// <param name="configuration">Configuration (sections <c>MichiPey:Qr</c> and <c>MichiPey:Auth</c>).</param>
    public static IServiceCollection AddMichiPeyApplication(this IServiceCollection services, IConfiguration configuration)
    {
        var timings = configuration.GetSection("MichiPey:Qr").Get<QrTimings>() ?? QrTimings.Default;
        timings.Validate();
        services.AddSingleton(timings);   // immutable settings record
        services.AddSingleton(configuration.GetSection("MichiPey:Auth").Get<AuthOptions>() ?? new AuthOptions());
        services.AddSingleton(TimeProvider.System);

        services.AddScoped<BillQueries>();
        services.AddScoped<BillCommands>();
        services.AddScoped<IssueQrHandler>();
        services.AddScoped<PaymentRecorder>();
        services.AddScoped<PaymentAlertQueries>();
        services.AddScoped<ReceiveWebhookHandler>();
        services.AddScoped<ProcessWebhookHandler>();
        services.AddScoped<QrMaintenanceJob>();
        services.AddScoped<AuthService>();
        services.AddScoped<StaffAdministration>();
        services.AddScoped<StaffAccounts>();
        return services;
    }
}
