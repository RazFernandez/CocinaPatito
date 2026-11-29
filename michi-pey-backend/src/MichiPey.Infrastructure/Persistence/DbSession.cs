using System.Data;
using MichiPey.Application.Abstractions;
using Npgsql;

namespace MichiPey.Infrastructure.Persistence;

/// <summary>
/// Outbox participating in the database transaction: messages are written in the same transaction as
/// the business rows and sent to RabbitMQ only after commit.
/// </summary>
internal interface IOutbox
{
    Task EnlistAsync(NpgsqlTransaction transaction);

    Task FlushAsync();
}

/// <summary>
/// Scoped unit of work: one connection and one transaction per request or message. Repositories run
/// their static, parameterised SQL (Dapper) on <see cref="Connection"/> inside <see cref="Transaction"/>.
/// </summary>
internal sealed class DbSession(NpgsqlDataSource dataSource, IOutbox outbox) : IUnitOfWork
{
    private NpgsqlConnection? _connection;
    private NpgsqlTransaction? _transaction;

    public NpgsqlConnection Connection => _connection ?? throw NotStarted();

    public NpgsqlTransaction Transaction => _transaction ?? throw NotStarted();

    public async Task BeginAsync(CancellationToken cancellationToken)
    {
        if (_transaction is not null)
        {
            throw new InvalidOperationException("A transaction is already open in this scope.");
        }

        _connection = await dataSource.OpenConnectionAsync(cancellationToken);
        _transaction = await _connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await outbox.EnlistAsync(_transaction);
    }

    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        await Transaction.CommitAsync(cancellationToken);
        await CloseAsync();
        await outbox.FlushAsync();
    }

    public async Task RollbackAsync(CancellationToken cancellationToken)
    {
        if (_transaction is not null)
        {
            await _transaction.RollbackAsync(cancellationToken);
        }

        await CloseAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_transaction is not null)
        {
            try
            {
                await _transaction.RollbackAsync();
            }
            catch (InvalidOperationException)
            {
                // Already completed.
            }
        }

        await CloseAsync();
    }

    private async Task CloseAsync()
    {
        if (_transaction is not null)
        {
            await _transaction.DisposeAsync();
            _transaction = null;
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync();
            _connection = null;
        }
    }

    private static InvalidOperationException NotStarted() => new("Call IUnitOfWork.BeginAsync before using a repository.");
}

/// <summary>Outbox for processes without messaging (MichiPey.Tools): publishing is not allowed.</summary>
internal sealed class NoOutbox : IOutbox, IIntegrationEventPublisher
{
    public Task EnlistAsync(NpgsqlTransaction transaction) => Task.CompletedTask;

    public Task FlushAsync() => Task.CompletedTask;

    public ValueTask PublishAsync<T>(T message)
        where T : class => throw new InvalidOperationException("This process has no message broker configured.");
}
