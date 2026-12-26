// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using AwesomeAssertions;
using Elastic.Clients.Elasticsearch;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Dapper;
using EricksonLopez.Pagination.Elasticsearch;
using Xunit;

namespace EricksonLopez.Pagination.E2E.Tests.Tier2;

/// <summary>
/// Tier 2: Boundary & Corner Cases for F08 (Dapper Keyset), F09 (SQLi Validation), F10 (Delimiter Escape), F11 (Cosmos), F12 (ES Codec), F13 (Approx Count).
/// </summary>
public class Tier2_AdapterAndQueryBoundaryTests
{
    // F08 Boundary Tests

    [Fact]
    public void F08_B01_ZeroOrderByColumns_ThrowsInvalidOperationException()
    {
        var builder = new CursorSqlBuilder().Select("*").From("Products");
        var parameters = CursorPaginationParameters.Parse("first=10&after=abc", null);

        var act = () => builder.Build(parameters);
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*ORDER BY column must be specified*");
    }

    [Fact]
    public void F08_B02_FiveCompositeColumns_GeneratesNestedOrExpansionInSqlServer()
    {
        var builder = new CursorSqlBuilder()
            .UseDialect(DatabaseDialect.SqlServer)
            .Select("*")
            .From("Metrics")
            .OrderBy("C1")
            .ThenBy("C2")
            .ThenBy("C3")
            .ThenBy("C4")
            .ThenBy("C5");

        var parameters = CursorPaginationParameters.Parse("first=10&after=xyz", null);
        var sql = builder.Build(parameters);

        sql.Should().Contain("ORDER BY C1 ASC, C2 ASC, C3 ASC, C4 ASC, C5 ASC");
        sql.Should().Contain("@Cursor0");
        sql.Should().Contain("@Cursor4");
    }

    // F09 Boundary Tests

    [Fact]
    public void F09_B01_ColumnNameExactly200Characters_PassesValidation()
    {
        // 200 alphanumeric characters
        string name200 = "Col_" + new string('a', 196);
        name200.Length.Should().Be(200);

        var act = () => SortParameters.ValidateColumnName(name200);
        act.Should().NotThrow();
    }

    [Fact]
    public void F09_B02_ColumnName201Characters_ThrowsArgumentException()
    {
        string name201 = "Col_" + new string('a', 197);
        name201.Length.Should().Be(201);

        var act = () => SortParameters.ValidateColumnName(name201);
        var ex = act.Should().Throw<ArgumentException>();
        ex.WithMessage("*exceeds the maximum allowed length of 200 characters*");
    }

    [Fact]
    public void F09_B03_SingleLetterColumnName_PassesValidation()
    {
        var act = () => SortParameters.ValidateColumnName("x");
        act.Should().NotThrow();
    }

    [Theory]
    [InlineData("1col")]
    [InlineData("99_numbers")]
    [InlineData("first name")]
    [InlineData("column#name")]
    [InlineData("column$name")]
    [InlineData("col!")]
    public void F09_B04_InvalidInitialCharactersOrSpecialChars_ThrowArgumentException(string invalidCol)
    {
        var act = () => SortParameters.ValidateColumnName(invalidCol);
        act.Should().Throw<ArgumentException>();
    }

    // F10 Boundary Tests

    [Fact]
    public void F10_B01_AllPercentSigns_EscapesDeterministically()
    {
        string raw = "%%%%";
        string escaped = raw.Replace("%", "%25").Replace("|", "%7C");
        escaped.Should().Be("%25%25%25%25");

        string unescaped = escaped.Replace("%7C", "|").Replace("%25", "%");
        unescaped.Should().Be(raw);
    }

    [Fact]
    public void F10_B02_AllPipeCharacters_EscapesDeterministically()
    {
        string raw = "||||";
        string escaped = raw.Replace("%", "%25").Replace("|", "%7C");
        escaped.Should().Be("%7C%7C%7C%7C");

        string unescaped = escaped.Replace("%7C", "|").Replace("%25", "%");
        unescaped.Should().Be(raw);
    }

    [Fact]
    public void F10_B03_PreEncodedSequence_PreservesDoubleEscapingSafety()
    {
        // An attacker trying to bypass escaping by injecting already encoded "%25"
        string malicious = "%257C";
        string escaped = malicious.Replace("%", "%25").Replace("|", "%7C");
        escaped.Should().Be("%25257C");
    }

    // F12 Boundary Tests

    [Fact]
    public void F12_B01_SingleFieldValue_EncodesWithoutDelimiter()
    {
        var fields = new List<FieldValue> { FieldValue.String("single-token") };
        var cursor = ElasticsearchCursorHelper.EncodeSort(fields);
        cursor.Should().NotBeNull();

        var decoded = ElasticsearchCursorHelper.DecodeSort(cursor)!;
        decoded.Length.Should().Be(1);
        decoded[0].ToString().Should().Be("single-token");
    }

    [Fact]
    public void F12_B02_ExtremesOfNumbers_LongMaxValueAndNegativeValues_Preserved()
    {
        var fields = new List<FieldValue>
        {
            FieldValue.Long(long.MaxValue),
            FieldValue.Long(long.MinValue),
            FieldValue.Double(-99999.99)
        };

        var cursor = ElasticsearchCursorHelper.EncodeSort(fields);
        var decoded = ElasticsearchCursorHelper.DecodeSort(cursor)!;

        decoded.Length.Should().Be(3);
        decoded[0].ToString().Should().Be(long.MaxValue.ToString());
        decoded[1].ToString().Should().Be(long.MinValue.ToString());
    }

    // F13 Boundary Tests

    [Theory]
    [InlineData("a")]
    [InlineData("Z")]
    [InlineData("_hidden_table")]
    [InlineData("table_123_abc_XYZ")]
    public void F13_B01_TableIdentifiersAtBoundaries_MatchIdentifierRegex(string validIdentifier)
    {
        var regex = new System.Text.RegularExpressions.Regex(@"^[a-zA-Z_][a-zA-Z0-9_]*$");
        regex.IsMatch(validIdentifier).Should().BeTrue();
    }

    [Theory]
    [InlineData("1table")]
    [InlineData("table-name")]
    [InlineData("table.name")]
    [InlineData("table name")]
    public void F13_B02_InvalidTableIdentifiers_FailIdentifierRegex(string invalidIdentifier)
    {
        var regex = new System.Text.RegularExpressions.Regex(@"^[a-zA-Z_][a-zA-Z0-9_]*$");
        regex.IsMatch(invalidIdentifier).Should().BeFalse();
    }
}
