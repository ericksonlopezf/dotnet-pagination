// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.MongoDB;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using NSubstitute;
using Xunit;
using SortDirection = EricksonLopez.Pagination.Abstractions.SortDirection;

namespace EricksonLopez.Pagination.MongoDB.Tests;

public class FindFluentPaginationUnitTests
{
    private sealed class InMemoryAsyncCursor<T> : IAsyncCursor<T>
    {
        private readonly IReadOnlyList<T> _batch;
        private int _state;

        public InMemoryAsyncCursor(IEnumerable<T> items)
        {
            _batch = items.ToList();
        }

        public IEnumerable<T> Current => _state == 1 ? _batch : [];

        public bool MoveNext(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _state++;
            return _state == 1;
        }

        public Task<bool> MoveNextAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(MoveNext(cancellationToken));
        }

        public void Dispose()
        {
        }
    }

    private sealed class InMemoryFindFluent<TDocument> : IFindFluent<TDocument, TDocument>
    {
        private readonly List<TDocument> _source;
        private Func<IEnumerable<TDocument>, IEnumerable<TDocument>> _evaluator;
        private int _skip;
        private int? _limit;

        public InMemoryFindFluent(
            IEnumerable<TDocument> source,
            Func<IEnumerable<TDocument>, IEnumerable<TDocument>>? evaluator = null)
        {
            _source = source.ToList();
            _evaluator = evaluator ?? (items => items);
            Filter = Builders<TDocument>.Filter.Empty;
            Options = new FindOptions<TDocument, TDocument>();
        }

        public FilterDefinition<TDocument> Filter { get; set; }

        public FindOptions<TDocument, TDocument> Options { get; }

        public List<SortDefinition<TDocument>> AppliedSorts { get; } = new();

        public int? LastSkip { get; private set; }

        public int? LastLimit { get; private set; }

        public IFindFluent<TDocument, TDocument> As<TResult>(IBsonSerializer<TResult>? resultSerializer = null)
            => throw new NotSupportedException();

        IFindFluent<TDocument, TResult> IFindFluent<TDocument, TDocument>.As<TResult>(IBsonSerializer<TResult>? resultSerializer)
            => throw new NotSupportedException();

        public long Count(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return EvaluateFiltered().LongCount();
        }

        public Task<long> CountAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(Count(cancellationToken));

        public long CountDocuments(CancellationToken cancellationToken = default)
            => Count(cancellationToken);

        public Task<long> CountDocumentsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(Count(cancellationToken));

        public IFindFluent<TDocument, TDocument> Limit(int? limit)
        {
            _limit = limit;
            LastLimit = limit;
            return this;
        }

        public IFindFluent<TDocument, TNewProjection> Project<TNewProjection>(ProjectionDefinition<TDocument, TNewProjection> projection)
            => throw new NotSupportedException();

        public IFindFluent<TDocument, TDocument> Skip(int? skip)
        {
            _skip = skip ?? 0;
            LastSkip = skip;
            return this;
        }

        public IFindFluent<TDocument, TDocument> Sort(SortDefinition<TDocument> sort)
        {
            AppliedSorts.Add(sort);
            return this;
        }

        public IAsyncCursor<TDocument> ToCursor(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var query = ApplyRenderedFilterAndSort(EvaluateFiltered());
            if (_skip > 0)
            {
                query = query.Skip(_skip);
            }

            if (_limit.HasValue)
            {
                query = query.Take(_limit.Value);
            }

            return new InMemoryAsyncCursor<TDocument>(query.ToList());
        }

        public Task<IAsyncCursor<TDocument>> ToCursorAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(ToCursor(cancellationToken));

        public string ToString(ExpressionTranslationOptions? translationOptions)
            => base.ToString() ?? string.Empty;

        private IEnumerable<TDocument> EvaluateFiltered() => _evaluator(_source);

        private IEnumerable<TDocument> ApplyRenderedFilterAndSort(IEnumerable<TDocument> input)
        {
            var serializerRegistry = BsonSerializer.SerializerRegistry;
            var docSerializer = serializerRegistry.GetSerializer<TDocument>();
            var renderArgs = new RenderArgs<TDocument>(docSerializer, serializerRegistry);

            var renderedFilter = Filter.Render(renderArgs);
            var list = input.Where(doc => MatchesBsonFilter(doc.ToBsonDocument(), renderedFilter)).ToList();

            if (AppliedSorts.Count > 0)
            {
                var renderedSort = AppliedSorts[^1].Render(renderArgs);
                if (renderedSort.ElementCount > 0)
                {
                    var elem = renderedSort.GetElement(0);
                    var dir = elem.Value.ToInt32();
                    list.Sort((a, b) =>
                    {
                        var va = a.ToBsonDocument().GetValue(elem.Name, BsonNull.Value);
                        var vb = b.ToBsonDocument().GetValue(elem.Name, BsonNull.Value);
                        var cmp = va.CompareTo(vb);
                        return dir >= 0 ? cmp : -cmp;
                    });
                }
            }

            return list;
        }

        private static bool MatchesBsonFilter(BsonDocument doc, BsonDocument filter)
        {
            foreach (var element in filter.Elements)
            {
                if (element.Name == "$and" && element.Value.IsBsonArray)
                {
                    foreach (var sub in element.Value.AsBsonArray)
                    {
                        if (!MatchesBsonFilter(doc, sub.AsBsonDocument))
                        {
                            return false;
                        }
                    }

                    continue;
                }

                var docVal = doc.Contains(element.Name) ? doc[element.Name] : BsonNull.Value;
                if (element.Value.IsBsonDocument)
                {
                    foreach (var op in element.Value.AsBsonDocument.Elements)
                    {
                        var cmp = docVal.CompareTo(op.Value);
                        bool ok = op.Name switch
                        {
                            "$gt" => cmp > 0,
                            "$gte" => cmp >= 0,
                            "$lt" => cmp < 0,
                            "$lte" => cmp <= 0,
                            "$eq" => cmp == 0,
                            _ => true
                        };
                        if (!ok)
                        {
                            return false;
                        }
                    }
                }
                else if (docVal.CompareTo(element.Value) != 0)
                {
                    return false;
                }
            }

            return true;
        }
    }

    private static List<TestDocument> CreateDocs(int count, int startId = 1)
        => Enumerable.Range(startId, count)
            .Select(i => new TestDocument { Id = i, Name = $"Doc {i:D2}" })
            .ToList();

    [Fact]
    public async Task ToPagedListAsync_WithCountTotal_ComputesCountSkipAndLimit()
    {
        var find = new InMemoryFindFluent<TestDocument>(CreateDocs(25));
        var parameters = PaginationParameters.Create(page: 2, pageSize: 10);

        var result = await find.ToPagedListAsync(parameters, countTotal: true);

        result.Count.Should().Be(10);
        result[0].Id.Should().Be(11);
        result[9].Id.Should().Be(20);
        result.TotalCount.Should().Be(25);
        result.TotalPages.Should().Be(3);
        result.HasPreviousPage.Should().BeTrue();
        result.HasNextPage.Should().BeTrue();
        find.LastSkip.Should().Be(10);
        find.LastLimit.Should().Be(10);
    }

    [Fact]
    public async Task ToPagedListAsync_WithCountTotalZero_ReturnsEmptyImmediately()
    {
        var find = new InMemoryFindFluent<TestDocument>([]);
        var parameters = PaginationParameters.Create(page: 1, pageSize: 10);

        var result = await find.ToPagedListAsync(parameters, countTotal: true);

        result.Count.Should().Be(0);
        result.TotalCount.Should().Be(0);
        result.HasNextPage.Should().BeFalse();
        find.LastSkip.Should().BeNull();
    }

    [Fact]
    public async Task ToPagedListAsync_WithoutCountTotal_HasMore_TrimsExtraAndSetsHasNextPage()
    {
        var find = new InMemoryFindFluent<TestDocument>(CreateDocs(25));
        var parameters = PaginationParameters.Create(page: 1, pageSize: 10);

        var result = await find.ToPagedListAsync(parameters, countTotal: false);

        result.Count.Should().Be(10);
        result.TotalCount.Should().BeNull();
        result.HasNextPage.Should().BeTrue();
        find.LastLimit.Should().Be(11);
    }

    [Fact]
    public async Task ToPagedListAsync_WithoutCountTotal_ExactBoundary_HasNoNextPage()
    {
        var find = new InMemoryFindFluent<TestDocument>(CreateDocs(10));
        var parameters = PaginationParameters.Create(page: 1, pageSize: 10);

        var result = await find.ToPagedListAsync(parameters, countTotal: false);

        result.Count.Should().Be(10);
        result.TotalCount.Should().BeNull();
        result.HasNextPage.Should().BeFalse();
    }

    [Fact]
    public async Task ToPagedListAsync_MaxPageSize_ClampsPageSize_AndNullMaxPageSizeDoesNotClamp()
    {
        var findClamped = new InMemoryFindFluent<TestDocument>(CreateDocs(20));
        var clamped = await findClamped.ToPagedListAsync(
            PaginationParameters.Create(1, 50),
            countTotal: false,
            maxPageSize: 5);

        clamped.Count.Should().Be(5);
        clamped.PageSize.Should().Be(5);

        var findUnclamped = new InMemoryFindFluent<TestDocument>(CreateDocs(20));
        var unclamped = await findUnclamped.ToPagedListAsync(
            PaginationParameters.Create(1, 15),
            countTotal: false,
            maxPageSize: null);

        unclamped.Count.Should().Be(15);
        unclamped.PageSize.Should().Be(15);
    }

    [Fact]
    public async Task ToPagedListAsync_DefaultStructParameters_UsesDefaultPageAndSizeWithCustomFactory()
    {
        var find = new InMemoryFindFluent<TestDocument>(CreateDocs(12));
        var customFactory = Substitute.For<IPagedListFactory>();
        var expected = DefaultPagedListFactory.Instance.CreatePagedList(CreateDocs(10), null, 1, 10, true);
        customFactory.CreatePagedList(
                Arg.Any<IReadOnlyList<TestDocument>>(),
                Arg.Any<long?>(),
                1,
                10,
                true)
            .Returns(expected);

        var result = await find.ToPagedListAsync(
            default,
            countTotal: false,
            factory: customFactory);

        result.Should().BeSameAs(expected);
        customFactory.Received(1).CreatePagedList(
            Arg.Is<IReadOnlyList<TestDocument>>(l => l.Count == 10),
            null,
            1,
            10,
            true);
    }

    [Fact]
    public async Task ToPagedListAsync_OverflowSkip_ThrowsArgumentOutOfRangeException_AndExactIntMaxValueSucceeds()
    {
        var find = new InMemoryFindFluent<TestDocument>(CreateDocs(5));
        var parameters = PaginationParameters.Create(page: int.MaxValue, pageSize: 100);

        Func<Task> act = () => find.ToPagedListAsync(parameters, countTotal: false, maxPageSize: null);

        var ex = await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
        ex.Which.Message.Should().Contain("exceeds int.MaxValue");

        object boxed = PaginationParameters.Create(page: 2, pageSize: 1);
        typeof(PaginationParameters)
            .GetField("_pageSize", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(boxed, int.MaxValue);
        var exactMaxSkipParams = (PaginationParameters)boxed;

        var atMax = await find.ToPagedListAsync(exactMaxSkipParams, countTotal: false, maxPageSize: null);
        atMax.Count.Should().Be(0);
    }

    [Fact]
    public async Task ToCursorPagedListAsync_ForwardAscending_FirstAndAfterPages()
    {
        var docs = CreateDocs(15);
        var page1 = await new InMemoryFindFluent<TestDocument>(docs)
            .ToCursorPagedListAsync(x => x.Id, new CursorPaginationParameters { First = 5 }, SortDirection.Ascending);

        page1.Count.Should().Be(5);
        page1[0].Id.Should().Be(1);
        page1[4].Id.Should().Be(5);
        page1.HasPreviousPage.Should().BeFalse();
        page1.HasNextPage.Should().BeTrue();
        page1.StartCursor.Should().NotBeNullOrEmpty();
        page1.EndCursor.Should().NotBeNullOrEmpty();

        var page2 = await new InMemoryFindFluent<TestDocument>(docs)
            .ToCursorPagedListAsync(
                x => x.Id,
                new CursorPaginationParameters { First = 5, After = page1.EndCursor },
                SortDirection.Ascending);

        page2.Count.Should().Be(5);
        page2[0].Id.Should().Be(6);
        page2[4].Id.Should().Be(10);
        page2.HasPreviousPage.Should().BeTrue();
        page2.HasNextPage.Should().BeTrue();

        var page3 = await new InMemoryFindFluent<TestDocument>(docs)
            .ToCursorPagedListAsync(
                x => x.Id,
                new CursorPaginationParameters { First = 5, After = page2.EndCursor },
                SortDirection.Ascending);

        page3.Count.Should().Be(5);
        page3[0].Id.Should().Be(11);
        page3[4].Id.Should().Be(15);
        page3.HasPreviousPage.Should().BeTrue();
        page3.HasNextPage.Should().BeFalse();
    }

    [Fact]
    public async Task ToCursorPagedListAsync_WithCustomFactory_UsesProvidedFactory()
    {
        var docs = CreateDocs(10);
        var customFactory = Substitute.For<ICursorPagedListFactory>();
        var expected = DefaultPagedListFactory.Instance.CreateCursorPagedList(CreateDocs(5), null, "s", "e", false, true);
        customFactory.CreateCursorPagedList(
                Arg.Any<IReadOnlyList<TestDocument>>(),
                Arg.Any<long?>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<bool>(),
                Arg.Any<bool>())
            .Returns(expected);

        var actual = await new InMemoryFindFluent<TestDocument>(docs)
            .ToCursorPagedListAsync(
                x => x.Id,
                new CursorPaginationParameters { First = 5 },
                factory: customFactory);

        actual.Should().BeSameAs(expected);
    }

    [Fact]
    public async Task ToCursorPagedListAsync_ForwardDescending_FirstAndAfterPages()
    {
        var docs = CreateDocs(12);
        var page1 = await new InMemoryFindFluent<TestDocument>(docs)
            .ToCursorPagedListAsync(x => x.Id, new CursorPaginationParameters { First = 5 }, SortDirection.Descending);

        page1.Count.Should().Be(5);
        page1[0].Id.Should().Be(12);
        page1[4].Id.Should().Be(8);
        page1.HasPreviousPage.Should().BeFalse();
        page1.HasNextPage.Should().BeTrue();

        var page2 = await new InMemoryFindFluent<TestDocument>(docs)
            .ToCursorPagedListAsync(
                x => x.Id,
                new CursorPaginationParameters { First = 5, After = page1.EndCursor },
                SortDirection.Descending);

        page2.Count.Should().Be(5);
        page2[0].Id.Should().Be(7);
        page2[4].Id.Should().Be(3);
        page2.HasPreviousPage.Should().BeTrue();
        page2.HasNextPage.Should().BeTrue();
    }

    [Fact]
    public async Task ToCursorPagedListAsync_BackwardAscending_WithAndWithoutBefore()
    {
        var docs = CreateDocs(15);
        using var encoder = new HmacCursorEncoder("01234567890123456789012345678901");

        var lastPageNoBefore = await new InMemoryFindFluent<TestDocument>(docs)
            .ToCursorPagedListAsync(
                x => x.Id,
                new CursorPaginationParameters { Last = 5 },
                SortDirection.Ascending,
                maxPageSize: 4,
                cursorEncoder: encoder);

        lastPageNoBefore.Count.Should().Be(4);
        lastPageNoBefore[0].Id.Should().Be(12);
        lastPageNoBefore[3].Id.Should().Be(15);
        lastPageNoBefore.HasPreviousPage.Should().BeTrue();
        lastPageNoBefore.HasNextPage.Should().BeFalse();

        var prevPage = await new InMemoryFindFluent<TestDocument>(docs)
            .ToCursorPagedListAsync(
                x => x.Id,
                new CursorPaginationParameters { Last = 5, Before = lastPageNoBefore.StartCursor },
                SortDirection.Ascending,
                cursorEncoder: encoder);

        prevPage.Count.Should().Be(5);
        prevPage[0].Id.Should().Be(7);
        prevPage[4].Id.Should().Be(11);
        prevPage.HasPreviousPage.Should().BeTrue();
        prevPage.HasNextPage.Should().BeTrue();

        var earliestPage = await new InMemoryFindFluent<TestDocument>(docs)
            .ToCursorPagedListAsync(
                x => x.Id,
                new CursorPaginationParameters { Last = 10, Before = prevPage.StartCursor },
                SortDirection.Ascending,
                cursorEncoder: encoder);

        earliestPage.Count.Should().Be(6);
        earliestPage[0].Id.Should().Be(1);
        earliestPage[5].Id.Should().Be(6);
        earliestPage.HasPreviousPage.Should().BeFalse();
        earliestPage.HasNextPage.Should().BeTrue();
    }

    [Fact]
    public async Task ToCursorPagedListAsync_BackwardDescending_WithBefore()
    {
        var docs = CreateDocs(15);
        var beforeCursor = HmacCursorEncoder.DevelopmentDefault.Encode("6");

        var page = await new InMemoryFindFluent<TestDocument>(docs)
            .ToCursorPagedListAsync(
                x => x.Id,
                new CursorPaginationParameters { Last = 4, Before = beforeCursor },
                SortDirection.Descending);

        page.Count.Should().Be(4);
        page[0].Id.Should().Be(10);
        page[3].Id.Should().Be(7);
        page.HasPreviousPage.Should().BeTrue();
        page.HasNextPage.Should().BeTrue();
    }

    [Fact]
    public async Task ToCursorPagedListAsync_EmptyResultAndDefaultKeyValues_HandledCleanly()
    {
        var emptyResult = await new InMemoryFindFluent<TestDocument>([])
            .ToCursorPagedListAsync(x => x.Id, new CursorPaginationParameters { First = 5 });

        emptyResult.Count.Should().Be(0);
        emptyResult.StartCursor.Should().BeNull();
        emptyResult.EndCursor.Should().BeNull();
        emptyResult.HasPreviousPage.Should().BeFalse();
        emptyResult.HasNextPage.Should().BeFalse();

        var defaultKeyDoc = new List<TestDocument> { new() { Id = 0, Name = "Zero" } };
        var zeroKeyResult = await new InMemoryFindFluent<TestDocument>(defaultKeyDoc)
            .ToCursorPagedListAsync(x => x.Id, new CursorPaginationParameters { First = 5 });

        zeroKeyResult.Count.Should().Be(1);
        zeroKeyResult.StartCursor.Should().NotBeNullOrWhiteSpace();
        zeroKeyResult.EndCursor.Should().Be(zeroKeyResult.StartCursor);
        HmacCursorEncoder.DevelopmentDefault.Decode(zeroKeyResult.StartCursor!).Should().Be("0");
    }

    [Fact]
    public async Task MongoObjectIdPaginationExtensions_GuardsAndMockedCollectionExecution_WorksInMemory()
    {
        IMongoCollection<TestOidDocument> nullCollection = null!;
        Func<Task> actNullCollection = () => nullCollection.ToCursorPagedListAsync(
            filter: null,
            keySelector: x => x.Id,
            parameters: new CursorPaginationParameters { First = 5 });
        await actNullCollection.Should().ThrowAsync<ArgumentNullException>();

        var collection = Substitute.For<IMongoCollection<TestOidDocument>>();
        Func<Task> actNullSelector = () => collection.ToCursorPagedListAsync(
            filter: null,
            keySelector: null!,
            parameters: new CursorPaginationParameters { First = 5 });
        await actNullSelector.Should().ThrowAsync<ArgumentNullException>();

        var baseDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var oidDocs = Enumerable.Range(1, 6).Select(i => new TestOidDocument
        {
            Id = ObjectId.GenerateNewId(baseDate.AddSeconds(i)),
            Name = $"Oid {i}",
            Value = i * 10
        }).ToList();

        var docSerializer = BsonSerializer.SerializerRegistry.GetSerializer<TestOidDocument>();
        var renderArgs = new RenderArgs<TestOidDocument>(docSerializer, BsonSerializer.SerializerRegistry);
        FilterDefinition<TestOidDocument>? lastCapturedFilter = null;

        collection.DocumentSerializer.Returns(docSerializer);
        collection.Settings.Returns(new MongoCollectionSettings());
        collection.FindAsync(
                Arg.Do<FilterDefinition<TestOidDocument>>(f => lastCapturedFilter = f),
                Arg.Any<FindOptions<TestOidDocument, TestOidDocument>>(),
                Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<IAsyncCursor<TestOidDocument>>(new InMemoryAsyncCursor<TestOidDocument>(oidDocs)));

        var resWithNullFilter = await collection.ToCursorPagedListAsync(
            filter: null,
            keySelector: x => x.Id,
            parameters: new CursorPaginationParameters { First = 5 });

        resWithNullFilter.Count.Should().Be(5);
        resWithNullFilter.HasNextPage.Should().BeTrue();
        resWithNullFilter.StartCursor.Should().NotBeNullOrEmpty();
        resWithNullFilter.EndCursor.Should().NotBeNullOrEmpty();
        lastCapturedFilter!.Render(renderArgs).ElementCount.Should().Be(0);

        var explicitFilter = Builders<TestOidDocument>.Filter.Gt(x => x.Value, 10);
        var resWithExplicitFilter = await collection.ToCursorPagedListAsync(
            filter: explicitFilter,
            keySelector: x => x.Id,
            parameters: new CursorPaginationParameters { First = 5 });

        resWithExplicitFilter.Count.Should().Be(5);
        var renderedExplicit = lastCapturedFilter!.Render(renderArgs);
        renderedExplicit.Contains("Value").Should().BeTrue();
    }
}
