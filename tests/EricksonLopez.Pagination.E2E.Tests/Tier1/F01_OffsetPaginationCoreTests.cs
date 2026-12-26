// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Xunit;

namespace EricksonLopez.Pagination.E2E.Tests.Tier1;

/// <summary>
/// Tier 1: Feature Coverage for F01 — Offset Pagination Core.
/// </summary>
public class F01_OffsetPaginationCoreTests
{
    [Fact]
    public void F01_01_DefaultPagination_CreatesFirstPageWithTenItems()
    {
        var parameters = PaginationParameters.Default;
        parameters.Page.Should().Be(1);
        parameters.PageSize.Should().Be(10);

        var defaultStruct = default(PaginationParameters);
        defaultStruct.Page.Should().Be(1);
        defaultStruct.PageSize.Should().Be(10);
    }

    [Fact]
    public void F01_02_PagedListWithCount_ComputesTotalPagesAndNavigationFlags()
    {
        var items = Enumerable.Range(1, 10).ToList();
        var parameters = PaginationParameters.Create(1, 10);
        var pagedList = PagedList<int>.WithCount(items, parameters, totalCount: 25);

        pagedList.Count.Should().Be(10);
        pagedList.TotalCount.Should().Be(25);
        pagedList.TotalPages.Should().Be(3);
        pagedList.Page.Should().Be(1);
        pagedList.PageSize.Should().Be(10);
        pagedList.HasNextPage.Should().BeTrue();
        pagedList.HasPreviousPage.Should().BeFalse();
    }

    [Fact]
    public void F01_03_MiddleAndLastPage_ReflectsAccurateNavigationFlags()
    {
        // Middle page
        var page2Items = Enumerable.Range(11, 10).ToList();
        var page2 = PagedList<int>.WithCount(page2Items, PaginationParameters.Create(2, 10), totalCount: 25);
        page2.HasNextPage.Should().BeTrue();
        page2.HasPreviousPage.Should().BeTrue();

        // Last page
        var page3Items = Enumerable.Range(21, 5).ToList();
        var page3 = PagedList<int>.WithCount(page3Items, PaginationParameters.Create(3, 10), totalCount: 25);
        page3.Count.Should().Be(5);
        page3.HasNextPage.Should().BeFalse();
        page3.HasPreviousPage.Should().BeTrue();
    }

    [Fact]
    public void F01_04_PaginationParameters_ParseAndTryParse_RoundTripsValidStrings()
    {
        string raw = "page=4&pageSize=25";
        var parsed = PaginationParameters.Parse(raw, null);
        parsed.Page.Should().Be(4);
        parsed.PageSize.Should().Be(25);

        bool success = PaginationParameters.TryParse("pageSize=50&page=2", null, out var tryParsed);
        success.Should().BeTrue();
        tryParsed.Page.Should().Be(2);
        tryParsed.PageSize.Should().Be(50);
    }

    [Fact]
    public void F01_05_PagedList_Map_TransformsElementsPreservingMetadata()
    {
        var items = new[] { 1, 2, 3 };
        var pagedList = PagedList<int>.WithCount(items, PaginationParameters.Create(1, 10), totalCount: 3);

        var mapped = pagedList.Map(x => $"Item #{x}");

        mapped.Count.Should().Be(3);
        mapped[0].Should().Be("Item #1");
        mapped[1].Should().Be("Item #2");
        mapped[2].Should().Be("Item #3");
        mapped.TotalCount.Should().Be(3);
        mapped.TotalPages.Should().Be(1);
        mapped.HasNextPage.Should().BeFalse();
    }

    [Fact]
    public void F01_06_PagedList_Empty_InitializesWithZeroCount()
    {
        var empty = PagedList<string>.Empty(PaginationParameters.Create(1, 20));

        empty.Count.Should().Be(0);
        empty.TotalCount.Should().Be(0);
        empty.TotalPages.Should().Be(0);
        empty.HasNextPage.Should().BeFalse();
        empty.HasPreviousPage.Should().BeFalse();
    }
}
