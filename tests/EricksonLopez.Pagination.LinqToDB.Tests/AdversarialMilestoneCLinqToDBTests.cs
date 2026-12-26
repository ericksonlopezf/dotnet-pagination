// Copyright © Erickson Lopez. MIT License.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using LinqToDB;
using LinqToDB.Data;
using LinqToDB.Mapping;
using Microsoft.Data.Sqlite;
using Xunit;

namespace EricksonLopez.Pagination.LinqToDB.Tests;

public sealed class AdversarialMilestoneCLinqToDBTests : IDisposable
{
    private readonly SqliteConnection _connection;

    public AdversarialMilestoneCLinqToDBTests()
    {
        _connection = new SqliteConnection($"DataSource=file:{Guid.NewGuid()}?mode=memory&cache=shared");
        _connection.Open();
    }

    public void Dispose()
    {
        _connection.Close();
        _connection.Dispose();
    }

    [Table("SixteenColRows")]
    private sealed class SixteenColRow
    {
        [Column, PrimaryKey(0)] public int C1 { get; set; }
        [Column] public int C2 { get; set; }
        [Column] public int C3 { get; set; }
        [Column] public int C4 { get; set; }
        [Column] public int C5 { get; set; }
        [Column] public int C6 { get; set; }
        [Column] public int C7 { get; set; }
        [Column] public int C8 { get; set; }
        [Column] public int C9 { get; set; }
        [Column] public int C10 { get; set; }
        [Column] public int C11 { get; set; }
        [Column] public int C12 { get; set; }
        [Column] public int C13 { get; set; }
        [Column] public int C14 { get; set; }
        [Column, NotNull] public string C15 { get; set; } = string.Empty;
        [Column, PrimaryKey(1)] public Guid C16 { get; set; }
        [Column, NotNull] public string Payload { get; set; } = string.Empty;
    }

    private sealed class AsyncOnlyEncoder : ICursorEncoder
    {
        private readonly ICursorEncoder _inner = HmacCursorEncoder.DevelopmentDefault;
        public int DecodeAsyncCalls { get; private set; }

        public string? Encode(string? rawCursor) => _inner.Encode(rawCursor);

        public string? Decode(string? opaqueCursor)
            => throw new NotSupportedException("Synchronous Decode must not be called on async LinqToDB paths.");

        public ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)
        {
            DecodeAsyncCalls++;
            return ValueTask.FromResult(_inner.Decode(opaqueCursor));
        }
    }

    private DataConnection CreateDb(List<string>? capturedSql = null)
    {
        var options = new DataOptions().UseSQLiteMicrosoft(_connection.ConnectionString);
        var db = new DataConnection(options);
        if (capturedSql != null)
        {
            db.OnTraceConnection = info =>
            {
                if (info.TraceInfoStep == TraceInfoStep.BeforeExecute && !string.IsNullOrEmpty(info.SqlText))
                {
                    capturedSql.Add(info.SqlText);
                }
            };
        }
        return db;
    }

    [Fact]
    public async Task Keyset_ClosureParameterization_EmitsSqlParameters_AndOmitsCoalesce()
    {
        using var db = CreateDb();
        db.CreateTable<SixteenColRow>();

        var rows = Enumerable.Range(1, 5).Select(i => new SixteenColRow
        {
            C1 = i,
            C15 = $"Key_{i:D2}",
            C16 = Guid.Parse($"00000000-0000-0000-0000-00000000000{i}"),
            Payload = $"P{i}"
        }).ToList();
        await db.BulkCopyAsync(rows);

        var table = db.GetTable<SixteenColRow>();
        var page1 = await table
            .Keyset(new CursorPaginationParameters { First = 2 })
            .Ascending(x => x.C15)
            .Descending(x => x.C16)
            .ToCursorPagedListAsync();

        var page2 = await table
            .Keyset(new CursorPaginationParameters { First = 2, After = page1.EndCursor })
            .Ascending(x => x.C15)
            .Descending(x => x.C16)
            .ToCursorPagedListAsync();

        page2.Should().HaveCount(2);
        page2[0].C1.Should().Be(3);

        var sql = db.LastQuery;
        sql.Should().NotBeNullOrEmpty();
        sql!.ToUpperInvariant().Should().NotContain("COALESCE(");
        sql.Should().NotContain("'Key_02'");
    }

    [Fact]
    public async Task Keyset_16ColumnMixedDirection_ForwardBackwardAndBeforeOnly_MatchesInMemoryOracle()
    {
        using var db = CreateDb();
        db.CreateTable<SixteenColRow>();

        var rows = new List<SixteenColRow>();
        for (int i = 0; i < 15; i++)
        {
            rows.Add(new SixteenColRow
            {
                C1 = i / 5,
                C2 = i % 2,
                C3 = i / 3,
                C4 = 100 - i,
                C5 = i % 4,
                C6 = 50 - (i % 7),
                C7 = i / 2,
                C8 = 200 - i,
                C9 = i,
                C10 = 1000 - i,
                C11 = i * 2,
                C12 = 500 - i,
                C13 = i + 10,
                C14 = 300 - i,
                C15 = $"K{i:D3}",
                C16 = Guid.Parse($"00000000-0000-0000-0000-{i + 1:D12}"),
                Payload = $"Row_{i}"
            });
        }
        await db.BulkCopyAsync(rows);

        var oracle = rows
            .OrderBy(e => e.C1).ThenByDescending(e => e.C2)
            .ThenBy(e => e.C3).ThenByDescending(e => e.C4)
            .ThenBy(e => e.C5).ThenByDescending(e => e.C6)
            .ThenBy(e => e.C7).ThenByDescending(e => e.C8)
            .ThenBy(e => e.C9).ThenByDescending(e => e.C10)
            .ThenBy(e => e.C11).ThenByDescending(e => e.C12)
            .ThenBy(e => e.C13).ThenByDescending(e => e.C14)
            .ThenBy(e => e.C15).ThenByDescending(e => e.C16)
            .Select(e => e.Payload)
            .ToList();

        var table = db.GetTable<SixteenColRow>();

        KeysetBuilder<SixteenColRow> Configure16(KeysetBuilder<SixteenColRow> b) => b
            .Ascending(e => e.C1).Descending(e => e.C2)
            .Ascending(e => e.C3).Descending(e => e.C4)
            .Ascending(e => e.C5).Descending(e => e.C6)
            .Ascending(e => e.C7).Descending(e => e.C8)
            .Ascending(e => e.C9).Descending(e => e.C10)
            .Ascending(e => e.C11).Descending(e => e.C12)
            .Ascending(e => e.C13).Descending(e => e.C14)
            .Ascending(e => e.C15).Descending(e => e.C16);

        var forward = new List<string>();
        var pages = new List<ICursorPagedList<SixteenColRow>>();
        string? after = null;
        do
        {
            var page = await Configure16(table.Keyset(new CursorPaginationParameters { First = 4, After = after }))
                .ToCursorPagedListAsync();
            pages.Add(page);
            forward.AddRange(page.Select(e => e.Payload));
            after = page.HasNextPage ? page.EndCursor : null;
        }
        while (after != null);

        forward.Should().Equal(oracle);

        var backToPage2 = await Configure16(
                table.Keyset(new CursorPaginationParameters { Last = 4, Before = pages[2].StartCursor }))
            .ToCursorPagedListAsync();
        backToPage2.Select(e => e.Payload).Should().Equal(pages[1].Select(e => e.Payload));
        backToPage2.HasPreviousPage.Should().BeTrue();
        backToPage2.HasNextPage.Should().BeTrue();

        // Before-only without Last defaults to backward pagination
        var backBeforeOnly = await Configure16(
                table.Keyset(new CursorPaginationParameters { Before = pages[1].StartCursor }, defaultPageSize: 4))
            .ToCursorPagedListAsync();
        backBeforeOnly.Select(e => e.Payload).Should().Equal(pages[0].Select(e => e.Payload));
        backBeforeOnly.HasPreviousPage.Should().BeFalse();
        backBeforeOnly.HasNextPage.Should().BeTrue();
    }

    [Fact]
    public async Task Keyset_WithTenant_UnconditionallyRejectsLegacyAndUnprefixedCursors_AndUsesDecodeAsync()
    {
        using var db = CreateDb();
        db.CreateTable<SixteenColRow>();
        await db.BulkCopyAsync(Enumerable.Range(1, 4).Select(i => new SixteenColRow
        {
            C1 = i,
            C15 = $"N{i}",
            C16 = Guid.Parse($"00000000-0000-0000-0000-00000000000{i}"),
            Payload = $"P{i}"
        }));

        var table = db.GetTable<SixteenColRow>();
        var asyncEncoder = new AsyncOnlyEncoder();

        var page1 = await table
            .Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: asyncEncoder)
            .WithTenant("tenant-1")
            .Ascending(e => e.C1)
            .ToCursorPagedListAsync();

        var page2 = await table
            .Keyset(new CursorPaginationParameters { First = 1, After = page1.EndCursor }, cursorEncoder: asyncEncoder)
            .WithTenant("tenant-1")
            .Ascending(e => e.C1)
            .ToCursorPagedListAsync();
        page2.Should().ContainSingle(x => x.C1 == 2);
        asyncEncoder.DecodeAsyncCalls.Should().Be(1);

        // Legacy M| and unprefixed cursors rejected even if acceptLegacyCursors: true was specified before WithTenant
        var legacyM = asyncEncoder.Encode("M|1");
        Func<Task> legacyMAct = () => table
            .Keyset(new CursorPaginationParameters { First = 1, After = legacyM }, cursorEncoder: asyncEncoder, acceptLegacyCursors: true)
            .WithTenant("tenant-1")
            .Ascending(e => e.C1)
            .ToCursorPagedListAsync();
        await legacyMAct.Should().ThrowAsync<InvalidPaginationCursorException>();

        var unprefixed = asyncEncoder.Encode("1");
        Func<Task> unprefixedAct = () => table
            .Keyset(new CursorPaginationParameters { First = 1, After = unprefixed }, cursorEncoder: asyncEncoder, acceptLegacyCursors: true)
            .WithTenant("tenant-1")
            .Ascending(e => e.C1)
            .ToCursorPagedListAsync();
        await unprefixedAct.Should().ThrowAsync<InvalidPaginationCursorException>();
    }

    [Fact]
    public async Task AsKeysetStreamAsync_ResistsShortTtlAndReplay_AndProjectedCursorUsesDecodeAsyncAndOverflowGuard()
    {
        using var db = CreateDb();
        db.CreateTable<SixteenColRow>();
        await db.BulkCopyAsync(Enumerable.Range(1, 10).Select(i => new SixteenColRow
        {
            C1 = i,
            C15 = $"N{i:D2}",
            C16 = Guid.Parse($"00000000-0000-0000-0000-0000000000{i:D2}"),
            Payload = $"P{i}"
        }));

        var table = db.GetTable<SixteenColRow>();
        var replayStore = new InMemoryCursorReplayStore();
        var shortLivedEncoder = new HmacCursorEncoder(
            "secret-key-at-least-32-characters-long!",
            timeToLive: TimeSpan.FromMilliseconds(40),
            clockSkewTolerance: TimeSpan.Zero,
            replayStore: replayStore);

        var streamed = new List<SixteenColRow>();
        await foreach (var item in table.AsKeysetStreamAsync(x => x.C1, SortDirection.Ascending, batchSize: 3, cursorEncoder: shortLivedEncoder))
        {
            streamed.Add(item);
            if (streamed.Count == 3)
            {
                await Task.Delay(80);
            }
        }
        streamed.Select(x => x.C1).Should().Equal(Enumerable.Range(1, 10));

        // Async DecodeAsync in QueryableCursorProjectionExtensions + Before-only backward navigation
        var asyncEncoder = new AsyncOnlyEncoder();
        var projPage1 = await table.ToCursorPagedListAsync(
            x => new { x.C1, x.Payload },
            x => x.C1,
            r => r.C1,
            new CursorPaginationParameters { First = 3 },
            cursorEncoder: asyncEncoder);

        var projPage2 = await table.ToCursorPagedListAsync(
            x => new { x.C1, x.Payload },
            x => x.C1,
            r => r.C1,
            new CursorPaginationParameters { First = 3, After = projPage1.EndCursor },
            cursorEncoder: asyncEncoder);
        projPage2.Select(x => x.C1).Should().Equal(4, 5, 6);
        asyncEncoder.DecodeAsyncCalls.Should().Be(1);

        var projBackBeforeOnly = await table.ToCursorPagedListAsync(
            x => new { x.C1, x.Payload },
            x => x.C1,
            r => r.C1,
            new CursorPaginationParameters { Before = projPage2.StartCursor },
            defaultPageSize: 3,
            cursorEncoder: asyncEncoder);
        projBackBeforeOnly.Select(x => x.C1).Should().Equal(1, 2, 3);

        // Max allowed PageSize (100,000) succeeds; excessive PageSize throws ArgumentOutOfRangeException
        var maxPage = await table.ToPagedListAsync(
            new PaginationParameters { Page = 1, PageSize = 100_000 },
            countTotal: false,
            maxPageSize: 100_000);
        maxPage.Should().HaveCount(10);
        maxPage.HasNextPage.Should().BeFalse();

        Action excessiveSize = () => _ = new PaginationParameters { Page = 1, PageSize = int.MaxValue };
        excessiveSize.Should().Throw<ArgumentOutOfRangeException>();

        // chunkSize <= 0 throws ArgumentOutOfRangeException
        Action badBatch = () => table.AsKeysetStreamAsync(x => x.C1, batchSize: 0);
        badBatch.Should().Throw<ArgumentOutOfRangeException>();
    }
}
