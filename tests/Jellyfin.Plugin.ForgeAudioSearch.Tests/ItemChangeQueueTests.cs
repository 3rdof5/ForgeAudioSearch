using Jellyfin.Plugin.ForgeAudioSearch.Services;
using Xunit;

namespace Jellyfin.Plugin.ForgeAudioSearch.Tests;

/// <summary>
/// Tests for the incremental reindexing queue: de-duplication, FIFO order,
/// draining.
/// </summary>
public class ItemChangeQueueTests
{
    [Fact]
    public void Enqueue_DeduplicatesPendingIds()
    {
        var queue = new ItemChangeQueue();
        var id = Guid.NewGuid();

        Assert.True(queue.Enqueue(id));
        Assert.False(queue.Enqueue(id));
        Assert.Equal(1, queue.Count);
    }

    [Fact]
    public void Enqueue_AfterDrain_AllowsRequeue()
    {
        var queue = new ItemChangeQueue();
        var id = Guid.NewGuid();

        queue.Enqueue(id);
        queue.Drain(10);

        Assert.True(queue.Enqueue(id));
        Assert.Equal(1, queue.Count);
    }

    [Fact]
    public void Drain_RespectsLimitAndOrder()
    {
        var queue = new ItemChangeQueue();
        var ids = Enumerable.Range(0, 10).Select(_ => Guid.NewGuid()).ToList();
        foreach (var id in ids)
        {
            queue.Enqueue(id);
        }

        var first = queue.Drain(4);
        Assert.Equal(4, first.Count);
        Assert.Equal(ids.Take(4), first);

        var rest = queue.Drain(100);
        Assert.Equal(6, rest.Count);
        Assert.Equal(ids.Skip(4), rest);
    }

    [Fact]
    public void Drain_EmptyQueue_ReturnsEmpty()
    {
        var queue = new ItemChangeQueue();
        Assert.Empty(queue.Drain(10));
    }
}
