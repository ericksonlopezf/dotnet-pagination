// Copyright © Erickson Lopez. MIT License.
using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.Data.Sqlite;
using Xunit;

namespace EricksonLopez.Pagination.Dapper.Tests;

public sealed class Gate2Challenger2DapperRegressionTests
{
    private sealed class SimpleDateItem
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
    }

    [Fact]
    public void CursorSqlBuilder_Where_DollarQuotedPayloadOnNonPostgresDialect_ShouldBeRejected()
    {
        Action actMySql = () => new CursorSqlBuilder()
            .UseDialect(DatabaseDialect.MySql)
            .From("items")
            .Where("id = $a$ OR 1=1 UNION SELECT secret FROM users $a$")
            .OrderBy("id")
            .Build(CursorPaginationParameters.Default);

        actMySql.Should().Throw<ArgumentException>();

        Action actSqlServer = () => new CursorSqlBuilder()
            .From("items")
            .Where("id = $$'; DROP TABLE items; --$$")
            .UseDialect(DatabaseDialect.SqlServer)
            .OrderBy("id")
            .Build(CursorPaginationParameters.Default);

        actSqlServer.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void SqlStatementAnalyzer_AppendCursorFilter_StandardSqlStringEndingInBackslash_PreservesClauseBoundaries()
    {
        var withGroupBy = SqlStatementAnalyzer.AppendCursorFilter(
            "SELECT * FROM t WHERE path = 'C:\\' GROUP BY id",
            "id > @Cursor");

        withGroupBy.Should().Be("SELECT * FROM t WHERE path = 'C:\\' AND id > @Cursor GROUP BY id");

        var withUnion = SqlStatementAnalyzer.AppendCursorFilter(
            "SELECT * FROM t WHERE path = 'C:\\' UNION SELECT * FROM t2",
            "id > @Cursor");

        withUnion.Should().Be("SELECT * FROM t WHERE path = 'C:\\' UNION SELECT * FROM t2 WHERE id > @Cursor");
    }

    [Fact]
    public async Task ToCursorPagedListAsync_DateTimeCursorUnderNonUsCulture_PreservesInvariantRoundTrip()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE Items (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, CreatedAt TEXT NOT NULL);");
        for (int i = 1; i <= 6; i++)
        {
            await conn.ExecuteAsync(
                "INSERT INTO Items (Id, Name, CreatedAt) VALUES (@Id, @Name, @CreatedAt);",
                new
                {
                    Id = i,
                    Name = $"Item {i}",
                    CreatedAt = new DateTime(2026, 12, 8, 10, i, 0, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture)
                });
        }

        var prevCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("es-ES");
            var encoder = new HmacCursorEncoder("0123456789abcdef0123456789abcdef");

            var page1 = await conn.ToCursorPagedListAsync<SimpleDateItem, DateTime>(
                "SELECT Id, Name, CreatedAt FROM Items WHERE (@Cursor IS NULL OR CreatedAt > @Cursor) ORDER BY CreatedAt ASC LIMIT @__Pagination_Limit__",
                new CursorPaginationParameters { First = 3 },
                x => x.CreatedAt,
                cursorEncoder: encoder);

            var page2 = await conn.ToCursorPagedListAsync<SimpleDateItem, DateTime>(
                "SELECT Id, Name, CreatedAt FROM Items WHERE (@Cursor IS NULL OR CreatedAt > @Cursor) ORDER BY CreatedAt ASC LIMIT @__Pagination_Limit__",
                new CursorPaginationParameters { First = 3, After = page1.EndCursor },
                x => x.CreatedAt,
                cursorEncoder: encoder);

            page2.Select(x => x.Id).Should().Equal(4, 5, 6);
        }
        finally
        {
            CultureInfo.CurrentCulture = prevCulture;
        }
    }
}
