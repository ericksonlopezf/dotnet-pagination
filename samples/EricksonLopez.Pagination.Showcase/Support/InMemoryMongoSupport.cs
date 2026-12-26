// Copyright © Erickson Lopez. MIT License.
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MongoDB.Driver;
using NSubstitute;

namespace EricksonLopez.Pagination.Showcase.Support;

internal sealed class InMemoryMongoCursor<T> : IAsyncCursor<T>
{
    private readonly IReadOnlyList<T> _items;
    private bool _moved;

    public InMemoryMongoCursor(IReadOnlyList<T> items) => _items = items;

    public IEnumerable<T> Current { get; private set; } = System.Array.Empty<T>();

    public bool MoveNext(CancellationToken cancellationToken = default)
    {
        if (_moved)
        {
            Current = System.Array.Empty<T>();
            return false;
        }

        _moved = true;
        Current = _items;
        return _items.Count > 0;
    }

    public Task<bool> MoveNextAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(MoveNext(cancellationToken));

    public void Dispose()
    {
    }
}

internal static class InMemoryMongoFactory
{
    public static IFindFluent<TDocument, TDocument> CreateFindFluent<TDocument>(IReadOnlyList<TDocument> items)
    {
        int skip = 0;
        int? limit = null;
        var find = Substitute.For<IFindFluent<TDocument, TDocument>>();
        find.Filter.Returns(Builders<TDocument>.Filter.Empty);
        find.Skip(Arg.Any<int?>()).Returns(call =>
        {
            skip = call.ArgAt<int?>(0) ?? 0;
            return find;
        });
        find.Limit(Arg.Any<int?>()).Returns(call =>
        {
            limit = call.ArgAt<int?>(0);
            return find;
        });
        find.Sort(Arg.Any<SortDefinition<TDocument>>()).Returns(find);
        find.CountDocumentsAsync(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult((long)items.Count));
        find.ToCursorAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            var slice = new List<TDocument>();
            int count = limit ?? items.Count;
            for (int i = skip; i < items.Count && slice.Count < count; i++)
            {
                slice.Add(items[i]);
            }
            return Task.FromResult<IAsyncCursor<TDocument>>(new InMemoryMongoCursor<TDocument>(slice));
        });
        return find;
    }
}
