// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using Xunit;

namespace EricksonLopez.Pagination.MongoDB.Tests;

public class MongoOffsetOverflowTests
{
    public class SampleItem
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    private static PaginationParameters CreateWithExactMaxIntSkip()
    {
        object boxed = PaginationParameters.Create(page: 2, pageSize: 1);
        typeof(PaginationParameters)
            .GetField("_pageSize", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(boxed, int.MaxValue);
        return (PaginationParameters)boxed;
    }

    [Fact]
    public async Task ToPagedListAsync_SkipOverflow_ThrowsArgumentOutOfRangeException()
    {
        IQueryable<SampleItem> source = new MockMongoQueryable<SampleItem>(new List<SampleItem>());
        var parameters = PaginationParameters.Create(page: 21476, pageSize: 100000);

        Func<Task> act = async () => await source.ToPagedListAsync(parameters, countTotal: true, maxPageSize: 100000);
        var ex = await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
        ex.Which.Message.Should().Contain("exceeds int.MaxValue");
    }

    [Fact]
    public async Task ToPagedListAsync_Projected_SkipOverflow_ThrowsArgumentOutOfRangeException()
    {
        IQueryable<SampleItem> source = new MockMongoQueryable<SampleItem>(new List<SampleItem>());
        var parameters = PaginationParameters.Create(page: 21476, pageSize: 100000);

        Func<Task> act = async () => await source.ToPagedListAsync(x => x.Name, parameters, countTotal: true, maxPageSize: 100000);
        var ex = await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
        ex.Which.Message.Should().Contain("exceeds int.MaxValue");
    }

    [Fact]
    public void ToPagedAsyncEnumerable_SkipOverflow_ThrowsArgumentOutOfRangeException()
    {
        IQueryable<SampleItem> source = new MockMongoQueryable<SampleItem>(new List<SampleItem>());
        var parameters = PaginationParameters.Create(page: 21476, pageSize: 100000);

        Action act = () => source.ToPagedAsyncEnumerable(parameters, maxPageSize: 100000);
        var ex = act.Should().Throw<ArgumentOutOfRangeException>();
        ex.Which.Message.Should().Contain("exceeds int.MaxValue");
    }

    [Fact]
    public async Task OffsetMethods_WhenSkipEqualsExactIntMaxValue_DoNotThrow()
    {
        var items = new List<SampleItem> { new() { Id = 1, Name = "One" } };
        IQueryable<SampleItem> source = new MockMongoQueryable<SampleItem>(items);
        var exactBoundaryParams = CreateWithExactMaxIntSkip();

        var standard = await source.ToPagedListAsync(exactBoundaryParams, countTotal: false, maxPageSize: null);
        standard.Count.Should().Be(0);

        var projected = await source.ToPagedListAsync(x => x.Name, exactBoundaryParams, countTotal: false, maxPageSize: null);
        projected.Count.Should().Be(0);

        var stream = source.ToPagedAsyncEnumerable(exactBoundaryParams, maxPageSize: null);
        var streamedItems = new List<SampleItem>();
        await foreach (var item in stream)
        {
            streamedItems.Add(item);
        }
        streamedItems.Should().BeEmpty();
    }

    [Fact]
    public async Task ToPagedAsyncEnumerable_WithMaxPageSize_ClampsReturnedCount()
    {
        var items = Enumerable.Range(1, 10).Select(i => new SampleItem { Id = i, Name = $"Item {i}" }).ToList();
        IQueryable<SampleItem> source = new MockMongoQueryable<SampleItem>(items);
        var parameters = PaginationParameters.Create(page: 1, pageSize: 8);

        var clamped = new List<SampleItem>();
        await foreach (var item in source.ToPagedAsyncEnumerable(parameters, maxPageSize: 3))
        {
            clamped.Add(item);
        }
        clamped.Count.Should().Be(3);

        var unclamped = new List<SampleItem>();
        await foreach (var item in source.ToPagedAsyncEnumerable(parameters, maxPageSize: null))
        {
            unclamped.Add(item);
        }
        unclamped.Count.Should().Be(8);
    }

    [Fact]
    public async Task QueryableToCursorPagedListAsync_BackwardWithoutBefore_ReturnsLastItemsWithoutPredicate()
    {
        var items = Enumerable.Range(1, 6).Select(i => new SampleItem { Id = i, Name = $"Item {i}" }).ToList();
        IQueryable<SampleItem> source = new MockMongoQueryable<SampleItem>(items);

        var result = await source.ToCursorPagedListAsync(
            x => x.Id,
            new CursorPaginationParameters { Last = 3 });

        result.Count.Should().Be(3);
        result[0].Id.Should().Be(4);
        result[1].Id.Should().Be(5);
        result[2].Id.Should().Be(6);

        var projectedNoBefore = await source.ToCursorPagedListAsync(
            x => x.Id,
            x => x.Id,
            new CursorPaginationParameters { Last = 3 });

        projectedNoBefore.Should().Equal(4, 5, 6);

        var before5 = EricksonLopez.Pagination.HmacCursorEncoder.DevelopmentDefault.Encode("5");
        var projectedWithBefore = await source.ToCursorPagedListAsync(
            x => x.Id,
            x => x.Id,
            new CursorPaginationParameters { Last = 2, Before = before5 });

        projectedWithBefore.Should().Equal(3, 4);
    }
}
