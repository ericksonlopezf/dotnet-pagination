// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace EricksonLopez.Pagination.Redis;

/// <summary>
/// Provides a distributed implementation of <see cref="ICursorReplayStore"/> backed by Redis using atomic SETNX operations.
/// </summary>
public sealed partial class RedisCursorReplayStore : ICursorReplayStore
{
    private static readonly Meter ReplayMeter = new("EricksonLopez.Pagination.Redis", "1.0.0");
    private static readonly Counter<long> AcquisitionsCounter = ReplayMeter.CreateCounter<long>(
        "pagination.redis.replay.acquisitions",
        unit: "{acquisitions}",
        description: "Total number of Redis cursor nonce acquisition attempts.");
    private static readonly Counter<long> ErrorsCounter = ReplayMeter.CreateCounter<long>(
        "pagination.redis.replay.errors",
        unit: "{errors}",
        description: "Total number of Redis cursor replay store connection or timeout failures.");

    private readonly IConnectionMultiplexer _connection;
    private readonly RedisCursorReplayStoreOptions _options;
    private readonly ILogger<RedisCursorReplayStore>? _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="RedisCursorReplayStore"/> class.
    /// </summary>
    /// <param name="connection">The Redis connection multiplexer.</param>
    /// <param name="options">Optional configuration options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Configured <see cref="RedisCursorReplayStoreOptions.KeyPrefix"/> is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Configured <see cref="RedisCursorReplayStoreOptions.DatabaseIndex"/> is negative.</exception>
    public RedisCursorReplayStore(
        IConnectionMultiplexer connection,
        IOptions<RedisCursorReplayStoreOptions>? options = null)
        : this(connection, options, logger: null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="RedisCursorReplayStore"/> class with structured logging support.
    /// </summary>
    /// <param name="connection">The Redis connection multiplexer.</param>
    /// <param name="options">Optional configuration options.</param>
    /// <param name="logger">Optional logger for Redis replay store errors.</param>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Configured <see cref="RedisCursorReplayStoreOptions.KeyPrefix"/> is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Configured <see cref="RedisCursorReplayStoreOptions.DatabaseIndex"/> is negative.</exception>
    public RedisCursorReplayStore(
        IConnectionMultiplexer connection,
        IOptions<RedisCursorReplayStoreOptions>? options,
        ILogger<RedisCursorReplayStore>? logger)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _options = options?.Value ?? new RedisCursorReplayStoreOptions();
        _options.Validate();
        _logger = logger;
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeToLive"/> is less than or equal to <see cref="TimeSpan.Zero"/>.</exception>
    public bool TryAcquireNonce(string nonce, TimeSpan timeToLive)
    {
        if (string.IsNullOrWhiteSpace(nonce))
        {
            return false;
        }

        if (timeToLive <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeToLive), timeToLive, "Time-to-live must be greater than TimeSpan.Zero.");
        }

        try
        {
            var db = GetDatabase();
            string key = _options.KeyPrefix + nonce;

            // Redis StringSet with When.NotExists and expiry emits atomic SET key value PX ms NX
            bool acquired = db.StringSet(key, "1", expiry: timeToLive, keepTtl: false, when: When.NotExists, flags: CommandFlags.None);
            RecordOutcome(acquired);
            return acquired;
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            HandleStoreFailure(nameof(TryAcquireNonce), ex);
            if (_options.AllowFailOpenOnConnectionError)
            {
                return true;
            }

            throw;
        }
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeToLive"/> is less than or equal to <see cref="TimeSpan.Zero"/>.</exception>
    public async Task<bool> TryAcquireNonceAsync(string nonce, TimeSpan timeToLive, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(nonce))
        {
            return false;
        }

        if (timeToLive <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeToLive), timeToLive, "Time-to-live must be greater than TimeSpan.Zero.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var db = GetDatabase();
            string key = _options.KeyPrefix + nonce;

            // Redis StringSetAsync with When.NotExists and expiry emits atomic SET key value PX ms NX
            bool acquired = await db.StringSetAsync(key, "1", expiry: timeToLive, keepTtl: false, when: When.NotExists, flags: CommandFlags.None).ConfigureAwait(false);
            RecordOutcome(acquired);
            return acquired;
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            HandleStoreFailure(nameof(TryAcquireNonceAsync), ex);
            if (_options.AllowFailOpenOnConnectionError)
            {
                return true;
            }

            throw;
        }
    }

    private IDatabase GetDatabase()
    {
        return _options.DatabaseIndex.HasValue
            ? _connection.GetDatabase(_options.DatabaseIndex.Value)
            : _connection.GetDatabase();
    }

    private static void RecordOutcome(bool acquired)
    {
        if (!AcquisitionsCounter.Enabled)
        {
            return;
        }

        AcquisitionsCounter.Add(1, new KeyValuePair<string, object?>("outcome", acquired ? "acquired" : "replayed"));
    }

    private void HandleStoreFailure(string operation, Exception exception)
    {
        if (ErrorsCounter.Enabled)
        {
            string errorType = exception switch
            {
                RedisConnectionException => "connection",
                RedisTimeoutException or TimeoutException => "timeout",
                _ => "redis"
            };
            ErrorsCounter.Add(1, new KeyValuePair<string, object?>("error.type", errorType));
        }

        if (AcquisitionsCounter.Enabled)
        {
            AcquisitionsCounter.Add(1, new KeyValuePair<string, object?>("outcome", "error"));
        }

        if (_logger is not null)
        {
            if (_options.AllowFailOpenOnConnectionError)
            {
                if (_logger.IsEnabled(LogLevel.Warning))
                {
                    LogStoreFailOpen(_logger, operation, exception);
                }
            }
            else if (_logger.IsEnabled(LogLevel.Error))
            {
                LogStoreFailure(_logger, operation, exception);
            }
        }
    }

    [LoggerMessage(
        EventId = 2001,
        EventName = "RedisReplayStoreError",
        Level = LogLevel.Error,
        Message = "Redis cursor replay store failed during {Operation}; failing closed.")]
    private static partial void LogStoreFailure(ILogger logger, string operation, Exception exception);

    [LoggerMessage(
        EventId = 2002,
        EventName = "RedisReplayStoreFailOpen",
        Level = LogLevel.Warning,
        Message = "Redis cursor replay store failed during {Operation}; failing open due to AllowFailOpenOnConnectionError=true.")]
    private static partial void LogStoreFailOpen(ILogger logger, string operation, Exception exception);
}
