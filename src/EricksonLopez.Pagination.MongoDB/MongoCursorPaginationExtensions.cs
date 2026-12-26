// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using MongoDB.Driver;
using MongoDB.Driver.Linq;

namespace EricksonLopez.Pagination.MongoDB;

/// <summary>
/// Provides extension methods for MongoDB <see cref="IQueryable{T}"/> to create cursor-paginated results.
/// </summary>
public static class MongoCursorPaginationExtensions
{
    /// <summary>
    /// Initializes a builder for N-column keyset pagination on a MongoDB <see cref="IQueryable{T}"/>.
    /// </summary>
    /// <typeparam name="T">The entity or document type.</typeparam>
    /// <param name="source">The MongoDB queryable source to paginate.</param>
    /// <param name="parameters">The cursor pagination parameters.</param>
    /// <param name="defaultPageSize">The fallback page size when not specified in parameters.</param>
    /// <param name="cursorEncoder">An optional custom cursor encoder.</param>
    /// <param name="acceptLegacyCursors">A value indicating whether to accept legacy v1 cursor formats. Defaults to <see langword="false"/> in v3.0.0.</param>
    /// <returns>A new <see cref="MongoKeysetBuilder{T}"/> instance.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="defaultPageSize"/> is less than 1.</exception>
    public static MongoKeysetBuilder<T> Keyset<T>(
        this IQueryable<T> source,
        CursorPaginationParameters parameters,
        int defaultPageSize = 10,
        ICursorEncoder? cursorEncoder = null,
        bool acceptLegacyCursors = false)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (defaultPageSize < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(defaultPageSize), defaultPageSize, "defaultPageSize must be greater than or equal to 1.");
        }

        return new MongoKeysetBuilder<T>(source, parameters, defaultPageSize, cursorEncoder, acceptLegacyCursors);
    }

    // Keyset / Cursor pagination (value-type keys: int, long, Guid, DateTimeOffset…)

    /// <summary>
    /// Materializes the query into an <see cref="ICursorPagedList{T}"/> using cursor pagination.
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
    /// <typeparam name="T">The entity type.</typeparam>
    /// <typeparam name="TKey">The type of the cursor key.</typeparam>
    /// <param name="source">The queryable source to paginate.</param>
    /// <param name="keySelector">An expression specifying the unique, indexed cursor key.</param>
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
    /// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxPageSize"/> is less than 1.</exception>
    /// <exception cref="InvalidOperationException">The queryable provider is not from MongoDB.Driver, or a cursor key value is null.</exception>
    /// <exception cref="InvalidPaginationCursorException">A cursor in <paramref name="parameters"/> is malformed, tampered, expired, or cannot be decoded to <typeparamref name="TKey"/>.</exception>
    [RequiresUnreferencedCode("This method uses reflection to decode cursor keys which is not compatible with AOT.")]
    public static async Task<ICursorPagedList<T>> ToCursorPagedListAsync<T, TKey>(
        this IQueryable<T> source,
        Expression<Func<T, TKey>> keySelector,
        CursorPaginationParameters parameters,
        EricksonLopez.Pagination.Abstractions.SortDirection direction = EricksonLopez.Pagination.Abstractions.SortDirection.Ascending,
        int defaultPageSize = 10,
        int? maxPageSize = null,
        ICursorEncoder? cursorEncoder = null,
        ICursorPagedListFactory? factory = null,
        ICursorDecoderRegistry? decoderRegistry = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);

        ArgumentNullException.ThrowIfNull(keySelector);

        if (maxPageSize.HasValue && maxPageSize.Value < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPageSize), maxPageSize.Value, "maxPageSize must be greater than or equal to 1.");
        }

        EnsureMongoProvider(source);

        var effectiveDecoderRegistry = DefaultMongoCursorDecoderRegistry.GetEffectiveRegistry(decoderRegistry);
        var (hasAfter, afterKey) = await MongoCursorFormatting
            .TryDecodeCursorAsync<TKey>(parameters.After, cursorEncoder, effectiveDecoderRegistry, cancellationToken)
            .ConfigureAwait(false);
        var (hasBefore, beforeKey) = await MongoCursorFormatting
            .TryDecodeCursorAsync<TKey>(parameters.Before, cursorEncoder, effectiveDecoderRegistry, cancellationToken)
            .ConfigureAwait(false);

        return await ExecuteCursorQueryAsync<T, TKey>(
            source, keySelector,
            hasAfter, afterKey!,
            hasBefore, beforeKey!,
            parameters, direction, defaultPageSize, maxPageSize, cursorEncoder, factory, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Materializes the query into a projected <see cref="ICursorPagedList{TProjection}"/> using cursor pagination.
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
    /// <typeparam name="TKey">The type of the cursor key.</typeparam>
    /// <typeparam name="TProjection">The projected result type.</typeparam>
    /// <param name="source">The queryable source to paginate.</param>
    /// <param name="keySelector">An expression specifying the unique, indexed cursor key.</param>
    /// <param name="projection">A projection expression applied inside the database.</param>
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
    /// The task result contains the projected cursor paged list.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/>, <paramref name="keySelector"/>, or <paramref name="projection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxPageSize"/> is less than 1.</exception>
    /// <exception cref="InvalidOperationException">The queryable provider is not from MongoDB.Driver, or a cursor key value is null.</exception>
    /// <exception cref="InvalidPaginationCursorException">A cursor in <paramref name="parameters"/> is malformed, tampered, expired, or cannot be decoded to <typeparamref name="TKey"/>.</exception>
    [RequiresUnreferencedCode("This method uses reflection to decode cursor keys which is not compatible with AOT.")]
    public static async Task<ICursorPagedList<TProjection>> ToCursorPagedListAsync<TDocument, TKey, TProjection>(
        this IQueryable<TDocument> source,
        Expression<Func<TDocument, TKey>> keySelector,
        Expression<Func<TDocument, TProjection>> projection,
        CursorPaginationParameters parameters,
        EricksonLopez.Pagination.Abstractions.SortDirection direction = EricksonLopez.Pagination.Abstractions.SortDirection.Ascending,
        int defaultPageSize = 10,
        int? maxPageSize = null,
        ICursorEncoder? cursorEncoder = null,
        ICursorPagedListFactory? factory = null,
        ICursorDecoderRegistry? decoderRegistry = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);

        ArgumentNullException.ThrowIfNull(keySelector);

        ArgumentNullException.ThrowIfNull(projection);

        if (maxPageSize.HasValue && maxPageSize.Value < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPageSize), maxPageSize.Value, "maxPageSize must be greater than or equal to 1.");
        }

        EnsureMongoProvider(source);

        var effectiveDecoderRegistry = DefaultMongoCursorDecoderRegistry.GetEffectiveRegistry(decoderRegistry);
        var (hasAfter, afterKey) = await MongoCursorFormatting
            .TryDecodeCursorAsync<TKey>(parameters.After, cursorEncoder, effectiveDecoderRegistry, cancellationToken)
            .ConfigureAwait(false);
        var (hasBefore, beforeKey) = await MongoCursorFormatting
            .TryDecodeCursorAsync<TKey>(parameters.Before, cursorEncoder, effectiveDecoderRegistry, cancellationToken)
            .ConfigureAwait(false);

        return await ExecuteProjectedCursorQueryAsync<TDocument, TKey, TProjection>(
            source, keySelector, projection,
            hasAfter, afterKey!,
            hasBefore, beforeKey!,
            parameters, direction, defaultPageSize, maxPageSize, cursorEncoder, factory, cancellationToken)
            .ConfigureAwait(false);
    }

    internal static void EnsureMongoProvider<T>(IQueryable<T> source)
    {
        var providerAssemblyName = source.Provider?.GetType().Assembly.GetName().Name;
        if (providerAssemblyName is null ||
            !providerAssemblyName.Contains("Mongo", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"ToCursorPagedListAsync (MongoDB) was called with a provider from assembly '{providerAssemblyName ?? "unknown"}'." +
                " This method only supports IQueryable sources from the MongoDB LINQ provider (MongoDB.Driver)." +
                " If you are using EF Core, use the EntityFrameworkCore extension methods instead.");
        }
    }

    // Core cursor execution (shared by struct + class overloads)

    private static async Task<ICursorPagedList<T>> ExecuteCursorQueryAsync<T, TKey>(
        IQueryable<T> source,
        Expression<Func<T, TKey>> keySelector,
        bool hasAfter, [AllowNull] TKey afterCursorValue,
        bool hasBefore, [AllowNull] TKey beforeCursorValue,
        CursorPaginationParameters parameters,
        EricksonLopez.Pagination.Abstractions.SortDirection direction,
        int defaultPageSize,
        int? maxPageSize,
        ICursorEncoder? cursorEncoder,
        ICursorPagedListFactory? factory,
        CancellationToken cancellationToken)
    {
        factory ??= DefaultPagedListFactory.Instance;
        var pageSize = maxPageSize.HasValue ? Math.Min(parameters.GetPageSize(defaultPageSize), maxPageSize.Value) : parameters.GetPageSize(defaultPageSize);
        var isBackward = !parameters.First.HasValue && (parameters.Last.HasValue || !string.IsNullOrEmpty(parameters.Before));
        var isAscending = direction == EricksonLopez.Pagination.Abstractions.SortDirection.Ascending;
        var encoder = cursorEncoder ?? HmacCursorEncoder.DevelopmentDefault;

        if (isBackward)
        {
            if (hasBefore)
            {
                var (parameter, property) = GetExpressionParts(keySelector);
                var cursorExpression = MongoCursorValueBox<TKey>.CreateExpression(beforeCursorValue);

                // isAscending backward -> WHERE key < cursor
                // descending backward -> WHERE key > cursor
                var predicate = isAscending
                    ? BuildComparisonPredicate<T, TKey>(parameter, property, cursorExpression, lessThan: true)
                    : BuildComparisonPredicate<T, TKey>(parameter, property, cursorExpression, lessThan: false);

                source = source.Where(predicate);
            }
            source = isAscending
                ? source.OrderByDescending(keySelector)
                : source.OrderBy(keySelector);
        }
        else
        {
            if (hasAfter)
            {
                var (parameter, property) = GetExpressionParts(keySelector);
                var cursorExpression = MongoCursorValueBox<TKey>.CreateExpression(afterCursorValue);

                // isAscending forward -> WHERE key > cursor
                // descending forward -> WHERE key < cursor
                var predicate = isAscending
                    ? BuildComparisonPredicate<T, TKey>(parameter, property, cursorExpression, lessThan: false)
                    : BuildComparisonPredicate<T, TKey>(parameter, property, cursorExpression, lessThan: true);

                source = source.Where(predicate);
            }

            source = isAscending
                ? source.OrderBy(keySelector)
                : source.OrderByDescending(keySelector);
        }

        int probeTake = pageSize < int.MaxValue ? pageSize + 1 : int.MaxValue;
        var items = await source.Take(probeTake).ToListAsync(cancellationToken).ConfigureAwait(false);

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

        string? startCursor = null;
        string? endCursor = null;

        if (items.Count > 0)
        {
            var firstKeyValue = compiledKey(items[0]);
            if (firstKeyValue is null)
            {
                throw new InvalidOperationException(
                    $"The cursor key selector returned null for the first item in the page. " +
                    $"Cursor key columns must be non-null. " +
                    $"Key type: {typeof(TKey).Name}. " +
                    "If the column is nullable, filter out null values before calling ToCursorPagedListAsync.");
            }
            startCursor = encoder.Encode(MongoCursorFormatting.FormatCursorValue(firstKeyValue));

            var lastKeyValue = compiledKey(items[^1]);
            if (lastKeyValue is null)
            {
                throw new InvalidOperationException(
                    $"The cursor key selector returned null for the last item in the page. " +
                    $"Cursor key columns must be non-null. " +
                    $"Key type: {typeof(TKey).Name}. " +
                    "If the column is nullable, filter out null values before calling ToCursorPagedListAsync.");
            }
            endCursor = encoder.Encode(MongoCursorFormatting.FormatCursorValue(lastKeyValue));
        }

        var hasPreviousPage = isBackward ? hasMore : hasAfter;
        var hasNextPage = isBackward ? hasBefore : hasMore;

        return factory.CreateCursorPagedList(items, null, startCursor, endCursor, hasPreviousPage, hasNextPage);
    }

    /// <summary>
    /// Builds a WHERE predicate expression that works for both value types (int, Guid…)
    /// and reference types (string) in LINQ-to-MongoDB.
    /// </summary>
    private static Expression<Func<T, bool>> BuildComparisonPredicate<T, TKey>(
        ParameterExpression parameter,
        Expression property,
        Expression cursorExpression,
        bool lessThan)
    {
        Expression comparison;

        var keyType = typeof(TKey);

        if (keyType.IsValueType)
        {
            comparison = lessThan
                ? Expression.LessThan(property, cursorExpression)
                : Expression.GreaterThan(property, cursorExpression);
        }
        else if (typeof(IComparable<TKey>).IsAssignableFrom(keyType))
        {
            var compareToMethod = typeof(IComparable<TKey>).GetMethod("CompareTo")!;
            var compareToCall = Expression.Call(property, compareToMethod, cursorExpression);
            var zero = Expression.Constant(0);
            comparison = lessThan
                ? Expression.LessThan(compareToCall, zero)
                : Expression.GreaterThan(compareToCall, zero);
        }
        else
        {
            throw new InvalidOperationException(
                $"Cannot build a keyset cursor comparison for type '{keyType.Name}'. " +
                $"The type does not define 'CompareTo({keyType.Name})'. " +
                "Cursor key types must implement IComparable<T>.");
        }

        return Expression.Lambda<Func<T, bool>>(comparison, parameter);
    }

    private static (ParameterExpression Parameter, Expression Body) GetExpressionParts<T, TKey>(
        Expression<Func<T, TKey>> keySelector)
    {
        return (keySelector.Parameters[0], keySelector.Body);
    }

    private static async Task<ICursorPagedList<TProjection>> ExecuteProjectedCursorQueryAsync<TDocument, TKey, TProjection>(
        IQueryable<TDocument> source,
        Expression<Func<TDocument, TKey>> keySelector,
        Expression<Func<TDocument, TProjection>> projection,
        bool hasAfter, TKey afterCursorValue,
        bool hasBefore, TKey beforeCursorValue,
        CursorPaginationParameters parameters,
        EricksonLopez.Pagination.Abstractions.SortDirection direction,
        int defaultPageSize,
        int? maxPageSize,
        ICursorEncoder? cursorEncoder,
        ICursorPagedListFactory? factory,
        CancellationToken cancellationToken)
    {
        var pageSize = maxPageSize.HasValue ? Math.Min(parameters.GetPageSize(defaultPageSize), maxPageSize.Value) : parameters.GetPageSize(defaultPageSize);
        var isBackward = !parameters.First.HasValue && (parameters.Last.HasValue || !string.IsNullOrEmpty(parameters.Before));
        var isAscending = direction == EricksonLopez.Pagination.Abstractions.SortDirection.Ascending;
        var encoder = cursorEncoder ?? HmacCursorEncoder.DevelopmentDefault;
        factory ??= DefaultPagedListFactory.Instance;

        if (isBackward)
        {
            if (hasBefore)
            {
                var (parameter, property) = GetExpressionParts(keySelector);
                var cursorExpression = MongoCursorValueBox<TKey>.CreateExpression(beforeCursorValue);
                var predicate = isAscending
                    ? BuildComparisonPredicate<TDocument, TKey>(parameter, property, cursorExpression, lessThan: true)
                    : BuildComparisonPredicate<TDocument, TKey>(parameter, property, cursorExpression, lessThan: false);
                source = source.Where(predicate);
            }
            source = isAscending ? source.OrderByDescending(keySelector) : source.OrderBy(keySelector);
        }
        else
        {
            if (hasAfter)
            {
                var (parameter, property) = GetExpressionParts(keySelector);
                var cursorExpression = MongoCursorValueBox<TKey>.CreateExpression(afterCursorValue);
                var predicate = isAscending
                    ? BuildComparisonPredicate<TDocument, TKey>(parameter, property, cursorExpression, lessThan: false)
                    : BuildComparisonPredicate<TDocument, TKey>(parameter, property, cursorExpression, lessThan: true);
                source = source.Where(predicate);
            }
            source = isAscending ? source.OrderBy(keySelector) : source.OrderByDescending(keySelector);
        }

        var param = keySelector.Parameters[0];
        var newType = typeof(KeysetMongoProjection<TProjection, TKey>);
        var newExpr = Expression.New(newType);

        var bindings = new List<MemberBinding>();
        var itemProp = newType.GetProperty("Item")!;
        var rewrittenProjection = new MongoParameterReplacer(projection.Parameters[0], param).Visit(projection.Body);
        bindings.Add(Expression.Bind(itemProp, rewrittenProjection));

        var keyProp = newType.GetProperty("Key")!;
        bindings.Add(Expression.Bind(keyProp, keySelector.Body));

        var memberInit = Expression.MemberInit(newExpr, bindings);
        var selectLambda = Expression.Lambda<Func<TDocument, KeysetMongoProjection<TProjection, TKey>>>(memberInit, param);

        var projectedSource = source.Select(selectLambda);
        int probeTake = pageSize < int.MaxValue ? pageSize + 1 : int.MaxValue;
        var rawItems = await projectedSource.Take(probeTake).ToListAsync(cancellationToken).ConfigureAwait(false);

        var hasMore = rawItems.Count > pageSize;
        if (hasMore) rawItems.RemoveAt(rawItems.Count - 1);
        if (isBackward) rawItems.Reverse();

        string? startCursor = null;
        string? endCursor = null;

        if (rawItems.Count > 0)
        {
            var firstKeyValue = rawItems[0].Key;
            if (firstKeyValue is null) throw new InvalidOperationException("Cursor key cannot be null.");
            startCursor = encoder.Encode(MongoCursorFormatting.FormatCursorValue(firstKeyValue));

            var lastKeyValue = rawItems[^1].Key;
            if (lastKeyValue is null) throw new InvalidOperationException("Cursor key cannot be null.");
            endCursor = encoder.Encode(MongoCursorFormatting.FormatCursorValue(lastKeyValue));
        }

        var hasPreviousPage = isBackward ? hasMore : hasAfter;
        var hasNextPage = isBackward ? hasBefore : hasMore;

        var results = new TProjection[rawItems.Count];
        for (int i = 0; i < rawItems.Count; i++) results[i] = rawItems[i].Item;

        return factory.CreateCursorPagedList(results, null, startCursor, endCursor, hasPreviousPage, hasNextPage);
    }
}













