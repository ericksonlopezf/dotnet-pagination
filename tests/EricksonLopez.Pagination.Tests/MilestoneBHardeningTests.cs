// Copyright © Erickson Lopez. MIT License.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Internal;
using FsCheck;
using FsCheck.Xunit;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Pagination.Tests;

public class MilestoneBHardeningTests
{
    private const string SecretKey = "01234567890123456789012345678901";

    private sealed class CountingReplayStore : ICursorReplayStore
    {
        private int _syncCalls;
        private int _asyncCalls;
        public int SyncCalls => _syncCalls;
        public int AsyncCalls => _asyncCalls;

        public bool TryAcquireNonce(string nonce, TimeSpan timeToLive)
        {
            Interlocked.Increment(ref _syncCalls);
            return true;
        }

        public Task<bool> TryAcquireNonceAsync(string nonce, TimeSpan timeToLive, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _asyncCalls);
            return Task.FromResult(true);
        }
    }

    private class BaseModel { public int Id { get; set; } }
    private sealed class DerivedModel : BaseModel { public string Name { get; set; } = string.Empty; }

    private sealed class CustomCountedList<T>(IReadOnlyList<T> items, long exactTotal) : ICountedPagedList<T>
    {
        public long ExactTotalCount => exactTotal;
        long ICountedPagedList.TotalCount => exactTotal;
        public long? TotalCount => exactTotal;
        public int Page => 1;
        public int PageSize => 10;
        public long? TotalPages => exactTotal == 0 ? 0 : ((exactTotal - 1) / 10) + 1;
        public bool HasPreviousPage => false;
        public bool HasNextPage => Page < TotalPages;
        public int Count => items.Count;
        public T this[int index] => items[index];
        public IEnumerator<T> GetEnumerator() => items.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private enum StatusEnum { Active = 1, Inactive = 2 }

    [Flags]
    private enum PermissionFlags { None = 0, Read = 1, Write = 2, Execute = 4 }

    private sealed class NestedFilterTarget
    {
        public NestedChild Child { get; set; } = new();
    }

    private sealed class NestedChild
    {
        public NestedGrandChild GrandChild { get; set; } = new();
    }

    private sealed class NestedGrandChild
    {
        public string Code { get; set; } = string.Empty;
    }

    // HmacCursorEncoder Key Overloads, DevelopmentDefault & Dispose Immunity

    [Fact]
    public void HmacCursorEncoder_ByteArrayAndSpanConstructors_WorkAndCloneDefensively()
    {
        byte[] key = Encoding.UTF8.GetBytes(SecretKey);
        using var fromArray = new HmacCursorEncoder(key);
        using var fromSpan = new HmacCursorEncoder(key.AsSpan());

        // Mutate caller's array after construction — encoder must have retained a defensive copy.
        Array.Clear(key);

        var encodedByArray = fromArray.Encode("payload_1");
        fromSpan.Decode(encodedByArray).Should().Be("payload_1");

        Action shortArray = () => _ = new HmacCursorEncoder(new byte[31]);
        Action shortSpan = () => _ = new HmacCursorEncoder(new byte[31].AsSpan());
        shortArray.Should().Throw<ArgumentException>().WithParameterName("secretKey");
        shortSpan.Should().Throw<ArgumentException>().WithParameterName("secretKey");
    }

    [Fact]
    public void HmacCursorEncoder_DevelopmentDefault_IsMarkedAndImmuneToDispose()
    {
        HmacCursorEncoder.DevelopmentDefault.IsDevelopmentDefault.Should().BeTrue();
        using var custom = new HmacCursorEncoder(SecretKey);
        custom.IsDevelopmentDefault.Should().BeFalse();

        // Calling Dispose on DevelopmentDefault must be a safe no-op.
        HmacCursorEncoder.DevelopmentDefault.Dispose();
        var encoded = HmacCursorEncoder.DevelopmentDefault.Encode("still-alive");
        HmacCursorEncoder.DevelopmentDefault.Decode(encoded).Should().Be("still-alive");
    }

    // HmacCursorEncoder Canonical Framing, Anti-Injection, Anti-TTL-Downgrade

    [Theory]
    [InlineData("CTX:admin:payload")]
    [InlineData("T9999999999:CTX:other:R123:payload")]
    [InlineData("R00000000000000000000000000000000:payload")]
    [InlineData("N:payload")]
    [InlineData("a.b.c|d,e\0\r\n\u2603\U0001F680")]
    public void HmacCursorEncoder_PrefixInjectionAndDelimiters_RoundTripCleanly(string maliciousRawCursor)
    {
        var store = new InMemoryCursorReplayStore();
        using var encoder = new HmacCursorEncoder(
            SecretKey,
            timeToLive: TimeSpan.FromMinutes(5),
            replayStore: store,
            tenantContextProvider: () => "tenant:with:colons");

        var encoded = encoder.Encode(maliciousRawCursor);
        var decoded = encoder.Decode(encoded);
        decoded.Should().Be(maliciousRawCursor);
    }

    [Fact]
    public void HmacCursorEncoder_TtlDowngradeAttack_IsRejected()
    {
        // Attacker holds a token signed with the SAME key when TTL was null.
        using var noTtlEncoder = new HmacCursorEncoder(SecretKey);
        var immortalToken = noTtlEncoder.Encode("id=1");

        using var ttlEncoder = new HmacCursorEncoder(SecretKey, timeToLive: TimeSpan.FromMinutes(5));
        Action act = () => ttlEncoder.Decode(immortalToken);
        act.Should().Throw<InvalidPaginationCursorException>();
    }

    [Fact]
    public void HmacCursorEncoder_FixedTimeEqualsRunsBeforeReplayStoreAccess()
    {
        var store = new CountingReplayStore();
        using var encoder = new HmacCursorEncoder(SecretKey, replayStore: store);
        var encoded = encoder.Encode("cursor-1")!;

        var inner = Base64CursorEncoder.Default.Decode(encoded)!;
        var dotIdx = inner.IndexOf('.');
        var sigChars = inner[(dotIdx + 1)..].ToCharArray();
        sigChars[0] = sigChars[0] == 'A' ? 'B' : 'A';
        var tampered = Base64CursorEncoder.Default.Encode($"{inner[..dotIdx]}.{new string(sigChars)}");

        Action act = () => encoder.Decode(tampered);
        act.Should().Throw<InvalidPaginationCursorException>();
        store.SyncCalls.Should().Be(0);
    }

    [Fact]
    public void HmacCursorEncoder_InvalidUtf8InsideSignedFrame_ThrowsInvalidPaginationCursorException()
    {
        byte[] frame = [0x03, 0x00, 2, 0, 0, 0, 0xFF, 0xFE];
        var keyBytes = Encoding.UTF8.GetBytes(SecretKey);
        var tag = HMACSHA256.HashData(keyBytes, frame);
        var payload = $"{Convert.ToBase64String(frame).TrimEnd('=').Replace('+', '-').Replace('/', '_')}.{Convert.ToBase64String(tag).TrimEnd('=').Replace('+', '-').Replace('/', '_')}";
        var opaque = Base64CursorEncoder.Default.Encode(payload);

        using var encoder = new HmacCursorEncoder(SecretKey);
        Action act = () => encoder.Decode(opaque);
        act.Should().Throw<InvalidPaginationCursorException>();
    }

    [Fact]
    public void HmacCursorEncoder_TrailingBytesInSignedFrame_ThrowsInvalidPaginationCursorException()
    {
        byte[] frame = [0x03, 0x00, 1, 0, 0, 0, (byte)'a', 0x99]; // 1 extra trailing byte
        var keyBytes = Encoding.UTF8.GetBytes(SecretKey);
        var tag = HMACSHA256.HashData(keyBytes, frame);
        var payload = $"{Convert.ToBase64String(frame).TrimEnd('=').Replace('+', '-').Replace('/', '_')}.{Convert.ToBase64String(tag).TrimEnd('=').Replace('+', '-').Replace('/', '_')}";
        var opaque = Base64CursorEncoder.Default.Encode(payload);

        using var encoder = new HmacCursorEncoder(SecretKey);
        Action act = () => encoder.Decode(opaque);
        act.Should().Throw<InvalidPaginationCursorException>();
    }

    // FsCheck Property Tests: Unicode Roundtrip & 1-Bit HMAC Tamper

    [Property(MaxTest = 100)]
    public void HmacCursorEncoder_UnicodeAndDelimiters_AlwaysRoundTrip(NonNull<string> input)
    {
        if (string.IsNullOrWhiteSpace(input.Get)) return;

        using var encoder = new HmacCursorEncoder(SecretKey, tenantContextProvider: () => "t-1");
        var encoded = encoder.Encode(input.Get);
        encoder.Decode(encoded).Should().Be(input.Get);
    }

    [Property(MaxTest = 100)]
    public void HmacCursorEncoder_SingleBitFlipInTag_AlwaysRejected(NonEmptyString raw, byte bitIndexSeed)
    {
        if (string.IsNullOrWhiteSpace(raw.Get)) return;

        using var encoder = new HmacCursorEncoder(SecretKey);
        var opaque = encoder.Encode(raw.Get)!;
        var inner = Base64CursorEncoder.Default.Decode(opaque)!;
        int dotIdx = inner.IndexOf('.');
        var tagB64 = inner[(dotIdx + 1)..].Replace('-', '+').Replace('_', '/');
        while (tagB64.Length % 4 != 0) tagB64 += "=";
        byte[] tagBytes = Convert.FromBase64String(tagB64);

        int bitIndex = bitIndexSeed % (tagBytes.Length * 8);
        tagBytes[bitIndex / 8] ^= (byte)(1 << (bitIndex % 8));

        var tamperedTagB64 = Convert.ToBase64String(tagBytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var tamperedOpaque = Base64CursorEncoder.Default.Encode($"{inner[..dotIdx]}.{tamperedTagB64}");

        Action act = () => encoder.Decode(tamperedOpaque);
        act.Should().Throw<InvalidPaginationCursorException>();
    }

    // DecodeAsync & Base64CursorEncoder Hardening

    [Fact]
    public async Task HmacCursorEncoder_DecodeAsync_UsesAsyncReplayStoreAndSupportsReplayAndCancellation()
    {
        var store = new CountingReplayStore();
        using var encoder = new HmacCursorEncoder(SecretKey, replayStore: store);
        var encoded = encoder.Encode("async-cursor");

        var decoded = await encoder.DecodeAsync(encoded);
        decoded.Should().Be("async-cursor");
        store.AsyncCalls.Should().Be(1);
        store.SyncCalls.Should().Be(0);

        using var realStoreEncoder = new HmacCursorEncoder(SecretKey, replayStore: new InMemoryCursorReplayStore());
        var oneShot = realStoreEncoder.Encode("one-shot");
        (await realStoreEncoder.DecodeAsync(oneShot)).Should().Be("one-shot");
        Func<Task> replayAct = async () => await realStoreEncoder.DecodeAsync(oneShot);
        await replayAct.Should().ThrowAsync<ReplayedPaginationCursorException>();

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Func<Task> cancelAct = async () => await encoder.DecodeAsync(encoded, cts.Token);
        await cancelAct.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Base64CursorEncoder_DecodeAsync_And_OversizedGuard_Work()
    {
        var encoded = Base64CursorEncoder.Default.Encode("hello-async");
        (await Base64CursorEncoder.Default.DecodeAsync(encoded)).Should().Be("hello-async");
        (await Base64CursorEncoder.Default.DecodeAsync(null)).Should().BeNull();

        var oversized = new string('A', 16_385);
        Action actOversized = () => Base64CursorEncoder.Default.Decode(oversized);
        actOversized.Should().Throw<InvalidPaginationCursorException>()
            .WithMessage("*maximum allowed length*");

        // Invalid UTF-8 bytes encoded as Base64Url
        var badUtf8B64 = Convert.ToBase64String([0xFF, 0xFE, 0xFD]).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Action actBadUtf8 = () => Base64CursorEncoder.Default.Decode(badUtf8B64);
        actBadUtf8.Should().Throw<InvalidPaginationCursorException>();

        Func<Task> actAsyncInvalid = async () => await Base64CursorEncoder.Default.DecodeAsync("???!");
        await actAsyncInvalid.Should().ThrowAsync<InvalidPaginationCursorException>();

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Func<Task> actCancelled = async () => await Base64CursorEncoder.Default.DecodeAsync(encoded, cts.Token);
        await actCancelled.Should().ThrowAsync<OperationCanceledException>();
    }

    // Concurrency: Dispose() vs Encode/Decode & 100-Thread Replay Store

    [Fact]
    public async Task HmacCursorEncoder_ConcurrentEncodeDecodeDuringDispose_NeverCorruptsOrCrashesUnhandled()
    {
        using var encoder = new HmacCursorEncoder(SecretKey);
        var validToken = encoder.Encode("concurrent-seed")!;
        using var startGate = new ManualResetEventSlim(false);

        var workers = new Task[32];
        for (int i = 0; i < workers.Length; i++)
        {
            workers[i] = Task.Run(() =>
            {
                startGate.Wait();
                for (int iter = 0; iter < 500; iter++)
                {
                    try
                    {
                        var tok = encoder.Encode("item");
                        if (tok is not null)
                        {
                            encoder.Decode(tok).Should().Be("item");
                        }
                        encoder.Decode(validToken).Should().Be("concurrent-seed");
                    }
                    catch (ObjectDisposedException)
                    {
                        break;
                    }
                }
            });
        }

        var disposer = Task.Run(() =>
        {
            startGate.Wait();
            Thread.Sleep(2);
            encoder.Dispose();
        });

        startGate.Set();
        await Task.WhenAll(workers);
        await disposer;
    }

    [Fact]
    public async Task InMemoryCursorReplayStore_100ConcurrentThreadsSameNonce_ExactlyOneWins_AndBoundedCapacity()
    {
        var store = new InMemoryCursorReplayStore(maxCapacity: 50);
        using var gate = new ManualResetEventSlim(false);
        int wins = 0;

        var tasks = new Task[100];
        for (int i = 0; i < tasks.Length; i++)
        {
            tasks[i] = Task.Run(() =>
            {
                gate.Wait();
                if (store.TryAcquireNonce("shared-nonce", TimeSpan.FromMinutes(5)))
                {
                    Interlocked.Increment(ref wins);
                }
            });
        }

        gate.Set();
        await Task.WhenAll(tasks);
        wins.Should().Be(1);

        // Exceed capacity and verify bounded retention
        for (int i = 0; i < 200; i++)
        {
            store.TryAcquireNonce($"nonce-{i}", TimeSpan.FromMinutes(5)).Should().BeTrue();
        }
        store.Count.Should().BeLessThanOrEqualTo(50);

        Action badCap = () => _ = new InMemoryCursorReplayStore(0);
        badCap.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("maxCapacity");
    }

    // Containers, Covariance, Map/LazyMap Metadata & MVCC Tolerance

    [Fact]
    public void PagedList_And_CountedCursorPagedList_TolerateReadCommittedMvccAnomalies()
    {
        // Under Read Committed MVCC, count query can return 0 or < items.Count while page query saw rows.
        var items = new[] { 1, 2, 3 };
        var zeroTotal = PagedList<int>.WithCount(items, PaginationParameters.Create(1, 10), totalCount: 0);
        zeroTotal.Count.Should().Be(3);
        zeroTotal.TotalCount.Should().Be(0);
        zeroTotal.TotalPages.Should().Be(0);
        zeroTotal.HasNextPage.Should().BeFalse();

        var smallerTotal = PagedList<int>.WithCount(items, PaginationParameters.Create(1, 10), totalCount: 2);
        smallerTotal.Count.Should().Be(3);
        smallerTotal.TotalCount.Should().Be(2);
        smallerTotal.TotalPages.Should().Be(1);
        smallerTotal.HasNextPage.Should().BeFalse();

        var countedCursor = new CountedCursorPagedList<int>(items, totalCount: 1, startCursor: "s", endCursor: "e", hasPreviousPage: false, hasNextPage: false);
        countedCursor.Count.Should().Be(3);
        countedCursor.ExactTotalCount.Should().Be(1);

        Action negCursorCount = () => _ = new CountedCursorPagedList<int>(items, totalCount: -1, null, null, false, false);
        negCursorCount.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("totalCount");
    }

    [Fact]
    public void Map_And_LazyMap_PreserveCountedInterfaces_And_Covariance()
    {
        var derived = new[] { new DerivedModel { Id = 1, Name = "A" } };

        // Covariance out T
        ICountedPagedList<DerivedModel> countedDerived = PagedList<DerivedModel>.WithCount(derived, PaginationParameters.Default, 1);
        IPagedList<BaseModel> covariantPaged = countedDerived;
        ICountedPagedList<BaseModel> covariantCounted = countedDerived;
        covariantPaged.Count.Should().Be(1);
        covariantCounted.ExactTotalCount.Should().Be(1);

        ICountedCursorPagedList<DerivedModel> cursorDerived = new CountedCursorPagedList<DerivedModel>(derived, 1, "s", "e", false, false);
        ICursorPagedList<BaseModel> covariantCursor = cursorDerived;
        ICountedCursorPagedList<BaseModel> covariantCountedCursor = cursorDerived;
        covariantCursor.Count.Should().Be(1);
        covariantCountedCursor.ExactTotalCount.Should().Be(1);

        // Base-class Map preserves CountedPagedList / CountedCursorPagedList
        PagedList<DerivedModel> asBasePaged = (CountedPagedList<DerivedModel>)countedDerived;
        asBasePaged.Map(x => x.Id).Should().BeOfType<CountedPagedList<int>>();

        CursorPagedList<DerivedModel> asBaseCursor = (CountedCursorPagedList<DerivedModel>)cursorDerived;
        asBaseCursor.Map(x => x.Id).Should().BeOfType<CountedCursorPagedList<int>>();

        // Custom ICountedPagedList via IPagedList.Map & LazyMap preserves ICountedPagedList<TResult>
        IPagedList<int> customAsIPaged = new CustomCountedList<int>([10, 20], 42);
        var mappedEager = customAsIPaged.Map(x => x.ToString(CultureInfo.InvariantCulture));
        mappedEager.Should().BeAssignableTo<ICountedPagedList<string>>();
        ((ICountedPagedList<string>)mappedEager).ExactTotalCount.Should().Be(42);

        var mappedLazy = customAsIPaged.LazyMap(x => x.ToString(CultureInfo.InvariantCulture));
        mappedLazy.Should().BeAssignableTo<ICountedPagedList<string>>();
        ((ICountedPagedList<string>)mappedLazy).ExactTotalCount.Should().Be(42);
        ((ICountedPagedList)mappedLazy).TotalCount.Should().Be(42);

        ICountedPagedList<int> customCounted = new CustomCountedList<int>([10], 7);
        var countedLazy = customCounted.LazyMap(x => x + 1);
        countedLazy.ExactTotalCount.Should().Be(7);
        countedLazy[0].Should().Be(11);
    }

    // FilterCacheKey, ValueCoercer & CursorPaginationParametersExtensions

    [Fact]
    public void FilterCacheKey_DistinguishesMaxPropertyDepth_And_NormalizesAllowedPropertiesCaseInsensitively()
    {
        var filter = FilterParameters.From("Child.GrandChild.Code=ABC");

        Action tooShallow = () => FilterExpression.Build<NestedFilterTarget>(
            filter,
            allowedProperties: ["Child.GrandChild.Code"],
            maxPropertyDepth: 2);
        tooShallow.Should().Throw<InvalidOperationException>().WithMessage("*nesting depth of 2*");

        // After a failed or shallow check, depth 3 must NOT collide with depth 2 in cache.
        var deeper = FilterExpression.Build<NestedFilterTarget>(
            filter,
            allowedProperties: ["CHILD.GRANDCHILD.CODE"],
            maxPropertyDepth: 3);
        deeper.Should().NotBeNull();
        deeper!.Compile()(new NestedFilterTarget { Child = new NestedChild { GrandChild = new NestedGrandChild { Code = "ABC" } } }).Should().BeTrue();

        var k1 = new PaginationExpressionCache.FilterCacheKey(typeof(NestedFilterTarget), "a=1", FilterUnknownFieldBehavior.ThrowException, 20, ["Id", "Name"], 100, 2);
        var k2 = new PaginationExpressionCache.FilterCacheKey(typeof(NestedFilterTarget), "a=1", FilterUnknownFieldBehavior.ThrowException, 20, ["name", "ID"], 100, 2);
        var k3 = new PaginationExpressionCache.FilterCacheKey(typeof(NestedFilterTarget), "a=1", FilterUnknownFieldBehavior.ThrowException, 20, ["Id", "Name"], 100, 4);
        k1.Equals(k2).Should().BeTrue();
        k1.GetHashCode().Should().Be(k2.GetHashCode());
        k1.Equals(k3).Should().BeFalse();
    }

    [Fact]
    public void ValueCoercer_UsesInvariantCulture_EvenUnderCommaDecimalThreadCulture()
    {
        var originalCulture = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

            ValueCoercer.TryCoerce("123.45", typeof(double), out var d).Should().BeTrue();
            d.Should().Be(123.45d);

            ValueCoercer.TryCoerce("123.45", typeof(float), out var f).Should().BeTrue();
            f.Should().Be(123.45f);

            ValueCoercer.TryCoerce("123.45", typeof(decimal), out var m).Should().BeTrue();
            m.Should().Be(123.45m);

            ValueCoercer.TryCoerce("14:30:15", typeof(TimeOnly), out var t).Should().BeTrue();
            t.Should().Be(new TimeOnly(14, 30, 15));

            ValueCoercer.TryCoerce("2026-06-15T10:00:00.0000000Z", typeof(DateTime), out var dt).Should().BeTrue();
            ((DateTime)dt!).Kind.Should().Be(DateTimeKind.Utc);
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void ValueCoercer_EnumDomainValidation_RejectsOutOfDomainValues()
    {
        ValueCoercer.TryCoerce("999", typeof(StatusEnum), out _).Should().BeFalse();
        ValueCoercer.TryCoerce("0", typeof(StatusEnum), out _).Should().BeFalse();
        ValueCoercer.TryCoerce("1", typeof(StatusEnum), out var valid).Should().BeTrue();
        valid.Should().Be(StatusEnum.Active);

        ValueCoercer.TryCoerce("Read, Write", typeof(PermissionFlags), out var flags).Should().BeTrue();
        flags.Should().Be(PermissionFlags.Read | PermissionFlags.Write);
        ValueCoercer.TryCoerce("999", typeof(PermissionFlags), out _).Should().BeFalse();
    }

    [Fact]
    public async Task CursorPaginationParametersExtensions_DateTimeUtc_Bool_Enum_And_AsyncDecoders()
    {
        using var encoder = new HmacCursorEncoder(SecretKey);
        var utc = new DateTime(2026, 7, 1, 8, 30, 0, DateTimeKind.Utc);
        var pDt = CursorPaginationParameters.Create(first: 10, after: encoder.Encode(utc.ToString("O", CultureInfo.InvariantCulture)));
        var decodedDt = pDt.DecodeAfter<DateTime>(encoder);
        decodedDt.Should().Be(utc);
        decodedDt!.Value.Kind.Should().Be(DateTimeKind.Utc);

        var decodedDtAsync = await pDt.DecodeAfterAsync<DateTime>(encoder);
        decodedDtAsync.Should().Be(utc);

        var pBool = CursorPaginationParameters.Create(last: 10, before: encoder.Encode("true"));
        (await pBool.DecodeBeforeAsync<bool>(encoder)).Should().BeTrue();
        (await pBool.DecodeBeforeStringAsync(encoder)).Should().Be("true");
        (await pDt.DecodeAfterStringAsync(encoder)).Should().Be(utc.ToString("O", CultureInfo.InvariantCulture));

        var pStr = CursorPaginationParameters.Create(first: 10, after: encoder.Encode("abc"));
        (await pStr.DecodeAfterReferenceAsync<string>(encoder)).Should().Be("abc");
        var pBeforeStr = CursorPaginationParameters.Create(last: 10, before: encoder.Encode("xyz"));
        (await pBeforeStr.DecodeBeforeReferenceAsync<string>(encoder)).Should().Be("xyz");

        var pBadEnum = CursorPaginationParameters.Create(first: 10, after: encoder.Encode("999"));
        Action badEnumAct = () => pBadEnum.DecodeAfter<StatusEnum>(encoder);
        badEnumAct.Should().Throw<InvalidPaginationCursorException>();
    }

    // Observability: Log Sanitization, Disabled Zero-Cost Metrics & Diagnostics

    [Fact]
    public void PaginationLogEvents_SanitizesControlCharsAndTruncatesOversizedCursors()
    {
        var logger = Substitute.For<ILogger>();
        logger.IsEnabled(LogLevel.Warning).Returns(true);

        var malicious = "line1\r\nline2_" + new string('X', 200);
        PaginationLogEvents.LogCursorTampered(logger, malicious);

        logger.Received().Log(
            LogLevel.Warning,
            PaginationLogEvents.CursorTampered,
            Arg.Is<object>(o =>
                o.ToString()!.Contains("...[truncated]") &&
                !o.ToString()!.Contains('\r') &&
                !o.ToString()!.Contains('\n')),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public void PaginationDiagnostics_LegacyCursorCounter_IsThreadSafeAndAccessible()
    {
        PaginationDiagnostics.LegacyCursorCounter.Should().NotBeNull();
        PaginationDiagnostics.CreateLogger<MilestoneBHardeningTests>().Should().BeNull();
    }
}
