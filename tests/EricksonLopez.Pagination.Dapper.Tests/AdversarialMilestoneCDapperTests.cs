// Copyright © Erickson Lopez. MIT License.
#nullable enable
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.Data.Sqlite;
using Xunit;

namespace EricksonLopez.Pagination.Dapper.Tests;

public sealed class AdversarialMilestoneCDapperTests
{
    private sealed class OrderRow
    {
        public int Id { get; set; }
        public string TenantId { get; set; } = string.Empty;
        public string Code { get; set; } = string.Empty;
        public int Amount { get; set; }
    }

    private sealed class WindowOrderRow
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public long TotalCount { get; set; }
    }

    private sealed class AsyncOnlyEncoder : ICursorEncoder
    {
        private readonly ICursorEncoder _inner = HmacCursorEncoder.DevelopmentDefault;
        public int DecodeAsyncCalls { get; private set; }

        public string? Encode(string? rawCursor) => _inner.Encode(rawCursor);

        public string? Decode(string? opaqueCursor)
            => throw new NotSupportedException("Synchronous Decode must not be called on async Dapper paths.");

        public ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)
        {
            DecodeAsyncCalls++;
            return ValueTask.FromResult(_inner.Decode(opaqueCursor));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Id; DROP TABLE Users;--")]
    [InlineData("Id FROM Users")]
    [InlineData("1 UNION SELECT password FROM Secrets")]
    [InlineData("Id--comment")]
    [InlineData("Id/*comment*/")]
    [InlineData("Id\0Name")]
    [InlineData("Id, ")]
    public void CursorSqlBuilder_Select_SqlInjectionAndMalformedPayloads_ThrowsArgumentException(string badColumns)
    {
        var builder = new CursorSqlBuilder();
        Action act = () => builder.Select(badColumns);
        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("*")]
    [InlineData("u.*")]
    [InlineData("Id, Code")]
    [InlineData("u.Id, u.Code AS OrderCode, o.Amount")]
    public void CursorSqlBuilder_Select_ValidProjections_Succeeds(string validColumns)
    {
        var builder = new CursorSqlBuilder()
            .Select(validColumns)
            .From("Orders")
            .OrderBy("u.Id");
        var sql = builder.Build(new CursorPaginationParameters { First = 5 });
        sql.Should().StartWith($"SELECT {validColumns} FROM ");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1=1; DROP TABLE Orders")]
    [InlineData("1=1 UNION SELECT * FROM Secrets")]
    [InlineData("1=1 INTERSECT SELECT Id FROM Users")]
    [InlineData("1=1 -- comment")]
    [InlineData("1=1 /* block */")]
    [InlineData("1=1 # mysql comment")]
    [InlineData("Status = 'Active' EXEC xp_cmdshell 'dir'")]
    [InlineData("A = 1) OR (1=1")]
    [InlineData("((A = 1)")]
    [InlineData("Status = 'unterminated")]
    [InlineData("1=1\0")]
    [InlineData("\"1\"=\"1\"")]
    [InlineData("`Id` = 1")]
    public void CursorSqlBuilder_Where_SqlInjectionAndMalformedPayloads_ThrowsArgumentException(string badCondition)
    {
        var builder = new CursorSqlBuilder();
        Action act = () => builder.Where(badCondition);
        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("TenantId = @TenantId AND IsActive = 1")]
    [InlineData("Status = 'Active' AND (Amount >= 10 OR Code LIKE @Search)")]
    [InlineData("Notes = 'O''Reilly; ok' AND Id > 0")]
    public void CursorSqlBuilder_Where_ValidPredicates_Succeeds(string validCondition)
    {
        var builder = new CursorSqlBuilder()
            .From("Orders")
            .Where(validCondition)
            .OrderBy("Id");
        var sql = builder.Build(new CursorPaginationParameters { First = 5 });
        sql.Should().Contain($"WHERE ({validCondition})");
    }

    [Fact]
    public void CursorSqlBuilder_AllFiveDialects_GenerateValidDialectSql_IncludingOracleColonPrefix()
    {
        var after = new CursorPaginationParameters { First = 10, After = "c" };

        var pg = new CursorSqlBuilder().UseDialect(DatabaseDialect.PostgreSql).From("Orders").OrderBy("Amount").ThenBy("Id").Build(after);
        pg.Should().Contain("(Amount, Id) > (@Cursor0, @Cursor1)");
        pg.Should().EndWith("LIMIT @__Pagination_Limit__");

        var mysql = new CursorSqlBuilder().UseDialect(DatabaseDialect.MySql).From("Orders").OrderBy("Amount").ThenBy("Id").Build(after);
        mysql.Should().Contain("(Amount, Id) > (@Cursor0, @Cursor1)");
        mysql.Should().EndWith("LIMIT @__Pagination_Limit__");

        var sqlite = new CursorSqlBuilder().UseDialect(DatabaseDialect.Sqlite).From("Orders").OrderBy("Amount").ThenBy("Id").Build(after);
        sqlite.Should().Contain("((Amount > @Cursor0) OR (Amount = @Cursor0 AND Id > @Cursor1))");
        sqlite.Should().EndWith("LIMIT @__Pagination_Limit__");

        var mssql = new CursorSqlBuilder().UseDialect(DatabaseDialect.SqlServer).From("Orders").OrderBy("Amount").ThenBy("Id").Build(after);
        mssql.Should().Contain("((Amount > @Cursor0) OR (Amount = @Cursor0 AND Id > @Cursor1))");
        mssql.Should().EndWith("OFFSET 0 ROWS FETCH NEXT @__Pagination_Limit__ ROWS ONLY");

        var oracle = new CursorSqlBuilder().UseDialect(DatabaseDialect.Oracle).From("Orders").OrderBy("Amount").ThenBy("Id").Build(after);
        oracle.Should().Contain("((Amount > :Cursor0) OR (Amount = :Cursor0 AND Id > :Cursor1))");
        oracle.Should().NotContain("@Cursor");
        oracle.Should().EndWith("OFFSET 0 ROWS FETCH NEXT :__Pagination_Limit__ ROWS ONLY");
    }

    [Fact]
    public async Task DapperKeysetBuilder_WithTenant_RejectsCrossTenantAndLegacyCursors_AndUsesDecodeAsync()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE Orders (Id INTEGER PRIMARY KEY, TenantId TEXT NOT NULL, Code TEXT NOT NULL, Amount INTEGER NOT NULL);");
        await conn.ExecuteAsync("INSERT INTO Orders (Id, TenantId, Code, Amount) VALUES (1, 't1', 'A', 10), (2, 't1', 'B', 20), (3, 't1', 'C', 30);");

        var asyncEncoder = new AsyncOnlyEncoder();

        var page1 = await new DapperKeysetBuilder<OrderRow>(conn, new CursorPaginationParameters { First = 1 })
            .UseDialect(DatabaseDialect.Sqlite)
            .From("Orders")
            .Where("TenantId = @TenantId")
            .WithParam(new { TenantId = "t1" })
            .OrderBy("Id")
            .WithCursorColumns(x => x.Id.ToString())
            .WithCursorDecoder(parts => int.Parse(parts[0]))
            .WithEncoder(asyncEncoder)
            .WithTenant("t1")
            .ExecuteAsync();

        page1.Should().ContainSingle(x => x.Id == 1);

        var page2 = await new DapperKeysetBuilder<OrderRow>(conn, new CursorPaginationParameters { First = 1, After = page1.EndCursor })
            .UseDialect(DatabaseDialect.Sqlite)
            .From("Orders")
            .Where("TenantId = @TenantId")
            .WithParam(new { TenantId = "t1" })
            .OrderBy("Id")
            .WithCursorColumns(x => x.Id.ToString())
            .WithCursorDecoder(parts => int.Parse(parts[0]))
            .WithEncoder(asyncEncoder)
            .WithTenant("t1")
            .ExecuteAsync();

        page2.Should().ContainSingle(x => x.Id == 2);
        asyncEncoder.DecodeAsyncCalls.Should().Be(1);

        // Cross-tenant cursor must be rejected
        Func<Task> crossTenant = () => new DapperKeysetBuilder<OrderRow>(conn, new CursorPaginationParameters { First = 1, After = page1.EndCursor })
            .From("Orders").OrderBy("Id").WithCursorColumns(x => x.Id.ToString()).WithEncoder(asyncEncoder).WithTenant("t2").ExecuteAsync();
        await crossTenant.Should().ThrowAsync<InvalidPaginationCursorException>();

        // Unprefixed legacy cursor must be rejected when WithTenant is active
        var legacyRaw = asyncEncoder.Encode("1");
        Func<Task> legacyAct = () => new DapperKeysetBuilder<OrderRow>(conn, new CursorPaginationParameters { First = 1, After = legacyRaw })
            .From("Orders").OrderBy("Id").WithCursorColumns(x => x.Id.ToString()).WithEncoder(asyncEncoder).WithTenant("t1").ExecuteAsync();
        await legacyAct.Should().ThrowAsync<InvalidPaginationCursorException>();
    }

    [Fact]
    public async Task DbConnectionCursorExtensions_AsyncDecode_BeforeOnly_And_StreamingDuplicateGuard()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE Orders (Id INTEGER PRIMARY KEY, TenantId TEXT NOT NULL, Code TEXT NOT NULL, Amount INTEGER NOT NULL);");
        await conn.ExecuteAsync("INSERT INTO Orders (Id, TenantId, Code, Amount) VALUES (1, 't1', 'A', 10), (2, 't1', 'B', 20), (3, 't1', 'C', 30);");

        var asyncEncoder = new AsyncOnlyEncoder();
        var cursorFor3 = asyncEncoder.Encode("3");

        // Before without Last must execute backward pagination via DecodeAsync
        var backwardSql = "SELECT * FROM Orders WHERE (@Cursor IS NULL OR Id < @Cursor) ORDER BY Id DESC LIMIT @__Pagination_Limit__";
        var backPage = await conn.ToCursorPagedListAsync<OrderRow, int>(
            backwardSql,
            new CursorPaginationParameters { Before = cursorFor3 },
            keySelector: x => x.Id,
            defaultPageSize: 2,
            cursorEncoder: asyncEncoder);

        backPage.Select(x => x.Id).Should().Equal(1, 2);
        backPage.HasPreviousPage.Should().BeFalse();
        backPage.HasNextPage.Should().BeTrue();
        asyncEncoder.DecodeAsyncCalls.Should().Be(1);

        // chunkSize <= 0 throws ArgumentOutOfRangeException
        Func<Task> zeroChunk = async () =>
        {
            await foreach (var _ in conn.ToStreamingAsyncEnumerable<OrderRow, int>(
                "SELECT * FROM Orders ORDER BY Id LIMIT @__Pagination_Limit__",
                new CursorPaginationParameters(),
                x => x.Id,
                chunkSize: 0))
            {
            }
        };
        await zeroChunk.Should().ThrowAsync<ArgumentOutOfRangeException>();

        // Streaming duplicate boundary key loop guard (e.g. caller SQL mistakenly used >= instead of >)
        Func<Task> stalledStream = async () =>
        {
            await foreach (var _ in conn.ToStreamingAsyncEnumerable<OrderRow, int>(
                "SELECT * FROM Orders WHERE (@Cursor IS NULL OR Id >= @Cursor) ORDER BY Id LIMIT @__Pagination_Limit__",
                new CursorPaginationParameters(),
                x => x.Id,
                chunkSize: 1))
            {
            }
        };
        await stalledStream.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*did not advance*");
    }

    [Fact]
    public async Task ToPagedListWithWindowCountAsync_HandlesEmptyOutOfRangePageWithoutFalseZero()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE Orders (Id INTEGER PRIMARY KEY, TenantId TEXT NOT NULL, Code TEXT NOT NULL, Amount INTEGER NOT NULL);");
        await conn.ExecuteAsync("INSERT INTO Orders (Id, TenantId, Code, Amount) VALUES (1, 't1', 'A', 10), (2, 't1', 'B', 20), (3, 't1', 'C', 30);");

        var windowSql = "SELECT Id, Code, COUNT(*) OVER() AS TotalCount FROM Orders ORDER BY Id LIMIT @__Pagination_Limit__ OFFSET @__Pagination_Skip__";

        // Populated page 1 gets exact window TotalCount = 3
        var page1 = await conn.ToPagedListWithWindowCountAsync<OrderRow, WindowOrderRow>(
            windowSql,
            new PaginationParameters { Page = 1, PageSize = 2 },
            r => new OrderRow { Id = r.Id, Code = r.Code },
            r => r.TotalCount);
        page1.Select(x => x.Id).Should().Equal(1, 2);
        page1.TotalCount.Should().Be(3);

        // Empty out-of-range page WITHOUT fallbackCountSql -> TotalCount MUST be null (not misleading 0)
        var outOfRangeNoFallback = await conn.ToPagedListWithWindowCountAsync<OrderRow, WindowOrderRow>(
            windowSql,
            new PaginationParameters { Page = 5, PageSize = 2 },
            r => new OrderRow { Id = r.Id, Code = r.Code },
            r => r.TotalCount);
        outOfRangeNoFallback.Should().BeEmpty();
        outOfRangeNoFallback.TotalCount.Should().BeNull();

        // Empty out-of-range page WITH fallbackCountSql -> TotalCount == 3
        var outOfRangeWithFallback = await conn.ToPagedListWithWindowCountAsync<OrderRow, WindowOrderRow>(
            windowSql,
            new PaginationParameters { Page = 5, PageSize = 2 },
            r => new OrderRow { Id = r.Id, Code = r.Code },
            r => r.TotalCount,
            fallbackCountSql: "SELECT COUNT(*) FROM Orders");
        outOfRangeWithFallback.Should().BeEmpty();
        outOfRangeWithFallback.TotalCount.Should().Be(3);

        // Empty table on Page == 1 -> TotalCount == 0 without running fallback
        await conn.ExecuteAsync("DELETE FROM Orders;");
        var emptyPage1 = await conn.ToPagedListWithWindowCountAsync<OrderRow, WindowOrderRow>(
            windowSql,
            new PaginationParameters { Page = 1, PageSize = 2 },
            r => new OrderRow { Id = r.Id, Code = r.Code },
            r => r.TotalCount);
        emptyPage1.Should().BeEmpty();
        emptyPage1.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task PageSizeMaxBounds_RespectsMaxPageSizeAndGuardsExcessiveAllocation()
    {
        await using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE Orders (Id INTEGER PRIMARY KEY, TenantId TEXT NOT NULL, Code TEXT NOT NULL, Amount INTEGER NOT NULL);");
        await conn.ExecuteAsync("INSERT INTO Orders (Id, TenantId, Code, Amount) VALUES (1, 't1', 'A', 10);");

        var offsetPage = await conn.ToPagedListAsync<OrderRow>(
            "SELECT * FROM Orders ORDER BY Id LIMIT @__Pagination_Limit__ OFFSET @__Pagination_Skip__",
            new PaginationParameters { Page = 1, PageSize = 100_000 },
            countTotal: false,
            maxPageSize: 100_000);

        offsetPage.Should().ContainSingle();
        offsetPage.HasNextPage.Should().BeFalse();

        Action overflowPage = () => _ = new PaginationParameters { Page = 1, PageSize = int.MaxValue };
        overflowPage.Should().Throw<ArgumentOutOfRangeException>();
    }
}
