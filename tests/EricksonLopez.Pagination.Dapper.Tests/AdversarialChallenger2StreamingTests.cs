// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

namespace EricksonLopez.Pagination.Dapper.Tests;

public class AdversarialChallenger2StreamingTests
{
    private class Item
    {
        public string Category { get; set; } = string.Empty;
        public string Code { get; set; } = string.Empty;
        public int Value { get; set; }
    }

    private static async Task<IDbConnection> SetupDatabaseAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        await connection.ExecuteAsync(@"
            CREATE TABLE Items (
                Category TEXT NOT NULL,
                Code TEXT NOT NULL,
                Value INTEGER NOT NULL,
                PRIMARY KEY (Category, Code)
            )");

        return connection;
    }

    [Fact]
    public async Task ToStreamingAsyncEnumerable_CompositeCursor_WithDelimitersAndPercents_DefaultDecoder_StreamsCorrectly()
    {
        using var connection = await SetupDatabaseAsync();

        // Seed data with tricky delimiters and percent signs in both keys
        var testData = new[]
        {
            ("Cat%1", "Code|1", 10),
            ("Cat%1", "Code%7C2", 20),
            ("Cat|A", "Code%25", 30),
            ("Cat|B", "Code||", 40),
            ("Clean", "Normal", 50)
        };

        foreach (var (cat, code, val) in testData)
        {
            await connection.ExecuteAsync(
                "INSERT INTO Items (Category, Code, Value) VALUES (@Category, @Code, @Value)",
                new { Category = cat, Code = code, Value = val });
        }

        // Query with composite keyset filter
        var sql = @"
            SELECT * FROM Items 
            WHERE (@Cursor1 IS NULL OR (Category > @Cursor1 OR (Category = @Cursor1 AND (@Cursor2 IS NULL OR Code > @Cursor2)))) 
            ORDER BY Category, Code 
            LIMIT @__Pagination_Limit__;";

        // Start from page 1, chunk size 2 (requiring 3 chunks)
        var stream = connection.ToStreamingAsyncEnumerable<Item, string, string>(
            sql,
            new CursorPaginationParameters(),
            key1Selector: e => e.Category,
            key2Selector: e => e.Code,
            chunkSize: 2);

        var results = new List<Item>();
        await foreach (var item in stream)
        {
            results.Add(item);
        }

        results.Should().HaveCount(5);

        // Now test starting from the 3rd item using an encoded composite cursor in 'After'
        // First encode the composite cursor for item 2 ("Cat|A", "Code%25")
        var encoder = HmacCursorEncoder.DevelopmentDefault;
        var escapedK1 = "Cat|A".Replace("%", "%25").Replace("|", "%7C"); // Cat%7CA
        var escapedK2 = "Code%25".Replace("%", "%25").Replace("|", "%7C"); // Code%2525
        var afterToken = encoder.Encode($"{escapedK1}|{escapedK2}");

        var remainingStream = connection.ToStreamingAsyncEnumerable<Item, string, string>(
            sql,
            new CursorPaginationParameters { After = afterToken },
            key1Selector: e => e.Category,
            key2Selector: e => e.Code,
            chunkSize: 2);

        var remaining = new List<Item>();
        await foreach (var item in remainingStream)
        {
            remaining.Add(item);
        }

        // Must stream items strictly after ("Cat|A", "Code%25")
        remaining.Should().HaveCount(2);
        remaining[0].Category.Should().Be("Cat|B");
        remaining[1].Category.Should().Be("Clean");
    }

    [Theory]
    [InlineData("single_part_without_pipe")]
    [InlineData("part1|part2|part3")]
    [InlineData("||")]
    public async Task ToStreamingAsyncEnumerable_MalformedCompositeCursorPartCount_ThrowsInvalidOperationException(string rawPayload)
    {
        using var connection = await SetupDatabaseAsync();
        var sql = "SELECT * FROM Items LIMIT @__Pagination_Limit__;";

        var encoder = HmacCursorEncoder.DevelopmentDefault;
        var malformedToken = encoder.Encode(rawPayload);

        var stream = connection.ToStreamingAsyncEnumerable<Item, string, string>(
            sql,
            new CursorPaginationParameters { After = malformedToken },
            key1Selector: e => e.Category,
            key2Selector: e => e.Code);

        Func<Task> act = async () =>
        {
            await foreach (var item in stream)
            {
                _ = item;
            }
        };

        var ex = await act.Should().ThrowAsync<InvalidOperationException>();
        ex.Which.Message.Should().Contain("Expected 2 parts in composite cursor");
    }

    [Fact]
    public async Task ToStreamingAsyncEnumerable_TamperedOrCorruptedCursor_ThrowsException()
    {
        using var connection = await SetupDatabaseAsync();
        var sql = "SELECT * FROM Items LIMIT @__Pagination_Limit__;";

        var encoder = HmacCursorEncoder.DevelopmentDefault;
        var validToken = encoder.Encode("Cat1|Code1")!;

        var chars = validToken.ToCharArray();
        chars[^2] = chars[^2] == 'A' ? 'B' : 'A';
        var tamperedToken = new string(chars);

        var stream = connection.ToStreamingAsyncEnumerable<Item, string, string>(
            sql,
            new CursorPaginationParameters { After = tamperedToken },
            key1Selector: e => e.Category,
            key2Selector: e => e.Code);

        Func<Task> act = async () =>
        {
            await foreach (var item in stream)
            {
                _ = item;
            }
        };

        await act.Should().ThrowAsync<Exception>();
    }

    [Fact]
    public async Task ToStreamingAsyncEnumerable_BackwardPagination_ThrowsInvalidOperationException()
    {
        using var connection = await SetupDatabaseAsync();
        var sql = "SELECT * FROM Items LIMIT @__Pagination_Limit__;";

        var stream = connection.ToStreamingAsyncEnumerable<Item, string, string>(
            sql,
            new CursorPaginationParameters { Last = 10 },
            key1Selector: e => e.Category,
            key2Selector: e => e.Code);

        Func<Task> act = async () =>
        {
            await foreach (var item in stream)
            {
                _ = item;
            }
        };

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Streaming is not supported when paginating backwards*");
    }

    [Fact]
    public async Task ToStreamingAsyncEnumerable_CancellationToken_AbortsStreamingImmediately()
    {
        using var connection = await SetupDatabaseAsync();
        for (int i = 0; i < 20; i++)
        {
            await connection.ExecuteAsync(
                "INSERT INTO Items (Category, Code, Value) VALUES (@Category, @Code, @Value)",
                new { Category = "C", Code = $"Code_{i:D2}", Value = i });
        }

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var sql = "SELECT * FROM Items LIMIT @__Pagination_Limit__;";
        var stream = connection.ToStreamingAsyncEnumerable<Item, string, string>(
            sql,
            new CursorPaginationParameters(),
            key1Selector: e => e.Category,
            key2Selector: e => e.Code,
            cancellationToken: cts.Token);

        var results = new List<Item>();
        await foreach (var item in stream.WithCancellation(cts.Token))
        {
            results.Add(item);
        }

        results.Should().BeEmpty();
    }
}
