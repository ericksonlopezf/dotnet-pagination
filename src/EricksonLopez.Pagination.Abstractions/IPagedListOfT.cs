// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;

namespace EricksonLopez.Pagination.Abstractions;

/// <summary>
/// Defines a generic paginated list with offset-based metadata.
/// </summary>
/// <remarks>
/// Covariance (<c>out T</c>) allows assigning an instance to a variable typed with a less-derived element type for reference types.
/// </remarks>
/// <typeparam name="T">The type of elements contained in the page.</typeparam>
public interface IPagedList<out T> : IReadOnlyList<T>, IPagedList
{
}
