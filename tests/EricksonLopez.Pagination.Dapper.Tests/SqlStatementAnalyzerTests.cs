// Copyright © Erickson Lopez. MIT License.
#nullable enable
using System;
using AwesomeAssertions;
using Xunit;

namespace EricksonLopez.Pagination.Dapper.Tests;

public sealed class SqlStatementAnalyzerTests
{
    [Fact]
    public void HasTopLevelWhereClause_IgnoresQuotedStringsDollarQuotesCommentsAndSubqueries()
    {
        SqlStatementAnalyzer.HasTopLevelWhereClause(
            "SELECT * FROM Orders WHERE TenantId = @TenantId").Should().BeTrue();

        SqlStatementAnalyzer.HasTopLevelWhereClause(
            "SELECT * FROM Orders WHERE Active = 1 -- trailing comment").Should().BeTrue();

        SqlStatementAnalyzer.HasTopLevelWhereClause(
            "SELECT 'WHERE 1=1', \"where\", `WHERE`, [WHERE], $$WHERE x = 1$$, $tag$UNION SELECT WHERE$tag$ FROM Orders").Should().BeFalse();

        SqlStatementAnalyzer.HasTopLevelWhereClause(
            "SELECT * FROM Orders /* WHERE 1=1 */ -- WHERE 2=2").Should().BeFalse();

        SqlStatementAnalyzer.HasTopLevelWhereClause(
            "SELECT * FROM (SELECT * FROM Orders WHERE Id > 0) sub").Should().BeFalse();

        SqlStatementAnalyzer.HasTopLevelWhereClause(
            "SELECT t.where, @where, :where FROM Orders t").Should().BeFalse();
    }

    [Theory]
    [InlineData("SELECT Id FROM Orders WHERE A = 1 UNION SELECT Id FROM Archive", false)]
    [InlineData("SELECT Id FROM Orders WHERE A = 1 UNION ALL SELECT Id FROM Archive WHERE B = 2", true)]
    [InlineData("SELECT Id FROM Orders WHERE A = 1 INTERSECT SELECT Id FROM Archive", false)]
    [InlineData("SELECT Id FROM Orders WHERE A = 1 EXCEPT SELECT Id FROM Archive", false)]
    public void HasTopLevelWhereClause_ResetsStateAcrossSetOperations(string sql, bool expectedHasWhere)
    {
        SqlStatementAnalyzer.HasTopLevelWhereClause(sql).Should().Be(expectedHasWhere);
    }

    [Fact]
    public void AppendCursorFilter_InsertsBeforeTopLevelGroupByOrHaving_AndAfterSetOperations()
    {
        var withGroupBy = SqlStatementAnalyzer.AppendCursorFilter(
            "SELECT Category, COUNT(*) FROM Orders GROUP BY Category",
            "Id > @Cursor");
        withGroupBy.Should().Be("SELECT Category, COUNT(*) FROM Orders WHERE Id > @Cursor GROUP BY Category");

        var withWhereAndMultilineGroupBy = SqlStatementAnalyzer.AppendCursorFilter(
            "SELECT Category, COUNT(*) FROM Orders WHERE Active = 1 GROUP\r\nBY Category HAVING COUNT(*) > 1",
            "Id > @Cursor");
        withWhereAndMultilineGroupBy.Should().Be(
            "SELECT Category, COUNT(*) FROM Orders WHERE Active = 1 AND Id > @Cursor GROUP\r\nBY Category HAVING COUNT(*) > 1");

        var withHavingOnly = SqlStatementAnalyzer.AppendCursorFilter(
            "SELECT COUNT(*) FROM Orders HAVING COUNT(*) > 0",
            "Id > @Cursor");
        withHavingOnly.Should().Be("SELECT COUNT(*) FROM Orders WHERE Id > @Cursor HAVING COUNT(*) > 0");

        var withUnion = SqlStatementAnalyzer.AppendCursorFilter(
            "SELECT Id FROM A WHERE X = 1 UNION ALL SELECT Id FROM B GROUP BY Id",
            "Id > @Cursor");
        withUnion.Should().Be("SELECT Id FROM A WHERE X = 1 UNION ALL SELECT Id FROM B WHERE Id > @Cursor GROUP BY Id");

        var withSubqueryGroupBy = SqlStatementAnalyzer.AppendCursorFilter(
            "SELECT * FROM (SELECT Category FROM Orders GROUP BY Category) c",
            "Category > @Cursor");
        withSubqueryGroupBy.Should().Be(
            "SELECT * FROM (SELECT Category FROM Orders GROUP BY Category) c WHERE Category > @Cursor");
    }

    [Fact]
    public void CursorSqlBuilder_Where_HandlesClosedDollarQuotes_AndRejectsUnterminatedDollarQuotes()
    {
        // Properly closed PostgreSQL dollar-quoted literals are permitted
        var safeSql = new CursorSqlBuilder()
            .UseDialect(DatabaseDialect.PostgreSql)
            .From("Orders")
            .Where("Body = $pg$hello; -- UNION SELECT 1$pg$ AND TenantId = @TenantId")
            .OrderBy("Id")
            .Build(new Abstractions.CursorPaginationParameters { First = 5 });
        safeSql.Should().Contain("$pg$hello; -- UNION SELECT 1$pg$");

        // Unterminated dollar-quoted literal (breakout attempt into trailing keyset predicate) MUST throw
        Action unterminatedAnon = () => new CursorSqlBuilder().Where("Body = $$unclosed");
        unterminatedAnon.Should().Throw<ArgumentException>();

        Action unterminatedTagged = () => new CursorSqlBuilder().Where("Body = $tag$unclosed");
        unterminatedTagged.Should().Throw<ArgumentException>();

        // Injection AFTER a valid closed dollar-quoted string MUST still throw
        Action postDollarQuoteSqli = () => new CursorSqlBuilder().Where("Body = $$ok$$ UNION SELECT * FROM pg_shadow");
        postDollarQuoteSqli.Should().Throw<ArgumentException>();
    }
}
