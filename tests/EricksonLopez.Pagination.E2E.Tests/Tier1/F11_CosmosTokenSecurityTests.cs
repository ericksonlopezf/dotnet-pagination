// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Cosmos;
using Microsoft.Azure.Cosmos;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Pagination.E2E.Tests.Tier1;

/// <summary>
/// Tier 1: Feature Coverage for F11 — Cosmos DB Token Security.
/// </summary>
public class F11_CosmosTokenSecurityTests
{
    [Fact]
    public async Task F11_01_BackwardPagination_WithLast_ThrowsNotSupportedException()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");
        var parameters = new CursorPaginationParameters { Last = 10 };

        var act = () => container.ToCursorPagedListAsync<object>(query, parameters);
        var ex = await act.Should().ThrowAsync<NotSupportedException>();
        ex.WithMessage("*Backward pagination (Last/Before) is not supported*");
    }

    [Fact]
    public async Task F11_02_BackwardPagination_WithBefore_ThrowsNotSupportedException()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");
        var parameters = new CursorPaginationParameters { Before = "cursor-before-val" };

        var act = () => container.ToCursorPagedListAsync<object>(query, parameters);
        var ex = await act.Should().ThrowAsync<NotSupportedException>();
        ex.WithMessage("*Backward pagination (Last/Before) is not supported*");
    }

    [Fact]
    public async Task F11_03_MaxPageSize_CapsRequestedFirstParameter()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");
        var parameters = new CursorPaginationParameters { First = 100 };

        var feedIterator = Substitute.For<FeedIterator<string>>();
        var feedResponse = Substitute.For<FeedResponse<string>>();
        feedResponse.GetEnumerator().Returns(new List<string>().GetEnumerator());
        feedResponse.ContinuationToken.Returns((string?)null);

        feedIterator.HasMoreResults.Returns(true);
        feedIterator.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(feedResponse));

        container.GetItemQueryIterator<string>(
            queryDefinition: Arg.Any<QueryDefinition>(),
            continuationToken: Arg.Any<string>(),
            requestOptions: Arg.Is<QueryRequestOptions>(r => r.MaxItemCount == 25))
            .Returns(feedIterator);

        var result = await container.ToCursorPagedListAsync<string>(query, parameters, maxPageSize: 25);
        result.Should().NotBeNull();
    }

    [Fact]
    public async Task F11_04_ContinuationToken_IsEncodedIntoEndCursor()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");
        var parameters = new CursorPaginationParameters { First = 5 };

        var feedIterator = Substitute.For<FeedIterator<string>>();
        var feedResponse = Substitute.For<FeedResponse<string>>();
        var items = new List<string> { "item-1", "item-2" };
        feedResponse.GetEnumerator().Returns(items.GetEnumerator());
        feedResponse.ContinuationToken.Returns("raw-cosmos-continuation-token-xyz");

        feedIterator.HasMoreResults.Returns(true);
        feedIterator.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(feedResponse));

        container.GetItemQueryIterator<string>(
            queryDefinition: Arg.Any<QueryDefinition>(),
            continuationToken: Arg.Any<string>(),
            requestOptions: Arg.Any<QueryRequestOptions>())
            .Returns(feedIterator);

        var result = await container.ToCursorPagedListAsync<string>(query, parameters);

        result.Count.Should().Be(2);
        result.HasNextPage.Should().BeTrue();
        result.EndCursor.Should().NotBeNullOrEmpty();

        // EndCursor must decode back to the continuation token
        var decoded = HmacCursorEncoder.DevelopmentDefault.Decode(result.EndCursor);
        decoded.Should().Be("raw-cosmos-continuation-token-xyz");
    }

    [Fact]
    public async Task F11_05_EmptyResultSet_ReturnsEmptyListWithNullEndCursor()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");
        var parameters = new CursorPaginationParameters { First = 10 };

        var feedIterator = Substitute.For<FeedIterator<string>>();
        feedIterator.HasMoreResults.Returns(false);

        container.GetItemQueryIterator<string>(
            queryDefinition: Arg.Any<QueryDefinition>(),
            continuationToken: Arg.Any<string>(),
            requestOptions: Arg.Any<QueryRequestOptions>())
            .Returns(feedIterator);

        var result = await container.ToCursorPagedListAsync<string>(query, parameters);

        result.Count.Should().Be(0);
        result.HasNextPage.Should().BeFalse();
        result.EndCursor.Should().BeNull();
    }
}
