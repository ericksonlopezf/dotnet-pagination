// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;

namespace EricksonLopez.Pagination.Abstractions;

/// <summary>
/// Defines cursor-based pagination metadata for a paginated result set.
/// </summary>
public interface ICursorPagedList
{
    /// <summary>Gets the encoded cursor token for the first item in the current page, or <see langword="null"/> when the page is empty.</summary>
    string? StartCursor { get; }

    /// <summary>Gets the encoded cursor token for the last item in the current page, or <see langword="null"/> when the page is empty.</summary>
    string? EndCursor { get; }

    /// <summary>Gets a value indicating whether there is a page before the current one.</summary>
    bool HasPreviousPage { get; }

    /// <summary>Gets a value indicating whether there is a page after the current one.</summary>
    bool HasNextPage { get; }
}
