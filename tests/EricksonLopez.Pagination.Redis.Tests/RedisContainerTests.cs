// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using Testcontainers.Redis;
using Xunit;

namespace EricksonLopez.Pagination.Redis.Tests;

public sealed class RedisContainerFixture : IAsyncLifetime
{
    public RedisContainer? Container { get; private set; }
    public bool IsDockerAvailable { get; private set; } = true;

    public async Task InitializeAsync()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DOCKER_HOST")))
            {
                bool hasLocalDaemon = OperatingSystem.IsWindows()
                    ? Directory.GetFiles(@"\\.\pipe\", "docker_engine").Length > 0
                    : File.Exists("/var/run/docker.sock");

                if (!hasLocalDaemon)
                {
                    IsDockerAvailable = false;
                    return;
                }
            }

            Container = new RedisBuilder("redis:7-alpine").Build();
            await Container.StartAsync();
        }
        catch
        {
            IsDockerAvailable = false;
        }
    }

    public async Task DisposeAsync()
    {
        if (Container is not null)
        {
            try
            {
                await Container.DisposeAsync();
            }
            catch
            {
                // Ignore cleanup failure when Docker is unavailable.
            }
        }
    }
}

[CollectionDefinition("Redis")]
public sealed class RedisCollectionDefinition : ICollectionFixture<RedisContainerFixture>
{
}

[Collection("Redis")]
public sealed class RedisContainerTests
{
    private readonly RedisContainerFixture _fixture;

    public RedisContainerTests(RedisContainerFixture fixture)
    {
        _fixture = fixture;
    }

    private void EnsureDockerAvailable()
    {
        Skip.If(!_fixture.IsDockerAvailable || _fixture.Container is null, "Docker is not available on this host.");
    }

    [SkippableFact]
    public async Task RealRedis_AtomicSetNxPx_PreventsReplay_AndExpiresCleanly()
    {
        EnsureDockerAvailable();
        using var mux = await ConnectionMultiplexer.ConnectAsync(_fixture.Container!.GetConnectionString());
        var options = Options.Create(new RedisCursorReplayStoreOptions
        {
            KeyPrefix = "it:replay:" + Guid.NewGuid().ToString("N") + ":"
        });
        var store = new RedisCursorReplayStore(mux, options);
        string nonce = Guid.NewGuid().ToString("N");

        bool firstAcquire = await store.TryAcquireNonceAsync(nonce, TimeSpan.FromMilliseconds(350));
        bool immediateReplay = await store.TryAcquireNonceAsync(nonce, TimeSpan.FromMilliseconds(350));

        firstAcquire.Should().BeTrue();
        immediateReplay.Should().BeFalse();

        await Task.Delay(500);

        bool afterExpiry = await store.TryAcquireNonceAsync(nonce, TimeSpan.FromSeconds(5));
        afterExpiry.Should().BeTrue();
    }

    [SkippableFact]
    public async Task RealRedis_ConcurrentAcquisition_AllowsExactlyOneWinner()
    {
        EnsureDockerAvailable();
        using var mux = await ConnectionMultiplexer.ConnectAsync(_fixture.Container!.GetConnectionString());
        var options = Options.Create(new RedisCursorReplayStoreOptions
        {
            KeyPrefix = "it:race:" + Guid.NewGuid().ToString("N") + ":"
        });
        var store = new RedisCursorReplayStore(mux, options);
        string sharedNonce = Guid.NewGuid().ToString("N");

        var tasks = Enumerable.Range(0, 32)
            .Select(_ => store.TryAcquireNonceAsync(sharedNonce, TimeSpan.FromSeconds(30)))
            .ToArray();

        bool[] results = await Task.WhenAll(tasks);
        results.Count(r => r).Should().Be(1);
        results.Count(r => !r).Should().Be(31);
    }

    [SkippableFact]
    public async Task RealRedis_HmacCursorEncoder_DecodeAsync_BlocksReplayAttack()
    {
        EnsureDockerAvailable();
        using var mux = await ConnectionMultiplexer.ConnectAsync(_fixture.Container!.GetConnectionString());
        var options = Options.Create(new RedisCursorReplayStoreOptions
        {
            KeyPrefix = "it:hmac:" + Guid.NewGuid().ToString("N") + ":"
        });
        var store = new RedisCursorReplayStore(mux, options);
        using var encoder = new HmacCursorEncoder(
            "SuperSecretEnterpriseKey_RedisContainerTest_2026!",
            timeToLive: TimeSpan.FromMinutes(5),
            replayStore: store);

        string? opaque = encoder.Encode("M|v2|ABCD1234|42");
        opaque.Should().NotBeNullOrWhiteSpace();

        string? decoded = await encoder.DecodeAsync(opaque);
        decoded.Should().Be("M|v2|ABCD1234|42");

        var replayAct = async () => await encoder.DecodeAsync(opaque);
        await replayAct.Should().ThrowAsync<ReplayedPaginationCursorException>();
    }
}
