// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Xunit;

namespace EricksonLopez.Pagination.E2E.Tests.Tier2;

/// <summary>
/// Tier 2: Boundary & Corner Cases for F01 (Offset Core) and F02 (Lookahead Probe).
/// </summary>
public class Tier2_OffsetAndLookaheadBoundaryTests
{
    // F01 Boundary Tests

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-100)]
    public void F01_B01_PageZeroOrNegative_ThrowsArgumentOutOfRangeException(int invalidPage)
    {
        var act = () => PaginationParameters.Create(invalidPage, 10);
        act.Should().Throw<ArgumentOutOfRangeException>()
            .WithMessage("*Page must be greater than or equal to 1*");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-50)]
    public void F01_B02_PageSizeZeroOrNegative_ThrowsArgumentOutOfRangeException(int invalidPageSize)
    {
        var act = () => PaginationParameters.Create(1, invalidPageSize);
        act.Should().Throw<ArgumentOutOfRangeException>()
            .WithMessage("*PageSize must be greater than or equal to 1*");
    }

    [Theory]
    [InlineData(100_001)]
    [InlineData(500_000)]
    [InlineData(int.MaxValue)]
    public void F01_B03_PageSizeExceeding100000_ThrowsArgumentOutOfRangeException(int excessiveSize)
    {
        var act = () => PaginationParameters.Create(1, excessiveSize);
        act.Should().Throw<ArgumentOutOfRangeException>()
            .WithMessage("*cannot exceed the absolute maximum of 100,000*");
    }

    [Fact]
    public void F01_B04_TotalCountNearLongMaxValue_DoesNotOverflowTotalPages()
    {
        long hugeCount = long.MaxValue - 2L;
        var pagedList = PagedList<int>.WithCount(new int[10], PaginationParameters.Create(1, 10), hugeCount);

        pagedList.TotalPages.Should().NotBeNull();
        pagedList.TotalPages!.Value.Should().BePositive();
        pagedList.TotalPages.Value.Should().Be(922337203685477581L);
    }

    [Fact]
    public void F01_B05_TotalCountZero_YieldsZeroTotalPagesAndNoNextPage()
    {
        var pagedList = PagedList<int>.WithCount([], PaginationParameters.Create(1, 10), totalCount: 0);

        pagedList.Count.Should().Be(0);
        pagedList.TotalCount.Should().Be(0);
        pagedList.TotalPages.Should().Be(0);
        pagedList.HasNextPage.Should().BeFalse();
        pagedList.HasPreviousPage.Should().BeFalse();
    }

    [Fact]
    public void F01_B06_TotalCountOne_PageSizeOne_YieldsTotalPagesOne()
    {
        var pagedList = PagedList<string>.WithCount(["only-item"], PaginationParameters.Create(1, 1), totalCount: 1);

        pagedList.Count.Should().Be(1);
        pagedList.TotalPages.Should().Be(1);
        pagedList.HasNextPage.Should().BeFalse();
        pagedList.HasPreviousPage.Should().BeFalse();
    }

    [Fact]
    public void F01_B07_MaxAllowedParameters_InitializesCorrectly()
    {
        var parameters = PaginationParameters.Create(int.MaxValue, 100_000);
        parameters.Page.Should().Be(int.MaxValue);
        parameters.PageSize.Should().Be(100_000);
    }

    // F02 Boundary Tests

    [Fact]
    public void F02_B01_EmptySource_YieldsZeroItemsAndHasNextPageFalse()
    {
        var emptyItems = new List<int>();
        var paged = PagedList<int>.WithoutCount(emptyItems, PaginationParameters.Create(1, 10), hasNextPage: false);

        paged.Count.Should().Be(0);
        paged.HasNextPage.Should().BeFalse();
        paged.HasPreviousPage.Should().BeFalse();
    }

    [Fact]
    public void F02_B02_SingleElement_WithPageSizeOne_WithoutNextPage()
    {
        var items = new List<string> { "single" };
        var paged = PagedList<string>.WithoutCount(items, PaginationParameters.Create(1, 1), hasNextPage: false);

        paged.Count.Should().Be(1);
        paged.HasNextPage.Should().BeFalse();
    }

    [Fact]
    public void F02_B03_LookaheadProbe_PageOne_NeverHasPreviousPageByDefault()
    {
        var items = Enumerable.Range(1, 10).ToList();
        var paged = PagedList<int>.WithoutCount(items, PaginationParameters.Create(1, 10), hasNextPage: true);

        paged.Page.Should().Be(1);
        paged.HasPreviousPage.Should().BeFalse();
    }

    [Fact]
    public void F02_B04_LookaheadProbe_ExcessElementTrimmed_PreservesExactPageSize()
    {
        int pageSize = 5;
        // 6 probe items (pageSize + 1)
        var probe = Enumerable.Range(100, pageSize + 1).ToList();

        bool hasNext = probe.Count > pageSize;
        var pageItems = probe.Take(pageSize).ToList();
        var paged = PagedList<int>.WithoutCount(pageItems, PaginationParameters.Create(2, pageSize), hasNextPage: hasNext);

        paged.Count.Should().Be(5);
        paged[paged.Count - 1].Should().Be(104); // Item 105 was dropped
        paged.HasNextPage.Should().BeTrue();
        paged.HasPreviousPage.Should().BeTrue();
    }

    [Fact]
    public void F02_B05_LookaheadProbe_WithMaxAllowedPageSize_HandlesHighCapacity()
    {
        int pageSize = 100_000;
        var paged = PagedList<int>.WithoutCount([], PaginationParameters.Create(1, pageSize), hasNextPage: false);

        paged.PageSize.Should().Be(100_000);
        paged.HasNextPage.Should().BeFalse();
    }
}
