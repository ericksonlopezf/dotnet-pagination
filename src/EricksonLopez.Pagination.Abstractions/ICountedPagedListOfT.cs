// Copyright © Erickson Lopez. MIT License.
using System.Collections.Generic;

namespace EricksonLopez.Pagination.Abstractions;

/// <summary>
/// Defines a generic paginated list with total count metadata.
/// </summary>
/// <typeparam name="T">The type of elements contained in the page.</typeparam>
public interface ICountedPagedList<out T> : IPagedList<T>, ICountedPagedList
{
}
