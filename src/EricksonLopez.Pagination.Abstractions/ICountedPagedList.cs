// Copyright © Erickson Lopez. MIT License.
using System.Collections.Generic;

namespace EricksonLopez.Pagination.Abstractions;

/// <summary>
/// Defines offset-based pagination metadata with total count information.
/// </summary>
public interface ICountedPagedList : IPagedList
{
    /// <summary>
    /// Gets the guaranteed non-null total number of matching items across all pages.
    /// </summary>
    new long TotalCount { get; }

    /// <summary>Gets the guaranteed non-null total number of matching items across all pages, mirroring <see cref="TotalCount"/>.</summary>
    long ExactTotalCount { get; }
}
