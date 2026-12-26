// Copyright © Erickson Lopez. MIT License.
using System;
using AwesomeAssertions;
using Xunit;

namespace EricksonLopez.Pagination.Tests;

public class CountedCursorPagedListTests
{
    [Fact]
    public void Constructor_SetsPropertiesCorrectly()
    {
        var items = new[] { 1, 2, 3 };
        var list = new CountedCursorPagedList<int>(items, 100, "start", "end", true, false);

        list.ExactTotalCount.Should().Be(100);
        list.TotalCount.Should().Be(100);
        list.StartCursor.Should().Be("start");
        list.EndCursor.Should().Be("end");
        list.HasPreviousPage.Should().BeTrue();
        list.HasNextPage.Should().BeFalse();
        list.Should().BeEquivalentTo(items);
    }

    [Fact]
    public void Map_WithNullSelector_ThrowsArgumentNullException()
    {
        var list = new CountedCursorPagedList<int>([], 0, null, null, false, false);
        var act = () => list.Map<string>(null!);

        act.Should().Throw<ArgumentNullException>().WithParameterName("selector");
    }

    [Fact]
    public void Map_ValidSelector_ReturnsMappedCountedCursorPagedList()
    {
        var items = new[] { 1, 2 };
        var list = new CountedCursorPagedList<int>(items, 50, "c1", "c2", true, true);

        var mapped = list.Map(x => x.ToString());

        mapped.ExactTotalCount.Should().Be(50);
        mapped.StartCursor.Should().Be("c1");
        mapped.EndCursor.Should().Be("c2");
        mapped.HasPreviousPage.Should().BeTrue();
        mapped.HasNextPage.Should().BeTrue();
        mapped.Should().BeEquivalentTo(["1", "2"]);
    }

    [Fact]
    public void Map_EmptyList_TransformsZeroItems_PreservesAllMetadata()
    {
        var list = new CountedCursorPagedList<int>(
            items: Array.Empty<int>(),
            totalCount: 0L,
            startCursor: null,
            endCursor: null,
            hasPreviousPage: false,
            hasNextPage: false);

        var mapped = list.Map(x => x.ToString());

        mapped.Should().BeEmpty();
        mapped.Count.Should().Be(0);
        mapped.ExactTotalCount.Should().Be(0L);
        mapped.TotalCount.Should().Be(0L);
        mapped.StartCursor.Should().BeNull();
        mapped.EndCursor.Should().BeNull();
        mapped.HasPreviousPage.Should().BeFalse();
        mapped.HasNextPage.Should().BeFalse();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Map_AsymmetricFlags_GuaranteesCorrectFlagPropagation(bool hasPrev, bool hasNext)
    {
        var list = new CountedCursorPagedList<int>(
            items: new[] { 1, 2 },
            totalCount: 100L,
            startCursor: "cur_start_1",
            endCursor: "cur_end_2",
            hasPreviousPage: hasPrev,
            hasNextPage: hasNext);

        var mapped = list.Map(x => x * 10);

        mapped.HasPreviousPage.Should().Be(hasPrev);
        mapped.HasNextPage.Should().Be(hasNext);
        mapped.ExactTotalCount.Should().Be(100L);
        mapped.StartCursor.Should().Be("cur_start_1");
        mapped.EndCursor.Should().Be("cur_end_2");
        mapped.Should().BeEquivalentTo(new[] { 10, 20 });
    }

    [Fact]
    public void Interfaces_ExplicitCasts_ReturnExactProperties()
    {
        var list = new CountedCursorPagedList<string>(
            items: new[] { "a" },
            totalCount: 42L,
            startCursor: "s",
            endCursor: "e",
            hasPreviousPage: true,
            hasNextPage: true);

        EricksonLopez.Pagination.Abstractions.ICountedCursorPagedList nonGenericCounted = list;
        EricksonLopez.Pagination.Abstractions.ICountedCursorPagedList<string> genericCounted = list;
        EricksonLopez.Pagination.Abstractions.ICursorPagedList cursorList = list;

        nonGenericCounted.ExactTotalCount.Should().Be(42L);
        nonGenericCounted.TotalCount.Should().Be(42L);
        genericCounted.ExactTotalCount.Should().Be(42L);
        cursorList.StartCursor.Should().Be("s");
        cursorList.EndCursor.Should().Be("e");
    }
}
