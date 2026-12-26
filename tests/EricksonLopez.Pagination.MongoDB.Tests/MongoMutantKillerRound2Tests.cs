// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using MongoDB.Driver.Linq;
using NSubstitute;
using Xunit;
using SortDirection = EricksonLopez.Pagination.Abstractions.SortDirection;

namespace EricksonLopez.Pagination.MongoDB.Tests;

[Collection("MongoDB")]
public sealed class MongoMutantKillerRound2Tests
{
    public enum ItemTier
    {
        Bronze = 1,
        Silver = 2,
        Gold = 3
    }

    public sealed class TestDoc
    {
        public ObjectId Id { get; set; }
        public int Group { get; set; }
        public int Seq { get; set; }
        public string Name { get; set; } = string.Empty;
        public string TenantId { get; set; } = string.Empty;
        public double Score { get; set; }
        public float Ratio { get; set; }
        public bool IsActive { get; set; }
        public ItemTier Tier { get; set; }
        public int? OptionalRank { get; set; }
    }

    public sealed class TestProjection
    {
        public int Group { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    private sealed class InMemoryCursor<T> : IAsyncCursor<T>
    {
        private readonly IReadOnlyList<T> _batch;
        private int _state;

        public InMemoryCursor(IEnumerable<T> items) => _batch = items.ToList();

        public IEnumerable<T> Current => _state == 1 ? _batch : Array.Empty<T>();

        public bool MoveNext(CancellationToken cancellationToken = default)
        {
            _state++;
            return _state == 1;
        }

        public Task<bool> MoveNextAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(MoveNext(cancellationToken));

        public void Dispose()
        {
        }
    }

    private sealed class LocalFindFluent<TDocument> : IFindFluent<TDocument, TDocument>
    {
        private readonly List<TDocument> _source;
        private int _skip;
        private int? _limit;

        public LocalFindFluent(IEnumerable<TDocument> source)
        {
            _source = source.ToList();
            Filter = Builders<TDocument>.Filter.Empty;
            Options = new FindOptions<TDocument, TDocument>();
        }

        public FilterDefinition<TDocument> Filter { get; set; }
        public FindOptions<TDocument, TDocument> Options { get; }
        public int? LastLimit { get; private set; }
        public int? LastSkip { get; private set; }
        public List<SortDefinition<TDocument>> AppliedSorts { get; } = new();

        public IFindFluent<TDocument, TDocument> As<TResult>(IBsonSerializer<TResult>? resultSerializer = null)
            => throw new NotSupportedException();

        IFindFluent<TDocument, TResult> IFindFluent<TDocument, TDocument>.As<TResult>(IBsonSerializer<TResult>? resultSerializer)
            => throw new NotSupportedException();

        public long Count(CancellationToken cancellationToken = default) => _source.Count;
        public Task<long> CountAsync(CancellationToken cancellationToken = default) => Task.FromResult(Count(cancellationToken));
        public long CountDocuments(CancellationToken cancellationToken = default) => Count(cancellationToken);
        public Task<long> CountDocumentsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Count(cancellationToken));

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
            var serializerRegistry = BsonSerializer.SerializerRegistry;
            var docSerializer = serializerRegistry.GetSerializer<TDocument>();
            var renderArgs = new RenderArgs<TDocument>(docSerializer, serializerRegistry);

            IEnumerable<TDocument> seq = _source;
            if (AppliedSorts.Count > 0)
            {
                var renderedSort = AppliedSorts[^1].Render(renderArgs);
                if (renderedSort.ElementCount > 0)
                {
                    var elem = renderedSort.GetElement(0);
                    var dir = elem.Value.ToInt32();
                    var list = seq.ToList();
                    list.Sort((a, b) =>
                    {
                        var va = a.ToBsonDocument().GetValue(elem.Name, BsonNull.Value);
                        var vb = b.ToBsonDocument().GetValue(elem.Name, BsonNull.Value);
                        var cmp = va.CompareTo(vb);
                        return dir >= 0 ? cmp : -cmp;
                    });
                    seq = list;
                }
            }

            if (_skip > 0)
            {
                seq = seq.Skip(_skip);
            }

            if (_limit.HasValue)
            {
                seq = seq.Take(_limit.Value);
            }

            return new InMemoryCursor<TDocument>(seq);
        }

        public Task<IAsyncCursor<TDocument>> ToCursorAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(ToCursor(cancellationToken));

        public string ToString(ExpressionTranslationOptions? translationOptions)
            => base.ToString() ?? string.Empty;
    }

    private sealed class SpyMongoQueryable<T> : IOrderedQueryable<T>, IAsyncCursorSource<T>
    {
        private readonly IQueryable<T> _inner;
        private readonly Action<Expression> _onCreateQuery;

        public SpyMongoQueryable(IEnumerable<T> items, Action<Expression> onCreateQuery)
        {
            _inner = items.AsQueryable();
            _onCreateQuery = onCreateQuery;
            Provider = new SpyMongoQueryProvider<T>(_inner.Provider, onCreateQuery);
        }

        public SpyMongoQueryable(IQueryable<T> inner, Action<Expression> onCreateQuery)
        {
            _inner = inner;
            _onCreateQuery = onCreateQuery;
            Provider = new SpyMongoQueryProvider<T>(_inner.Provider, onCreateQuery);
        }

        public Type ElementType => _inner.ElementType;
        public Expression Expression => _inner.Expression;
        public IQueryProvider Provider { get; }
        public IEnumerator<T> GetEnumerator() => _inner.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public IAsyncCursor<T> ToCursor(CancellationToken cancellationToken = default) => new InMemoryCursor<T>(_inner);
        public Task<IAsyncCursor<T>> ToCursorAsync(CancellationToken cancellationToken = default) => Task.FromResult<IAsyncCursor<T>>(new InMemoryCursor<T>(_inner));
    }

    private sealed class SpyMongoQueryProvider<T> : IMongoQueryProvider
    {
        private readonly IQueryProvider _inner;
        private readonly Action<Expression> _onCreateQuery;

        public SpyMongoQueryProvider(IQueryProvider inner, Action<Expression> onCreateQuery)
        {
            _inner = inner;
            _onCreateQuery = onCreateQuery;
        }

        public BsonDocument[]? LoggedStages => null;
        public IQueryable CreateQuery(Expression expression)
        {
            _onCreateQuery(expression);
            return new SpyMongoQueryable<T>(_inner.CreateQuery<T>(expression), _onCreateQuery);
        }
        public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
        {
            _onCreateQuery(expression);
            return new SpyMongoQueryable<TElement>(_inner.CreateQuery<TElement>(expression), _onCreateQuery);
        }
        public object? Execute(Expression expression) => _inner.Execute(expression);
        public TResult Execute<TResult>(Expression expression) => _inner.Execute<TResult>(expression);
        public Task<TResult> ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default) => Task.FromResult(Execute<TResult>(expression));
    }

    private sealed class CapturingCursorFactory : ICursorPagedListFactory
    {
        public int CallCount { get; private set; }

        public ICursorPagedList<T> CreateCursorPagedList<T>(
            IReadOnlyList<T> items,
            long? totalCount,
            string? startCursor,
            string? endCursor,
            bool hasPreviousPage,
            bool hasNextPage)
        {
            CallCount++;
            return CursorPagedList<T>.Create(items, startCursor, endCursor, hasPreviousPage, hasNextPage);
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
        }
    }

    private sealed class CapturingLoggerFactory : ILoggerFactory
    {
        private readonly ILogger _logger;

        public CapturingLoggerFactory(ILogger logger) => _logger = logger;

        public void AddProvider(ILoggerProvider provider) { }

        public ILogger CreateLogger(string categoryName) => _logger;

        public void Dispose() { }
    }

    private static string ComputeExpectedFnv1a(string? tenantId, Type entityType, params (string PropName, Type PropType, bool IsAsc)[] columns)
    {
        unchecked
        {
            uint hash = 2166136261u;
            const uint prime = 16777619u;

            if (!string.IsNullOrEmpty(tenantId))
            {
                foreach (char c in tenantId)
                {
                    hash ^= (byte)c;
                    hash *= prime;
                }
            }

            foreach (char c in entityType.ToString())
            {
                hash ^= (byte)c;
                hash *= prime;
            }

            foreach (var (propName, propType, isAsc) in columns)
            {
                foreach (char c in propName)
                {
                    hash ^= (byte)c;
                    hash *= prime;
                }

                foreach (char c in propType.ToString())
                {
                    hash ^= (byte)c;
                    hash *= prime;
                }

                hash ^= isAsc ? (byte)0x01 : (byte)0x00;
                hash *= prime;
            }

            return hash.ToString("X8", CultureInfo.InvariantCulture);
        }
    }

    [Fact]
    public async Task FindFluent_BoundariesEmptyAndForwardDefaults_KillMutants()
    {
        var items = new[]
        {
            new TestDoc { Id = ObjectId.GenerateNewId(), Group = 1, Name = "A" },
            new TestDoc { Id = ObjectId.GenerateNewId(), Group = 2, Name = "B" },
            new TestDoc { Id = ObjectId.GenerateNewId(), Group = 3, Name = "C" },
            new TestDoc { Id = ObjectId.GenerateNewId(), Group = 4, Name = "D" },
            new TestDoc { Id = ObjectId.GenerateNewId(), Group = 5, Name = "E" }
        };

        // 1. maxPageSize <= 0 exact message (offset & cursor)
        var fGuard = new LocalFindFluent<TestDoc>(items);
        var exOffset = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            fGuard.ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 5 }, maxPageSize: 0));
        exOffset.Message.Should().Contain("maxPageSize must be greater than or equal to 1.");

        var exCursor = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            fGuard.ToCursorPagedListAsync(x => x.Group, new CursorPaginationParameters { First = 5 }, maxPageSize: 0));
        exCursor.Message.Should().Contain("maxPageSize must be greater than or equal to 1.");

        // 2. maxPageSize == 1 succeeds on cursor overload
        var fOne = new LocalFindFluent<TestDoc>(items);
        var pageOne = await fOne.ToCursorPagedListAsync(x => x.Group, new CursorPaginationParameters { First = 5 }, maxPageSize: 1);
        pageOne.Should().ContainSingle(x => x.Group == 1);

        // 3. Empty collection with countTotal: true -> HasNextPage == false
        var fEmpty = new LocalFindFluent<TestDoc>(Array.Empty<TestDoc>());
        var emptyPage = await fEmpty.ToPagedListAsync(new PaginationParameters { Page = 1, PageSize = 5 }, countTotal: true);
        emptyPage.Should().BeEmpty();
        emptyPage.HasNextPage.Should().BeFalse();

        // 4. Page = 2, PageSize = 10, maxPageSize = 3 -> skips 3 (not 10 or 0)
        var fSkip = new LocalFindFluent<TestDoc>(items);
        var skipPage = await fSkip.ToPagedListAsync(new PaginationParameters { Page = 2, PageSize = 10 }, countTotal: false, maxPageSize: 3);
        skipPage.Select(x => x.Group).Should().Equal(4, 5);
        fSkip.LastSkip.Should().Be(3);

        // 5. Empty CursorPaginationParameters & Before = "" are forward (not backward)
        var fDefault = new LocalFindFluent<TestDoc>(items);
        var pDefault = await fDefault.ToCursorPagedListAsync(x => x.Group, new CursorPaginationParameters(), defaultPageSize: 2);
        pDefault.Select(x => x.Group).Should().Equal(1, 2);
        pDefault.HasPreviousPage.Should().BeFalse();
        pDefault.HasNextPage.Should().BeTrue();

        var fEmptyBefore = new LocalFindFluent<TestDoc>(items);
        var pEmptyBefore = await fEmptyBefore.ToCursorPagedListAsync(x => x.Group, new CursorPaginationParameters { Before = "" }, defaultPageSize: 2);
        pEmptyBefore.Select(x => x.Group).Should().Equal(1, 2);
        pEmptyBefore.HasPreviousPage.Should().BeFalse();
        pEmptyBefore.HasNextPage.Should().BeTrue();

        // 6. defaultPageSize == int.MaxValue caps probeLimit to int.MaxValue (no overflow)
        var fMax = new LocalFindFluent<TestDoc>(items);
        var pMax = await fMax.ToCursorPagedListAsync(x => x.Group, new CursorPaginationParameters(), defaultPageSize: int.MaxValue);
        fMax.LastLimit.Should().Be(int.MaxValue);
        pMax.Should().HaveCount(5);
    }

    [Fact]
    public async Task OffsetAndAsyncEnumerable_GuardsBoundariesAndSkip_KillMutants()
    {
        var items = new[]
        {
            new TestDoc { Group = 1, Name = "A" },
            new TestDoc { Group = 2, Name = "B" },
            new TestDoc { Group = 3, Name = "C" },
            new TestDoc { Group = 4, Name = "D" },
            new TestDoc { Group = 5, Name = "E" }
        };
        var query = new MockMongoQueryable<TestDoc>(items);
        var emptyQuery = new MockMongoQueryable<TestDoc>(Array.Empty<TestDoc>());
        IQueryable<TestDoc> nullQuery = null!;
        var pag = new PaginationParameters { Page = 1, PageSize = 5 };

        // 1. Null source checked BEFORE maxPageSize in AsyncEnumerable & Offset (direct + projected)
        Assert.Throws<ArgumentNullException>(() => nullQuery.ToPagedAsyncEnumerable(pag, maxPageSize: 0))
            .ParamName.Should().Be("source");
        (await Assert.ThrowsAsync<ArgumentNullException>(() => nullQuery.ToPagedListAsync(pag, maxPageSize: 0)))
            .ParamName.Should().Be("source");
        (await Assert.ThrowsAsync<ArgumentNullException>(() => nullQuery.ToPagedListAsync(x => x.Name, pag, maxPageSize: 0)))
            .ParamName.Should().Be("source");

        // 2. maxPageSize == 0 exact messages
        Assert.Throws<ArgumentOutOfRangeException>(() => query.ToPagedAsyncEnumerable(pag, maxPageSize: 0))
            .Message.Should().Contain("maxPageSize must be greater than or equal to 1.");
        (await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.ToPagedListAsync(pag, maxPageSize: 0)))
            .Message.Should().Contain("maxPageSize must be greater than or equal to 1.");
        (await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => query.ToPagedListAsync(x => x.Name, pag, maxPageSize: 0)))
            .Message.Should().Contain("maxPageSize must be greater than or equal to 1.");

        // 3. Projected Offset maxPageSize == 1 succeeds
        var projOne = await query.ToPagedListAsync(x => x.Name, pag, countTotal: false, maxPageSize: 1);
        projOne.Should().Equal("A");

        // 4. Empty countTotal == true -> HasNextPage == false (direct & projected)
        var emptyDirect = await emptyQuery.ToPagedListAsync(pag, countTotal: true);
        emptyDirect.HasNextPage.Should().BeFalse();
        var emptyProj = await emptyQuery.ToPagedListAsync(x => x.Name, pag, countTotal: true);
        emptyProj.HasNextPage.Should().BeFalse();

        // 5. Page = 2, PageSize = 10, maxPageSize = 3 -> skips 3
        var p2 = new PaginationParameters { Page = 2, PageSize = 10 };
        var directSkip = await query.ToPagedListAsync(p2, countTotal: false, maxPageSize: 3);
        directSkip.Select(x => x.Group).Should().Equal(4, 5);

        var projSkip = await query.ToPagedListAsync(x => x.Name, p2, countTotal: false, maxPageSize: 3);
        projSkip.Should().Equal("D", "E");

        var streamed = new List<int>();
        await foreach (var doc in query.ToPagedAsyncEnumerable(p2, maxPageSize: 3))
        {
            streamed.Add(doc.Group);
        }
        streamed.Should().Equal(4, 5);
    }

    [Fact]
    public async Task CursorFormattingAndObjectIdGuards_KillMutants()
    {
        // Round-trip precision "R" for double & float
        double d = 1.0d / 3.0d;
        string? formattedD = MongoCursorFormatting.FormatCursorValue(d);
        BitConverter.DoubleToInt64Bits(double.Parse(formattedD!, CultureInfo.InvariantCulture))
            .Should().Be(BitConverter.DoubleToInt64Bits(d));

        float f = 1.0f / 3.0f;
        string? formattedF = MongoCursorFormatting.FormatCursorValue(f);
        BitConverter.SingleToInt32Bits(float.Parse(formattedF!, CultureInfo.InvariantCulture))
            .Should().Be(BitConverter.SingleToInt32Bits(f));

        // Empty decoded string with TKey = string MUST throw InvalidPaginationCursorException
        var emptyEncoder = Substitute.For<ICursorEncoder>();
        emptyEncoder.DecodeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<string?>(string.Empty));
        var emptyEx = await Assert.ThrowsAsync<InvalidPaginationCursorException>(async () =>
            await MongoCursorFormatting.TryDecodeCursorAsync<string>("tok", emptyEncoder, DefaultMongoCursorDecoderRegistry.Instance, CancellationToken.None));
        emptyEx.Message.Should().Contain("Decoded cursor is empty.");

        // MongoObjectIdPaginationExtensions null guards
        IMongoCollection<TestDoc> nullCol = null!;
        var colEx = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            nullCol.ToCursorPagedListAsync(null, null!, new CursorPaginationParameters { First = 5 }));
        colEx.ParamName.Should().Be("collection");

        var mockCol = Substitute.For<IMongoCollection<TestDoc>>();
        var keyEx = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            mockCol.ToCursorPagedListAsync(null, null!, new CursorPaginationParameters { First = 5 }));
        keyEx.ParamName.Should().Be("keySelector");
    }

    [Fact]
    public async Task MongoCursorPaginationExtensions_GuardsDirectionsMaxIntAndProjected_KillMutants()
    {
        var items = new[]
        {
            new TestDoc { Group = 1, Name = "A" },
            new TestDoc { Group = 2, Name = "B" },
            new TestDoc { Group = 3, Name = "C" },
            new TestDoc { Group = 4, Name = "D" }
        };
        var query = new MockMongoQueryable<TestDoc>(items);
        var emptyQuery = new MockMongoQueryable<TestDoc>(Array.Empty<TestDoc>());
        var cur = new CursorPaginationParameters { First = 5 };

        // 1. Keyset defaultPageSize boundaries & exact message
        query.Keyset(cur, defaultPageSize: 1).Should().NotBeNull();
        Assert.Throws<ArgumentOutOfRangeException>(() => query.Keyset(cur, defaultPageSize: 0))
            .Message.Should().Contain("defaultPageSize must be greater than or equal to 1.");

        // 2. keySelector checked BEFORE maxPageSize; maxPageSize == 1 succeeds; maxPageSize == 0 exact message
        (await Assert.ThrowsAsync<ArgumentNullException>(() =>
            query.ToCursorPagedListAsync<TestDoc, int>(null!, cur, maxPageSize: 0)))
            .ParamName.Should().Be("keySelector");
        (await query.ToCursorPagedListAsync(x => x.Group, cur, maxPageSize: 1)).Should().HaveCount(1);
        (await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            query.ToCursorPagedListAsync(x => x.Group, cur, maxPageSize: 0)))
            .Message.Should().Contain("maxPageSize must be greater than or equal to 1.");

        (await Assert.ThrowsAsync<ArgumentNullException>(() =>
            query.ToCursorPagedListAsync<TestDoc, int, TestProjection>(null!, x => new TestProjection(), cur, maxPageSize: 0)))
            .ParamName.Should().Be("keySelector");
        (await query.ToCursorPagedListAsync(x => x.Group, x => new TestProjection { Group = x.Group, Name = x.Name }, cur, maxPageSize: 1))
            .Should().HaveCount(1);
        (await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            query.ToCursorPagedListAsync(x => x.Group, x => new TestProjection(), cur, maxPageSize: 0)))
            .Message.Should().Contain("maxPageSize must be greater than or equal to 1.");

        // 3. EnsureMongoProvider with null Provider -> "unknown" and full error text
        var nullProvQuery = Substitute.For<IQueryable<TestDoc>>();
        nullProvQuery.Provider.Returns((IQueryProvider)null!);
        var provEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            nullProvQuery.ToCursorPagedListAsync(x => x.Group, cur));
        provEx.Message.Should().Contain("'unknown'")
            .And.Contain("This method only supports IQueryable sources from the MongoDB LINQ provider (MongoDB.Driver).")
            .And.Contain("If you are using EF Core, use the EntityFrameworkCore extension methods instead.");

        // 4. Empty CursorPaginationParameters & Before = "" (direct + projected) + defaultPageSize = int.MaxValue
        foreach (var p in new[] { new CursorPaginationParameters(), new CursorPaginationParameters { Before = "" } })
        {
            var dPage = await query.ToCursorPagedListAsync(x => x.Group, p, defaultPageSize: 2);
            dPage.Select(x => x.Group).Should().Equal(1, 2);
            dPage.HasPreviousPage.Should().BeFalse();
            dPage.HasNextPage.Should().BeTrue();

            var pPage = await query.ToCursorPagedListAsync(
                x => x.Group,
                x => new TestProjection { Group = x.Group, Name = x.Name },
                p,
                defaultPageSize: 2);
            pPage.Select(x => x.Group).Should().Equal(1, 2);
            pPage.HasPreviousPage.Should().BeFalse();
            pPage.HasNextPage.Should().BeTrue();
        }

        var dMax = await query.ToCursorPagedListAsync(x => x.Group, new CursorPaginationParameters(), defaultPageSize: int.MaxValue);
        dMax.Should().HaveCount(4);
        var pMax = await query.ToCursorPagedListAsync(
            x => x.Group,
            x => new TestProjection { Group = x.Group, Name = x.Name },
            new CursorPaginationParameters(),
            defaultPageSize: int.MaxValue);
        pMax.Should().HaveCount(4);

        // 5. Projected: custom encoder, custom factory, Descending forward & backward, empty query
        using var customEnc = new HmacCursorEncoder("ProjectedCustomEncoderSecret_Mongo_2026!");
        var customFactory = new CapturingCursorFactory();
        var descFwd1 = await query.ToCursorPagedListAsync(
            x => x.Group,
            x => new TestProjection { Group = x.Group, Name = x.Name },
            new CursorPaginationParameters { First = 2 },
            direction: SortDirection.Descending,
            cursorEncoder: customEnc,
            factory: customFactory);
        customFactory.CallCount.Should().Be(1);
        descFwd1.Select(x => x.Group).Should().Equal(4, 3);
        descFwd1.HasPreviousPage.Should().BeFalse();
        descFwd1.HasNextPage.Should().BeTrue();
        customEnc.Decode(descFwd1.EndCursor).Should().Be("3");
        Assert.Throws<InvalidPaginationCursorException>(() => HmacCursorEncoder.DevelopmentDefault.Decode(descFwd1.EndCursor));

        var descFwd2 = await query.ToCursorPagedListAsync(
            x => x.Group,
            x => new TestProjection { Group = x.Group, Name = x.Name },
            new CursorPaginationParameters { First = 2, After = descFwd1.EndCursor },
            direction: SortDirection.Descending,
            cursorEncoder: customEnc);
        descFwd2.Select(x => x.Group).Should().Equal(2, 1);
        descFwd2.HasPreviousPage.Should().BeTrue();
        descFwd2.HasNextPage.Should().BeFalse();

        var descBack = await query.ToCursorPagedListAsync(
            x => x.Group,
            x => new TestProjection { Group = x.Group, Name = x.Name },
            new CursorPaginationParameters { Last = 2, Before = descFwd2.StartCursor },
            direction: SortDirection.Descending,
            cursorEncoder: customEnc);
        descBack.Select(x => x.Group).Should().Equal(4, 3);
        descBack.HasPreviousPage.Should().BeFalse();
        descBack.HasNextPage.Should().BeTrue();

        var projEmpty = await emptyQuery.ToCursorPagedListAsync(
            x => x.Group,
            x => new TestProjection { Group = x.Group, Name = x.Name },
            new CursorPaginationParameters { First = 2 });
        projEmpty.Should().BeEmpty();
        projEmpty.StartCursor.Should().BeNull();
        projEmpty.EndCursor.Should().BeNull();
    }

    [Fact]
    public async Task MongoKeysetBuilder_FingerprintsPrecisionEscapingTypesAndLegacyLogs_KillMutants()
    {
        var oid1 = ObjectId.GenerateNewId(new DateTime(2026, 1, 1, 0, 0, 1, DateTimeKind.Utc));
        var oid2 = ObjectId.GenerateNewId(new DateTime(2026, 1, 1, 0, 0, 2, DateTimeKind.Utc));
        var oid3 = ObjectId.GenerateNewId(new DateTime(2026, 1, 1, 0, 0, 3, DateTimeKind.Utc));
        var oid4 = ObjectId.GenerateNewId(new DateTime(2026, 1, 1, 0, 0, 4, DateTimeKind.Utc));

        var items = new[]
        {
            new TestDoc { Id = oid1, Group = 1, Seq = 1, Name = "a%7Cb", TenantId = "x", Score = 1.0d / 3.0d, Ratio = 1.0f / 3.0f, IsActive = false, Tier = ItemTier.Bronze },
            new TestDoc { Id = oid2, Group = 1, Seq = 1, Name = "a%b", TenantId = "y", Score = (1.0d / 3.0d) + 1e-15, Ratio = (1.0f / 3.0f) + 1e-7f, IsActive = false, Tier = ItemTier.Silver },
            new TestDoc { Id = oid3, Group = 1, Seq = 2, Name = null!, TenantId = "z", Score = 2.0d, Ratio = 2.0f, IsActive = true, Tier = ItemTier.Gold },
            new TestDoc { Id = oid4, Group = 2, Seq = 1, Name = "z", TenantId = "w", Score = 3.0d, Ratio = 3.0f, IsActive = true, Tier = ItemTier.Gold }
        };
        var query = new MockMongoQueryable<TestDoc>(items);
        using var encoder = new HmacCursorEncoder("MongoKeysetRound2MutantKillerSecret_2026!");

        // 1. Exact FNV-1a fingerprints across tenant, asc/desc, and non-MemberExpression
        var fpTenantAsc = query.Keyset(new CursorPaginationParameters { First = 2 }, cursorEncoder: encoder)
            .WithTenant("t1")
            .Ascending(x => x.Group)
            .GetKeysetSchemaFingerprint();
        fpTenantAsc.Should().Be(ComputeExpectedFnv1a("t1", typeof(TestDoc), ("Group", typeof(int), true)));

        var fpNoTenantDesc = query.Keyset(new CursorPaginationParameters { First = 2 }, cursorEncoder: encoder)
            .Descending(x => x.Group)
            .GetKeysetSchemaFingerprint();
        fpNoTenantDesc.Should().Be(ComputeExpectedFnv1a(null, typeof(TestDoc), ("Group", typeof(int), false)));

        var fpComputedExpr = query.Keyset(new CursorPaginationParameters { First = 2 }, cursorEncoder: encoder)
            .Ascending(x => x.Group + 0)
            .GetKeysetSchemaFingerprint();
        fpComputedExpr.Should().Be(ComputeExpectedFnv1a(null, typeof(TestDoc), (string.Empty, typeof(int), true)));

        // 2. Non-MemberExpression nullable selector -> "Property" in error message
        var nullAsc = Assert.Throws<InvalidOperationException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 2 }).Ascending(x => (int?)x.Group));
        nullAsc.Message.Should().Contain("'Property'")
            .And.Contain("is not supported because sorting with NULLs yields non-deterministic or lost rows.");

        var nullDesc = Assert.Throws<InvalidOperationException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 2 }).Descending(x => (int?)x.Group));
        nullDesc.Message.Should().Contain("'Property'");

        // 3. Exact error messages & SortBy nullable property + default asc + param name "x" + non-Mongo provider
        Assert.Throws<InvalidOperationException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 2 }).SortBy(new SortParameters { Value = "OptionalRank" }));

        var noColEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 2 }).ToCursorPagedListAsync());
        noColEx.Message.Should().Be("At least one column must be specified for keyset pagination.");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            items.AsQueryable().Keyset(new CursorPaginationParameters { First = 2 }).Ascending(x => x.Group).ToCursorPagedListAsync());

        var badSortProp = Assert.Throws<ArgumentException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 2 }).SortBy(new SortParameters { Value = "NoSuchProp" }));
        badSortProp.Message.Should().Be("Property 'NoSuchProp' not found on type 'TestDoc'.");

        var builder16 = query.Keyset(new CursorPaginationParameters { First = 2 })
            .Ascending(x => x.Group).Ascending(x => x.Seq).Ascending(x => x.Name).Ascending(x => x.TenantId)
            .Ascending(x => x.Score).Ascending(x => x.Ratio).Ascending(x => x.IsActive).Ascending(x => x.Tier)
            .Ascending(x => x.Id).Ascending(x => x.Group).Ascending(x => x.Seq).Ascending(x => x.Name)
            .Ascending(x => x.TenantId).Ascending(x => x.Score).Ascending(x => x.Ratio).Ascending(x => x.IsActive);
        var tooManySort = Assert.Throws<InvalidOperationException>(() =>
            builder16.SortBy(new SortParameters { Value = "Tier" }));
        tooManySort.Message.Should().Be("Keyset pagination supports at most 16 columns.");

        // SortBy default asc without "asc" keyword & parameter name "x"
        Expression? capturedExpr = null;
        var spyQuery = new SpyMongoQueryable<TestDoc>(items, expr => capturedExpr = expr);
        var sortDefaultAsc = await spyQuery.Keyset(new CursorPaginationParameters { First = 2 }, cursorEncoder: encoder)
            .SortBy(new SortParameters { Value = "Seq" })
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        sortDefaultAsc.Select(x => x.Id).Should().Equal(oid1, oid2);
        capturedExpr!.ToString().Should().Contain("x => x.Seq");

        // 4. Empty query -> StartCursor == null, EndCursor == null; custom factory + empty params + Before="" + int.MaxValue
        var emptyQuery = new MockMongoQueryable<TestDoc>(Array.Empty<TestDoc>());
        var emptyPage = await emptyQuery.Keyset(new CursorPaginationParameters { First = 2 }, cursorEncoder: encoder)
            .Ascending(x => x.Group)
            .ToCursorPagedListAsync();
        emptyPage.StartCursor.Should().BeNull();
        emptyPage.EndCursor.Should().BeNull();

        var customFactory = new CapturingCursorFactory();
        foreach (var p in new[] { new CursorPaginationParameters(), new CursorPaginationParameters { Before = "" } })
        {
            var pageFwd = await query.Keyset(p, defaultPageSize: 2, cursorEncoder: encoder)
                .Ascending(x => x.Id)
                .ToCursorPagedListAsync(customFactory);
            pageFwd.Select(x => x.Id).Should().Equal(oid1, oid2);
        }
        customFactory.CallCount.Should().Be(2);

        var maxPage = await query.Keyset(new CursorPaginationParameters(), defaultPageSize: int.MaxValue, cursorEncoder: encoder)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        maxPage.Should().HaveCount(4);

        // 5. 3-column keyset tie-breaker across Group == 1 && Seq == 1 -> equalityChain tested!
        var tri1 = await query.Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: encoder)
            .Ascending(x => x.Group)
            .Ascending(x => x.Seq)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        tri1.Single().Id.Should().Be(oid1);

        var tri2 = await query.Keyset(new CursorPaginationParameters { First = 2, After = tri1.EndCursor }, cursorEncoder: encoder)
            .Ascending(x => x.Group)
            .Ascending(x => x.Seq)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        tri2.Select(x => x.Id).Should().Equal(oid2, oid3);

        // 6. Enum backward (Before) & Descending After
        var enumFwd = await query.Keyset(new CursorPaginationParameters { First = 2 }, cursorEncoder: encoder)
            .Ascending(x => x.Tier)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        var enumNext = await query.Keyset(new CursorPaginationParameters { First = 2, After = enumFwd.EndCursor }, cursorEncoder: encoder)
            .Ascending(x => x.Tier)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        var enumBack = await query.Keyset(new CursorPaginationParameters { Last = 2, Before = enumNext.StartCursor }, cursorEncoder: encoder)
            .Ascending(x => x.Tier)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        enumBack.Select(x => x.Id).Should().Equal(oid1, oid2);

        var enumDesc1 = await query.Keyset(new CursorPaginationParameters { First = 2 }, cursorEncoder: encoder)
            .Descending(x => x.Tier)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        var enumDesc2 = await query.Keyset(new CursorPaginationParameters { First = 2, After = enumDesc1.EndCursor }, cursorEncoder: encoder)
            .Descending(x => x.Tier)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        enumDesc2.Select(x => x.Id).Should().Equal(oid2, oid1);

        // 7. bool (IComparable<bool> without '<') forward & backward with exact item assertions
        var boolQuery = new MockMongoQueryable<TestDoc>(new[] { items[0], items[2] });
        var boolFwd1 = await boolQuery.Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: encoder)
            .Ascending(x => x.IsActive)
            .ToCursorPagedListAsync();
        boolFwd1.Single().Id.Should().Be(oid1);

        var boolFwd2 = await boolQuery.Keyset(new CursorPaginationParameters { First = 1, After = boolFwd1.EndCursor }, cursorEncoder: encoder)
            .Ascending(x => x.IsActive)
            .ToCursorPagedListAsync();
        boolFwd2.Single().Id.Should().Be(oid3);

        var boolBack = await boolQuery.Keyset(new CursorPaginationParameters { Last = 1, Before = boolFwd2.StartCursor }, cursorEncoder: encoder)
            .Ascending(x => x.IsActive)
            .ToCursorPagedListAsync();
        boolBack.Single().Id.Should().Be(oid1);

        // 8. float & double "R" precision round-trip in Keyset
        var float1 = await query.Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: encoder)
            .Ascending(x => x.Ratio)
            .ToCursorPagedListAsync();
        var float2 = await query.Keyset(new CursorPaginationParameters { First = 1, After = float1.EndCursor }, cursorEncoder: encoder)
            .Ascending(x => x.Ratio)
            .ToCursorPagedListAsync();
        float2.Single().Id.Should().Be(oid2);

        var double1 = await query.Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: encoder)
            .Ascending(x => x.Score)
            .ToCursorPagedListAsync();
        var double2 = await query.Keyset(new CursorPaginationParameters { First = 1, After = double1.EndCursor }, cursorEncoder: encoder)
            .Ascending(x => x.Score)
            .ToCursorPagedListAsync();
        double2.Single().Id.Should().Be(oid2);

        // 9. Escaping "%7C" and null string key property ("")
        var rawPayloads = new List<string>();
        var passthroughEncoder = Substitute.For<ICursorEncoder>();
        passthroughEncoder.Encode(Arg.Any<string>()).Returns(ci =>
        {
            var s = ci.Arg<string>();
            rawPayloads.Add(s);
            return s;
        });
        passthroughEncoder.DecodeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ci => ValueTask.FromResult<string?>(ci.Arg<string>()));

        var nullNamePage = await query.Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: passthroughEncoder)
            .Ascending(x => x.Name)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        // items sorted: null! ("") first
        nullNamePage.Single().Id.Should().Be(oid3);
        rawPayloads[0].Should().EndWith($"||{oid3}");

        var escapeQuery = new MockMongoQueryable<TestDoc>(new[] { items[0], items[1], items[3] });
        var escapePage1 = await escapeQuery.Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: passthroughEncoder)
            .Ascending(x => x.Name)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        escapePage1.Single().Name.Should().Be("a%7Cb");
        rawPayloads[^1].Should().Contain("|a%257Cb|");

        var escapePage2 = await escapeQuery.Keyset(new CursorPaginationParameters { First = 1, After = escapePage1.EndCursor }, cursorEncoder: passthroughEncoder)
            .Ascending(x => x.Name)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync();
        escapePage2.Single().Name.Should().Be("a%b");

        // 10. 4096 boundary vs 4097 (both opaque & decoded) using passthrough valid cursor
        var fpName = escapeQuery.Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: passthroughEncoder)
            .Ascending(x => x.Name)
            .GetKeysetSchemaFingerprint();
        string prefix = $"M|v2|{fpName}|";
        string valid4096 = prefix + new string('a', 4096 - prefix.Length);
        valid4096.Length.Should().Be(4096);
        var ok4096 = await escapeQuery.Keyset(new CursorPaginationParameters { First = 1, After = valid4096 }, cursorEncoder: passthroughEncoder)
            .Ascending(x => x.Name)
            .ToCursorPagedListAsync();
        ok4096.Should().NotBeNull();

        string valid4097Opaque = prefix + new string('a', 4097 - prefix.Length);
        var exOpaque4097 = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 1, After = valid4097Opaque }, cursorEncoder: passthroughEncoder)
                .Ascending(x => x.Name)
                .ToCursorPagedListAsync());
        exOpaque4097.Message.Should().Be("Cursor exceeds maximum allowed length of 4096 characters.");

        // Short opaque token decodes to 4097-char valid cursor -> hits decoded.Length > 4096
        var bigDecodeEncoder = Substitute.For<ICursorEncoder>();
        bigDecodeEncoder.DecodeAsync("short-tok", Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<string?>(valid4097Opaque));
        var exDecoded4097 = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 1, After = "short-tok" }, cursorEncoder: bigDecodeEncoder)
                .Ascending(x => x.Name)
                .ToCursorPagedListAsync());
        exDecoded4097.Message.Should().Be("Decoded cursor exceeds maximum allowed length of 4096 characters.");

        // 11. S| prefix rejected even on 2 string columns with acceptLegacyCursors = true
        var exSingle = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 1, After = "S|abc" }, cursorEncoder: passthroughEncoder, acceptLegacyCursors: true)
                .Ascending(x => x.Name)
                .Ascending(x => x.TenantId)
                .ToCursorPagedListAsync());
        exSingle.Message.Should().Be("Cursor format is invalid. Expected a multi-column keyset cursor, but received a single-column cursor.");

        // 12. Legacy M|1 and unprefixed "1" error messages (default vs WithTenant)
        var exM1Default = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 1, After = "M|1" }, cursorEncoder: passthroughEncoder)
                .Ascending(x => x.Group)
                .ToCursorPagedListAsync());
        exM1Default.Message.Should().Be("Legacy v1 cursor format is not accepted. Set AcceptLegacyCursors = true to re-enable.");

        var exM1Tenant = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 1, After = "M|1" }, cursorEncoder: passthroughEncoder, acceptLegacyCursors: true)
                .WithTenant("t1")
                .Ascending(x => x.Group)
                .ToCursorPagedListAsync());
        exM1Tenant.Message.Should().Be("Legacy v1 cursors are unconditionally forbidden when tenant isolation (WithTenant) is active.");

        var exUnprefDefault = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 1, After = "1" }, cursorEncoder: passthroughEncoder)
                .Ascending(x => x.Group)
                .ToCursorPagedListAsync());
        exUnprefDefault.Message.Should().Be("Legacy v1 cursor format is not accepted. Set AcceptLegacyCursors = true to re-enable.");

        var exUnprefTenant = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 1, After = "1" }, cursorEncoder: passthroughEncoder, acceptLegacyCursors: true)
                .WithTenant("t1")
                .Ascending(x => x.Group)
                .ToCursorPagedListAsync());
        exUnprefTenant.Message.Should().Be("Legacy v1 cursors are unconditionally forbidden when tenant isolation (WithTenant) is active.");

        // 13. Too many parts, wrong fp, bad ObjectId, bad int exact messages
        var fpGroup = query.Keyset(new CursorPaginationParameters { First = 1 }, cursorEncoder: passthroughEncoder)
            .Ascending(x => x.Group)
            .GetKeysetSchemaFingerprint();
        var exParts = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 1, After = $"M|v2|{fpGroup}|1|extra" }, cursorEncoder: passthroughEncoder)
                .Ascending(x => x.Group)
                .ToCursorPagedListAsync());
        exParts.Message.Should().Be("Cursor has 3 parts but keyset expects 2.");

        var exWrongFp = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 1, After = "M|v2|00000000|1" }, cursorEncoder: passthroughEncoder)
                .Ascending(x => x.Group)
                .ToCursorPagedListAsync());
        exWrongFp.Message.Should().Be("Cursor was generated for a different keyset and cannot be used here.");

        var exBadOid = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 1, After = "bad-oid" }, cursorEncoder: passthroughEncoder, acceptLegacyCursors: true)
                .Ascending(x => x.Id)
                .ToCursorPagedListAsync());
        exBadOid.Message.Should().Be("Could not convert cursor part 'bad-oid' to ObjectId.");

        var exBadInt = await Assert.ThrowsAsync<InvalidPaginationCursorException>(() =>
            query.Keyset(new CursorPaginationParameters { First = 1, After = $"M|v2|{fpGroup}|not-int" }, cursorEncoder: passthroughEncoder)
                .Ascending(x => x.Group)
                .ToCursorPagedListAsync());
        exBadInt.Message.Should().Be("Could not convert cursor part 'not-int' to Int32.");

        // 14. Legacy logging & meter telemetry (M|1 & unprefixed "1")
        var originalLoggerFactory = PaginationDiagnostics.LoggerFactory;
        var capturingLogger = new CapturingLogger<MongoKeysetBuilder<TestDoc>>();
        using var capturingLoggerFactory = new CapturingLoggerFactory(capturingLogger);

        long counterDelta = 0;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (inst, l) =>
        {
            if (inst.Meter.Name == "EricksonLopez.Pagination")
            {
                l.EnableMeasurementEvents(inst);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, val, _, _) => Interlocked.Add(ref counterDelta, val));
        listener.Start();

        try
        {
            PaginationDiagnostics.LoggerFactory = capturingLoggerFactory;

            await query.Keyset(new CursorPaginationParameters { First = 1, After = "M|1" }, cursorEncoder: passthroughEncoder, acceptLegacyCursors: true)
                .Ascending(x => x.Group)
                .ToCursorPagedListAsync();
            await query.Keyset(new CursorPaginationParameters { First = 1, After = "1" }, cursorEncoder: passthroughEncoder, acceptLegacyCursors: true)
                .Ascending(x => x.Group)
                .ToCursorPagedListAsync();
        }
        finally
        {
            PaginationDiagnostics.LoggerFactory = originalLoggerFactory;
        }

        capturingLogger.Messages.Should().Contain("A legacy v1 MongoDB keyset cursor was parsed. Consider migrating all consumers to v2 cursors.");
        capturingLogger.Messages.Should().Contain("A legacy unprefixed MongoDB keyset cursor was parsed. Consider migrating all consumers to v2 cursors.");
        counterDelta.Should().BeGreaterThanOrEqualTo(2);
    }

    [Fact]
    public void MongoQueryableFilterExtensions_ApplySortEdgeCases_KillMutants()
    {
        var items = new[]
        {
            new TestDoc { Group = 2, Seq = 1, Name = "B" },
            new TestDoc { Group = 1, Seq = 2, Name = "A" },
            new TestDoc { Group = 3, Seq = 3, Name = "C" }
        };
        var query = new MockMongoQueryable<TestDoc>(items);

        // 1. Unknown property exact message
        var badEx = Assert.Throws<InvalidOperationException>(() =>
            query.ApplySort(new SortParameters { Value = "MissingProp" }));
        badEx.Message.Should().Be("Field 'MissingProp' not found on type 'TestDoc'.");

        // 2. Parameter name "x" in expression
        var sorted = query.ApplySort(new SortParameters { Value = "Seq asc" });
        sorted.Expression.ToString().Should().Contain("x => x.Seq");

        // 3. Empty comma-only sortBy (" , , ") falls back to defaultSort in Asc and Desc
        var blankSort = new SortParameters { Value = " , , " };
        var fallbackAsc = query.ApplySort(blankSort, SortDirection.Ascending, defaultSort: x => x.Group).ToList();
        fallbackAsc.Select(x => x.Group).Should().Equal(1, 2, 3);

        var fallbackDesc = query.ApplySort(blankSort, SortDirection.Descending, defaultSort: x => x.Group).ToList();
        fallbackDesc.Select(x => x.Group).Should().Equal(3, 2, 1);

        // 4. Empty comma-only sortBy with null defaultSort returns original order
        var fallbackNull = query.ApplySort(blankSort, SortDirection.Ascending, defaultSort: null).ToList();
        fallbackNull.Select(x => x.Group).Should().Equal(2, 1, 3);

        // 5. Valid sortBy with non-null defaultSort uses sortBy (does NOT overwrite with defaultSort)
        var nonEmptyWithDefault = query.ApplySort(
            new SortParameters { Value = "Seq desc" },
            SortDirection.Ascending,
            defaultSort: x => x.Group).ToList();
        nonEmptyWithDefault.Select(x => x.Seq).Should().Equal(3, 2, 1);
    }
}
