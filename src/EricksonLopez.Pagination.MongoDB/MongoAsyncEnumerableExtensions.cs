// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using MongoDB.Driver;
using MongoDB.Driver.Linq;

namespace EricksonLopez.Pagination.MongoDB;

/// <summary>
/// Provides extension methods for MongoDB <see cref="IQueryable{T}"/> to stream paginated results asynchronously.
/// </summary>
public static class MongoAsyncEnumerableExtensions
{
    /// <summary>
    /// Returns an <see cref="IAsyncEnumerable{T}"/> that asynchronously streams entities for the requested page.
    /// </summary>
    /// <typeparam name="T">The entity type.</typeparam>
    /// <param name="source">The queryable source to paginate and stream.</param>
    /// <param name="parameters">The pagination parameters.</param>
    /// <param name="maxPageSize">An optional maximum allowed page size.</param>
    /// <returns>An <see cref="IAsyncEnumerable{T}"/> yielding items sequentially.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxPageSize"/> is less than 1, or the computed skip offset exceeds <see cref="int.MaxValue"/>.</exception>
    public static IAsyncEnumerable<T> ToPagedAsyncEnumerable<T>(
        this IQueryable<T> source,
        PaginationParameters parameters,
        int? maxPageSize = 1000)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (maxPageSize.HasValue && maxPageSize.Value < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPageSize), maxPageSize.Value, "maxPageSize must be greater than or equal to 1.");
        }

        var effectivePageSize = maxPageSize.HasValue ? Math.Min(parameters.PageSize, maxPageSize.Value) : parameters.PageSize;
        long skip = ((long)parameters.Page - 1L) * effectivePageSize;
        if (skip > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(parameters), "Page is too large, resulting in a skip offset that exceeds int.MaxValue. Strongly consider cursor pagination for deep offsets.");
        }
        int skipAmount = (int)skip;
        return ((IAsyncCursorSource<T>)source
            .Skip(skipAmount)
            .Take(effectivePageSize))
            .ToAsyncEnumerable();
    }

}


