using System.Collections.Concurrent;
using System.Threading.Channels;
using MichiPey.Application.Messages;

namespace MichiPey.Api.Realtime;

/// <summary>
/// In-memory fan-out of <see cref="BillChanged"/> to the SSE connections of this API instance. Singleton
/// because it only routes notifications in memory: it saves nothing and is not part of login/logout.
/// Every API instance receives every change through its RabbitMQ queue.
/// </summary>
public sealed class BillEventHub
{
    private const int BufferPerSubscriber = 16;
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, Channel<BillChanged>>> _subscribers = new();

    /// <summary>Starts listening to one bill. Dispose the subscription when the connection ends.</summary>
    /// <param name="billId">Bill identifier.</param>
    public Subscription Subscribe(Guid billId)
    {
        var channel = Channel.CreateBounded<BillChanged>(new BoundedChannelOptions(BufferPerSubscriber)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });
        var id = Guid.NewGuid();
        _subscribers.GetOrAdd(billId, _ => new ConcurrentDictionary<Guid, Channel<BillChanged>>())[id] = channel;
        return new Subscription(this, billId, id, channel.Reader);
    }

    /// <summary>Delivers a change to every subscriber of its bill.</summary>
    /// <param name="change">Change.</param>
    public void Publish(BillChanged change)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (_subscribers.TryGetValue(change.BillId, out var channels))
        {
            foreach (var channel in channels.Values)
            {
                channel.Writer.TryWrite(change);
            }
        }
    }

    /// <summary>Number of open connections for a bill (diagnostics and tests).</summary>
    /// <param name="billId">Bill identifier.</param>
    public int CountSubscribers(Guid billId) => _subscribers.TryGetValue(billId, out var channels) ? channels.Count : 0;

    private void Remove(Guid billId, Guid id)
    {
        if (_subscribers.TryGetValue(billId, out var channels) && channels.TryRemove(id, out var channel))
        {
            channel.Writer.TryComplete();
            if (channels.IsEmpty)
            {
                _subscribers.TryRemove(new KeyValuePair<Guid, ConcurrentDictionary<Guid, Channel<BillChanged>>>(billId, channels));
            }
        }
    }

    /// <summary>A connection listening to one bill.</summary>
    public sealed class Subscription : IDisposable
    {
        private readonly BillEventHub _hub;
        private readonly Guid _billId;
        private readonly Guid _id;

        internal Subscription(BillEventHub hub, Guid billId, Guid id, ChannelReader<BillChanged> reader)
        {
            _hub = hub;
            _billId = billId;
            _id = id;
            Reader = reader;
        }

        /// <summary>Changes of the bill, in order.</summary>
        public ChannelReader<BillChanged> Reader { get; }

        /// <inheritdoc/>
        public void Dispose() => _hub.Remove(_billId, _id);
    }
}

/// <summary>Wolverine handler (API): a change arrived from RabbitMQ, push it to the SSE connections.</summary>
public static class BillChangedHandler
{
    /// <summary>Handles the message.</summary>
    /// <param name="message">Change.</param>
    /// <param name="hub">SSE hub.</param>
    public static void Handle(BillChanged message, BillEventHub hub)
    {
        ArgumentNullException.ThrowIfNull(hub);
        hub.Publish(message);
    }
}
