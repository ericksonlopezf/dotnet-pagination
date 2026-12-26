// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;

namespace EricksonLopez.Pagination.Abstractions;

/// <summary>
/// Defines a generic cursor-paginated list returned by keyset pagination queries.
/// </summary>
/// <remarks>
/// Covariance (<c>out T</c>) allows assigning an instance to a variable typed with a less-derived element type for reference types.
/// </remarks>
/// <typeparam name="T">The type of elements contained in the page.</typeparam>
public interface ICursorPagedList<out T> : IReadOnlyList<T>, ICursorPagedList
{
}
