using JasperFx;
using MichiPey.Application.Abstractions;
using MichiPey.Application.Messages;
using MichiPey.Infrastructure.Persistence;
using Npgsql;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Postgresql;
using Wolverine.RabbitMQ;
using Wolverine.RDBMS;
using Wolverine.Runtime;

namespace MichiPey.Infrastructure.Messaging;

/// <summary>RabbitMQ names shared by the API and the Worker.</summary>
public static class Topology
{
    /// <summary>Queue with <see cref="WebhookEventReceived"/>, consumed by the Worker.</summary>
    public const string WebhookQueue = "michipey.webhooks";

    /// <summary>Fan-out exchange with <see cref="BillChanged"/>.</summary>
    public const string BillChangesExchange = "michipey.bill-changes";

    /// <summary>Queue bound to <see cref="BillChangesExchange"/>, consumed by the API to feed SSE.</summary>
    public const string ApiBillChangesQueue = "michipey.api.bill-changes";
}

/// <summary>Which process configures Wolverine.</summary>
public enum MessagingRole
{
    /// <summary>MichiPey.Api: publishes webhooks, listens to bill changes.</summary>
    Api = 1,

    /// <summary>MichiPey.Worker: listens to webhooks, publishes bill changes.</summary>
    Worker = 2,
}

/// <summary>
/// Wolverine configuration: RabbitMQ transport (D18), durable outbox and inbox stored in PostgreSQL (one
/// schema per service), retries for transient failures. Storage tables are created by
/// <c>MichiPey.Tools migrate</c> with the owner role; at run time the services only read and write rows.
/// </summary>
public static class WolverineSetup
{
    /// <summary>Schema of the message store of each service.</summary>
    /// <param name="role">Service.</param>
    public static string StorageSchema(MessagingRole role) => role == MessagingRole.Api ? "wolverine_api" : "wolverine_worker";

    /// <summary>Applies the MichiPey configuration to Wolverine.</summary>
    /// <param name="opts">Wolverine options.</param>
    /// <param name="role">Service being configured.</param>
    /// <param name="database">Database options.</param>
    /// <param name="rabbit">RabbitMQ options.</param>
    /// <param name="createStorage">True only for the owner role (migrations): creates the storage tables.</param>
    public static void Configure(WolverineOptions opts, MessagingRole role, DatabaseOptions database, RabbitMqOptions rabbit, bool createStorage = false)
    {
        ArgumentNullException.ThrowIfNull(opts);
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(rabbit);

        opts.ServiceName = role == MessagingRole.Api ? "michipey-api" : "michipey-worker";
        opts.PersistMessagesWithPostgresql(database.ToConnectionString(opts.ServiceName + "-wolverine"), StorageSchema(role));
        opts.AutoBuildMessageStorageOnStartup = createStorage ? AutoCreate.CreateOrUpdate : AutoCreate.None;

        var transport = opts.UseRabbitMq(factory =>
        {
            factory.HostName = rabbit.Host;
            factory.Port = rabbit.Port;
            factory.VirtualHost = rabbit.VirtualHost;
            factory.UserName = rabbit.UserName;
            factory.Password = rabbit.Password;
            factory.ClientProvidedName = opts.ServiceName;
        }).AutoProvision();

        transport.DeclareExchange(Topology.BillChangesExchange, exchange =>
        {
            exchange.ExchangeType = Wolverine.RabbitMQ.ExchangeType.Fanout;
            exchange.BindQueue(Topology.ApiBillChangesQueue);
        });

        opts.PublishMessage<BillChanged>().ToRabbitExchange(Topology.BillChangesExchange);
        if (role == MessagingRole.Api)
        {
            opts.PublishMessage<WebhookEventReceived>().ToRabbitQueue(Topology.WebhookQueue);
            opts.ListenToRabbitQueue(Topology.ApiBillChangesQueue);
        }
        else
        {
            opts.ListenToRabbitQueue(Topology.WebhookQueue);
        }

        opts.Policies.UseDurableOutboxOnAllSendingEndpoints();
        opts.Policies.UseDurableInboxOnAllListeners();

        // Pey down or slow: retry with growing pauses, then park the message in the dead-letter storage.
        opts.OnException<PeyException>(ex => ex.IsTransient)
            .RetryWithCooldown(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2))
            .Then.MoveToErrorQueue();
        opts.OnException<NpgsqlException>()
            .RetryWithCooldown(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15));
    }
}

/// <summary>
/// Transactional outbox over Wolverine: the message context joins the Dapper transaction, so messages are
/// stored with the business rows and delivered to RabbitMQ only after commit. Scoped.
/// </summary>
internal sealed class WolverineOutbox(IMessageContext context) : IOutbox, IIntegrationEventPublisher
{
    private MessageContext Context => context as MessageContext
        ?? throw new InvalidOperationException("Wolverine's IMessageContext is not a MessageContext.");

    public Task EnlistAsync(NpgsqlTransaction transaction)
    {
        var database = Context.Storage as IMessageDatabase
            ?? throw new InvalidOperationException("Wolverine message storage is not PostgreSQL.");
        return Context.EnlistInOutboxAsync(new DatabaseEnvelopeTransaction(database, transaction));
    }

    public Task FlushAsync() => Context.FlushOutgoingMessagesAsync();

    public ValueTask PublishAsync<T>(T message)
        where T : class => context.PublishAsync(message);
}
