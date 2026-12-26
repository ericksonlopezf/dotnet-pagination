// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.AspNetCore;
using EricksonLopez.Pagination.EntityFrameworkCore;
using EricksonLopez.Pagination.MongoDB;
using EricksonLopez.Pagination.Showcase.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using NSubstitute;

namespace EricksonLopez.Pagination.Showcase.Levels;

public sealed class Level11_ComprehensiveApiCoverageGate : ILevel
{
    public int LevelNumber => 11;
    public string Title => "Comprehensive Public API Coverage Gate (All Remaining Overloads & Binders)";

    public async Task RunAsync()
    {
        byte[] keyBytes = ShowcaseCryptoHelper.CreateEphemeralKeyBytes();
        string keyString = ShowcaseCryptoHelper.CreateEphemeralKeyString();

        // 1. All 3 HmacCursorEncoder constructors (string, byte[], ReadOnlySpan<byte>)
        using var encStr = new HmacCursorEncoder(keyString);
        using var encBytes = new HmacCursorEncoder(keyBytes);
        using var encSpan = new HmacCursorEncoder(keyBytes.AsSpan());

        if (encStr.IsDevelopmentDefault || encBytes.IsDevelopmentDefault || encSpan.IsDevelopmentDefault)
        {
            throw new InvalidOperationException("Ephemeral key encoder unexpectedly flagged IsDevelopmentDefault.");
        }

        // 2. Deliberate educational contrast of legacy/insecure encoders under narrow PAG008 pragma
#pragma warning disable PAG008
        ICursorEncoder base64Enc = Base64CursorEncoder.Default;
        string? b64Tok = base64Enc.Encode("101");
        string? b64DecSync = base64Enc.Decode(b64Tok);
        string? b64Dec = await base64Enc.DecodeAsync(b64Tok);
        ICursorEncoder devDefault = HmacCursorEncoder.DevelopmentDefault;
        _ = devDefault.Encode("101");
#pragma warning restore PAG008

        // 3. All CursorPaginationParametersExtensions (sync & async, struct, string, reference, TryDecode)
        var afterInt = new CursorPaginationParameters { After = encBytes.Encode("77") };
        var beforeInt = new CursorPaginationParameters { Before = encBytes.Encode("88") };
        var afterStr = new CursorPaginationParameters { After = encBytes.Encode("alpha-cursor") };
        var beforeStr = new CursorPaginationParameters { Before = encBytes.Encode("omega-cursor") };

        int? d1 = afterInt.DecodeAfter<int>(encBytes);
        int? d2 = beforeInt.DecodeBefore<int>(encBytes);
        int? d3 = await afterInt.DecodeAfterAsync<int>(encBytes);
        int? d4 = await beforeInt.DecodeBeforeAsync<int>(encBytes);

        string? s1 = afterStr.DecodeAfterString(encBytes);
        string? s2 = beforeStr.DecodeBeforeString(encBytes);
        string? s3 = await afterStr.DecodeAfterStringAsync(encBytes);
        string? s4 = await beforeStr.DecodeBeforeStringAsync(encBytes);

        string? r1 = afterStr.DecodeAfterReference<string>(encBytes);
        string? r2 = beforeStr.DecodeBeforeReference<string>(encBytes);
        string? r3 = await afterStr.DecodeAfterReferenceAsync<string>(encBytes);
        string? r4 = await beforeStr.DecodeBeforeReferenceAsync<string>(encBytes);

        bool t1 = afterInt.TryDecodeAfter<int>(out int t1Val, encBytes);
        bool t2 = beforeInt.TryDecodeBefore<int>(out int t2Val, encBytes);

        // 4. RawCursorValue operators
        var rawA = new RawCursorValue("cursor-a");
        var rawB = new RawCursorValue("cursor-a");
        var rawC = new RawCursorValue("cursor-c");
        if (!(rawA == rawB) || !(rawA != rawC) || !rawA.Equals((object)rawB))
        {
            throw new InvalidOperationException("RawCursorValue equality operators failed.");
        }

        // 5. All 4 ASP.NET Core ModelBinders + Provider
        await VerifyAllModelBindersAsync();

        // 6. KeysetBuilder<T> string property overloads & EF ToPagedListAsync(filter, sort, parameters)
        using var db = ShowcaseDbContext.CreateSeeded(nameof(Level11_ComprehensiveApiCoverageGate));
        var strKeyset = EricksonLopez.Pagination.EntityFrameworkCore.QueryableExtensions
            .Keyset(db.Products.AsNoTracking(), new CursorPaginationParameters { First = 5 }, cursorEncoder: encBytes)
            .Ascending("Category", ["Category", "Id"])
            .Descending("Price", ["Price", "Id"])
            .SortBy(SortParameters.From("Id asc"), ["Id"]);
        var strKeysetPage = await strKeyset.ToCursorPagedListAsync();
        string fp = strKeyset.GetKeysetSchemaFingerprint();

        var comboNonProjected = await EricksonLopez.Pagination.EntityFrameworkCore.QueryableExtensions
            .ToPagedListAsync(db.Products.AsNoTracking(), FilterParameters.From("Category=Cloud"), SortParameters.From("Id asc"), new PaginationParameters(1, 5));

        // EF QueryableExtensions overloads accepting IPaginationOptions and defaultSort
        IPaginationOptions efOpts = new PaginationCoreOptions
        {
            DefaultPageSize = 5,
            MaxPageSize = 25,
            MaxFilterComplexity = 10,
            MaxFilterStringLength = 512,
            MaxFilterValueLength = 100,
            MaxPropertyDepth = 3
        };

        var defaultSortedEf = await EricksonLopez.Pagination.EntityFrameworkCore.QueryableExtensions
            .ApplySort(db.Products.AsNoTracking(), SortParameters.Empty, EricksonLopez.Pagination.Abstractions.SortDirection.Descending, defaultSort: p => p.Id)
            .Take(2)
            .ToListAsync();
        var efOptsOffset = await EricksonLopez.Pagination.EntityFrameworkCore.QueryableExtensions
            .ToPagedListAsync(db.Products.AsNoTracking().OrderBy(p => p.Id), new PaginationParameters(1, 5), options: efOpts);
        var efOptsProjected = await EricksonLopez.Pagination.EntityFrameworkCore.QueryableExtensions
            .ToPagedListAsync(db.Products.AsNoTracking().OrderBy(p => p.Id), p => p.Name, new PaginationParameters(1, 5), options: efOpts);
        var efOptsFilteredOffset = await EricksonLopez.Pagination.EntityFrameworkCore.QueryableExtensions
            .ToPagedListAsync(db.Products.AsNoTracking(), FilterParameters.From("Category=Cloud"), SortParameters.From("Id asc"), new PaginationParameters(1, 5), options: efOpts);
        var efOptsNoCount = await EricksonLopez.Pagination.EntityFrameworkCore.QueryableExtensions
            .ToPagedListWithoutCountAsync(db.Products.AsNoTracking().OrderBy(p => p.Id), new PaginationParameters(1, 5), options: efOpts);
        var efOptsNoCountProj = await EricksonLopez.Pagination.EntityFrameworkCore.QueryableExtensions
            .ToPagedListWithoutCountAsync(db.Products.AsNoTracking().OrderBy(p => p.Id), p => p.Name, new PaginationParameters(1, 5), options: efOpts);

        int efOptsBatchedTotal = 0;
        await foreach (var batch in EricksonLopez.Pagination.EntityFrameworkCore.QueryableExtensions
            .ToPagedListBatchedAsync(db.Products.AsNoTracking().OrderBy(p => p.Id), batchSize: 60, options: efOpts))
        {
            efOptsBatchedTotal += batch.Count;
        }

        int efOptsStreamCount = 0;
        await foreach (var _ in EricksonLopez.Pagination.EntityFrameworkCore.QueryableExtensions
            .ToPagedAsyncEnumerable(db.Products.AsNoTracking().OrderBy(p => p.Id), new PaginationParameters(1, 5), options: efOpts))
        {
            efOptsStreamCount++;
        }

        int efOptsFilterCount = await EricksonLopez.Pagination.EntityFrameworkCore.QueryableExtensions
            .ApplyFilter(db.Products.AsNoTracking(), FilterParameters.From("Category=Cloud"), options: efOpts)
            .CountAsync();

        var rawCursorResponse = strKeysetPage.ToCursorPagedResponse(p => new RawCursorValue($"{p.Id}"), encBytes);

        // 7. Remaining MongoDB overloads (MongoObjectIdPaginationExtensions, MongoAsyncEnumerableExtensions, MongoOffsetPaginationExtensions, MongoCursorPaginationExtensions, MongoKeysetBuilder)
        await VerifyRemainingMongoSurfaceAsync(encBytes);

        if (b64DecSync != "101" || b64Dec != "101" || d1 != 77 || d2 != 88 || d3 != 77 || d4 != 88 ||
            s1 != "alpha-cursor" || s2 != "omega-cursor" || s3 != "alpha-cursor" || s4 != "omega-cursor" ||
            r1 != "alpha-cursor" || r2 != "omega-cursor" || r3 != "alpha-cursor" || r4 != "omega-cursor" ||
            !t1 || t1Val != 77 || !t2 || t2Val != 88 ||
            strKeysetPage.Count == 0 || string.IsNullOrEmpty(fp) ||
            comboNonProjected.Count == 0 || rawCursorResponse.Edges.Count == 0 ||
            defaultSortedEf.Count != 2 || defaultSortedEf[0].Id <= defaultSortedEf[1].Id ||
            efOptsOffset.Count != 5 || efOptsProjected.Count != 5 || efOptsFilteredOffset.Count != 5 ||
            efOptsNoCount.TotalCount is not null || efOptsNoCountProj.TotalCount is not null ||
            efOptsBatchedTotal != 120 || efOptsStreamCount != 5 || efOptsFilterCount == 0)
        {
            throw new InvalidOperationException("Level 11 comprehensive API coverage verification failed.");
        }

        Console.WriteLine($"  Async Decoders : after={d3}, before={d4}, refAfter={r3}, refBefore={r4}");
        Console.WriteLine($"  String Keyset  : count={strKeysetPage.Count}, fingerprint={fp}");
    }

    private static async Task VerifyAllModelBindersAsync()
    {
        var coreSnapshot = Substitute.For<IOptionsSnapshot<PaginationCoreOptions>>();
        coreSnapshot.Value.Returns(new PaginationCoreOptions { DefaultPageSize = 10, MaxPageSize = 100 });
        var aspSnapshot = Substitute.For<IOptionsSnapshot<PaginationAspNetCoreOptions>>();
        aspSnapshot.Value.Returns(new PaginationAspNetCoreOptions { ClampPageSizeToMax = false });

        var pBinder = new PaginationParametersModelBinder(coreSnapshot, NullLogger<PaginationParametersModelBinder>.Instance, aspSnapshot);
        var pBinderShort = new PaginationParametersModelBinder(coreSnapshot, NullLogger<PaginationParametersModelBinder>.Instance);
        var cBinder = new CursorPaginationParametersModelBinder(coreSnapshot, aspSnapshot);
        var cBinderShort = new CursorPaginationParametersModelBinder(coreSnapshot);
        var fBinder = new FilterParametersModelBinder(coreSnapshot);
        var sBinder = new SortParametersModelBinder(coreSnapshot);

        await pBinder.BindModelAsync(CreateBindingContext(typeof(PaginationParameters), "?page=2&pageSize=15"));
        await pBinderShort.BindModelAsync(CreateBindingContext(typeof(PaginationParameters), "?page=1&pageSize=10"));
        await cBinder.BindModelAsync(CreateBindingContext(typeof(CursorPaginationParameters), "?first=10&after=tok"));
        await cBinderShort.BindModelAsync(CreateBindingContext(typeof(CursorPaginationParameters), "?last=5&before=tok"));
        await fBinder.BindModelAsync(CreateBindingContext(typeof(FilterParameters), "?filter=Name~=Catalog"));
        await sBinder.BindModelAsync(CreateBindingContext(typeof(SortParameters), "?sortBy=Id asc"));

        var provider = new PaginationParametersModelBinderProvider();
        var providerCtx = Substitute.For<ModelBinderProviderContext>();
        providerCtx.Metadata.Returns(Substitute.For<ModelMetadata>(ModelMetadataIdentity.ForType(typeof(PaginationParameters))));
        if (provider.GetBinder(providerCtx) is null)
        {
            throw new InvalidOperationException("PaginationParametersModelBinderProvider returned null.");
        }
    }

    private static DefaultModelBindingContext CreateBindingContext(Type modelType, string queryString)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.QueryString = new QueryString(queryString);
        var actionContext = new ActionContext { HttpContext = httpContext };
        var valueProvider = new QueryStringValueProvider(BindingSource.Query, httpContext.Request.Query, System.Globalization.CultureInfo.InvariantCulture);

        return new DefaultModelBindingContext
        {
            ActionContext = actionContext,
            ModelMetadata = new EmptyModelMetadataProvider().GetMetadataForType(modelType),
            ValueProvider = valueProvider,
            ModelName = string.Empty
        };
    }

    private static async Task VerifyRemainingMongoSurfaceAsync(ICursorEncoder encoder)
    {
        var docs = new List<ShowcaseMongoDocument>
        {
            new() { Id = ObjectId.GenerateNewId(), Sequence = 1, Name = "M1", Price = 10m },
            new() { Id = ObjectId.GenerateNewId(), Sequence = 2, Name = "M2", Price = 20m }
        };

        // MongoObjectIdPaginationExtensions: IMongoCollection.Find invokes collection.FindAsync internally
        var collection = Substitute.For<IMongoCollection<ShowcaseMongoDocument>>();
        collection.FindAsync(
                Arg.Any<FilterDefinition<ShowcaseMongoDocument>>(),
                Arg.Any<FindOptions<ShowcaseMongoDocument, ShowcaseMongoDocument>>(),
                Arg.Any<System.Threading.CancellationToken>())
            .Returns(_ => Task.FromResult<IAsyncCursor<ShowcaseMongoDocument>>(new InMemoryMongoCursor<ShowcaseMongoDocument>(docs)));

        Func<IMongoCollection<ShowcaseMongoDocument>, FilterDefinition<ShowcaseMongoDocument>?, Expression<Func<ShowcaseMongoDocument, ObjectId>>, CursorPaginationParameters, EricksonLopez.Pagination.Abstractions.SortDirection, int, int?, ICursorEncoder?, ICursorPagedListFactory?, ICursorDecoderRegistry?, CancellationToken, Task<ICursorPagedList<ShowcaseMongoDocument>>> oidFn =
            MongoObjectIdPaginationExtensions.ToCursorPagedListAsync;
        var oidPage = await oidFn(
            collection,
            Builders<ShowcaseMongoDocument>.Filter.Empty,
            d => d.Id,
            new CursorPaginationParameters { First = 2 },
            EricksonLopez.Pagination.Abstractions.SortDirection.Ascending,
            10,
            null,
            encoder,
            null,
            null,
            CancellationToken.None);

        // MongoAsyncEnumerableExtensions
        var asyncSource = new InMemoryMongoAsyncQueryable<ShowcaseMongoDocument>(docs);
        int streamed = 0;
        await foreach (var _ in MongoAsyncEnumerableExtensions.ToPagedAsyncEnumerable(asyncSource, new PaginationParameters(1, 2)))
        {
            streamed++;
        }

        // MongoOffsetPaginationExtensions: all 4 overloads (uncounted live execution via IAsyncCursorSource + maxPageSize guard)
        var mongoOffset1 = await MongoOffsetPaginationExtensions.ToPagedListAsync(
            asyncSource,
            new PaginationParameters(1, 2),
            countTotal: false);
        var mongoOffset2 = await MongoOffsetPaginationExtensions.ToPagedListAsync(
            asyncSource,
            d => d.Name,
            new PaginationParameters(1, 2),
            countTotal: false);
        var mongoOffset3 = await MongoOffsetPaginationExtensions.ToPagedListAsync(
            asyncSource,
            FilterParameters.From("Price>=10"),
            SortParameters.From("Sequence asc"),
            new PaginationParameters(1, 2),
            countTotal: false);
        var mongoOffset4 = await MongoOffsetPaginationExtensions.ToPagedListAsync(
            asyncSource,
            FilterParameters.From("Price>=10"),
            SortParameters.From("Sequence asc"),
            d => d.Name,
            new PaginationParameters(1, 2),
            countTotal: false);

        bool mongoMaxPageGuardTriggered = false;
        try
        {
            _ = await MongoOffsetPaginationExtensions.ToPagedListAsync(asyncSource, new PaginationParameters(1, 2), countTotal: false, maxPageSize: 0);
        }
        catch (ArgumentOutOfRangeException)
        {
            mongoMaxPageGuardTriggered = true;
        }

        // MongoCursorPaginationExtensions projected overload & MongoKeysetBuilder string/SortBy overloads + provider guard
        bool mongoProjectedGuardTriggered = false;
        try
        {
            _ = await MongoCursorPaginationExtensions.ToCursorPagedListAsync<ShowcaseMongoDocument, int, string>(
                asyncSource,
                d => d.Sequence,
                d => d.Name,
                new CursorPaginationParameters { First = 2 },
                cursorEncoder: encoder);
        }
        catch (InvalidOperationException)
        {
            mongoProjectedGuardTriggered = true;
        }

        var mongoStringKeyset = MongoCursorPaginationExtensions.Keyset(asyncSource, new CursorPaginationParameters { First = 2 }, cursorEncoder: encoder)
            .Ascending("Sequence", ["Sequence", "Name"])
            .Descending("Price", ["Price"])
            .SortBy(SortParameters.From("Name asc"), ["Name"]);
        string mongoKeysetFp = mongoStringKeyset.GetKeysetSchemaFingerprint();

        bool mongoKeysetGuardTriggered = false;
        try
        {
#pragma warning disable PAG006 // cursorEncoder is configured via Keyset(..., cursorEncoder: encoder) above
            _ = await mongoStringKeyset.ToCursorPagedListAsync();
#pragma warning restore PAG006
        }
        catch (InvalidOperationException)
        {
            mongoKeysetGuardTriggered = true;
        }

        if (oidPage.Count != 2 || streamed != 2 ||
            mongoOffset1.Count != 2 || mongoOffset2.Count != 2 || mongoOffset3.Count != 2 || mongoOffset4.Count != 2 ||
            !mongoMaxPageGuardTriggered || !mongoProjectedGuardTriggered ||
            string.IsNullOrEmpty(mongoKeysetFp) || !mongoKeysetGuardTriggered)
        {
            throw new InvalidOperationException("MongoDB ObjectId, Offset, Cursor, or AsyncEnumerable verification failed.");
        }
    }

    private sealed class InMemoryMongoAsyncQueryable<T> : IOrderedQueryable<T>, IQueryProvider, IAsyncCursorSource<T>
    {
        private readonly EnumerableQuery<T> _inner;
        public InMemoryMongoAsyncQueryable(IEnumerable<T> items) => _inner = new EnumerableQuery<T>(items);
        private InMemoryMongoAsyncQueryable(System.Linq.Expressions.Expression expression) => _inner = new EnumerableQuery<T>(expression);

        public Type ElementType => typeof(T);
        public System.Linq.Expressions.Expression Expression => ((IQueryable)_inner).Expression;
        public IQueryProvider Provider => this;

        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_inner).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        public IQueryable CreateQuery(System.Linq.Expressions.Expression expression)
            => ((IQueryProvider)_inner).CreateQuery(expression);

        public IQueryable<TElement> CreateQuery<TElement>(System.Linq.Expressions.Expression expression)
            => new InMemoryMongoAsyncQueryable<TElement>(expression);

        public object? Execute(System.Linq.Expressions.Expression expression)
            => ((IQueryProvider)_inner).Execute(expression);

        public TResult Execute<TResult>(System.Linq.Expressions.Expression expression)
            => ((IQueryProvider)_inner).Execute<TResult>(expression);

        public IAsyncCursor<T> ToCursor(CancellationToken cancellationToken = default)
            => new InMemoryMongoCursor<T>([.. _inner]);

        public Task<IAsyncCursor<T>> ToCursorAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IAsyncCursor<T>>(new InMemoryMongoCursor<T>([.. _inner]));
    }
}
