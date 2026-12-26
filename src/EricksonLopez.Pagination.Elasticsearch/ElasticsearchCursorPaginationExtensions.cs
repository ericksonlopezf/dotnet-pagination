// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.Core.Search;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;

namespace EricksonLopez.Pagination.Elasticsearch;

/// <summary>
/// Provides extension methods for integrating Elasticsearch search requests and responses with the EricksonLopez.Pagination cursor ecosystem.
/// </summary>
public static class ElasticsearchCursorPaginationExtensions
{
    /// <summary>
    /// Specifies the Elasticsearch tie-breaker field name used with Point-in-Time (PIT) <c>search_after</c> pagination.
    /// </summary>
    public const string ShardDocTieBreakerField = "_shard_doc";

    /// <summary>
    /// Configures an Elasticsearch <see cref="SearchRequestDescriptor{T}"/> with pagination size and decoded <c>search_after</c> cursor token.
    /// </summary>
    /// <typeparam name="T">The document type.</typeparam>
    /// <param name="descriptor">The search request descriptor.</param>
    /// <param name="parameters">The cursor pagination parameters.</param>
    /// <param name="encoder">Optional cursor encoder for decoding <see cref="CursorPaginationParameters.After"/> or <see cref="CursorPaginationParameters.Before"/>.</param>
    /// <returns>The modified search request descriptor.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="descriptor"/> is <see langword="null"/>.</exception>
    public static SearchRequestDescriptor<T> ApplyCursorPagination<T>(
        this SearchRequestDescriptor<T> descriptor,
        CursorPaginationParameters parameters,
        ICursorEncoder? encoder = null)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        int pageSize = parameters.GetPageSize();
        descriptor.Size(pageSize + 1);

        string? opaqueCursor = !string.IsNullOrEmpty(parameters.Before) ? parameters.Before : parameters.After;

        if (!string.IsNullOrWhiteSpace(opaqueCursor))
        {
            var (sortValues, pitId) = ElasticsearchCursorHelper.DecodeSortWithPit(opaqueCursor, encoder);
            if (!string.IsNullOrEmpty(pitId))
            {
                descriptor.Pit(new PointInTimeReference { Id = pitId });
            }

            if (sortValues is not null)
            {
                descriptor.SearchAfter(sortValues);
            }
        }

        return descriptor;
    }

    /// <summary>
    /// Asynchronously configures an Elasticsearch <see cref="SearchRequestDescriptor{T}"/> with pagination size,
    /// optional Point-in-Time (PIT) reference, and decoded <c>search_after</c> cursor token using <see cref="ICursorEncoder.DecodeAsync"/>.
    /// </summary>
    /// <typeparam name="T">The document type.</typeparam>
    /// <param name="descriptor">The search request descriptor.</param>
    /// <param name="parameters">The cursor pagination parameters.</param>
    /// <param name="encoder">Optional cursor encoder for decoding the cursor asynchronously.</param>
    /// <param name="pitId">Optional explicit Point-in-Time identifier (overrides any PIT embedded in the cursor when provided).</param>
    /// <param name="keepAlive">Optional PIT keep-alive duration (e.g., <c>"5m"</c>).</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="ValueTask{TResult}"/> representing the asynchronous (or synchronously completed) operation.
    /// The result contains the modified search request descriptor.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="descriptor"/> is <see langword="null"/>.</exception>
    public static async ValueTask<SearchRequestDescriptor<T>> ApplyCursorPaginationAsync<T>(
        this SearchRequestDescriptor<T> descriptor,
        CursorPaginationParameters parameters,
        ICursorEncoder? encoder = null,
        string? pitId = null,
        Duration? keepAlive = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        int pageSize = parameters.GetPageSize();
        descriptor.Size(pageSize + 1);

        string? opaqueCursor = !string.IsNullOrEmpty(parameters.Before) ? parameters.Before : parameters.After;

        string? resolvedPitId = pitId;

        if (!string.IsNullOrWhiteSpace(opaqueCursor))
        {
            var (sortValues, cursorPitId) = await ElasticsearchCursorHelper
                .DecodeSortWithPitAsync(opaqueCursor, encoder, cancellationToken)
                .ConfigureAwait(false);

            if (string.IsNullOrEmpty(resolvedPitId) && !string.IsNullOrEmpty(cursorPitId))
            {
                resolvedPitId = cursorPitId;
            }

            if (sortValues is not null)
            {
                descriptor.SearchAfter(sortValues);
            }
        }

        if (!string.IsNullOrEmpty(resolvedPitId))
        {
            descriptor.Pit(new PointInTimeReference
            {
                Id = resolvedPitId,
                KeepAlive = keepAlive
            });
        }

        return descriptor;
    }

    /// <summary>
    /// Creates a deterministic <c>_shard_doc</c> tie-breaker <see cref="SortOptions"/> aligned with the
    /// requested pagination direction (<see cref="CursorPaginationParameters.First"/> vs. <see cref="CursorPaginationParameters.Last"/>).
    /// </summary>
    /// <param name="parameters">The cursor pagination parameters.</param>
    /// <param name="forwardOrder">The forward sort order for <c>_shard_doc</c> (defaults to <see cref="SortOrder.Asc"/>).</param>
    /// <returns>A <see cref="SortOptions"/> targeting <c>_shard_doc</c>.</returns>
    public static SortOptions CreateShardDocTieBreaker(
        CursorPaginationParameters parameters,
        SortOrder forwardOrder = SortOrder.Asc)
    {
        bool isBackward = !parameters.First.HasValue && (parameters.Last.HasValue || !string.IsNullOrEmpty(parameters.Before));
        SortOrder effectiveOrder = isBackward
            ? (forwardOrder == SortOrder.Asc ? SortOrder.Desc : SortOrder.Asc)
            : forwardOrder;

        return SortOptions.Field(new Field(ShardDocTieBreakerField), new FieldSort { Order = effectiveOrder });
    }

    /// <summary>
    /// Materializes an Elasticsearch <see cref="SearchResponse{T}"/> into an immutable <see cref="CursorPagedList{T}"/>.
    /// When <see cref="HitsMetadata{T}.Total"/> reports an exact count (<see cref="TotalHitsRelation.Eq"/>),
    /// returns a <see cref="CountedCursorPagedList{T}"/>; when <see cref="TotalHitsRelation.Gte"/> (lower bound),
    /// returns an uncounted <see cref="CursorPagedList{T}"/> so approximate lower bounds are not misrepresented as exact totals.
    /// </summary>
    /// <typeparam name="T">The document type.</typeparam>
    /// <param name="response">The search response returned by Elasticsearch.</param>
    /// <param name="parameters">The pagination parameters used to execute the search.</param>
    /// <param name="encoder">Optional cursor encoder for encoding <see cref="ICursorPagedList.StartCursor"/> and <see cref="ICursorPagedList.EndCursor"/>.</param>
    /// <returns>An immutable <see cref="CursorPagedList{T}"/> containing the documents and pagination cursors.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="response"/> is <see langword="null"/>.</exception>
    public static CursorPagedList<T> ToCursorPagedList<T>(
        this SearchResponse<T> response,
        CursorPaginationParameters parameters,
        ICursorEncoder? encoder = null)
    {
        ArgumentNullException.ThrowIfNull(response);

        int pageSize = parameters.GetPageSize();
        bool isBackward = !parameters.First.HasValue && (parameters.Last.HasValue || !string.IsNullOrEmpty(parameters.Before));

        var hits = response.HitsMetadata?.Hits?.ToList() ?? new List<Hit<T>>();
        bool hasMore = hits.Count > pageSize;

        var pageHits = hasMore ? hits.Take(pageSize).ToList() : hits;
        if (isBackward)
        {
            pageHits.Reverse();
        }

        var items = pageHits
            .Where(h => h.Source is not null)
            .Select(h => h.Source!)
            .ToList();

        string? pitId = response.PitId;

        string? startCursor = pageHits.Count > 0
            ? ElasticsearchCursorHelper.EncodeSort(pageHits[0].Sort, pitId, encoder)
            : null;

        string? endCursor = pageHits.Count > 0
            ? ElasticsearchCursorHelper.EncodeSort(pageHits[^1].Sort, pitId, encoder)
            : null;

        bool hasPreviousPage = isBackward
            ? hasMore
            : !string.IsNullOrWhiteSpace(parameters.After);

        bool hasNextPage = isBackward
            ? !string.IsNullOrWhiteSpace(parameters.Before)
            : hasMore;

        if (TryGetExactTotalHits(response, out long exactTotalCount))
        {
            return new CountedCursorPagedList<T>(
                items: items,
                totalCount: exactTotalCount,
                startCursor: startCursor,
                endCursor: endCursor,
                hasPreviousPage: hasPreviousPage,
                hasNextPage: hasNextPage);
        }

        return new CursorPagedList<T>(
            items: items,
            startCursor: startCursor,
            endCursor: endCursor,
            hasPreviousPage: hasPreviousPage,
            hasNextPage: hasNextPage);
    }

    /// <summary>
    /// Attempts to extract an exact total hit count from <paramref name="response"/>.
    /// Returns <see langword="false"/> when total hits are missing or approximate (<see cref="TotalHitsRelation.Gte"/>).
    /// </summary>
    /// <typeparam name="T">The document type.</typeparam>
    /// <param name="response">The search response returned by Elasticsearch.</param>
    /// <param name="totalCount">When this method returns <see langword="true"/>, contains the exact total hit count.</param>
    /// <returns><see langword="true"/> if the total count is exact (<see cref="TotalHitsRelation.Eq"/>); otherwise, <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="response"/> is <see langword="null"/>.</exception>
    public static bool TryGetExactTotalHits<T>(this SearchResponse<T> response, out long totalCount)
    {
        ArgumentNullException.ThrowIfNull(response);

        var total = response.HitsMetadata?.Total;
        if (total is null)
        {
            totalCount = 0;
            return false;
        }

        (bool isExact, long value) = total.Match(
            totalHits => (totalHits.Relation == TotalHitsRelation.Eq && totalHits.Value >= 0, totalHits.Value),
            rawCount => (rawCount >= 0, rawCount));

        totalCount = isExact ? value : 0;
        return isExact;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="response"/> reports lower-bound approximate total hits
    /// (<see cref="TotalHitsRelation.Gte"/>).
    /// </summary>
    /// <typeparam name="T">The document type.</typeparam>
    /// <param name="response">The search response returned by Elasticsearch.</param>
    /// <returns><see langword="true"/> when <c>hits.total.relation == "gte"</c>; otherwise, <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="response"/> is <see langword="null"/>.</exception>
    public static bool IsTotalCountApproximate<T>(this SearchResponse<T> response)
    {
        ArgumentNullException.ThrowIfNull(response);

        var total = response.HitsMetadata?.Total;
        if (total is null)
        {
            return false;
        }

        return total.Match(
            totalHits => totalHits.Relation == TotalHitsRelation.Gte,
            _ => false);
    }
}
