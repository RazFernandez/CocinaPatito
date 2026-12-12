using Dapper;
using MichiPey.Application.Abstractions;
using MichiPey.Infrastructure.Messaging;
using MichiPey.Infrastructure.Pey;
using MichiPey.Infrastructure.Persistence;
using MichiPey.Infrastructure.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace MichiPey.Infrastructure;

/// <summary>Registers the adapters.</summary>
public static class DependencyInjection
{
    /// <summary>
    /// Adds persistence, Pey, cryptography and the outbox. Everything that saves data or handles sessions is
    /// <b>scoped</b>. The only singletons are the connection pool (<see cref="NpgsqlDataSource"/>, which holds
    /// no business state) and immutable settings.
    /// </summary>
    /// <param name="services">Service collection.</param>
    /// <param name="configuration">Configuration.</param>
    /// <param name="applicationName">Name shown in PostgreSQL's pg_stat_activity.</param>
    /// <param name="withMessaging">True for the API and the Worker (Wolverine outbox); false for MichiPey.Tools.</param>
    public static IServiceCollection AddMichiPeyInfrastructure(
        this IServiceCollection services, IConfiguration configuration, string applicationName, bool withMessaging)
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;

        services.Configure<DatabaseOptions>(configuration.GetSection("MichiPey:Database"));
        services.Configure<RabbitMqOptions>(configuration.GetSection("MichiPey:RabbitMq"));
        services.Configure<PeyOptions>(configuration.GetSection("MichiPey:Pey"));
        services.Configure<JwtOptions>(configuration.GetSection("MichiPey:Jwt"));
        services.Configure<EncryptionOptions>(configuration.GetSection("MichiPey:Encryption"));

        services.AddSingleton(sp => new NpgsqlDataSourceBuilder(
            sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ToConnectionString(applicationName)).Build());

        services.AddScoped<DbSession>();
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<DbSession>());
        if (withMessaging)
        {
            services.AddScoped<WolverineOutbox>();
            services.AddScoped<IOutbox>(sp => sp.GetRequiredService<WolverineOutbox>());
            services.AddScoped<IIntegrationEventPublisher>(sp => sp.GetRequiredService<WolverineOutbox>());
        }
        else
        {
            services.AddScoped<NoOutbox>();
            services.AddScoped<IOutbox>(sp => sp.GetRequiredService<NoOutbox>());
            services.AddScoped<IIntegrationEventPublisher>(sp => sp.GetRequiredService<NoOutbox>());
        }

        services.AddScoped<IBillRepository, BillRepository>();
        services.AddScoped<ICodiQrAttemptRepository, CodiQrAttemptRepository>();
        services.AddScoped<IPaymentRepository, PaymentRepository>();
        services.AddScoped<IWebhookEventRepository, WebhookEventRepository>();
        services.AddScoped<IBankAccountRepository, BankAccountRepository>();
        services.AddScoped<IStaffUserRepository, StaffUserRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<IStaffSessionRepository, StaffSessionRepository>();
        services.AddScoped<ILoginFailureRepository, LoginFailureRepository>();
        services.AddScoped<IAuditLog, AuditLog>();

        services.AddScoped<FieldEncryptor>();
        services.AddScoped<KeyedHasher>();
        services.AddScoped<IPasswordHasher, Argon2idPasswordHasher>();
        services.AddScoped<IRefreshTokenFactory, RefreshTokenFactory>();
        services.AddScoped<IAccessTokenIssuer, JwtAccessTokenIssuer>();
        services.AddScoped<StandardWebhookVerifier>();

        services.AddScoped<IPeyWebhookPayloadReader, PeyWebhookPayloadReader>();
        services.AddHttpClient<IPeyClient, PeyClient>((sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<PeyOptions>>().Value;
            client.BaseAddress = new Uri(options.BaseUrl.ToString().TrimEnd('/') + "/");
            client.Timeout = options.Timeout;
        });

        return services;
    }

    /// <summary>Reads a bound options section, for code that runs before the container is built.</summary>
    /// <typeparam name="T">Options type.</typeparam>
    /// <param name="configuration">Configuration.</param>
    /// <param name="section">Section path.</param>
    public static T GetOptions<T>(this IConfiguration configuration, string section)
        where T : new() => configuration.GetSection(section).Get<T>() ?? new T();
}
