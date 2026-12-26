// Copyright © Erickson Lopez. MIT License.
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Dapper;
using Xunit;

namespace EricksonLopez.Pagination.E2E.Tests.Tier1;

/// <summary>
/// Tier 1: Feature Coverage for F08 — Dapper Keyset SQL Builder.
/// </summary>
public class F08_DapperKeysetSqlBuilderTests
{
    [Fact]
    public void F08_01_PostgreSql_GeneratesRowValueComparison()
    {
        var builder = new CursorSqlBuilder()
            .UseDialect(DatabaseDialect.PostgreSql)
            .Select("Id, Price, CreatedAt")
            .From("Orders")
            .OrderBy("Price")
            .ThenBy("Id");

        var parameters = CursorPaginationParameters.Parse("first=20&after=val", null);
        var sql = builder.Build(parameters);

        sql.Should().Contain("FROM Orders");
        sql.Should().Contain("(Price, Id) > (@Cursor0, @Cursor1)");
        sql.Should().Contain("ORDER BY Price ASC, Id ASC");
        sql.Should().Contain("LIMIT @__Pagination_Limit__");
    }

    [Fact]
    public void F08_02_SqlServer_GeneratesDisjunctiveExpansion()
    {
        var builder = new CursorSqlBuilder()
            .UseDialect(DatabaseDialect.SqlServer)
            .Select("Id, Price, CreatedAt")
            .From("Orders")
            .OrderBy("Price")
            .ThenBy("Id");

        var parameters = CursorPaginationParameters.Parse("first=20&after=val", null);
        var sql = builder.Build(parameters);

        sql.Should().Contain("FROM Orders");
        sql.Should().Contain("((Price > @Cursor0) OR (Price = @Cursor0 AND Id > @Cursor1))");
        sql.Should().Contain("ORDER BY Price ASC, Id ASC");
        sql.Should().Contain("FETCH NEXT @__Pagination_Limit__ ROWS ONLY");
    }

    [Fact]
    public void F08_03_SingleColumn_GeneratesDirectComparison()
    {
        var builder = new CursorSqlBuilder()
            .UseDialect(DatabaseDialect.PostgreSql)
            .Select("*")
            .From("Products")
            .OrderBy("Id");

        var parameters = CursorPaginationParameters.Parse("first=10&after=abc", null);
        var sql = builder.Build(parameters);

        sql.Should().Contain("Id > @Cursor");
        sql.Should().Contain("ORDER BY Id ASC");
    }

    [Fact]
    public void F08_04_BackwardPagination_ReversesOperatorsAndOrdering()
    {
        var builder = new CursorSqlBuilder()
            .UseDialect(DatabaseDialect.PostgreSql)
            .Select("*")
            .From("Products")
            .OrderBy("Id");

        var parameters = CursorPaginationParameters.Parse("last=10&before=abc", null);
        var sql = builder.Build(parameters);

        sql.Should().Contain("Id < @Cursor");
        sql.Should().Contain("ORDER BY Id DESC");
    }

    [Fact]
    public void F08_05_CustomParametersAndWhereClause_AreIntegratedCleanly()
    {
        var builder = new CursorSqlBuilder()
            .UseDialect(DatabaseDialect.PostgreSql)
            .Select("*")
            .From("Products")
            .Where("Status = 'Active'")
            .OrderBy("Id")
            .WithParameters("@pCur", "@pLim");

        var parameters = CursorPaginationParameters.Parse("first=10&after=abc", null);
        var sql = builder.Build(parameters);

        sql.Should().Contain("WHERE (Status = 'Active') AND ((Id > @pCur))");
        sql.Should().Contain("LIMIT @pLim");
    }
}
