// Copyright © Erickson Lopez. MIT License.
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Dapper;
using EricksonLopez.Pagination.EntityFrameworkCore;
using EricksonLopez.Pagination.LinqToDB;
using LinqToDB;
using LinqToDB.Data;
using LinqToDB.Mapping;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.MsSql;
using Testcontainers.PostgreSql;
using Xunit;

namespace EricksonLopez.Pagination.IntegrationTests;

public sealed class CrossOrmDifferentialAndContainerTests
{
    [Table("DiffItems")]
    public sealed class DiffItem
    {
        [Column, global::LinqToDB.Mapping.PrimaryKey] public int Id { get; set; }
        [Column] public int Bucket { get; set; }
        [Column] public int Priority { get; set; }
        [Column, NotNull] public string Code { get; set; } = string.Empty;
        [Column] public DateTime CreatedAt { get; set; }
        [Column] public Guid ExternalId { get; set; }
        [Column, NotNull] public string TenantId { get; set; } = string.Empty;
    }

    private sealed class DiffDbContext : DbContext
    {
        public string? ActiveTenant { get; set; }

        public DiffDbContext(DbContextOptions<DiffDbContext> options) : base(options) { }

        public DbSet<DiffItem> DiffItems => Set<DiffItem>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<DiffItem>(b =>
            {
                b.ToTable("DiffItems");
                b.HasKey(x => x.Id);
                b.Property(x => x.Id).ValueGeneratedNever();
                if (ActiveTenant != null)
                {
                    b.HasQueryFilter(x => x.TenantId == ActiveTenant);
                }
            });
        }
    }

    [Fact]
    public async Task DifferentialOracle_EfCore_LinqToDB_And_Dapper_ProduceIdenticalMixedKeysetResults()
    {
        var connStr = $"DataSource=file:{Guid.NewGuid()}?mode=memory&cache=shared";
        await using var keeper = new SqliteConnection(connStr);
        await keeper.OpenAsync();

        var rng = new Random(20260401);
        var seed = Enumerable.Range(1, 35).Select(i => new DiffItem
        {
            Id = i,
            Bucket = rng.Next(1, 5),
            Priority = rng.Next(1, 8),
            Code = $"C_{rng.Next(10, 40):D2}",
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(i),
            ExternalId = Guid.Parse($"00000000-0000-0000-0000-{i:D12}"),
            TenantId = i % 2 == 0 ? "tA" : "tB"
        }).ToList();

        var efOpts = new DbContextOptionsBuilder<DiffDbContext>().UseSqlite(connStr).Options;
        await using (var setupCtx = new DiffDbContext(efOpts))
        {
            await setupCtx.Database.EnsureCreatedAsync();
            setupCtx.DiffItems.AddRange(seed);
            await setupCtx.SaveChangesAsync();
        }

        // In-memory oracle: Bucket ASC, Priority DESC, Code ASC, Id DESC
        var oracle = seed
            .OrderBy(x => x.Bucket)
            .ThenByDescending(x => x.Priority)
            .ThenBy(x => x.Code, StringComparer.Ordinal)
            .ThenByDescending(x => x.Id)
            .Select(x => x.Id)
            .ToList();

        // 1. EF Core full traversal (forward & backward)
        var efForward = new List<int>();
        string? efAfter = null;
        string? efMidStart = null;
        await using (var efCtx = new DiffDbContext(efOpts))
        {
            int pageIdx = 0;
            do
            {
                var page = await EntityFrameworkCore.QueryableExtensions.Keyset(
                        efCtx.DiffItems,
                        new CursorPaginationParameters { First = 6, After = efAfter })
                    .Ascending(x => x.Bucket)
                    .Descending(x => x.Priority)
                    .Ascending(x => x.Code)
                    .Descending(x => x.Id)
                    .ToCursorPagedListAsync();
                efForward.AddRange(page.Select(x => x.Id));
                if (pageIdx == 2) efMidStart = page.StartCursor;
                pageIdx++;
                efAfter = page.HasNextPage ? page.EndCursor : null;
            }
            while (efAfter != null);

            var efBack = await EntityFrameworkCore.QueryableExtensions.Keyset(
                    efCtx.DiffItems,
                    new CursorPaginationParameters { Last = 6, Before = efMidStart })
                .Ascending(x => x.Bucket)
                .Descending(x => x.Priority)
                .Ascending(x => x.Code)
                .Descending(x => x.Id)
                .ToCursorPagedListAsync();
            efBack.Select(x => x.Id).Should().Equal(oracle.Skip(6).Take(6));
        }

        // 2. LinqToDB full traversal (forward & backward)
        var l2dbForward = new List<int>();
        string? l2dbAfter = null;
        string? l2dbMidStart = null;
        using (var l2db = new DataConnection(new DataOptions().UseSQLiteMicrosoft(connStr)))
        {
            int pageIdx = 0;
            do
            {
                var page = await LinqToDB.QueryableLinqToDBExtensions.Keyset(
                        l2db.GetTable<DiffItem>(),
                        new CursorPaginationParameters { First = 6, After = l2dbAfter })
                    .Ascending(x => x.Bucket)
                    .Descending(x => x.Priority)
                    .Ascending(x => x.Code)
                    .Descending(x => x.Id)
                    .ToCursorPagedListAsync();
                l2dbForward.AddRange(page.Select(x => x.Id));
                if (pageIdx == 2) l2dbMidStart = page.StartCursor;
                pageIdx++;
                l2dbAfter = page.HasNextPage ? page.EndCursor : null;
            }
            while (l2dbAfter != null);

            var l2dbBack = await LinqToDB.QueryableLinqToDBExtensions.Keyset(
                    l2db.GetTable<DiffItem>(),
                    new CursorPaginationParameters { Last = 6, Before = l2dbMidStart })
                .Ascending(x => x.Bucket)
                .Descending(x => x.Priority)
                .Ascending(x => x.Code)
                .Descending(x => x.Id)
                .ToCursorPagedListAsync();
            l2dbBack.Select(x => x.Id).Should().Equal(oracle.Skip(6).Take(6));
        }

        // 3. Dapper full traversal (forward & backward)
        var dapperForward = new List<int>();
        string? dapperAfter = null;
        string? dapperMidStart = null;
        await using (var dapperConn = new SqliteConnection(connStr))
        {
            await dapperConn.OpenAsync();
            int pageIdx = 0;
            do
            {
                var page = await new DapperKeysetBuilder<DiffItem>(dapperConn, new CursorPaginationParameters { First = 6, After = dapperAfter })
                    .UseDialect(DatabaseDialect.Sqlite)
                    .Select("Id, Bucket, Priority, Code, TenantId")
                    .From("DiffItems")
                    .OrderBy("Bucket", SortDirection.Ascending)
                    .ThenBy("Priority", SortDirection.Descending)
                    .ThenBy("Code", SortDirection.Ascending)
                    .ThenBy("Id", SortDirection.Descending)
                    .WithCursorColumns(
                        x => x.Bucket.ToString(),
                        x => x.Priority.ToString(),
                        x => x.Code,
                        x => x.Id.ToString())
                    .WithCursorDecoder(
                        p => int.Parse(p[0]),
                        p => int.Parse(p[1]),
                        p => p[2],
                        p => int.Parse(p[3]))
                    .ExecuteAsync();
                dapperForward.AddRange(page.Select(x => x.Id));
                if (pageIdx == 2) dapperMidStart = page.StartCursor;
                pageIdx++;
                dapperAfter = page.HasNextPage ? page.EndCursor : null;
            }
            while (dapperAfter != null);

            var dapperBack = await new DapperKeysetBuilder<DiffItem>(dapperConn, new CursorPaginationParameters { Last = 6, Before = dapperMidStart })
                .UseDialect(DatabaseDialect.Sqlite)
                .Select("Id, Bucket, Priority, Code, TenantId")
                .From("DiffItems")
                .OrderBy("Bucket", SortDirection.Ascending)
                .ThenBy("Priority", SortDirection.Descending)
                .ThenBy("Code", SortDirection.Ascending)
                .ThenBy("Id", SortDirection.Descending)
                .WithCursorColumns(
                    x => x.Bucket.ToString(),
                    x => x.Priority.ToString(),
                    x => x.Code,
                    x => x.Id.ToString())
                .WithCursorDecoder(
                    p => int.Parse(p[0]),
                    p => int.Parse(p[1]),
                    p => p[2],
                    p => int.Parse(p[3]))
                .ExecuteAsync();
            dapperBack.Select(x => x.Id).Should().Equal(oracle.Skip(6).Take(6));
        }

        efForward.Should().Equal(oracle);
        l2dbForward.Should().Equal(oracle);
        dapperForward.Should().Equal(oracle);
    }

    [Fact]
    public async Task PostgreSqlContainer_MixedKeyset_MicrosecondDateTime_ApproximateCountSafety_And_Dapper()
    {
        await using var container = new PostgreSqlBuilder("postgres:16-alpine").Build();
        await container.StartAsync();

        var connStr = container.GetConnectionString();
        var efOpts = new DbContextOptionsBuilder<DiffDbContext>().UseNpgsql(connStr).Options;

        var baseDt = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        var items = Enumerable.Range(1, 20).Select(i => new DiffItem
        {
            Id = i,
            Bucket = i % 3,
            Priority = 100 - i,
            Code = $"PG_{i:D2}",
            CreatedAt = baseDt.AddMicroseconds(i * 17),
            ExternalId = Guid.Parse($"10000000-0000-0000-0000-{i:D12}"),
            TenantId = i <= 12 ? "tenant-a" : "tenant-b"
        }).ToList();

        await using (var ctx = new DiffDbContext(efOpts))
        {
            await ctx.Database.EnsureCreatedAsync();
            ctx.DiffItems.AddRange(items);
            await ctx.SaveChangesAsync();

            // Pre-ANALYZE reltuples is -1 on fresh PostgreSQL table -> ToPagedListAsync(..., useApproximateCount: true) falls back to exact count 20
            var preAnalyzePage = await ctx.DiffItems.ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 5 }, countTotal: true, useApproximateCount: true);
            preAnalyzePage.TotalCount.Should().Be(20);

            // Where predicate with useApproximateCount: true MUST NOT leak global table reltuples (20) -> must return 12
            await ctx.Database.ExecuteSqlRawAsync("ANALYZE \"DiffItems\";");
            var filteredApproxPage = await ctx.DiffItems
                .Where(x => x.TenantId == "tenant-a")
                .ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 5 }, countTotal: true, useApproximateCount: true);
            filteredApproxPage.TotalCount.Should().Be(12);

            // Microsecond DateTime + Guid descending keyset pagination on PostgreSQL
            var page1 = await EntityFrameworkCore.QueryableExtensions.Keyset(
                    ctx.DiffItems,
                    new CursorPaginationParameters { First = 5 })
                .Ascending(x => x.CreatedAt)
                .Descending(x => x.ExternalId)
                .ToCursorPagedListAsync();

            var page2 = await EntityFrameworkCore.QueryableExtensions.Keyset(
                    ctx.DiffItems,
                    new CursorPaginationParameters { First = 5, After = page1.EndCursor })
                .Ascending(x => x.CreatedAt)
                .Descending(x => x.ExternalId)
                .ToCursorPagedListAsync();

            page1.Select(x => x.Id).Should().Equal(1, 2, 3, 4, 5);
            page2.Select(x => x.Id).Should().Equal(6, 7, 8, 9, 10);

            // Deferred join on PostgreSQL preserves non-PK ORDER BY
            var deferred = await ctx.DiffItems
                .OrderByDescending(x => x.Priority)
                .ThenBy(x => x.Id)
                .ToPagedListDeferredAsync(new PaginationParameters { Page = 2, PageSize = 4 }, countTotal: true);
            deferred.TotalCount.Should().Be(20);
            deferred.Select(x => x.Id).Should().Equal(5, 6, 7, 8);
        }

        // Dapper on real PostgreSQL (same-direction tuple syntax + window count)
        await using var npgConn = new NpgsqlConnection(connStr);
        await npgConn.OpenAsync();
        await npgConn.ExecuteAsync("CREATE TABLE dapper_items (id INT PRIMARY KEY, bucket INT NOT NULL, code TEXT NOT NULL);");
        await npgConn.ExecuteAsync("INSERT INTO dapper_items (id, bucket, code) SELECT g, g % 3, 'C' || g FROM generate_series(1, 15) AS g;");

        var dapperPage1 = await new DapperKeysetBuilder<DiffItem>(npgConn, new CursorPaginationParameters { First = 5 })
            .UseDialect(DatabaseDialect.PostgreSql)
            .From("dapper_items")
            .OrderBy("bucket", SortDirection.Ascending)
            .ThenBy("id", SortDirection.Ascending)
            .WithCursorColumns(x => x.Bucket.ToString(), x => x.Id.ToString())
            .WithCursorDecoder(p => int.Parse(p[0]), p => int.Parse(p[1]))
            .ExecuteAsync();
        dapperPage1.Should().HaveCount(5);

        var dapperPage2 = await new DapperKeysetBuilder<DiffItem>(npgConn, new CursorPaginationParameters { First = 5, After = dapperPage1.EndCursor })
            .UseDialect(DatabaseDialect.PostgreSql)
            .From("dapper_items")
            .OrderBy("bucket", SortDirection.Ascending)
            .ThenBy("id", SortDirection.Ascending)
            .WithCursorColumns(x => x.Bucket.ToString(), x => x.Id.ToString())
            .WithCursorDecoder(p => int.Parse(p[0]), p => int.Parse(p[1]))
            .ExecuteAsync();
        dapperPage2.Should().HaveCount(5);
        dapperPage2.Select(x => x.Id).Should().NotIntersectWith(dapperPage1.Select(x => x.Id));

        var winRows = await npgConn.ToPagedListWithWindowCountAsync<DiffItem, WindowDiffRow>(
            "SELECT id, code, COUNT(*) OVER() AS TotalCount FROM dapper_items ORDER BY id LIMIT @__Pagination_Limit__ OFFSET @__Pagination_Skip__",
            new PaginationParameters { Page = 99, PageSize = 5 },
            r => new DiffItem { Id = r.Id, Code = r.Code },
            r => r.TotalCount);
        winRows.Should().BeEmpty();
        winRows.TotalCount.Should().BeNull();
    }

    private sealed class WindowDiffRow
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public long TotalCount { get; set; }
    }

    [Fact]
    public async Task SqlServerContainer_MixedKeyset_GuidComposite_ApproximateCountSafety_And_Dapper()
    {
        await using var container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await container.StartAsync();

        var connStr = container.GetConnectionString();
        var efOpts = new DbContextOptionsBuilder<DiffDbContext>().UseSqlServer(connStr).Options;

        var baseDt = new DateTime(2026, 6, 1, 8, 30, 0, DateTimeKind.Utc);
        var items = Enumerable.Range(1, 18).Select(i => new DiffItem
        {
            Id = i,
            Bucket = i % 3,
            Priority = 50 - i,
            Code = $"MS_{i:D2}",
            CreatedAt = baseDt.AddSeconds(i),
            ExternalId = Guid.Parse($"20000000-0000-0000-0000-{i:D12}"),
            TenantId = i <= 10 ? "tenant-a" : "tenant-b"
        }).ToList();

        await using (var ctx = new DiffDbContext(efOpts))
        {
            await ctx.Database.EnsureCreatedAsync();
            ctx.DiffItems.AddRange(items);
            await ctx.SaveChangesAsync();

            // Filtered approximate count MUST fall back to exact filtered count (10), never leaking 18
            var filteredApproxPage = await ctx.DiffItems
                .Where(x => x.TenantId == "tenant-a")
                .ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 5 }, countTotal: true, useApproximateCount: true);
            filteredApproxPage.TotalCount.Should().Be(10);

            // Composite Guid + mixed-direction keyset on SQL Server (tests BuildComparisonOrEqual CompareTo + SQL Server translation)
            var page1 = await EntityFrameworkCore.QueryableExtensions.Keyset(
                    ctx.DiffItems,
                    new CursorPaginationParameters { First = 4 })
                .Ascending(x => x.ExternalId)
                .Descending(x => x.Priority)
                .ToCursorPagedListAsync();

            var page2 = await EntityFrameworkCore.QueryableExtensions.Keyset(
                    ctx.DiffItems,
                    new CursorPaginationParameters { First = 4, After = page1.EndCursor })
                .Ascending(x => x.ExternalId)
                .Descending(x => x.Priority)
                .ToCursorPagedListAsync();

            page1.Select(x => x.Id).Should().Equal(1, 2, 3, 4);
            page2.Select(x => x.Id).Should().Equal(5, 6, 7, 8);

            var back = await EntityFrameworkCore.QueryableExtensions.Keyset(
                    ctx.DiffItems,
                    new CursorPaginationParameters { Last = 4, Before = page2.StartCursor })
                .Ascending(x => x.ExternalId)
                .Descending(x => x.Priority)
                .ToCursorPagedListAsync();
            back.Select(x => x.Id).Should().Equal(1, 2, 3, 4);

            // Deferred join on SQL Server
            var deferred = await ctx.DiffItems
                .OrderBy(x => x.Priority)
                .ThenBy(x => x.Id)
                .ToPagedListDeferredAsync(new PaginationParameters { Page = 1, PageSize = 4 }, countTotal: true);
            deferred.TotalCount.Should().Be(18);
            deferred.Select(x => x.Id).Should().Equal(18, 17, 16, 15);
        }

        // Dapper SqlServer dialect execution against real SQL Server container
        await using var sqlConn = new SqlConnection(connStr);
        await sqlConn.OpenAsync();
        var dapperPage1 = await new DapperKeysetBuilder<DiffItem>(sqlConn, new CursorPaginationParameters { First = 4 })
            .UseDialect(DatabaseDialect.SqlServer)
            .Select("Id, Bucket, Priority, Code, TenantId")
            .From("DiffItems")
            .OrderBy("Bucket", SortDirection.Ascending)
            .ThenBy("Id", SortDirection.Descending)
            .WithCursorColumns(x => x.Bucket.ToString(), x => x.Id.ToString())
            .WithCursorDecoder(p => int.Parse(p[0]), p => int.Parse(p[1]))
            .ExecuteAsync();
        dapperPage1.Should().HaveCount(4);

        var dapperPage2 = await new DapperKeysetBuilder<DiffItem>(sqlConn, new CursorPaginationParameters { First = 4, After = dapperPage1.EndCursor })
            .UseDialect(DatabaseDialect.SqlServer)
            .Select("Id, Bucket, Priority, Code, TenantId")
            .From("DiffItems")
            .OrderBy("Bucket", SortDirection.Ascending)
            .ThenBy("Id", SortDirection.Descending)
            .WithCursorColumns(x => x.Bucket.ToString(), x => x.Id.ToString())
            .WithCursorDecoder(p => int.Parse(p[0]), p => int.Parse(p[1]))
            .ExecuteAsync();
        dapperPage2.Should().HaveCount(4);
        dapperPage2.Select(x => x.Id).Should().NotIntersectWith(dapperPage1.Select(x => x.Id));
    }
}
