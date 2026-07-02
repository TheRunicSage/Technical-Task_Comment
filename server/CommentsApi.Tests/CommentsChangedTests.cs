namespace CommentsApi.Tests;

public class CommentsChangedTests
{
    [Fact]
    public void Subscriber_ReceivesPublish()
    {
        var bus = new CommentsChanged();
        var (reader, _) = bus.Subscribe();
        bus.Publish();
        Assert.True(reader.TryRead(out _));
    }

    [Fact]
    public void DisposedSubscriber_DoesNotReceive()
    {
        var bus = new CommentsChanged();
        var (reader, subscription) = bus.Subscribe();
        subscription.Dispose();
        bus.Publish();
        Assert.False(reader.TryRead(out _));
    }

    [Fact]
    public void MultipleSubscribers_AllReceive()
    {
        var bus = new CommentsChanged();
        var (readerA, _) = bus.Subscribe();
        var (readerB, _) = bus.Subscribe();
        bus.Publish();
        Assert.True(readerA.TryRead(out _));
        Assert.True(readerB.TryRead(out _));
    }

    [Fact]
    public void BurstOfPublishes_CoalescesToOneTick()
    {
        var bus = new CommentsChanged();
        var (reader, _) = bus.Subscribe();
        bus.Publish();
        bus.Publish();
        bus.Publish();
        Assert.True(reader.TryRead(out _));
        Assert.False(reader.TryRead(out _));
    }
}
