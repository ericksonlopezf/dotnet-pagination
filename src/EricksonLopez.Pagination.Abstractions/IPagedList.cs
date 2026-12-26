// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;

namespace EricksonLopez.Pagination.Abstractions;

/// <summary>
/// Defines offset-based metadata for a paginated list.
/// </summary>
public interface IPagedList
{
    /// <summary>Gets the total number of items across all pages, or <see langword="null"/> if not computed.</summary>
    long? TotalCount { get; }

    /// <summary>
    /// Gets the current page number (1-indexed).
    /// </summary>
    int Page { get; }

    /// <summary>Gets the configured maximum item capacity for this page (&gt;= 1).</summary>
    int PageSize { get; }

    /// <summary>Gets the total number of pages, or <see langword="null"/> if the total count is not computed.</summary>
    long? TotalPages { get; }

    /// <summary>Gets a value indicating whether there is a page before the current one.</summary>
    bool HasPreviousPage { get; }

    /// <summary>Gets a value indicating whether there is a page after the current one.</summary>
    bool HasNextPage { get; }
}
