// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections;
using System.Collections.Generic;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Xunit;

namespace EricksonLopez.Pagination.Tests;

public class MappedPagedListTests
{
    [Fact]
    public void Indexer_EvaluatesSelectorOnDemand_AndRethrowsExceptions()
    {
        var count = 0;
        var parameters = PaginationParameters.Create(1, 10);
        var source = PagedList<int>.WithCount(new[] { 100, 200 }, parameters, 2);
        var mapped = source.LazyMap(x =>
        {
            count++;
            return x + count;
        });

        // Act & Assert: first access
        mapped[0].Should().Be(101); // 100 + 1
        count.Should().Be(1);

        // Act & Assert: second access re-evaluates
        mapped[0].Should().Be(102); // 100 + 2
        count.Should().Be(2);

        // Act & Assert: second element
        mapped[1].Should().Be(203); // 200 + 3
        count.Should().Be(3);
    }

    [Fact]
    public void GetEnumerator_EmptySource_YieldsZeroElements()
    {
        var parameters = PaginationParameters.Create(1, 10);
        var source = PagedList<string>.WithCount(Array.Empty<string>(), parameters, 0);
        var mapped = source.LazyMap(x => x.ToUpperInvariant());

        var items = new List<string>();
        foreach (var item in mapped)
        {
            items.Add(item);
        }

        items.Should().BeEmpty();
        mapped.Count.Should().Be(0);

        // Also test non-generic IEnumerable.GetEnumerator()
        var nonGenericEnumerator = ((IEnumerable)mapped).GetEnumerator();
        nonGenericEnumerator.MoveNext().Should().BeFalse();
    }

    [Fact]
    public void DelegatedProperties_NullableTotalCountAndTotalPages_ReflectSource()
    {
        // Arrange WithoutCount
        var parameters = PaginationParameters.Create(2, 5);
        var uncounted = PagedList<int>.WithoutCount(new[] { 1, 2, 3 }, parameters, hasNextPage: true);
        var mappedUncounted = uncounted.LazyMap(x => x * 2);

        // Assert WithoutCount
        mappedUncounted.TotalCount.Should().BeNull();
        mappedUncounted.TotalPages.Should().BeNull();
        mappedUncounted.Page.Should().Be(2);
        mappedUncounted.PageSize.Should().Be(5);
        mappedUncounted.HasPreviousPage.Should().BeTrue();
        mappedUncounted.HasNextPage.Should().BeTrue();

        // Arrange WithCount
        var counted = PagedList<int>.WithCount(new[] { 1, 2, 3 }, parameters, totalCount: 23);
        var mappedCounted = counted.LazyMap(x => x * 2);

        // Assert WithCount
        mappedCounted.TotalCount.Should().Be(23L);
        mappedCounted.TotalPages.Should().Be(5L); // (23 - 1) / 5 + 1 = 5
    }
}
