// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using MongoDB.Driver;
using MongoDB.Driver.Linq;

namespace EricksonLopez.Pagination.MongoDB;

/// <summary>
/// Provides extension methods for MongoDB <see cref="IQueryable{T}"/> to execute offset pagination queries.
/// </summary>
public static class MongoOffsetPaginationExtensions
{
    // Offset pagination

    /// <summary>
    /// Materializes the query into a <see cref="PagedList{T}"/> using offset pagination.
    /// </summary>
    /// <typeparam name="T">The entity type.</typeparam>
    /// <param name="source">The queryable source to paginate.</param>
    /// <param name="parameters">The pagination parameters defining page number and page size.</param>
    /// <param name="countTotal">A value indicating whether to compute the total record count.</param>
    /// <param name="maxPageSize">An optional maximum allowed page size.</param>
    /// <param name="factory">An optional factory used to instantiate the paged list.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>
    /// A task representing the asynchronous operation.
    /// The task result contains the paged list.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxPageSize"/> is less than 1, or the computed skip offset exceeds <see cref="int.MaxValue"/>.</exception>
    public static async Task<IPagedList<T>> ToPagedListAsync<T>(
        this IQueryable<T> source,
        PaginationParameters parameters,
        bool countTotal = true,
        int? maxPageSize = 1000,
        IPagedListFactory? factory = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (maxPageSize.HasValue && maxPageSize.Value < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPageSize), maxPageSize.Value, "maxPageSize must be greater than or equal to 1.");
        }

        factory ??= DefaultPagedListFactory.Instance;
        var effectivePageSize = maxPageSize.HasValue ? Math.Min(parameters.PageSize, maxPageSize.Value) : parameters.PageSize;
        long skip = ((long)parameters.Page - 1L) * effectivePageSize;
        if (skip > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(parameters), "Page is too large, resulting in a skip offset that exceeds int.MaxValue. Strongly consider cursor pagination for deep offsets.");
        }
        int skipAmount = (int)skip;

        if (countTotal)
        {
            var count = await source.LongCountAsync(cancellationToken).ConfigureAwait(false);

            if (count == 0)
            {
                return factory.CreatePagedList<T>([], 0, parameters.Page, effectivePageSize, false);
            }

            var items = await source
                .Skip(skipAmount)
                .Take(effectivePageSize)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return factory.CreatePagedList(items, count, parameters.Page, effectivePageSize, null);
        }
        else
        {
            var pageSize = effectivePageSize;
            int probeTake = pageSize + 1;
            var items = await source
                .Skip(skipAmount)
                .Take(probeTake)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var hasNextPage = items.Count > pageSize;
            if (hasNextPage)
            {
                items.RemoveAt(pageSize);
            }

            return factory.CreatePagedList(items, null, parameters.Page, effectivePageSize, hasNextPage);
        }
    }

    /// <summary>
    /// Materializes the query into a projected <see cref="PagedList{TResult}"/> using offset pagination.
    /// </summary>
    /// <typeparam name="T">The entity type.</typeparam>
    /// <typeparam name="TResult">The projected result type.</typeparam>
    /// <param name="source">The queryable source to paginate.</param>
    /// <param name="selector">A projection expression applied inside the database.</param>
    /// <param name="parameters">The pagination parameters defining page number and page size.</param>
    /// <param name="countTotal">A value indicating whether to compute the total record count.</param>
    /// <param name="maxPageSize">An optional maximum allowed page size.</param>
    /// <param name="factory">An optional factory used to instantiate the paged list.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>
    /// A task representing the asynchronous operation.
    /// The task result contains the projected paged list.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="selector"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxPageSize"/> is less than 1, or the computed skip offset exceeds <see cref="int.MaxValue"/>.</exception>
    public static async Task<IPagedList<TResult>> ToPagedListAsync<T, TResult>(
        this IQueryable<T> source,
        Expression<Func<T, TResult>> selector,
        PaginationParameters parameters,
        bool countTotal = true,
        int? maxPageSize = 1000,
        IPagedListFactory? factory = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);

        ArgumentNullException.ThrowIfNull(selector);

        if (maxPageSize.HasValue && maxPageSize.Value < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPageSize), maxPageSize.Value, "maxPageSize must be greater than or equal to 1.");
        }

        factory ??= DefaultPagedListFactory.Instance;
        var effectivePageSize = maxPageSize.HasValue ? Math.Min(parameters.PageSize, maxPageSize.Value) : parameters.PageSize;
        long skip = ((long)parameters.Page - 1L) * effectivePageSize;
        if (skip > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(parameters), "Page is too large, resulting in a skip offset that exceeds int.MaxValue. Strongly consider cursor pagination for deep offsets.");
        }
        int skipAmount = (int)skip;

        if (countTotal)
        {
            var count = await source.LongCountAsync(cancellationToken).ConfigureAwait(false);
            if (count == 0) return factory.CreatePagedList<TResult>([], 0, parameters.Page, effectivePageSize, false);

            var items = await source
                .Skip(skipAmount)
                .Take(effectivePageSize)
                .Select(selector)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return factory.CreatePagedList(items, count, parameters.Page, effectivePageSize, null);
        }
        else
        {
            var pageSize = effectivePageSize;
            int probeTake = pageSize + 1;
            var items = await source
                .Skip(skipAmount)
                .Take(probeTake)
                .Select(selector)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var hasNextPage = items.Count > pageSize;
            if (hasNextPage) items.RemoveAt(pageSize);

            return factory.CreatePagedList(items, null, parameters.Page, effectivePageSize, hasNextPage);
        }
    }

    // Integrated Filter + Sort + Paginate overloads

    /// <summary>
    /// Applies dynamic filtering, sorting, and offset pagination in a single operation.
    /// </summary>
    /// <typeparam name="T">The entity type.</typeparam>
    /// <param name="source">The queryable source to filter, sort, and paginate.</param>
    /// <param name="filter">The dynamic filter parameters.</param>
    /// <param name="sortBy">The dynamic sort parameters.</param>
    /// <param name="parameters">The pagination parameters defining page number and page size.</param>
    /// <param name="countTotal">A value indicating whether to compute the total record count.</param>
    /// <param name="maxPageSize">An optional maximum allowed page size.</param>
    /// <param name="factory">An optional factory used to instantiate the paged list.</param>
    /// <param name="unknownFieldBehavior">The behavior when an unrecognized field is encountered during filtering.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>
    /// A task representing the asynchronous operation.
    /// The task result contains the paged list.
    /// </returns>
    /// <remarks>
    /// Requires runtime reflection for dynamic filtering and sorting and is incompatible with trimming and Native AOT. Use strongly typed LINQ expressions with <see cref="ToPagedListAsync{T}(IQueryable{T}, PaginationParameters, bool, int?, IPagedListFactory?, CancellationToken)"/> for AOT scenarios.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">A filter or sort parameter is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxPageSize"/> is less than 1, or the computed skip offset exceeds <see cref="int.MaxValue"/>.</exception>
    /// <exception cref="InvalidOperationException">A dynamic sort field could not be resolved on <typeparamref name="T"/>.</exception>
    [RequiresUnreferencedCode("ApplyFilter and ApplySort use reflection, which is incompatible with trimming.")]
    public static Task<IPagedList<T>> ToPagedListAsync<T>(
        this IQueryable<T> source,
        FilterParameters filter,
        SortParameters sortBy,
        PaginationParameters parameters,
        bool countTotal = true,
        int? maxPageSize = 1000,
        IPagedListFactory? factory = null,
        FilterUnknownFieldBehavior unknownFieldBehavior = FilterUnknownFieldBehavior.Ignore,
        CancellationToken cancellationToken = default)
    {
        return source
            .ApplyFilter(filter, unknownFieldBehavior: unknownFieldBehavior)
            .ApplySort(sortBy)
            .ToPagedListAsync(parameters, countTotal, maxPageSize, factory, cancellationToken);
    }

    /// <summary>
    /// Applies dynamic filtering, sorting, and offset pagination with server-side projection in a single operation.
    /// </summary>
    /// <typeparam name="T">The entity type.</typeparam>
    /// <typeparam name="TResult">The projected result type.</typeparam>
    /// <param name="source">The queryable source to filter, sort, project, and paginate.</param>
    /// <param name="filter">The dynamic filter parameters.</param>
    /// <param name="sortBy">The dynamic sort parameters.</param>
    /// <param name="selector">A projection expression applied inside the database.</param>
    /// <param name="parameters">The pagination parameters defining page number and page size.</param>
    /// <param name="countTotal">A value indicating whether to compute the total record count.</param>
    /// <param name="maxPageSize">An optional maximum allowed page size.</param>
    /// <param name="factory">An optional factory used to instantiate the paged list.</param>
    /// <param name="unknownFieldBehavior">The behavior when an unrecognized field is encountered during filtering.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>
    /// A task representing the asynchronous operation.
    /// The task result contains the projected paged list.
    /// </returns>
    /// <remarks>
    /// Requires runtime reflection for dynamic filtering and sorting and is incompatible with trimming and Native AOT. Use strongly typed LINQ expressions with <see cref="ToPagedListAsync{T, TResult}(IQueryable{T}, Expression{Func{T, TResult}}, PaginationParameters, bool, int?, IPagedListFactory?, CancellationToken)"/> for AOT scenarios.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="selector"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">A filter or sort parameter is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxPageSize"/> is less than 1, or the computed skip offset exceeds <see cref="int.MaxValue"/>.</exception>
    /// <exception cref="InvalidOperationException">A dynamic sort field could not be resolved on <typeparamref name="T"/>.</exception>
    [RequiresUnreferencedCode("ApplyFilter and ApplySort use reflection, which is incompatible with trimming.")]
    public static Task<IPagedList<TResult>> ToPagedListAsync<T, TResult>(
        this IQueryable<T> source,
        FilterParameters filter,
        SortParameters sortBy,
        Expression<Func<T, TResult>> selector,
        PaginationParameters parameters,
        bool countTotal = true,
        int? maxPageSize = 1000,
        IPagedListFactory? factory = null,
        FilterUnknownFieldBehavior unknownFieldBehavior = FilterUnknownFieldBehavior.Ignore,
        CancellationToken cancellationToken = default)
    {
        return source
            .ApplyFilter(filter, unknownFieldBehavior: unknownFieldBehavior)
            .ApplySort(sortBy)
            .ToPagedListAsync(selector, parameters, countTotal, maxPageSize, factory, cancellationToken);
    }



}






