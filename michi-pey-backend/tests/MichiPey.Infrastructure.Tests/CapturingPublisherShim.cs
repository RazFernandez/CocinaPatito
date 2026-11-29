using System.Collections.Concurrent;
using MichiPey.Application.Abstractions;

namespace MichiPey.Application.Tests;

/// <summary>Captures what the use cases publish through the outbox during integration tests.</summary>
public sealed class CapturingPublisherShim : IIntegrationEventPublisher
{
    private readonly ConcurrentQueue<object> _published = new();

    public IReadOnlyList<object> Published => [.. _published];

    public ValueTask PublishAsync<T>(T message)
        where T : class
    {
        _published.Enqueue(message);
        return ValueTask.CompletedTask;
    }
}
