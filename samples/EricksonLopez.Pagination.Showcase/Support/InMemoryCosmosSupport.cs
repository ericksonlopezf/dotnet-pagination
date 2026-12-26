// Copyright © Erickson Lopez. MIT License.
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Azure.Cosmos;
using NSubstitute;

namespace EricksonLopez.Pagination.Showcase.Support;

internal sealed class InMemoryFeedResponse<T> : FeedResponse<T>
{
    private readonly IReadOnlyList<T> _items;
    private readonly string? _continuationToken;

    public InMemoryFeedResponse(IReadOnlyList<T> items, string? continuationToken)
    {
        _items = items;
        _continuationToken = continuationToken;
    }

    public override string? ContinuationToken => _continuationToken;
    public override int Count => _items.Count;
    public override string IndexMetrics => string.Empty;
    public override Headers Headers => new();
    public override IEnumerable<T> Resource => _items;
    public override HttpStatusCode StatusCode => HttpStatusCode.OK;
    public override CosmosDiagnostics Diagnostics => null!;
    public override IEnumerator<T> GetEnumerator() => _items.GetEnumerator();
}

internal sealed class InMemoryFeedIterator<T> : FeedIterator<T>
{
    private readonly IReadOnlyList<T> _allItems;
    private int _offset;
    private readonly int _pageSize;
    private bool _hasMore = true;

    public InMemoryFeedIterator(IReadOnlyList<T> allItems, string? continuationToken, int pageSize)
    {
        _allItems = allItems;
        _pageSize = pageSize > 0 ? pageSize : 10;
        _offset = int.TryParse(continuationToken, out int parsed) && parsed >= 0 ? parsed : 0;
        _hasMore = _offset < _allItems.Count;
    }

    public override bool HasMoreResults => _hasMore;

    public override Task<FeedResponse<T>> ReadNextAsync(CancellationToken cancellationToken = default)
    {
        var page = new List<T>();
        int end = System.Math.Min(_offset + _pageSize, _allItems.Count);
        for (int i = _offset; i < end; i++)
        {
            page.Add(_allItems[i]);
        }

        _offset = end;
        _hasMore = _offset < _allItems.Count;
        string? nextToken = _hasMore ? _offset.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;

        return Task.FromResult<FeedResponse<T>>(new InMemoryFeedResponse<T>(page, nextToken));
    }
}

internal static class InMemoryCosmosFactory
{
    public static Container CreateContainer(IReadOnlyList<ShowcaseCosmosItem> items)
    {
        var container = Substitute.For<Container>();
        container.GetItemQueryIterator<ShowcaseCosmosItem>(
                Arg.Any<QueryDefinition>(),
                Arg.Any<string?>(),
                Arg.Any<QueryRequestOptions?>())
            .Returns(call =>
            {
                string? token = call.ArgAt<string?>(1);
                QueryRequestOptions? opts = call.ArgAt<QueryRequestOptions?>(2);
                int pageSize = opts?.MaxItemCount ?? 10;
                return new InMemoryFeedIterator<ShowcaseCosmosItem>(items, token, pageSize);
            });
        return container;
    }
}
