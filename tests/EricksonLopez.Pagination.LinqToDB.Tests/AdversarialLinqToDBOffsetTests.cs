// Copyright © Erickson Lopez. MIT License.
using System;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.LinqToDB;
using LinqToDB;
using LinqToDB.Data;
using Microsoft.Data.Sqlite;
using Xunit;

namespace EricksonLopez.Pagination.LinqToDB.Tests;

public sealed class AdversarialLinqToDBOffsetTests : IDisposable
{
    private readonly SqliteConnection _connection;

    public AdversarialLinqToDBOffsetTests()
    {
        _connection = new SqliteConnection($"DataSource=file:{Guid.NewGuid()}?mode=memory&cache=shared");
        _connection.Open();
    }

    public void Dispose()
    {
        _connection.Close();
        _connection.Dispose();
    }

    private TestDataConnection GetDatabase()
    {
        var options = new DataOptions<TestDataConnection>(new DataOptions().UseSQLiteMicrosoft(_connection.ConnectionString));
        var context = new TestDataConnection(options);
        try
        {
            context.CreateTable<TestEntity>();
            var entities = Enumerable.Range(1, 10).Select(i => new TestEntity { Id = i, Name = $"Item {i}" });
            context.BulkCopy(entities);
        }
        catch
        {
            // Ignore if already created
        }
        return context;
    }

    [Theory]
    [InlineData(100_000, 100_000)]
    [InlineData(21_476, 100_000)]
    [InlineData(int.MaxValue, 100_000)]
    public async Task ToPagedListAsync_Standard_WithOverflowingOffsets_ThrowsArgumentOutOfRangeException(int page, int pageSize)
    {
        using var context = GetDatabase();
        var query = context.Entities.OrderBy(e => e.Id);
        var parameters = PaginationParameters.Create(page: page, pageSize: pageSize);

        // With countTotal = true
        var actWithCount = async () => await query.ToPagedListAsync(parameters, countTotal: true, maxPageSize: pageSize);
        var exWithCount = await actWithCount.Should().ThrowAsync<ArgumentOutOfRangeException>();
        exWithCount.Which.ParamName.Should().Be("parameters");
        exWithCount.Which.Message.Should().Contain("exceeds int.MaxValue");

        // With countTotal = false
        var actWithoutCount = async () => await query.ToPagedListAsync(parameters, countTotal: false, maxPageSize: pageSize);
        var exWithoutCount = await actWithoutCount.Should().ThrowAsync<ArgumentOutOfRangeException>();
        exWithoutCount.Which.ParamName.Should().Be("parameters");
        exWithoutCount.Which.Message.Should().Contain("exceeds int.MaxValue");
    }

    [Theory]
    [InlineData(100_000, 100_000)]
    [InlineData(21_476, 100_000)]
    [InlineData(int.MaxValue, 100_000)]
    public async Task ToPagedListAsync_Projected_WithOverflowingOffsets_ThrowsArgumentOutOfRangeException(int page, int pageSize)
    {
        using var context = GetDatabase();
        var query = context.Entities.OrderBy(e => e.Id);
        var parameters = PaginationParameters.Create(page: page, pageSize: pageSize);

        // Projected with countTotal = true
        var actWithCount = async () => await query.ToPagedListAsync(e => e.Name, parameters, countTotal: true, maxPageSize: pageSize);
        var exWithCount = await actWithCount.Should().ThrowAsync<ArgumentOutOfRangeException>();
        exWithCount.Which.ParamName.Should().Be("parameters");
        exWithCount.Which.Message.Should().Contain("exceeds int.MaxValue");

        // Projected with countTotal = false
        var actWithoutCount = async () => await query.ToPagedListAsync(e => e.Name, parameters, countTotal: false, maxPageSize: pageSize);
        var exWithoutCount = await actWithoutCount.Should().ThrowAsync<ArgumentOutOfRangeException>();
        exWithoutCount.Which.ParamName.Should().Be("parameters");
        exWithoutCount.Which.Message.Should().Contain("exceeds int.MaxValue");
    }

    [Fact]
    public async Task ToPagedListAsync_WhenMaxPageSizeClampsBelowOverflow_ExecutesWithoutOverflow()
    {
        using var context = GetDatabase();
        var query = context.Entities.OrderBy(e => e.Id);
        var parameters = PaginationParameters.Create(page: 100_000, pageSize: 100_000);

        var result = await query.ToPagedListAsync(parameters, countTotal: true, maxPageSize: 10);
        result.Should().NotBeNull();
        result.Page.Should().Be(100_000);
        result.PageSize.Should().Be(100_000);
        result.Count.Should().BeLessThanOrEqualTo(10);
    }

    [Fact]
    public async Task ToPagedListAsync_BothOverloads_WhenSkipEqualsExactIntMaxValue_DoNotThrow()
    {
        using var context = GetDatabase();
        var query = context.Entities.OrderBy(e => e.Id);

        object boxed = PaginationParameters.Create(page: 2, pageSize: 1);
        typeof(PaginationParameters)
            .GetField("_pageSize", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(boxed, int.MaxValue);
        var exactParams = (PaginationParameters)boxed;

        var standard = await query.ToPagedListAsync(exactParams, countTotal: false, maxPageSize: int.MaxValue);
        standard.Count.Should().Be(0);

        var projected = await query.ToPagedListAsync(e => e.Name, exactParams, countTotal: false, maxPageSize: int.MaxValue);
        projected.Count.Should().Be(0);
    }

    [Fact]
    public void Keyset_AscendingAndDescendingByString_WhenPropertyNotInAllowlist_ThrowsInvalidOperationException()
    {
        var builder = Enumerable.Empty<TestEntity>().AsQueryable().Keyset(new CursorPaginationParameters { First = 5 });
        var allowlist = new[] { "Name" };

        Action actAsc = () => builder.Ascending("Id", allowlist);
        actAsc.Should().Throw<InvalidOperationException>()
            .WithMessage("*Sorting on property 'Id' is not permitted*");

        Action actDesc = () => builder.Descending("Id", allowlist);
        actDesc.Should().Throw<InvalidOperationException>()
            .WithMessage("*Sorting on property 'Id' is not permitted*");
    }
}
