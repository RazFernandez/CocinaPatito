// MichiPey.Tools — administration commands (owner role). Configuration comes only from environment
// variables exported by scripts/lib/common.sh; secrets are never passed as command-line arguments.
//
//   migrate             apply db/migrations and create the Wolverine storage tables
//   seed-bank-account   register PEY_BANK_ACCOUNT_ID as the default receiving account
//   seed-staff          create DEV_STAFF_EMAIL with DEV_STAFF_PASSWORD if it does not exist
//   reset-password      set RESET_STAFF_PASSWORD for RESET_STAFF_EMAIL and close that user's sessions
using JasperFx;
using MichiPey.Application;
using MichiPey.Application.Auth;
using MichiPey.Infrastructure;
using MichiPey.Infrastructure.Messaging;
using MichiPey.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.Postgresql;

var command = args.FirstOrDefault() ?? string.Empty;
var builder = Host.CreateApplicationBuilder([]);
builder.Logging.ClearProviders().AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "yyyy-MM-dd HH:mm:ss "; });
builder.Logging.SetMinimumLevel(LogLevel.Information).AddFilter("Wolverine", LogLevel.Warning).AddFilter("JasperFx", LogLevel.Warning);
builder.Services
    .AddMichiPeyApplication(builder.Configuration)
    .AddMichiPeyInfrastructure(builder.Configuration, "michipey-tools", withMessaging: false);
builder.Services.AddScoped<BankAccountAdministration>();

using var host = builder.Build();
var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("MichiPey.Tools");
var config = host.Services.GetRequiredService<IConfiguration>();
var database = config.GetOptions<DatabaseOptions>("MichiPey:Database");

try
{
    switch (command)
    {
        case "migrate":
            DatabaseMigrator.Migrate(database.ToConnectionString("michipey-tools"), logger);
            foreach (var role in new[] { MessagingRole.Api, MessagingRole.Worker })
            {
                await CreateWolverineStorageAsync(database, role);
                logger.LogInformation("Wolverine storage ready in schema {Schema} of {Database}", WolverineSetup.StorageSchema(role), database.Name);
            }

            break;

        case "seed-bank-account":
            await using (var scope = host.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<BankAccountAdministration>()
                    .UpsertDefaultAsync(Required(config, "PEY_BANK_ACCOUNT_ID"), config["PEY_BANK_ACCOUNT_ALIAS"] ?? string.Empty, CancellationToken.None);
            }

            logger.LogInformation("Default receiving bank account registered (Pey bankAccountId from PEY_BANK_ACCOUNT_ID)");
            break;

        case "seed-staff":
            await using (var scope = host.Services.CreateAsyncScope())
            {
                var created = await scope.ServiceProvider.GetRequiredService<StaffAdministration>().CreateIfMissingAsync(
                    Required(config, "DEV_STAFF_EMAIL"), config["DEV_STAFF_DISPLAY_NAME"] ?? string.Empty, Required(config, "DEV_STAFF_PASSWORD"),
                    CancellationToken.None);
                logger.LogInformation(created ? "Staff user created (DEV_STAFF_EMAIL)" : "Staff user already exists (DEV_STAFF_EMAIL); password not changed");
            }

            break;

        case "reset-password":
            await using (var scope = host.Services.CreateAsyncScope())
            {
                if (!await scope.ServiceProvider.GetRequiredService<StaffAdministration>().ResetPasswordAsync(
                    Required(config, "RESET_STAFF_EMAIL"), Required(config, "RESET_STAFF_PASSWORD"), CancellationToken.None))
                {
                    logger.LogError("No active staff user has that e-mail (RESET_STAFF_EMAIL); nothing changed");
                    return 1;
                }
            }

            logger.LogInformation("Password changed (RESET_STAFF_EMAIL); every session of that user was closed");
            break;

        default:
            logger.LogError("Usage: MichiPey.Tools migrate | seed-bank-account | seed-staff | reset-password");
            return 2;
    }

    return 0;
}
catch (Exception ex)
{
    logger.LogError(ex, "Command {Command} failed", command);
    return 1;
}

static string Required(IConfiguration config, string key) =>
    config[key] is { Length: > 0 } value ? value : throw new InvalidOperationException($"{key} is not set.");

// Starting a Wolverine host with the owner role and AutoCreate builds the message storage tables; the
// API and the Worker later use them with the least-privilege role.
static async Task CreateWolverineStorageAsync(DatabaseOptions database, MessagingRole role)
{
    var builder = Host.CreateApplicationBuilder([]);
    builder.Logging.ClearProviders();
    builder.UseWolverine(opts =>
    {
        opts.ServiceName = $"michipey-{role.ToString().ToLowerInvariant()}-migrator";
        opts.PersistMessagesWithPostgresql(database.ToConnectionString("michipey-tools"), WolverineSetup.StorageSchema(role));
        opts.AutoBuildMessageStorageOnStartup = AutoCreate.CreateOrUpdate;
        opts.Durability.Mode = DurabilityMode.Solo;
        opts.Discovery.DisableConventionalDiscovery();
    });
    using var host = builder.Build();
    await host.StartAsync();
    await host.StopAsync();
}
