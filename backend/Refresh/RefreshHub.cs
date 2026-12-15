using System.Collections.Concurrent;
using System.Threading.Channels;

namespace TradingPets.Api.Refresh;

internal sealed class RefreshHub : IRefreshPublisher
{
    private readonly ConcurrentDictionary<Subscription, byte> subscriptions = new();

    public Subscription Subscribe(string traderId)
    {
        var subscription = new Subscription(this, traderId);
        subscriptions.TryAdd(subscription, 0);
        return subscription;
    }

    public void PublishCommitted(params RefreshSignal[] signals)
    {
        foreach (var subscription in subscriptions.Keys)
        {
            var resources = signals
                .Where(signal => signal.IsVisibleTo(subscription.TraderId))
                .Select(signal => signal.Resource)
                .Distinct()
                .ToArray();

            if (resources.Length > 0 && !subscription.TryWrite(resources))
            {
                // A slow reader must reconnect and refetch after a missed signal.
                subscription.Dispose();
            }
        }
    }

    internal sealed class Subscription(RefreshHub hub, string traderId) : IDisposable
    {
        private readonly Channel<RefreshResource[]> channel = Channel.CreateBounded<RefreshResource[]>(
            new BoundedChannelOptions(32) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });

        public string TraderId { get; } = traderId;
        public ChannelReader<RefreshResource[]> Reader => channel.Reader;

        public bool TryWrite(RefreshResource[] resources) => channel.Writer.TryWrite(resources);

        public void Dispose()
        {
            hub.subscriptions.TryRemove(this, out _);
            channel.Writer.TryComplete();
        }
    }
}
