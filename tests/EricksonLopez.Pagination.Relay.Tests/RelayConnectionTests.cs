// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Text.Json;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Relay;
using Xunit;

namespace EricksonLopez.Pagination.Relay.Tests;

public class RelayConnectionTests
{
    private record Item(int Id, string Name);
    private record ItemDto(string Display);

    [Fact]
    public void ToRelayConnection_FromCursorPagedList_MapsNodesAndCursorsCorrectly()
    {
        var items = new List<Item>
        {
            new(1, "Item 1"),
            new(2, "Item 2"),
            new(3, "Item 3")
        };

        var cursorPagedList = new CursorPagedList<Item>(
            items: items,
            startCursor: "start_token",
            endCursor: "end_token",
            hasPreviousPage: false,
            hasNextPage: true);

        var connection = cursorPagedList.ToRelayConnection(item => $"cursor_{item.Id}");

        connection.Edges.Count.Should().Be(3);
        connection.Edges[0].Node.Id.Should().Be(1);
        connection.Edges[0].Cursor.Should().Be("cursor_1");
        connection.Edges[1].Node.Id.Should().Be(2);
        connection.Edges[1].Cursor.Should().Be("cursor_2");
        connection.Edges[2].Node.Id.Should().Be(3);
        connection.Edges[2].Cursor.Should().Be("cursor_3");

        connection.PageInfo.HasNextPage.Should().BeTrue();
        connection.PageInfo.HasPreviousPage.Should().BeFalse();
        connection.PageInfo.StartCursor.Should().Be("cursor_1");
        connection.PageInfo.EndCursor.Should().Be("cursor_3");
        connection.TotalCount.Should().BeNull();
    }

    [Fact]
    public void ToRelayConnection_WhenListIsEmpty_ReturnsNullBoundaryCursorsEvenIfListHadCursors()
    {
        var emptyList = new CursorPagedList<Item>(
            items: Array.Empty<Item>(),
            startCursor: "empty_start",
            endCursor: "empty_end",
            hasPreviousPage: false,
            hasNextPage: false);

        var connection = emptyList.ToRelayConnection(item => $"cursor_{item.Id}");

        connection.Edges.Should().BeEmpty();
        connection.PageInfo.HasNextPage.Should().BeFalse();
        connection.PageInfo.HasPreviousPage.Should().BeFalse();
        connection.PageInfo.StartCursor.Should().BeNull();
        connection.PageInfo.EndCursor.Should().BeNull();
    }

    [Fact]
    public void ToRelayConnection_WithNodeMapping_TransformsNodes()
    {
        var items = new List<Item> { new(10, "Widget"), new(20, "Gadget") };

        var cursorPagedList = new CursorPagedList<Item>(
            items: items,
            startCursor: "raw_start_token",
            endCursor: "raw_end_token",
            hasPreviousPage: true,
            hasNextPage: false);

        var connection = cursorPagedList.ToRelayConnection(
            nodeSelector: item => new ItemDto($"{item.Id}:{item.Name}"),
            cursorSelector: item => $"c_{item.Id}");

        connection.Edges.Count.Should().Be(2);
        connection.Edges[0].Node.Display.Should().Be("10:Widget");
        connection.Edges[0].Cursor.Should().Be("c_10");
        connection.Edges[1].Node.Display.Should().Be("20:Gadget");
        connection.Edges[1].Cursor.Should().Be("c_20");

        connection.PageInfo.HasNextPage.Should().BeFalse();
        connection.PageInfo.HasPreviousPage.Should().BeTrue();
        connection.PageInfo.StartCursor.Should().Be("c_10");
        connection.PageInfo.EndCursor.Should().Be("c_20");
    }

    [Fact]
    public void ToRelayConnection_WithNodeMapping_WhenEmpty_ReturnsNullBoundaryCursors()
    {
        var emptyList = new CursorPagedList<Item>(
            items: Array.Empty<Item>(),
            startCursor: "fallback_start",
            endCursor: "fallback_end",
            hasPreviousPage: true,
            hasNextPage: false);

        var connection = emptyList.ToRelayConnection(
            nodeSelector: item => new ItemDto(item.Name),
            cursorSelector: item => item.Id.ToString());

        connection.Edges.Should().BeEmpty();
        connection.PageInfo.StartCursor.Should().BeNull();
        connection.PageInfo.EndCursor.Should().BeNull();
        connection.PageInfo.HasPreviousPage.Should().BeTrue();
        connection.PageInfo.HasNextPage.Should().BeFalse();
    }

    [Fact]
    public void ToRelayConnection_FromOffsetPagedList_MapsCorrectly()
    {
        var items = new List<Item> { new(1, "A"), new(2, "B") };
        var pagedList = PagedList<Item>.WithCount(items, new PaginationParameters { Page = 2, PageSize = 2 }, 50);

        var connection = pagedList.ToRelayConnection(item => $"offset_{item.Id}");

        connection.Edges.Count.Should().Be(2);
        connection.PageInfo.HasNextPage.Should().BeTrue();
        connection.PageInfo.HasPreviousPage.Should().BeTrue();
        connection.PageInfo.StartCursor.Should().Be("offset_1");
        connection.PageInfo.EndCursor.Should().Be("offset_2");
        connection.TotalCount.Should().Be(50);
    }

    [Fact]
    public void ToRelayConnection_FromEmptyOffsetPagedList_MapsNullCursors()
    {
        var emptyPagedList = PagedList<Item>.WithCount(Array.Empty<Item>(), new PaginationParameters { Page = 1, PageSize = 10 }, 0);

        var connection = emptyPagedList.ToRelayConnection(item => $"offset_{item.Id}");

        connection.Edges.Should().BeEmpty();
        connection.PageInfo.HasNextPage.Should().BeFalse();
        connection.PageInfo.HasPreviousPage.Should().BeFalse();
        connection.PageInfo.StartCursor.Should().BeNull();
        connection.PageInfo.EndCursor.Should().BeNull();
        connection.TotalCount.Should().Be(0);
    }

    [Fact]
    public void NullGuards_ThrowArgumentNullException()
    {
        ICursorPagedList<Item>? nullCursorList = null;
        IPagedList<Item>? nullOffsetList = null;
        Func<Item, string>? nullCursorSelector = null;
        Func<Item, ItemDto>? nullNodeSelector = null;

        var validCursorList = new CursorPagedList<Item>(Array.Empty<Item>(), null, null, false, false);
        var validOffsetList = PagedList<Item>.WithCount(Array.Empty<Item>(), new PaginationParameters { Page = 1, PageSize = 10 }, 0);
        Func<Item, string> validCursorSelector = i => i.Id.ToString();
        Func<Item, ItemDto> validNodeSelector = i => new ItemDto(i.Name);

        var act1 = () => nullCursorList!.ToRelayConnection(validCursorSelector);
        act1.Should().Throw<ArgumentNullException>().WithParameterName("list");

        var act2 = () => validCursorList.ToRelayConnection(nullCursorSelector!);
        act2.Should().Throw<ArgumentNullException>().WithParameterName("cursorSelector");

        var act3 = () => nullCursorList!.ToRelayConnection(validNodeSelector, validCursorSelector);
        act3.Should().Throw<ArgumentNullException>().WithParameterName("list");

        var act4 = () => validCursorList.ToRelayConnection(nullNodeSelector!, validCursorSelector);
        act4.Should().Throw<ArgumentNullException>().WithParameterName("nodeSelector");

        var act5 = () => validCursorList.ToRelayConnection(validNodeSelector, nullCursorSelector!);
        act5.Should().Throw<ArgumentNullException>().WithParameterName("cursorSelector");

        var act6 = () => nullOffsetList!.ToRelayConnection(validCursorSelector);
        act6.Should().Throw<ArgumentNullException>().WithParameterName("list");

        var act7 = () => validOffsetList.ToRelayConnection(nullCursorSelector!);
        act7.Should().Throw<ArgumentNullException>().WithParameterName("cursorSelector");

        var act8 = () => new Edge<string>("node", null!);
        act8.Should().Throw<ArgumentNullException>().WithParameterName("cursor");

        var act9 = () => new Connection<string>(null!, new PageInfo());
        act9.Should().Throw<ArgumentNullException>().WithParameterName("edges");

        var act10 = () => new Connection<string>(Array.Empty<Edge<string>>(), null!);
        act10.Should().Throw<ArgumentNullException>().WithParameterName("pageInfo");
    }

    [Fact]
    public void PageInfo_Properties_CanBeSetAndRead()
    {
        var pageInfo = new PageInfo
        {
            HasNextPage = true,
            HasPreviousPage = false,
            StartCursor = "cur_start",
            EndCursor = "cur_end"
        };

        pageInfo.HasNextPage.Should().BeTrue();
        pageInfo.HasPreviousPage.Should().BeFalse();
        pageInfo.StartCursor.Should().Be("cur_start");
        pageInfo.EndCursor.Should().Be("cur_end");
    }

    private static readonly JsonSerializerOptions CamelCaseOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    [Fact]
    public void Connection_JsonSerialization_UsesDefaultCamelCaseContractMatchingAspNetCore()
    {
        var edges = new List<Edge<Item>> { new(new Item(1, "Test"), "cursor1") };
        var pageInfo = new PageInfo { HasNextPage = true, HasPreviousPage = false, StartCursor = "cursor1", EndCursor = "cursor1" };
        var connection = new Connection<Item>(edges, pageInfo, totalCount: 1);

        string json = JsonSerializer.Serialize(connection);

        json.Should().Contain("\"edges\":");
        json.Should().Contain("\"node\":");
        json.Should().Contain("\"cursor\":\"cursor1\"");
        json.Should().Contain("\"pageInfo\":");
        json.Should().Contain("\"hasNextPage\":true");
        json.Should().Contain("\"hasPreviousPage\":false");
        json.Should().Contain("\"startCursor\":\"cursor1\"");
        json.Should().Contain("\"endCursor\":\"cursor1\"");
        json.Should().Contain("\"totalCount\":1");
    }

    [Fact]
    public void ToRelayConnection_WithCursorEncoder_EncodesEdgeAndBoundaryCursors()
    {
        var encoder = new HmacCursorEncoder("super-secret-signing-key-at-least-32-bytes-long");
        var items = new List<Item> { new(1, "Alpha"), new(2, "Beta") };
        var cursorList = new CursorPagedList<Item>(items, "raw1", "raw2", hasPreviousPage: false, hasNextPage: true);

        var connection = cursorList.ToRelayConnection(i => $"id:{i.Id}", encoder);

        connection.Edges.Count.Should().Be(2);
        connection.Edges[0].Cursor.Should().NotBe("id:1");
        encoder.Decode(connection.Edges[0].Cursor).Should().Be("id:1");
        encoder.Decode(connection.Edges[1].Cursor).Should().Be("id:2");
        connection.PageInfo.StartCursor.Should().Be(connection.Edges[0].Cursor);
        connection.PageInfo.EndCursor.Should().Be(connection.Edges[1].Cursor);

        var mapped = cursorList.ToRelayConnection(i => new ItemDto(i.Name), i => $"id:{i.Id}", encoder);
        mapped.Edges.Count.Should().Be(2);
        mapped.Edges[0].Node.Display.Should().Be("Alpha");
        mapped.Edges[1].Node.Display.Should().Be("Beta");
        encoder.Decode(mapped.Edges[0].Cursor).Should().Be("id:1");
        encoder.Decode(mapped.Edges[1].Cursor).Should().Be("id:2");
        mapped.PageInfo.StartCursor.Should().Be(mapped.Edges[0].Cursor);
        mapped.PageInfo.EndCursor.Should().Be(mapped.Edges[1].Cursor);
        mapped.PageInfo.HasPreviousPage.Should().BeFalse();
        mapped.PageInfo.HasNextPage.Should().BeTrue();
        mapped.TotalCount.Should().BeNull();

        var offsetList = PagedList<Item>.WithCount(items, new PaginationParameters { Page = 1, PageSize = 2 }, 10);
        var offsetConn = offsetList.ToRelayConnection(i => $"offset:{i.Id}", encoder);
        offsetConn.Edges.Count.Should().Be(2);
        offsetConn.Edges[0].Node.Id.Should().Be(1);
        offsetConn.Edges[1].Node.Id.Should().Be(2);
        encoder.Decode(offsetConn.Edges[0].Cursor).Should().Be("offset:1");
        encoder.Decode(offsetConn.Edges[1].Cursor).Should().Be("offset:2");
        offsetConn.PageInfo.StartCursor.Should().Be(offsetConn.Edges[0].Cursor);
        offsetConn.PageInfo.EndCursor.Should().Be(offsetConn.Edges[1].Cursor);
        offsetConn.PageInfo.HasPreviousPage.Should().BeFalse();
        offsetConn.PageInfo.HasNextPage.Should().BeTrue();
        offsetConn.TotalCount.Should().Be(10);
    }

    private sealed class NullReturningEncoder : ICursorEncoder
    {
        public string? Encode(string? plainText) => null;
        public string? Decode(string? opaqueCursor) => null;
        public System.Threading.Tasks.ValueTask<string?> DecodeAsync(string? opaqueCursor, System.Threading.CancellationToken cancellationToken = default)
            => default;
    }

    [Fact]
    public void ToRelayConnection_WithCursorEncoder_WhenSelectorOrEncoderReturnsNull_Throws()
    {
        var encoder = new HmacCursorEncoder("super-secret-signing-key-at-least-32-bytes-long");
        var nullEncoder = new NullReturningEncoder();
        var items = new List<Item> { new(1, "Alpha") };
        var cursorList = new CursorPagedList<Item>(items, null, null, false, false);
        var offsetList = PagedList<Item>.WithCount(items, new PaginationParameters { Page = 1, PageSize = 10 }, 1);

        Action actNullCursor1 = () => cursorList.ToRelayConnection(_ => null!, encoder);
        actNullCursor1.Should().Throw<ArgumentNullException>()
            .WithParameterName("rawCursor")
            .WithMessage("*Cursor selector returned null.*");

        Action actNullCursor2 = () => cursorList.ToRelayConnection(i => new ItemDto(i.Name), _ => null!, encoder);
        actNullCursor2.Should().Throw<ArgumentNullException>()
            .WithParameterName("rawCursor")
            .WithMessage("*Cursor selector returned null.*");

        Action actNullCursor3 = () => offsetList.ToRelayConnection(_ => null!, encoder);
        actNullCursor3.Should().Throw<ArgumentNullException>()
            .WithParameterName("rawCursor")
            .WithMessage("*Cursor selector returned null.*");

        Action actNullEncoded1 = () => cursorList.ToRelayConnection(i => i.Id.ToString(), nullEncoder);
        actNullEncoded1.Should().Throw<InvalidOperationException>()
            .WithMessage("Cursor encoder returned null for a non-null cursor payload.");

        Action actNullEncoded2 = () => cursorList.ToRelayConnection(i => new ItemDto(i.Name), i => i.Id.ToString(), nullEncoder);
        actNullEncoded2.Should().Throw<InvalidOperationException>()
            .WithMessage("Cursor encoder returned null for a non-null cursor payload.");

        Action actNullEncoded3 = () => offsetList.ToRelayConnection(i => i.Id.ToString(), nullEncoder);
        actNullEncoded3.Should().Throw<InvalidOperationException>()
            .WithMessage("Cursor encoder returned null for a non-null cursor payload.");
    }

    [Fact]
    public void Connection_WithoutTotalCount_SetsTotalCountToNull()
    {
        var connection = new Connection<Item>(Array.Empty<Edge<Item>>(), new PageInfo());
        connection.TotalCount.Should().BeNull();
    }

    [Fact]
    public void ToRelayConnection_WithCursorEncoder_WhenEmpty_ReturnsNullCursorsAndValidatesArgs()
    {
        var encoder = new HmacCursorEncoder("super-secret-signing-key-at-least-32-bytes-long");
        var emptyCursorList = new CursorPagedList<Item>(Array.Empty<Item>(), "stale1", "stale2", false, false);
        var emptyOffsetList = PagedList<Item>.WithCount(Array.Empty<Item>(), new PaginationParameters { Page = 1, PageSize = 10 }, 0);

        var c1 = emptyCursorList.ToRelayConnection(i => i.Id.ToString(), encoder);
        c1.PageInfo.StartCursor.Should().BeNull();
        c1.PageInfo.EndCursor.Should().BeNull();

        var c2 = emptyCursorList.ToRelayConnection(i => new ItemDto(i.Name), i => i.Id.ToString(), encoder);
        c2.PageInfo.StartCursor.Should().BeNull();
        c2.PageInfo.EndCursor.Should().BeNull();

        var c3 = emptyOffsetList.ToRelayConnection(i => i.Id.ToString(), encoder);
        c3.PageInfo.StartCursor.Should().BeNull();
        c3.PageInfo.EndCursor.Should().BeNull();

        ICursorPagedList<Item>? nullCursorList = null;
        IPagedList<Item>? nullOffsetList = null;
        ICursorEncoder? nullEncoder = null;

        Action act1 = () => nullCursorList!.ToRelayConnection(i => i.Id.ToString(), encoder);
        act1.Should().Throw<ArgumentNullException>().WithParameterName("list");
        Action act2 = () => emptyCursorList.ToRelayConnection(null!, encoder);
        act2.Should().Throw<ArgumentNullException>().WithParameterName("cursorSelector");
        Action act3 = () => emptyCursorList.ToRelayConnection(i => i.Id.ToString(), nullEncoder!);
        act3.Should().Throw<ArgumentNullException>().WithParameterName("cursorEncoder");

        Action act4 = () => nullCursorList!.ToRelayConnection(i => new ItemDto(i.Name), i => i.Id.ToString(), encoder);
        act4.Should().Throw<ArgumentNullException>().WithParameterName("list");
        Action act5 = () => emptyCursorList.ToRelayConnection<Item, ItemDto>(null!, i => i.Id.ToString(), encoder);
        act5.Should().Throw<ArgumentNullException>().WithParameterName("nodeSelector");
        Action act6 = () => emptyCursorList.ToRelayConnection(i => new ItemDto(i.Name), null!, encoder);
        act6.Should().Throw<ArgumentNullException>().WithParameterName("cursorSelector");
        Action act7 = () => emptyCursorList.ToRelayConnection(i => new ItemDto(i.Name), i => i.Id.ToString(), nullEncoder!);
        act7.Should().Throw<ArgumentNullException>().WithParameterName("cursorEncoder");

        Action act8 = () => nullOffsetList!.ToRelayConnection(i => i.Id.ToString(), encoder);
        act8.Should().Throw<ArgumentNullException>().WithParameterName("list");
        Action act9 = () => emptyOffsetList.ToRelayConnection(null!, encoder);
        act9.Should().Throw<ArgumentNullException>().WithParameterName("cursorSelector");
        Action act10 = () => emptyOffsetList.ToRelayConnection(i => i.Id.ToString(), nullEncoder!);
        act10.Should().Throw<ArgumentNullException>().WithParameterName("cursorEncoder");
    }

    [Fact]
    public void ToRelayConnection_WithCursorEncoder_WhenMultipleArgsNull_ThrowsForFirstParameter()
    {
        var encoder = new HmacCursorEncoder("super-secret-signing-key-at-least-32-bytes-long");
        var emptyCursorList = new CursorPagedList<Item>(Array.Empty<Item>(), null, null, false, false);
        ICursorPagedList<Item>? nullCursorList = null;
        IPagedList<Item>? nullOffsetList = null;

        Action act1 = () => nullCursorList!.ToRelayConnection(null!, encoder);
        act1.Should().Throw<ArgumentNullException>().WithParameterName("list");

        Action act2 = () => nullCursorList!.ToRelayConnection<Item, ItemDto>(null!, i => i.Id.ToString(), encoder);
        act2.Should().Throw<ArgumentNullException>().WithParameterName("list");

        Action act3 = () => emptyCursorList.ToRelayConnection<Item, ItemDto>(null!, null!, encoder);
        act3.Should().Throw<ArgumentNullException>().WithParameterName("nodeSelector");

        Action act4 = () => nullOffsetList!.ToRelayConnection(null!, encoder);
        act4.Should().Throw<ArgumentNullException>().WithParameterName("list");
    }
}
