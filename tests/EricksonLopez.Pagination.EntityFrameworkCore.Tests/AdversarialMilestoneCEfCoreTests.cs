// Copyright © Erickson Lopez. MIT License.
#nullable enable
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace EricksonLopez.Pagination.EntityFrameworkCore.Tests;

public sealed class AdversarialMilestoneCEfCoreTests
{
    private sealed class SixteenColEntity
    {
        public int C1 { get; set; }
        public int C2 { get; set; }
        public int C3 { get; set; }
        public int C4 { get; set; }
        public int C5 { get; set; }
        public int C6 { get; set; }
        public int C7 { get; set; }
        public int C8 { get; set; }
        public int C9 { get; set; }
        public long C10 { get; set; }
        public int C11 { get; set; }
        public int C12 { get; set; }
        public int C13 { get; set; }
        public int C14 { get; set; }
        public string C15 { get; set; } = string.Empty;
        public Guid C16 { get; set; }
        public string Payload { get; set; } = string.Empty;
    }

    private sealed class CompositePkDeferredEntity
    {
        public string TenantId { get; set; } = string.Empty;
        public int Bucket { get; set; }
        public int SequenceId { get; set; }
        public int Score { get; set; }
        public string Title { get; set; } = string.Empty;
    }

    private sealed class TenantFilteredEntity
    {
        public int Id { get; set; }
        public string TenantId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
    }

    private sealed class MilestoneCDbContext : DbContext
    {
        public string ActiveTenant { get; set; } = "tenant-a";

        public MilestoneCDbContext(DbContextOptions<MilestoneCDbContext> options) : base(options) { }

        public DbSet<SixteenColEntity> SixteenCols => Set<SixteenColEntity>();
        public DbSet<CompositePkDeferredEntity> CompositeDeferred => Set<CompositePkDeferredEntity>();
        public DbSet<TenantFilteredEntity> TenantFiltered => Set<TenantFilteredEntity>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<SixteenColEntity>()
                .HasKey(e => new { e.C1, e.C16 });

            modelBuilder.Entity<CompositePkDeferredEntity>()
                .HasKey(e => new { e.TenantId, e.Bucket, e.SequenceId });

            modelBuilder.Entity<TenantFilteredEntity>()
                .HasQueryFilter(e => e.TenantId == ActiveTenant);
        }
    }

    private sealed class CommandCaptureInterceptor : DbCommandInterceptor
    {
        public List<(string Sql, List<(string Name, object? Value)> Parameters)> Commands { get; } = new();

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Capture(command);
            return base.ReaderExecuting(command, eventData, result);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Capture(command);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        private void Capture(DbCommand command)
        {
            var parms = new List<(string, object?)>();
            foreach (DbParameter p in command.Parameters)
            {
                parms.Add((p.ParameterName, p.Value));
            }
            Commands.Add((command.CommandText, parms));
        }
    }

    private sealed class AsyncOnlyCursorEncoder : ICursorEncoder
    {
        private readonly ICursorEncoder _inner = HmacCursorEncoder.DevelopmentDefault;
        public int DecodeAsyncCalls { get; private set; }

        public string? Encode(string? rawCursor) => _inner.Encode(rawCursor);

        public string? Decode(string? opaqueCursor)
            => throw new NotSupportedException("Synchronous Decode must not be called on async EF Core paths.");

        public ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)
        {
            DecodeAsyncCalls++;
            return ValueTask.FromResult(_inner.Decode(opaqueCursor));
        }
    }

    private static async Task<(SqliteConnection Connection, MilestoneCDbContext Context)> CreateSqliteContextAsync(
        CommandCaptureInterceptor? interceptor = null)
    {
        var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        var builder = new DbContextOptionsBuilder<MilestoneCDbContext>().UseSqlite(conn);
        if (interceptor != null)
        {
            builder.AddInterceptors(interceptor);
        }

        var ctx = new MilestoneCDbContext(builder.Options);
        await ctx.Database.EnsureCreatedAsync();
        return (conn, ctx);
    }

    [Fact]
    public async Task Keyset_ClosureParameterization_UsesSqlParameters_AndOmitsCoalesce()
    {
        var interceptor = new CommandCaptureInterceptor();
        var (conn, ctx) = await CreateSqliteContextAsync(interceptor);
        await using var _ = conn;
        await using var __ = ctx;

        var guids = Enumerable.Range(1, 5)
            .Select(i => Guid.Parse($"00000000-0000-0000-0000-00000000000{i}"))
            .ToArray();

        for (int i = 0; i < 5; i++)
        {
            ctx.SixteenCols.Add(new SixteenColEntity
            {
                C1 = i + 1,
                C15 = $"Name_{i + 1:D2}",
                C16 = guids[i],
                Payload = $"P{i + 1}"
            });
        }
        await ctx.SaveChangesAsync();

        var page1 = await ctx.SixteenCols
            .Keyset(new CursorPaginationParameters { First = 2 })
            .Ascending(e => e.C15)
            .Descending(e => e.C16)
            .ToCursorPagedListAsync();

        interceptor.Commands.Clear();

        var page2 = await ctx.SixteenCols
            .Keyset(new CursorPaginationParameters { First = 2, After = page1.EndCursor })
            .Ascending(e => e.C15)
            .Descending(e => e.C16)
            .ToCursorPagedListAsync();

        page2.Should().HaveCount(2);
        page2[0].C1.Should().Be(3);

        interceptor.Commands.Should().ContainSingle();
        var (sql, parms) = interceptor.Commands[0];
        sql.ToUpperInvariant().Should().NotContain("COALESCE(");
        sql.Should().NotContain("Name_02");
        parms.Select(p => p.Value?.ToString()).Should().Contain("Name_02");
        parms.Select(p => p.Value).Should().Contain(guids[1]);
    }

    [Fact]
    public async Task Keyset_16ColumnMixedDirection_ForwardAndBackwardAndBeforeOnly_MatchesInMemoryOracle()
    {
        var (conn, ctx) = await CreateSqliteContextAsync();
        await using var _ = conn;
        await using var __ = ctx;

        var rows = new List<SixteenColEntity>();
        for (int i = 0; i < 15; i++)
        {
            rows.Add(new SixteenColEntity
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
        ctx.SixteenCols.AddRange(rows);
        await ctx.SaveChangesAsync();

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

        KeysetBuilder<SixteenColEntity> Configure16(KeysetBuilder<SixteenColEntity> b) => b
            .Ascending(e => e.C1).Descending(e => e.C2)
            .Ascending(e => e.C3).Descending(e => e.C4)
            .Ascending(e => e.C5).Descending(e => e.C6)
            .Ascending(e => e.C7).Descending(e => e.C8)
            .Ascending(e => e.C9).Descending(e => e.C10)
            .Ascending(e => e.C11).Descending(e => e.C12)
            .Ascending(e => e.C13).Descending(e => e.C14)
            .Ascending(e => e.C15).Descending(e => e.C16);

        // Full forward traversal in pages of 4
        var collectedForward = new List<string>();
        var pages = new List<ICursorPagedList<SixteenColEntity>>();
        string? after = null;
        do
        {
            var page = await Configure16(ctx.SixteenCols.Keyset(new CursorPaginationParameters { First = 4, After = after }))
                .ToCursorPagedListAsync();
            pages.Add(page);
            collectedForward.AddRange(page.Select(e => e.Payload));
            after = page.HasNextPage ? page.EndCursor : null;
        }
        while (after != null);

        collectedForward.Should().Equal(oracle);

        // Backward traversal via Last + Before from page 3's StartCursor -> must reproduce page 2 exactly
        var backToPage2 = await Configure16(
                ctx.SixteenCols.Keyset(new CursorPaginationParameters { Last = 4, Before = pages[2].StartCursor }))
            .ToCursorPagedListAsync();
        backToPage2.Select(e => e.Payload).Should().Equal(pages[1].Select(e => e.Payload));
        backToPage2.HasPreviousPage.Should().BeTrue();
        backToPage2.HasNextPage.Should().BeTrue();

        // Backward navigation with Before-only (Last == null) must default to backward direction, not forward
        var backBeforeOnly = await Configure16(
                ctx.SixteenCols.Keyset(new CursorPaginationParameters { Before = pages[1].StartCursor }, defaultPageSize: 4))
            .ToCursorPagedListAsync();
        backBeforeOnly.Select(e => e.Payload).Should().Equal(pages[0].Select(e => e.Payload));
        backBeforeOnly.HasPreviousPage.Should().BeFalse();
        backBeforeOnly.HasNextPage.Should().BeTrue();

        // Projection overload supports 16 mixed-direction columns too
        var projected = await Configure16(ctx.SixteenCols.Keyset(new CursorPaginationParameters { First = 4 }))
            .ToCursorPagedListAsync(e => e.Payload);
        projected.Should().Equal(oracle.Take(4));
    }

    [Fact]
    public async Task Keyset_WithTenant_UnconditionallyForbidsLegacyV1AndUnprefixedCursors_AndUsesDecodeAsync()
    {
        var (conn, ctx) = await CreateSqliteContextAsync();
        await using var _ = conn;
        await using var __ = ctx;

        ctx.TenantFiltered.AddRange(
            new TenantFilteredEntity { Id = 1, TenantId = "tenant-a", Name = "A1" },
            new TenantFilteredEntity { Id = 2, TenantId = "tenant-a", Name = "A2" },
            new TenantFilteredEntity { Id = 3, TenantId = "tenant-a", Name = "A3" });
        await ctx.SaveChangesAsync();

        var asyncEncoder = new AsyncOnlyCursorEncoder();
        var validPage1 = await ctx.TenantFiltered
            .Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: asyncEncoder)
            .WithTenant("tenant-a")
            .Ascending(e => e.Id)
            .ToCursorPagedListAsync();

        // Valid same-tenant cursor invokes DecodeAsync cleanly
        var validPage2 = await ctx.TenantFiltered
            .Keyset(new CursorPaginationParameters { First = 1, After = validPage1.EndCursor }, cursorEncoder: asyncEncoder)
            .WithTenant("tenant-a")
            .Ascending(e => e.Id)
            .ToCursorPagedListAsync();
        validPage2[0].Id.Should().Be(2);
        asyncEncoder.DecodeAsyncCalls.Should().Be(1);

        // Cross-tenant cursor rejected
        Func<Task> crossTenant = () => ctx.TenantFiltered
            .Keyset(new CursorPaginationParameters { First = 1, After = validPage1.EndCursor }, cursorEncoder: asyncEncoder)
            .WithTenant("tenant-b")
            .Ascending(e => e.Id)
            .ToCursorPagedListAsync();
        await crossTenant.Should().ThrowAsync<InvalidPaginationCursorException>();

        // Even with acceptLegacyCursors: true before WithTenant, M|... AND unprefixed cursors MUST be rejected
        var legacyM = asyncEncoder.Encode("M|1");
        Func<Task> legacyMAct = () => ctx.TenantFiltered
            .Keyset(new CursorPaginationParameters { First = 1, After = legacyM }, cursorEncoder: asyncEncoder, acceptLegacyCursors: true)
            .WithTenant("tenant-a")
            .Ascending(e => e.Id)
            .ToCursorPagedListAsync();
        await legacyMAct.Should().ThrowAsync<InvalidPaginationCursorException>();

        var unprefixed = asyncEncoder.Encode("1");
        Func<Task> unprefixedAct = () => ctx.TenantFiltered
            .Keyset(new CursorPaginationParameters { First = 1, After = unprefixed }, cursorEncoder: asyncEncoder, acceptLegacyCursors: true)
            .WithTenant("tenant-a")
            .Ascending(e => e.Id)
            .ToCursorPagedListAsync();
        await unprefixedAct.Should().ThrowAsync<InvalidPaginationCursorException>();

        // Default acceptLegacyCursors=false without WithTenant also rejects unprefixed legacy cursors
        Func<Task> defaultUnprefixedAct = () => ctx.TenantFiltered
            .Keyset(new CursorPaginationParameters { First = 1, After = unprefixed }, cursorEncoder: asyncEncoder)
            .Ascending(e => e.Id)
            .ToCursorPagedListAsync();
        await defaultUnprefixedAct.Should().ThrowAsync<InvalidPaginationCursorException>();
    }

    [Fact]
    public async Task PartitionByKeysetAsync_HandlesSkew_AndExtremeIntAndLongBoundsWithoutOverflow()
    {
        var (conn, ctx) = await CreateSqliteContextAsync();
        await using var _ = conn;
        await using var __ = ctx;

        // 1. Empty table
        var emptyPartitions = await ctx.TenantFiltered
            .IgnoreQueryFilters()
            .PartitionByKeysetAsync(e => e.Id, partitionCount: 4);
        emptyPartitions.Should().BeEmpty();

        // 2. Skewed int IDs near int.MaxValue (prevents (int)lowerLong overflow wraparound)
        ctx.TenantFiltered.AddRange(
            new TenantFilteredEntity { Id = int.MaxValue - 4, TenantId = "t", Name = "1" },
            new TenantFilteredEntity { Id = int.MaxValue - 3, TenantId = "t", Name = "2" },
            new TenantFilteredEntity { Id = int.MaxValue - 2, TenantId = "t", Name = "3" },
            new TenantFilteredEntity { Id = int.MaxValue, TenantId = "t", Name = "4" });
        await ctx.SaveChangesAsync();

        var intPartitions = await ctx.TenantFiltered
            .IgnoreQueryFilters()
            .PartitionByKeysetAsync(e => e.Id, partitionCount: 3);

        intPartitions.Should().NotBeEmpty();
        var seenIds = new HashSet<int>();
        foreach (var p in intPartitions)
        {
            p.LowerBound.Should().BeLessThanOrEqualTo(p.UpperBound);
            var batch = await ctx.TenantFiltered.IgnoreQueryFilters()
                .Where(e => e.Id >= p.LowerBound && e.Id <= p.UpperBound)
                .ToListAsync();
            foreach (var item in batch)
            {
                seenIds.Add(item.Id).Should().BeTrue("partitions must be disjoint");
            }
        }
        seenIds.Should().BeEquivalentTo(new[] { int.MaxValue - 4, int.MaxValue - 3, int.MaxValue - 2, int.MaxValue });

        // 3. Extreme long bounds (long.MinValue .. long.MaxValue) must not throw OverflowException
        ctx.SixteenCols.AddRange(
            new SixteenColEntity { C1 = 1, C10 = long.MinValue, C16 = Guid.NewGuid() },
            new SixteenColEntity { C1 = 2, C10 = 0L, C16 = Guid.NewGuid() },
            new SixteenColEntity { C1 = 3, C10 = long.MaxValue, C16 = Guid.NewGuid() });
        await ctx.SaveChangesAsync();

        var longPartitions = await ctx.SixteenCols
            .PartitionByKeysetAsync(e => e.C10, partitionCount: 4);

        longPartitions.Should().HaveCount(4);
        longPartitions[0].LowerBound.Should().Be(long.MinValue);
        longPartitions[^1].UpperBound.Should().Be(long.MaxValue);
        for (int i = 1; i < longPartitions.Count; i++)
        {
            longPartitions[i].LowerBound.Should().BeGreaterThan(longPartitions[i - 1].UpperBound);
        }
    }

    [Fact]
    public async Task ToPagedListDeferredAsync_CompositePk_PreservesCustomOrderAndNullCountOnEmptyPage()
    {
        var (conn, ctx) = await CreateSqliteContextAsync();
        await using var _ = conn;
        await using var __ = ctx;

        ctx.CompositeDeferred.AddRange(
            new CompositePkDeferredEntity { TenantId = "t1", Bucket = 1, SequenceId = 1, Score = 50, Title = "B" },
            new CompositePkDeferredEntity { TenantId = "t1", Bucket = 1, SequenceId = 2, Score = 90, Title = "A" },
            new CompositePkDeferredEntity { TenantId = "t1", Bucket = 2, SequenceId = 1, Score = 90, Title = "C" },
            new CompositePkDeferredEntity { TenantId = "t2", Bucket = 1, SequenceId = 1, Score = 10, Title = "Z" });
        await ctx.SaveChangesAsync();

        var ordered = ctx.CompositeDeferred
            .OrderByDescending(e => e.Score)
            .ThenBy(e => e.Title);

        // Single IModel-driven overload with composite 3-column PK preserves Score DESC, Title ASC order
        var page1 = await ordered.ToPagedListDeferredAsync(new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true);
        page1.TotalCount.Should().Be(4);
        page1.Select(x => x.Title).Should().Equal("A", "C");

        var page2 = await ordered.ToPagedListDeferredAsync(new PaginationParameters { Page = 2, PageSize = 2 }, countTotal: false);
        page2.TotalCount.Should().BeNull();
        page2.HasNextPage.Should().BeFalse();
        page2.Select(x => x.Title).Should().Equal("B", "Z");

        // Out-of-range empty page with countTotal: false MUST keep TotalCount == null (not 0)
        var emptyPage = await ordered.ToPagedListDeferredAsync(new PaginationParameters { Page = 10, PageSize = 2 }, countTotal: false);
        emptyPage.Should().BeEmpty();
        emptyPage.TotalCount.Should().BeNull();

        // Projection fallback (keyless / DTO) delegates cleanly to ToPagedListAsync
        var projected = await ordered
            .Select(e => new { e.Title, e.Score })
            .ToPagedListDeferredAsync(new PaginationParameters { Page = 1, PageSize = 2 }, countTotal: true);
        projected.TotalCount.Should().Be(4);
        projected.Select(x => x.Title).Should().Equal("A", "C");
    }

    [Fact]
    public async Task AsKeysetStreamAsync_ResistsShortHmacTtlAndReplay_AndGuardsDuplicateKeysAndTracking()
    {
        var (conn, ctx) = await CreateSqliteContextAsync();
        await using var _ = conn;
        await using var __ = ctx;

        for (int i = 1; i <= 15; i++)
        {
            ctx.TenantFiltered.Add(new TenantFilteredEntity
            {
                Id = i,
                TenantId = "tenant-a",
                Name = i <= 10 ? "SameName" : $"Unique_{i}"
            });
        }
        await ctx.SaveChangesAsync();
        ctx.ChangeTracker.Clear();

        // Short 40ms TTL + replay store would fail mid-stream if re-parsing cursor tokens per batch
        var replayStore = new InMemoryCursorReplayStore();
        var shortLivedEncoder = new HmacCursorEncoder(
            "secret-key-at-least-32-characters-long!",
            timeToLive: TimeSpan.FromMilliseconds(40),
            clockSkewTolerance: TimeSpan.Zero,
            replayStore: replayStore);

        var streamed = new List<TenantFilteredEntity>();
        await foreach (var item in ctx.TenantFiltered
            .AsKeysetStreamAsync(e => e.Id, SortDirection.Ascending, batchSize: 4, cursorEncoder: shortLivedEncoder))
        {
            streamed.Add(item);
            if (streamed.Count == 4)
            {
                await Task.Delay(80); // Exceeds 40ms cursor TTL mid-stream
            }
        }

        streamed.Select(x => x.Id).Should().Equal(Enumerable.Range(1, 15));
        ctx.ChangeTracker.Entries().Should().BeEmpty("AsKeysetStreamAsync must use AsNoTracking for O(batchSize) memory");

        // Invalid batchSize throws synchronously
        Action zeroBatch = () => ctx.TenantFiltered.AsKeysetStreamAsync(e => e.Id, batchSize: 0);
        zeroBatch.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task OraclePaginationExtensions_ParameterizesIdentifiers_AndClampsNegativeNumRows()
    {
        var (conn, ctx) = await CreateSqliteContextAsync();
        await using var _ = conn;
        await using var __ = ctx;

        conn.CreateFunction<object?, long, long>("NVL", (val, fallback) =>
            val == null || val is DBNull ? fallback : Convert.ToInt64(val));

        await ctx.Database.ExecuteSqlRawAsync("CREATE TABLE USER_TABLES (TABLE_NAME TEXT, NUM_ROWS REAL);");
        await ctx.Database.ExecuteSqlRawAsync("CREATE TABLE ALL_TABLES (TABLE_NAME TEXT, OWNER TEXT, NUM_ROWS REAL);");
        await ctx.Database.ExecuteSqlRawAsync("INSERT INTO USER_TABLES (TABLE_NAME, NUM_ROWS) VALUES ('ORDERS', -1);");
        await ctx.Database.ExecuteSqlRawAsync("INSERT INTO ALL_TABLES (TABLE_NAME, OWNER, NUM_ROWS) VALUES ('ORDERS', 'APP', 4200);");

        // Unanalyzed NUM_ROWS = -1 must clamp to 0L
        long unanalyzed = await ctx.GetOracleApproximateCountAsync("orders");
        unanalyzed.Should().Be(0L);

        // Schema-qualified lookup binds :schemaName safely
        long approx = await ctx.GetOracleApproximateCountAsync("orders", "app");
        approx.Should().Be(4200L);

        // SQL injection attempts in table or schema name must throw ArgumentException
        Func<Task> badTable = () => ctx.GetOracleApproximateCountAsync("orders; DROP TABLE users");
        await badTable.Should().ThrowAsync<ArgumentException>();

        Func<Task> badSchema = () => ctx.GetOracleApproximateCountAsync("orders", "app' OR '1'='1");
        await badSchema.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task GetTotalCountAsync_UseApproximateCount_OnUnsupportedSqliteProvider_ThrowsArgumentException()
    {
        var (conn, ctx) = await CreateSqliteContextAsync();
        await using var _ = conn;
        await using var __ = ctx;

        ctx.TenantFiltered.Add(new TenantFilteredEntity { Id = 1, TenantId = "tenant-a", Name = "A1" });
        await ctx.SaveChangesAsync();

        Func<Task> act = () => ctx.TenantFiltered
            .ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 10 }, countTotal: true, useApproximateCount: true);
        await act.Should().ThrowAsync<ArgumentException>()
            .WithMessage("*useApproximateCount is not supported for the current provider*");
    }

    [Fact]
    public async Task OffsetOverflow_GetCheckedSkip_And_EfCoreToPagedListAsync_ThrowArgumentOutOfRangeException()
    {
        var (conn, ctx) = await CreateSqliteContextAsync();
        await using var _ = conn;
        await using var __ = ctx;

        var parameters = new PaginationParameters { Page = int.MaxValue, PageSize = 100 };
        Action skipOverflow = () => parameters.GetCheckedSkip();
        skipOverflow.Should().Throw<ArgumentOutOfRangeException>();

        Func<Task> efOverflow = () => ctx.TenantFiltered.ToPagedListAsync(parameters);
        await efOverflow.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }
}
