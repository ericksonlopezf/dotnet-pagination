// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Internal;
using LinqToDB;

namespace EricksonLopez.Pagination.LinqToDB;

/// <summary>
/// Provides extension methods for LinqToDB <see cref="IQueryable{T}"/> to create cursor-paginated and projected results.
/// </summary>

public static class QueryableCursorProjectionExtensions
{
    /// <summary>
    /// Materializes the query into a projected <see cref="ICursorPagedList{TResult}"/> using keyset pagination.
    /// </summary>
    /// <typeparam name="T">The entity type stored in the database.</typeparam>
    /// <typeparam name="TResult">The projected result type.</typeparam>
    /// <typeparam name="TKey">The type of the cursor key.</typeparam>
    /// <param name="source">The queryable source.</param>
    /// <param name="selector">A server-side projection expression from <typeparamref name="T"/> to <typeparamref name="TResult"/>.</param>
    /// <param name="keySelector">An expression specifying the cursor column on <typeparamref name="T"/>.</param>
    /// <param name="resultKeySelector">A delegate extracting the cursor key from a projected <typeparamref name="TResult"/> item.</param>
    /// <param name="parameters">The cursor pagination parameters.</param>
    /// <param name="direction">The sort direction for the keyset column.</param>
    /// <param name="defaultPageSize">The fallback page size when none is specified.</param>
    /// <param name="maxPageSize">An optional maximum allowed page size.</param>
    /// <param name="cursorEncoder">An optional cursor encoder.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <param name="options">Optional pagination configuration options.</param>
    /// <returns>
    /// A task representing the asynchronous operation.
    /// The task result contains the cursor paged list.
    /// </returns>
    /// <exception cref="InvalidPaginationCursorException">The cursor in <paramref name="parameters"/> is malformed or cannot be converted to <typeparamref name="TKey"/>.</exception>
    public static async Task<ICursorPagedList<TResult>> ToCursorPagedListAsync<T, TResult, TKey>(
        this IQueryable<T> source,
        Expression<Func<T, TResult>> selector,
        Expression<Func<T, TKey>> keySelector,
        Func<TResult, TKey> resultKeySelector,
        CursorPaginationParameters parameters,
        SortDirection direction = SortDirection.Ascending,
        int defaultPageSize = 10,
        int? maxPageSize = null,
        ICursorEncoder? cursorEncoder = null,
        CancellationToken cancellationToken = default,
        IPaginationOptions? options = null)
    {
        var actualMaxPageSize = maxPageSize ?? options?.MaxPageSize ?? PaginationSettings.MaxPageSize;
        var encoder = cursorEncoder ?? HmacCursorEncoder.DevelopmentDefault;

        var (hasAfter, afterKey) = await TryDecodeCursorAsync<TKey>(
            parameters.After, encoder, options?.CursorDecoderRegistry, cancellationToken).ConfigureAwait(false);
        var (hasBefore, beforeKey) = await TryDecodeCursorAsync<TKey>(
            parameters.Before, encoder, options?.CursorDecoderRegistry, cancellationToken).ConfigureAwait(false);

        return await ExecuteCursorProjectedQueryAsync(
            source, selector, keySelector, resultKeySelector,
            hasAfter ? (object?)afterKey : null,
            hasBefore ? (object?)beforeKey : null,
            parameters, direction, defaultPageSize, actualMaxPageSize, encoder, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<(bool HasValue, TKey? Value)> TryDecodeCursorAsync<TKey>(
        string? rawCursor,
        ICursorEncoder encoder,
        ICursorDecoderRegistry? decoderRegistry,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(rawCursor))
        {
            return (false, default);
        }

        string? decoded;
        try
        {
            decoded = await encoder.DecodeAsync(rawCursor, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidPaginationCursorException)
        {
            throw;
        }
        catch (Exception ex) when (ex is FormatException || ex is InvalidOperationException || ex is ArgumentException)
        {
            throw new InvalidPaginationCursorException("Invalid cursor.", rawCursor, ex);
        }

        if (decoded is null)
        {
            return (false, default);
        }

        if (decoderRegistry?.TryGetDecoder<TKey>(out var registeredDecoder) == true && registeredDecoder != null)
        {
            return (true, registeredDecoder(decoded));
        }

        if (ValueCoercer.TryCoerce(decoded, typeof(TKey), out var coercedObj))
        {
            return (true, (TKey)coercedObj);
        }
        throw new InvalidPaginationCursorException(
            $"Could not convert cursor value '{decoded}' to {typeof(TKey).Name}.", rawCursor);
    }

    private static async Task<ICursorPagedList<TResult>> ExecuteCursorProjectedQueryAsync<T, TResult, TKey>(
        IQueryable<T> source,
        Expression<Func<T, TResult>> selector,
        Expression<Func<T, TKey>> keySelector,
        Func<TResult, TKey> resultKeySelector,
        object? afterCursorValue,
        object? beforeCursorValue,
        CursorPaginationParameters parameters,
        SortDirection direction,
        int defaultPageSize,
        int maxPageSize,
        ICursorEncoder encoder,
        CancellationToken cancellationToken)
    {
        var pageSize = Math.Min(parameters.GetPageSize(defaultPageSize), maxPageSize);
        var isBackward = !parameters.First.HasValue && (parameters.Last.HasValue || !string.IsNullOrEmpty(parameters.Before));
        var isAscending = direction == SortDirection.Ascending;

        if (isBackward)
        {
            if (beforeCursorValue is not null)
            {
                var (parameter, property) = GetExpressionParts(keySelector);
                var cursorParam = CreateClosureExpression((TKey)beforeCursorValue);
                var predicate = isAscending
                    ? BuildComparisonPredicate<T, TKey>(parameter, property, cursorParam, lessThan: true)
                    : BuildComparisonPredicate<T, TKey>(parameter, property, cursorParam, lessThan: false);
                source = source.Where(predicate);
            }
            source = isAscending ? source.OrderByDescending(keySelector) : source.OrderBy(keySelector);
        }
        else
        {
            if (afterCursorValue is not null)
            {
                var (parameter, property) = GetExpressionParts(keySelector);
                var cursorParam = CreateClosureExpression((TKey)afterCursorValue);
                var predicate = isAscending
                    ? BuildComparisonPredicate<T, TKey>(parameter, property, cursorParam, lessThan: false)
                    : BuildComparisonPredicate<T, TKey>(parameter, property, cursorParam, lessThan: true);
                source = source.Where(predicate);
            }
            source = isAscending ? source.OrderBy(keySelector) : source.OrderByDescending(keySelector);
        }

        var projectedQuery = source.Select(selector);
        var takeCount = pageSize == int.MaxValue ? int.MaxValue : pageSize + 1;
        var items = await projectedQuery.Take(takeCount).ToListAsync(cancellationToken).ConfigureAwait(false);

        var hasMore = items.Count > pageSize;
        if (hasMore)
        {
            items.RemoveAt(items.Count - 1);
        }

        if (isBackward)
        {
            items.Reverse();
        }

        string? startCursor = null;
        string? endCursor = null;

        if (items.Count > 0)
        {
            var firstKeyValue = resultKeySelector(items[0]);
            startCursor = encoder.Encode(FormatCursorKey(firstKeyValue));

            var lastKeyValue = resultKeySelector(items[^1]);
            endCursor = encoder.Encode(FormatCursorKey(lastKeyValue));
        }

        var hasPreviousPage = isBackward ? hasMore : afterCursorValue is not null;
        var hasNextPage = isBackward ? beforeCursorValue is not null : hasMore;

        return CursorPagedList<TResult>.Create(items, startCursor, endCursor, hasPreviousPage, hasNextPage);
    }

    private static string FormatCursorKey<TKey>(TKey key) => key switch
    {
        DateTime dt => dt.ToString("O", CultureInfo.InvariantCulture),
        DateTimeOffset dto => dto.ToString("O", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => key?.ToString() ?? string.Empty
    };

    private sealed class ClosureBox<TValue>
    {
        public readonly TValue Value;
        public ClosureBox(TValue value) => Value = value;
    }

    private static MemberExpression CreateClosureExpression<TValue>(TValue value)
    {
        var box = new ClosureBox<TValue>(value);
        return Expression.Field(
            Expression.Constant(box),
            typeof(ClosureBox<TValue>).GetField(nameof(ClosureBox<TValue>.Value))!);
    }

    private static (ParameterExpression Parameter, Expression Body) GetExpressionParts<T, TKey>(
        Expression<Func<T, TKey>> keySelector)
    {
        return (keySelector.Parameters[0], keySelector.Body);
    }

    private static Expression<Func<T, bool>> BuildComparisonPredicate<T, TKey>(
        ParameterExpression parameter,
        Expression property,
        Expression cursorValueExpression,
        bool lessThan)
    {
        Expression comparison;
        var keyType = typeof(TKey);

        if (keyType.IsValueType)
        {
            try
            {
                comparison = lessThan
                    ? Expression.LessThan(property, cursorValueExpression)
                    : Expression.GreaterThan(property, cursorValueExpression);
            }
            catch (InvalidOperationException)
            {
                if (typeof(IComparable<TKey>).IsAssignableFrom(keyType))
                {
                    var compareToMethod = typeof(IComparable<TKey>).GetMethod("CompareTo");
                    var compareToCall = Expression.Call(property, compareToMethod!, cursorValueExpression);
                    var zero = Expression.Constant(0);
                    comparison = lessThan
                        ? Expression.LessThan(compareToCall, zero)
                        : Expression.GreaterThan(compareToCall, zero);
                }
                else
                {
                    throw;
                }
            }
        }
        else
        {
            if (typeof(IComparable<TKey>).IsAssignableFrom(keyType))
            {
                var compareToMethod = typeof(IComparable<TKey>).GetMethod("CompareTo");
                var compareToCall = Expression.Call(property, compareToMethod!, cursorValueExpression);
                var zero = Expression.Constant(0);
                comparison = lessThan
                    ? Expression.LessThan(compareToCall, zero)
                    : Expression.GreaterThan(compareToCall, zero);
            }
            else
            {
                throw new InvalidOperationException($"Cannot build a keyset cursor comparison for type '{keyType.Name}'.");
            }
        }

        return Expression.Lambda<Func<T, bool>>(comparison, parameter);
    }
}






