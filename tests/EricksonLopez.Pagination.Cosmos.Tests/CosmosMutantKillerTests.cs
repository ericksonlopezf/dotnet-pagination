// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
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
public sealed class CosmosMutantKillerTests
{
    private static string CompressToken(string raw)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(raw);
        using var ms = new MemoryStream();
        using (var brotli = new BrotliStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            brotli.Write(utf8, 0, utf8.Length);
        }

        return "$CMP1$:" + Convert.ToBase64String(ms.GetBuffer(), 0, (int)ms.Length);
    }

    private static (string EqualToken, string MidToken) FindCompressionBoundaryTokens()
    {
        var rng = new Random(12345);
        string? eqToken = null;
        string? midToken = null;

        for (int len = 8; len <= 300 && (eqToken is null || midToken is null); len++)
        {
            for (int attempt = 0; attempt < 250 && (eqToken is null || midToken is null); attempt++)
            {
                var sb = new StringBuilder(len);
                int repeat = attempt % len;
                sb.Append('A', repeat);
                for (int i = repeat; i < len; i++)
                {
                    sb.Append((char)('a' + rng.Next(26)));
                }

                string candidate = sb.ToString();
                string compressed = CompressToken(candidate);
                if (eqToken is null && compressed.Length == candidate.Length + 7)
                {
                    eqToken = candidate;
                }

                if (midToken is null && compressed.Length > candidate.Length - 7 && compressed.Length < candidate.Length + 7)
                {
                    midToken = candidate;
                }
            }
        }

        eqToken.Should().NotBeNull("a token where compressed length equals raw length + 7 must exist");
        midToken.Should().NotBeNull("a token where compressed length lies strictly between raw - 7 and raw + 7 must exist");
        return (eqToken!, midToken!);
    }

    [Fact]
    public async Task ToCursorPagedListAsync_InvalidMaxPageSize_IncludesExactMessageAndActualValue()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");

        var ex = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5 }, maxPageSize: 0));

        ex.ParamName.Should().Be("maxPageSize");
        ex.ActualValue.Should().Be(0);
        ex.Message.Should().Contain("maxPageSize must be greater than or equal to 1.");
    }

    [Fact]
    public async Task ToCursorPagedListAsync_StopsDrainingImmediatelyWhenItemsFoundEvenWithMoreResults()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");

        var response1 = Substitute.For<FeedResponse<string>>();
        response1.GetEnumerator().Returns(_ => new List<string> { "doc-1" }.GetEnumerator());
        response1.ContinuationToken.Returns("next-tok");

        var response2 = Substitute.For<FeedResponse<string>>();
        response2.GetEnumerator().Returns(_ => new List<string> { "doc-2-should-not-read" }.GetEnumerator());
        response2.ContinuationToken.Returns("tok-2");

        var iterator = Substitute.For<FeedIterator<string>>();
        iterator.HasMoreResults.Returns(true);
        iterator.ReadNextAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(response1), Task.FromResult(response2));

        container.GetItemQueryIterator<string>(query, Arg.Any<string?>(), Arg.Any<QueryRequestOptions>())
            .Returns(iterator);

        var page = await container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5 });

        page.Should().Equal("doc-1");
        page.HasNextPage.Should().BeTrue();
        page.EndCursor.Should().Be(HmacCursorEncoder.DevelopmentDefault.Encode("next-tok"));
        await iterator.Received(1).ReadNextAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ToCursorPagedListAsync_EmptyContinuationTokenString_DoesNotInvokeEncoderAndReturnsNullEndCursor()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");
        var encoder = Substitute.For<ICursorEncoder>();
        encoder.Encode(Arg.Any<string>()).Returns("UNEXPECTED_NON_NULL");

        var response = Substitute.For<FeedResponse<string>>();
        response.GetEnumerator().Returns(_ => new List<string> { "doc-1" }.GetEnumerator());
        response.ContinuationToken.Returns(string.Empty);

        var iterator = Substitute.For<FeedIterator<string>>();
        iterator.HasMoreResults.Returns(true, false);
        iterator.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(response));

        container.GetItemQueryIterator<string>(query, Arg.Any<string?>(), Arg.Any<QueryRequestOptions>())
            .Returns(iterator);

        var page = await container.ToCursorPagedListAsync<string>(
            query,
            new CursorPaginationParameters { First = 5 },
            cursorEncoder: encoder);

        page.EndCursor.Should().BeNull();
        encoder.DidNotReceive().Encode(Arg.Any<string?>());
    }

    [Fact]
    public async Task EncodeContinuationToken_ExactSafeSegmentLimit8192_DoesNotCompressOrChunk()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");

        // 1. Direct encode == 8192 returns direct without compression
        var directEncoder = Substitute.For<ICursorEncoder>();
        var exact8192Direct = new string('D', 8_192);
        directEncoder.Encode("tok").Returns(exact8192Direct);

        var resp1 = Substitute.For<FeedResponse<string>>();
        resp1.GetEnumerator().Returns(_ => new List<string> { "a" }.GetEnumerator());
        resp1.ContinuationToken.Returns("tok");
        var iter1 = Substitute.For<FeedIterator<string>>();
        iter1.HasMoreResults.Returns(true, false);
        iter1.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(resp1));
        container.GetItemQueryIterator<string>(query, Arg.Any<string?>(), Arg.Any<QueryRequestOptions>()).Returns(iter1);

        var page1 = await container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5 }, cursorEncoder: directEncoder);
        page1.EndCursor.Should().Be(exact8192Direct);
        directEncoder.Received(1).Encode(Arg.Any<string>());

        // 2. Single envelope == 8192 returns singleEnvelope without chunking
        var envEncoder = Substitute.For<ICursorEncoder>();
        var exact8192Env = new string('E', 8_192);
        envEncoder.Encode("tok").Returns(new string('X', 8_193));
        envEncoder.Encode(Arg.Is<string>(s => s.StartsWith("$RAW1$:", StringComparison.Ordinal) || s.StartsWith("$CMP1$:", StringComparison.Ordinal)))
            .Returns(exact8192Env);

        var resp2 = Substitute.For<FeedResponse<string>>();
        resp2.GetEnumerator().Returns(_ => new List<string> { "a" }.GetEnumerator());
        resp2.ContinuationToken.Returns("tok");
        var iter2 = Substitute.For<FeedIterator<string>>();
        iter2.HasMoreResults.Returns(true, false);
        iter2.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(resp2));
        container.GetItemQueryIterator<string>(query, Arg.Any<string?>(), Arg.Any<QueryRequestOptions>()).Returns(iter2);

        var page2 = await container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5 }, cursorEncoder: envEncoder);
        page2.EndCursor.Should().Be(exact8192Env);
        page2.EndCursor.Should().NotContain("~");
    }

    [Fact]
    public async Task EncodeContinuationToken_ChunkCountBoundaries_ExactMultipleOf3072AndMax256ChunksAndBatchIdFormat()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");
        var capturedChunks = new List<string>();

        var encoder = Substitute.For<ICursorEncoder>();
        encoder.Encode(Arg.Any<string>()).Returns(ci =>
        {
            var arg = ci.Arg<string>();
            if (arg.StartsWith("$CHK1$:", StringComparison.Ordinal))
            {
                capturedChunks.Add(arg);
                return "C" + capturedChunks.Count;
            }

            return new string('X', 8_193);
        });

        // 1. Exact multiple of 3072: payload "$RAW1$:" (7) + 9209 = 9216 = 3 * 3072 -> 3 chunks (not 4)
        var rng = new Random(77);
        var bytes3 = new byte[7_000];
        rng.NextBytes(bytes3);
        string raw9209 = Convert.ToBase64String(bytes3).Substring(0, 9_209);

        var resp3 = Substitute.For<FeedResponse<string>>();
        resp3.GetEnumerator().Returns(_ => new List<string> { "x" }.GetEnumerator());
        resp3.ContinuationToken.Returns(raw9209);
        var iter3 = Substitute.For<FeedIterator<string>>();
        iter3.HasMoreResults.Returns(true, false);
        iter3.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(resp3));
        container.GetItemQueryIterator<string>(query, Arg.Any<string?>(), Arg.Any<QueryRequestOptions>()).Returns(iter3);

        var page3 = await container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5 }, cursorEncoder: encoder);
        var split3 = page3.EndCursor!.Split('~');
        split3.Should().HaveCount(3);

        // Verify batchId is 32-char N format (no hyphens)
        var firstChunkParts = capturedChunks[0].Split(':');
        firstChunkParts[1].Length.Should().Be(32);
        firstChunkParts[1].Should().NotContain("-");

        // 2. Exact MaxChunkCount == 256 chunks succeeds: payload "$RAW1$:" (7) + 786425 = 786432 = 256 * 3072
        capturedChunks.Clear();
        var bytes256 = new byte[590_000];
        rng.NextBytes(bytes256);
        string raw786425 = Convert.ToBase64String(bytes256).Substring(0, 786_425);

        var resp256 = Substitute.For<FeedResponse<string>>();
        resp256.GetEnumerator().Returns(_ => new List<string> { "y" }.GetEnumerator());
        resp256.ContinuationToken.Returns(raw786425);
        var iter256 = Substitute.For<FeedIterator<string>>();
        iter256.HasMoreResults.Returns(true, false);
        iter256.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(resp256));
        container.GetItemQueryIterator<string>(query, Arg.Any<string?>(), Arg.Any<QueryRequestOptions>()).Returns(iter256);

        var page256 = await container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5 }, cursorEncoder: encoder);
        page256.EndCursor!.Split('~').Should().HaveCount(256);
    }

    [Fact]
    public async Task EncodeContinuationToken_NullChunkEncode_ThrowsExactInvalidOperationMessage()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");

        var nullChunkEncoder = Substitute.For<ICursorEncoder>();
        nullChunkEncoder.Encode(Arg.Is<string>(s => !s.StartsWith("$CHK1$:", StringComparison.Ordinal)))
            .Returns(new string('E', 9_000));
        nullChunkEncoder.Encode(Arg.Is<string>(s => s.StartsWith("$CHK1$:", StringComparison.Ordinal)))
            .Returns((string?)null!);

        var iter = Substitute.For<FeedIterator<string>>();
        iter.HasMoreResults.Returns(true, false);
        var resp = Substitute.For<FeedResponse<string>>();
        resp.GetEnumerator().Returns(new List<string> { "x" }.GetEnumerator());
        resp.ContinuationToken.Returns(new string('z', 9_000));
        iter.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(resp));
        container.GetItemQueryIterator<string>(query, Arg.Any<string?>(), Arg.Any<QueryRequestOptions>()).Returns(iter);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5 }, cursorEncoder: nullChunkEncoder));
        ex.Message.Should().Be("Cursor encoder returned null for a non-empty continuation token chunk.");
    }

    [Fact]
    public async Task CompressIfSmaller_BoundaryComparisons_ChooseExactPrefix()
    {
        var (eqToken, midToken) = FindCompressionBoundaryTokens();
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");

        var encoder = Substitute.For<ICursorEncoder>();
        encoder.Encode(Arg.Any<string>()).Returns(ci =>
        {
            var arg = ci.Arg<string>();
            if (arg.StartsWith("$RAW1$:", StringComparison.Ordinal) || arg.StartsWith("$CMP1$:", StringComparison.Ordinal))
            {
                return "E:" + arg;
            }

            return new string('X', 8_193);
        });

        // 1. compressedCandidate.Length == rawToken.Length + 7 -> strictly '<' picks $RAW1$:
        var respEq = Substitute.For<FeedResponse<string>>();
        respEq.GetEnumerator().Returns(_ => new List<string> { "a" }.GetEnumerator());
        respEq.ContinuationToken.Returns(eqToken);
        var iterEq = Substitute.For<FeedIterator<string>>();
        iterEq.HasMoreResults.Returns(true, false);
        iterEq.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(respEq));
        container.GetItemQueryIterator<string>(query, Arg.Any<string?>(), Arg.Any<QueryRequestOptions>()).Returns(iterEq);

        var pageEq = await container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5 }, cursorEncoder: encoder);
        pageEq.EndCursor.Should().StartWith("E:$RAW1$:");

        // 2. rawToken.Length - 7 < compressedCandidate.Length < rawToken.Length + 7 -> picks $CMP1$:
        var respMid = Substitute.For<FeedResponse<string>>();
        respMid.GetEnumerator().Returns(_ => new List<string> { "b" }.GetEnumerator());
        respMid.ContinuationToken.Returns(midToken);
        var iterMid = Substitute.For<FeedIterator<string>>();
        iterMid.HasMoreResults.Returns(true, false);
        iterMid.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(respMid));
        container.GetItemQueryIterator<string>(query, Arg.Any<string?>(), Arg.Any<QueryRequestOptions>()).Returns(iterMid);

        var pageMid = await container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5 }, cursorEncoder: encoder);
        pageMid.EndCursor.Should().StartWith("E:$CMP1$:");

        // 3. Compressible > 8KB token fits in single envelope (no '~' chunking)
        var longCompressible = new string('K', 16_000);
        var respLong = Substitute.For<FeedResponse<string>>();
        respLong.GetEnumerator().Returns(_ => new List<string> { "c" }.GetEnumerator());
        respLong.ContinuationToken.Returns(longCompressible);
        var iterLong = Substitute.For<FeedIterator<string>>();
        iterLong.HasMoreResults.Returns(true, false);
        iterLong.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(respLong));
        container.GetItemQueryIterator<string>(query, Arg.Any<string?>(), Arg.Any<QueryRequestOptions>()).Returns(iterLong);

        var pageLong = await container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5 }, cursorEncoder: encoder);
        pageLong.EndCursor.Should().StartWith("E:$CMP1$:");
        pageLong.EndCursor.Should().NotContain("~");
    }

    [Fact]
    public async Task DecompressToken_ExactMaxDecompressedBytes1048576_SucceedsAndMalformedMessageMatches()
    {
        using var encoder = new HmacCursorEncoder("SuperSecretEnterpriseKey_CosmosDecompressExact_2026!");
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");

        // Exact 1,048,576 bytes succeeds
        var exactPlain = new string('M', 1_048_576);
        var exactCursor = encoder.Encode(CompressToken(exactPlain));

        string? capturedToken = null;
        var iter = Substitute.For<FeedIterator<string>>();
        iter.HasMoreResults.Returns(false);
        container.GetItemQueryIterator<string>(query, Arg.Do<string?>(t => capturedToken = t), Arg.Any<QueryRequestOptions>())
            .Returns(iter);

        await container.ToCursorPagedListAsync<string>(
            query,
            new CursorPaginationParameters { First = 5, After = exactCursor },
            cursorEncoder: encoder);
        capturedToken.Should().Be(exactPlain);

        // Malformed compressed cursor verifies exact exception message
        var badCompressed = encoder.Encode("$CMP1$:not_valid_base64!!!");
        var badEx = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5, After = badCompressed }, cursorEncoder: encoder));
        badEx.Message.Should().Be("The compressed Cosmos continuation cursor is malformed.");
    }

    [Fact]
    public async Task DecompressToken_ValidBase64WithInvalidBrotliBytes_ThrowsInvalidPaginationCursorException()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");
        var corruptedBrotliCursor = Base64CursorEncoder.Default.Encode("$CMP1$:" + Convert.ToBase64String(new byte[] { 0xFF, 0x00, 0xAA, 0xBB }));

        var ex = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            container.ToCursorPagedListAsync<string>(
                query,
                new CursorPaginationParameters { First = 5, After = corruptedBrotliCursor },
                cursorEncoder: Base64CursorEncoder.Default));

        ex.Message.Should().Be("The compressed Cosmos continuation cursor is malformed.");
    }

    [Theory]
    [InlineData("NOT_CHK1_PREFIX")]
    [InlineData("$CHK1$::0/2:x")]
    [InlineData("$CHK1$:b:0/2")]
    [InlineData("$CHK1$:b::x")]
    [InlineData("$CHK1$:b:02:x")]
    [InlineData("$CHK1$:b:/2:x")]
    [InlineData("$CHK1$:b:0/:x")]
    [InlineData("$CHK1$:b:x/2:x")]
    [InlineData("$CHK1$:b:0/y:x")]
    public async Task ChunkedCursor_MalformedChunkFormat_ThrowsExactFormatInvalidMessage(string badChunk0)
    {
        using var encoder = new HmacCursorEncoder("SuperSecretEnterpriseKey_CosmosChunkMessages_2026!");
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");

        var validChunk1 = encoder.Encode("$CHK1$:batchA:1/2:rest");
        var combined = $"{encoder.Encode(badChunk0)}~{validChunk1}";

        var ex = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5, After = combined }, cursorEncoder: encoder));
        ex.Message.Should().Be("The chunked Cosmos continuation cursor format is invalid.");
    }

    [Theory]
    [InlineData("$CHK1$:batchA:1/2:x")]
    [InlineData("$CHK1$:batchA:0/3:x")]
    [InlineData("$CHK1$:otherBatch:0/2:x")]
    public async Task ChunkedCursor_SequenceMismatch_ThrowsExactSequenceIntegrityMessage(string badChunk0)
    {
        using var encoder = new HmacCursorEncoder("SuperSecretEnterpriseKey_CosmosChunkSequence_2026!");
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");

        var validChunk1 = encoder.Encode("$CHK1$:batchA:1/2:rest");
        var combined = $"{encoder.Encode(badChunk0)}~{validChunk1}";

        var ex = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            container.ToCursorPagedListAsync<string>(query, new CursorPaginationParameters { First = 5, After = combined }, cursorEncoder: encoder));
        ex.Message.Should().Be("The chunked Cosmos continuation cursor failed sequence integrity validation.");
    }

    [Fact]
    public async Task TruncatePreview_ExactLength256OpaqueCursor_DoesNotAppendEllipsis()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");
        var encoder = Substitute.For<ICursorEncoder>();
        encoder.DecodeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<string?>("NOT_CHK1"));

        var exact256ChunkedCursor = "chunk0~" + new string('a', 256 - "chunk0~".Length);
        exact256ChunkedCursor.Length.Should().Be(256);

        var ex = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            container.ToCursorPagedListAsync<string>(
                query,
                new CursorPaginationParameters { First = 5, After = exact256ChunkedCursor },
                cursorEncoder: encoder));

        ex.OpaqueCursor.Should().Be(exact256ChunkedCursor);
        ex.OpaqueCursor!.Length.Should().Be(256);
    }

    [Fact]
    public async Task DecodeContinuationTokenAsync_ExactMaxOpaqueCursorLength_DoesNotThrowLengthExceeded()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");
        var response = Substitute.For<FeedResponse<string>>();
        response.GetEnumerator().Returns(_ => new List<string>().GetEnumerator());
        response.ContinuationToken.Returns((string?)null);
        var iterator = Substitute.For<FeedIterator<string>>();
        iterator.HasMoreResults.Returns(true, false);
        iterator.ReadNextAsync(Arg.Any<CancellationToken>()).Returns(response);
        container.GetItemQueryIterator<string>(Arg.Any<QueryDefinition>(), Arg.Any<string?>(), Arg.Any<QueryRequestOptions>())
            .Returns(iterator);

        var encoder = Substitute.For<ICursorEncoder>();
        encoder.DecodeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<string?>("cosmos-continuation"));

        var exactMaxCursor = new string('a', 1_048_576);

        var result = await container.ToCursorPagedListAsync<string>(
            query,
            new CursorPaginationParameters { First = 5, After = exactMaxCursor },
            cursorEncoder: encoder);

        result.Should().BeEmpty();
        await encoder.Received(1).DecodeAsync(exactMaxCursor, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DecodeContinuationTokenAsync_ExceedingMaxOpaqueCursorLength_ThrowsExactLengthExceededMessage()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");
        var encoder = Substitute.For<ICursorEncoder>();
        var oversizedCursor = new string('a', 1_048_577);

        var ex = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            container.ToCursorPagedListAsync<string>(
                query,
                new CursorPaginationParameters { First = 5, After = oversizedCursor },
                cursorEncoder: encoder));

        ex.Message.Should().Be("The Cosmos cursor exceeds the maximum allowed length of 1048576 characters.");
    }

    [Fact]
    public async Task DecodeContinuationTokenAsync_ExactMaxChunkCount_DoesNotThrowChunkCountExceeded()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");
        var encoder = Substitute.For<ICursorEncoder>();
        encoder.DecodeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<string?>("NOT_CHK1"));

        var exact256Chunks = string.Join('~', Enumerable.Repeat("chunk", 256));

        var ex = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            container.ToCursorPagedListAsync<string>(
                query,
                new CursorPaginationParameters { First = 5, After = exact256Chunks },
                cursorEncoder: encoder));

        ex.Message.Should().Be("The chunked Cosmos continuation cursor format is invalid.");
    }

    [Fact]
    public async Task DecodeContinuationTokenAsync_ExceedingMaxChunkCount_ThrowsExactInvalidChunkedCursorMessage()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");
        var encoder = Substitute.For<ICursorEncoder>();

        var tooManyChunks = string.Join('~', Enumerable.Repeat("chunk", 257));

        var ex = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            container.ToCursorPagedListAsync<string>(
                query,
                new CursorPaginationParameters { First = 5, After = tooManyChunks },
                cursorEncoder: encoder));

        ex.Message.Should().Be("The chunked Cosmos continuation cursor is invalid.");
    }

    [Fact]
    public async Task DecodeContinuationTokenAsync_EmptyChunkSegment_ThrowsExactEmptySegmentMessage()
    {
        var container = Substitute.For<Container>();
        var query = new QueryDefinition("SELECT * FROM c");
        var encoder = Substitute.For<ICursorEncoder>();

        var ex = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            container.ToCursorPagedListAsync<string>(
                query,
                new CursorPaginationParameters { First = 5, After = " ~chunk2" },
                cursorEncoder: encoder));

        ex.Message.Should().Be("The chunked Cosmos continuation cursor contains an empty segment.");
    }
}
