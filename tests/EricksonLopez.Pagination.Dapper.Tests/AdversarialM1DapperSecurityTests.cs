// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

namespace EricksonLopez.Pagination.Dapper.Tests;

public class AdversarialM1DapperSecurityTests
{
    #region SQL Injection Challenge on CursorSqlBuilder.From()

    [Theory]
    // Semicolons & stacked queries
    [InlineData("Entities; DROP TABLE Users;")]
    [InlineData("Entities; TRUNCATE TABLE Users;")]
    [InlineData("Entities; EXEC sp_msforeachtable 'DROP TABLE ?';")]
    [InlineData("Entities; SHUTDOWN;")]
    [InlineData("Entities; SELECT * FROM pg_user;")]
    // Quotes & string literals
    [InlineData("Entities'--")]
    [InlineData("Entities\" OR \"1\"=\"1\"")]
    [InlineData("Entities' OR '1'='1")]
    [InlineData("Entities`")]
    [InlineData("Entities'")]
    [InlineData("Entities\"")]
    [InlineData("Entities' UNION SELECT 1--")]
    // Comments
    [InlineData("Entities--comment")]
    [InlineData("Entities/*comment*/")]
    [InlineData("Entities/*")]
    [InlineData("Entities#comment")]
    // UNIONs & compounds
    [InlineData("Entities UNION SELECT * FROM Passwords")]
    [InlineData("Entities UNION ALL SELECT username, password FROM auth_users")]
    [InlineData("Entities INTERSECT SELECT * FROM Secrets")]
    [InlineData("Entities EXCEPT SELECT * FROM Admin")]
    // Nested clauses & subqueries
    [InlineData("(SELECT * FROM Users)")]
    [InlineData("(SELECT * FROM Users) AS u")]
    [InlineData("Entities WHERE 1=1")]
    [InlineData("Entities JOIN Accounts ON 1=1")]
    [InlineData("Entities LEFT JOIN Roles ON 1=1")]
    [InlineData("Entities CROSS APPLY (SELECT * FROM Logs)")]
    [InlineData("Entities WITH (NOLOCK)")]
    [InlineData("Entities (NOLOCK)")]
    [InlineData("Entities FOR UPDATE")]
    [InlineData("Entities GROUP BY Id")]
    [InlineData("Entities HAVING COUNT(*) > 0")]
    [InlineData("Entities ORDER BY Id")]
    [InlineData("Entities LIMIT 10")]
    [InlineData("Entities OFFSET 5")]
    // Script tags & special characters
    [InlineData("Entities<script>alert(1)</script>")]
    [InlineData("Entities$")]
    [InlineData("Entities@")]
    [InlineData("Entities!")]
    [InlineData("Entities?")]
    [InlineData("Entities%")]
    [InlineData("Entities&")]
    [InlineData("Entities*")]
    [InlineData("Entities+")]
    [InlineData("Entities-")]
    [InlineData("Entities/")]
    [InlineData("Entities\\")]
    [InlineData("Entities=")]
    [InlineData("Entities|")]
    [InlineData("Entities~")]
    [InlineData("Entities^")]
    [InlineData("Entities[0]")]
    [InlineData("[Entities]")]
    // Whitespace anomalies & non-printable characters
    [InlineData(" Entities")]
    [InlineData("Entities ")]
    [InlineData("Entities\0Admin")]
    [InlineData("Entities\r\nDROP TABLE Passwords")]
    // Malformed dot qualification
    [InlineData(".Entities")]
    [InlineData("Entities.")]
    [InlineData("Entities..Sub")]
    [InlineData("Entities...Sub")]
    [InlineData(".")]
    [InlineData("..")]
    // Malformed alias syntax, tabs, and non-identifier structures
    [InlineData("Entities AS")]
    [InlineData("Entities AS ")]
    [InlineData("Entities AS e AS f")]
    [InlineData("Entities AS 123")]
    [InlineData("Entities AS e; DROP TABLE x--")]
    [InlineData("Entities e f")]
    [InlineData("Entities e")]
    [InlineData("Entities AS e")]
    [InlineData("Entities as e")]
    [InlineData("dbo.Entities AS e")]
    [InlineData("_schema._table AS _alias")]
    [InlineData("Entities\tTable")]
    public void From_MaliciousSqlInjectionPayloads_ThrowsArgumentException(string maliciousTable)
    {
        var builder = new CursorSqlBuilder();
        Action act = () => builder.From(maliciousTable);
        act.Should().Throw<ArgumentException>()
            .WithMessage("*Invalid characters in table name*");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    [InlineData("\t")]
    [InlineData("\r\n")]
    public void From_EmptyOrWhitespace_ThrowsArgumentException(string whitespaceTable)
    {
        var builder = new CursorSqlBuilder();
        Action act = () => builder.From(whitespaceTable);
        act.Should().Throw<ArgumentException>()
            .WithMessage("*Table name cannot be null or whitespace*");
    }

    [Fact]
    public void From_Null_ThrowsArgumentNullException()
    {
        var builder = new CursorSqlBuilder();
        Action act = () => builder.From(null!);
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void From_TableLengthExceeding200Chars_ThrowsArgumentException()
    {
        var long201 = new string('A', 201);
        var long500 = new string('A', 500);
        var long2000 = new string('A', 2000);

        foreach (var longTable in new[] { long201, long500, long2000 })
        {
            var builder = new CursorSqlBuilder();
            Action act = () => builder.From(longTable);
            act.Should().Throw<ArgumentException>()
                .WithMessage("*Table name too long*");
        }
    }

    [Theory]
    [InlineData("Entities")]
    [InlineData("_Entities")]
    [InlineData("Entities_2026")]
    [InlineData("dbo.Entities")]
    [InlineData("schema.sub_schema.Entities")]
    [InlineData("database.schema.table")]
    [InlineData("_table_123")]
    public void From_ValidTableIdentifiers_DoesNotThrow(string validTable)
    {
        var builder = new CursorSqlBuilder();
        Action act = () => builder.From(validTable);
        act.Should().NotThrow();
    }

    [Fact]
    public void From_Exact200CharsValidIdentifier_DoesNotThrow()
    {
        var exact200 = "dbo." + new string('A', 196);
        exact200.Length.Should().Be(200);

        var builder = new CursorSqlBuilder();
        Action act = () => builder.From(exact200);
        act.Should().NotThrow();
    }

    #endregion

    #region Keyset Pipe Delimiter & Percent Round-Trip Challenge

    private class TrickyEntity
    {
        public string Code { get; set; } = string.Empty;
    }

    private class MultiTrickyEntity
    {
        public int SortOrder { get; set; }
        public string PrimaryCode { get; set; } = string.Empty;
        public string SecondaryCode { get; set; } = string.Empty;
    }

    [Fact]
    public async Task Keyset_SingleColumn_TrickyDelimiters_FullRoundTripTraversalSucceeds()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        await connection.ExecuteAsync(@"
            CREATE TABLE TrickyEntities (
                Code TEXT PRIMARY KEY
            )");

        // Adversarial values covering pipe, percent, and encoded tokens
        string[] testValues = [
            "|",
            "%",
            "%7C",
            "%25",
            "|%|%7C|%25|",
            "foo|bar",
            "foo%bar",
            "foo%7Cbar",
            "foo%25bar",
            "||",
            "%%",
            "%7C%7C",
            "%25%25",
            "100%|Pass|Special",
            "prefix|middle%end",
            "StandardValue"
        ];

        foreach (var val in testValues)
        {
            await connection.ExecuteAsync(
                "INSERT INTO TrickyEntities (Code) VALUES (@Code)",
                new { Code = val });
        }

        // Get expected ordering from database under ORDER BY Code ASC
        var expectedOrderedCodes = (await connection.QueryAsync<string>(
            "SELECT Code FROM TrickyEntities ORDER BY Code ASC")).ToList();

        expectedOrderedCodes.Count.Should().Be(testValues.Length);

        // Test Forward Traversal with first=1&after=cursor across all elements
        string? cursor = null;
        for (int i = 0; i < expectedOrderedCodes.Count; i++)
        {
            var queryString = cursor is null ? "first=1" : $"first=1&after={cursor}";
            var page = await new DapperKeysetBuilder<TrickyEntity>(connection, CursorPaginationParameters.Parse(queryString, null))
                .Select("Code")
                .From("TrickyEntities")
                .OrderBy("Code")
                .WithCursorColumns(e => e.Code)
                .WithCursorDecoder(parts => parts[0])
                .ExecuteAsync();

            page.Count.Should().Be(1, $"step {i} forward query should return 1 item");
            page[0].Code.Should().Be(expectedOrderedCodes[i], $"step {i} retrieved Code must match expected ordered item");

            cursor = page.EndCursor;
            cursor.Should().NotBeNullOrEmpty();
        }

        // Verify next page after last item is empty
        var endPage = await new DapperKeysetBuilder<TrickyEntity>(connection, CursorPaginationParameters.Parse($"first=1&after={cursor}", null))
            .Select("Code")
            .From("TrickyEntities")
            .OrderBy("Code")
            .WithCursorColumns(e => e.Code)
            .WithCursorDecoder(parts => parts[0])
            .ExecuteAsync();
        endPage.Count.Should().Be(0);

        // Test Backward Traversal with last=1&before=cursor
        string? backCursor = null;
        for (int i = expectedOrderedCodes.Count - 1; i >= 0; i--)
        {
            var queryString = backCursor is null ? "last=1" : $"last=1&before={backCursor}";
            var page = await new DapperKeysetBuilder<TrickyEntity>(connection, CursorPaginationParameters.Parse(queryString, null))
                .Select("Code")
                .From("TrickyEntities")
                .OrderBy("Code")
                .WithCursorColumns(e => e.Code)
                .WithCursorDecoder(parts => parts[0])
                .ExecuteAsync();

            page.Count.Should().Be(1, $"step {i} backward query should return 1 item");
            page[0].Code.Should().Be(expectedOrderedCodes[i], $"step {i} retrieved Code must match expected in backward query");

            backCursor = page.StartCursor;
            backCursor.Should().NotBeNullOrEmpty();
        }
    }

    [Fact]
    public async Task Keyset_MultiColumn_TrickyDelimiters_FullRoundTripTraversalSucceeds()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        await connection.ExecuteAsync(@"
            CREATE TABLE MultiTrickyEntities (
                SortOrder INTEGER PRIMARY KEY,
                PrimaryCode TEXT NOT NULL,
                SecondaryCode TEXT NOT NULL
            )");

        (string Primary, string Secondary)[] testPairs = [
            ("A|1", "B%1"),
            ("A%25", "B%7C"),
            ("||", "%%"),
            ("%7C%7C", "%25%25"),
            ("Combo|%", "%|Combo"),
            ("Clean", "Clean2")
        ];

        for (int i = 0; i < testPairs.Length; i++)
        {
            await connection.ExecuteAsync(
                "INSERT INTO MultiTrickyEntities (SortOrder, PrimaryCode, SecondaryCode) VALUES (@SortOrder, @Primary, @Secondary)",
                new { SortOrder = i + 1, Primary = testPairs[i].Primary, Secondary = testPairs[i].Secondary });
        }

        string? cursor = null;
        for (int i = 0; i < testPairs.Length; i++)
        {
            var queryString = cursor is null ? "first=1" : $"first=1&after={cursor}";
            var page = await new DapperKeysetBuilder<MultiTrickyEntity>(connection, CursorPaginationParameters.Parse(queryString, null))
                .Select("SortOrder, PrimaryCode, SecondaryCode")
                .From("MultiTrickyEntities")
                .OrderBy("SortOrder")
                .ThenBy("PrimaryCode")
                .WithCursorColumns(e => e.SortOrder.ToString(), e => e.PrimaryCode)
                .WithCursorDecoder(parts => int.Parse(parts[0]), parts => parts[1])
                .ExecuteAsync();

            page.Count.Should().Be(1);
            page[0].PrimaryCode.Should().Be(testPairs[i].Primary);
            page[0].SecondaryCode.Should().Be(testPairs[i].Secondary);
            page[0].SortOrder.Should().Be(i + 1);

            cursor = page.EndCursor;
        }
    }

    [Fact]
    public async Task Keyset_MismatchedOrderByAndCursorColumnArity_ThrowsInvalidOperationException()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await connection.ExecuteAsync("CREATE TABLE MismatchT (A INT, B INT)");

        // 1 OrderBy column vs 2 CursorColumns
        var builder1 = new DapperKeysetBuilder<TrickyEntity>(connection, CursorPaginationParameters.Parse("first=10", null))
            .Select("*")
            .From("MismatchT")
            .OrderBy("A")
            .WithCursorColumns(e => "1", e => "2");

        Func<Task> act1 = async () => await builder1.ExecuteAsync();
        await act1.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*The number of cursor column selectors (2) must match the number of ORDER BY columns in the query (1)*");

        // 2 OrderBy columns vs 1 CursorColumn
        var builder2 = new DapperKeysetBuilder<TrickyEntity>(connection, CursorPaginationParameters.Parse("first=10", null))
            .Select("*")
            .From("MismatchT")
            .OrderBy("A")
            .ThenBy("B")
            .WithCursorColumns(e => "1");

        Func<Task> act2 = async () => await builder2.ExecuteAsync();
        await act2.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*The number of cursor column selectors (1) must match the number of ORDER BY columns in the query (2)*");
    }

    [Fact]
    public async Task Keyset_MismatchedDecodedCursorTokenCount_ThrowsInvalidPaginationCursorException()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        await connection.ExecuteAsync("CREATE TABLE MismatchT (A INT)");

        var encoder = HmacCursorEncoder.DevelopmentDefault;
        var twoPartCursor = encoder.Encode("part1|part2");

        var builder = new DapperKeysetBuilder<TrickyEntity>(connection, CursorPaginationParameters.Parse($"first=10&after={twoPartCursor}", null))
            .Select("*")
            .From("MismatchT")
            .OrderBy("A")
            .WithCursorColumns(e => "1");

        Func<Task> act = async () => await builder.ExecuteAsync();
        await act.Should().ThrowAsync<InvalidPaginationCursorException>()
            .WithMessage("*Cursor contains 2 column values, but keyset builder expects 1*");
    }

    #endregion
}
