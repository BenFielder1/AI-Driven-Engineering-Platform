namespace Tevrin.Engine.Runtime.Packs;

/// <summary>
/// A thread-safe least-recently-used cache with a size budget: each entry has a size (for user pack versions, their
/// snapshot's length), and adding past the budget evicts the least recently used entries first. An entry larger than the
/// whole budget isn't kept. Used for user pack versions and their built schemas (FR-464), whose number grows with every
/// distinct draft, so they can't be cached forever.
/// </summary>
public sealed class SizedLruCache<TKey, TValue>
    where TKey : notnull
{
    private readonly long _budget;
    private readonly Dictionary<TKey, LinkedListNode<Entry>> _entries;
    private readonly LinkedList<Entry> _order = new();
    private readonly Lock _gate = new();
    private long _size;

    public SizedLruCache(long budget, IEqualityComparer<TKey>? comparer = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(budget);
        _budget = budget;
        _entries = new Dictionary<TKey, LinkedListNode<Entry>>(comparer);
    }

    /// <summary>The total size of the entries held.</summary>
    public long Size
    {
        get
        {
            lock (_gate)
            {
                return _size;
            }
        }
    }

    /// <summary>How many entries are held.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>The entry for <paramref name="key"/>, marked as most recently used.</summary>
    public bool TryGet(TKey key, out TValue value)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var node))
            {
                _order.Remove(node);
                _order.AddFirst(node);
                value = node.Value.Value;
                return true;
            }
        }

        value = default!;
        return false;
    }

    /// <summary>
    /// The entry already held for <paramref name="key"/> (most recently used), else <paramref name="value"/> added with
    /// <paramref name="size"/>, evicting the least recently used entries past the budget. Returns the entry held.
    /// </summary>
    public TValue GetOrAdd(TKey key, TValue value, long size)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var existing))
            {
                _order.Remove(existing);
                _order.AddFirst(existing);
                return existing.Value.Value;
            }

            var entrySize = Math.Max(1, size);
            if (entrySize > _budget)
            {
                return value;
            }

            while (_size + entrySize > _budget && _order.Last is { } last)
            {
                _order.RemoveLast();
                _entries.Remove(last.Value.Key);
                _size -= last.Value.Size;
            }

            _entries[key] = _order.AddFirst(new Entry(key, value, entrySize));
            _size += entrySize;
            return value;
        }
    }

    private sealed record Entry(TKey Key, TValue Value, long Size);
}
