// Copyright © Erickson Lopez. MIT License.
using System;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.Azure.Cosmos;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Pagination.Cosmos.Tests;

public sealed class Gate2Challenger2CosmosRegressionTests
{
    public sealed class CosmosDoc
    {
        public int Id { get; set; }
    }

    [Fact]
    public async Task ToCursorPagedListAsync_WhitespaceAfterCursor_ShouldNotForwardWhitespaceTokenToCosmos()
    {
        var encoder = new HmacCursorEncoder("0123456789abcdef0123456789abcdef");
        string? capturedToken = "UNSET";

        var iterator = Substitute.For<FeedIterator<CosmosDoc>>();
        iterator.HasMoreResults.Returns(false);

        var container = Substitute.For<Container>();
        container.GetItemQueryIterator<CosmosDoc>(
                Arg.Any<QueryDefinition>(),
                Arg.Do<string?>(t => capturedToken = t),
                Arg.Any<QueryRequestOptions>())
            .Returns(iterator);

        try
        {
            await container.ToCursorPagedListAsync<CosmosDoc>(
                new QueryDefinition("SELECT * FROM c"),
                new CursorPaginationParameters { After = "   " },
                encoder);

            capturedToken.Should().BeNull();
        }
        catch (InvalidPaginationCursorException)
        {
            // Also acceptable if rejected fail-closed as invalid cursor.
        }
    }
}
