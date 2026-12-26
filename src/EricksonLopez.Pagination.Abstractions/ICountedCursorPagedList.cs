// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;

namespace EricksonLopez.Pagination.Abstractions;

/// <summary>
/// Defines cursor-based pagination metadata with an explicit total count of elements.
/// </summary>
public interface ICountedCursorPagedList : ICursorPagedList
{
    /// <summary>Gets the non-nullable total item count across all pages computed at query execution time.</summary>
    long ExactTotalCount { get; }

    /// <summary>Gets the total item count across all pages, or <see langword="null"/> when inherited uncounted implementations omit totals.</summary>
    long? TotalCount { get; }
}
