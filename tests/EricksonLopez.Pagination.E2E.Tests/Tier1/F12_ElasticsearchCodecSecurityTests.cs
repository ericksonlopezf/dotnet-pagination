// Copyright © Erickson Lopez. MIT License.
using System.Collections.Generic;
using AwesomeAssertions;
using Elastic.Clients.Elasticsearch;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Elasticsearch;
using Xunit;

namespace EricksonLopez.Pagination.E2E.Tests.Tier1;

/// <summary>
/// Tier 1: Feature Coverage for F12 — Elasticsearch Codec Security.
/// </summary>
public class F12_ElasticsearchCodecSecurityTests
{
    private const string SecretKey = "elasticsearch-codec-test-key-32b!";

    [Fact]
    public void F12_01_EncodeSort_JoinsWithUnitSeparatorAndEncodes()
    {
        var fields = new List<FieldValue>
        {
            FieldValue.Long(123456789L),
            FieldValue.String("electronics"),
            FieldValue.Double(99.99)
        };

        var cursor = ElasticsearchCursorHelper.EncodeSort(fields);
        cursor.Should().NotBeNullOrEmpty();

        var decoded = ElasticsearchCursorHelper.DecodeSort(cursor);
        decoded.Should().NotBeNull();
        decoded!.Length.Should().Be(3);
    }

    [Fact]
    public void F12_02_DecodeSort_RestoresTypedFieldValues()
    {
        var fields = new List<FieldValue>
        {
            FieldValue.Long(42L),
            FieldValue.Double(3.14159),
            FieldValue.Boolean(true),
            FieldValue.String("custom-text-token")
        };

        var cursor = ElasticsearchCursorHelper.EncodeSort(fields);
        var decoded = ElasticsearchCursorHelper.DecodeSort(cursor)!;

        decoded[0].ToString().Should().Be("42");
        decoded[1].ToString().Should().Be("3.14159");
        decoded[2].ToString().Should().Be("True");
        decoded[3].ToString().Should().Be("custom-text-token");
    }

    [Fact]
    public void F12_03_EncodeSort_WithEmptyOrNull_ReturnsNull()
    {
        ElasticsearchCursorHelper.EncodeSort(null).Should().BeNull();
        ElasticsearchCursorHelper.EncodeSort(new List<FieldValue>()).Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void F12_04_DecodeSort_WithNullOrWhitespace_ReturnsNull(string? invalidCursor)
    {
        ElasticsearchCursorHelper.DecodeSort(invalidCursor).Should().BeNull();
    }

    [Fact]
    public void F12_05_HmacEncoder_CanBePassedExplicitly()
    {
        using var hmacEncoder = new HmacCursorEncoder(SecretKey);
        var fields = new List<FieldValue>
        {
            FieldValue.Long(9999L),
            FieldValue.String("secure-sort")
        };

        var cursor = ElasticsearchCursorHelper.EncodeSort(fields, hmacEncoder);
        cursor.Should().NotBeNull();

        // Decoding with matching HMAC encoder succeeds
        var decoded = ElasticsearchCursorHelper.DecodeSort(cursor, hmacEncoder);
        decoded.Should().NotBeNull();
        decoded!.Length.Should().Be(2);
        decoded[0].ToString().Should().Be("9999");
        decoded[1].ToString().Should().Be("secure-sort");
    }
}
