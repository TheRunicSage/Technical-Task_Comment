using System.Collections.Concurrent;
using System.Threading.Channels;

namespace CommentsApi;

// One channel per connected stream. Capacity 1 with DropOldest means a burst of
// mutations collapses into a single "go refetch" tick per subscriber.
public class CommentsChanged
{
    private static readonly BoundedChannelOptions ChannelOptions = new(1)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true,
    };

    private readonly ConcurrentDictionary<Guid, Channel<long>> _subscribers = new();

    public (ChannelReader<long> Reader, IDisposable Subscription) Subscribe()
    {
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<long>(ChannelOptions);
        _subscribers[id] = channel;
        return (channel.Reader, new Subscription(this, id));
    }

    public void Publish()
    {
        foreach (var channel in _subscribers.Values)
            channel.Writer.TryWrite(1);
    }

    private sealed class Subscription(CommentsChanged owner, Guid id) : IDisposable
    {
        public void Dispose() => owner._subscribers.TryRemove(id, out _);
    }
}
