// Copyright © Erickson Lopez. MIT License.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Linq.Expressions;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Internal;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Pagination.Tests;

[Collection("PaginationMetricsCollection")]
public class CoreStrykerPass2Tests
{
    private const string SecretKey = "01234567890123456789012345678901";

    private enum CaseStatusEnum { Active = 1, Inactive = 2 }

    private sealed class NestedChild
    {
        [Filterable]
        public string SafeChild { get; set; } = string.Empty;
        public string SecretChild { get; set; } = string.Empty;
    }

    private class InheritedBase
    {
        [Filterable(Name = "ov_alias")]
        public virtual string OverrideProp { get; set; } = string.Empty;
    }

    private sealed class InheritedDerived : InheritedBase
    {
        // Intentionally overrides without re-declaring [Filterable] so inherit:true vs false is observable.
        public override string OverrideProp { get; set; } = string.Empty;

        [Filterable]
        public NestedChild Child { get; set; } = new();

        public string UnmarkedProp { get; set; } = string.Empty;
    }

    private sealed class PureOverrideDerived : InheritedBase
    {
        public override string OverrideProp { get; set; } = string.Empty;
        public string Secret { get; set; } = string.Empty;
    }

    private sealed class OuterOverrideNestedEntity
    {
        [Filterable]
        public PureOverrideDerived Nested { get; set; } = new();
    }

    private sealed class CaseSensitiveDualEntity
    {
#pragma warning disable IDE1006 // Naming Styles - intentional dual-case test fixture
        public string Foo { get; set; } = string.Empty;
        public string foo { get; set; } = string.Empty;
#pragma warning restore IDE1006
    }

    private sealed class DuplicateAliasEntity
    {
        [Filterable(Name = "dup")]
        public string First { get; set; } = string.Empty;

        [Filterable(Name = "dup")]
        public string Second { get; set; } = string.Empty;
    }

    private sealed class CountingLogger : ILogger
    {
        public int WarningCount { get; private set; }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                WarningCount++;
            }
        }
    }

    private static string EncodeBase64Url(ReadOnlySpan<byte> data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string WrapSignedFrame(byte[] key, byte[] frame)
    {
        byte[] tag = HMACSHA256.HashData(key, frame);
        return Base64CursorEncoder.Default.Encode(EncodeBase64Url(frame) + "." + EncodeBase64Url(tag))!;
    }

    [Fact]
    public void Base64CursorEncoder_PreviewTruncationBoundaries()
    {
        var invalidOversized = new string('!', 16_385);
        Action aOver = () => Base64CursorEncoder.Default.Decode(invalidOversized);
        aOver.Should().Throw<InvalidPaginationCursorException>()
            .Which.OpaqueCursor!.Should().EndWith("...").And.HaveLength(259);
    }

    [Fact]
    public void CursorPaginationParametersExtensions_EnumIgnoreCase_And_FormatError()
    {
        var enc = Base64CursorEncoder.Default;

        var pLower = CursorPaginationParameters.Create(after: enc.Encode("active"));
        pLower.DecodeAfter<CaseStatusEnum>(enc).Should().Be(CaseStatusEnum.Active);

        var pInvalid = CursorPaginationParameters.Create(after: enc.Encode("unknown_enum_member"));
        Action actInvalid = () => pInvalid.DecodeAfter<CaseStatusEnum>(enc);
        var ex = actInvalid.Should().Throw<InvalidPaginationCursorException>().Which;
        ex.InnerException.Should().BeOfType<FormatException>();
        ex.InnerException!.Message.Should().Contain("is not a valid");

        // NumberStyles.Float must reject thousands separator rather than falling back to Convert.ChangeType
        var pThousands = CursorPaginationParameters.Create(after: enc.Encode("1,000"));
        Action actDoubleThousands = () => pThousands.DecodeAfter<double>(enc);
        actDoubleThousands.Should().Throw<InvalidPaginationCursorException>();
        Action actFloatThousands = () => pThousands.DecodeAfter<float>(enc);
        actFloatThousands.Should().Throw<InvalidPaginationCursorException>();
    }

    [Fact]
    public void ExpressionCache_Clear_EmptiesCompareToMethodsDictionary()
    {
        _ = PaginationExpressionCache.GetCompareToMethod<int>();
        var field = typeof(PaginationExpressionCache).GetField("_compareToMethods", BindingFlags.Static | BindingFlags.NonPublic)!;
        var dict = (System.Collections.IDictionary)field.GetValue(null)!;
        dict.Count.Should().BeGreaterThan(0);

        PaginationExpressionCache.Clear();
        dict.Count.Should().Be(0);
    }

    [Fact]
    public void FilterPredicateBuilder_Inheritance_ExactCase_DuplicateBreak_NestedDepth_And_ClearCache()
    {
        PaginationExpressionCache.Clear();

        // 1. Overridden virtual property with [Filterable(Name = "ov_alias")] on base inherits properly via Attribute.IsDefined/GetCustomAttribute
        var ovAliasExpr = FilterExpression.Build<InheritedDerived>(FilterParameters.From("ov_alias=yes"))!;
        ovAliasExpr.Compile()(new InheritedDerived { OverrideProp = "yes" }).Should().BeTrue();

        var ovPropExpr = FilterExpression.Build<InheritedDerived>(FilterParameters.From("OverrideProp=yes"))!;
        ovPropExpr.Compile()(new InheritedDerived { OverrideProp = "yes" }).Should().BeTrue();

        Action unmarkedAct = () => FilterExpression.Build<InheritedDerived>(FilterParameters.From("UnmarkedProp=no"));
        unmarkedAct.Should().Throw<ArgumentException>().WithMessage("*[Filterable]*");

        // Pure overridden [Filterable] on root and nested entity (kills L54, L103, L117 inherit:true -> false)
        var pureOv = FilterExpression.Build<PureOverrideDerived>(FilterParameters.From("ov_alias=ok"))!;
        pureOv.Compile()(new PureOverrideDerived { OverrideProp = "ok" }).Should().BeTrue();
        Action pureSecret = () => FilterExpression.Build<PureOverrideDerived>(FilterParameters.From("Secret=no"));
        pureSecret.Should().Throw<ArgumentException>().WithMessage("*[Filterable]*");

        Action nestedOvSecret = () => FilterExpression.Build<OuterOverrideNestedEntity>(FilterParameters.From("Nested.Secret=no"));
        nestedOvSecret.Should().Throw<ArgumentException>().WithMessage("*[Filterable]*");

        // 2. Nested child with [Filterable] must reject non-[Filterable] sibling property (kills L116, L117)
        var nestedSafe = FilterExpression.Build<InheritedDerived>(FilterParameters.From("Child.SafeChild=ok"))!;
        nestedSafe.Compile()(new InheritedDerived { Child = new NestedChild { SafeChild = "ok" } }).Should().BeTrue();

        Action nestedSecret = () => FilterExpression.Build<InheritedDerived>(FilterParameters.From("Child.SecretChild=no"));
        nestedSecret.Should().Throw<ArgumentException>().WithMessage("*[Filterable]*");

        // 3. Exact-case lookup must succeed before IgnoreCase fallback (kills L77 BindingFlags.Public & Instance)
        var dualExpr = FilterExpression.Build<CaseSensitiveDualEntity>(FilterParameters.From("Foo=exact"))!;
        dualExpr.Compile()(new CaseSensitiveDualEntity { Foo = "exact", foo = "lower" }).Should().BeTrue();

        // 4. Duplicate alias break; stops at First rather than overwriting with Second (kills L96)
        var dupExpr = FilterExpression.Build<DuplicateAliasEntity>(FilterParameters.From("dup=hit"))!;
        dupExpr.Compile()(new DuplicateAliasEntity { First = "hit", Second = "miss" }).Should().BeTrue();

        // 5. ClearCache clears _filterableTypeCache (kills L25)
        var cacheField = typeof(FilterPredicateBuilder).GetField("_filterableTypeCache", BindingFlags.Static | BindingFlags.NonPublic)!;
        var typeCache = (System.Collections.IDictionary)cacheField.GetValue(null)!;
        typeCache.Count.Should().BeGreaterThan(0);
        FilterPredicateBuilder.ClearCache(null);
        typeCache.Count.Should().Be(0);
    }

    [Fact]
    public async Task HmacCursorEncoder_Constructors_Cancellation_MacBypass_DisposeZeroMemory_And_ExactObservability()
    {
        // Constructor short-key exact messages (kills L210, L219)
        Action shortArr = () => _ = new HmacCursorEncoder(new byte[16]);
        shortArr.Should().Throw<ArgumentException>().WithMessage("*at least 32 bytes (256 bits)*");

        Action shortSpan = () => _ = new HmacCursorEncoder(new byte[16].AsSpan());
        shortSpan.Should().Throw<ArgumentException>().WithMessage("*at least 32 bytes (256 bits)*");

        byte[] key = Encoding.UTF8.GetBytes(SecretKey);

        // Minimal short cursor with replayStore ONLY (no TTL, no tenant) kills L243 (false ? 16 : 0)
        using (var replayOnly = new HmacCursorEncoder(key, replayStore: new InMemoryCursorReplayStore()))
        {
            var shortTok = replayOnly.Encode("a");
            replayOnly.Decode(shortTok).Should().Be("a");
        }

        // Reflection check that Dispose() actually calls ZeroMemory on _key (kills L739, L748, L750)
        var disposableEnc = new HmacCursorEncoder(key);
        var keyField = typeof(HmacCursorEncoder).GetField("_key", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var internalKeyRef = (byte[])keyField.GetValue(disposableEnc)!;
        internalKeyRef.Should().Equal(key);
        disposableEnc.Dispose();
        internalKeyRef.Should().AllBeEquivalentTo((byte)0);
        disposableEnc.Dispose();

        // DecodeAsync cancellation (kills L344)
        using var cancelEnc = new HmacCursorEncoder(key);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Func<Task> actCanceled = async () => await cancelEnc.DecodeAsync("abc", cts.Token);
        await actCanceled.Should().ThrowAsync<OperationCanceledException>();

        // MAC bypass attempt: valid frame + valid 32-byte dummy Base64Url signature of all zeros (kills L414)
        var validWithA = cancelEnc.Encode("payload_secret");
        var decodedOuter = Base64CursorEncoder.Default.Decode(validWithA)!;
        var frameOnly = decodedOuter[..decodedOuter.IndexOf('.')];
        var zeroSig = EncodeBase64Url(new byte[32]);
        var forgedZeroMac = Base64CursorEncoder.Default.Encode($"{frameOnly}.{zeroSig}")!;
        Action actForgedMac = () => cancelEnc.Decode(forgedZeroMac);
        actForgedMac.Should().Throw<InvalidPaginationCursorException>().WithMessage("*signature is invalid*");

        // Exact valid boundary frames (kills L439 <=6, L466 <=8, L476 >=Max, L497 <=4, L506 <=tenantLen, L529 <=16, L540 <=4, L549 <=0)
        cancelEnc.Decode(WrapSignedFrame(key, new byte[] { 0x03, 0x00, 0, 0, 0, 0 })).Should().BeEmpty();
        // Wrong frame version with length == 6 and valid empty cursor payload kills L439 (&& vs ||)
        Action wrongVer6 = () => cancelEnc.Decode(WrapSignedFrame(key, new byte[] { 0x02, 0x00, 0, 0, 0, 0 }));
        wrongVer6.Should().Throw<InvalidPaginationCursorException>();

        using (var maxExpEnc = new HmacCursorEncoder(key, timeToLive: TimeSpan.FromMinutes(1)))
        {
            byte[] maxFrame = new byte[2 + 8 + 4];
            maxFrame[0] = 0x03;
            maxFrame[1] = 0x01;
            BinaryPrimitives.WriteInt64LittleEndian(maxFrame.AsSpan(2, 8), DateTimeOffset.MaxValue.ToUnixTimeSeconds());
            maxExpEnc.Decode(WrapSignedFrame(key, maxFrame)).Should().BeEmpty();

            // Exact MinUnixTimeSeconds boundary must throw ExpiredPaginationCursorException, NOT tampered (kills L476 <= Min)
            byte[] minExactFrame = new byte[2 + 8 + 4];
            minExactFrame[0] = 0x03;
            minExactFrame[1] = 0x01;
            BinaryPrimitives.WriteInt64LittleEndian(minExactFrame.AsSpan(2, 8), DateTimeOffset.MinValue.ToUnixTimeSeconds());
            Action actMinExact = () => maxExpEnc.Decode(WrapSignedFrame(key, minExactFrame));
            actMinExact.Should().ThrowExactly<ExpiredPaginationCursorException>();
        }

        using (var minTenantEnc = new HmacCursorEncoder(key, tenantContextProvider: () => "t"))
        {
            byte[] tFrame = new byte[2 + 4 + 1 + 4];
            tFrame[0] = 0x03;
            tFrame[1] = 0x02;
            BinaryPrimitives.WriteInt32LittleEndian(tFrame.AsSpan(2, 4), 1);
            tFrame[6] = (byte)'t';
            minTenantEnc.Decode(WrapSignedFrame(key, tFrame)).Should().BeEmpty();
        }

        using (var minNonceEnc = new HmacCursorEncoder(key, replayStore: new InMemoryCursorReplayStore()))
        {
            byte[] nFrame = new byte[2 + 16 + 4];
            nFrame[0] = 0x03;
            nFrame[1] = 0x04;
            Guid.NewGuid().TryWriteBytes(nFrame.AsSpan(2, 16));
            minNonceEnc.Decode(WrapSignedFrame(key, nFrame)).Should().BeEmpty();
        }

        // Strict per-case observability & metrics verification (kills all LogCursorTampered, LogCursorReplayed, RecordCursorError mutants)
        var logger = new CountingLogger();
        int tamperedCount = 0, replayedCount = 0, mismatchCount = 0;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (inst, l) =>
        {
            if (inst.Meter.Name == PaginationMetrics.MeterName && inst.Name == "pagination.cursor.errors")
                l.EnableMeasurementEvents(inst);
        };
        listener.SetMeasurementEventCallback<long>((_, v, tags, _) =>
        {
            foreach (var t in tags)
            {
                if (t.Key != "error.type") continue;
                if (Equals(t.Value, "tampered")) tamperedCount += (int)v;
                else if (Equals(t.Value, "replayed")) replayedCount += (int)v;
                else if (Equals(t.Value, "tenant_mismatch")) mismatchCount += (int)v;
            }
        });
        listener.Start();

        var store = new InMemoryCursorReplayStore();
        using var strictEnc = new HmacCursorEncoder(
            key,
            timeToLive: TimeSpan.FromMinutes(10),
            replayStore: store,
            logger: logger,
            tenantContextProvider: () => "tenant-x");

        // Replay metrics & logs on BOTH Decode and DecodeAsync (kills L328, L360, L361, L362)
        var rTok1 = strictEnc.Encode("r1");
        strictEnc.Decode(rTok1).Should().Be("r1");
        int prevWarn = logger.WarningCount;
        int prevRep = replayedCount;
        Action actSyncRep = () => strictEnc.Decode(rTok1);
        actSyncRep.Should().Throw<ReplayedPaginationCursorException>().WithMessage("*already been consumed*");
        replayedCount.Should().Be(prevRep + 1);
        logger.WarningCount.Should().Be(prevWarn + 1);

        var rTok2 = strictEnc.Encode("r2");
        (await strictEnc.DecodeAsync(rTok2)).Should().Be("r2");
        prevWarn = logger.WarningCount;
        prevRep = replayedCount;
        Func<Task> actAsyncRep = async () => await strictEnc.DecodeAsync(rTok2);
        (await actAsyncRep.Should().ThrowAsync<ReplayedPaginationCursorException>()).WithMessage("*already been consumed*");
        replayedCount.Should().Be(prevRep + 1);
        logger.WarningCount.Should().Be(prevWarn + 1);

        // Tenant mismatch branches (kills L587, L588, L597, L605, L606)
        using var noTenantEnc = new HmacCursorEncoder(key, timeToLive: TimeSpan.FromMinutes(10), replayStore: store, logger: logger);
        using var otherTenantEnc = new HmacCursorEncoder(key, timeToLive: TimeSpan.FromMinutes(10), replayStore: store, logger: logger, tenantContextProvider: () => "tenant-y");

        // Missing tenant in frame when strictEnc requires tenant-x
        var noTenantTok = noTenantEnc.Encode("x");
        int prevMismatch = mismatchCount; prevWarn = logger.WarningCount;
        Action tm1 = () => strictEnc.Decode(noTenantTok);
        tm1.Should().Throw<InvalidPaginationCursorException>();
        mismatchCount.Should().Be(prevMismatch + 1);
        logger.WarningCount.Should().Be(prevWarn + 1);

        // Wrong tenant (tenant-y vs tenant-x)
        var otherTenantTok = otherTenantEnc.Encode("x");
        prevMismatch = mismatchCount; prevWarn = logger.WarningCount;
        Action tm2 = () => strictEnc.Decode(otherTenantTok);
        tm2.Should().Throw<InvalidPaginationCursorException>();
        mismatchCount.Should().Be(prevMismatch + 1);
        logger.WarningCount.Should().Be(prevWarn + 1);

        // Frame has tenant-y when noTenantEnc has no tenantContextProvider
        var otherTenantTok2 = otherTenantEnc.Encode("y");
        prevMismatch = mismatchCount; prevWarn = logger.WarningCount;
        Action tm3 = () => noTenantEnc.Decode(otherTenantTok2);
        tm3.Should().Throw<InvalidPaginationCursorException>();
        mismatchCount.Should().Be(prevMismatch + 1);
        logger.WarningCount.Should().Be(prevWarn + 1);

        // Assert EXACT +1 tampered & +1 warning per malformed frame branch
        foreach (var bad in GetAllMalformedSignedFrames(key))
        {
            int tBefore = tamperedCount;
            int wBefore = logger.WarningCount;
            Action a = () => strictEnc.Decode(bad);
            a.Should().Throw<InvalidPaginationCursorException>();
            tamperedCount.Should().Be(tBefore + 1);
            logger.WarningCount.Should().Be(wBefore + 1);
        }

        // Exact input length > 8192 & dot format errors
        foreach (var bad in new[]
        {
            new string('A', 8193),
            Base64CursorEncoder.Default.Encode(".AAAA")!,
            Base64CursorEncoder.Default.Encode("a.b.c")!
        })
        {
            int tBefore = tamperedCount;
            int wBefore = logger.WarningCount;
            Action a = () => strictEnc.Decode(bad);
            var assertion = a.Should().Throw<InvalidPaginationCursorException>();
            if (bad.Length <= 8192)
            {
                assertion.WithMessage("*not signed correctly*");
            }
            tamperedCount.Should().Be(tBefore + 1);
            logger.WarningCount.Should().Be(wBefore + 1);
        }
    }

    private static IEnumerable<string> GetAllMalformedSignedFrames(byte[] key)
    {
        yield return WrapSignedFrame(key, new byte[] { 0x03, 0x00, 0, 0, 0 });
        yield return WrapSignedFrame(key, new byte[] { 0x02, 0x01, 0, 0, 0, 0, 0, 0 });
        yield return WrapSignedFrame(key, new byte[] { 0x03, 0x81, 0, 0, 0, 0 });
        using (var noTtlSameTenant = new HmacCursorEncoder(key, tenantContextProvider: () => "tenant-x"))
        {
            yield return noTtlSameTenant.Encode("ttl-downgrade")!;
        }
        yield return WrapSignedFrame(key, new byte[] { 0x03, 0x01, 0, 0, 0, 0 });

        var minBad = new byte[10]; minBad[0] = 0x03; minBad[1] = 0x01;
        BinaryPrimitives.WriteInt64LittleEndian(minBad.AsSpan(2, 8), DateTimeOffset.MinValue.ToUnixTimeSeconds() - 1);
        yield return WrapSignedFrame(key, minBad);

        long validExp = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds();
        var shortTenantHeader = new byte[12]; shortTenantHeader[0] = 0x03; shortTenantHeader[1] = 0x03;
        BinaryPrimitives.WriteInt64LittleEndian(shortTenantHeader.AsSpan(2, 8), validExp);
        yield return WrapSignedFrame(key, shortTenantHeader);

        var negTenantLen = new byte[14]; negTenantLen[0] = 0x03; negTenantLen[1] = 0x03;
        BinaryPrimitives.WriteInt64LittleEndian(negTenantLen.AsSpan(2, 8), validExp);
        BinaryPrimitives.WriteInt32LittleEndian(negTenantLen.AsSpan(10, 4), -1);
        yield return WrapSignedFrame(key, negTenantLen);

        var zeroTenantLen = new byte[18]; zeroTenantLen[0] = 0x03; zeroTenantLen[1] = 0x03;
        BinaryPrimitives.WriteInt64LittleEndian(zeroTenantLen.AsSpan(2, 8), validExp);
        BinaryPrimitives.WriteInt32LittleEndian(zeroTenantLen.AsSpan(10, 4), 0);
        yield return WrapSignedFrame(key, zeroTenantLen);

        var badUtf8Tenant = new byte[16]; badUtf8Tenant[0] = 0x03; badUtf8Tenant[1] = 0x03;
        BinaryPrimitives.WriteInt64LittleEndian(badUtf8Tenant.AsSpan(2, 8), validExp);
        BinaryPrimitives.WriteInt32LittleEndian(badUtf8Tenant.AsSpan(10, 4), 2);
        badUtf8Tenant[14] = 0xFF; badUtf8Tenant[15] = 0xFE;
        yield return WrapSignedFrame(key, badUtf8Tenant);

        var shortNonce = new byte[18]; shortNonce[0] = 0x03; shortNonce[1] = 0x05;
        BinaryPrimitives.WriteInt64LittleEndian(shortNonce.AsSpan(2, 8), validExp);
        yield return WrapSignedFrame(key, shortNonce);

        var shortCursorLen = new byte[12]; shortCursorLen[0] = 0x03; shortCursorLen[1] = 0x01;
        BinaryPrimitives.WriteInt64LittleEndian(shortCursorLen.AsSpan(2, 8), validExp);
        yield return WrapSignedFrame(key, shortCursorLen);

        var negCursorLen = new byte[16]; negCursorLen[0] = 0x03; negCursorLen[1] = 0x01;
        BinaryPrimitives.WriteInt64LittleEndian(negCursorLen.AsSpan(2, 8), validExp);
        BinaryPrimitives.WriteInt32LittleEndian(negCursorLen.AsSpan(10, 4), -1);
        yield return WrapSignedFrame(key, negCursorLen);

        var badUtf8Cursor = new byte[16]; badUtf8Cursor[0] = 0x03; badUtf8Cursor[1] = 0x01;
        BinaryPrimitives.WriteInt64LittleEndian(badUtf8Cursor.AsSpan(2, 8), validExp);
        BinaryPrimitives.WriteInt32LittleEndian(badUtf8Cursor.AsSpan(10, 4), 2);
        badUtf8Cursor[14] = 0xFF; badUtf8Cursor[15] = 0xFE;
        yield return WrapSignedFrame(key, badUtf8Cursor);

        var tBytes = Encoding.UTF8.GetBytes("tenant-x");
        var cBytes = Encoding.UTF8.GetBytes("ok");
        var missingNonce = new byte[2 + 8 + 4 + tBytes.Length + 4 + cBytes.Length];
        missingNonce[0] = 0x03; missingNonce[1] = 0x03;
        BinaryPrimitives.WriteInt64LittleEndian(missingNonce.AsSpan(2, 8), validExp);
        BinaryPrimitives.WriteInt32LittleEndian(missingNonce.AsSpan(10, 4), tBytes.Length);
        tBytes.CopyTo(missingNonce.AsSpan(14));
        BinaryPrimitives.WriteInt32LittleEndian(missingNonce.AsSpan(14 + tBytes.Length, 4), cBytes.Length);
        cBytes.CopyTo(missingNonce.AsSpan(18 + tBytes.Length));
        yield return WrapSignedFrame(key, missingNonce);
    }

    [Fact]
    public void InMemoryCursorReplayStore_CleanupModulo_ResetFlag_And_EvictCleanupOrder()
    {
        Action badCap = () => _ = new InMemoryCursorReplayStore(0);
        badCap.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*maxCapacity must be at least 1*");

        // 1. Kills L68 ((counter & 0xFF) == 0 vs != 0) & L145 (Volatile.Write(_cleanupInProgress, 0))
        var modStore = new InMemoryCursorReplayStore(10_000);
        modStore.TryAcquireNonce("expired-1", TimeSpan.FromMilliseconds(-50)).Should().BeTrue();
        modStore.TryAcquireNonce("active-1", TimeSpan.FromMinutes(5)).Should().BeTrue();
        // Before 256th call, expired-1 has NOT been opportunistically swept yet
        modStore.Count.Should().Be(2);

        for (int i = 0; i < 253; i++) // counter reaches 255
        {
            modStore.TryAcquireNonce($"pad1-{i}", TimeSpan.FromMinutes(5)).Should().BeTrue();
        }
        modStore.Count.Should().Be(255);

        // Call #256 triggers cleanup -> sweeps expired-1
        modStore.TryAcquireNonce("trigger-256", TimeSpan.FromMinutes(5)).Should().BeTrue();
        modStore.Count.Should().Be(255);

        // Second cycle up to #512 (proves _cleanupInProgress was reset at L145)
        modStore.TryAcquireNonce("expired-2", TimeSpan.FromMilliseconds(-50)).Should().BeTrue();
        for (int i = 0; i < 255; i++)
        {
            modStore.TryAcquireNonce($"pad2-{i}", TimeSpan.FromMinutes(5)).Should().BeTrue();
        }
        modStore.Count.Should().Be(510);

        // 2. Kills L139 (Decrement(_count)) & L151 (CleanupExpired before FIFO eviction)
        var capStore = new InMemoryCursorReplayStore(3);
        capStore.TryAcquireNonce("a1", TimeSpan.FromMinutes(5)).Should().BeTrue();
        capStore.TryAcquireNonce("e1", TimeSpan.FromMilliseconds(-50)).Should().BeTrue();
        capStore.TryAcquireNonce("e2", TimeSpan.FromMilliseconds(-50)).Should().BeTrue();
        capStore.TryAcquireNonce("a2", TimeSpan.FromMinutes(5)).Should().BeTrue();
        // Cleanup sweeps e1 & e2, dropping count to 2 <= 3 so active "a1" MUST NOT be evicted!
        capStore.Count.Should().Be(2);
        capStore.TryAcquireNonce("a1", TimeSpan.FromMinutes(5)).Should().BeFalse();
        capStore.TryAcquireNonce("a2", TimeSpan.FromMinutes(5)).Should().BeFalse();
    }

    private sealed class CustomPagedListStub : IPagedList<int>
    {
        private readonly int[] _items = new[] { 1, 2 };
        public long? TotalCount => null;
        public int Page => 2;
        public int PageSize => 2;
        public long? TotalPages => null;
        public bool HasPreviousPage => true;
        public bool HasNextPage => true;
        public int Count => _items.Length;
        public int this[int index] => _items[index];
        public IEnumerator<int> GetEnumerator() => ((IEnumerable<int>)_items).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _items.GetEnumerator();
    }

    [Fact]
    public async Task Gate1And2_UrlSafeBase64Parity_WhitespaceStringCursors_And_MapFallbackHasPreviousPage()
    {
        // Reject non-URL-safe Base64 characters consistently across net8.0 / net9.0 / net10.0
        foreach (var nonUrlSafe in new[] { "a+b/", "ab==", "a+==", "a/==" })
        {
            Action act = () => Base64CursorEncoder.Default.Decode(nonUrlSafe);
            act.Should().Throw<InvalidPaginationCursorException>();
        }

        // DecodeAfterString* / DecodeBeforeString* whitespace symmetry
        var wsAfter = CursorPaginationParameters.Create(after: "   ");
        var wsBefore = CursorPaginationParameters.Create(before: "   ");
        wsAfter.DecodeAfterString(Base64CursorEncoder.Default).Should().BeNull();
        wsBefore.DecodeBeforeString(Base64CursorEncoder.Default).Should().BeNull();
        (await wsAfter.DecodeAfterStringAsync(Base64CursorEncoder.Default)).Should().BeNull();
        (await wsBefore.DecodeBeforeStringAsync(Base64CursorEncoder.Default)).Should().BeNull();

        // IPagedListExtensions.Map fallback preserves HasPreviousPage
        IPagedList<int> custom = new CustomPagedListStub();
        var mapped = custom.Map(x => x * 10);
        mapped.HasPreviousPage.Should().BeTrue();
        mapped.HasNextPage.Should().BeTrue();
        mapped.Should().Equal(10, 20);

        // Nested unknown property on root without [Filterable] must throw InvalidOperationException matching FilterProviderGenerator
        Action actNestedUnknownNoRootFilterable = () => FilterExpression.Build<CaseSensitiveDualEntity>(FilterParameters.From("Nope.Prop=1"));
        actNestedUnknownNoRootFilterable.Should().Throw<InvalidOperationException>();
    }
}
