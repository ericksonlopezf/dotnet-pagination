// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Xunit;

namespace EricksonLopez.Pagination.Tests;

public class AdversarialM2EmpiricalChallengerTests
{
    [Fact]
    public void PaginationCursorOptions_TenantProvider_WiredToHmacEncoder_EnforcesTenantIsolation()
    {
        var currentTenant = "tenant-alpha";
        var options = new PaginationCursorOptions
        {
            TenantContextProvider = () => currentTenant
        };

        var encoder = new HmacCursorEncoder(
            secretKey: "01234567890123456789012345678901",
            tenantContextProvider: options.TenantContextProvider);

        var cursor = encoder.Encode("test-cursor-id-42");
        cursor.Should().NotBeNullOrEmpty();

        // 1. Same tenant decodes successfully
        var decoded = encoder.Decode(cursor);
        decoded.Should().Be("test-cursor-id-42");

        // 2. Different tenant fails with InvalidPaginationCursorException
        currentTenant = "tenant-beta";
        var actTenantMismatch = () => encoder.Decode(cursor);
        actTenantMismatch.Should().Throw<InvalidPaginationCursorException>()
            .WithMessage("The cursor is invalid for the current tenant context.");

        // 3. Null tenant context fails with InvalidPaginationCursorException
        currentTenant = null!;
        var actMissingContext = () => encoder.Decode(cursor);
        actMissingContext.Should().Throw<InvalidPaginationCursorException>()
            .WithMessage("The cursor is scoped to a specific tenant but no tenant context was provided.");
    }

    [Fact]
    public void PaginationCursorOptions_CustomEncoder_RoundtripsArbitraryPayloads()
    {
        var options = new PaginationCursorOptions
        {
            Encoder = new Base64CursorEncoder()
        };

        var raw = "column1:123|column2:2026-11-01|column3:payload_alphanumeric_123";
        var encoded = options.Encoder.Encode(raw);
        var decoded = options.Encoder.Decode(encoded);

        decoded.Should().Be(raw);
    }

    [Fact]
    public void CountedCursorPagedList_ExtremeValues_PreservesTotalCount()
    {
        // 1. long.MaxValue
        var listMax = new CountedCursorPagedList<string>(
            items: new[] { "item1" },
            totalCount: long.MaxValue,
            startCursor: "cur_start",
            endCursor: "cur_end",
            hasPreviousPage: true,
            hasNextPage: true);

        listMax.ExactTotalCount.Should().Be(long.MaxValue);
        listMax.TotalCount.Should().Be(long.MaxValue);
        listMax.Count.Should().Be(1);

        // Map preserves long.MaxValue
        var mapped = listMax.Map(x => x.Length);
        mapped.ExactTotalCount.Should().Be(long.MaxValue);
        mapped.TotalCount.Should().Be(long.MaxValue);
        mapped[0].Should().Be(5);
    }

    [Fact]
    public void CountedCursorPagedList_Map_WhenSelectorThrows_PropagatesException()
    {
        var list = new CountedCursorPagedList<int>(
            items: new[] { 10, 0, 5 },
            totalCount: 3L,
            startCursor: "s",
            endCursor: "e",
            hasPreviousPage: false,
            hasNextPage: false);

        Action act = () => list.Map(x => 100 / x);
        act.Should().Throw<DivideByZeroException>();
    }

    [Fact]
    public void CountedCursorPagedList_NullItemsCollection_NormalizesToEmptyList()
    {
        var list = new CountedCursorPagedList<int>(
            items: null!,
            totalCount: 0L,
            startCursor: null,
            endCursor: null,
            hasPreviousPage: false,
            hasNextPage: false);

        list.Count.Should().Be(0);
        list.ExactTotalCount.Should().Be(0L);
        list.TotalCount.Should().Be(0L);
        list.StartCursor.Should().BeNull();
        list.EndCursor.Should().BeNull();

        var mapped = list.Map(x => x.ToString());
        mapped.Count.Should().Be(0);
        mapped.ExactTotalCount.Should().Be(0L);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(43)]
    [InlineData(44)]
    [InlineData(45)]
    [InlineData(48)]
    [InlineData(49)]
    [InlineData(60)]
    [InlineData(512)]
    public void HmacCursorEncoder_Decode_OversizedOrMalformedSignatureSegment_ThrowsInvalidPaginationCursorException(int signatureLength)
    {
        using var encoder = new HmacCursorEncoder("01234567890123456789012345678901");
        var forgedPayload = $"N:12345.{new string('A', signatureLength)}";
        var forgedOpaqueCursor = Base64CursorEncoder.Default.Encode(forgedPayload);

        Action act = () => encoder.Decode(forgedOpaqueCursor);

        act.Should().Throw<InvalidPaginationCursorException>()
            .Which.OpaqueCursor.Should().Be(forgedOpaqueCursor);
    }

    [Fact]
    public void HmacCursorEncoder_Decode_PaddedStandardBase64Signature_HandlesPaddingBranchSafely()
    {
        using var encoder = new HmacCursorEncoder("01234567890123456789012345678901");
        var validOpaque = encoder.Encode("cursor-payload-with-url-chars");
        var innerSigned = Base64CursorEncoder.Default.Decode(validOpaque)!;
        var dotIdx = innerSigned.LastIndexOf('.');
        var sigPart = innerSigned[(dotIdx + 1)..];

        // Append '=' padding to reach 44 chars (divisible by 4) and corrupt first char
        var paddedTamperedSig = (sigPart[0] == 'A' ? 'B' : 'A') + sigPart[1..] + "=";
        var tamperedOpaque = Base64CursorEncoder.Default.Encode($"{innerSigned[..dotIdx]}.{paddedTamperedSig}");

        Action act = () => encoder.Decode(tamperedOpaque);
        act.Should().Throw<InvalidPaginationCursorException>();
    }

    [Theory]
    [InlineData("N:CTX::payload")]
    [InlineData("CTX::payload")]
    [InlineData("T9999999999:CTX::payload")]
    public void HmacCursorEncoder_Decode_MalformedEmptyTenantPrefixWithoutProvider_ThrowsInvalidPaginationCursorException(string rawContentToSign)
    {
        const string secret = "01234567890123456789012345678901";
        using var encoder = new HmacCursorEncoder(secret, tenantContextProvider: null);

        var keyBytes = System.Text.Encoding.UTF8.GetBytes(secret);
        var payloadBytes = System.Text.Encoding.UTF8.GetBytes(rawContentToSign);
        var hashBytes = System.Security.Cryptography.HMACSHA256.HashData(keyBytes, payloadBytes);
        var signature = Convert.ToBase64String(hashBytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var opaqueCursor = Base64CursorEncoder.Default.Encode($"{rawContentToSign}.{signature}");

        Action act = () => encoder.Decode(opaqueCursor);
        act.Should().Throw<InvalidPaginationCursorException>()
            .Which.OpaqueCursor.Should().Be(opaqueCursor);
    }
}

