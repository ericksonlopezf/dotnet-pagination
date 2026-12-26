// Copyright © Erickson Lopez. MIT License.
using System;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using Xunit;

namespace EricksonLopez.Pagination.Tests;

public class InMemoryCursorReplayStoreTests
{
    [Fact]
    public void TryAcquireNonce_NullNonce_ThrowsArgumentNullException()
    {
        var store = new InMemoryCursorReplayStore();
        Action act = () => store.TryAcquireNonce(null!, TimeSpan.FromMinutes(1));
        act.Should().Throw<ArgumentNullException>().WithParameterName("nonce");
    }

    [Fact]
    public void TryAcquireNonce_WhenExpired_AllowsReacquisition()
    {
        var store = new InMemoryCursorReplayStore();
        var nonce = "expiring-nonce-1";

        // Acquire with negative TTL so it is already expired
        var first = store.TryAcquireNonce(nonce, TimeSpan.FromMilliseconds(-100));
        first.Should().BeTrue();

        // Reacquire should succeed because existingExpiry <= now
        var second = store.TryAcquireNonce(nonce, TimeSpan.FromMinutes(5));
        second.Should().BeTrue();

        // Third immediate acquisition should fail because it's not expired yet
        var third = store.TryAcquireNonce(nonce, TimeSpan.FromMinutes(5));
        third.Should().BeFalse();
    }


    [Fact]
    public void TryAcquireNonce_WhenExactZeroTtl_AllowsImmediateReacquisition()
    {
        var store = new InMemoryCursorReplayStore();
        var nonce = "zero-ttl-nonce-exact";

        var first = store.TryAcquireNonce(nonce, TimeSpan.Zero);
        first.Should().BeTrue();

        var second = store.TryAcquireNonce(nonce, TimeSpan.FromMinutes(5));
        second.Should().BeTrue();
    }

    [Fact]
    public async Task TryAcquireNonceAsync_WithCancelledToken_ReturnsCancelledTask()
    {
        var store = new InMemoryCursorReplayStore();
        var token = new CancellationToken(canceled: true);

        var task = store.TryAcquireNonceAsync("any-nonce", TimeSpan.FromMinutes(1), token);

        task.IsCanceled.Should().BeTrue();
        Func<Task> act = async () => await task;
        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public void OpportunisticCleanup_CleansExpiredNoncesAfter256Calls()
    {
        var store = new InMemoryCursorReplayStore();

        // Add 10 nonces that are already expired
        for (int i = 0; i < 10; i++)
        {
            store.TryAcquireNonce($"expired-{i}", TimeSpan.FromMilliseconds(-10));
        }

        // Add active nonces to trigger cleanup threshold (> 256 acquisitions)
        for (int i = 0; i < 260; i++)
        {
            store.TryAcquireNonce($"active-{i}", TimeSpan.FromHours(1));
        }

        // The expired ones should have been cleaned up and can be re-acquired as fresh nonces
        for (int i = 0; i < 10; i++)
        {
            store.TryAcquireNonce($"expired-{i}", TimeSpan.FromHours(1)).Should().BeTrue();
        }
    }

    [Fact]
    public void HighChurnBelowCapacity_PrunesEvictionQueue_PreventingMemoryLeak()
    {
        var store = new InMemoryCursorReplayStore(maxCapacity: 100_000);

        for (int i = 0; i < 2_560; i++)
        {
            store.TryAcquireNonce($"churn-{i}", TimeSpan.FromMilliseconds(-50)).Should().BeTrue();
        }

        // On iteration 2559 (call #2560), CleanupExpired sweeps 0..2558 before churn-2559 is inserted.
        store.Count.Should().Be(1);

        var queueField = typeof(InMemoryCursorReplayStore).GetField("_evictionQueue", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var queue = (System.Collections.Concurrent.ConcurrentQueue<string>)queueField.GetValue(store)!;
        queue.Count.Should().BeLessThanOrEqualTo(1);
    }

    [Fact]
    public void TryAcquireNonce_AtExactMaxCapacity_DoesNotEvictOrSweepPrematurely()
    {
        var store = new InMemoryCursorReplayStore(maxCapacity: 2);
        store.TryAcquireNonce("exp-cap", TimeSpan.FromMilliseconds(-50)).Should().BeTrue();
        store.TryAcquireNonce("act-cap", TimeSpan.FromMinutes(5)).Should().BeTrue();

        // At exact capacity (newCount == 2), EvictIfOverCapacity must NOT run (kills L102 >=)
        store.Count.Should().Be(2);
        store.TryAcquireNonce("act-cap", TimeSpan.FromMinutes(5)).Should().BeFalse();
    }

    [Fact]
    public void TryAcquireNonce_ZeroTtlSameTick_ReacquiresAndSweepsAtEqualTimestamp()
    {
        var store = new InMemoryCursorReplayStore(maxCapacity: 10_000);

        // Warm up JIT paths before tight back-to-back tick calls
        store.TryAcquireNonce("warmup", TimeSpan.Zero);
        store.TryAcquireNonce("warmup", TimeSpan.Zero);

        // Two consecutive calls with zero assertion overhead between them share DateTimeOffset.UtcNow tick (kills L80 >=)
        bool allSameTickSucceeded = true;
        for (int i = 0; i < 256; i++)
        {
            string key = $"same-tick-{i}";
            bool r1 = store.TryAcquireNonce(key, TimeSpan.Zero);
            bool r2 = store.TryAcquireNonce(key, TimeSpan.Zero);
            if (!r1 || !r2)
            {
                allSameTickSucceeded = false;
                break;
            }
        }
        allSameTickSucceeded.Should().BeTrue();

        // Repeated cycles where call #255 adds TimeSpan.Zero and call #256 immediately triggers CleanupExpired
        // in the same clock tick so pair.Value == now (kills L137 <)
        for (int cycle = 0; cycle < 16; cycle++)
        {
            var sweepStore = new InMemoryCursorReplayStore(maxCapacity: 10_000);
            for (int i = 0; i < 254; i++)
            {
                sweepStore.TryAcquireNonce($"keep-{i}", TimeSpan.FromMinutes(5));
            }
            sweepStore.TryAcquireNonce("equal-now", TimeSpan.Zero);
            sweepStore.TryAcquireNonce("trigger-256", TimeSpan.FromMinutes(5));

            sweepStore.Count.Should().Be(255);
        }
    }

    [Fact]
    public async Task TryAcquireNonce_ConcurrentCleanupAndExpiredContention_MaintainsInvariants()
    {
        var store = new InMemoryCursorReplayStore(maxCapacity: 50_000);
        using var startGate = new ManualResetEventSlim(false);
        int raceWinners = 0;

        var workers = new Task[8];
        for (int t = 0; t < workers.Length; t++)
        {
            int workerId = t;
            workers[t] = Task.Run(() =>
            {
                startGate.Wait();
                for (int i = 0; i < 300; i++)
                {
                    if ((i & 0x0F) == 0)
                    {
                        if (store.TryAcquireNonce($"shared-race-{i >> 4}", TimeSpan.FromSeconds(10)))
                        {
                            Interlocked.Increment(ref raceWinners);
                        }
                    }

                    store.TryAcquireNonce($"w{workerId}-{i}", TimeSpan.Zero);
                }
            });
        }

        startGate.Set();
        await Task.WhenAll(workers);

        // Exactly 19 distinct shared-race-{0..18} nonces with 10s TTL => at most 19 winners
        raceWinners.Should().Be(19);

        // Pre-expired nonce contended by 8 threads via Barrier exercises TryUpdate race + ContainsKey false return (covers L92, kills L94)
        for (int round = 0; round < 30; round++)
        {
            var raceStore = new InMemoryCursorReplayStore();
            raceStore.TryAcquireNonce("expired-race", TimeSpan.FromMilliseconds(-50)).Should().BeTrue();
            using var barrier = new Barrier(8);
            int expiredWinners = 0;
            var racers = new Task[8];
            for (int t = 0; t < racers.Length; t++)
            {
                racers[t] = Task.Run(() =>
                {
                    barrier.SignalAndWait();
                    if (raceStore.TryAcquireNonce("expired-race", TimeSpan.FromMinutes(1)))
                    {
                        Interlocked.Increment(ref expiredWinners);
                    }
                });
            }

            await Task.WhenAll(racers);
            expiredWinners.Should().Be(1);
        }
    }
}



