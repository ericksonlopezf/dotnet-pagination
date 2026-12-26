// Copyright © Erickson Lopez. MIT License.
using System;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Internal;
using Xunit;

namespace EricksonLopez.Pagination.Tests;

public class CoreRound2MutantKillerTests
{
    private const string SecretKey = "01234567890123456789012345678901";

    private sealed class SimpleFilterEntity
    {
        public string Name { get; set; } = string.Empty;
    }

    private class FreshOverrideBase
    {
        [Filterable(Name = "fresh_ov")]
        public virtual string Code { get; set; } = string.Empty;
    }

    private sealed class FreshPureOverrideNested : FreshOverrideBase
    {
        // Never used as a root entity so FilterPredicateBuilder L125 (inherit: true) is exercised uncached.
        public override string Code { get; set; } = string.Empty;
        public string Hidden { get; set; } = string.Empty;
    }

    private sealed class FreshOverrideRoot
    {
        [Filterable]
        public FreshPureOverrideNested Child { get; set; } = new();
    }

    [Flags]
    private enum AccessFlags
    {
        None = 0,
        Read = 1,
        Write = 2,
        Execute = 4
    }

    private static string EncodeBase64Url(ReadOnlySpan<byte> data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string WrapSignedFrame(byte[] key, byte[] frame)
    {
        byte[] tag = HMACSHA256.HashData(key, frame);
        return Base64CursorEncoder.Default.Encode(EncodeBase64Url(frame) + "." + EncodeBase64Url(tag))!;
    }

    [Fact]
    public void FilterExpression_LeadingDelimitersAndTrailingWhitespaceOr_RespectLimitsAndParseCorrectly()
    {
        // Leading comma (commaIdx == 0) with maxComplexity: 1 kills L115 (commaIdx >= 0 vs > 0)
        var leadingComma = FilterExpression.Build<SimpleFilterEntity>(FilterParameters.From(",Name=John"), maxComplexity: 1)!;
        leadingComma.Compile()(new SimpleFilterEntity { Name = "John" }).Should().BeTrue();
        leadingComma.Compile()(new SimpleFilterEntity { Name = "Jane" }).Should().BeFalse();

        // Leading pipe (pipeIdx == 0) with maxComplexity: 1 kills L125 (pipeIdx >= 0 vs > 0)
        var leadingPipe = FilterExpression.Build<SimpleFilterEntity>(FilterParameters.From("|Name=John"), maxComplexity: 1)!;
        leadingPipe.Compile()(new SimpleFilterEntity { Name = "John" }).Should().BeTrue();
        leadingPipe.Compile()(new SimpleFilterEntity { Name = "Jane" }).Should().BeFalse();

        // Trailing whitespace OR segment with maxComplexity: 1 kills L128 (orSegment.IsWhiteSpace() continue)
        var trailingWsOr = FilterExpression.Build<SimpleFilterEntity>(
            FilterParameters.From("Name=John|   "),
            maxComplexity: 1)!;
        trailingWsOr.Compile()(new SimpleFilterEntity { Name = "John" }).Should().BeTrue();
    }

    [Fact]
    public void FilterPredicateBuilder_UncachedNestedInheritedFilterable_RejectsNonFilterableSibling()
    {
        FilterPredicateBuilder.ClearCache(null);

        // FreshPureOverrideNested is only reached via nested traversal (never as root), killing L125 inherit: true -> false
        Action actHidden = () => FilterExpression.Build<FreshOverrideRoot>(FilterParameters.From("Child.Hidden=secret"));
        actHidden.Should().Throw<ArgumentException>().WithMessage("*[Filterable]*");

        var valid = FilterExpression.Build<FreshOverrideRoot>(FilterParameters.From("Child.fresh_ov=ok"))!;
        valid.Compile()(new FreshOverrideRoot { Child = new FreshPureOverrideNested { Code = "ok" } }).Should().BeTrue();
    }

    [Fact]
    public void ValueCoercer_BoolBranchOnIntAndFlagsEnumCombinedValues_BehaveCorrectly()
    {
        // targetType == typeof(int) with bool-parseable string "true" must fail (kills L40 targetType != typeof(bool))
        ValueCoercer.TryCoerce("true", typeof(int), out var intFromBool).Should().BeFalse();
        intFromBool.Should().BeNull();

        // Valid combined [Flags] enum value (not in Enum.IsDefined) must succeed (kills L118 !IsDefined(FlagsAttribute) -> true)
        ValueCoercer.TryCoerce("Read, Write", typeof(AccessFlags), out var flagsResult).Should().BeTrue();
        flagsResult.Should().Be(AccessFlags.Read | AccessFlags.Write);
        ValueCoercer.IsValidEnumValue(typeof(AccessFlags), AccessFlags.Read | AccessFlags.Write).Should().BeTrue();
        ValueCoercer.IsValidEnumValue(typeof(AccessFlags), (AccessFlags)16).Should().BeFalse();
    }

    [Fact]
    public async Task HmacCursorEncoder_DisposedEmpty_CanceledNull_InvalidFrameWithEmptyMac_AndFrameBoundaries()
    {
        byte[] key = Encoding.UTF8.GetBytes(SecretKey);

        // 1. Encode(null) and Encode("") on disposed encoder must throw ObjectDisposedException (kills L228)
        var disposed = new HmacCursorEncoder(key);
        disposed.Dispose();
        Action actEncNull = () => disposed.Encode(null);
        actEncNull.Should().Throw<ObjectDisposedException>();
        Action actEncEmpty = () => disposed.Encode(string.Empty);
        actEncEmpty.Should().Throw<ObjectDisposedException>();

        // 2. DecodeAsync(null, canceledToken) and DecodeAsync("", canceledToken) must throw OperationCanceledException (kills L344)
        using var enc = new HmacCursorEncoder(key, timeToLive: TimeSpan.FromMinutes(5));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Func<Task> actDecNull = async () => await enc.DecodeAsync(null, cts.Token);
        await actDecNull.Should().ThrowAsync<OperationCanceledException>();
        Func<Task> actDecEmpty = async () => await enc.DecodeAsync(string.Empty, cts.Token);
        await actDecEmpty.Should().ThrowAsync<OperationCanceledException>();

        // 3. Invalid Base64Url frame paired with valid HMAC of Empty frame must throw "signature is invalid" (kills L414)
        string emptyMac = EncodeBase64Url(HMACSHA256.HashData(key, ReadOnlySpan<byte>.Empty));
        string forgedInvalidFrame = Base64CursorEncoder.Default.Encode($"!!!.{emptyMac}")!;
        Action actInvalidFrameEmptyMac = () => enc.Decode(forgedInvalidFrame);
        actInvalidFrameEmptyMac.Should().Throw<InvalidPaginationCursorException>()
            .WithMessage("*signature is invalid*");

        // 4. Exact 10-byte frame (2 header + 8 expired timestamp, frame.Length - offset == 8) must throw ExpiredPaginationCursorException (kills L466 < 8 vs <= 8)
        byte[] expired10 = new byte[10];
        expired10[0] = 0x03;
        expired10[1] = 0x01;
        BinaryPrimitives.WriteInt64LittleEndian(expired10.AsSpan(2, 8), DateTimeOffset.UtcNow.AddMinutes(-10).ToUnixTimeSeconds());
        Action actExpired10 = () => enc.Decode(WrapSignedFrame(key, expired10));
        actExpired10.Should().ThrowExactly<ExpiredPaginationCursorException>();

        // 5. Invalid UTF-8 tenant where frame.Length - offset == tenantLen must throw InvalidPaginationCursorException WITH DecoderFallbackException (kills L506 <= tenantLen)
        using var tenantEnc = new HmacCursorEncoder(key, tenantContextProvider: () => "t");
        byte[] badUtf8TenantExact = new byte[2 + 4 + 2];
        badUtf8TenantExact[0] = 0x03;
        badUtf8TenantExact[1] = 0x02;
        BinaryPrimitives.WriteInt32LittleEndian(badUtf8TenantExact.AsSpan(2, 4), 2);
        badUtf8TenantExact[6] = 0xFF;
        badUtf8TenantExact[7] = 0xFE;
        Action actBadUtf8Tenant = () => tenantEnc.Decode(WrapSignedFrame(key, badUtf8TenantExact));
        actBadUtf8Tenant.Should().ThrowExactly<InvalidPaginationCursorException>()
            .Which.InnerException.Should().BeOfType<DecoderFallbackException>();

        // 6. Truncated tenant where frame.Length - offset (2) < tenantLen (5) <= frame.Length + offset (14) must throw InvalidPaginationCursorException, NOT ArgumentOutOfRangeException (kills L506 frame.Length + offset)
        byte[] truncatedTenant = new byte[2 + 4 + 2];
        truncatedTenant[0] = 0x03;
        truncatedTenant[1] = 0x02;
        BinaryPrimitives.WriteInt32LittleEndian(truncatedTenant.AsSpan(2, 4), 5);
        truncatedTenant[6] = (byte)'a';
        truncatedTenant[7] = (byte)'b';
        Action actTruncatedTenant = () => tenantEnc.Decode(WrapSignedFrame(key, truncatedTenant));
        actTruncatedTenant.Should().ThrowExactly<InvalidPaginationCursorException>()
            .Which.InnerException.Should().BeNull();
    }

    [Fact]
    public async Task HmacCursorEncoder_ConcurrentEncodeAndDispose_NeverSignsWithZeroedOrNullKey()
    {
        byte[] key = Encoding.UTF8.GetBytes(SecretKey);
        using var verifier = new HmacCursorEncoder(key);

        for (int i = 0; i < 64; i++)
        {
            var enc = new HmacCursorEncoder(key);
            using var gate = new ManualResetEventSlim(false);
            string? lastToken = null;

            var encoderTask = Task.Run(() =>
            {
                gate.Wait();
                try
                {
                    for (int j = 0; j < 200; j++)
                    {
                        lastToken = enc.Encode("x");
                    }
                }
                catch (ObjectDisposedException)
                {
                }
            });

            var disposeTask = Task.Run(() =>
            {
                gate.Wait();
                enc.Dispose();
            });

            gate.Set();
            await Task.WhenAll(encoderTask, disposeTask);

            if (lastToken is not null)
            {
                verifier.Decode(lastToken).Should().Be("x");
            }
        }
    }
}
