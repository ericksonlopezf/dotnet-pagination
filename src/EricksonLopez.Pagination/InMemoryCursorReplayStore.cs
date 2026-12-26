// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination;

/// <summary>
/// Provides an in-memory, thread-safe, bounded implementation of <see cref="ICursorReplayStore"/>.
/// </summary>
/// <remarks>
/// Deployment Note: This store operates entirely within the local process memory. It is suitable for
/// single-node deployments, integration tests, and local development. For multi-node or clustered environments,
/// use a distributed implementation of <see cref="ICursorReplayStore"/> so nonces are synchronized across instances.
/// </remarks>
public sealed class InMemoryCursorReplayStore : ICursorReplayStore
{
    /// <summary>
    /// Specifies the default maximum number of nonces retained simultaneously in memory.
    /// </summary>
    public const int DefaultMaxCapacity = 100_000;

    private readonly int _maxCapacity;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _nonces = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _evictionQueue = new();
    private int _count;
    private int _cleanupCounter;
    private int _cleanupInProgress;

    /// <summary>
    /// Initializes a new instance of the <see cref="InMemoryCursorReplayStore"/> class with the default capacity limit.
    /// </summary>
    public InMemoryCursorReplayStore()
        : this(DefaultMaxCapacity)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="InMemoryCursorReplayStore"/> class with the specified maximum capacity.
    /// </summary>
    /// <param name="maxCapacity">The maximum number of nonces retained in memory before oldest entries are evicted.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxCapacity"/> is less than 1.</exception>
    public InMemoryCursorReplayStore(int maxCapacity)
    {
        if (maxCapacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxCapacity), maxCapacity, "maxCapacity must be at least 1.");
        }

        _maxCapacity = maxCapacity;
    }

    /// <summary>
    /// Gets the current approximate number of nonces stored in memory.
    /// </summary>
    public int Count => _nonces.Count;

    /// <inheritdoc/>
    /// <exception cref="ArgumentNullException"><paramref name="nonce"/> is <see langword="null"/>.</exception>
    public bool TryAcquireNonce(string nonce, TimeSpan timeToLive)
    {
        ArgumentNullException.ThrowIfNull(nonce);

        // Opportunistic cleanup every 256 acquisitions
        if ((Interlocked.Increment(ref _cleanupCounter) & 0xFF) == 0)
        {
            CleanupExpired();
        }

        var now = DateTimeOffset.UtcNow;
        var expiresAt = now.Add(timeToLive);

        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (_nonces.TryGetValue(nonce, out var existingExpiry))
            {
                if (existingExpiry > now)
                {
                    return false;
                }

                if (_nonces.TryUpdate(nonce, expiresAt, existingExpiry))
                {
                    return true;
                }

                // If another thread updated the nonce concurrently, fail closed;
                // only retry if CleanupExpired concurrently removed the expired key.
                if (_nonces.ContainsKey(nonce))
                {
                    return false;
                }
            }

            if (_nonces.TryAdd(nonce, expiresAt))
            {
                _evictionQueue.Enqueue(nonce);
                int newCount = Interlocked.Increment(ref _count);
                if (newCount > _maxCapacity)
                {
                    EvictIfOverCapacity();
                }

                return true;
            }
        }

        return false;
    }

    /// <inheritdoc/>
    public Task<bool> TryAcquireNonceAsync(string nonce, TimeSpan timeToLive, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<bool>(cancellationToken);
        }

        return Task.FromResult(TryAcquireNonce(nonce, timeToLive));
    }

    private void CleanupExpired()
    {
        if (Interlocked.Exchange(ref _cleanupInProgress, 1) != 0)
        {
            return;
        }

        try
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var pair in _nonces)
            {
                if (pair.Value <= now && _nonces.TryRemove(pair.Key, out _))
                {
                    Interlocked.Decrement(ref _count);
                }
            }

            // Prune stale/removed entries from _evictionQueue so steady churn below _maxCapacity
            // cannot retain unbounded string references forever.
            int toScan = _evictionQueue.Count;
            for (int i = 0; i < toScan && _evictionQueue.TryDequeue(out var queuedKey); i++)
            {
                if (_nonces.ContainsKey(queuedKey))
                {
                    _evictionQueue.Enqueue(queuedKey);
                }
            }
        }
        finally
        {
            Volatile.Write(ref _cleanupInProgress, 0);
        }
    }

    private void EvictIfOverCapacity()
    {
        CleanupExpired();

        while (Volatile.Read(ref _count) > _maxCapacity && _evictionQueue.TryDequeue(out var oldestKey))
        {
            if (_nonces.TryRemove(oldestKey, out _))
            {
                Interlocked.Decrement(ref _count);
            }
        }
    }
}
