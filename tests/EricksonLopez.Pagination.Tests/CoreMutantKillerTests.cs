// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Text;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Internal;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Pagination.Tests;

[Collection("PaginationMetricsCollection")]
public class CoreMutantKillerTests
{
    private const string SecretKey = "01234567890123456789012345678901";

    private enum StatusEnum { Active = 1, Inactive = 2 }
    private enum LongBackedEnum : long { Small = 1, Negative = -5, Large = 1L << 40 }
    private enum SByteBackedEnum : sbyte { Neg = -2, Pos = 2 }

    [Flags]
    private enum CombinedFlags { None = 0, Read = 1, Write = 2, All = Read | Write }
    [Flags]
    private enum SignedSByteFlags : sbyte { Neg = sbyte.MinValue, Bit1 = 1 }
    [Flags]
    private enum SignedShortFlags : short { Neg = short.MinValue, Bit1 = 1 }
    [Flags]
    private enum SignedIntFlags : int { Neg = int.MinValue, Bit1 = 1 }
    [Flags]
    private enum SignedLongFlags : long { Neg = long.MinValue, Bit1 = 1 }

    private class BaseFilterEntity
    {
        [Filterable]
        public string BaseAllowed { get; set; } = string.Empty;
    }

    private sealed class DerivedFilterEntity : BaseFilterEntity
    {
        public string Secret { get; set; } = string.Empty;
    }

    private sealed class AltEntity
    {
        public int Id { get; set; }
    }

    [Fact]
    public void Base64CursorEncoder_ExactMaxLength_And_PreviewBoundaries()
    {
        var validMax = Base64CursorEncoder.Default.Encode(new string('A', 12000))!;
        validMax.Length.Should().BeLessThanOrEqualTo(16_384);
        Base64CursorEncoder.Default.Decode(validMax).Should().Be(new string('A', 12000));

        // Exactly 16384 valid Base64Url chars succeeds
        var exact16384 = new string('A', 16_384);
        Action actAtLimit = () => Base64CursorEncoder.Default.Decode(exact16384);
        actAtLimit.Should().NotThrow();

        // 16385 exceeds MaxEncodedCursorLength -> truncated preview (256 + "...")
        var overLimit = new string('A', 16_385);
        Action actOver = () => Base64CursorEncoder.Default.Decode(overLimit);
        var ex = actOver.Should().Throw<InvalidPaginationCursorException>().Which;
        ex.OpaqueCursor!.Length.Should().Be(259);
        ex.OpaqueCursor.Should().EndWith("...");
    }

    [Fact]
    public void CountedCursorPagedList_NegativeTotalCount_IncludesMessage()
    {
        Action act = () => _ = new CountedCursorPagedList<int>([], -1, null, null, false, false);
        act.Should().Throw<ArgumentOutOfRangeException>()
            .WithParameterName("totalCount")
            .WithMessage("*TotalCount cannot be negative*");
    }

    [Fact]
    public void CursorPaginationParametersExtensions_ValidEnum_And_NullCustomDecoder_Covered()
    {
        using var encoder = new HmacCursorEncoder(SecretKey);
        var pEnum = CursorPaginationParameters.Create(first: 10, after: encoder.Encode("Inactive"));
        pEnum.DecodeAfter<StatusEnum>(encoder).Should().Be(StatusEnum.Inactive);

        var registry = new InMemoryCursorDecoderRegistry();
        registry.Register<string>(_ => null!);
        var pNull = CursorPaginationParameters.Create(first: 10, after: encoder.Encode("raw"));
        Action actNull = () => pNull.DecodeAfterReference<string>(encoder, registry);
        actNull.Should().Throw<InvalidPaginationCursorException>()
            .WithMessage("*returned null*");
    }

    [Fact]
    public void ExpressionCache_FilterAndDelegateKeys_CoverEveryFieldEqualityAndHashCode()
    {
        PaginationExpressionCache.Clear();

        var kBase = new PaginationExpressionCache.FilterCacheKey(typeof(BaseFilterEntity), "BaseAllowed=x", FilterUnknownFieldBehavior.ThrowException, 20, ["BaseAllowed"], 100, 3);
        var kNullRaw = new PaginationExpressionCache.FilterCacheKey(typeof(BaseFilterEntity), null!, FilterUnknownFieldBehavior.ThrowException, 20, ["BaseAllowed"], 100, 3);
        var kEmptyRaw = new PaginationExpressionCache.FilterCacheKey(typeof(BaseFilterEntity), string.Empty, FilterUnknownFieldBehavior.ThrowException, 20, ["BaseAllowed"], 100, 3);
        kNullRaw.Equals(kEmptyRaw).Should().BeTrue();
        kNullRaw.GetHashCode().Should().Be(kEmptyRaw.GetHashCode());

        var kDiffType = new PaginationExpressionCache.FilterCacheKey(typeof(AltEntity), "BaseAllowed=x", FilterUnknownFieldBehavior.ThrowException, 20, ["BaseAllowed"], 100, 3);
        var kDiffRaw = new PaginationExpressionCache.FilterCacheKey(typeof(BaseFilterEntity), "BaseAllowed=y", FilterUnknownFieldBehavior.ThrowException, 20, ["BaseAllowed"], 100, 3);
        var kDiffBehav = new PaginationExpressionCache.FilterCacheKey(typeof(BaseFilterEntity), "BaseAllowed=x", FilterUnknownFieldBehavior.Ignore, 20, ["BaseAllowed"], 100, 3);
        var kDiffComp = new PaginationExpressionCache.FilterCacheKey(typeof(BaseFilterEntity), "BaseAllowed=x", FilterUnknownFieldBehavior.ThrowException, 21, ["BaseAllowed"], 100, 3);
        var kDiffValLen = new PaginationExpressionCache.FilterCacheKey(typeof(BaseFilterEntity), "BaseAllowed=x", FilterUnknownFieldBehavior.ThrowException, 20, ["BaseAllowed"], 101, 3);
        var kDiffDepth = new PaginationExpressionCache.FilterCacheKey(typeof(BaseFilterEntity), "BaseAllowed=x", FilterUnknownFieldBehavior.ThrowException, 20, ["BaseAllowed"], 100, 4);
        var kDiffProps = new PaginationExpressionCache.FilterCacheKey(typeof(BaseFilterEntity), "BaseAllowed=x", FilterUnknownFieldBehavior.ThrowException, 20, ["Other"], 100, 3);
        var kNullProps = new PaginationExpressionCache.FilterCacheKey(typeof(BaseFilterEntity), "BaseAllowed=x", FilterUnknownFieldBehavior.ThrowException, 20, null, 100, 3);

        foreach (var other in new[] { kDiffType, kDiffRaw, kDiffBehav, kDiffComp, kDiffValLen, kDiffDepth, kDiffProps, kNullProps })
        {
            kBase.Equals(other).Should().BeFalse();
            other.Equals(kBase).Should().BeFalse();
            kBase.GetHashCode().Should().NotBe(other.GetHashCode());
        }

        // DelegateCacheKey differing in OutputType, Member, FallbackString
        Expression<Func<AltEntity, int>> e1 = x => x.Id;
        Expression<Func<AltEntity, object>> e2 = x => x.Id;
        Expression<Func<AltEntity, int>> e3 = x => x.Id + 1;
        Expression<Func<AltEntity, int>> e4 = x => x.Id + 2;
        var dk1 = new PaginationExpressionCache.DelegateCacheKey(typeof(AltEntity), typeof(int), e1);
        var dk2 = new PaginationExpressionCache.DelegateCacheKey(typeof(AltEntity), typeof(object), e2);
        var dk3 = new PaginationExpressionCache.DelegateCacheKey(typeof(AltEntity), typeof(int), e3);
        var dk4 = new PaginationExpressionCache.DelegateCacheKey(typeof(AltEntity), typeof(int), e4);
        dk1.Equals(dk2).Should().BeFalse();
        dk1.Equals(dk3).Should().BeFalse();
        dk3.Equals(dk4).Should().BeFalse();

        // PaginationExpressionCache.Clear() evicts cached filters & delegates
        var filter = FilterParameters.From("BaseAllowed=abc");
        var compiledBefore = PaginationExpressionCache.GetOrCompile(e1);
        var exprBefore = FilterExpression.Build<BaseFilterEntity>(filter);
        PaginationExpressionCache.Clear();
        var compiledAfter = PaginationExpressionCache.GetOrCompile(e1);
        var exprAfter = FilterExpression.Build<BaseFilterEntity>(filter);
        ReferenceEquals(compiledBefore, compiledAfter).Should().BeFalse();
        ReferenceEquals(exprBefore, exprAfter).Should().BeFalse();
    }

    [Fact]
    public void FilterExpression_And_FilterPredicateBuilder_EdgeCasesAndInheritance()
    {
        PaginationExpressionCache.Clear();

        var expr = FilterExpression.Build<DerivedFilterEntity>(FilterParameters.From(",BaseAllowed=hello,,"))!;
        expr.Parameters[0].Name.Should().Be("x");
        expr.Compile()(new DerivedFilterEntity { BaseAllowed = "hello" }).Should().BeTrue();

        // Derived entity inherits [Filterable] on BaseAllowed, so Secret is denied
        Action actDenied = () => FilterExpression.Build<DerivedFilterEntity>(FilterParameters.From("Secret=abc"));
        actDenied.Should().Throw<ArgumentException>().WithMessage("*[Filterable]*");

        // Leading comma + unknown clause must still evaluate later clauses
        Action actLeadingCommaInvalid = () => FilterExpression.Build<DerivedFilterEntity>(
            FilterParameters.From(",BaseAllowed=hello,Unknown=1"),
            unknownFieldBehavior: FilterUnknownFieldBehavior.ThrowException);
        actLeadingCommaInvalid.Should().Throw<ArgumentException>();

        // ClearCache actually clears Filters cache too
        var cachedBefore = FilterExpression.Build<DerivedFilterEntity>(FilterParameters.From("BaseAllowed=clear_test"));
        FilterPredicateBuilder.ClearCache(null);
        var cachedAfter = FilterExpression.Build<DerivedFilterEntity>(FilterParameters.From("BaseAllowed=clear_test"));
        ReferenceEquals(cachedBefore, cachedAfter).Should().BeFalse();
    }

    [Fact]
    public async Task HmacCursorEncoder_Dispose_Telemetry_And_DecodeAsyncErrorPaths()
    {
        byte[] keyBytes = Encoding.UTF8.GetBytes(SecretKey);
        using var fromArray = new HmacCursorEncoder(keyBytes);
        using var fromSpan = new HmacCursorEncoder(keyBytes.AsSpan());
        fromArray.IsDevelopmentDefault.Should().BeFalse();
        fromSpan.IsDevelopmentDefault.Should().BeFalse();

        fromArray.Encode("   ").Should().Be("   ");

        fromArray.Dispose();
        fromSpan.Dispose();

        Action a1 = () => fromArray.Encode("x");
        Action a2 = () => fromSpan.Decode("x");
        Func<Task> a3 = async () => await fromArray.DecodeAsync("x");
        a1.Should().Throw<ObjectDisposedException>();
        a2.Should().Throw<ObjectDisposedException>();
        await a3.Should().ThrowAsync<ObjectDisposedException>();

        var logger = Substitute.For<ILogger>();
        logger.IsEnabled(LogLevel.Warning).Returns(true);

        using var listener = new MeterListener();
        var errorTypes = new List<string>();
        listener.InstrumentPublished = (inst, l) =>
        {
            if (inst.Meter.Name == PaginationMetrics.MeterName && inst.Name == "pagination.cursor.errors")
                l.EnableMeasurementEvents(inst);
        };
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) =>
        {
            foreach (var t in tags)
                if (t.Key == "error.type" && t.Value is string s) errorTypes.Add(s);
        });
        listener.Start();

        using var ttlEncoder = new HmacCursorEncoder(SecretKey, timeToLive: TimeSpan.FromMinutes(5), logger: logger, tenantContextProvider: () => "t1");
        using var noTtlEncoder = new HmacCursorEncoder(SecretKey, tenantContextProvider: () => "t1");
        using var expiredEncoder = new HmacCursorEncoder(SecretKey, timeToLive: TimeSpan.FromSeconds(-10), clockSkewTolerance: TimeSpan.Zero, logger: logger);

        // Oversized cursor in DecodeAsync
        Func<Task> actOversized = async () => await ttlEncoder.DecodeAsync(new string('A', 8193));
        (await actOversized.Should().ThrowAsync<InvalidPaginationCursorException>())
            .Which.OpaqueCursor!.Length.Should().Be(259);

        // Null/whitespace in DecodeAsync
        (await ttlEncoder.DecodeAsync(null)).Should().BeNull();
        (await ttlEncoder.DecodeAsync("   ")).Should().Be("   ");

        // Missing dot
        Func<Task> actNoDot = async () => await ttlEncoder.DecodeAsync(Base64CursorEncoder.Default.Encode("nodot"));
        await actNoDot.Should().ThrowAsync<InvalidPaginationCursorException>();

        // TTL downgrade via DecodeAsync
        var noTtlTok = noTtlEncoder.Encode("p");
        Func<Task> actDowngrade = async () => await ttlEncoder.DecodeAsync(noTtlTok);
        await actDowngrade.Should().ThrowAsync<InvalidPaginationCursorException>();

        // Expired via DecodeAsync
        var expTok = expiredEncoder.Encode("p");
        Func<Task> actExp = async () => await expiredEncoder.DecodeAsync(expTok);
        await actExp.Should().ThrowAsync<ExpiredPaginationCursorException>();

        // Tenant mismatch via DecodeAsync
        using var wrongTenant = new HmacCursorEncoder(SecretKey, timeToLive: TimeSpan.FromMinutes(5), logger: logger, tenantContextProvider: () => "t2");
        var t1Tok = ttlEncoder.Encode("p");
        Func<Task> actWrongTenant = async () => await wrongTenant.DecodeAsync(t1Tok);
        await actWrongTenant.Should().ThrowAsync<InvalidPaginationCursorException>();

        errorTypes.Should().Contain("tampered");
        errorTypes.Should().Contain("expired");
        errorTypes.Should().Contain("tenant_mismatch");
    }

    [Fact]
    public void InMemoryCursorReplayStore_ExactBoundaries_And_OpportunisticCountCleanup()
    {
        var cap1 = new InMemoryCursorReplayStore(1);
        cap1.TryAcquireNonce("a", TimeSpan.FromMinutes(5)).Should().BeTrue();
        cap1.Count.Should().Be(1);

        var cap2 = new InMemoryCursorReplayStore(2);
        cap2.TryAcquireNonce("a", TimeSpan.FromMinutes(5)).Should().BeTrue();
        cap2.TryAcquireNonce("b", TimeSpan.FromMinutes(5)).Should().BeTrue();
        cap2.Count.Should().Be(2);

        // Opportunistic cleanup physically removes expired entries from _nonces on 256th call
        var store = new InMemoryCursorReplayStore(1000);
        for (int i = 0; i < 10; i++)
        {
            store.TryAcquireNonce($"exp-{i}", TimeSpan.FromMilliseconds(-50));
        }
        for (int i = 0; i < 250; i++)
        {
            store.TryAcquireNonce($"act-{i}", TimeSpan.FromMinutes(5));
        }
        store.Count.Should().Be(250);
    }

    [Fact]
    public void IPagedListExtensions_LazyMapCounted_NullGuards()
    {
        ICountedPagedList<int> nullSource = null!;
        ICountedPagedList<int> validSource = PagedList<int>.Empty(PaginationParameters.Default);

        Action a1 = () => nullSource.LazyMap(x => x + 1);
        Action a2 = () => validSource.LazyMap<int, int>(null!);
        a1.Should().Throw<ArgumentNullException>().WithParameterName("source");
        a2.Should().Throw<ArgumentNullException>().WithParameterName("selector");
    }

    [Fact]
    public void ValueCoercer_CombinedFlagsAndLongSByteEnums()
    {
        ValueCoercer.TryCoerce("Read", typeof(CombinedFlags), out var r).Should().BeTrue();
        r.Should().Be(CombinedFlags.Read);
        ValueCoercer.TryCoerce("999", typeof(CombinedFlags), out _).Should().BeFalse();

        ValueCoercer.TryCoerce("Large", typeof(LongBackedEnum), out var le).Should().BeTrue();
        le.Should().Be(LongBackedEnum.Large);
        ValueCoercer.TryCoerce("Negative", typeof(LongBackedEnum), out var lne).Should().BeTrue();
        lne.Should().Be(LongBackedEnum.Negative);

        ValueCoercer.TryCoerce("Neg", typeof(SByteBackedEnum), out var sbe).Should().BeTrue();
        sbe.Should().Be(SByteBackedEnum.Neg);
    }

    [Fact]
    public void PaginationLogEvents_And_Metrics_MetadataAndBoundaries()
    {
        var logger = Substitute.For<ILogger>();
        logger.IsEnabled(LogLevel.Warning).Returns(true);

        var exact128 = new string('Z', 128);
        PaginationLogEvents.LogCursorTampered(logger, exact128);
        logger.Received().Log(
            LogLevel.Warning,
            PaginationLogEvents.CursorTampered,
            Arg.Is<object>(o => !o.ToString()!.Contains("...[truncated]") && o.ToString()!.Contains(exact128)),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());

        PaginationMetrics.MeterName.Should().Be("EricksonLopez.Pagination");
        PaginationMetrics.Meter.Version.Should().Be("1.2.0");
        PaginationMetrics.QueriesTotal.Unit.Should().Be("{queries}");
        PaginationMetrics.QueriesTotal.Description.Should().NotBeNullOrEmpty();
        PaginationMetrics.PageSize.Unit.Should().Be("rows");
        PaginationMetrics.PageSize.Description.Should().NotBeNullOrEmpty();
        PaginationMetrics.PageDepth.Unit.Should().Be("{pages}");
        PaginationMetrics.PageDepth.Description.Should().NotBeNullOrEmpty();
        PaginationMetrics.CursorErrors.Unit.Should().Be("{errors}");
        PaginationMetrics.CursorErrors.Description.Should().NotBeNullOrEmpty();
    }

    private static string EncodeBase64UrlForTest(ReadOnlySpan<byte> data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string SignForgedFrame(byte[] key, byte[] frame)
    {
        byte[] tag = System.Security.Cryptography.HMACSHA256.HashData(key, frame);
        return Base64CursorEncoder.Default.Encode(EncodeBase64UrlForTest(frame) + "." + EncodeBase64UrlForTest(tag))!;
    }

    [Fact]
    public async Task HmacCursorEncoder_WhiteboxMalformedSignedFrames_RejectedConsistentlyWithMetricsAndLogs()
    {
        byte[] key = Encoding.UTF8.GetBytes(SecretKey);
        var logger = Substitute.For<ILogger>();
        logger.IsEnabled(LogLevel.Warning).Returns(true);

        using var listener = new MeterListener();
        int tamperedCount = 0;
        int expiredCount = 0;
        listener.InstrumentPublished = (inst, l) =>
        {
            if (inst.Meter.Name == PaginationMetrics.MeterName && inst.Name == "pagination.cursor.errors")
                l.EnableMeasurementEvents(inst);
        };
        listener.SetMeasurementEventCallback<long>((_, v, tags, _) =>
        {
            foreach (var t in tags)
            {
                if (t.Key == "error.type" && Equals(t.Value, "tampered")) tamperedCount += (int)v;
                if (t.Key == "error.type" && Equals(t.Value, "expired")) expiredCount += (int)v;
            }
        });
        listener.Start();

        var replayStore = new InMemoryCursorReplayStore();
        using var encoder = new HmacCursorEncoder(
            key,
            timeToLive: TimeSpan.FromMinutes(10),
            clockSkewTolerance: TimeSpan.FromSeconds(5),
            replayStore: replayStore,
            logger: logger,
            tenantContextProvider: () => "tenant-a");

        // 1. Short frame (< 6 bytes) and exactly 5 bytes
        foreach (var bad in new[]
        {
            SignForgedFrame(key, new byte[] { 0x03, 0x00, 0x00, 0x00, 0x00 }),
            // 2. Wrong frame version
            SignForgedFrame(key, new byte[] { 0x02, 0x01, 0, 0, 0, 0, 0, 0 }),
            // 3. Unknown flag bits set (0x80)
            SignForgedFrame(key, new byte[] { 0x03, 0x81, 0, 0, 0, 0 }),
            // 4. FlagHasExpiry without full 8 bytes (only 4 bytes after header)
            SignForgedFrame(key, new byte[] { 0x03, 0x01, 0, 0, 0, 0 }),
            // 5. FlagHasExpiry with expiresAt < MinUnixTimeSeconds
            BuildExpiryFrame(key, 0x01, DateTimeOffset.MinValue.ToUnixTimeSeconds() - 1),
            // 6. FlagHasExpiry with expiresAt > MaxUnixTimeSeconds
            BuildExpiryFrame(key, 0x01, DateTimeOffset.MaxValue.ToUnixTimeSeconds() + 1),
            // 7. FlagHasTenant with truncated tenantLen header (< 4 bytes)
            BuildTenantTruncatedHeaderFrame(key),
            // 8. FlagHasTenant with tenantLen == 0
            BuildTenantFrame(key, new byte[0], 0),
            // 9. FlagHasTenant with tenantLen > remaining frame bytes
            BuildTenantFrame(key, new byte[] { (byte)'t' }, 99),
            // 10. FlagHasTenant with invalid UTF-8 tenant bytes (0xFF, 0xFE)
            BuildTenantFrame(key, new byte[] { 0xFF, 0xFE }, 2),
            // 11. FlagHasNonce with < 16 nonce bytes remaining
            BuildTruncatedNonceFrame(key),
            // 12. Missing cursorLen (< 4 bytes remaining)
            BuildTruncatedCursorLenFrame(key),
            // 13. Negative cursorLen / trailing bytes mismatch
            BuildBadCursorLenFrame(key, -1),
            BuildBadCursorLenFrame(key, 100),
            // 14. Invalid UTF-8 in cursor payload
            BuildInvalidUtf8CursorFrame(key),
            // 15. Missing nonce when replay store is configured (FlagHasExpiry | FlagHasTenant without FlagHasNonce)
            BuildValidTtlTenantNoNonceFrame(key, "tenant-a", "cursor1")
        })
        {
            Action syncAct = () => encoder.Decode(bad);
            syncAct.Should().Throw<InvalidPaginationCursorException>();

            Func<Task> asyncAct = async () => await encoder.DecodeAsync(bad);
            await asyncAct.Should().ThrowAsync<InvalidPaginationCursorException>();
        }

        // Empty sigPart or framePart and bad UTF8 in Base64CursorEncoder.Decode
        Action emptySig = () => encoder.Decode(Base64CursorEncoder.Default.Encode(".AAAA"));
        Action emptyFrame = () => encoder.Decode(Base64CursorEncoder.Default.Encode("AAAA."));
        emptySig.Should().Throw<InvalidPaginationCursorException>();
        emptyFrame.Should().Throw<InvalidPaginationCursorException>();
        Func<Task> emptySigAsync = async () => await encoder.DecodeAsync(Base64CursorEncoder.Default.Encode(".AAAA"));
        await emptySigAsync.Should().ThrowAsync<InvalidPaginationCursorException>();

        var badUtf8Token = EncodeBase64UrlForTest(new byte[] { 0xFF, 0xFE });
        Action base64BadUtf8 = () => Base64CursorEncoder.Default.Decode(badUtf8Token);
        base64BadUtf8.Should().Throw<InvalidPaginationCursorException>();
        Func<Task> base64EmptySig = async () => await Base64CursorEncoder.Default.DecodeAsync(badUtf8Token);
        await base64EmptySig.Should().ThrowAsync<InvalidPaginationCursorException>();

        // Two independent tokens for the same cursor MUST receive distinct nonces
        var validTok = encoder.Encode("c1");
        var validTok2 = encoder.Encode("c1");
        validTok2.Should().NotBe(validTok);
        (await encoder.DecodeAsync(validTok)).Should().Be("c1");
        (await encoder.DecodeAsync(validTok2)).Should().Be("c1");
        Func<Task> replayAsync = async () => await encoder.DecodeAsync(validTok);
        await replayAsync.Should().ThrowAsync<InvalidPaginationCursorException>();

        // Exact expiry boundary with clockSkewTolerance = 5s:
        // nowSec - 5 == expiresAt should NOT be expired; nowSec - 6 == expiresAt SHOULD expire
        long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var atBoundary = BuildValidTtlTenantWithNonceFrame(key, nowSec - 5, "tenant-a", Guid.NewGuid(), "edge");
        encoder.Decode(atBoundary).Should().Be("edge");
        var pastBoundary = BuildValidTtlTenantWithNonceFrame(key, nowSec - 6, "tenant-a", Guid.NewGuid(), "edge");
        Action actExpired = () => encoder.Decode(pastBoundary);
        actExpired.Should().Throw<ExpiredPaginationCursorException>();

        tamperedCount.Should().Be(35);
        expiredCount.Should().Be(1);
        logger.Received().Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Any<object>(),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    private static string BuildExpiryFrame(byte[] key, byte flags, long expiresAt)
    {
        byte[] frame = new byte[10];
        frame[0] = 0x03;
        frame[1] = flags;
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(2, 8), expiresAt);
        return SignForgedFrame(key, frame);
    }

    private static string BuildTenantTruncatedHeaderFrame(byte[] key)
    {
        long exp = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds();
        byte[] frame = new byte[2 + 8 + 2];
        frame[0] = 0x03;
        frame[1] = 0x01 | 0x02;
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(2, 8), exp);
        return SignForgedFrame(key, frame);
    }

    private static string BuildTenantFrame(byte[] key, byte[] tenantBytes, int declaredLen)
    {
        long exp = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds();
        byte[] frame = new byte[2 + 8 + 4 + tenantBytes.Length];
        frame[0] = 0x03;
        frame[1] = 0x01 | 0x02;
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(2, 8), exp);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(10, 4), declaredLen);
        tenantBytes.CopyTo(frame.AsSpan(14));
        return SignForgedFrame(key, frame);
    }

    private static string BuildTruncatedNonceFrame(byte[] key)
    {
        long exp = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds();
        byte[] frame = new byte[2 + 8 + 8];
        frame[0] = 0x03;
        frame[1] = 0x01 | 0x04;
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(2, 8), exp);
        return SignForgedFrame(key, frame);
    }

    private static string BuildTruncatedCursorLenFrame(byte[] key)
    {
        long exp = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds();
        byte[] frame = new byte[2 + 8 + 2];
        frame[0] = 0x03;
        frame[1] = 0x01;
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(2, 8), exp);
        return SignForgedFrame(key, frame);
    }

    private static string BuildBadCursorLenFrame(byte[] key, int cursorLen)
    {
        long exp = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds();
        byte[] frame = new byte[2 + 8 + 4 + 2];
        frame[0] = 0x03;
        frame[1] = 0x01;
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(2, 8), exp);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(10, 4), cursorLen);
        return SignForgedFrame(key, frame);
    }

    private static string BuildInvalidUtf8CursorFrame(byte[] key)
    {
        long exp = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds();
        byte[] frame = new byte[2 + 8 + 4 + 2];
        frame[0] = 0x03;
        frame[1] = 0x01;
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(2, 8), exp);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(10, 4), 2);
        frame[14] = 0xFF;
        frame[15] = 0xFE;
        return SignForgedFrame(key, frame);
    }

    private static string BuildValidTtlTenantNoNonceFrame(byte[] key, string tenant, string cursor)
    {
        long exp = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds();
        byte[] tBytes = Encoding.UTF8.GetBytes(tenant);
        byte[] cBytes = Encoding.UTF8.GetBytes(cursor);
        byte[] frame = new byte[2 + 8 + 4 + tBytes.Length + 4 + cBytes.Length];
        frame[0] = 0x03;
        frame[1] = 0x01 | 0x02;
        int o = 2;
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(o, 8), exp); o += 8;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(o, 4), tBytes.Length); o += 4;
        tBytes.CopyTo(frame.AsSpan(o)); o += tBytes.Length;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(o, 4), cBytes.Length); o += 4;
        cBytes.CopyTo(frame.AsSpan(o));
        return SignForgedFrame(key, frame);
    }

    private static string BuildValidTtlTenantWithNonceFrame(byte[] key, long exp, string tenant, Guid nonce, string cursor)
    {
        byte[] tBytes = Encoding.UTF8.GetBytes(tenant);
        byte[] cBytes = Encoding.UTF8.GetBytes(cursor);
        byte[] frame = new byte[2 + 8 + 4 + tBytes.Length + 16 + 4 + cBytes.Length];
        frame[0] = 0x03;
        frame[1] = 0x01 | 0x02 | 0x04;
        int o = 2;
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(o, 8), exp); o += 8;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(o, 4), tBytes.Length); o += 4;
        tBytes.CopyTo(frame.AsSpan(o)); o += tBytes.Length;
        nonce.TryWriteBytes(frame.AsSpan(o, 16)); o += 16;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(o, 4), cBytes.Length); o += 4;
        cBytes.CopyTo(frame.AsSpan(o));
        return SignForgedFrame(key, frame);
    }

    [Fact]
    public void PagedList_Map_InterfaceFastPaths_And_ReplayStoreEviction_And_EnumNonFlags()
    {
        // Direct PagedList<T>.Map on non-empty items
        var raw = new PagedList<int>(new[] { 10, 20, 30 }, null, 1, 3);
        var mappedRaw = raw.Map(x => x + 1);
        mappedRaw.Should().Equal(11, 21, 31);

        IPagedList<int> ifaceRaw = raw;
        ifaceRaw.Map(x => x * 2).Should().Equal(20, 40, 60);

        var counted = new CountedPagedList<int>(new[] { 5, 6 }, 10, 1, 2);
        IPagedList<int> ifaceCounted = counted;
        ifaceCounted.Map(x => x + 10).Should().BeOfType<CountedPagedList<int>>()
            .Which.TotalCount.Should().Be(10);

        ICountedPagedList<int> iCounted = counted;
        var lazy = iCounted.LazyMap(x => x * 3);
        lazy.TotalCount.Should().Be(10);
        lazy.Should().Equal(15, 18);

        // Non-[Flags] enum must reject bitwise OR combinations (kills !IsDefined(FlagsAttribute))
        ValueCoercer.TryCoerce("3", typeof(StatusEnum), out _).Should().BeFalse();

        // Filter case-insensitive lookup on inherited non-aliased property (baseallowed)
        var ciExpr = FilterExpression.Build<DerivedFilterEntity>(FilterParameters.From("baseallowed=ci_ok"))!;
        ciExpr.Compile()(new DerivedFilterEntity { BaseAllowed = "ci_ok" }).Should().BeTrue();

        // Replay store capacity FIFO eviction & re-acquire after eviction
        var fifo = new InMemoryCursorReplayStore(2);
        fifo.TryAcquireNonce("k1", TimeSpan.FromMinutes(5)).Should().BeTrue();
        fifo.TryAcquireNonce("k2", TimeSpan.FromMinutes(5)).Should().BeTrue();
        fifo.TryAcquireNonce("k3", TimeSpan.FromMinutes(5)).Should().BeTrue();
        fifo.Count.Should().Be(2);
        fifo.TryAcquireNonce("k1", TimeSpan.FromMinutes(5)).Should().BeTrue(); // k1 was evicted

        // Concurrent Dispose() zeroization & idempotence
        using var disp = new HmacCursorEncoder(SecretKey);
        disp.Dispose();
        disp.Dispose(); // idempotent

        // DecodeAfter<TimeSpan> / DateOnly / TimeOnly / Guid
        var enc = Base64CursorEncoder.Default;
        var pTs = CursorPaginationParameters.Create(after: enc.Encode("01:02:03"));
        pTs.DecodeAfter<TimeSpan>(enc).Should().Be(new TimeSpan(1, 2, 3));
        var pDo = CursorPaginationParameters.Create(after: enc.Encode("2026-03-15"));
        pDo.DecodeAfter<DateOnly>(enc).Should().Be(new DateOnly(2026, 3, 15));
        var pTo = CursorPaginationParameters.Create(after: enc.Encode("14:30:05"));
        pTo.DecodeAfter<TimeOnly>(enc).Should().Be(new TimeOnly(14, 30, 5));
        var g = Guid.NewGuid();
        var pGuid = CursorPaginationParameters.Create(after: enc.Encode(g.ToString()));
        pGuid.DecodeAfter<Guid>(enc).Should().Be(g);

        // Signed [Flags] enums across sbyte/short/int/long (exercises signed bitmask conversion without OverflowException)
        ValueCoercer.TryCoerce(sbyte.MinValue.ToString(CultureInfo.InvariantCulture), typeof(SignedSByteFlags), out var fsb).Should().BeTrue();
        fsb.Should().Be(SignedSByteFlags.Neg);
        ValueCoercer.TryCoerce(short.MinValue.ToString(CultureInfo.InvariantCulture), typeof(SignedShortFlags), out var fsh).Should().BeTrue();
        fsh.Should().Be(SignedShortFlags.Neg);
        ValueCoercer.TryCoerce(int.MinValue.ToString(CultureInfo.InvariantCulture), typeof(SignedIntFlags), out var fi).Should().BeTrue();
        fi.Should().Be(SignedIntFlags.Neg);
        ValueCoercer.TryCoerce(long.MinValue.ToString(CultureInfo.InvariantCulture), typeof(SignedLongFlags), out var fl).Should().BeTrue();
        fl.Should().Be(SignedLongFlags.Neg);
        ValueCoercer.TryCoerce("2", typeof(SignedLongFlags), out _).Should().BeFalse();

        // SortLambdas Clear() and ConcurrentFifoCache.Clear() _count reset
        var sortKey = new PaginationExpressionCache.SortCacheKey(typeof(AltEntity), "Id");
        var sortLambdaBefore = PaginationExpressionCache.SortLambdas.GetOrAdd(sortKey, _ => Expression.Lambda(Expression.Constant(1)));
        PaginationExpressionCache.Clear();
        var sortLambdaAfter = PaginationExpressionCache.SortLambdas.GetOrAdd(sortKey, _ => Expression.Lambda(Expression.Constant(2)));
        ReferenceEquals(sortLambdaBefore, sortLambdaAfter).Should().BeFalse();

        var cache = new ConcurrentFifoCache<string, int>(2);
        cache.GetOrAdd("a", _ => 1);
        cache.GetOrAdd("b", _ => 2);
        cache.Clear();
        cache.GetOrAdd("c", _ => 3).Should().Be(3);
        int cCalls = 0;
        cache.GetOrAdd("c", _ => { cCalls++; return 99; }).Should().Be(3);
        cCalls.Should().Be(0);
    }
}
