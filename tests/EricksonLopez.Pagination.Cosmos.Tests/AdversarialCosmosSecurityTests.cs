// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.Azure.Cosmos;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Pagination.Cosmos.Tests;

[Collection("CosmosDefaultEncoder")]
public class AdversarialCosmosSecurityTests
{
    private static HmacCursorEncoder CreateProductionEncoder(string secret = "SuperSecretEnterpriseKey_AdversarialChallenge2026!")
    {
        return new HmacCursorEncoder(secret);
    }

    [Fact]
    public async Task ContinuationToken_ForgedWithDevelopmentDefaultKey_RejectedByCustomProductionEncoder()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");
        var productionEncoder = CreateProductionEncoder();

        // Attacker creates a continuation token signed with the known development key
        var forgedToken = HmacCursorEncoder.DevelopmentDefault.Encode("{\"token\":\"+RID~mockToken==\"}");
        var parameters = new CursorPaginationParameters { After = forgedToken, First = 10 };

        // Act
        var act = async () => await container.ToCursorPagedListAsync<object>(query, parameters, cursorEncoder: productionEncoder);

        // Assert: Must reject forged token
        var ex = await act.Should().ThrowAsync<InvalidPaginationCursorException>();
        ex.Which.OpaqueCursor.Should().Be(forgedToken);
    }

    [Fact]
    public async Task ContinuationToken_ForgedWithUnsignedBase64_RejectedByCustomProductionEncoder()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");
        var productionEncoder = CreateProductionEncoder();

        // Attacker creates unsigned Base64 cursor
        var unsignedToken = Base64CursorEncoder.Default.Encode("{\"token\":\"+RID~mockToken==\"}");
        var parameters = new CursorPaginationParameters { After = unsignedToken, First = 10 };

        // Act
        var act = async () => await container.ToCursorPagedListAsync<object>(query, parameters, cursorEncoder: productionEncoder);

        // Assert: Must reject unsigned cursor
        var ex = await act.Should().ThrowAsync<InvalidPaginationCursorException>();
        ex.Which.OpaqueCursor.Should().Be(unsignedToken);
    }

    [Fact]
    public async Task ContinuationToken_TamperedPayloadOrSignature_RejectedByCustomProductionEncoder()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");
        var productionEncoder = CreateProductionEncoder();

        // Valid token signed with production encoder
        var validToken = productionEncoder.Encode("{\"token\":\"+RID~mockToken==\"}");

        // Tamper with one character
        ArgumentNullException.ThrowIfNull(validToken);
        var chars = validToken.ToCharArray();
        chars[^3] = chars[^3] == 'x' ? 'y' : 'x';
        var tamperedToken = new string(chars);

        var parameters = new CursorPaginationParameters { After = tamperedToken, First = 10 };

        // Act
        var act = async () => await container.ToCursorPagedListAsync<object>(query, parameters, cursorEncoder: productionEncoder);

        // Assert: Must reject tampered token
        await act.Should().ThrowAsync<InvalidPaginationCursorException>();
    }

    [Fact]
    public async Task ContinuationToken_WhenDefaultEncoderConfiguredGlobally_BlocksDevKeyForge()
    {
        var originalDefault = CosmosPaginationExtensions.DefaultEncoder;
        var productionEncoder = CreateProductionEncoder();
        try
        {
            CosmosPaginationExtensions.DefaultEncoder = productionEncoder;

            var container = Substitute.For<Container>();
            var query = new QueryDefinition("SELECT * FROM c");

            // Attacker attempts token signed with development default key
            var forgedToken = HmacCursorEncoder.DevelopmentDefault.Encode("{\"token\":\"+RID~mockToken==\"}");
            var parameters = new CursorPaginationParameters { After = forgedToken, First = 10 };

            var act = async () => await container.ToCursorPagedListAsync<object>(query, parameters);

            await act.Should().ThrowAsync<InvalidPaginationCursorException>();
        }
        finally
        {
            CosmosPaginationExtensions.DefaultEncoder = originalDefault;
        }
    }

    [Fact]
    public async Task ContinuationToken_WhenResolvedFromDI_BlocksDevKeyForge()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");
        var productionEncoder = CreateProductionEncoder();

        var sp = Substitute.For<IServiceProvider>();
        sp.GetService(typeof(ICursorEncoder)).Returns(productionEncoder);

        var forgedToken = HmacCursorEncoder.DevelopmentDefault.Encode("{\"token\":\"+RID~mockToken==\"}");
        var parameters = new CursorPaginationParameters { After = forgedToken, First = 10 };

        var act = async () => await container.ToCursorPagedListAsync<object>(query, parameters, sp);

        await act.Should().ThrowAsync<InvalidPaginationCursorException>();
    }

    [Theory]
    [InlineData("BeforeToken", null, "Backward pagination")]
    [InlineData(null, 5, "Backward pagination")]
    [InlineData("BeforeToken", 5, "Backward pagination")]
    public async Task BackwardPagination_AlwaysThrowsNotSupportedException(string? before, int? last, string messageSubstring)
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");
        var parameters = new CursorPaginationParameters
        {
            Before = before,
            Last = last
        };

        var act = async () => await container.ToCursorPagedListAsync<object>(query, parameters);
        var ex = await act.Should().ThrowAsync<NotSupportedException>();
        ex.Which.Message.Should().Contain(messageSubstring);
    }

    [Fact]
    public async Task LargeContinuationToken_CompressibleOver8Kb_RoundTripsWithHmac()
    {
        using var encoder = new HmacCursorEncoder("SuperSecretEnterpriseKey_CosmosLargeTokens_2026!");
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");

        // > 16 KB realistic Cosmos cross-partition continuation token
        var largeToken = "{\"token\":\"+RID:~AbCdEf123456==\",\"range\":{\"min\":\"\",\"max\":\"FF\"},\"filters\":" +
                         new string('x', 16_500) + "}";

        var firstResponse = Substitute.For<FeedResponse<string>>();
        firstResponse.GetEnumerator().Returns(_ => new List<string> { "doc1" }.GetEnumerator());
        firstResponse.ContinuationToken.Returns(largeToken);

        var firstIterator = Substitute.For<FeedIterator<string>>();
        firstIterator.HasMoreResults.Returns(true);
        firstIterator.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(firstResponse));

        var secondResponse = Substitute.For<FeedResponse<string>>();
        secondResponse.GetEnumerator().Returns(_ => new List<string> { "doc2" }.GetEnumerator());
        secondResponse.ContinuationToken.Returns((string?)null);

        var secondIterator = Substitute.For<FeedIterator<string>>();
        secondIterator.HasMoreResults.Returns(true);
        secondIterator.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(secondResponse));

        container.GetItemQueryIterator<string>(
            queryDefinition: Arg.Any<QueryDefinition>(),
            continuationToken: null,
            requestOptions: Arg.Any<QueryRequestOptions>())
            .Returns(firstIterator);

        container.GetItemQueryIterator<string>(
            queryDefinition: Arg.Any<QueryDefinition>(),
            continuationToken: largeToken,
            requestOptions: Arg.Any<QueryRequestOptions>())
            .Returns(secondIterator);

        var page1 = await container.ToCursorPagedListAsync<string>(
            query,
            new CursorPaginationParameters { First = 10 },
            cursorEncoder: encoder);

        page1.EndCursor.Should().NotBeNullOrWhiteSpace();
        page1.HasNextPage.Should().BeTrue();

        var page2 = await container.ToCursorPagedListAsync<string>(
            query,
            new CursorPaginationParameters { First = 10, After = page1.EndCursor },
            cursorEncoder: encoder);

        page2.Should().ContainSingle().Which.Should().Be("doc2");
        page2.HasNextPage.Should().BeFalse();
    }

    [Fact]
    public async Task LargeContinuationToken_IncompressibleOver16Kb_ChunksAndRoundTripsWithHmac()
    {
        using var encoder = new HmacCursorEncoder("SuperSecretEnterpriseKey_CosmosChunkedTokens_2026!");
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");

        // Incompressible 20 KB random Base64 continuation token
        byte[] randomBytes = new byte[15_000];
        new Random(42).NextBytes(randomBytes);
        string highEntropyToken = Convert.ToBase64String(randomBytes);
        highEntropyToken.Length.Should().BeGreaterThan(16_384);

        var firstResponse = Substitute.For<FeedResponse<string>>();
        firstResponse.GetEnumerator().Returns(_ => new List<string> { "a" }.GetEnumerator());
        firstResponse.ContinuationToken.Returns(highEntropyToken);

        var firstIterator = Substitute.For<FeedIterator<string>>();
        firstIterator.HasMoreResults.Returns(true);
        firstIterator.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(firstResponse));

        var secondResponse = Substitute.For<FeedResponse<string>>();
        secondResponse.GetEnumerator().Returns(_ => new List<string> { "b" }.GetEnumerator());
        secondResponse.ContinuationToken.Returns((string?)null);

        var secondIterator = Substitute.For<FeedIterator<string>>();
        secondIterator.HasMoreResults.Returns(true);
        secondIterator.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(secondResponse));

        container.GetItemQueryIterator<string>(
            Arg.Any<QueryDefinition>(),
            null,
            Arg.Any<QueryRequestOptions>())
            .Returns(firstIterator);

        container.GetItemQueryIterator<string>(
            Arg.Any<QueryDefinition>(),
            highEntropyToken,
            Arg.Any<QueryRequestOptions>())
            .Returns(secondIterator);

        var page1 = await container.ToCursorPagedListAsync<string>(
            query,
            new CursorPaginationParameters { First = 5 },
            cursorEncoder: encoder);

        page1.EndCursor.Should().NotBeNullOrWhiteSpace();
        page1.EndCursor.Should().Contain("~");

        var page2 = await container.ToCursorPagedListAsync<string>(
            query,
            new CursorPaginationParameters { First = 5, After = page1.EndCursor },
            cursorEncoder: encoder);

        page2.Should().ContainSingle().Which.Should().Be("b");
    }

    [Fact]
    public async Task ChunkedContinuationToken_TamperedOrReordered_ThrowsInvalidPaginationCursorException()
    {
        using var encoder = new HmacCursorEncoder("SuperSecretEnterpriseKey_CosmosChunkTamper_2026!");
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");

        byte[] randomBytes = new byte[10_000];
        new Random(7).NextBytes(randomBytes);
        string token = Convert.ToBase64String(randomBytes);

        var resp = Substitute.For<FeedResponse<string>>();
        resp.GetEnumerator().Returns(_ => new List<string> { "x" }.GetEnumerator());
        resp.ContinuationToken.Returns(token);
        var iter = Substitute.For<FeedIterator<string>>();
        iter.HasMoreResults.Returns(true);
        iter.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(resp));
        container.GetItemQueryIterator<string>(Arg.Any<QueryDefinition>(), null, Arg.Any<QueryRequestOptions>()).Returns(iter);

        var page1 = await container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5 }, cursorEncoder: encoder);
        var parts = page1.EndCursor!.Split('~');
        parts.Length.Should().BeGreaterThan(1);

        // Reorder chunks
        string reordered = string.Join('~', parts[1], parts[0]);
        var actReordered = () => container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5, After = reordered }, cursorEncoder: encoder);
        await actReordered.Should().ThrowAsync<InvalidPaginationCursorException>();

        // Empty chunk segment
        string emptySeg = parts[0] + "~~" + parts[1];
        var actEmpty = () => container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5, After = emptySeg }, cursorEncoder: encoder);
        await actEmpty.Should().ThrowAsync<InvalidPaginationCursorException>();

        // Tampered chunk signature
        var tamperedChars = parts[0].ToCharArray();
        tamperedChars[^2] = tamperedChars[^2] == 'A' ? 'B' : 'A';
        string tampered = new string(tamperedChars) + "~" + string.Join('~', parts, 1, parts.Length - 1);
        var actTampered = () => container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5, After = tampered }, cursorEncoder: encoder);
        await actTampered.Should().ThrowAsync<InvalidPaginationCursorException>();
    }

    [Fact]
    public async Task OversizedAndMalformedCompressedCosmosCursors_ThrowInvalidPaginationCursorException()
    {
        using var encoder = new HmacCursorEncoder("SuperSecretEnterpriseKey_CosmosBounds_2026!");
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");

        string oversized = new string('A', 1_048_577);
        var actOversized = () => container.ToCursorPagedListAsync<string>(
            query,
            new CursorPaginationParameters { First = 5, After = oversized },
            cursorEncoder: encoder);
        await actOversized.Should().ThrowAsync<InvalidPaginationCursorException>();

        // Signed malformed compressed envelope
        var fakeCompressed = encoder.Encode("$CMP1$:not-valid-base64!!!");
        var actMalformed = () => container.ToCursorPagedListAsync<string>(
            query,
            new CursorPaginationParameters { First = 5, After = fakeCompressed },
            cursorEncoder: encoder);
        await actMalformed.Should().ThrowAsync<InvalidPaginationCursorException>();
    }

    [Fact]
    public async Task EmptyCrossPartitionPages_WithContinuationToken_ContinuesDrainingUntilItemsFound()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");

        var emptyPartition1 = Substitute.For<FeedResponse<string>>();
        emptyPartition1.GetEnumerator().Returns(_ => new List<string>().GetEnumerator());
        emptyPartition1.ContinuationToken.Returns("partition-2-token");

        var emptyPartition2 = Substitute.For<FeedResponse<string>>();
        emptyPartition2.GetEnumerator().Returns(_ => new List<string>().GetEnumerator());
        emptyPartition2.ContinuationToken.Returns("partition-3-token");

        var nonEmptyPartition3 = Substitute.For<FeedResponse<string>>();
        nonEmptyPartition3.GetEnumerator().Returns(_ => new List<string> { "found-1", "found-2" }.GetEnumerator());
        nonEmptyPartition3.ContinuationToken.Returns("partition-4-token");

        var feedIterator = Substitute.For<FeedIterator<string>>();
        feedIterator.HasMoreResults.Returns(true, true, true, false);
        feedIterator.ReadNextAsync(Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult(emptyPartition1),
                Task.FromResult(emptyPartition2),
                Task.FromResult(nonEmptyPartition3));

        container.GetItemQueryIterator<string>(
            Arg.Any<QueryDefinition>(),
            Arg.Any<string>(),
            Arg.Is<QueryRequestOptions>(r => r.MaxItemCount == 5))
            .Returns(feedIterator);

        var result = await container.ToCursorPagedListAsync<string>(
            query,
            new CursorPaginationParameters { First = 5 });

        result.Should().Equal("found-1", "found-2");
        result.HasNextPage.Should().BeTrue();
        result.EndCursor.Should().Be(HmacCursorEncoder.DevelopmentDefault.Encode("partition-4-token"));
        await feedIterator.Received(3).ReadNextAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task EmptyCrossPartitionPage_WhenHasMoreResultsBecomesFalseWithToken_PreservesContinuationToken()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");

        var emptyWithToken = Substitute.For<FeedResponse<string>>();
        emptyWithToken.GetEnumerator().Returns(_ => new List<string>().GetEnumerator());
        emptyWithToken.ContinuationToken.Returns("remaining-partition-token");

        var feedIterator = Substitute.For<FeedIterator<string>>();
        feedIterator.HasMoreResults.Returns(true, false);
        feedIterator.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(emptyWithToken));

        container.GetItemQueryIterator<string>(Arg.Any<QueryDefinition>(), Arg.Any<string>(), Arg.Any<QueryRequestOptions>())
            .Returns(feedIterator);

        var result = await container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5 });

        result.Should().BeEmpty();
        result.HasNextPage.Should().BeTrue();
        result.EndCursor.Should().Be(HmacCursorEncoder.DevelopmentDefault.Encode("remaining-partition-token"));
    }

    [Fact]
    public async Task GuardClauses_NullContainerOrQueryOrInvalidMaxPageSize_ThrowExpectedExceptions()
    {
        Container nullContainer = null!;
        var query = new QueryDefinition("SELECT * FROM c");
        var validContainer = Substitute.For<Container>();

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            nullContainer.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5 }));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            validContainer.ToCursorPagedListAsync<string>(null!, new CursorPaginationParameters { First = 5 }));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            validContainer.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5 }, maxPageSize: 0));
    }

    [Fact]
    public async Task GuardClauses_ExactParamNamesBoundaryPageSizesAndEmptyCursors_AreVerified()
    {
        Container nullContainer = null!;
        var query = new QueryDefinition("SELECT * FROM c");
        var container = Substitute.For<Container>();

        var nullContainerEx = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            nullContainer.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5 }));
        nullContainerEx.ParamName.Should().Be("container");

        var nullQueryEx = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            container.ToCursorPagedListAsync<string>(null!, new CursorPaginationParameters { First = 5 }));
        nullQueryEx.ParamName.Should().Be("queryDefinition");

        var zeroMaxEx = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5 }, maxPageSize: 0));
        zeroMaxEx.ParamName.Should().Be("maxPageSize");

        var negMaxEx = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5 }, maxPageSize: -1));
        negMaxEx.ParamName.Should().Be("maxPageSize");

        // Boundary maxPageSize == 1 and empty After / Before do not invoke DecodeAsync
        QueryRequestOptions? capturedOptions = null;
        var iterator = Substitute.For<FeedIterator<string>>();
        iterator.HasMoreResults.Returns(true, false);
        var response = Substitute.For<FeedResponse<string>>();
        response.GetEnumerator().Returns(new List<string> { "a" }.GetEnumerator());
        response.ContinuationToken.Returns((string?)null);
        iterator.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(response));
        container.GetItemQueryIterator<string>(query, Arg.Any<string?>(), Arg.Do<QueryRequestOptions>(o => capturedOptions = o))
            .Returns(iterator);

        var spyEncoder = Substitute.For<ICursorEncoder>();
        var page = await container.ToCursorPagedListAsync<string>(
            query,
            new CursorPaginationParameters { First = 5, After = string.Empty },
            maxPageSize: 1,
            cursorEncoder: spyEncoder);

        page.Should().ContainSingle().Which.Should().Be("a");
        capturedOptions.Should().NotBeNull();
        capturedOptions!.MaxItemCount.Should().Be(1);
        await spyEncoder.DidNotReceiveWithAnyArgs().DecodeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());

        // Empty Before ("") is treated as absent and does not throw NotSupportedException
        iterator.HasMoreResults.Returns(false);
        var emptyBeforePage = await container.ToCursorPagedListAsync<string>(
            query,
            new CursorPaginationParameters { Before = string.Empty },
            cursorEncoder: spyEncoder);
        emptyBeforePage.Should().BeEmpty();
    }

    [Fact]
    public async Task EmptyCrossPartitionPages_WithRepeatedIdenticalContinuationToken_BreakWithoutInfiniteLoop()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");
        var iterator = Substitute.For<FeedIterator<string>>();
        iterator.HasMoreResults.Returns(true, true, true);

        var emptyResp1 = Substitute.For<FeedResponse<string>>();
        emptyResp1.GetEnumerator().Returns(new List<string>().GetEnumerator());
        emptyResp1.ContinuationToken.Returns("same-tok");

        var emptyResp2 = Substitute.For<FeedResponse<string>>();
        emptyResp2.GetEnumerator().Returns(new List<string>().GetEnumerator());
        emptyResp2.ContinuationToken.Returns("same-tok");

        iterator.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(
            Task.FromResult(emptyResp1),
            Task.FromResult(emptyResp2));
        container.GetItemQueryIterator<string>(query, Arg.Any<string?>(), Arg.Any<QueryRequestOptions>()).Returns(iterator);

        var page = await container.ToCursorPagedListAsync<string>(
            query,
            new CursorPaginationParameters { First = 5 },
            cursorEncoder: CreateProductionEncoder());

        page.Should().BeEmpty();
        page.HasNextPage.Should().BeTrue();
        page.EndCursor.Should().NotBeNullOrEmpty();
        await iterator.Received(2).ReadNextAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChunkAndCompressionSecurityBoundaries_RejectAllMalformedOrOversizedPayloads()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");
        var encoder = CreateProductionEncoder();

        // 1. Decompressed payload > MaxDecompressedBytes (1,048,576) -> zip-bomb blocked
        var bombPlain = new byte[1_048_577];
        Array.Fill(bombPlain, (byte)'A');
        byte[] compressedBomb;
        using (var ms = new System.IO.MemoryStream())
        {
            using (var brotli = new System.IO.Compression.BrotliStream(ms, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
                brotli.Write(bombPlain, 0, bombPlain.Length);
            compressedBomb = ms.ToArray();
        }
        var bombCursor = encoder.Encode("$CMP1$:" + Convert.ToBase64String(compressedBomb));
        var bombEx = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5, After = bombCursor }, cursorEncoder: encoder));
        bombEx.Message.Should().Contain("1048576");

        // 2. Opaque cursor length > 1,048,576 rejected; exact 1,048,576 length passes outer guard & reaches decoding
        var overMaxOpaque = new string('x', 1_048_577);
        var overMaxEx = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5, After = overMaxOpaque }, cursorEncoder: encoder));
        overMaxEx.OpaqueCursor!.Length.Should().Be(259); // 256 + "..."

        var exactPreviewOpaque = new string('y', 256);
        var exactPreviewEx = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5, After = exactPreviewOpaque }, cursorEncoder: encoder));
        exactPreviewEx.OpaqueCursor.Should().Be(exactPreviewOpaque);

        // 3. > 256 tilde-delimited chunks rejected
        var tooManyChunksCursor = string.Join('~', System.Linq.Enumerable.Repeat("c", 257));
        await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5, After = tooManyChunksCursor }, cursorEncoder: encoder));

        // 4. Empty leading chunk ("~valid") rejected
        var leadingEmpty = "~" + encoder.Encode("c0");
        await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5, After = leadingEmpty }, cursorEncoder: encoder));

        // 5. All malformed $CHK1$ chunk envelope shapes rejected when multi-chunked
        var validChunk1 = encoder.Encode("$CHK1$:batchA:1/2:rest");
        var badChunkPayloads = new[]
        {
            "NOT_CHK1_PREFIX",
            "$CHK1$::0/2:x",       // empty batchId (firstColon <= batchStart)
            "$CHK1$:b:0/2",        // missing second colon
            "$CHK1$:b:02:x",       // missing slash
            "$CHK1$:b:/2:x",       // empty index before slash
            "$CHK1$:b:0/:x",       // empty total after slash
            "$CHK1$:b:x/2:x",      // non-numeric index
            "$CHK1$:b:0/y:x",      // non-numeric total
            "$CHK1$:b:0/3:x",      // wrong total != chunks.Length
            "$CHK1$:otherBatch:0/2:x", // mismatched batchId vs validChunk1 ("batchA")
            string.Empty           // empty decoded chunk
        };
        foreach (var badPayload in badChunkPayloads)
        {
            var chunk0 = encoder.Encode(badPayload);
            var combined = $"{chunk0}~{validChunk1}";
            await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
                container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5, After = combined }, cursorEncoder: encoder));
        }

        // 6. Single-chunk DecodeAsync returning null -> treated as null continuation token
        var nullDecodeEncoder = Substitute.For<ICursorEncoder>();
        nullDecodeEncoder.DecodeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(ValueTask.FromResult<string?>(null));
        var iterNullTok = Substitute.For<FeedIterator<string>>();
        iterNullTok.HasMoreResults.Returns(false);
        string? passedTok = "sentinel";
        container.GetItemQueryIterator<string>(query, Arg.Do<string?>(t => passedTok = t), Arg.Any<QueryRequestOptions>())
            .Returns(iterNullTok);
        await container.ToCursorPagedListAsync<string>(
            query,
            new CursorPaginationParameters { First = 5, After = "single-null-decode" },
            cursorEncoder: nullDecodeEncoder);
        passedTok.Should().BeNull();

        // 7. Chunk encoder returning null -> InvalidOperationException
        var nullEncodeEncoder = Substitute.For<ICursorEncoder>();
        nullEncodeEncoder.Encode(Arg.Is<string>(s => !s.StartsWith("$CHK1$:", StringComparison.Ordinal)))
            .Returns(new string('E', 9000));
        nullEncodeEncoder.Encode(Arg.Is<string>(s => s.StartsWith("$CHK1$:", StringComparison.Ordinal)))
            .Returns((string?)null!);
        var iterBigTok = Substitute.For<FeedIterator<string>>();
        iterBigTok.HasMoreResults.Returns(true, false);
        var respBig = Substitute.For<FeedResponse<string>>();
        respBig.GetEnumerator().Returns(new List<string> { "x" }.GetEnumerator());
        respBig.ContinuationToken.Returns(new string('z', 9000));
        iterBigTok.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(respBig));
        container.GetItemQueryIterator<string>(query, Arg.Any<string?>(), Arg.Any<QueryRequestOptions>()).Returns(iterBigTok);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5 }, cursorEncoder: nullEncodeEncoder));

        // 8. Incompressible continuation token requiring > 256 chunks -> InvalidOperationException
        var rng = new Random(42);
        var randomBytes = new byte[600_000];
        rng.NextBytes(randomBytes);
        var hugeIncompressibleToken = Convert.ToBase64String(randomBytes);
        var iterHuge = Substitute.For<FeedIterator<string>>();
        iterHuge.HasMoreResults.Returns(true, false);
        var respHuge = Substitute.For<FeedResponse<string>>();
        respHuge.GetEnumerator().Returns(new List<string> { "x" }.GetEnumerator());
        respHuge.ContinuationToken.Returns(hugeIncompressibleToken);
        iterHuge.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(respHuge));
        container.GetItemQueryIterator<string>(query, Arg.Any<string?>(), Arg.Any<QueryRequestOptions>()).Returns(iterHuge);

        var chunkLimitEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5 }, cursorEncoder: encoder));
        chunkLimitEx.Message.Should().Contain("256");

        // 9. Direct encode > 8192 falls through to CompressIfSmaller ($RAW1$) singleEnvelope <= 8192
        var echoEncoder = Substitute.For<ICursorEncoder>();
        echoEncoder.Encode(Arg.Any<string>()).Returns(ci =>
        {
            var s = ci.Arg<string>();
            if (s.StartsWith("$RAW1$:", StringComparison.Ordinal) || s.StartsWith("$CMP1$:", StringComparison.Ordinal))
                return "E:" + s;
            return new string('D', 9000);
        });
        echoEncoder.DecodeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(ci =>
        {
            var s = ci.Arg<string>();
            return ValueTask.FromResult<string?>(s.StartsWith("E:", StringComparison.Ordinal) ? s[2..] : s);
        });
        var iterRaw = Substitute.For<FeedIterator<string>>();
        iterRaw.HasMoreResults.Returns(true, false);
        var respRaw = Substitute.For<FeedResponse<string>>();
        respRaw.GetEnumerator().Returns(new List<string> { "item1" }.GetEnumerator());
        respRaw.ContinuationToken.Returns("short-tok");
        iterRaw.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(respRaw));
        container.GetItemQueryIterator<string>(query, Arg.Any<string?>(), Arg.Any<QueryRequestOptions>()).Returns(iterRaw);

        var rawPage = await container.ToCursorPagedListAsync<string>(
            query,
            new CursorPaginationParameters { First = 5 },
            cursorEncoder: echoEncoder);
        rawPage.EndCursor.Should().Be("E:$RAW1$:short-tok");
    }
}
