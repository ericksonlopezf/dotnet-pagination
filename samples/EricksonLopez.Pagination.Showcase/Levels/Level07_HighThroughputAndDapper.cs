// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Globalization;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Dapper;
using EricksonLopez.Pagination.Showcase.Support;
using Microsoft.Data.Sqlite;

namespace EricksonLopez.Pagination.Showcase.Levels;

public sealed class Level07_HighThroughputAndDapper : ILevel
{
    public int LevelNumber => 7;
    public string Title => "High-Throughput Dapper, Multi-Dialect SQL & SqlStatementAnalyzer";

    public async Task RunAsync()
    {
        using var encoder = new HmacCursorEncoder(ShowcaseCryptoHelper.CreateEphemeralKeyBytes());
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();

        await conn.ExecuteAsync(
            "CREATE TABLE ShowcaseOrders (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, Price REAL NOT NULL, CreatedAt TEXT NOT NULL);");

        for (int i = 1; i <= 30; i++)
        {
            await conn.ExecuteAsync(
                "INSERT INTO ShowcaseOrders (Id, Name, Price, CreatedAt) VALUES (@Id, @Name, @Price, @CreatedAt);",
                new
                {
                    Id = i,
                    Name = $"Order {i:D2}",
                    Price = 10.0m + i,
                    CreatedAt = new DateTimeOffset(2026, 1, 1, 0, i, 0, TimeSpan.Zero).ToString("O")
                });
        }

        // 1. Offset pagination (counted + count-less) & ToPagedListWithWindowCountAsync
        var offsetCounted = await conn.ToPagedListAsync<ShowcaseDapperProductRow>(
            "SELECT COUNT(*) FROM ShowcaseOrders; SELECT Id, Name, Price, CreatedAt FROM ShowcaseOrders ORDER BY Id LIMIT @__Pagination_PageSize__ OFFSET @__Pagination_Skip__;",
            new PaginationParameters(1, 5),
            countTotal: true);

        var windowCounted = await conn.ToPagedListWithWindowCountAsync<ShowcaseDapperProductRow, ShowcaseDapperProductRow>(
            "SELECT Id, Name, Price, CreatedAt, COUNT(*) OVER() AS TotalRows FROM ShowcaseOrders ORDER BY Id LIMIT @__Pagination_Limit__ OFFSET @__Pagination_Skip__",
            new PaginationParameters(2, 5),
            itemSelector: static r => r,
            windowCountSelector: static r => r.TotalRows,
            fallbackCountSql: "SELECT COUNT(*) FROM ShowcaseOrders");

        // 2. GridReader multi-result set
        using (var multi = await conn.QueryMultipleAsync("SELECT COUNT(*) FROM ShowcaseOrders; SELECT Id, Name, Price, CreatedAt FROM ShowcaseOrders ORDER BY Id LIMIT 5;"))
        {
            var gridPage = await multi.ReadPagedListAsync<ShowcaseDapperProductRow>(new PaginationParameters(1, 5), countTotal: true);
            if (gridPage.TotalCount != 30)
            {
                throw new InvalidOperationException("ReadPagedListAsync total count mismatch.");
            }
        }

        // 3. Dapper offset streaming
        int dapperStreamed = 0;
        await foreach (var _ in conn.ToPagedAsyncEnumerable<ShowcaseDapperProductRow>(
            "SELECT Id, Name, Price, CreatedAt FROM ShowcaseOrders ORDER BY Id LIMIT @__Pagination_Limit__ OFFSET @__Pagination_Skip__",
            new PaginationParameters(1, 6)))
        {
            dapperStreamed++;
        }

        // 4. Dapper cursor extensions (1-key, 2-key, async enumerable, streaming)
        var c1 = await conn.ToCursorPagedListAsync<ShowcaseDapperProductRow, int>(
            "SELECT Id, Name, Price, CreatedAt FROM ShowcaseOrders WHERE (@Cursor IS NULL OR Id > @Cursor) ORDER BY Id LIMIT @__Pagination_Limit__",
            new CursorPaginationParameters { First = 5 },
            static r => r.Id,
            cursorEncoder: encoder);

        var c2 = await conn.ToCursorPagedListAsync<ShowcaseDapperProductRow, decimal, int>(
            "SELECT Id, Name, Price, CreatedAt FROM ShowcaseOrders ORDER BY Price ASC, Id ASC LIMIT @__Pagination_Limit__",
            new CursorPaginationParameters { First = 5 },
            static r => (r.Price, r.Id),
            cursorEncoder: encoder);

        int cursorStream1 = 0;
        await foreach (var _ in conn.ToCursorPagedAsyncEnumerable<ShowcaseDapperProductRow, int>(
            "SELECT Id, Name, Price, CreatedAt FROM ShowcaseOrders WHERE (@Cursor IS NULL OR Id > @Cursor) ORDER BY Id LIMIT @__Pagination_Limit__",
            new CursorPaginationParameters { First = 4 },
            static r => r.Id,
            cursorEncoder: encoder))
        {
            cursorStream1++;
        }

        int fullStream1 = 0;
        await foreach (var _ in conn.ToStreamingAsyncEnumerable<ShowcaseDapperProductRow, int>(
            "SELECT Id, Name, Price, CreatedAt FROM ShowcaseOrders WHERE (@Cursor IS NULL OR Id > @Cursor) ORDER BY Id LIMIT @__Pagination_Limit__",
            new CursorPaginationParameters { First = 10 },
            static r => r.Id,
            chunkSize: 10,
            cursorEncoder: encoder))
        {
            fullStream1++;
            if (fullStream1 >= 12) break;
        }

        int fullStream2 = 0;
        await foreach (var _ in conn.ToStreamingAsyncEnumerable<ShowcaseDapperProductRow, decimal, int>(
            "SELECT Id, Name, Price, CreatedAt FROM ShowcaseOrders ORDER BY Price ASC, Id ASC LIMIT @__Pagination_Limit__",
            new CursorPaginationParameters { First = 10 },
            static r => r.Price,
            static r => r.Id,
            chunkSize: 10,
            cursorEncoder: encoder))
        {
            fullStream2++;
            if (fullStream2 >= 10) break;
        }

        // 5. DapperKeysetBuilder<T> full execution on SQLite
        var builderPage = await new DapperKeysetBuilder<ShowcaseDapperProductRow>(conn, new CursorPaginationParameters { First = 4 })
            .Select("Id, Name, Price, CreatedAt")
            .From("ShowcaseOrders")
            .Where("Price >= @MinPrice")
            .OrderBy("Price", SortDirection.Ascending)
            .ThenBy("Id", SortDirection.Ascending)
            .UseDialect(DatabaseDialect.Sqlite)
            .WithCursorColumns(
                static r => r.Price.ToString(CultureInfo.InvariantCulture),
                static r => r.Id.ToString(CultureInfo.InvariantCulture))
            .WithCursorDecoder(
                static parts => decimal.Parse(parts[0], CultureInfo.InvariantCulture),
                static parts => int.Parse(parts[1], CultureInfo.InvariantCulture))
            .WithParam(new { MinPrice = 15m })
            .WithTransaction(null)
            .WithCommandTimeout(15)
            .WithCommandType(CommandType.Text)
            .WithDefaultPageSize(4)
            .WithMaxPageSize(50)
            .WithTenant("tenant-alpha")
            .WithEncoder(encoder)
            .WithAutoReverse(true)
            .WithFactory(DefaultPagedListFactory.Instance)
            .ExecuteAsync();

        // 6. CursorSqlBuilder + SqlStatementAnalyzer
        string pgSql = new CursorSqlBuilder()
            .Select("Id, Name, Price")
            .From("ShowcaseOrders")
            .Where("Price > 0")
            .OrderBy("Price", SortDirection.Descending)
            .ThenBy("Id", SortDirection.Ascending)
            .UseDialect(DatabaseDialect.PostgreSql)
            .WithParameters("@c", "@limit")
            .Build(new CursorPaginationParameters { First = 5, After = "token" });

        _ = new CursorSqlBuilder().Select("Id").From("ShowcaseOrders").OrderBy("Id").UseDialect(DatabaseDialect.MySql).Build(CursorPaginationParameters.Default);
        _ = new CursorSqlBuilder().Select("Id").From("ShowcaseOrders").OrderBy("Id").UseDialect(DatabaseDialect.SqlServer).Build(CursorPaginationParameters.Default);
        _ = new CursorSqlBuilder().Select("Id").From("ShowcaseOrders").OrderBy("Id").UseDialect(DatabaseDialect.Oracle).Build(CursorPaginationParameters.Default);

        const string sampleQuery = "SELECT Id, COUNT(*) AS Cnt FROM ShowcaseOrders GROUP BY Id HAVING COUNT(*) > 0";
        bool hasWhere = SqlStatementAnalyzer.HasTopLevelWhereClause(sampleQuery);
        SqlStatementAnalyzer.AnalyzeTopLevelQuery(sampleQuery, out bool analyzedWhere, out int tailIdx);
        string rewrittenSql = SqlStatementAnalyzer.AppendCursorFilter(sampleQuery, "Id > @Cursor");

        if (offsetCounted.TotalCount != 30 || windowCounted.TotalCount != 30 || dapperStreamed != 6 ||
            c1.Count != 5 || c2.Count != 5 || cursorStream1 != 4 || builderPage.Count != 4 ||
            hasWhere || analyzedWhere || tailIdx <= 0 || !rewrittenSql.Contains("WHERE Id > @Cursor GROUP BY", StringComparison.Ordinal) ||
            string.IsNullOrEmpty(pgSql))
        {
            throw new InvalidOperationException("Dapper or SqlStatementAnalyzer validation failed.");
        }

        Console.WriteLine($"  Dapper Pages  : offset={offsetCounted.TotalCount}, window={windowCounted.TotalCount}, keysetBuilder={builderPage.Count}");
        Console.WriteLine($"  SqlAnalyzer   : hasWhere={hasWhere}, tailIdx={tailIdx}, rewrittenOk=True");
    }
}
