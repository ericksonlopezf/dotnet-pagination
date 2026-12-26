// Copyright © Erickson Lopez. MIT License.
using System;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.EntityFrameworkCore;
using EricksonLopez.Pagination.EntityFrameworkCore.Tests.Infrastructure.Builders;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace EricksonLopez.Pagination.EntityFrameworkCore.Tests;

public class AdversarialEfCoreOffsetTests
{
    private async Task<TestDbContext> GetDatabaseAsync()
    {
        var options = new DbContextOptionsBuilder<TestDbContext>()
            .UseSqlite($"DataSource=file:{Guid.NewGuid()}?mode=memory&cache=shared")
            .Options;

        var context = new TestDbContext(options);
        await context.Database.OpenConnectionAsync();
        await context.Database.EnsureCreatedAsync();

        var entities = Enumerable.Range(1, 10).Select(i => new TestEntityBuilder().WithId(i).WithName($"Item {i}").Build());
        await context.Entities.AddRangeAsync(entities);
        await context.SaveChangesAsync();

        return context;
    }

    [Theory]
    [InlineData(100_000, 100_000)] // 9,999,900,000 > int.MaxValue
    [InlineData(21_476, 100_000)]  // 2,147,500,000 > int.MaxValue
    [InlineData(int.MaxValue, 100_000)] // (2^31 - 2) * 100_000 >> int.MaxValue
    public async Task ToPagedListDeferredAsync_WithOverflowingOffsets_ThrowsArgumentOutOfRangeException(int page, int pageSize)
    {
        using var context = await GetDatabaseAsync();
        var query = context.Entities.OrderBy(e => e.Id);
        var parameters = PaginationParameters.Create(page: page, pageSize: pageSize);

        // Act & Assert with countTotal = true
        var actWithCount = async () => await query.ToPagedListDeferredAsync(e => e.Id, parameters, countTotal: true, maxPageSize: pageSize);
        var exWithCount = await actWithCount.Should().ThrowAsync<ArgumentOutOfRangeException>();
        exWithCount.Which.ParamName.Should().Be("parameters");
        exWithCount.Which.Message.Should().Contain("exceeds int.MaxValue");

        // Act & Assert with countTotal = false
        var actWithoutCount = async () => await query.ToPagedListDeferredAsync(e => e.Id, parameters, countTotal: false, maxPageSize: pageSize);
        var exWithoutCount = await actWithoutCount.Should().ThrowAsync<ArgumentOutOfRangeException>();
        exWithoutCount.Which.ParamName.Should().Be("parameters");
        exWithoutCount.Which.Message.Should().Contain("exceeds int.MaxValue");
    }

    [Theory]
    [InlineData(100_000, 100_000)]
    [InlineData(21_476, 100_000)]
    [InlineData(int.MaxValue, 100_000)]
    public async Task ToPagedListAsync_StandardAndProjected_WithOverflowingOffsets_ThrowsArgumentOutOfRangeException(int page, int pageSize)
    {
        using var context = await GetDatabaseAsync();
        var query = context.Entities.OrderBy(e => e.Id);
        var parameters = PaginationParameters.Create(page: page, pageSize: pageSize);

        // Standard ToPagedListAsync
        var actStd = async () => await query.ToPagedListAsync(parameters, countTotal: true, maxPageSize: pageSize);
        var exStd = await actStd.Should().ThrowAsync<ArgumentOutOfRangeException>();
        exStd.Which.ParamName.Should().Be("parameters");

        // Projected ToPagedListAsync
        var actProj = async () => await query.ToPagedListAsync(e => e.Name, parameters, countTotal: true, maxPageSize: pageSize);
        var exProj = await actProj.Should().ThrowAsync<ArgumentOutOfRangeException>();
        exProj.Which.ParamName.Should().Be("parameters");
    }

    [Fact]
    public void PaginationParametersExtensions_GetSkip_WithOverflowingOffset_ThrowsArgumentOutOfRangeException()
    {
        var parameters = PaginationParameters.Create(page: 100_000, pageSize: 100_000);
        var act = () => parameters.GetSkip();

        var ex = act.Should().Throw<ArgumentOutOfRangeException>();
        ex.Which.ParamName.Should().Be("parameters");
        ex.Which.Message.Should().Contain("exceeds int.MaxValue");
    }

    [Fact]
    public async Task ToPagedListDeferredAsync_WhenMaxPageSizeClampsBelowOverflow_ExecutesWithoutOverflow()
    {
        using var context = await GetDatabaseAsync();
        var query = context.Entities.OrderBy(e => e.Id);
        // page 100_000 with pageSize 100_000 would overflow if not clamped,
        // but maxPageSize 10 clamps effectivePageSize to 10:
        // skip = 99,999 * 10 = 999,990 <= int.MaxValue.
        var parameters = PaginationParameters.Create(page: 100_000, pageSize: 100_000);

        var result = await query.ToPagedListDeferredAsync(e => e.Id, parameters, countTotal: true, maxPageSize: 10);
        result.Should().NotBeNull();
        result.Page.Should().Be(100_000);
        result.PageSize.Should().Be(10);
    }

    [Fact]
    public async Task GetSkip_And_ToPagedListDeferredAsync_WhenSkipEqualsExactIntMaxValue_DoNotThrow()
    {
        using var context = await GetDatabaseAsync();
        var query = context.Entities.OrderBy(e => e.Id);

        object boxed = PaginationParameters.Create(page: 2, pageSize: 1);
        typeof(PaginationParameters)
            .GetField("_pageSize", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(boxed, int.MaxValue);
        var exactParams = (PaginationParameters)boxed;

        exactParams.GetSkip().Should().Be(int.MaxValue);

        var deferred = await query.ToPagedListDeferredAsync(
            e => e.Id,
            exactParams,
            countTotal: false,
            maxPageSize: null,
            deferredMaxPageSize: int.MaxValue);
        deferred.Count.Should().Be(0);
    }
}

