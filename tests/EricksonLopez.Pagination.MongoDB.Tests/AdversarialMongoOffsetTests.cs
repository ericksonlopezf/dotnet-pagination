// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using MongoDB.Driver;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Pagination.MongoDB.Tests;

public class AdversarialMongoOffsetTests
{
    public class SampleItem
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    [Theory]
    [InlineData(100_000, 100_000)]
    [InlineData(21_476, 100_000)]
    [InlineData(int.MaxValue, 100_000)]
    public async Task MongoOffset_ToPagedListAsync_ThrowsArgumentOutOfRangeException(int page, int pageSize)
    {
        IQueryable<SampleItem> source = new MockMongoQueryable<SampleItem>(new List<SampleItem>());
        var parameters = PaginationParameters.Create(page: page, pageSize: pageSize);

        // countTotal = true
        var actWithCount = async () => await source.ToPagedListAsync(parameters, countTotal: true, maxPageSize: pageSize);
        var exWithCount = await actWithCount.Should().ThrowAsync<ArgumentOutOfRangeException>();
        exWithCount.Which.ParamName.Should().Be("parameters");
        exWithCount.Which.Message.Should().Contain("exceeds int.MaxValue");

        // countTotal = false
        var actWithoutCount = async () => await source.ToPagedListAsync(parameters, countTotal: false, maxPageSize: pageSize);
        var exWithoutCount = await actWithoutCount.Should().ThrowAsync<ArgumentOutOfRangeException>();
        exWithoutCount.Which.ParamName.Should().Be("parameters");
        exWithoutCount.Which.Message.Should().Contain("exceeds int.MaxValue");
    }

    [Theory]
    [InlineData(100_000, 100_000)]
    [InlineData(21_476, 100_000)]
    [InlineData(int.MaxValue, 100_000)]
    public async Task MongoOffset_Projected_ToPagedListAsync_ThrowsArgumentOutOfRangeException(int page, int pageSize)
    {
        IQueryable<SampleItem> source = new MockMongoQueryable<SampleItem>(new List<SampleItem>());
        var parameters = PaginationParameters.Create(page: page, pageSize: pageSize);

        var actWithCount = async () => await source.ToPagedListAsync(x => x.Name, parameters, countTotal: true, maxPageSize: pageSize);
        var exWithCount = await actWithCount.Should().ThrowAsync<ArgumentOutOfRangeException>();
        exWithCount.Which.ParamName.Should().Be("parameters");

        var actWithoutCount = async () => await source.ToPagedListAsync(x => x.Name, parameters, countTotal: false, maxPageSize: pageSize);
        var exWithoutCount = await actWithoutCount.Should().ThrowAsync<ArgumentOutOfRangeException>();
        exWithoutCount.Which.ParamName.Should().Be("parameters");
    }

    [Theory]
    [InlineData(100_000, 100_000)]
    [InlineData(21_476, 100_000)]
    [InlineData(int.MaxValue, 100_000)]
    public void MongoAsyncEnumerable_ToPagedAsyncEnumerable_ThrowsArgumentOutOfRangeException(int page, int pageSize)
    {
        IQueryable<SampleItem> source = new MockMongoQueryable<SampleItem>(new List<SampleItem>());
        var parameters = PaginationParameters.Create(page: page, pageSize: pageSize);

        Action act = () => source.ToPagedAsyncEnumerable(parameters, maxPageSize: pageSize);
        var ex = act.Should().Throw<ArgumentOutOfRangeException>();
        ex.Which.ParamName.Should().Be("parameters");
        ex.Which.Message.Should().Contain("exceeds int.MaxValue");
    }

    [Theory]
    [InlineData(100_000, 100_000)]
    [InlineData(21_476, 100_000)]
    [InlineData(int.MaxValue, 100_000)]
    public async Task FindFluent_ToPagedListAsync_ThrowsArgumentOutOfRangeException(int page, int pageSize)
    {
        var findFluent = Substitute.For<IFindFluent<SampleItem, SampleItem>>();
        findFluent.CountDocumentsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(500L));
        var parameters = PaginationParameters.Create(page: page, pageSize: pageSize);

        // countTotal = true
        var actWithCount = async () => await findFluent.ToPagedListAsync(parameters, countTotal: true, maxPageSize: pageSize);
        var exWithCount = await actWithCount.Should().ThrowAsync<ArgumentOutOfRangeException>();
        exWithCount.Which.ParamName.Should().Be("parameters");
        exWithCount.Which.Message.Should().Contain("exceeds int.MaxValue");

        // countTotal = false
        var actWithoutCount = async () => await findFluent.ToPagedListAsync(parameters, countTotal: false, maxPageSize: pageSize);
        var exWithoutCount = await actWithoutCount.Should().ThrowAsync<ArgumentOutOfRangeException>();
        exWithoutCount.Which.ParamName.Should().Be("parameters");
        exWithoutCount.Which.Message.Should().Contain("exceeds int.MaxValue");
    }

    [Fact]
    public async Task MongoOffset_WhenMaxPageSizeClampsBelowOverflow_ExecutesWithoutOverflow()
    {
        IQueryable<SampleItem> source = new MockMongoQueryable<SampleItem>(new List<SampleItem>());
        var parameters = PaginationParameters.Create(page: 100_000, pageSize: 100_000);

        var result = await source.ToPagedListAsync(parameters, countTotal: true, maxPageSize: 10);
        result.Should().NotBeNull();
        result.Page.Should().Be(100_000);
    }
}
