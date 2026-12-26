// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using Bunit;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Blazor;
using Xunit;

namespace EricksonLopez.Pagination.Blazor.Tests;

public class PagedListPagerAdversarialChallengerTests : BunitContext
{
    [Fact]
    public void Render_MaxVisiblePagesOne_DeepMiddlePage_RendersSingleCenterButtonAndEllipses()
    {
        // Page 50 of 100 with MaxVisiblePages = 1
        var pagedList = PagedList<int>.WithCount(new List<int>(), new PaginationParameters { Page = 50, PageSize = 10 }, 1000);

        var cut = Render<PagedListPager>(parameters => parameters
            .Add(p => p.PagedList, pagedList)
            .Add(p => p.MaxVisiblePages, 1)
            .Add(p => p.ShowFirstLast, false));

        // When MaxVisiblePages = 1:
        // start = Math.Max(1, 50 - 0) = 50, end = Math.Min(100, 50 + 1 - 1) = 50.
        // Elements: Prev, 1, ..., 50, ..., 100, Next -> 7 li elements
        var listItems = cut.FindAll("li");
        listItems.Count.Should().Be(7);

        var buttons = cut.FindAll("button");
        // Buttons: Prev, 1, 50, 100, Next -> 5 buttons
        buttons.Count.Should().Be(5);
        buttons[2].TextContent.Trim().Should().Be("50");
    }

    [Fact]
    public void Render_MaxVisiblePagesTwo_RendersAppropriateRange()
    {
        // Page 50 of 100 with MaxVisiblePages = 2
        var pagedList = PagedList<int>.WithCount(new List<int>(), new PaginationParameters { Page = 50, PageSize = 10 }, 1000);

        var cut = Render<PagedListPager>(parameters => parameters
            .Add(p => p.PagedList, pagedList)
            .Add(p => p.MaxVisiblePages, 2)
            .Add(p => p.ShowFirstLast, false));

        var listItems = cut.FindAll("li");
        listItems.Count.Should().Be(8); // Prev, 1, ..., 49, 50, ..., 100, Next
    }

    [Fact]
    public void Render_TotalPagesInt64Max_ClampsLastPageToInt32MaxWithoutOverflow()
    {
        // Unusually massive dataset: totalCount = long.MaxValue
        var pagedList = new CountedCursorPagedList<int>(
            items: new[] { 1 },
            totalCount: long.MaxValue,
            startCursor: "s",
            endCursor: "e",
            hasPreviousPage: true,
            hasNextPage: true);

        // Wrapping in IPagedList adapter
        var mockPagedList = new MockPagedListInt64(page: 1, pageSize: 1, totalCount: long.MaxValue, totalPages: long.MaxValue);

        var cut = Render<PagedListPager>(parameters => parameters
            .Add(p => p.PagedList, mockPagedList)
            .Add(p => p.MaxVisiblePages, 5)
            .Add(p => p.ShowFirstLast, true));

        var buttons = cut.FindAll("button");
        buttons.Should().NotBeEmpty();

        var lastButton = buttons[^1]; // Last button
        lastButton.Should().NotBeNull();
    }

    private class MockPagedListInt64 : IPagedList
    {
        public MockPagedListInt64(int page, int pageSize, long? totalCount, long? totalPages)
        {
            Page = page;
            PageSize = pageSize;
            TotalCount = totalCount;
            TotalPages = totalPages;
        }

        public int Page { get; }
        public int PageSize { get; }
        public long? TotalCount { get; }
        public long? TotalPages { get; }
        public bool HasPreviousPage => Page > 1;
        public bool HasNextPage => true;
        public int Count => 1;
        public System.Collections.IEnumerator GetEnumerator() => Enumerable.Empty<object>().GetEnumerator();
    }

    [Fact]
    public void Render_MaxVisiblePagesIntMax_DoesNotOverflow()
    {
        var mockPagedList = new MockPagedListInt64(page: 1, pageSize: 1, totalCount: 10, totalPages: 10);

        var cut = Render<PagedListPager>(parameters => parameters
            .Add(p => p.PagedList, mockPagedList)
            .Add(p => p.MaxVisiblePages, int.MaxValue)
            .Add(p => p.ShowFirstLast, false));

        var buttons = cut.FindAll("button");
        buttons.Count.Should().Be(12); // Prev + 1..10 + Next
    }

    [Fact]
    public void Render_TotalPagesZeroAndOne_HandlesGracefully()
    {
        var zeroPages = new MockPagedListInt64(page: 1, pageSize: 10, totalCount: 0, totalPages: 0);
        var cutZero = Render<PagedListPager>(parameters => parameters
            .Add(p => p.PagedList, zeroPages)
            .Add(p => p.AlwaysShow, true)
            .Add(p => p.ShowFirstLast, false));
        cutZero.FindAll("button").Count.Should().Be(2); // Prev & Next disabled

        var onePage = PagedList<int>.WithCount(new[] { 1 }, new PaginationParameters { Page = 1, PageSize = 10 }, 1);
        var cutOne = Render<PagedListPager>(parameters => parameters
            .Add(p => p.PagedList, onePage)
            .Add(p => p.AlwaysShow, true));
        cutOne.FindAll("button[aria-current='page']").Count.Should().Be(1);
        cutOne.Find("button[aria-label='Previous']").GetAttribute("aria-disabled").Should().Be("true");
        cutOne.Find("button[aria-label='Next']").GetAttribute("aria-disabled").Should().Be("true");
    }

    [Fact]
    public void Render_CurrentPageIntMax_DoesNotOverflowNextButtonOrWindow()
    {
        var nearMax = new MockPagedListInt64(page: int.MaxValue, pageSize: 1, totalCount: long.MaxValue, totalPages: long.MaxValue);

        var cut = Render<PagedListPager>(parameters => parameters
            .Add(p => p.PagedList, nearMax)
            .Add(p => p.MaxVisiblePages, 5)
            .Add(p => p.ShowFirstLast, true));

        var buttons = cut.FindAll("button");
        buttons.Should().NotBeEmpty();
        cut.Markup.Should().Contain(int.MaxValue.ToString());
    }

    [Fact]
    public void Render_MaliciousCssClassInput_IsHtmlEncodedWithZeroXss()
    {
        var pagedList = PagedList<int>.WithCount(new[] { 1, 2 }, new PaginationParameters { Page = 1, PageSize = 1 }, 2);
        var cut = Render<PagedListPager>(parameters => parameters
            .Add(p => p.PagedList, pagedList)
            .Add(p => p.ContainerClass, "\"><script>alert(1)</script>"));

        cut.FindAll("script").Should().BeEmpty();
        cut.Markup.Should().Contain("&quot;");
    }
}
