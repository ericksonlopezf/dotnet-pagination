// Copyright © Erickson Lopez. MIT License.
using System;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Redis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using StackExchange.Redis;
using Xunit;

namespace EricksonLopez.Pagination.Redis.Tests;

public class RedisCursorReplayStoreTests
{
    private static (IConnectionMultiplexer Connection, IDatabase Database) CreateMocks()
    {
        var connection = Substitute.For<IConnectionMultiplexer>();
        var database = Substitute.For<IDatabase>();

        connection.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(database);
        connection.GetDatabase(Arg.Any<int>()).Returns(database);
        connection.GetDatabase().Returns(database);

        return (connection, database);
    }

    [Fact]
    public void Constructor_WithNullConnection_ThrowsArgumentNullException()
    {
        var act = () => new RedisCursorReplayStore(null!);
        act.Should().Throw<ArgumentNullException>().WithParameterName("connection");
    }

    [Fact]
    public void Options_DefaultsAndProperties_WorkAsExpected()
    {
        var options = new RedisCursorReplayStoreOptions();
        options.KeyPrefix.Should().Be("pagination:replay:");
        options.DatabaseIndex.Should().BeNull();

        options.KeyPrefix = "custom:";
        options.DatabaseIndex = 3;

        options.KeyPrefix.Should().Be("custom:");
        options.DatabaseIndex.Should().Be(3);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void TryAcquireNonce_WithNullOrEmptyNonce_ReturnsFalse(string? nonce)
    {
        var (connection, _) = CreateMocks();
        var store = new RedisCursorReplayStore(connection);

        bool result = store.TryAcquireNonce(nonce!, TimeSpan.FromMinutes(5));
        result.Should().BeFalse();
    }

    [Fact]
    public void TryAcquireNonce_WhenUnacquired_ReturnsTrue()
    {
        var (connection, database) = CreateMocks();

        database.StringSet(
            "pagination:replay:nonce123",
            "1",
            TimeSpan.FromMinutes(5),
            false,
            When.NotExists,
            CommandFlags.None
        ).Returns(true);

        var store = new RedisCursorReplayStore(connection);
        bool result = store.TryAcquireNonce("nonce123", TimeSpan.FromMinutes(5));

        result.Should().BeTrue();
    }

    [Fact]
    public void TryAcquireNonce_WhenAlreadyAcquired_ReturnsFalse()
    {
        var (connection, database) = CreateMocks();

        database.StringSet(
            "pagination:replay:nonce123",
            "1",
            TimeSpan.FromMinutes(5),
            false,
            When.NotExists,
            CommandFlags.None
        ).Returns(false);

        var store = new RedisCursorReplayStore(connection);
        bool result = store.TryAcquireNonce("nonce123", TimeSpan.FromMinutes(5));

        result.Should().BeFalse();
    }

    [Fact]
    public void TryAcquireNonce_WithCustomDatabaseIndexAndPrefix_UsesConfiguredSettings()
    {
        var (connection, database) = CreateMocks();

        database.StringSet(
            "custom:prefix:nonce999",
            "1",
            TimeSpan.FromSeconds(45),
            false,
            When.NotExists,
            CommandFlags.None
        ).Returns(true);

        var options = Options.Create(new RedisCursorReplayStoreOptions
        {
            KeyPrefix = "custom:prefix:",
            DatabaseIndex = 4
        });

        var store = new RedisCursorReplayStore(connection, options);
        bool result = store.TryAcquireNonce("nonce999", TimeSpan.FromSeconds(45));

        result.Should().BeTrue();
        connection.Received(1).GetDatabase(4);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task TryAcquireNonceAsync_WithNullOrEmptyNonce_ReturnsFalse(string? nonce)
    {
        var (connection, _) = CreateMocks();
        var store = new RedisCursorReplayStore(connection);

        bool result = await store.TryAcquireNonceAsync(nonce!, TimeSpan.FromMinutes(5));
        result.Should().BeFalse();
    }

    [Fact]
    public async Task TryAcquireNonceAsync_WhenUnacquired_ReturnsTrue()
    {
        var (connection, database) = CreateMocks();

        database.StringSetAsync(
            "pagination:replay:nonce123",
            "1",
            TimeSpan.FromMinutes(5),
            false,
            When.NotExists,
            CommandFlags.None
        ).Returns(Task.FromResult(true));

        var store = new RedisCursorReplayStore(connection);
        bool result = await store.TryAcquireNonceAsync("nonce123", TimeSpan.FromMinutes(5));

        result.Should().BeTrue();
    }

    [Fact]
    public async Task TryAcquireNonceAsync_WhenAlreadyAcquired_ReturnsFalse()
    {
        var (connection, database) = CreateMocks();

        database.StringSetAsync(
            "pagination:replay:nonce123",
            "1",
            TimeSpan.FromMinutes(5),
            false,
            When.NotExists,
            CommandFlags.None
        ).Returns(Task.FromResult(false));

        var store = new RedisCursorReplayStore(connection);
        bool result = await store.TryAcquireNonceAsync("nonce123", TimeSpan.FromMinutes(5));

        result.Should().BeFalse();
    }

    [Fact]
    public async Task TryAcquireNonceAsync_WithCanceledToken_ThrowsOperationCanceledException()
    {
        var (connection, _) = CreateMocks();
        var store = new RedisCursorReplayStore(connection);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => store.TryAcquireNonceAsync("nonce123", TimeSpan.FromMinutes(5), cts.Token);
        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task TryAcquireNonceAsync_WithCustomPrefixAndDatabaseIndex_UsesSpecifiedSettings()
    {
        var (connection, database) = CreateMocks();

        database.StringSetAsync(
            "custom:prefix:nonce999",
            "1",
            TimeSpan.FromSeconds(30),
            false,
            When.NotExists,
            CommandFlags.None
        ).Returns(Task.FromResult(true));

        var options = Options.Create(new RedisCursorReplayStoreOptions
        {
            KeyPrefix = "custom:prefix:",
            DatabaseIndex = 2
        });

        var store = new RedisCursorReplayStore(connection, options);
        bool result = await store.TryAcquireNonceAsync("nonce999", TimeSpan.FromSeconds(30));

        result.Should().BeTrue();
        connection.Received(1).GetDatabase(2);
    }

    [Fact]
    public void AddPaginationRedisReplayStore_NullServices_ThrowsArgumentNullException()
    {
        IServiceCollection? nullServices = null;
        var (connection, _) = CreateMocks();

        var act1 = () => nullServices!.AddPaginationRedisReplayStore(connection);
        act1.Should().Throw<ArgumentNullException>().WithParameterName("services");

        var act2 = () => nullServices!.AddPaginationRedisReplayStore();
        act2.Should().Throw<ArgumentNullException>().WithParameterName("services");
    }

    [Fact]
    public void AddPaginationRedisReplayStore_NullConnection_ThrowsArgumentNullException()
    {
        var services = new ServiceCollection();
        IConnectionMultiplexer? nullConnection = null;

        var act = () => services.AddPaginationRedisReplayStore(nullConnection!);
        act.Should().Throw<ArgumentNullException>().WithParameterName("connection");
    }

    [Fact]
    public void AddPaginationRedisReplayStore_WithConnectionInstance_RegistersStoreInDI()
    {
        var services = new ServiceCollection();
        var (connection, database) = CreateMocks();

        database.StringSet(
            "test:nonce_di",
            "1",
            TimeSpan.FromMinutes(1),
            false,
            When.NotExists,
            CommandFlags.None
        ).Returns(true);

        var returned = services.AddPaginationRedisReplayStore(connection, opt => opt.KeyPrefix = "test:");
        returned.Should().BeSameAs(services);

        using var provider = services.BuildServiceProvider();
        var store = provider.GetService<ICursorReplayStore>();

        store.Should().NotBeNull();
        store.Should().BeOfType<RedisCursorReplayStore>();

        var options = provider.GetRequiredService<IOptions<RedisCursorReplayStoreOptions>>();
        options.Value.KeyPrefix.Should().Be("test:");

        store!.TryAcquireNonce("nonce_di", TimeSpan.FromMinutes(1)).Should().BeTrue();
    }

    [Fact]
    public void AddPaginationRedisReplayStore_WithConnectionInstanceWithoutOptions_RegistersStoreInDI()
    {
        var services = new ServiceCollection();
        var (connection, _) = CreateMocks();

        services.AddPaginationRedisReplayStore(connection);

        using var provider = services.BuildServiceProvider();
        var store = provider.GetService<ICursorReplayStore>();

        store.Should().NotBeNull();
        store.Should().BeOfType<RedisCursorReplayStore>();
    }

    [Fact]
    public void AddPaginationRedisReplayStore_FromDIConnection_ResolvesCorrectly()
    {
        var services = new ServiceCollection();
        var (connection, database) = CreateMocks();
        services.AddSingleton(connection);

        database.StringSet(
            "test:nonce_di2",
            "1",
            TimeSpan.FromMinutes(1),
            false,
            When.NotExists,
            CommandFlags.None
        ).Returns(true);

        var returned = services.AddPaginationRedisReplayStore(opt => opt.KeyPrefix = "test:");
        returned.Should().BeSameAs(services);

        using var provider = services.BuildServiceProvider();
        var store = provider.GetService<ICursorReplayStore>();

        store.Should().NotBeNull();
        store.Should().BeOfType<RedisCursorReplayStore>();

        var options = provider.GetRequiredService<IOptions<RedisCursorReplayStoreOptions>>();
        options.Value.KeyPrefix.Should().Be("test:");

        store!.TryAcquireNonce("nonce_di2", TimeSpan.FromMinutes(1)).Should().BeTrue();
    }

    [Fact]
    public void AddPaginationRedisReplayStore_FromDIConnectionWithoutOptions_ResolvesCorrectly()
    {
        var services = new ServiceCollection();
        var (connection, _) = CreateMocks();
        services.AddSingleton(connection);

        services.AddPaginationRedisReplayStore();

        using var provider = services.BuildServiceProvider();
        var store = provider.GetService<ICursorReplayStore>();

        store.Should().NotBeNull();
        store.Should().BeOfType<RedisCursorReplayStore>();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("bad\nprefix:")]
    [InlineData("bad\rprefix:")]
    [InlineData("bad\0prefix:")]
    public void Constructor_WithInvalidKeyPrefix_ThrowsArgumentException(string? invalidPrefix)
    {
        var (connection, _) = CreateMocks();
        var options = Options.Create(new RedisCursorReplayStoreOptions { KeyPrefix = invalidPrefix! });

        var act = () => new RedisCursorReplayStore(connection, options);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Constructor_WithExcessivelyLongKeyPrefix_ThrowsArgumentException()
    {
        var (connection, _) = CreateMocks();
        var options = Options.Create(new RedisCursorReplayStoreOptions
        {
            KeyPrefix = new string('p', RedisCursorReplayStoreOptions.MaxKeyPrefixLength + 1)
        });

        var act = () => new RedisCursorReplayStore(connection, options);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Constructor_WithNegativeDatabaseIndex_ThrowsArgumentOutOfRangeException()
    {
        var (connection, _) = CreateMocks();
        var options = Options.Create(new RedisCursorReplayStoreOptions { DatabaseIndex = -1 });

        var act = () => new RedisCursorReplayStore(connection, options);
        act.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("DatabaseIndex");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-5000)]
    public async Task TryAcquireNonce_And_Async_WithNonPositiveTtl_ThrowArgumentOutOfRangeException(int ttlMs)
    {
        var (connection, _) = CreateMocks();
        var store = new RedisCursorReplayStore(connection);
        var ttl = TimeSpan.FromMilliseconds(ttlMs);

        var actSync = () => store.TryAcquireNonce("nonce-ttl", ttl);
        actSync.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("timeToLive");

        var actAsync = () => store.TryAcquireNonceAsync("nonce-ttl", ttl);
        await actAsync.Should().ThrowAsync<ArgumentOutOfRangeException>().WithParameterName("timeToLive");
    }

    [Fact]
    public async Task TryAcquireNonce_WhenRedisFails_FailsClosedByDefaultAndEmitsTelemetry()
    {
        var (connection, database) = CreateMocks();
        database.StringSet(
            Arg.Any<RedisKey>(),
            Arg.Any<RedisValue>(),
            Arg.Any<TimeSpan?>(),
            Arg.Any<bool>(),
            Arg.Any<When>(),
            Arg.Any<CommandFlags>())
            .Returns(_ => throw new RedisTimeoutException(CommandFlags.None, "Simulated timeout", CommandStatus.Unknown));

        database.StringSetAsync(
            Arg.Any<RedisKey>(),
            Arg.Any<RedisValue>(),
            Arg.Any<TimeSpan?>(),
            Arg.Any<bool>(),
            Arg.Any<When>(),
            Arg.Any<CommandFlags>())
            .Returns<Task<bool>>(_ => throw new RedisConnectionException(ConnectionFailureType.UnableToConnect, CommandFlags.None, "Simulated outage", null, CommandStatus.Unknown));

        var recordedMeasurements = new System.Collections.Concurrent.ConcurrentBag<(string Name, long Value)>();
        var seenInstruments = new System.Collections.Concurrent.ConcurrentDictionary<string, (string? Version, string? Unit, string? Description)>();
        using var listener = new System.Diagnostics.Metrics.MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == "EricksonLopez.Pagination.Redis")
            {
                seenInstruments[instrument.Name] = (instrument.Meter.Version, instrument.Unit, instrument.Description);
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((inst, measurement, _, _) =>
        {
            recordedMeasurements.Add((inst.Name, measurement));
        });
        listener.Start();

        var logger = Substitute.For<Microsoft.Extensions.Logging.ILogger<RedisCursorReplayStore>>();
        logger.IsEnabled(Microsoft.Extensions.Logging.LogLevel.Error).Returns(true);

        var store = new RedisCursorReplayStore(connection, null, logger);

        var actSync = () => store.TryAcquireNonce("nonce-err", TimeSpan.FromMinutes(1));
        actSync.Should().Throw<RedisTimeoutException>();

        var actAsync = () => store.TryAcquireNonceAsync("nonce-err", TimeSpan.FromMinutes(1));
        await actAsync.Should().ThrowAsync<RedisConnectionException>();

        recordedMeasurements.Should().Contain(m => m.Name == "pagination.redis.replay.errors");
        recordedMeasurements.Should().Contain(m => m.Name == "pagination.redis.replay.acquisitions");
        seenInstruments.Should().ContainKey("pagination.redis.replay.acquisitions");
        seenInstruments["pagination.redis.replay.acquisitions"].Version.Should().Be("1.0.0");
        seenInstruments["pagination.redis.replay.acquisitions"].Unit.Should().Be("{acquisitions}");
        seenInstruments["pagination.redis.replay.acquisitions"].Description.Should().Be("Total number of Redis cursor nonce acquisition attempts.");
        seenInstruments.Should().ContainKey("pagination.redis.replay.errors");
        seenInstruments["pagination.redis.replay.errors"].Version.Should().Be("1.0.0");
        seenInstruments["pagination.redis.replay.errors"].Unit.Should().Be("{errors}");
        seenInstruments["pagination.redis.replay.errors"].Description.Should().Be("Total number of Redis cursor replay store connection or timeout failures.");
    }

    [Fact]
    public async Task TryAcquireNonce_WhenAllowFailOpenEnabled_ReturnsTrueOnRedisFailure()
    {
        var (connection, database) = CreateMocks();
        database.StringSet(
            Arg.Any<RedisKey>(),
            Arg.Any<RedisValue>(),
            Arg.Any<TimeSpan?>(),
            Arg.Any<bool>(),
            Arg.Any<When>(),
            Arg.Any<CommandFlags>())
            .Returns(_ => throw new TimeoutException("Simulated timeout"));

        database.StringSetAsync(
            Arg.Any<RedisKey>(),
            Arg.Any<RedisValue>(),
            Arg.Any<TimeSpan?>(),
            Arg.Any<bool>(),
            Arg.Any<When>(),
            Arg.Any<CommandFlags>())
            .Returns<Task<bool>>(_ => throw new RedisConnectionException(ConnectionFailureType.SocketFailure, CommandFlags.None, "Simulated drop", null, CommandStatus.Unknown));

        var logger = Substitute.For<Microsoft.Extensions.Logging.ILogger<RedisCursorReplayStore>>();
        logger.IsEnabled(Microsoft.Extensions.Logging.LogLevel.Warning).Returns(true);

        var options = Options.Create(new RedisCursorReplayStoreOptions { AllowFailOpenOnConnectionError = true });
        var store = new RedisCursorReplayStore(connection, options, logger);

        store.TryAcquireNonce("nonce-fo-1", TimeSpan.FromMinutes(1)).Should().BeTrue();
        (await store.TryAcquireNonceAsync("nonce-fo-2", TimeSpan.FromMinutes(1))).Should().BeTrue();
    }

    [Fact]
    public void OptionsValidate_BoundaryAndExactMessageChecks_BehaveDeterministically()
    {
        var connection = Substitute.For<IConnectionMultiplexer>();

        var maxLenOptions = new RedisCursorReplayStoreOptions
        {
            KeyPrefix = new string('p', RedisCursorReplayStoreOptions.MaxKeyPrefixLength),
            DatabaseIndex = 0
        };
        _ = new RedisCursorReplayStore(connection, Options.Create(maxLenOptions), null);

        var nullPrefix = new RedisCursorReplayStoreOptions { KeyPrefix = null! };
        var nullEx = Assert.Throws<ArgumentException>(() => new RedisCursorReplayStore(connection, Options.Create(nullPrefix), null));
        nullEx.ParamName.Should().Be("KeyPrefix");
        nullEx.Message.Should().Contain("cannot be null, empty, or whitespace");

        var wsPrefix = new RedisCursorReplayStoreOptions { KeyPrefix = "   " };
        Assert.Throws<ArgumentException>(() => new RedisCursorReplayStore(connection, Options.Create(wsPrefix), null)).ParamName.Should().Be("KeyPrefix");

        var overLen = new RedisCursorReplayStoreOptions
        {
            KeyPrefix = new string('p', RedisCursorReplayStoreOptions.MaxKeyPrefixLength + 1)
        };
        var overEx = Assert.Throws<ArgumentException>(() => new RedisCursorReplayStore(connection, Options.Create(overLen), null));
        overEx.ParamName.Should().Be("KeyPrefix");
        overEx.Message.Should().Contain("256");

        foreach (var ctrlPrefix in new[] { "\0abc", "ab\nc", "abc\r" })
        {
            var ctrlOpts = new RedisCursorReplayStoreOptions { KeyPrefix = ctrlPrefix };
            var ctrlEx = Assert.Throws<ArgumentException>(() => new RedisCursorReplayStore(connection, Options.Create(ctrlOpts), null));
            ctrlEx.ParamName.Should().Be("KeyPrefix");
            ctrlEx.Message.Should().Contain("control");
        }

        var negDb = new RedisCursorReplayStoreOptions { DatabaseIndex = -1 };
        var dbEx = Assert.Throws<ArgumentOutOfRangeException>(() => new RedisCursorReplayStore(connection, Options.Create(negDb), null));
        dbEx.ParamName.Should().Be("DatabaseIndex");
        dbEx.Message.Should().Contain("cannot be negative");
    }

    [Fact]
    public async Task TryAcquireNonce_BoundariesTelemetryAndErrorLogging_AreFullyVerified()
    {
        var connection = Substitute.For<IConnectionMultiplexer>();
        var db = Substitute.For<IDatabase>();
        connection.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(db);

        db.StringSet(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan?>(), Arg.Any<bool>(), When.NotExists, CommandFlags.None)
            .Returns(true, false);
        db.StringSetAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan?>(), Arg.Any<bool>(), When.NotExists, CommandFlags.None)
            .Returns(Task.FromResult(true), Task.FromResult(false));

        var recorded = new System.Collections.Generic.List<(string Instrument, long Value, System.Collections.Generic.KeyValuePair<string, object?>[] Tags)>();
        using var listener = new System.Diagnostics.Metrics.MeterListener();
        listener.InstrumentPublished = (inst, meterListener) =>
        {
            if (inst.Meter.Name == "EricksonLopez.Pagination.Redis")
                meterListener.EnableMeasurementEvents(inst);
        };
        listener.SetMeasurementEventCallback<long>((inst, val, tags, _) =>
        {
            recorded.Add((inst.Name, val, tags.ToArray()));
        });
        listener.Start();

        var defaultOpts = Options.Create(new RedisCursorReplayStoreOptions());
        var store = new RedisCursorReplayStore(connection, defaultOpts);

        // Whitespace nonce is treated identically to empty/null
        store.TryAcquireNonce("   ", TimeSpan.FromMinutes(1)).Should().BeFalse();
        (await store.TryAcquireNonceAsync("   ", TimeSpan.FromMinutes(1))).Should().BeFalse();

        // Positive 1-tick TTL boundary succeeds; <= 0 throws ArgumentOutOfRangeException with exact ParamName
        store.TryAcquireNonce("n-tick-sync", TimeSpan.FromTicks(1)).Should().BeTrue();
        store.TryAcquireNonce("n-replay-sync", TimeSpan.FromMinutes(1)).Should().BeFalse();
        (await store.TryAcquireNonceAsync("n-tick-async", TimeSpan.FromTicks(1))).Should().BeTrue();
        (await store.TryAcquireNonceAsync("n-replay-async", TimeSpan.FromMinutes(1))).Should().BeFalse();

        var zeroEx = Assert.Throws<ArgumentOutOfRangeException>(() => store.TryAcquireNonce("n1", TimeSpan.Zero));
        zeroEx.ParamName.Should().Be("timeToLive");
        zeroEx.Message.Should().Contain("greater than TimeSpan.Zero");

        var negEx = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.TryAcquireNonceAsync("n1", TimeSpan.FromTicks(-1)));
        negEx.ParamName.Should().Be("timeToLive");
        negEx.Message.Should().Contain("greater than TimeSpan.Zero");

        // Error paths: RedisException ("redis"), TimeoutException ("timeout"), RedisConnectionException ("connection")
        var failClosedLogger = new RecordingLogger(Microsoft.Extensions.Logging.LogLevel.Error);

        var cmdEx = new RedisException("ERR clusterdown");
        db.StringSet(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan?>(), Arg.Any<bool>(), When.NotExists, CommandFlags.None)
            .Returns(_ => throw cmdEx);
        var failClosedStore = new RedisCursorReplayStore(connection, defaultOpts, failClosedLogger);
        Assert.Throws<RedisException>(() => failClosedStore.TryAcquireNonce("n-cmd", TimeSpan.FromMinutes(1)));
        failClosedLogger.Entries.Should().ContainSingle();
        failClosedLogger.Entries[0].Level.Should().Be(Microsoft.Extensions.Logging.LogLevel.Error);
        failClosedLogger.Entries[0].EventId.Id.Should().Be(2001);
        failClosedLogger.Entries[0].Exception.Should().BeSameAs(cmdEx);
        failClosedLogger.Entries[0].Message.Should().Contain("TryAcquireNonce");

        // Disabled Error logging + null logger coverage
        var silentLogger = new RecordingLogger(Microsoft.Extensions.Logging.LogLevel.None);
        var silentStore = new RedisCursorReplayStore(connection, defaultOpts, silentLogger);
        Assert.Throws<RedisException>(() => silentStore.TryAcquireNonce("n-silent", TimeSpan.FromMinutes(1)));
        silentLogger.Entries.Should().BeEmpty();

        var nullLoggerStore = new RedisCursorReplayStore(connection, defaultOpts, logger: null);
        Assert.Throws<RedisException>(() => nullLoggerStore.TryAcquireNonce("n-null-logger", TimeSpan.FromMinutes(1)));

        // Fail-open warning log + telemetry on sync RedisConnectionException & async TimeoutException
        var failOpenLogger = new RecordingLogger(Microsoft.Extensions.Logging.LogLevel.Warning);
        var failOpenStore = new RedisCursorReplayStore(
            connection,
            Options.Create(new RedisCursorReplayStoreOptions { AllowFailOpenOnConnectionError = true }),
            failOpenLogger);

        var connEx = new RedisConnectionException(ConnectionFailureType.SocketFailure, CommandFlags.None, "socket down", null, CommandStatus.Unknown);
        db.StringSet(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan?>(), Arg.Any<bool>(), When.NotExists, CommandFlags.None)
            .Returns(_ => throw connEx);
        failOpenStore.TryAcquireNonce("n-conn-fo", TimeSpan.FromMinutes(1)).Should().BeTrue();
        failOpenLogger.Entries.Should().ContainSingle();
        failOpenLogger.Entries[0].Level.Should().Be(Microsoft.Extensions.Logging.LogLevel.Warning);
        failOpenLogger.Entries[0].EventId.Id.Should().Be(2002);
        failOpenLogger.Entries[0].Exception.Should().BeSameAs(connEx);
        failOpenLogger.Entries[0].Message.Should().Contain("AllowFailOpenOnConnectionError=true");

        db.StringSetAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan?>(), Arg.Any<bool>(), When.NotExists, CommandFlags.None)
            .Returns<Task<bool>>(_ => Task.FromException<bool>(new TimeoutException("timed out")));
        (await failOpenStore.TryAcquireNonceAsync("n-timeout-fo", TimeSpan.FromMinutes(1))).Should().BeTrue();

        // OperationCanceledException must propagate even when AllowFailOpenOnConnectionError = true
        db.StringSetAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan?>(), Arg.Any<bool>(), When.NotExists, CommandFlags.None)
            .Returns<Task<bool>>(_ => Task.FromException<bool>(new OperationCanceledException()));
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            failOpenStore.TryAcquireNonceAsync("n-cancel", TimeSpan.FromMinutes(1)));

        // Assert exact telemetry instruments, values, and tag values
        recorded.FindAll(r => r.Instrument == "pagination.redis.replay.acquisitions" && Array.Exists(r.Tags, t => t.Key == "outcome" && (string?)t.Value == "acquired"))
            .Should().HaveCount(2);
        recorded.FindAll(r => r.Instrument == "pagination.redis.replay.acquisitions" && Array.Exists(r.Tags, t => t.Key == "outcome" && (string?)t.Value == "replayed"))
            .Should().HaveCount(2);
        recorded.FindAll(r => r.Instrument == "pagination.redis.replay.acquisitions" && Array.Exists(r.Tags, t => t.Key == "outcome" && (string?)t.Value == "error"))
            .Should().HaveCount(5);
        recorded.FindAll(r => r.Instrument == "pagination.redis.replay.errors" && Array.Exists(r.Tags, t => t.Key == "error.type" && (string?)t.Value == "redis"))
            .Should().HaveCount(3);
        recorded.FindAll(r => r.Instrument == "pagination.redis.replay.errors" && Array.Exists(r.Tags, t => t.Key == "error.type" && (string?)t.Value == "connection"))
            .Should().HaveCount(1);
        recorded.FindAll(r => r.Instrument == "pagination.redis.replay.errors" && Array.Exists(r.Tags, t => t.Key == "error.type" && (string?)t.Value == "timeout"))
            .Should().HaveCount(1);
        recorded.Should().AllSatisfy(r => r.Value.Should().Be(1));
    }

    private sealed class RecordingLogger(Microsoft.Extensions.Logging.LogLevel enabledLevel)
        : Microsoft.Extensions.Logging.ILogger<RedisCursorReplayStore>
    {
        public System.Collections.Generic.List<(Microsoft.Extensions.Logging.LogLevel Level, Microsoft.Extensions.Logging.EventId EventId, Exception? Exception, string Message)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => logLevel == enabledLevel;

        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel,
            Microsoft.Extensions.Logging.EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add((logLevel, eventId, exception, formatter(state, exception)));
        }
    }
}
