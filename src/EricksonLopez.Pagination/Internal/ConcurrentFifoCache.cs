// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace EricksonLopez.Pagination.Internal;

/// <summary>
/// Provides a thread-safe, bounded cache used internally.
/// Evicts the oldest entry when maximum capacity is reached (FIFO).
/// </summary>
internal sealed class ConcurrentFifoCache<TKey, TValue> where TKey : notnull
{
    private sealed class CacheEntry
    {
        private readonly TKey _key;
        private readonly Func<TKey, TValue?> _factory;
        private readonly Lock _syncLock = new();
        private TValue? _value;
        private bool _initialized;

        public CacheEntry(TKey key, Func<TKey, TValue?> factory)
        {
            _key = key;
            _factory = factory;
        }

        public TValue? Value
        {
            get
            {
                if (Volatile.Read(ref _initialized))
                {
                    return _value;
                }

                lock (_syncLock)
                {
                    if (!_initialized)
                    {
                        _value = _factory(_key);
                        Volatile.Write(ref _initialized, true);
                    }

                    return _value;
                }
            }
        }
    }

    private readonly int _maxCapacity;
    private readonly ConcurrentDictionary<TKey, CacheEntry> _cache;
    private readonly ConcurrentQueue<TKey> _queue = new();
    private int _count;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConcurrentFifoCache{TKey, TValue}"/> class.
    /// </summary>
    public ConcurrentFifoCache(int maxCapacity = 512, IEqualityComparer<TKey>? comparer = null)
    {
        _maxCapacity = maxCapacity > 0 ? maxCapacity : throw new ArgumentOutOfRangeException(nameof(maxCapacity));
        _cache = new ConcurrentDictionary<TKey, CacheEntry>(comparer ?? EqualityComparer<TKey>.Default);
    }

    /// <summary>
    /// Clears the cache.
    /// </summary>
    public void Clear()
    {
        _cache.Clear();
        _queue.Clear();
        Interlocked.Exchange(ref _count, 0);
    }

    /// <summary>
    /// Adds a key/value pair to the cache if the key does not already exist, or returns the existing value.
    /// </summary>
    public TValue? GetOrAdd(TKey key, Func<TKey, TValue?> valueFactory)
    {
        if (_cache.TryGetValue(key, out var entry))
        {
            return entry.Value;
        }

        entry = new CacheEntry(key, valueFactory);

        if (_cache.TryAdd(key, entry))
        {
            _queue.Enqueue(key);
            Interlocked.Increment(ref _count);

            while (Volatile.Read(ref _count) > _maxCapacity && _queue.TryDequeue(out var evictKey))
            {
                _cache.TryRemove(evictKey, out _);
                Interlocked.Decrement(ref _count);
            }

            return entry.Value;
        }

        return HandleRaceCondition(key, valueFactory);
    }

    private TValue? HandleRaceCondition(TKey key, Func<TKey, TValue?> valueFactory)
    {
        if (_cache.TryGetValue(key, out var entry))
        {
            return entry.Value;
        }

        for (int retry = 0; retry < 3; retry++)
        {
            entry = new CacheEntry(key, valueFactory);
            if (_cache.TryAdd(key, entry))
            {
                _queue.Enqueue(key);
                Interlocked.Increment(ref _count);

                while (Volatile.Read(ref _count) > _maxCapacity && _queue.TryDequeue(out var evictKey2))
                {
                    _cache.TryRemove(evictKey2, out _);
                    Interlocked.Decrement(ref _count);
                }

                return entry.Value;
            }

            if (_cache.TryGetValue(key, out entry))
                return entry.Value;
        }

        return valueFactory(key);
    }
}
