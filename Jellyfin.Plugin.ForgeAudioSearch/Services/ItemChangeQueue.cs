namespace Jellyfin.Plugin.ForgeAudioSearch.Services;

/// <summary>
/// Thread-safe, order-preserving, de-duplicating queue of item ids awaiting
/// incremental reindexing. Pure logic, unit-testable; timing/debounce lives
/// in <see cref="ItemChangeService"/>.
/// </summary>
public sealed class ItemChangeQueue
{
    private readonly object _lock = new();
    private readonly Queue<Guid> _order = new();
    private readonly HashSet<Guid> _pending = new();

    /// <summary>Gets the number of queued item ids.</summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _order.Count;
            }
        }
    }

    /// <summary>
    /// Enqueues an item id. Duplicate pending ids are ignored (dedupe).
    /// </summary>
    /// <param name="itemId">The item id.</param>
    /// <returns><c>true</c> if the id was newly queued.</returns>
    public bool Enqueue(Guid itemId)
    {
        lock (_lock)
        {
            if (_pending.Add(itemId))
            {
                _order.Enqueue(itemId);
                return true;
            }

            return false;
        }
    }

    /// <summary>
    /// Removes up to <paramref name="max"/> item ids from the queue.
    /// </summary>
    /// <param name="max">Maximum ids to drain.</param>
    /// <returns>The drained ids.</returns>
    public IReadOnlyList<Guid> Drain(int max)
    {
        lock (_lock)
        {
            var result = new List<Guid>(Math.Min(max, _order.Count));
            while (result.Count < max && _order.Count > 0)
            {
                var id = _order.Dequeue();
                _pending.Remove(id);
                result.Add(id);
            }

            return result;
        }
    }
}
