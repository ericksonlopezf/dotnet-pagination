// Copyright © Erickson Lopez. MIT License.
using System;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.EntityFrameworkCore;
using Xunit;

namespace EricksonLopez.Pagination.E2E.Tests.Tier2;

/// <summary>
/// Tier 2: Boundary & Corner Cases for F03 (Encoding), F04 (Tamper), F05 (Replay), F06 (Multi-Tenancy), F07 (Fingerprint).
/// </summary>
public class Tier2_CursorAndSecurityBoundaryTests
{
    private const string SecretKey = "boundary-test-secret-key-32b-ok!";

    // F03 Encoding Boundary Tests

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void F03_B01_NullOrEmpty_EncodeAndDecode_BehavesAccordingToContract(string? input)
    {
        var encoder = Base64CursorEncoder.Default;
        encoder.Encode(input).Should().BeNull();
        encoder.Decode(input).Should().BeNull();

        using var hmac = new HmacCursorEncoder(SecretKey);
        hmac.Encode(input).Should().Be(input);
        hmac.Decode(input).Should().Be(input);
    }

    [Fact]
    public void F03_B02_SingleCharacterCursor_RoundTripsAccurately()
    {
        using var hmac = new HmacCursorEncoder(SecretKey);
        var encoded = hmac.Encode("X");
        var decoded = hmac.Decode(encoded);
        decoded.Should().Be("X");
    }

    [Fact]
    public void F03_B03_UnicodeAndEmojiPayload_RoundTripsWithoutLoss()
    {
        using var hmac = new HmacCursorEncoder(SecretKey);
        string unicode = "订单_98765_🚀_日本語_مرحبا";

        var encoded = hmac.Encode(unicode);
        var decoded = hmac.Decode(encoded);
        decoded.Should().Be(unicode);
    }

    // F04 Tamper & Limit Boundary Tests

    [Fact]
    public void F04_B01_Exactly8192Characters_DoesNotTriggerLengthException()
    {
        using var hmac = new HmacCursorEncoder(SecretKey);
        // Valid length is up to 8192. An invalid signature of length 8192 should fail signature validation,
        // but NOT throw the 8192 length exception!
        var cursor8192 = new string('a', 8192);

        var act = () => hmac.Decode(cursor8192);
        var ex = act.Should().Throw<InvalidPaginationCursorException>();
        ex.Which.Message.Should().NotContain("exceeds the maximum allowed length");
    }

    [Fact]
    public void F04_B02_Exactly8193Characters_ThrowsLengthCapException()
    {
        using var hmac = new HmacCursorEncoder(SecretKey);
        var cursor8193 = new string('a', 8193);

        var act = () => hmac.Decode(cursor8193);
        var ex = act.Should().Throw<InvalidPaginationCursorException>();
        ex.Which.Message.Should().Contain("exceeds the maximum allowed length of 8192 characters");
    }

    [Fact]
    public void F04_B03_ExpiredCursor_WithinClockSkewTolerance_IsAccepted()
    {
        // 10-second TTL with 30-second clock skew tolerance
        // Cursor expired 5 seconds ago is within 30-second skew tolerance
        var skew = TimeSpan.FromSeconds(30);
        using var hmac = new HmacCursorEncoder(SecretKey, timeToLive: TimeSpan.FromSeconds(1), clockSkewTolerance: skew);

        var cursor = hmac.Encode("within-skew-data");
        // Sleep 2 seconds (past TTL, but within skew tolerance)
        System.Threading.Thread.Sleep(2000);

        var decoded = hmac.Decode(cursor);
        decoded.Should().Be("within-skew-data");
    }

    [Fact]
    public void F04_B04_ExpiredCursor_OutsideClockSkewTolerance_ThrowsExpiredException()
    {
        // 1-second TTL with 1-second clock skew tolerance
        var skew = TimeSpan.FromSeconds(1);
        using var hmac = new HmacCursorEncoder(SecretKey, timeToLive: TimeSpan.FromSeconds(1), clockSkewTolerance: skew);

        var cursor = hmac.Encode("expired-data");
        // Sleep 3 seconds (past TTL + skew tolerance)
        System.Threading.Thread.Sleep(3000);

        var act = () => hmac.Decode(cursor);
        act.Should().Throw<ExpiredPaginationCursorException>();
    }

    [Theory]
    [InlineData("short-key")]
    [InlineData("key-less-than-32-bytes!")]
    public void F04_B05_SecretKeyShorterThan32Bytes_ThrowsArgumentException(string shortKey)
    {
        var act = () => new HmacCursorEncoder(shortKey);
        act.Should().Throw<ArgumentException>()
            .WithMessage("*must be at least 32 bytes*");
    }

    // F05 Replay Boundary Tests

    [Fact]
    public async Task F05_B01_ConcurrentReplayAcquire_OnlySingleAcquireSucceeds()
    {
        var store = new InMemoryCursorReplayStore();
        string nonce = Guid.NewGuid().ToString("N");

        var tasks = Enumerable.Range(0, 10)
            .Select(_ => Task.Run(() => store.TryAcquireNonceAsync(nonce, TimeSpan.FromMinutes(1))))
            .ToArray();

        var results = await Task.WhenAll(tasks);
        results.Count(x => x).Should().Be(1);
        results.Count(x => !x).Should().Be(9);
    }

    [Fact]
    public void F05_B02_SequentialReplayStorm_BlocksEverySubsequentAttempt()
    {
        var store = new InMemoryCursorReplayStore();
        using var hmac = new HmacCursorEncoder(SecretKey, replayStore: store);

        var cursor = hmac.Encode("single-use-token");

        // First attempt succeeds
        hmac.Decode(cursor).Should().Be("single-use-token");

        // Next 5 attempts must all throw ReplayedPaginationCursorException
        for (int i = 0; i < 5; i++)
        {
            var act = () => hmac.Decode(cursor);
            act.Should().Throw<ReplayedPaginationCursorException>();
        }
    }

    // F06 Multi-Tenancy Boundary Tests

    [Fact]
    public void F06_B01_TenantIdCaseSensitivity_EnforcesExactMatch()
    {
        string activeTenant = "TenantAlpha";
        using var hmac = new HmacCursorEncoder(SecretKey, tenantContextProvider: () => activeTenant);

        var cursor = hmac.Encode("confidential");

        // lowercase should be treated as different tenant
        activeTenant = "tenantalpha";
        var act = () => hmac.Decode(cursor);
        act.Should().Throw<InvalidPaginationCursorException>();
    }

    [Fact]
    public void F06_B02_TenantWithComplexUrlCharacters_RoundTripsSafely()
    {
        string weirdTenant = "org/dept:100%20sale?foo=bar#hash";
        using var hmac = new HmacCursorEncoder(SecretKey, tenantContextProvider: () => weirdTenant);

        var cursor = hmac.Encode("deep-tenant-resource");
        var decoded = hmac.Decode(cursor);
        decoded.Should().Be("deep-tenant-resource");
    }

    // F07 Schema Fingerprint Boundary Tests

    private sealed class DummyEntity
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
    }

    [Fact]
    public void F07_B01_FingerprintStability_AcrossMultipleCalls_RemainsIdentical()
    {
        var q = Enumerable.Empty<DummyEntity>().AsQueryable();
        var b = q.Keyset(CursorPaginationParameters.Default).Ascending(e => e.Id);

        var fp1 = b.GetKeysetSchemaFingerprint();
        var fp2 = b.GetKeysetSchemaFingerprint();
        var fp3 = b.GetKeysetSchemaFingerprint();

        fp1.Should().Be(fp2);
        fp2.Should().Be(fp3);
    }

    [Theory]
    [InlineData(null!)]
    [InlineData("")]
    [InlineData("   ")]
    public void F07_B02_NullOrWhitespaceTenant_ThrowsArgumentException(string? invalidTenant)
    {
        var q = Enumerable.Empty<DummyEntity>().AsQueryable();
        var builder = q.Keyset(CursorPaginationParameters.Default).Ascending(e => e.Id);

        var act = () => builder.WithTenant(invalidTenant!);
        act.Should().Throw<ArgumentException>();
    }
}
