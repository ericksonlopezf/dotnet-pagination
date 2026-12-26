// Copyright © Erickson Lopez. MIT License.
using System.Linq;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Xunit;

namespace EricksonLopez.Pagination.E2E.Tests.Tier1;

/// <summary>
/// Tier 1: Feature Coverage for F02 — N+1 Lookahead Probe.
/// </summary>
public class F02_LookaheadProbeTests
{
    [Fact]
    public void F02_01_LookaheadProbe_WhenMoreItemsExist_SetsHasNextPageTrue()
    {
        // Simulate query returning pageSize + 1 items (11 items for pageSize 10)
        int pageSize = 10;
        var probeItems = Enumerable.Range(1, pageSize + 1).ToList();

        bool hasNextPage = probeItems.Count > pageSize;
        var pageItems = probeItems.Take(pageSize).ToList();
        var pagedList = PagedList<int>.WithoutCount(pageItems, PaginationParameters.Create(1, pageSize), hasNextPage: hasNextPage);

        pagedList.Count.Should().Be(10);
        pagedList.HasNextPage.Should().BeTrue();
        pagedList.HasPreviousPage.Should().BeFalse();
        pagedList.TotalCount.Should().BeNull();
        pagedList.TotalPages.Should().BeNull();
    }

    [Fact]
    public void F02_02_LookaheadProbe_WhenExactPageSizeItemsReturned_SetsHasNextPageFalse()
    {
        int pageSize = 10;
        var probeItems = Enumerable.Range(1, pageSize).ToList();

        bool hasNextPage = probeItems.Count > pageSize;
        var pageItems = probeItems.Take(pageSize).ToList();
        var pagedList = PagedList<int>.WithoutCount(pageItems, PaginationParameters.Create(1, pageSize), hasNextPage: hasNextPage);

        pagedList.Count.Should().Be(10);
        pagedList.HasNextPage.Should().BeFalse();
    }

    [Fact]
    public void F02_03_LookaheadProbe_WhenFewerThanPageSizeItemsReturned_SetsHasNextPageFalse()
    {
        int pageSize = 10;
        var probeItems = Enumerable.Range(1, 4).ToList();

        bool hasNextPage = probeItems.Count > pageSize;
        var pagedList = PagedList<int>.WithoutCount(probeItems, PaginationParameters.Create(1, pageSize), hasNextPage: hasNextPage);

        pagedList.Count.Should().Be(4);
        pagedList.HasNextPage.Should().BeFalse();
    }

    [Fact]
    public void F02_04_LookaheadProbe_SubsequentPage_ComputesHasPreviousPage()
    {
        int page = 3;
        int pageSize = 10;
        var pageItems = Enumerable.Range(21, pageSize).ToList();

        var pagedList = PagedList<int>.WithoutCount(
            pageItems,
            PaginationParameters.Create(page, pageSize),
            hasNextPage: true);

        pagedList.Page.Should().Be(3);
        pagedList.HasPreviousPage.Should().BeTrue();
        pagedList.HasNextPage.Should().BeTrue();
    }

    [Fact]
    public void F02_05_LookaheadProbe_ExplicitHasPreviousPageOverride_IsRespected()
    {
        int pageSize = 10;
        var pageItems = Enumerable.Range(1, pageSize).ToList();

        var pagedList = PagedList<int>.WithoutCount(
            pageItems,
            PaginationParameters.Create(1, pageSize),
            hasNextPage: false,
            hasPreviousPage: true);

        pagedList.HasPreviousPage.Should().BeTrue();
    }
}
