// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination.Relay;

/// <summary>
/// Provides extension methods for converting pagination result types to GraphQL Relay Connection structures.
/// </summary>
public static class RelayPaginationExtensions
{
    /// <summary>
    /// Converts an <see cref="ICursorPagedList{T}"/> into a GraphQL Relay <see cref="Connection{T}"/>.
    /// </summary>
    /// <typeparam name="T">The node entity type.</typeparam>
    /// <param name="list">The cursor paged list.</param>
    /// <param name="cursorSelector">A function extracting the unique opaque cursor for each node.</param>
    /// <returns>A GraphQL Relay <see cref="Connection{T}"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="list"/> or <paramref name="cursorSelector"/> is <see langword="null"/>.</exception>
    public static Connection<T> ToRelayConnection<T>(
        this ICursorPagedList<T> list,
        Func<T, string> cursorSelector)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(cursorSelector);

        var edges = new List<Edge<T>>(list.Count);
        foreach (var item in list)
        {
            edges.Add(new Edge<T>(item, cursorSelector(item)));
        }

        var pageInfo = new PageInfo
        {
            HasNextPage = list.HasNextPage,
            HasPreviousPage = list.HasPreviousPage,
            StartCursor = edges.Count > 0 ? edges[0].Cursor : null,
            EndCursor = edges.Count > 0 ? edges[^1].Cursor : null
        };

        return new Connection<T>(edges, pageInfo);
    }

    /// <summary>
    /// Converts an <see cref="ICursorPagedList{T}"/> into a GraphQL Relay <see cref="Connection{T}"/>,
    /// signing each raw cursor through the supplied <see cref="ICursorEncoder"/>.
    /// </summary>
    /// <typeparam name="T">The node entity type.</typeparam>
    /// <param name="list">The cursor paged list.</param>
    /// <param name="cursorSelector">A function extracting the raw cursor payload for each node.</param>
    /// <param name="cursorEncoder">The encoder used to transform raw cursor payloads into opaque signed tokens.</param>
    /// <returns>A GraphQL Relay <see cref="Connection{T}"/> with encoded edge cursors.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="list"/>, <paramref name="cursorSelector"/>, or <paramref name="cursorEncoder"/> is <see langword="null"/>.
    /// </exception>
    public static Connection<T> ToRelayConnection<T>(
        this ICursorPagedList<T> list,
        Func<T, string> cursorSelector,
        ICursorEncoder cursorEncoder)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(cursorSelector);
        ArgumentNullException.ThrowIfNull(cursorEncoder);

        return list.ToRelayConnection(item => EncodeCursor(cursorEncoder, cursorSelector(item)));
    }

    /// <summary>
    /// Converts an <see cref="ICursorPagedList{TSource}"/> into a mapped GraphQL Relay <see cref="Connection{TNode}"/>.
    /// </summary>
    /// <typeparam name="TSource">The source entity type.</typeparam>
    /// <typeparam name="TNode">The mapped GraphQL node type.</typeparam>
    /// <param name="list">The cursor paged list.</param>
    /// <param name="nodeSelector">A mapping function from source to node.</param>
    /// <param name="cursorSelector">A function extracting the unique opaque cursor for each source item.</param>
    /// <returns>A GraphQL Relay <see cref="Connection{TNode}"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="list"/>, <paramref name="nodeSelector"/>, or <paramref name="cursorSelector"/> is <see langword="null"/>.</exception>
    public static Connection<TNode> ToRelayConnection<TSource, TNode>(
        this ICursorPagedList<TSource> list,
        Func<TSource, TNode> nodeSelector,
        Func<TSource, string> cursorSelector)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(nodeSelector);
        ArgumentNullException.ThrowIfNull(cursorSelector);

        var edges = new List<Edge<TNode>>(list.Count);
        foreach (var item in list)
        {
            edges.Add(new Edge<TNode>(nodeSelector(item), cursorSelector(item)));
        }

        var pageInfo = new PageInfo
        {
            HasNextPage = list.HasNextPage,
            HasPreviousPage = list.HasPreviousPage,
            StartCursor = edges.Count > 0 ? edges[0].Cursor : null,
            EndCursor = edges.Count > 0 ? edges[^1].Cursor : null
        };

        return new Connection<TNode>(edges, pageInfo);
    }

    /// <summary>
    /// Converts an <see cref="ICursorPagedList{TSource}"/> into a mapped GraphQL Relay <see cref="Connection{TNode}"/>,
    /// signing each raw cursor through the supplied <see cref="ICursorEncoder"/>.
    /// </summary>
    /// <typeparam name="TSource">The source entity type.</typeparam>
    /// <typeparam name="TNode">The mapped GraphQL node type.</typeparam>
    /// <param name="list">The cursor paged list.</param>
    /// <param name="nodeSelector">A mapping function from source to node.</param>
    /// <param name="cursorSelector">A function extracting the raw cursor payload for each source item.</param>
    /// <param name="cursorEncoder">The encoder used to transform raw cursor payloads into opaque signed tokens.</param>
    /// <returns>A GraphQL Relay <see cref="Connection{TNode}"/> with encoded edge cursors.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="list"/>, <paramref name="nodeSelector"/>, <paramref name="cursorSelector"/>, or <paramref name="cursorEncoder"/> is <see langword="null"/>.
    /// </exception>
    public static Connection<TNode> ToRelayConnection<TSource, TNode>(
        this ICursorPagedList<TSource> list,
        Func<TSource, TNode> nodeSelector,
        Func<TSource, string> cursorSelector,
        ICursorEncoder cursorEncoder)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(nodeSelector);
        ArgumentNullException.ThrowIfNull(cursorSelector);
        ArgumentNullException.ThrowIfNull(cursorEncoder);

        return list.ToRelayConnection(nodeSelector, item => EncodeCursor(cursorEncoder, cursorSelector(item)));
    }

    /// <summary>
    /// Converts an <see cref="IPagedList{T}"/> (offset pagination) into a GraphQL Relay <see cref="Connection{T}"/>.
    /// </summary>
    /// <typeparam name="T">The node entity type.</typeparam>
    /// <param name="list">The offset paged list.</param>
    /// <param name="cursorSelector">A function generating an opaque cursor per node.</param>
    /// <returns>A GraphQL Relay <see cref="Connection{T}"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="list"/> or <paramref name="cursorSelector"/> is <see langword="null"/>.</exception>
    public static Connection<T> ToRelayConnection<T>(
        this IPagedList<T> list,
        Func<T, string> cursorSelector)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(cursorSelector);

        var edges = new List<Edge<T>>(list.Count);
        foreach (var item in list)
        {
            edges.Add(new Edge<T>(item, cursorSelector(item)));
        }

        var pageInfo = new PageInfo
        {
            HasNextPage = list.HasNextPage,
            HasPreviousPage = list.HasPreviousPage,
            StartCursor = edges.Count > 0 ? edges[0].Cursor : null,
            EndCursor = edges.Count > 0 ? edges[^1].Cursor : null
        };

        return new Connection<T>(edges, pageInfo, list.TotalCount);
    }

    /// <summary>
    /// Converts an <see cref="IPagedList{T}"/> (offset pagination) into a GraphQL Relay <see cref="Connection{T}"/>,
    /// signing each raw cursor through the supplied <see cref="ICursorEncoder"/>.
    /// </summary>
    /// <typeparam name="T">The node entity type.</typeparam>
    /// <param name="list">The offset paged list.</param>
    /// <param name="cursorSelector">A function generating a raw cursor payload per node.</param>
    /// <param name="cursorEncoder">The encoder used to transform raw cursor payloads into opaque signed tokens.</param>
    /// <returns>A GraphQL Relay <see cref="Connection{T}"/> with encoded edge cursors.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="list"/>, <paramref name="cursorSelector"/>, or <paramref name="cursorEncoder"/> is <see langword="null"/>.
    /// </exception>
    public static Connection<T> ToRelayConnection<T>(
        this IPagedList<T> list,
        Func<T, string> cursorSelector,
        ICursorEncoder cursorEncoder)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(cursorSelector);
        ArgumentNullException.ThrowIfNull(cursorEncoder);

        return list.ToRelayConnection(item => EncodeCursor(cursorEncoder, cursorSelector(item)));
    }

    private static string EncodeCursor(ICursorEncoder cursorEncoder, string? rawCursor)
    {
        if (rawCursor is null)
        {
            throw new ArgumentNullException(nameof(rawCursor), "Cursor selector returned null.");
        }

        return cursorEncoder.Encode(rawCursor)
            ?? throw new InvalidOperationException("Cursor encoder returned null for a non-null cursor payload.");
    }
}
