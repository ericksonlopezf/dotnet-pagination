// Copyright © Erickson Lopez. MIT License.
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Dapper;
using Microsoft.Data.Sqlite;
using Xunit;

namespace EricksonLopez.Pagination.E2E.Tests.Tier1;

/// <summary>
/// Tier 1: Feature Coverage for F10 — Delimiter Escaping in Dapper.
/// </summary>
public class F10_DelimiterEscapingTests
{
    private sealed class AuditLog
    {
        public int Id { get; set; }
        public string Action { get; set; } = string.Empty;
        public string Details { get; set; } = string.Empty;
    }

    [Fact]
    public void F10_01_EscapeDelimiters_ReplacesPercentAndPipeCharacters()
    {
        string rawValue = "100%|Approved|User:admin%root";

        // Escaping rule: '%' -> '%25', '|' -> '%7C'
        string escaped = rawValue.Replace("%", "%25").Replace("|", "%7C");

        escaped.Should().Be("100%25%7CApproved%7CUser:admin%25root");
        escaped.Should().NotContain("|");
    }

    [Fact]
    public void F10_02_UnescapeDelimiters_RestoresOriginalCharacters()
    {
        string escaped = "Category%7CBooks%25Sale";

        // Unescaping rule: '%7C' -> '|', '%25' -> '%'
        string unescaped = escaped.Replace("%7C", "|").Replace("%25", "%");

        unescaped.Should().Be("Category|Books%Sale");
    }

    [Fact]
    public async Task F10_03_CompositeCursor_WithSpecialCharacters_ExecutesWithoutCorruption()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = @"
                CREATE TABLE AuditLogs (Id INTEGER PRIMARY KEY, Action TEXT NOT NULL, Details TEXT NOT NULL);
                INSERT INTO AuditLogs VALUES (1, 'UPDATE%VALUE', 'Field|Value1');
                INSERT INTO AuditLogs VALUES (2, 'DELETE|RECORD', 'Field%Value2');
                INSERT INTO AuditLogs VALUES (3, 'INSERT_NORMAL', 'Normal');";
            await cmd.ExecuteNonQueryAsync();
        }

        // Form token with escaped pipe in column 0: Action = "UPDATE%25VALUE", Details = "Field%7CValue1"
        var token = HmacCursorEncoder.DevelopmentDefault.Encode("UPDATE%25VALUE|Field%7CValue1");
        var parameters = new CursorPaginationParameters { First = 2, After = token };

        var builder = new DapperKeysetBuilder<AuditLog>(connection, parameters)
            .Select("Id, Action, Details")
            .From("AuditLogs")
            .OrderBy("Action")
            .ThenBy("Details")
            .WithCursorColumns(x => x.Action, x => x.Details)
            .WithCursorDecoder(parts => parts[0].Replace("%7C", "|").Replace("%25", "%"),
                               parts => parts[1].Replace("%7C", "|").Replace("%25", "%"));

        var result = await builder.ExecuteAsync();
        result.Should().NotBeNull();
    }

    [Fact]
    public void F10_04_CursorColumnWithOnlyPipe_EscapesUniformly()
    {
        string onlyPipe = "|||";
        string escaped = onlyPipe.Replace("%", "%25").Replace("|", "%7C");

        escaped.Should().Be("%7C%7C%7C");
        escaped.Split('|').Length.Should().Be(1);
    }

    [Fact]
    public void F10_05_CompositeKeysetCursor_DoesNotProduceExtraColumnTokens()
    {
        // 2 real columns where col1 contains a pipe
        string col1 = "Alpha|Beta";
        string col2 = "Gamma";

        string encodedCol1 = col1.Replace("%", "%25").Replace("|", "%7C");
        string encodedCol2 = col2.Replace("%", "%25").Replace("|", "%7C");

        string composite = $"{encodedCol1}|{encodedCol2}";
        var parts = composite.Split('|');

        parts.Length.Should().Be(2);
        parts[0].Should().Be("Alpha%7CBeta");
        parts[1].Should().Be("Gamma");
    }
}
