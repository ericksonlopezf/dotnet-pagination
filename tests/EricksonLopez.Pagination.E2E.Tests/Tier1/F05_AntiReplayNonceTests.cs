// Copyright © Erickson Lopez. MIT License.
using System;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Xunit;

namespace EricksonLopez.Pagination.E2E.Tests.Tier1;

/// <summary>
/// Tier 1: Feature Coverage for F05 — Keyset Anti-Replay & Nonce.
/// </summary>
public class F05_AntiReplayNonceTests
{
    private const string SecretKey = "secret-key-for-replay-testing-32b!";

    [Fact]
    public async Task F05_01_InMemoryCursorReplayStore_FirstAcquire_ReturnsTrue()
    {
        var store = new InMemoryCursorReplayStore();
        string nonce = Guid.NewGuid().ToString("N");

        bool acquired = await store.TryAcquireNonceAsync(nonce, TimeSpan.FromMinutes(5));
        acquired.Should().BeTrue();
    }

    [Fact]
    public async Task F05_02_InMemoryCursorReplayStore_SecondAcquireOfSameNonce_ReturnsFalse()
    {
        var store = new InMemoryCursorReplayStore();
        string nonce = Guid.NewGuid().ToString("N");

        await store.TryAcquireNonceAsync(nonce, TimeSpan.FromMinutes(5));
        bool secondAttempt = await store.TryAcquireNonceAsync(nonce, TimeSpan.FromMinutes(5));

        secondAttempt.Should().BeFalse();
    }

    [Fact]
    public void F05_03_HmacCursorEncoder_WithReplayStore_IncludesNonceInPayload()
    {
        var store = new InMemoryCursorReplayStore();
        using var encoder = new HmacCursorEncoder(SecretKey, replayStore: store);

        var cursor = encoder.Encode("record_id=123");
        cursor.Should().NotBeNullOrEmpty();

        var decoded = encoder.Decode(cursor);
        decoded.Should().Be("record_id=123");
    }

    [Fact]
    public void F05_04_HmacCursorEncoder_ReplayingCursor_ThrowsReplayedPaginationCursorException()
    {
        var store = new InMemoryCursorReplayStore();
        using var encoder = new HmacCursorEncoder(SecretKey, replayStore: store);

        var cursor = encoder.Encode("transaction_id=987");

        // First consumption: success
        var first = encoder.Decode(cursor);
        first.Should().Be("transaction_id=987");

        // Replay attempt: must throw ReplayedPaginationCursorException
        var act = () => encoder.Decode(cursor);
        act.Should().Throw<ReplayedPaginationCursorException>()
            .WithMessage("*cursor has already been consumed*");
    }

    [Fact]
    public void F05_05_IndependentCursors_HaveUniqueNoncesAndDoNotInterfere()
    {
        var store = new InMemoryCursorReplayStore();
        using var encoder = new HmacCursorEncoder(SecretKey, replayStore: store);

        var cursor1 = encoder.Encode("item_1");
        var cursor2 = encoder.Encode("item_2");

        cursor1.Should().NotBe(cursor2);

        var decoded1 = encoder.Decode(cursor1);
        var decoded2 = encoder.Decode(cursor2);

        decoded1.Should().Be("item_1");
        decoded2.Should().Be("item_2");
    }
}
