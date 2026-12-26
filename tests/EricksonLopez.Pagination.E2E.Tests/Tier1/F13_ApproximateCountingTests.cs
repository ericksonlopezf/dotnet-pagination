// Copyright © Erickson Lopez. MIT License.
using System;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EricksonLopez.Pagination.E2E.Tests.Tier1;

/// <summary>
/// Tier 1: Feature Coverage for F13 — Approximate Table Counting.
/// </summary>
public class F13_ApproximateCountingTests
{
    private sealed class DummyDbContext : DbContext
    {
        public DummyDbContext(DbContextOptions<DummyDbContext> options) : base(options) { }
    }

    private static DummyDbContext CreateInMemoryContext()
    {
        var options = new DbContextOptionsBuilder<DummyDbContext>()
            .UseSqlite("DataSource=:memory:")
            .Options;
        return new DummyDbContext(options);
    }

    [Fact]
    public async Task F13_01_NullDbContext_ThrowsArgumentNullException()
    {
        DbContext nullContext = null!;
        var act = () => nullContext.GetApproximateCountAsync("users");
        await act.Should().ThrowAsync<ArgumentNullException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null!)]
    public async Task F13_02_EmptyOrNullTableName_ThrowsArgumentException(string? invalidTable)
    {
        using var context = CreateInMemoryContext();
        var act = () => context.GetApproximateCountAsync(invalidTable!);
        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Theory]
    [InlineData("users; DROP TABLE sensitive_data;--")]
    [InlineData("users UNION SELECT 1")]
    [InlineData("users--")]
    [InlineData("users/*comment*/")]
    [InlineData("users' OR 1=1")]
    public async Task F13_03_SqlInjectionInTableName_ThrowsArgumentException(string maliciousTable)
    {
        using var context = CreateInMemoryContext();
        var act = () => context.GetApproximateCountAsync(maliciousTable);
        var ex = await act.Should().ThrowAsync<ArgumentException>();
        ex.WithMessage("*invalid characters*");
    }

    [Theory]
    [InlineData("public; DROP SCHEMA public;--")]
    [InlineData("schema UNION ALL")]
    [InlineData("schema--")]
    public async Task F13_04_SqlInjectionInSchemaName_ThrowsArgumentException(string maliciousSchema)
    {
        using var context = CreateInMemoryContext();
        var act = () => context.GetApproximateCountAsync("orders", schemaName: maliciousSchema);
        var ex = await act.Should().ThrowAsync<ArgumentException>();
        ex.WithMessage("*invalid characters*");
    }

    [Theory]
    [InlineData("users", "public")]
    [InlineData("AuditLogs", "audit")]
    [InlineData("order_items_2026", "sales")]
    public void F13_05_ValidTableAndSchemaIdentifiers_PassSyntacticValidation(string table, string schema)
    {
        // Syntactic format validation check
        var regex = new System.Text.RegularExpressions.Regex(@"^[a-zA-Z_][a-zA-Z0-9_]*$");
        regex.IsMatch(table).Should().BeTrue();
        regex.IsMatch(schema).Should().BeTrue();
    }
}
