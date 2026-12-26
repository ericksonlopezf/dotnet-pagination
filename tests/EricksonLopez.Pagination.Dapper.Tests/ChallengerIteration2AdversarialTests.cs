// Copyright © Erickson Lopez. MIT License.
using System;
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

/// <summary>
/// Empirical Adversarial Challenge Test Suite for Milestone 1 Iteration 2 Gate Verification.
/// Authored by Challenger 1 (critic/specialist).
/// </summary>
public class ChallengerIteration2AdversarialTests
{
    private class DummyEntity
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public int Priority { get; set; }
    }

    #region 1. Adversarial SQL Identifier Fuzzing on CursorSqlBuilder.From(table)

    [Theory]
    // Trailing AS and whitespace variations (The Iteration 1 Vulnerability!)
    [InlineData("Entities AS")]
    [InlineData("Entities AS ")]
    [InlineData("Entities as")]
    [InlineData("Entities  AS")]
    [InlineData("dbo.Entities AS")]
    [InlineData("table AS")]
    [InlineData("schema.table as")]
    [InlineData("table AS\t")]
    [InlineData("table AS\n")]
    // Explicit Aliasing (Forbidden by Contract 1)
    [InlineData("Entities e")]
    [InlineData("Entities AS e")]
    [InlineData("Entities as e")]
    [InlineData("Entities As e")]
    [InlineData("dbo.Entities e")]
    [InlineData("dbo.Entities AS e")]
    [InlineData("_schema._table AS _alias")]
    [InlineData("table AS 123")]
    [InlineData("table 123")]
    [InlineData("table AS alias1 AS alias2")]
    [InlineData("table alias1 alias2")]
    // Whitespace injection (leading, trailing, interior, tabs, newlines)
    [InlineData(" Entities")]
    [InlineData("   Entities")]
    [InlineData("Entities ")]
    [InlineData("Entities   ")]
    [InlineData("Ent ities")]
    [InlineData("Schema . Table")]
    [InlineData("Schema. Table")]
    [InlineData("Schema .Table")]
    [InlineData("\tEntities")]
    [InlineData("Entities\t")]
    [InlineData("Entities\tTable")]
    [InlineData("Entities\r\nTable")]
    [InlineData("Entities\nTable")]
    [InlineData("Entities\fTable")]
    [InlineData("Entities\vTable")]
    [InlineData("\t")]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("   ")]
    // Comments and stacked queries / semicolons
    [InlineData("Entities; DROP TABLE Users;")]
    [InlineData("Entities; SELECT * FROM pg_user;")]
    [InlineData("Entities; SHUTDOWN;")]
    [InlineData("Entities;--")]
    [InlineData("Entities--comment")]
    [InlineData("Entities/*comment*/")]
    [InlineData("Entities/*")]
    [InlineData("Entities*/")]
    [InlineData("Entities#comment")]
    [InlineData("--")]
    [InlineData("/*")]
    [InlineData("*/")]
    [InlineData("#")]
    // Quotes, backticks, brackets
    [InlineData("Entities'")]
    [InlineData("'Entities'")]
    [InlineData("' OR 1=1 --")]
    [InlineData("Entities\"")]
    [InlineData("\"Entities\"")]
    [InlineData("\" OR \"1\"=\"1\"")]
    [InlineData("Entities`")]
    [InlineData("`Entities`")]
    [InlineData("[Entities]")]
    [InlineData("[dbo].[Entities]")]
    [InlineData("Entities[0]")]
    // SQL Clauses & Keywords
    [InlineData("Entities WHERE 1=1")]
    [InlineData("Entities JOIN Orders ON 1=1")]
    [InlineData("Entities UNION SELECT * FROM Passwords")]
    [InlineData("Entities WITH (NOLOCK)")]
    [InlineData("Entities (NOLOCK)")]
    [InlineData("Entities GROUP BY Id")]
    [InlineData("Entities ORDER BY Id")]
    [InlineData("Entities LIMIT 10")]
    [InlineData("Entities OFFSET 0")]
    [InlineData("Entities FOR UPDATE")]
    // Dot qualification anomalies
    [InlineData(".Entities")]
    [InlineData(".dbo.Entities")]
    [InlineData("Entities.")]
    [InlineData("dbo.Entities.")]
    [InlineData("Entities..Table")]
    [InlineData("Entities...Table")]
    [InlineData("dbo..Entities")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("...")]
    [InlineData("._.")]
    [InlineData("_._.")]
    // Special symbols & control characters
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
    [InlineData("Entities<script>")]
    [InlineData("Entities(1)")]
    [InlineData("Entities{1}")]
    [InlineData("Entities\0")]
    [InlineData("Entities\0Table")]
    [InlineData("\0Entities")]
    // Unicode Lookalikes & Non-ASCII characters
    [InlineData("Еntities")] // Cyrillic capital 'Е' U+0415
    [InlineData("Entities_таблица")] // Cyrillic letters
    [InlineData("Εntities")] // Greek capital Epsilon U+0395
    [InlineData("Ｅｎｔｉｔｉｅｓ")] // Fullwidth Latin
    [InlineData("Entities\u200B")] // Zero-width space
    [InlineData("Entities\u200C")] // Zero-width non-joiner
    [InlineData("Entities\u200D")] // Zero-width joiner
    [InlineData("Entities\u00A0Table")] // Non-breaking space
    [InlineData("\u00A0Entities")]
    [InlineData("Entities🚀")] // Emoji
    [InlineData("Table🔥")]
    [InlineData("Entities\u200F")] // Right-to-left mark
    public void From_MalformedAndAdversarialIdentifiers_ThrowsArgumentException(string malformedTable)
    {
        var builder = new CursorSqlBuilder();
        Action act = () => builder.From(malformedTable);
        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(201)]
    [InlineData(202)]
    [InlineData(500)]
    [InlineData(2000)]
    [InlineData(10000)]
    public void From_ExcessiveLength_ThrowsArgumentException(int length)
    {
        var excessiveTable = new string('A', length);
        var builder = new CursorSqlBuilder();
        Action act = () => builder.From(excessiveTable);
        act.Should().Throw<ArgumentException>()
            .WithMessage("*Table name too long*");
    }

    [Theory]
    // Single word identifiers
    [InlineData("Entities")]
    [InlineData("_Entities")]
    [InlineData("Entities123")]
    [InlineData("t")]
    [InlineData("_")]
    [InlineData("_123")]
    [InlineData("A_B_C_1_2_3")]
    // Two-part schema.table
    [InlineData("dbo.Entities")]
    [InlineData("my_schema.my_table")]
    [InlineData("_s._t")]
    [InlineData("Schema1.Table1")]
    // Three-part catalog.schema.table
    [InlineData("catalog.dbo.Entities")]
    [InlineData("db.schema.table")]
    [InlineData("_db._schema._table")]
    // Four-part server.catalog.schema.table
    [InlineData("server.catalog.dbo.Entities")]
    [InlineData("a.b.c.d")]
    // Mixed uppercase, lowercase, numbers, underscores
    [InlineData("_Audit_Log_2026.Partition_01")]
    public void From_ValidIdentifiers_DoesNotThrow(string validTable)
    {
        var builder = new CursorSqlBuilder();
        Action act = () => builder.From(validTable);
        act.Should().NotThrow();
    }

    [Fact]
    public void From_Exact200CharsValidIdentifier_DoesNotThrow()
    {
        // "dbo." (4 chars) + 196 chars = 200 chars
        var exact200 = "dbo." + new string('A', 196);
        exact200.Length.Should().Be(200);

        var builder = new CursorSqlBuilder();
        Action act = () => builder.From(exact200);
        act.Should().NotThrow();
    }

    [Fact]
    public void From_SingleWordExact200Chars_DoesNotThrow()
    {
        var exact200 = new string('A', 200);
        exact200.Length.Should().Be(200);

        var builder = new CursorSqlBuilder();
        Action act = () => builder.From(exact200);
        act.Should().NotThrow();
    }

    #endregion

    #region 2. Arity Desynchronization Attacks on KeysetBuilder (OrderBy vs CursorColumns)

    [Fact]
    public async Task Keyset_OrderBy1_CursorColumns2_ThrowsInvalidOperationException()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE T (Id INT, Name TEXT)");

        var builder = new DapperKeysetBuilder<DummyEntity>(conn, CursorPaginationParameters.Parse("first=10", null))
            .Select("Id, Name")
            .From("T")
            .OrderBy("Id")
            .WithCursorColumns(e => e.Id.ToString(), e => e.Name);

        Func<Task> act = async () => await builder.ExecuteAsync();
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*The number of cursor column selectors (2) must match the number of ORDER BY columns in the query (1)*");
    }

    [Fact]
    public async Task Keyset_OrderBy2_CursorColumns1_ThrowsInvalidOperationException()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE T (Id INT, Name TEXT)");

        var builder = new DapperKeysetBuilder<DummyEntity>(conn, CursorPaginationParameters.Parse("first=10", null))
            .Select("Id, Name")
            .From("T")
            .OrderBy("Id")
            .ThenBy("Name")
            .WithCursorColumns(e => e.Id.ToString());

        Func<Task> act = async () => await builder.ExecuteAsync();
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*The number of cursor column selectors (1) must match the number of ORDER BY columns in the query (2)*");
    }

    [Fact]
    public async Task Keyset_OrderBy3_CursorColumns2_ThrowsInvalidOperationException()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE T (Id INT, Name TEXT, Priority INT)");

        var builder = new DapperKeysetBuilder<DummyEntity>(conn, CursorPaginationParameters.Parse("first=10", null))
            .Select("Id, Name, Priority")
            .From("T")
            .OrderBy("Id")
            .ThenBy("Name")
            .ThenBy("Priority")
            .WithCursorColumns(e => e.Id.ToString(), e => e.Name);

        Func<Task> act = async () => await builder.ExecuteAsync();
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*The number of cursor column selectors (2) must match the number of ORDER BY columns in the query (3)*");
    }

    [Fact]
    public async Task Keyset_OrderBy2_CursorColumns3_ThrowsInvalidOperationException()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE T (Id INT, Name TEXT, Priority INT)");

        var builder = new DapperKeysetBuilder<DummyEntity>(conn, CursorPaginationParameters.Parse("first=10", null))
            .Select("Id, Name, Priority")
            .From("T")
            .OrderBy("Id")
            .ThenBy("Name")
            .WithCursorColumns(e => e.Id.ToString(), e => e.Name, e => e.Priority.ToString());

        Func<Task> act = async () => await builder.ExecuteAsync();
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*The number of cursor column selectors (3) must match the number of ORDER BY columns in the query (2)*");
    }

    [Fact]
    public async Task Keyset_NoCursorColumns_ThrowsInvalidOperationException()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE T (Id INT)");

        var builder = new DapperKeysetBuilder<DummyEntity>(conn, CursorPaginationParameters.Parse("first=10", null))
            .Select("Id")
            .From("T")
            .OrderBy("Id");

        Func<Task> act = async () => await builder.ExecuteAsync();
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*No cursor column selectors configured*");
    }

    #endregion

    #region 3. Token Arity Mismatch in InjectCursorParams (Forged/Tampered Cursors)

    [Theory]
    // Expected 2 columns, but incoming cursor has 1, 3, 4, or 5 parts
    [InlineData("part1", 1, 2)]
    [InlineData("part1|part2|part3", 3, 2)]
    [InlineData("part1|part2|part3|part4", 4, 2)]
    [InlineData("p1|p2|p3|p4|p5", 5, 2)]
    [InlineData("part1|part2|", 3, 2)] // Trailing empty part still counts as part
    [InlineData("|part2|part3", 3, 2)] // Leading empty part still counts as part
    public async Task Keyset_ForwardPagination_ArityMismatch_ThrowsInvalidPaginationCursorException(
        string rawPayload, int actualParts, int expectedParts)
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE T (Id INT, Name TEXT)");

        var encoder = HmacCursorEncoder.DevelopmentDefault;
        var forgedCursor = encoder.Encode(rawPayload);

        var builder = new DapperKeysetBuilder<DummyEntity>(conn, CursorPaginationParameters.Parse($"first=10&after={forgedCursor}", null))
            .Select("Id, Name")
            .From("T")
            .OrderBy("Id")
            .ThenBy("Name")
            .WithCursorColumns(e => e.Id.ToString(), e => e.Name);

        Func<Task> act = async () => await builder.ExecuteAsync();
        var ex = (await act.Should().ThrowAsync<InvalidPaginationCursorException>()).Which;
        ex.Message.Should().Contain($"Cursor contains {actualParts} column values, but keyset builder expects {expectedParts}.");
        ex.OpaqueCursor.Should().Be(forgedCursor);
    }

    [Theory]
    // Backward pagination: Expected 2 columns, incoming before cursor has mismatched parts
    [InlineData("part1", 1, 2)]
    [InlineData("part1|part2|part3", 3, 2)]
    public async Task Keyset_BackwardPagination_ArityMismatch_ThrowsInvalidPaginationCursorException(
        string rawPayload, int actualParts, int expectedParts)
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE T (Id INT, Name TEXT)");

        var encoder = HmacCursorEncoder.DevelopmentDefault;
        var forgedCursor = encoder.Encode(rawPayload);

        var builder = new DapperKeysetBuilder<DummyEntity>(conn, CursorPaginationParameters.Parse($"last=10&before={forgedCursor}", null))
            .Select("Id, Name")
            .From("T")
            .OrderBy("Id")
            .ThenBy("Name")
            .WithCursorColumns(e => e.Id.ToString(), e => e.Name);

        Func<Task> act = async () => await builder.ExecuteAsync();
        var ex = (await act.Should().ThrowAsync<InvalidPaginationCursorException>()).Which;
        ex.Message.Should().Contain($"Cursor contains {actualParts} column values, but keyset builder expects {expectedParts}.");
        ex.OpaqueCursor.Should().Be(forgedCursor);
    }

    [Theory]
    // Expected 1 column, but incoming cursor has 2 or 3 parts
    [InlineData("part1|part2", 2, 1)]
    [InlineData("part1|part2|part3", 3, 1)]
    [InlineData("part1|", 2, 1)]
    [InlineData("|", 2, 1)]
    public async Task Keyset_SingleColumn_MultiplePartsInCursor_ThrowsInvalidPaginationCursorException(
        string rawPayload, int actualParts, int expectedParts)
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE T (Id INT)");

        var encoder = HmacCursorEncoder.DevelopmentDefault;
        var forgedCursor = encoder.Encode(rawPayload);

        var builder = new DapperKeysetBuilder<DummyEntity>(conn, CursorPaginationParameters.Parse($"first=10&after={forgedCursor}", null))
            .Select("Id")
            .From("T")
            .OrderBy("Id")
            .WithCursorColumns(e => e.Id.ToString());

        Func<Task> act = async () => await builder.ExecuteAsync();
        var ex = (await act.Should().ThrowAsync<InvalidPaginationCursorException>()).Which;
        ex.Message.Should().Contain($"Cursor contains {actualParts} column values, but keyset builder expects {expectedParts}.");
        ex.OpaqueCursor.Should().Be(forgedCursor);
    }

    [Fact]
    public async Task Keyset_TamperedCursorHmacSignature_ThrowsInvalidPaginationCursorException()
    {
        using var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE T (Id INT)");

        // Craft a corrupted cursor payload that fails HMAC verification
        var invalidCursor = "NotAValidBase64OrHmacSignature!!!";

        var builder = new DapperKeysetBuilder<DummyEntity>(conn, CursorPaginationParameters.Parse($"first=10&after={invalidCursor}", null))
            .Select("Id")
            .From("T")
            .OrderBy("Id")
            .WithCursorColumns(e => e.Id.ToString());

        Func<Task> act = async () => await builder.ExecuteAsync();
        var ex = (await act.Should().ThrowAsync<InvalidPaginationCursorException>()).Which;
        ex.Message.Should().Contain("tampered with");
        ex.OpaqueCursor.Should().Be(invalidCursor);
    }

    #endregion
}
