// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.Core.Search;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Elasticsearch;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Pagination.Elasticsearch.Tests;

[Collection("ElasticsearchDefaultEncoder")]
public class ElasticsearchCursorPaginationTests
{
    public class TestDoc
    {
        public int Id { get; set; }
        public string Title { get; set; } = string.Empty;
    }

    [Fact]
    public void EncodeSort_WithNullOrEmpty_ReturnsNull()
    {
        ElasticsearchCursorHelper.EncodeSort(null).Should().BeNull();
        ElasticsearchCursorHelper.EncodeSort(Array.Empty<FieldValue>()).Should().BeNull();
    }

    [Fact]
    public void EncodeSort_WithCustomEncoder_UsesCustomEncoder()
    {
        var mockEncoder = Substitute.For<ICursorEncoder>();
        mockEncoder.Encode(Arg.Any<string>()).Returns("CUSTOM_ENCODED");

        var sortFields = new List<FieldValue> { FieldValue.String("custom_field") };
        var result = ElasticsearchCursorHelper.EncodeSort(sortFields, mockEncoder);

        result.Should().Be("CUSTOM_ENCODED");
        mockEncoder.Received(1).Encode(Arg.Is<string>(s => s == "FV2\x1Fs:custom_field"));
    }

    [Fact]
    public void EncodeSort_WithNullFieldValue_EncodesEmptyString()
    {
        var sortFields = new List<FieldValue> { FieldValue.Null };
        string? cursor = ElasticsearchCursorHelper.EncodeSort(sortFields);
        cursor.Should().NotBeNull();

        var sortFieldsDefault = new List<FieldValue> { default };
        string? cursorDefault = ElasticsearchCursorHelper.EncodeSort(sortFieldsDefault);
        cursorDefault.Should().NotBeNull();
    }

    [Fact]
    public void DecodeSort_WithNullOrWhitespace_ReturnsNull_AndDoesNotCallEncoder()
    {
        var mockEncoder = Substitute.For<ICursorEncoder>();
        mockEncoder.Decode(Arg.Any<string>()).Returns("should_not_be_called");

        ElasticsearchCursorHelper.DecodeSort(null, mockEncoder).Should().BeNull();
        ElasticsearchCursorHelper.DecodeSort("", mockEncoder).Should().BeNull();
        ElasticsearchCursorHelper.DecodeSort("   ", mockEncoder).Should().BeNull();

        mockEncoder.DidNotReceive().Decode(Arg.Any<string>());
    }

    [Fact]
    public void DecodeSort_WhenEncoderReturnsNullOrEmpty_ReturnsNull()
    {
        var mockEncoder = Substitute.For<ICursorEncoder>();
        mockEncoder.Decode(Arg.Any<string>()).Returns((string?)null);

        ElasticsearchCursorHelper.DecodeSort("some_cursor", mockEncoder).Should().BeNull();

        mockEncoder.Decode(Arg.Any<string>()).Returns("");
        ElasticsearchCursorHelper.DecodeSort("some_cursor", mockEncoder).Should().BeNull();
    }

    [Fact]
    public void DecodeSort_ParsesLong_Double_Bool_And_String_Fields()
    {
        var sortFields = new List<FieldValue>
        {
            FieldValue.Long(1234567890123L),
            FieldValue.Double(42.58),
            FieldValue.Boolean(true),
            FieldValue.Boolean(false),
            FieldValue.String("alphanumeric_token")
        };

        string? cursor = ElasticsearchCursorHelper.EncodeSort(sortFields);
        cursor.Should().NotBeNullOrWhiteSpace();

        var decoded = ElasticsearchCursorHelper.DecodeSort(cursor);
        decoded.Should().NotBeNull();
        decoded!.Length.Should().Be(5);
        decoded[0].ToString().Should().Be("1234567890123");
        decoded[1].ToString().Should().Be("42.58");
        decoded[2].ToString().Should().Be(true.ToString());
        decoded[3].ToString().Should().Be(false.ToString());
        decoded[4].ToString().Should().Be("alphanumeric_token");
    }

    [Fact]
    public void DecodeSort_WithCustomEncoder_RejectsUntaggedByDefault_AndDecodesWhenLegacyAccepted()
    {
        var mockEncoder = Substitute.For<ICursorEncoder>();
        mockEncoder.Decode("MY_RAW_CURSOR").Returns("9999\u001FTrue\u001Fcustom");

        Assert.Throws<InvalidPaginationCursorException>(() =>
            ElasticsearchCursorHelper.DecodeSort("MY_RAW_CURSOR", mockEncoder));

        var decoded = ElasticsearchCursorHelper.DecodeSort("MY_RAW_CURSOR", mockEncoder, acceptLegacyCursors: true);
        decoded.Should().NotBeNull();
        decoded!.Length.Should().Be(3);
        decoded[0].ToString().Should().Be("9999");
        decoded[1].ToString().Should().Be("True");
        decoded[2].ToString().Should().Be("custom");
    }

    [Fact]
    public void ApplyCursorPagination_NullDescriptor_ThrowsArgumentNullException()
    {
        SearchRequestDescriptor<TestDoc>? nullDescriptor = null;
        var parameters = new CursorPaginationParameters { First = 10 };

        var act = () => nullDescriptor!.ApplyCursorPagination(parameters);
        act.Should().Throw<ArgumentNullException>().WithParameterName("descriptor");
    }

    [Fact]
    public void ApplyCursorPagination_WithValidParametersAndAfter_ConfiguresSizeAndSearchAfter()
    {
        var descriptor = new SearchRequestDescriptor<TestDoc>();
        var sortFields = new[] { FieldValue.Long(100), FieldValue.String("tag") };
        string? cursor = ElasticsearchCursorHelper.EncodeSort(sortFields);

        var parameters = new CursorPaginationParameters
        {
            First = 15,
            After = cursor
        };

        var result = descriptor.ApplyCursorPagination(parameters);
        result.Should().BeSameAs(descriptor);

        int? size = GetDescriptorSize(descriptor);
        size.Should().Be(16);

        var searchAfter = GetDescriptorSearchAfter(descriptor);
        searchAfter.Should().NotBeNull();
        searchAfter!.Count.Should().Be(2);
    }

    [Fact]
    public void ApplyCursorPagination_WithoutAfter_ConfiguresSizeOnly()
    {
        var descriptor = new SearchRequestDescriptor<TestDoc>();
        var parameters = new CursorPaginationParameters
        {
            First = 20,
            After = null
        };

        var result = descriptor.ApplyCursorPagination(parameters);
        result.Should().BeSameAs(descriptor);

        int? size = GetDescriptorSize(descriptor);
        size.Should().Be(21);

        var searchAfter = GetDescriptorSearchAfter(descriptor);
        searchAfter.Should().BeNull();
    }

    [Fact]
    public void ApplyCursorPagination_WithInvalidOrEmptyAfter_DoesNotConfigureSearchAfter()
    {
        var descriptor1 = new SearchRequestDescriptor<TestDoc>();
        var parameters1 = new CursorPaginationParameters { First = 10, After = "   " };

        descriptor1.ApplyCursorPagination(parameters1);
        GetDescriptorSearchAfter(descriptor1).Should().BeNull();

        var mockEncoder = Substitute.For<ICursorEncoder>();
        mockEncoder.Decode(Arg.Any<string>()).Returns((string?)null);

        var descriptor2 = new SearchRequestDescriptor<TestDoc>();
        var parameters2 = new CursorPaginationParameters { First = 10, After = "invalid_token" };

        descriptor2.ApplyCursorPagination(parameters2, mockEncoder);
        GetDescriptorSearchAfter(descriptor2).Should().BeNull();
    }

    [Fact]
    public void ToCursorPagedList_NullResponse_ThrowsArgumentNullException()
    {
        SearchResponse<TestDoc>? nullResponse = null;
        var parameters = new CursorPaginationParameters { First = 10 };

        var act = () => nullResponse!.ToCursorPagedList(parameters);
        act.Should().Throw<ArgumentNullException>().WithParameterName("response");
    }

    [Fact]
    public void ToCursorPagedList_EmptyHits_ReturnsEmptyPagedListWithNullCursors()
    {
        var response = CreateSearchResponse<TestDoc>(new List<Hit<TestDoc>>());
        var parameters = new CursorPaginationParameters { First = 10, After = null };

        var pagedList = response.ToCursorPagedList(parameters);

        pagedList.Should().BeEmpty();
        pagedList.StartCursor.Should().BeNull();
        pagedList.EndCursor.Should().BeNull();
        pagedList.HasPreviousPage.Should().BeFalse();
        pagedList.HasNextPage.Should().BeFalse();
    }

    [Fact]
    public void ToCursorPagedList_EmptyHits_WithAfter_SetsHasPreviousPageTrue()
    {
        var response = CreateSearchResponse<TestDoc>(new List<Hit<TestDoc>>());
        var parameters = new CursorPaginationParameters { First = 10, After = "previous_cursor" };

        var pagedList = response.ToCursorPagedList(parameters);

        pagedList.Should().BeEmpty();
        pagedList.HasPreviousPage.Should().BeTrue();
        pagedList.HasNextPage.Should().BeFalse();
    }

    [Fact]
    public void ToCursorPagedList_FewerHitsThanPageSize_ReturnsAllHitsWithoutNextPage()
    {
        var hits = new List<Hit<TestDoc>>
        {
            CreateHit(new TestDoc { Id = 1, Title = "Doc 1" }, new FieldValue[] { FieldValue.Long(1) }),
            CreateHit(new TestDoc { Id = 2, Title = "Doc 2" }, new FieldValue[] { FieldValue.Long(2) })
        };

        var response = CreateSearchResponse(hits);
        var parameters = new CursorPaginationParameters { First = 5, After = null };

        var pagedList = response.ToCursorPagedList(parameters);

        pagedList.Count.Should().Be(2);
        pagedList[0].Id.Should().Be(1);
        pagedList[1].Id.Should().Be(2);
        pagedList.HasNextPage.Should().BeFalse();
        pagedList.HasPreviousPage.Should().BeFalse();
        pagedList.StartCursor.Should().NotBeNull();
        pagedList.EndCursor.Should().NotBeNull();
    }

    [Fact]
    public void ToCursorPagedList_ExactHitsEqualToPageSize_HasNextPageIsFalse()
    {
        var hits = new List<Hit<TestDoc>>
        {
            CreateHit(new TestDoc { Id = 1, Title = "Doc 1" }, new FieldValue[] { FieldValue.Long(1) }),
            CreateHit(new TestDoc { Id = 2, Title = "Doc 2" }, new FieldValue[] { FieldValue.Long(2) })
        };

        var response = CreateSearchResponse(hits);
        var parameters = new CursorPaginationParameters { First = 2, After = null };

        var pagedList = response.ToCursorPagedList(parameters);

        pagedList.Count.Should().Be(2);
        pagedList.HasNextPage.Should().BeFalse();
        pagedList.HasPreviousPage.Should().BeFalse();
    }

    [Fact]
    public void ToCursorPagedList_ExactPageSizePlusOne_TrimsExtraItemAndSetsHasNextPageTrue()
    {
        var hits = new List<Hit<TestDoc>>
        {
            CreateHit(new TestDoc { Id = 1, Title = "Doc 1" }, new FieldValue[] { FieldValue.Long(1) }),
            CreateHit(new TestDoc { Id = 2, Title = "Doc 2" }, new FieldValue[] { FieldValue.Long(2) }),
            CreateHit(new TestDoc { Id = 3, Title = "Doc 3" }, new FieldValue[] { FieldValue.Long(3) })
        };

        var response = CreateSearchResponse(hits);
        var parameters = new CursorPaginationParameters { First = 2, After = "cur_start" };

        var pagedList = response.ToCursorPagedList(parameters);

        pagedList.Count.Should().Be(2);
        pagedList[0].Id.Should().Be(1);
        pagedList[1].Id.Should().Be(2);
        pagedList.HasNextPage.Should().BeTrue();
        pagedList.HasPreviousPage.Should().BeTrue();

        var startDecoded = ElasticsearchCursorHelper.DecodeSort(pagedList.StartCursor);
        startDecoded.Should().NotBeNull();
        startDecoded![0].ToString().Should().Be("1");

        var endDecoded = ElasticsearchCursorHelper.DecodeSort(pagedList.EndCursor);
        endDecoded.Should().NotBeNull();
        endDecoded![0].ToString().Should().Be("2");
    }

    [Fact]
    public void ToCursorPagedList_WithCustomEncoder_EncodesCursorsWithCustomEncoder()
    {
        var mockEncoder = Substitute.For<ICursorEncoder>();
        mockEncoder.Encode(Arg.Any<string>()).Returns("CUSTOM_START", "CUSTOM_END");

        var hits = new List<Hit<TestDoc>>
        {
            CreateHit(new TestDoc { Id = 10, Title = "Doc 10" }, new FieldValue[] { FieldValue.Long(10) }),
            CreateHit(new TestDoc { Id = 20, Title = "Doc 20" }, new FieldValue[] { FieldValue.Long(20) })
        };

        var response = CreateSearchResponse(hits);
        var parameters = new CursorPaginationParameters { First = 5 };

        var pagedList = response.ToCursorPagedList(parameters, mockEncoder);

        pagedList.StartCursor.Should().Be("CUSTOM_START");
        pagedList.EndCursor.Should().Be("CUSTOM_END");
    }

    [Fact]
    public void EncodeSort_And_DecodeSort_WithDelimiterInValues_EscapesAndRoundTripsWithoutSplitting()
    {
        var sortFields = new List<FieldValue>
        {
            FieldValue.String("item\x1Fwith\x1Fdelimiter"),
            FieldValue.Long(42),
            FieldValue.String("another%with%percent")
        };

        string? cursor = ElasticsearchCursorHelper.EncodeSort(sortFields);
        cursor.Should().NotBeNull();

        var decoded = ElasticsearchCursorHelper.DecodeSort(cursor);
        decoded.Should().NotBeNull();
        decoded!.Length.Should().Be(3);
        decoded[0].ToString().Should().Be("item\x1Fwith\x1Fdelimiter");
        decoded[1].ToString().Should().Be("42");
        decoded[2].ToString().Should().Be("another%with%percent");
    }

    [Fact]
    public void EncodeSort_And_DecodeSort_WithPercent1FPattern_PreservesExactValue()
    {
        var sortFields = new List<FieldValue>
        {
            FieldValue.String("%1F"),
            FieldValue.String("%251F"),
            FieldValue.String("normal")
        };

        string? cursor = ElasticsearchCursorHelper.EncodeSort(sortFields);
        var decoded = ElasticsearchCursorHelper.DecodeSort(cursor);

        decoded.Should().NotBeNull();
        decoded!.Length.Should().Be(3);
        decoded[0].ToString().Should().Be("%1F");
        decoded[1].ToString().Should().Be("%251F");
        decoded[2].ToString().Should().Be("normal");
    }

    [Fact]
    public void EncodeSort_ByDefaultUsesHmac_TamperedCursorThrowsInvalidPaginationCursorException()
    {
        var sortFields = new List<FieldValue> { FieldValue.Long(100), FieldValue.String("sec-test") };
        string? cursor = ElasticsearchCursorHelper.EncodeSort(sortFields);
        cursor.Should().NotBeNull();

        // Tamper with the cursor payload
        var chars = cursor!.ToCharArray();
        chars[^5] = chars[^5] == 'A' ? 'B' : 'A';
        var tampered = new string(chars);

        var act = () => ElasticsearchCursorHelper.DecodeSort(tampered);
        act.Should().Throw<InvalidPaginationCursorException>();
    }

    [Fact]
    public void DecodeSort_WhenUnsignedBase64Provided_ThrowsInvalidPaginationCursorException()
    {
        var rawBase64 = Base64CursorEncoder.Default.Encode("100\x1Fmalicious_data");

        // Default decoder expects HMAC signed tokens; unsigned Base64 must throw InvalidPaginationCursorException
        var act = () => ElasticsearchCursorHelper.DecodeSort(rawBase64);
        act.Should().Throw<InvalidPaginationCursorException>();
    }

    [Fact]
    public void DefaultEncoder_WhenOverridden_UsesConfiguredEncoder()
    {
        var original = ElasticsearchCursorHelper.DefaultEncoder;
        try
        {
            var custom = Substitute.For<ICursorEncoder>();
            custom.Encode(Arg.Any<string>()).Returns("CUSTOM_GLOBAL_ENC");
            custom.Decode("CUSTOM_GLOBAL_ENC").Returns("FV2\u001Fl:123");

            ElasticsearchCursorHelper.DefaultEncoder = custom;

            var sort = new List<FieldValue> { FieldValue.Long(123) };
            var encoded = ElasticsearchCursorHelper.EncodeSort(sort);
            encoded.Should().Be("CUSTOM_GLOBAL_ENC");

            var decoded = ElasticsearchCursorHelper.DecodeSort("CUSTOM_GLOBAL_ENC");
            decoded.Should().NotBeNull();
            decoded![0].ToString().Should().Be("123");
        }
        finally
        {
            ElasticsearchCursorHelper.DefaultEncoder = original;
        }
    }

    private static int? GetDescriptorSize<T>(SearchRequestDescriptor<T> descriptor)
    {
        var client = new ElasticsearchClient();
        var stream = new System.IO.MemoryStream();
        client.RequestResponseSerializer.Serialize(descriptor, stream);
        var json = System.Text.Encoding.UTF8.GetString(stream.ToArray());
        var jdoc = System.Text.Json.JsonDocument.Parse(json);
        if (jdoc.RootElement.TryGetProperty("size", out var sizeProp))
            return sizeProp.GetInt32();
        return null;
    }

    private static IReadOnlyCollection<FieldValue>? GetDescriptorSearchAfter<T>(SearchRequestDescriptor<T> descriptor)
    {
        var client = new ElasticsearchClient();
        var stream = new System.IO.MemoryStream();
        client.RequestResponseSerializer.Serialize(descriptor, stream);
        var json = System.Text.Encoding.UTF8.GetString(stream.ToArray());
        var jdoc = System.Text.Json.JsonDocument.Parse(json);
        if (jdoc.RootElement.TryGetProperty("search_after", out var searchAfterProp))
        {
            var arr = new List<FieldValue>();
            foreach (var element in searchAfterProp.EnumerateArray())
            {
                if (element.ValueKind == System.Text.Json.JsonValueKind.Number)
                    arr.Add(FieldValue.Long(element.GetInt64()));
                else if (element.ValueKind == System.Text.Json.JsonValueKind.String)
                    arr.Add(FieldValue.String(element.GetString()!));
            }
            return arr;
        }
        return null;
    }

    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
    };

    private static SearchResponse<T> CreateSearchResponse<T>(IReadOnlyCollection<Hit<T>> hits)
    {
        var hitsJson = System.Text.Json.JsonSerializer.Serialize(hits.Select(h => new { _id = "1", _source = h.Source, sort = h.Sort }), JsonOptions);
        var json = "{\"hits\":{\"hits\":" + hitsJson + "}}";
        var stream = new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
        var client = new ElasticsearchClient();
        return client.RequestResponseSerializer.Deserialize<SearchResponse<T>>(stream)!;
    }

    private static Hit<T> CreateHit<T>(T source, IReadOnlyCollection<FieldValue> sort)
    {
        var sourceJson = System.Text.Json.JsonSerializer.Serialize(source, JsonOptions);
        var sortJson = System.Text.Json.JsonSerializer.Serialize(sort, JsonOptions);
        var json = "{\"_id\":\"1\",\"_source\":" + sourceJson + ",\"sort\":" + sortJson + "}";
        var stream = new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
        var client = new ElasticsearchClient();
        return client.RequestResponseSerializer.Deserialize<Hit<T>>(stream)!;
    }

    [Fact]
    public void EncodeAndDecodeSort_WhenDefaultEncoderIsNullAndFieldIsNull_UsesFallbackEncoderAndEmptyString()
    {
        var originalDefault = ElasticsearchCursorHelper.DefaultEncoder;
        try
        {
            ElasticsearchCursorHelper.DefaultEncoder = null!;
            var encoded = ElasticsearchCursorHelper.EncodeSort(new[] { FieldValue.Null, FieldValue.String("ok") });
            encoded.Should().NotBeNullOrWhiteSpace();

            var decoded = ElasticsearchCursorHelper.DecodeSort(encoded);
            decoded.Should().NotBeNull();
            decoded!.Length.Should().Be(2);
        }
        finally
        {
            ElasticsearchCursorHelper.DefaultEncoder = originalDefault;
        }
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"hits\":{}}")]
    public void ToCursorPagedList_WhenSearchResponseHasNullHitsMetadataOrNullHits_ReturnsEmptyCursorPagedList(string rawJson)
    {
        var stream = new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(rawJson));
        var client = new ElasticsearchClient();
        var emptyResponse = client.RequestResponseSerializer.Deserialize<SearchResponse<TestDoc>>(stream)!;

        var result = emptyResponse.ToCursorPagedList(new CursorPaginationParameters { First = 5 });

        result.Should().BeEmpty();
        result.HasNextPage.Should().BeFalse();
        result.StartCursor.Should().BeNull();
        result.EndCursor.Should().BeNull();
    }

    [Fact]
    public void EncodeAndDecodeSort_PreservesExactFieldValueTypes_AcrossNumericStringBoolNullDateGuid()
    {
        var dto = new DateTimeOffset(2026, 5, 1, 14, 30, 15, 123, TimeSpan.Zero);
        var guid = Guid.Parse("11223344-5566-7788-99aa-bbccddeeff00");

        var sortFields = new List<FieldValue>
        {
            FieldValue.String("12345"),
            FieldValue.String("true"),
            FieldValue.String("3.14"),
            FieldValue.Double(42.0),
            FieldValue.Long(42L),
            FieldValue.Boolean(false),
            FieldValue.Null,
            FieldValue.String(dto.ToString("O")),
            FieldValue.String(guid.ToString("D"))
        };

        string? cursor = ElasticsearchCursorHelper.EncodeSort(sortFields);
        cursor.Should().NotBeNullOrWhiteSpace();

        var decoded = ElasticsearchCursorHelper.DecodeSort(cursor)!;
        decoded.Length.Should().Be(9);

        decoded[0].IsString.Should().BeTrue();
        decoded[0].TryGetString(out var s0).Should().BeTrue();
        s0.Should().Be("12345");

        decoded[1].IsString.Should().BeTrue();
        decoded[1].TryGetString(out var s1).Should().BeTrue();
        s1.Should().Be("true");

        decoded[2].IsString.Should().BeTrue();
        decoded[2].TryGetString(out var s2).Should().BeTrue();
        s2.Should().Be("3.14");

        decoded[3].IsDouble.Should().BeTrue();
        decoded[3].TryGetDouble(out var d3).Should().BeTrue();
        d3.Should().Be(42.0);

        decoded[4].IsLong.Should().BeTrue();
        decoded[4].TryGetLong(out var l4).Should().BeTrue();
        l4.Should().Be(42L);

        decoded[5].IsBool.Should().BeTrue();
        decoded[5].TryGetBool(out var b5).Should().BeTrue();
        b5.Should().BeFalse();

        decoded[6].IsNull.Should().BeTrue();

        decoded[7].IsString.Should().BeTrue();
        decoded[7].TryGetString(out var s7).Should().BeTrue();
        DateTimeOffset.Parse(s7!, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind).Should().Be(dto);

        decoded[8].IsString.Should().BeTrue();
        decoded[8].TryGetString(out var s8).Should().BeTrue();
        Guid.Parse(s8!).Should().Be(guid);
    }

    [Fact]
    public async System.Threading.Tasks.Task DecodeSortAsync_And_ApplyCursorPaginationAsync_InvokeEncoderDecodeAsync()
    {
        var mockEncoder = Substitute.For<ICursorEncoder>();
        mockEncoder.DecodeAsync("ASYNC_CUR", Arg.Any<System.Threading.CancellationToken>())
            .Returns(new System.Threading.Tasks.ValueTask<string?>("FV2P\x1Fpit-abc-123\x1Fl:99\x1Fs:007"));

        var decoded = await ElasticsearchCursorHelper.DecodeSortAsync("ASYNC_CUR", mockEncoder);
        decoded.Should().NotBeNull();
        decoded!.Length.Should().Be(2);
        decoded[0].IsLong.Should().BeTrue();
        decoded[1].IsString.Should().BeTrue();

        var descriptor = new SearchRequestDescriptor<TestDoc>();
        await descriptor.ApplyCursorPaginationAsync(
            new CursorPaginationParameters { First = 10, After = "ASYNC_CUR" },
            encoder: mockEncoder,
            keepAlive: "5m");

        await mockEncoder.Received(2).DecodeAsync("ASYNC_CUR", Arg.Any<System.Threading.CancellationToken>());

        var client = new ElasticsearchClient();
        using var ms = new System.IO.MemoryStream();
        client.RequestResponseSerializer.Serialize(descriptor, ms);
        var json = System.Text.Encoding.UTF8.GetString(ms.ToArray());
        json.Should().Contain("\"pit-abc-123\"");
        json.Should().Contain("\"search_after\":[99,\"007\"]");
    }

    [Fact]
    public void CreateShardDocTieBreaker_RespectsForwardAndBackwardDirections()
    {
        var forwardTieBreaker = ElasticsearchCursorPaginationExtensions.CreateShardDocTieBreaker(
            new CursorPaginationParameters { First = 10 });
        var backwardTieBreaker = ElasticsearchCursorPaginationExtensions.CreateShardDocTieBreaker(
            new CursorPaginationParameters { Last = 10 });

        var client = new ElasticsearchClient();
        string SerializeSort(SortOptions sort)
        {
            using var ms = new System.IO.MemoryStream();
            client.RequestResponseSerializer.Serialize(sort, ms);
            return System.Text.Encoding.UTF8.GetString(ms.ToArray());
        }

        SerializeSort(forwardTieBreaker).Should().Contain("\"_shard_doc\"").And.Contain("\"asc\"");
        SerializeSort(backwardTieBreaker).Should().Contain("\"_shard_doc\"").And.Contain("\"desc\"");
    }

    [Fact]
    public void ToCursorPagedList_TotalHitsRelation_EqVsGte_RespectsExactCountSemantics()
    {
        var client = new ElasticsearchClient();
        var exactJson = """
            {
              "pit_id": "pit-xyz-99",
              "hits": {
                "total": { "value": 42, "relation": "eq" },
                "hits": [
                  { "_id": "1", "_source": { "id": 1, "title": "A" }, "sort": [1, 0] }
                ]
              }
            }
            """;
        using var exactStream = new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(exactJson));
        var exactResponse = client.RequestResponseSerializer.Deserialize<SearchResponse<TestDoc>>(exactStream)!;

        exactResponse.TryGetExactTotalHits(out long exactTotal).Should().BeTrue();
        exactTotal.Should().Be(42);
        exactResponse.IsTotalCountApproximate().Should().BeFalse();

        var exactList = exactResponse.ToCursorPagedList(new CursorPaginationParameters { First = 10 });
        exactList.Should().BeOfType<CountedCursorPagedList<TestDoc>>();
        ((ICountedCursorPagedList<TestDoc>)exactList).ExactTotalCount.Should().Be(42);

        var (_, decodedPit) = ElasticsearchCursorHelper.DecodeSortWithPit(exactList.EndCursor);
        decodedPit.Should().Be("pit-xyz-99");

        var approxJson = """
            {
              "hits": {
                "total": { "value": 10000, "relation": "gte" },
                "hits": [
                  { "_id": "1", "_source": { "id": 1, "title": "A" }, "sort": [1] }
                ]
              }
            }
            """;
        using var approxStream = new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(approxJson));
        var approxResponse = client.RequestResponseSerializer.Deserialize<SearchResponse<TestDoc>>(approxStream)!;

        approxResponse.TryGetExactTotalHits(out _).Should().BeFalse();
        approxResponse.IsTotalCountApproximate().Should().BeTrue();

        var approxList = approxResponse.ToCursorPagedList(new CursorPaginationParameters { First = 10 });
        approxList.Should().NotBeAssignableTo<ICountedCursorPagedList<TestDoc>>();
    }

    [Fact]
    public void BackwardNavigation_LastAndBefore_ReversesItemsAndSetsPaginationFlags()
    {
        var hits = new List<Hit<TestDoc>>
        {
            CreateHit(new TestDoc { Id = 10, Title = "Doc 10" }, new FieldValue[] { FieldValue.Long(10) }),
            CreateHit(new TestDoc { Id = 9, Title = "Doc 9" }, new FieldValue[] { FieldValue.Long(9) }),
            CreateHit(new TestDoc { Id = 8, Title = "Doc 8" }, new FieldValue[] { FieldValue.Long(8) })
        };

        var beforeCursor = ElasticsearchCursorHelper.EncodeSort(new[] { FieldValue.Long(11) });
        var response = CreateSearchResponse(hits);
        var parameters = new CursorPaginationParameters { Last = 2, Before = beforeCursor };

        var descriptor = new SearchRequestDescriptor<TestDoc>().ApplyCursorPagination(parameters);
        GetDescriptorSearchAfter(descriptor).Should().ContainSingle().Which.ToString().Should().Be("11");

        var page = response.ToCursorPagedList(parameters);
        page.Count.Should().Be(2);
        page[0].Id.Should().Be(9);
        page[1].Id.Should().Be(10);
        page.HasPreviousPage.Should().BeTrue();
        page.HasNextPage.Should().BeTrue();

        var startSort = ElasticsearchCursorHelper.DecodeSort(page.StartCursor);
        var endSort = ElasticsearchCursorHelper.DecodeSort(page.EndCursor);
        startSort![0].ToString().Should().Be("9");
        endSort![0].ToString().Should().Be("10");
    }

    [Fact]
    public async Task CursorHelper_EdgeFormatsAndPitEmptyGuards_WorkDeterministically()
    {
        // EncodeSort with empty pitId omits pitId prefix
        var fields = new FieldValue[] { FieldValue.Boolean(true), FieldValue.Double(-0.0), FieldValue.String("ok") };
        var encodedNoPit = ElasticsearchCursorHelper.EncodeSort(fields, pitId: "");
        encodedNoPit.Should().NotBeNullOrWhiteSpace();
        var (decodedNoPit, noPit) = await ElasticsearchCursorHelper.DecodeSortWithPitAsync(encodedNoPit);
        noPit.Should().BeNull();
        decodedNoPit.Should().HaveCount(3);
        decodedNoPit![0].IsBool.Should().BeTrue();
        decodedNoPit[0].TryGetBool(out var bTrue).Should().BeTrue();
        bTrue.Should().BeTrue();
        decodedNoPit[2].ToString().Should().Be("ok");

        // EncodeSort + DecodeSortWithPitAsync with special chars (\x1F and %) in pitId
        var specialPit = "pit%id\u001Fwith%sep";
        var encodedWithPit = ElasticsearchCursorHelper.EncodeSort(new[] { FieldValue.Long(42) }, pitId: specialPit);
        var (decodedWithPit, roundtrippedPit) = await ElasticsearchCursorHelper.DecodeSortWithPitAsync(encodedWithPit);
        roundtrippedPit.Should().Be(specialPit);
        decodedWithPit!.Single().ToString().Should().Be("42");

        // DecodeSortWithPitAsync(null / empty / whitespace) does NOT invoke encoder
        var spyEncoder = Substitute.For<ICursorEncoder>();
        foreach (var blank in new[] { (string?)null, "", "   " })
        {
            var (s, p) = await ElasticsearchCursorHelper.DecodeSortWithPitAsync(blank, spyEncoder);
            s.Should().BeNull();
            p.Should().BeNull();
        }
        await spyEncoder.DidNotReceiveWithAnyArgs().DecodeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());

        // DecodeAsync returning null or empty yields (null, null)
        spyEncoder.DecodeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<string?>(null), ValueTask.FromResult<string?>(string.Empty));
        (await ElasticsearchCursorHelper.DecodeSortWithPitAsync("opaque1", spyEncoder)).Should().Be(((FieldValue[]?)null, (string?)null));
        (await ElasticsearchCursorHelper.DecodeSortWithPitAsync("opaque2", spyEncoder)).Should().Be(((FieldValue[]?)null, (string?)null));

        // Legacy untagged double & bool fallback: rejected by default (fail-closed), accepted only when opted in
        var untaggedCursor = HmacCursorEncoder.DevelopmentDefault.Encode("3.5\u001Ffalse\u001F77\u001Fabc");
        Assert.Throws<InvalidPaginationCursorException>(() => ElasticsearchCursorHelper.DecodeSort(untaggedCursor));
        var legacyValues = ElasticsearchCursorHelper.DecodeSort(untaggedCursor, encoder: null, acceptLegacyCursors: true);
        legacyValues.Should().NotBeNull();
        legacyValues!.Should().HaveCount(4);

        var asyncLegacyValues = await ElasticsearchCursorHelper.DecodeSortAsync(untaggedCursor, encoder: null, acceptLegacyCursors: true);
        asyncLegacyValues.Should().NotBeNull();
        asyncLegacyValues!.Should().HaveCount(4);

        // Fallback FieldValue kind (e.g. Null & default) + invalid FV2 tag errors
        var fallbackEncoded = ElasticsearchCursorHelper.EncodeSort(new[] { FieldValue.Null, default(FieldValue) });
        fallbackEncoded.Should().NotBeNull();

        foreach (var (badTag, expectedSubstr) in new[]
        {
            ("l:badint", "Invalid Int64"),
            ("d:baddouble", "Invalid Double"),
            ("x:badhex", "Unrecognized")
        })
        {
            var badCursor = HmacCursorEncoder.DevelopmentDefault.Encode($"FV2\u001F{badTag}");
            var ex = Assert.Throws<InvalidPaginationCursorException>(() => ElasticsearchCursorHelper.DecodeSort(badCursor));
            ex.Message.Should().Contain(expectedSubstr);
            ex.OpaqueCursor.Should().Be(badCursor);
        }

        // Truncated FV2 (< 2 parts) and FV2P (< 3 parts) rejected by default, fall back only when legacy enabled
        var shortFv2 = HmacCursorEncoder.DevelopmentDefault.Encode("FV2");
        Assert.Throws<InvalidPaginationCursorException>(() => ElasticsearchCursorHelper.DecodeSort(shortFv2));
        ElasticsearchCursorHelper.DecodeSort(shortFv2, encoder: null, acceptLegacyCursors: true)!.Single().ToString().Should().Be("FV2");
        var shortFv2P = HmacCursorEncoder.DevelopmentDefault.Encode("FV2P\u001FonlyPit");
        Assert.Throws<InvalidPaginationCursorException>(() => ElasticsearchCursorHelper.DecodeSort(shortFv2P));
        ElasticsearchCursorHelper.DecodeSort(shortFv2P, encoder: null, acceptLegacyCursors: true).Should().HaveCount(2);
    }

    [Fact]
    public async Task PaginationExtensions_PitOverrideGuardsNullSourcesAndTotalHitsEdges_AreVerified()
    {
        // ApplyCursorPaginationAsync null descriptor throws ArgumentNullException("descriptor")
        SearchRequestDescriptor<TestDoc> nullDesc = null!;
        var nullDescEx = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await nullDesc.ApplyCursorPaginationAsync<TestDoc>(new CursorPaginationParameters { First = 5 }));
        nullDescEx.ParamName.Should().Be("descriptor");

        var client = new ElasticsearchClient();
        string SerializeDesc(SearchRequestDescriptor<TestDoc> d)
        {
            using var ms = new System.IO.MemoryStream();
            client.RequestResponseSerializer.Serialize(d, ms);
            return System.Text.Encoding.UTF8.GetString(ms.ToArray());
        }

        // Sync ApplyCursorPagination uses cursor's PIT when present
        var pitCursor = ElasticsearchCursorHelper.EncodeSort(new[] { FieldValue.Long(10) }, pitId: "cursor-pit-sync");
        var syncDesc = new SearchRequestDescriptor<TestDoc>()
            .ApplyCursorPagination(new CursorPaginationParameters { First = 5, After = pitCursor });
        var syncJson = SerializeDesc(syncDesc);
        syncJson.Should().Contain("\"cursor-pit-sync\"");
        GetDescriptorSize(syncDesc).Should().Be(6);

        // Async ApplyCursorPaginationAsync with explicit pitId overrides cursor's PIT + Before/Last support
        var asyncDesc = await new SearchRequestDescriptor<TestDoc>()
            .ApplyCursorPaginationAsync(
                new CursorPaginationParameters { Last = 4, Before = pitCursor },
                pitId: "explicit-pit-async",
                keepAlive: "5m");
        var asyncJson = SerializeDesc(asyncDesc);
        asyncJson.Should().Contain("\"explicit-pit-async\"").And.Contain("\"5m\"").And.NotContain("cursor-pit-sync");
        GetDescriptorSize(asyncDesc).Should().Be(5);

        // Null encoder decode yields SearchAfter == null; max default pageSize == 100 -> Size == 101
        var nullDecodeEncoder = Substitute.For<ICursorEncoder>();
        nullDecodeEncoder.DecodeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(ValueTask.FromResult<string?>(null));
        var emptyDecodeDesc = await new SearchRequestDescriptor<TestDoc>()
            .ApplyCursorPaginationAsync(
                new CursorPaginationParameters { First = 100, After = "ignored" },
                encoder: nullDecodeEncoder);
        GetDescriptorSearchAfter(emptyDecodeDesc).Should().BeNull();
        GetDescriptorSize(emptyDecodeDesc).Should().Be(101);

        // CreateShardDocTieBreaker with Desc for both First and Last
        var descForFirst = ElasticsearchCursorPaginationExtensions.CreateShardDocTieBreaker(
            new CursorPaginationParameters { First = 5 }, SortOrder.Desc);
        var descForLast = ElasticsearchCursorPaginationExtensions.CreateShardDocTieBreaker(
            new CursorPaginationParameters { Last = 5 }, SortOrder.Desc);
        string SerializeSortOpt(SortOptions s)
        {
            using var ms = new System.IO.MemoryStream();
            client.RequestResponseSerializer.Serialize(s, ms);
            return System.Text.Encoding.UTF8.GetString(ms.ToArray());
        }
        SerializeSortOpt(descForFirst).Should().Contain("\"desc\"");
        SerializeSortOpt(descForLast).Should().Contain("\"asc\"");

        // TryGetExactTotalHits & IsTotalCountApproximate null guards and Total == null / raw long
        Assert.Throws<ArgumentNullException>(() => ElasticsearchCursorPaginationExtensions.TryGetExactTotalHits<TestDoc>(null!, out _))
            .ParamName.Should().Be("response");
        Assert.Throws<ArgumentNullException>(() => ElasticsearchCursorPaginationExtensions.IsTotalCountApproximate<TestDoc>(null!))
            .ParamName.Should().Be("response");

        var nullTotalsJson = "{\"took\":1,\"timed_out\":false,\"hits\":{\"hits\":[{\"_id\":\"1\",\"_source\":{\"id\":1,\"title\":\"A\"},\"sort\":[1]},{\"_id\":\"2\",\"sort\":[2]}]}}";
        var nullTotalsResp = client.RequestResponseSerializer.Deserialize<SearchResponse<TestDoc>>(
            new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(nullTotalsJson)))!;

        nullTotalsResp.TryGetExactTotalHits(out var noTotal).Should().BeFalse();
        noTotal.Should().Be(0);
        nullTotalsResp.IsTotalCountApproximate().Should().BeFalse();

        // Hit with null _source is excluded cleanly
        var pagedNoSource = nullTotalsResp.ToCursorPagedList(new CursorPaginationParameters { First = 5 });
        pagedNoSource.Should().ContainSingle(d => d.Id == 1);

        // Last without Before -> HasNextPage == false, HasPreviousPage == hasMore
        var pagedLastNoBefore = nullTotalsResp.ToCursorPagedList(new CursorPaginationParameters { Last = 1 });
        pagedLastNoBefore.HasNextPage.Should().BeFalse();
        pagedLastNoBefore.HasPreviousPage.Should().BeTrue();
        pagedLastNoBefore.Should().ContainSingle(d => d.Id == 1);

        // Last WITH Before when count <= pageSize -> HasPreviousPage == false, HasNextPage == true
        var pagedLastWithBefore = nullTotalsResp.ToCursorPagedList(
            new CursorPaginationParameters { Last = 5, Before = pitCursor });
        pagedLastWithBefore.HasPreviousPage.Should().BeFalse();
        pagedLastWithBefore.HasNextPage.Should().BeTrue();

        // Raw long "total": 15 in ES response
        var rawLongTotalJson = "{\"took\":1,\"timed_out\":false,\"hits\":{\"total\":15,\"hits\":[{\"_id\":\"1\",\"_source\":{\"id\":1,\"title\":\"A\"},\"sort\":[1]}]}}";
        var rawLongResp = client.RequestResponseSerializer.Deserialize<SearchResponse<TestDoc>>(
            new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(rawLongTotalJson)))!;
        rawLongResp.TryGetExactTotalHits(out var exact15).Should().BeTrue();
        exact15.Should().Be(15);
        rawLongResp.IsTotalCountApproximate().Should().BeFalse();
        var counted = rawLongResp.ToCursorPagedList(new CursorPaginationParameters { First = 5 });
        counted.Should().BeAssignableTo<ICountedCursorPagedList<TestDoc>>();
        ((ICountedCursorPagedList<TestDoc>)counted).TotalCount.Should().Be(15);
    }

    [Fact]
    public async Task BeforeWithoutLast_IsTreatedAsBackwardAcrossApplyTieBreakerAndToCursorPagedList()
    {
        var beforeCursor = ElasticsearchCursorHelper.EncodeSort(new[] { FieldValue.Long(11) });
        var beforeOnlyParams = new CursorPaginationParameters { Before = beforeCursor };

        // ApplyCursorPagination (sync & async) decodes Before even without Last
        var syncDesc = new SearchRequestDescriptor<TestDoc>().ApplyCursorPagination(beforeOnlyParams);
        GetDescriptorSearchAfter(syncDesc).Should().ContainSingle().Which.ToString().Should().Be("11");

        var asyncDesc = await new SearchRequestDescriptor<TestDoc>().ApplyCursorPaginationAsync(beforeOnlyParams);
        GetDescriptorSearchAfter(asyncDesc).Should().ContainSingle().Which.ToString().Should().Be("11");

        // CreateShardDocTieBreaker flips direction for Before-only
        var tie = ElasticsearchCursorPaginationExtensions.CreateShardDocTieBreaker(beforeOnlyParams, SortOrder.Asc);
        var client = new ElasticsearchClient();
        using var ms = new System.IO.MemoryStream();
        client.RequestResponseSerializer.Serialize(tie, ms);
        System.Text.Encoding.UTF8.GetString(ms.ToArray()).Should().Contain("\"desc\"");

        // ToCursorPagedList reverses hits for Before-only (default pageSize = 10)
        var hits = new List<Hit<TestDoc>>
        {
            CreateHit(new TestDoc { Id = 10, Title = "Doc 10" }, new FieldValue[] { FieldValue.Long(10) }),
            CreateHit(new TestDoc { Id = 9, Title = "Doc 9" }, new FieldValue[] { FieldValue.Long(9) })
        };
        var page = CreateSearchResponse(hits).ToCursorPagedList(beforeOnlyParams);
        page.Select(d => d.Id).Should().Equal(9, 10);
        page.HasNextPage.Should().BeTrue();
        page.HasPreviousPage.Should().BeFalse();
    }
}
