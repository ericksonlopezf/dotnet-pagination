// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;

namespace EricksonLopez.Pagination.Abstractions;

/// <summary>
/// Defines a cursor-paginated list with an explicit total count of elements.
/// </summary>
/// <typeparam name="T">The type of elements contained in the page.</typeparam>
public interface ICountedCursorPagedList<out T> : ICursorPagedList<T>, ICountedCursorPagedList
{
}
