// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using AwesomeAssertions;
using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.Core.Search;
using EricksonLopez.Pagination.Abstractions;
using Xunit;

namespace EricksonLopez.Pagination.Elasticsearch.Tests;

[Collection("ElasticsearchDefaultEncoder")]
public sealed class ElasticsearchMutantKillerTests
{
    public sealed class TestDoc
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
    }

    [Fact]
    public async Task DecodeSortWithPit_AndAsync_RejectUntaggedCursorsByDefaultWithExactMessage()
    {
        var untagged = HmacCursorEncoder.DevelopmentDefault.Encode("100\u001Fabc");

        var syncEx = Assert.Throws<InvalidPaginationCursorException>(() =>
            ElasticsearchCursorHelper.DecodeSortWithPit(untagged));
        syncEx.Message.Should().Be("Legacy untagged Elasticsearch cursor format is not accepted. Set acceptLegacyCursors = true to re-enable.");

        var asyncEx = await Assert.ThrowsAsync<InvalidPaginationCursorException>(async () =>
            await ElasticsearchCursorHelper.DecodeSortWithPitAsync(untagged));
        asyncEx.Message.Should().Be("Legacy untagged Elasticsearch cursor format is not accepted. Set acceptLegacyCursors = true to re-enable.");
    }

    [Fact]
    public async Task DecodeSortWithPitAsync_UsesDefaultEncoderWhenEncoderParameterIsNull()
    {
        var originalDefault = ElasticsearchCursorHelper.DefaultEncoder;
        using var customDefault = new HmacCursorEncoder("CustomElasticsearchDefaultEncoderKey_2026_Tests!");
        try
        {
            ElasticsearchCursorHelper.DefaultEncoder = customDefault;
            var cursor = ElasticsearchCursorHelper.EncodeSort(new[] { FieldValue.Long(777) }, pitId: "pit-777", encoder: customDefault);

            // Must succeed with null encoder by resolving DefaultEncoder (fails if DefaultEncoder is bypassed)
            var (sortFields, pitId) = await ElasticsearchCursorHelper.DecodeSortWithPitAsync(cursor);
            pitId.Should().Be("pit-777");
            sortFields.Should().ContainSingle();
            sortFields![0].TryGetLong(out var val).Should().BeTrue();
            val.Should().Be(777L);
        }
        finally
        {
            ElasticsearchCursorHelper.DefaultEncoder = originalDefault;
        }
    }

    [Fact]
    public void DecodeSort_LegacyUntagged_PreservesTypedDoubleBoolLongAndStringValues()
    {
        var untaggedCursor = HmacCursorEncoder.DevelopmentDefault.Encode("3.5\u001Ffalse\u001F77\u001Fabc");

        var values = ElasticsearchCursorHelper.DecodeSort(untaggedCursor, encoder: null, acceptLegacyCursors: true);

        values.Should().NotBeNull();
        values!.Length.Should().Be(4);
        values[0].IsDouble.Should().BeTrue();
        values[0].TryGetDouble(out var d).Should().BeTrue();
        d.Should().Be(3.5);
        values[1].IsBool.Should().BeTrue();
        values[1].TryGetBool(out var b).Should().BeTrue();
        b.Should().BeFalse();
        values[2].IsLong.Should().BeTrue();
        values[2].TryGetLong(out var l).Should().BeTrue();
        l.Should().Be(77L);
        values[3].IsString.Should().BeTrue();
        values[3].TryGetString(out var s).Should().BeTrue();
        s.Should().Be("abc");
    }

    [Fact]
    public void EncodeAndDecodeSort_DoubleWithFullPrecision_UsesRoundTripFormat()
    {
        double exact = 1.0 / 3.0;
        var encoded = ElasticsearchCursorHelper.EncodeSort(new[] { FieldValue.Double(exact) });
        var decoded = ElasticsearchCursorHelper.DecodeSort(encoded);

        decoded.Should().NotBeNull();
        decoded!.Should().ContainSingle();
        decoded[0].TryGetDouble(out var roundTripped).Should().BeTrue();
        roundTripped.Should().NotBeNull();
        BitConverter.DoubleToInt64Bits(roundTripped!.Value).Should().Be(BitConverter.DoubleToInt64Bits(exact));
    }

    [Fact]
    public void EncodeSort_CompositeFieldValue_HitsFallbackSwitchArmAndThrowsInvalidOperationException()
    {
        var client = new ElasticsearchClient();
        var json = """
            {
              "hits": {
                "hits": [
                  { "_id": "1", "_source": { "id": 1, "title": "A" }, "sort": [ { "nested": "v\u001Fx" } ] }
                ]
              }
            }
            """;
        using var ms = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var response = client.RequestResponseSerializer.Deserialize<SearchResponse<TestDoc>>(ms)!;

        var hitSort = response.HitsMetadata!.Hits!.Single().Sort!;
        var act = () => ElasticsearchCursorHelper.EncodeSort(hitSort);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task EmptyCursorPaginationParameters_AreTreatedAsForwardAcrossAllExtensionMethods()
    {
        var emptyParams = new CursorPaginationParameters();
        var client = new ElasticsearchClient();

        // CreateShardDocTieBreaker -> ascending
        var tie = ElasticsearchCursorPaginationExtensions.CreateShardDocTieBreaker(emptyParams, SortOrder.Asc);
        using (var ms = new MemoryStream())
        {
            client.RequestResponseSerializer.Serialize(tie, ms);
            Encoding.UTF8.GetString(ms.ToArray()).Should().Contain("\"asc\"");
        }

        // ApplyCursorPagination (sync & async) with After cursor only
        var afterCursor = ElasticsearchCursorHelper.EncodeSort(new[] { FieldValue.Long(55) });
        var afterOnly = new CursorPaginationParameters { After = afterCursor };
        var syncDesc = new SearchRequestDescriptor<TestDoc>().ApplyCursorPagination(afterOnly);
        var asyncDesc = await new SearchRequestDescriptor<TestDoc>().ApplyCursorPaginationAsync(afterOnly);

        foreach (var d in new[] { syncDesc, asyncDesc })
        {
            using var ms = new MemoryStream();
            client.RequestResponseSerializer.Serialize(d, ms);
            var json = Encoding.UTF8.GetString(ms.ToArray());
            json.Should().Contain("\"search_after\":[55]");
            json.Should().Contain("\"size\":11");
        }

        // ToCursorPagedList with emptyParams does NOT reverse items
        var hitJson = """
            {
              "hits": {
                "hits": [
                  { "_id": "1", "_source": { "id": 1, "title": "First" }, "sort": [1] },
                  { "_id": "2", "_source": { "id": 2, "title": "Second" }, "sort": [2] }
                ]
              }
            }
            """;
        using var respStream = new MemoryStream(Encoding.UTF8.GetBytes(hitJson));
        var response = client.RequestResponseSerializer.Deserialize<SearchResponse<TestDoc>>(respStream)!;
        var page = response.ToCursorPagedList(emptyParams);

        page.Count.Should().Be(2);
        page[0].Id.Should().Be(1);
        page[1].Id.Should().Be(2);
        page.HasPreviousPage.Should().BeFalse();
        page.HasNextPage.Should().BeFalse();
    }

    [Fact]
    public void TryGetExactTotalHits_ZeroCountsAndApproximateOutParamReset_AreVerified()
    {
        var client = new ElasticsearchClient();

        // TotalHits eq with value 0 -> true, totalCount == 0
        var eqZeroJson = """{ "hits": { "total": { "value": 0, "relation": "eq" }, "hits": [] } }""";
        using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(eqZeroJson)))
        {
            var resp = client.RequestResponseSerializer.Deserialize<SearchResponse<TestDoc>>(ms)!;
            resp.TryGetExactTotalHits(out var total).Should().BeTrue();
            total.Should().Be(0);
        }

        // Raw long total == 0 -> true, totalCount == 0
        var rawZeroJson = """{ "hits": { "total": 0, "hits": [] } }""";
        using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(rawZeroJson)))
        {
            var resp = client.RequestResponseSerializer.Deserialize<SearchResponse<TestDoc>>(ms)!;
            resp.TryGetExactTotalHits(out var total).Should().BeTrue();
            total.Should().Be(0);
        }

        // TotalHits gte with value 10000 -> false, totalCount MUST be reset to 0 (not 10000)
        var approxJson = """{ "hits": { "total": { "value": 10000, "relation": "gte" }, "hits": [] } }""";
        using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(approxJson)))
        {
            var resp = client.RequestResponseSerializer.Deserialize<SearchResponse<TestDoc>>(ms)!;
            resp.TryGetExactTotalHits(out var total).Should().BeFalse();
            total.Should().Be(0);
        }
    }
}
