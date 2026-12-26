// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using MongoDB.Driver;

namespace EricksonLopez.Pagination.MongoDB;

/// <summary>
/// Provides extension methods for MongoDB <see cref="IFindFluent{TDocument, TProjection}"/> to execute paginated queries.
/// </summary>
public static class FindFluentPaginationExtensions
{
    /// <summary>
    /// Materializes the find operation into an <see cref="IPagedList{TProjection}"/> using offset pagination.
    /// </summary>
    /// <typeparam name="TDocument">The document type.</typeparam>
    /// <typeparam name="TProjection">The projected result or document type.</typeparam>
    /// <param name="find">The fluent find operation.</param>
    /// <param name="parameters">The pagination parameters defining page number and page size.</param>
    /// <param name="countTotal">A value indicating whether to compute the total record count.</param>
    /// <param name="defaultPageSize">The fallback page size when none is specified.</param>
    /// <param name="maxPageSize">An optional maximum allowed page size.</param>
    /// <param name="factory">An optional factory used to instantiate the paged list.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>
    /// A task representing the asynchronous operation.
    /// The task result contains the paged list.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="find"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxPageSize"/> is less than 1, or the computed skip offset exceeds <see cref="int.MaxValue"/>.</exception>
    public static async Task<IPagedList<TProjection>> ToPagedListAsync<TDocument, TProjection>(
        this IFindFluent<TDocument, TProjection> find,
        PaginationParameters parameters,
        bool countTotal = true,
        int defaultPageSize = 10,
        int? maxPageSize = 1000,
        IPagedListFactory? factory = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(find);

        if (maxPageSize.HasValue && maxPageSize.Value < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPageSize), maxPageSize.Value, "maxPageSize must be greater than or equal to 1.");
        }

        factory ??= DefaultPagedListFactory.Instance;

        int pageSize = parameters.PageSize;
        if (maxPageSize.HasValue && pageSize > maxPageSize.Value)
        {
            pageSize = maxPageSize.Value;
        }

        long? totalCount = null;
        if (countTotal)
        {
            totalCount = await find.CountDocumentsAsync(cancellationToken).ConfigureAwait(false);
            if (totalCount == 0)
            {
                return factory.CreatePagedList<TProjection>([], 0, parameters.Page, pageSize, false);
            }
        }

        bool hasNextPage = false;
        List<TProjection> items;

        long longSkip = ((long)parameters.Page - 1L) * pageSize;
        if (longSkip > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(parameters), "Page is too large, resulting in a skip offset that exceeds int.MaxValue. Strongly consider cursor pagination for deep offsets.");
        }
        int skip = (int)longSkip;

        if (countTotal)
        {
            items = await find
                .Skip(skip)
                .Limit(pageSize)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            int probeLimit = pageSize + 1;
            items = await find
                .Skip(skip)
                .Limit(probeLimit)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (items.Count > pageSize)
            {
                hasNextPage = true;
                items.RemoveAt(items.Count - 1);
            }
        }

        return factory.CreatePagedList(items, totalCount, parameters.Page, pageSize, hasNextPage);
    }

    /// <summary>
    /// Materializes the find operation into an <see cref="ICursorPagedList{TDocument}"/> using cursor pagination.
    /// </summary>
    /// <remarks>
    /// <para>
    /// MongoDB BSON stores <see cref="DateTime"/> and <see cref="DateTimeOffset"/> values with millisecond precision
    /// (truncating sub-millisecond ticks). Ensure cursor key timestamps do not rely on sub-millisecond ordering.
    /// </para>
    /// <para>
    /// Requires runtime reflection to decode cursor keys and is incompatible with trimming and Native AOT. Use an AOT-registered <see cref="ICursorDecoderRegistry"/> when resolving cursor types explicitly.
    /// </para>
    /// </remarks>
    /// <typeparam name="TDocument">The document type.</typeparam>
    /// <typeparam name="TKey">The cursor key type.</typeparam>
    /// <param name="find">The fluent find operation.</param>
    /// <param name="keySelector">An expression specifying the cursor column on <typeparamref name="TDocument"/>.</param>
    /// <param name="parameters">The cursor pagination parameters.</param>
    /// <param name="direction">The sort direction for the cursor column.</param>
    /// <param name="defaultPageSize">The fallback page size when none is specified.</param>
    /// <param name="maxPageSize">An optional maximum allowed page size.</param>
    /// <param name="cursorEncoder">An optional cursor encoder.</param>
    /// <param name="factory">An optional factory used to instantiate the cursor paged list.</param>
    /// <param name="decoderRegistry">An optional cursor decoder registry.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>
    /// A task representing the asynchronous operation.
    /// The task result contains the cursor paged list.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="find"/> or <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxPageSize"/> is less than 1.</exception>
    /// <exception cref="InvalidPaginationCursorException">A cursor in <paramref name="parameters"/> is malformed, tampered, expired, or cannot be decoded to <typeparamref name="TKey"/>.</exception>
    [RequiresUnreferencedCode("This method uses reflection to decode cursor keys which is not compatible with AOT.")]
    public static async Task<ICursorPagedList<TDocument>> ToCursorPagedListAsync<TDocument, TKey>(
        this IFindFluent<TDocument, TDocument> find,
        Expression<Func<TDocument, TKey>> keySelector,
        CursorPaginationParameters parameters,
        EricksonLopez.Pagination.Abstractions.SortDirection direction = EricksonLopez.Pagination.Abstractions.SortDirection.Ascending,
        int defaultPageSize = 10,
        int? maxPageSize = null,
        ICursorEncoder? cursorEncoder = null,
        ICursorPagedListFactory? factory = null,
        ICursorDecoderRegistry? decoderRegistry = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(find);

        ArgumentNullException.ThrowIfNull(keySelector);

        if (maxPageSize.HasValue && maxPageSize.Value < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPageSize), maxPageSize.Value, "maxPageSize must be greater than or equal to 1.");
        }

        var effectiveDecoderRegistry = DefaultMongoCursorDecoderRegistry.GetEffectiveRegistry(decoderRegistry);
        var (hasAfter, afterKey) = await MongoCursorFormatting
            .TryDecodeCursorAsync<TKey>(parameters.After, cursorEncoder, effectiveDecoderRegistry, cancellationToken)
            .ConfigureAwait(false);
        var (hasBefore, beforeKey) = await MongoCursorFormatting
            .TryDecodeCursorAsync<TKey>(parameters.Before, cursorEncoder, effectiveDecoderRegistry, cancellationToken)
            .ConfigureAwait(false);

        return await ExecuteCursorQueryAsync(
            find, keySelector,
            hasAfter ? (object?)afterKey : null,
            hasBefore ? (object?)beforeKey : null,
            parameters, direction, defaultPageSize, maxPageSize, cursorEncoder, factory, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<ICursorPagedList<TDocument>> ExecuteCursorQueryAsync<TDocument, TKey>(
        IFindFluent<TDocument, TDocument> find,
        Expression<Func<TDocument, TKey>> keySelector,
        object? afterCursorValue,
        object? beforeCursorValue,
        CursorPaginationParameters parameters,
        EricksonLopez.Pagination.Abstractions.SortDirection direction,
        int defaultPageSize,
        int? maxPageSize,
        ICursorEncoder? cursorEncoder,
        ICursorPagedListFactory? factory,
        CancellationToken cancellationToken)
    {
        factory ??= DefaultPagedListFactory.Instance;
        int pageSize = maxPageSize.HasValue ? Math.Min(parameters.GetPageSize(defaultPageSize), maxPageSize.Value) : parameters.GetPageSize(defaultPageSize);
        var isBackward = !parameters.First.HasValue && (parameters.Last.HasValue || !string.IsNullOrEmpty(parameters.Before));
        var isAscending = direction == EricksonLopez.Pagination.Abstractions.SortDirection.Ascending;

        var builder = Builders<TDocument>.Filter;
        var sortBuilder = Builders<TDocument>.Sort;
        FieldDefinition<TDocument> fieldDef = new ExpressionFieldDefinition<TDocument, TKey>(keySelector);
        if (isBackward)
        {
            if (beforeCursorValue != null)
            {
                var cmp = isAscending ? builder.Lt(keySelector, (TKey)beforeCursorValue) : builder.Gt(keySelector, (TKey)beforeCursorValue);
                find.Filter &= cmp;
            }
            find = isAscending ? find.Sort(sortBuilder.Descending(fieldDef)) : find.Sort(sortBuilder.Ascending(fieldDef));
        }
        else
        {
            if (afterCursorValue != null)
            {
                var cmp = isAscending ? builder.Gt(keySelector, (TKey)afterCursorValue) : builder.Lt(keySelector, (TKey)afterCursorValue);
                find.Filter &= cmp;
            }
            find = isAscending ? find.Sort(sortBuilder.Ascending(fieldDef)) : find.Sort(sortBuilder.Descending(fieldDef));
        }

        // Fetch one extra to determine HasNextPage / HasPreviousPage
        int probeLimit = pageSize < int.MaxValue ? pageSize + 1 : int.MaxValue;
        find = find.Limit(probeLimit);

        var items = await find.ToListAsync(cancellationToken).ConfigureAwait(false);

        var hasMore = items.Count > pageSize;
        if (hasMore)
        {
            items.RemoveAt(items.Count - 1);
        }

        if (isBackward)
        {
            items.Reverse();
        }

        var compiledKey = PaginationExpressionCache.GetOrCompile(keySelector);
        var encoder = cursorEncoder ?? HmacCursorEncoder.DevelopmentDefault;

        string? startCursor = null;
        string? endCursor = null;

        if (items.Count > 0)
        {
            var firstKeyValue = compiledKey(items[0]);
            if (firstKeyValue is not null)
            {
                startCursor = encoder.Encode(MongoCursorFormatting.FormatCursorValue(firstKeyValue));
            }

            var lastKeyValue = compiledKey(items[^1]);
            if (lastKeyValue is not null)
            {
                endCursor = encoder.Encode(MongoCursorFormatting.FormatCursorValue(lastKeyValue));
            }
        }

        var hasPreviousPage = isBackward ? hasMore : afterCursorValue != null;
        var hasNextPage = isBackward ? beforeCursorValue != null : hasMore;

        return factory.CreateCursorPagedList(items, null, startCursor, endCursor, hasPreviousPage, hasNextPage);
    }
}






