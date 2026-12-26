// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination.LinqToDB;

/// <summary>
/// Provides extension methods for streaming keyset-paginated LinqToDB queries using <see cref="IAsyncEnumerable{T}"/>.
/// </summary>
public static class KeysetStreamingLinqToDBExtensions
{
    /// <summary>
    /// Streams all records matching the query using single-column keyset pagination with on-demand batch fetching.
    /// </summary>
    /// <typeparam name="T">The entity type.</typeparam>
    /// <typeparam name="TKey">The cursor key type.</typeparam>
    /// <param name="source">The source queryable to stream from.</param>
    /// <param name="keySelector">An expression selecting the cursor key column.</param>
    /// <param name="direction">The sorting direction.</param>
    /// <param name="batchSize">The number of items to fetch per database query.</param>
    /// <param name="cursorEncoder">An optional cursor encoder.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>An <see cref="IAsyncEnumerable{T}"/> yielding entities sequentially.</returns>
    /// <remarks>
    /// Requires runtime reflection to decode cursor keys and is incompatible with trimming and Native AOT. For AOT scenarios, execute keyset pagination using explicit queries.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="batchSize"/> is less than or equal to zero.</exception>
    [RequiresUnreferencedCode("This method uses reflection to decode cursor keys which is not compatible with AOT.")]
    public static IAsyncEnumerable<T> AsKeysetStreamAsync<T, TKey>(
        this IQueryable<T> source,
        Expression<Func<T, TKey>> keySelector,
        SortDirection direction = SortDirection.Ascending,
        int batchSize = 1000,
        ICursorEncoder? cursorEncoder = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(keySelector);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

        var builder = source.Keyset(new CursorPaginationParameters(), batchSize, cursorEncoder);
        var configuredBuilder = direction == SortDirection.Ascending
            ? builder.Ascending(keySelector)
            : builder.Descending(keySelector);

        return configuredBuilder.StreamBatchesAsync(batchSize, cancellationToken);
    }
}
