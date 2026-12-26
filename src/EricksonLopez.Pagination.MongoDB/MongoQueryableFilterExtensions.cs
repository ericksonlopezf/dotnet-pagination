// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Linq.Expressions;
using EricksonLopez.Pagination.Abstractions;
using MongoDB.Driver;
using MongoDB.Driver.Linq;

namespace EricksonLopez.Pagination.MongoDB;

/// <summary>
/// Provides sorting and filtering extensions for MongoDB <see cref="IQueryable{T}"/>.
/// </summary>
/// <remarks>
/// Methods in this class rely on runtime reflection to resolve properties dynamically and are incompatible with trimming and Native AOT.
/// </remarks>
[RequiresUnreferencedCode("EricksonLopez.Pagination.MongoDB relies on reflection-heavy features which are not fully compatible with NativeAOT.")]
public static class MongoQueryableFilterExtensions
{

    /// <summary>
    /// Applies dynamic multi-column sorting to the queryable source.
    /// </summary>
    /// <typeparam name="T">The entity type.</typeparam>
    /// <param name="source">The queryable source to sort.</param>
    /// <param name="sortBy">The sort parameters containing property names and directions.</param>
    /// <param name="direction">The default sorting direction if not specified in sort parameters.</param>
    /// <param name="defaultSort">An optional fallback sorting expression.</param>
    /// <returns>An <see cref="IQueryable{T}"/> with ordering applied.</returns>
    /// <remarks>
    /// Requires runtime reflection to resolve sort properties by name and is incompatible with trimming and Native AOT. Use strongly typed <see cref="Queryable.OrderBy{TSource, TKey}(IQueryable{TSource}, Expression{Func{TSource, TKey}})"/> expressions for AOT-compatible sorting.
    /// </remarks>
    /// <exception cref="ArgumentException">A sort column is invalid.</exception>
    /// <exception cref="InvalidOperationException">A specified sort field could not be found on type <typeparamref name="T"/>.</exception>
    [System.Diagnostics.CodeAnalysis.RequiresUnreferencedCode("ApplySort uses reflection to find the property, which is incompatible with trimming.")]
    public static IQueryable<T> ApplySort<T>(
        this IQueryable<T> source,
        SortParameters sortBy,
        EricksonLopez.Pagination.Abstractions.SortDirection direction = EricksonLopez.Pagination.Abstractions.SortDirection.Ascending,
        Expression<Func<T, object>>? defaultSort = null)
    {
        return ApplySort(source, sortBy, direction, defaultSort, allowedProperties: null);
    }

    /// <summary>
    /// Applies dynamic multi-column sorting to the queryable source with optional property whitelist enforcement.
    /// </summary>
    /// <typeparam name="T">The entity type.</typeparam>
    /// <param name="source">The queryable source to sort.</param>
    /// <param name="sortBy">The sort parameters containing property names and directions.</param>
    /// <param name="direction">The default sorting direction if not specified in sort parameters.</param>
    /// <param name="defaultSort">An optional fallback sorting expression.</param>
    /// <param name="allowedProperties">An optional whitelist of permitted property names or nested paths.</param>
    /// <returns>An <see cref="IQueryable{T}"/> with ordering applied.</returns>
    /// <remarks>
    /// Requires runtime reflection to resolve sort properties by name and is incompatible with trimming and Native AOT. Use strongly typed <see cref="Queryable.OrderBy{TSource, TKey}(IQueryable{TSource}, Expression{Func{TSource, TKey}})"/> expressions for AOT-compatible sorting.
    /// </remarks>
    /// <exception cref="ArgumentException">A sort column is invalid or not in <paramref name="allowedProperties"/>.</exception>
    /// <exception cref="InvalidOperationException">A specified sort field could not be found on type <typeparamref name="T"/>.</exception>
    [System.Diagnostics.CodeAnalysis.RequiresUnreferencedCode("ApplySort uses reflection to find the property, which is incompatible with trimming.")]
    public static IQueryable<T> ApplySort<T>(
        this IQueryable<T> source,
        SortParameters sortBy,
        EricksonLopez.Pagination.Abstractions.SortDirection direction,
        Expression<Func<T, object>>? defaultSort,
        IEnumerable<string>? allowedProperties)
    {
        if (!sortBy.HasValue)
        {
            if (defaultSort != null)
            {
                return direction == EricksonLopez.Pagination.Abstractions.SortDirection.Ascending
                    ? source.OrderBy(defaultSort)
                    : source.OrderByDescending(defaultSort);
            }
            return source;
        }

        var parts = sortBy.Value!.Split(',', StringSplitOptions.RemoveEmptyEntries);

        IQueryable<T> currentSource = source;
        bool first = true;

        foreach (var p in parts)
        {
            var part = p.Trim();
            if (string.IsNullOrEmpty(part)) continue;

            var colName = part;
            var colDir = direction;

            var spaceIndex = part.LastIndexOf(' ');
            if (spaceIndex > 0)
            {
                var suffix = part.Substring(spaceIndex + 1).ToLowerInvariant();
                if (suffix == "asc")
                {
                    colDir = EricksonLopez.Pagination.Abstractions.SortDirection.Ascending;
                    colName = part.Substring(0, spaceIndex).Trim();
                }
                else if (suffix == "desc")
                {
                    colDir = EricksonLopez.Pagination.Abstractions.SortDirection.Descending;
                    colName = part.Substring(0, spaceIndex).Trim();
                }
            }

            SortParameters.ValidateColumnName(colName, allowedProperties);

            var cacheKey = new EricksonLopez.Pagination.PaginationExpressionCache.SortCacheKey(typeof(T), colName);
            var lambda = PaginationExpressionCache.SortLambdas.GetOrAdd(cacheKey, _ =>
            {
                var pExpr = Expression.Parameter(typeof(T), "x");
                Expression property = pExpr;
                try
                {
                    foreach (var segment in colName.Split('.'))
                    {
                        property = Expression.PropertyOrField(property, segment);
                    }
                    return Expression.Lambda(property, pExpr);
                }
                catch (ArgumentException ex)
                {
                    throw new InvalidOperationException($"Field '{colName}' not found on type '{typeof(T).Name}'.", ex);
                }
            })!;

            string methodName;
            if (first)
            {
                methodName = colDir == EricksonLopez.Pagination.Abstractions.SortDirection.Ascending ? "OrderBy" : "OrderByDescending";
                first = false;
            }
            else
            {
                methodName = colDir == EricksonLopez.Pagination.Abstractions.SortDirection.Ascending ? "ThenBy" : "ThenByDescending";
            }

            var methodCallExpression = Expression.Call(
                typeof(Queryable),
                methodName,
                new Type[] { typeof(T), lambda.ReturnType },
                currentSource.Expression,
                Expression.Quote(lambda));

            currentSource = currentSource.Provider.CreateQuery<T>(methodCallExpression);
        }

        if (first && defaultSort != null)
        {
            return direction == EricksonLopez.Pagination.Abstractions.SortDirection.Ascending
                ? source.OrderBy(defaultSort)
                : source.OrderByDescending(defaultSort);
        }

        return currentSource;
    }

    /// <summary>
    /// Applies dynamic string filtering to the queryable source.
    /// </summary>
    /// <typeparam name="T">The entity type.</typeparam>
    /// <param name="source">The queryable source to filter.</param>
    /// <param name="filter">The filter parameters.</param>
    /// <param name="maxComplexity">The maximum allowed clause complexity for the filter expression.</param>
    /// <param name="unknownFieldBehavior">The behavior when an unrecognized field is encountered.</param>
    /// <returns>The filtered <see cref="IQueryable{T}"/>, or the original queryable if no filter is specified.</returns>
    /// <remarks>
    /// Requires runtime reflection to resolve filter properties by name and is incompatible with trimming and Native AOT. Use strongly typed <see cref="Queryable.Where{TSource}(IQueryable{TSource}, Expression{Func{TSource, bool}})"/> predicates for AOT-compatible filtering.
    /// </remarks>
    [RequiresUnreferencedCode("ApplyFilter uses reflection to locate entity properties by name, which is incompatible with trimming.")]
    public static IQueryable<T> ApplyFilter<T>(
        this IQueryable<T> source,
        FilterParameters filter,
        int maxComplexity = 20,
        FilterUnknownFieldBehavior unknownFieldBehavior = FilterUnknownFieldBehavior.ThrowException)
    {
        if (!filter.HasValue) return source;
        // Use the centralized FilterExpression from Core
        var predicate = FilterExpression.Build<T>(filter, maxComplexity, unknownFieldBehavior);
        return predicate is not null ? source.Where(predicate) : source;
    }
}

