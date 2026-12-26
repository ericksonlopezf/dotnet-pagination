// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.Core.Search;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Blazor;
using EricksonLopez.Pagination.Cosmos;
using EricksonLopez.Pagination.Elasticsearch;
using EricksonLopez.Pagination.EntityFrameworkCore;
using EricksonLopez.Pagination.Grpc;
using EricksonLopez.Pagination.LinqToDB;
using EricksonLopez.Pagination.MongoDB;
using EricksonLopez.Pagination.OpenApi;
using EricksonLopez.Pagination.Redis;
using EricksonLopez.Pagination.Relay;
using EricksonLopez.Pagination.Showcase.Support;
using LinqToDB;
using LinqToDB.Data;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Azure.Cosmos;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using MongoDB.Bson;
using MongoDB.Driver;
using NSubstitute;
using StackExchange.Redis;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace EricksonLopez.Pagination.Showcase.Levels;

public sealed class Level09_EcosystemAdapters : ILevel
{
    public int LevelNumber => 9;
    public string Title => "Official Satellite Packages & Ecosystem Adapters";

    public async Task RunAsync()
    {
        using var encoder = new HmacCursorEncoder(ShowcaseCryptoHelper.CreateEphemeralKeyBytes());

        await VerifyCosmosAsync(encoder);
        await VerifyLinqToDbAsync(encoder);
        await VerifyMongoDbAsync(encoder);
        await VerifyElasticsearchAsync(encoder);
        await VerifyRedisAsync();
        VerifyRelay(encoder);
        VerifyGrpc();
        await VerifyOpenApiAsync();
        await VerifyBlazorAsync();
        await VerifyEfCoreProviderHelpersAsync();
    }

    private static async Task VerifyCosmosAsync(ICursorEncoder encoder)
    {
        var items = new List<ShowcaseCosmosItem>
        {
            new() { Id = "c1", Name = "Item 1", Price = 10m },
            new() { Id = "c2", Name = "Item 2", Price = 20m },
            new() { Id = "c3", Name = "Item 3", Price = 30m }
        };

        CosmosPaginationExtensions.DefaultEncoder = encoder;
        Container container = InMemoryCosmosFactory.CreateContainer(items);
        var query = new QueryDefinition("SELECT * FROM c");

        var services = new ServiceCollection();
        services.AddSingleton(encoder);
        await using var sp = services.BuildServiceProvider();

        // All 3 overloads of CosmosPaginationExtensions.ToCursorPagedListAsync
#pragma warning disable PAG006 // CosmosPaginationExtensions.DefaultEncoder and IServiceProvider supply HmacCursorEncoder
        var page1 = await container.ToCursorPagedListAsync<ShowcaseCosmosItem>(query, new CursorPaginationParameters { First = 2 }, maxPageSize: 10);
        var page2 = await container.ToCursorPagedListAsync<ShowcaseCosmosItem>(query, new CursorPaginationParameters { First = 2, After = page1.EndCursor }, encoder, maxPageSize: 10);
        var page3 = await container.ToCursorPagedListAsync<ShowcaseCosmosItem>(query, new CursorPaginationParameters { First = 2 }, sp, maxPageSize: 10);
#pragma warning restore PAG006

        if (page1.Count != 2 || !page1.HasNextPage || page2.Count != 1 || page3.Count != 2)
        {
            throw new InvalidOperationException("Cosmos DB pagination verification failed.");
        }

        Console.WriteLine($"  Cosmos DB     : page1={page1.Count} (hasNext={page1.HasNextPage}), page2={page2.Count}");
    }

    private static async Task VerifyLinqToDbAsync(ICursorEncoder encoder)
    {
        var dataOptions = new DataOptions().UseSQLite("DataSource=:memory:");
        using var db = new DataConnection(dataOptions);
        await db.CreateTableAsync<ShowcaseLinqProduct>();

        for (int i = 1; i <= 15; i++)
        {
            await db.InsertAsync(new ShowcaseLinqProduct
            {
                Id = i,
                Name = $"Linq Item {i:D2}",
                Price = 5m + i,
                TenantId = "tenant-alpha"
            });
        }

        ITable<ShowcaseLinqProduct> table = db.GetTable<ShowcaseLinqProduct>();

        var offset1 = await QueryableLinqToDBExtensions.ToPagedListAsync(table.OrderBy(p => p.Id), new PaginationParameters(1, 5));
        var offsetProj = await QueryableLinqToDBExtensions.ToPagedListAsync(table.OrderBy(p => p.Id), p => p.Name, new PaginationParameters(1, 5));
        var noCount1 = await QueryableLinqToDBExtensions.ToPagedListWithoutCountAsync(table.OrderBy(p => p.Id), new PaginationParameters(1, 5));
        var noCountProj = await QueryableLinqToDBExtensions.ToPagedListWithoutCountAsync(table.OrderBy(p => p.Id), p => p.Name, new PaginationParameters(1, 5));

        var keyset = QueryableLinqToDBExtensions.Keyset(table, new CursorPaginationParameters { First = 4 }, cursorEncoder: encoder)
            .WithTenant("tenant-alpha")
            .Ascending(p => p.Id);
        _ = keyset.GetKeysetSchemaFingerprint();
#pragma warning disable PAG006 // cursorEncoder is configured via Keyset(..., cursorEncoder: encoder) above
        var cursorPage = await keyset.ToCursorPagedListAsync();
        var cursorProj = await keyset.ToCursorPagedListAsync(p => p.Name);

        var dynamicKeyset = QueryableLinqToDBExtensions.Keyset(table, new CursorPaginationParameters { First = 4 }, cursorEncoder: encoder)
            .Ascending("Price", ["Price", "Id"])
            .Descending("Name", ["Name", "Id"])
            .SortBy(SortParameters.From("Id asc"), ["Id"]);
        var dynamicCursorPage = await dynamicKeyset.ToCursorPagedListAsync();
#pragma warning restore PAG006

        var singleProjCursor = await QueryableCursorProjectionExtensions.ToCursorPagedListAsync(
            table,
            selector: p => new { p.Id, p.Name },
            keySelector: p => p.Id,
            resultKeySelector: x => x.Id,
            parameters: new CursorPaginationParameters { First = 4 },
            cursorEncoder: encoder);

        int linqStream = 0;
        await foreach (var _ in KeysetStreamingLinqToDBExtensions.AsKeysetStreamAsync(table, p => p.Id, batchSize: 5, cursorEncoder: encoder))
        {
            linqStream++;
            if (linqStream >= 6) break;
        }

        int builderStream = 0;
        await foreach (var _ in keyset.ToStreamingAsyncEnumerable(chunkSize: 5))
        {
            builderStream++;
            if (builderStream >= 5) break;
        }

        int builderPagedStream = 0;
        await foreach (var _ in keyset.ToPagedAsyncEnumerable())
        {
            builderPagedStream++;
        }

        if (offset1.TotalCount != 15 || offsetProj.Count != 5 || noCount1.TotalCount is not null ||
            noCountProj.Count != 5 || cursorPage.Count != 4 || cursorProj.Count != 4 ||
            dynamicCursorPage.Count != 4 ||
            singleProjCursor.Count != 4 || linqStream != 6 || builderStream != 5 || builderPagedStream != 4)
        {
            throw new InvalidOperationException("LinqToDB pagination verification failed.");
        }

        Console.WriteLine($"  LinqToDB      : total={offset1.TotalCount}, keyset={cursorPage.Count}, projCursor={singleProjCursor.Count}");
    }

    private static async Task VerifyMongoDbAsync(ICursorEncoder encoder)
    {
        var docs = new List<ShowcaseMongoDocument>
        {
            new() { Id = ObjectId.GenerateNewId(), Sequence = 1, Name = "Mongo A", Price = 10m },
            new() { Id = ObjectId.GenerateNewId(), Sequence = 2, Name = "Mongo B", Price = 20m },
            new() { Id = ObjectId.GenerateNewId(), Sequence = 3, Name = "Mongo C", Price = 30m }
        };

        IFindFluent<ShowcaseMongoDocument, ShowcaseMongoDocument> findOffset = InMemoryMongoFactory.CreateFindFluent(docs);
        var fluentOffset = await findOffset.ToPagedListAsync(new PaginationParameters(1, 2), countTotal: true);

        IFindFluent<ShowcaseMongoDocument, ShowcaseMongoDocument> findCursor = InMemoryMongoFactory.CreateFindFluent(docs);
        var fluentCursor = await findCursor.ToCursorPagedListAsync(d => d.Sequence, new CursorPaginationParameters { First = 2 }, cursorEncoder: encoder);

        // MongoQueryableFilterExtensions (ApplySort both overloads + ApplyFilter)
        var q = docs.AsQueryable();
        var sorted1 = MongoQueryableFilterExtensions.ApplySort(q, SortParameters.From("Price desc"));
        var sorted2 = MongoQueryableFilterExtensions.ApplySort(q, SortParameters.From("Sequence asc"), EricksonLopez.Pagination.Abstractions.SortDirection.Ascending, d => d.Sequence, ["Sequence", "Price"]);
        var filtered = MongoQueryableFilterExtensions.ApplyFilter(q, FilterParameters.From("Price>=20"));

        // DefaultMongoCursorDecoderRegistry
        var mongoRegistry = DefaultMongoCursorDecoderRegistry.Instance;
        var effectiveRegistry = DefaultMongoCursorDecoderRegistry.GetEffectiveRegistry(null);

        // Guard verification for non-Mongo queryables + ObjectId extension call on empty substitute
        var nonMongoDetected = false;
        try
        {
            _ = await MongoCursorPaginationExtensions.ToCursorPagedListAsync(q, d => d.Sequence, new CursorPaginationParameters { First = 2 }, cursorEncoder: encoder);
        }
        catch (InvalidOperationException)
        {
            nonMongoDetected = true;
        }

        // MongoKeysetBuilder fluent surface & guard
        var mongoKeyset = MongoCursorPaginationExtensions.Keyset(q, new CursorPaginationParameters { First = 2 }, cursorEncoder: encoder)
            .WithTenant("tenant-alpha")
            .Ascending(d => d.Sequence);
        _ = mongoKeyset.GetKeysetSchemaFingerprint();

        if (fluentOffset.TotalCount != 3 || fluentCursor.Count != 2 || sorted1.Count() != 3 ||
            sorted2.Count() != 3 || filtered.Count() != 2 || mongoRegistry is null ||
            effectiveRegistry is null || !nonMongoDetected)
        {
            throw new InvalidOperationException("MongoDB pagination verification failed.");
        }

        Console.WriteLine($"  MongoDB       : findOffset={fluentOffset.TotalCount}, findCursor={fluentCursor.Count}, filtered={filtered.Count()}");
    }

    private static async Task VerifyElasticsearchAsync(ICursorEncoder encoder)
    {
        ElasticsearchCursorHelper.DefaultEncoder = encoder;
        var sortFields = new[] { FieldValue.Long(100), FieldValue.String("Item 100") };

        string encodedNoPit = ElasticsearchCursorHelper.EncodeSort(sortFields, encoder)!;
        string encodedWithPit = ElasticsearchCursorHelper.EncodeSort(sortFields, "pit-abc-123", encoder)!;

        FieldValue[]? decSync = ElasticsearchCursorHelper.DecodeSort(encodedNoPit, encoder);
        FieldValue[]? decSyncLegacy = ElasticsearchCursorHelper.DecodeSort(encodedNoPit, encoder, acceptLegacyCursors: false);
        FieldValue[]? decAsync = await ElasticsearchCursorHelper.DecodeSortAsync(encodedNoPit, encoder);
        FieldValue[]? decAsyncLegacy = await ElasticsearchCursorHelper.DecodeSortAsync(encodedNoPit, encoder, acceptLegacyCursors: false);

        var (pitFields1, pitId1) = ElasticsearchCursorHelper.DecodeSortWithPit(encodedWithPit, encoder);
        var (pitFields2, pitId2) = ElasticsearchCursorHelper.DecodeSortWithPit(encodedWithPit, encoder, acceptLegacyCursors: false);
        var (pitFields3, pitId3) = await ElasticsearchCursorHelper.DecodeSortWithPitAsync(encodedWithPit, encoder);
        var (pitFields4, pitId4) = await ElasticsearchCursorHelper.DecodeSortWithPitAsync(encodedWithPit, encoder, acceptLegacyCursors: false);

        var descriptor = new SearchRequestDescriptor<ShowcaseElasticDoc>();
        descriptor.ApplyCursorPagination(new CursorPaginationParameters { First = 10, After = encodedWithPit }, encoder);
        await descriptor.ApplyCursorPaginationAsync(
            new CursorPaginationParameters { First = 10, After = encodedNoPit },
            encoder,
            pitId: "pit-override",
            keepAlive: "5m");

        SortOptions tieBreaker = ElasticsearchCursorPaginationExtensions.CreateShardDocTieBreaker(new CursorPaginationParameters { First = 10 });

        var client = new ElasticsearchClient();
        using var jsonStream = new MemoryStream(Encoding.UTF8.GetBytes("{\"hits\":{\"total\":{\"value\":42,\"relation\":\"eq\"},\"hits\":[]}}"));
        var searchResp = client.RequestResponseSerializer.Deserialize<SearchResponse<ShowcaseElasticDoc>>(jsonStream)!;
        CursorPagedList<ShowcaseElasticDoc> esPaged = searchResp.ToCursorPagedList(new CursorPaginationParameters { First = 10 }, encoder);
        bool hasExact = searchResp.TryGetExactTotalHits(out long exactHits);
        bool isApprox = searchResp.IsTotalCountApproximate();

        if (decSync?.Length != 2 || decSyncLegacy?.Length != 2 || decAsync?.Length != 2 || decAsyncLegacy?.Length != 2 ||
            pitId1 != "pit-abc-123" || pitId2 != "pit-abc-123" || pitId3 != "pit-abc-123" || pitId4 != "pit-abc-123" ||
            pitFields1?.Length != 2 || pitFields2?.Length != 2 || pitFields3?.Length != 2 || pitFields4?.Length != 2 ||
            tieBreaker is null || esPaged is null || !hasExact || exactHits != 42 || isApprox)
        {
            throw new InvalidOperationException("Elasticsearch helper or extension verification failed.");
        }

        Console.WriteLine($"  Elasticsearch : pitId={pitId1}, exactHits={exactHits}, isApprox={isApprox}");
    }

    private static async Task VerifyRedisAsync()
    {
        var mockDb = Substitute.For<IDatabase>();
        mockDb.StringSet(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan?>(), Arg.Any<bool>(), Arg.Any<When>(), Arg.Any<CommandFlags>()).Returns(true);
        mockDb.StringSetAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan?>(), Arg.Any<bool>(), Arg.Any<When>(), Arg.Any<CommandFlags>()).Returns(Task.FromResult(true));

        var mockMux = Substitute.For<IConnectionMultiplexer>();
        mockMux.GetDatabase(Arg.Any<int>(), Arg.Any<object>()).Returns(mockDb);

        var opts = Options.Create(new RedisCursorReplayStoreOptions
        {
            KeyPrefix = "showcase:nonce:",
            DatabaseIndex = 0,
            AllowFailOpenOnConnectionError = false
        });

        var store = new RedisCursorReplayStore(mockMux, opts, NullLogger<RedisCursorReplayStore>.Instance);
        bool syncOk = store.TryAcquireNonce("r1", TimeSpan.FromMinutes(2));
        bool asyncOk = await store.TryAcquireNonceAsync("r2", TimeSpan.FromMinutes(2));

        var services = new ServiceCollection();
        services.AddPaginationRedisReplayStore(mockMux, o => o.KeyPrefix = "di:");
        services.AddPaginationRedisReplayStore(o => o.KeyPrefix = "di2:");

        if (!syncOk || !asyncOk)
        {
            throw new InvalidOperationException("Redis replay store verification failed.");
        }

        Console.WriteLine($"  Redis         : syncAcquired={syncOk}, asyncAcquired={asyncOk}, prefix={opts.Value.KeyPrefix}");
    }

    private static void VerifyRelay(ICursorEncoder encoder)
    {
        var items = new List<ShowcaseProductDto>
        {
            new(1, "t1", "Alpha", "Cloud", 10m, true, DateTimeOffset.UtcNow),
            new(2, "t1", "Beta", "Cloud", 20m, true, DateTimeOffset.UtcNow)
        };

        var cursorList = new CountedCursorPagedList<ShowcaseProductDto>(items, 2, "s1", "e1", false, false);
        var offsetList = PagedList<ShowcaseProductDto>.WithCount(items, PaginationParameters.Default, 2);

        Connection<ShowcaseProductDto> c1 = cursorList.ToRelayConnection(p => p.Id.ToString());
        Connection<ShowcaseProductDto> c2 = cursorList.ToRelayConnection(p => p.Id.ToString(), encoder);
        Connection<string> c3 = cursorList.ToRelayConnection(p => p.Name, p => p.Id.ToString());
        Connection<string> c4 = cursorList.ToRelayConnection(p => p.Name, p => p.Id.ToString(), encoder);
        Connection<ShowcaseProductDto> c5 = offsetList.ToRelayConnection(p => p.Id.ToString());
        Connection<ShowcaseProductDto> c6 = offsetList.ToRelayConnection(p => p.Id.ToString(), encoder);

        string relayJson = JsonSerializer.Serialize(c1, ShowcaseRelayJsonSerializerContext.Default.ConnectionShowcaseProductDto);
        Connection<ShowcaseProductDto>? deserializedRelay = JsonSerializer.Deserialize(
            relayJson,
            ShowcaseRelayJsonSerializerContext.Default.ConnectionShowcaseProductDto);

        if (c1.Edges.Count != 2 || c2.Edges.Count != 2 || c3.Edges.Count != 2 ||
            c4.Edges.Count != 2 || c5.Edges.Count != 2 || c6.Edges.Count != 2 ||
            deserializedRelay is null || deserializedRelay.Edges.Count != 2)
        {
            throw new InvalidOperationException("Relay connection mapping failed.");
        }

        Console.WriteLine($"  GraphQL Relay : edges={c2.Edges.Count}, signedCursorLen={c2.Edges[0].Cursor.Length}");
    }

    private static void VerifyGrpc()
    {
        var pMsg = new PaginationParametersMessage { Page = 2, PageSize = 20 };
        var cpMsg = new CursorPaginationParametersMessage { First = 15, After = "after_tok" };
        var fMsg = new FilterParametersMessage { Value = "Category=Cloud" };
        var sMsg = new SortParametersMessage { Value = "Price desc" };

        PaginationParameters p = pMsg.ToParameters();
        CursorPaginationParameters cp = cpMsg.ToParameters();
        FilterParameters f = fMsg.ToParameters();
        SortParameters s = sMsg.ToParameters();

        var items = new List<int> { 1, 2, 3 };
        IPagedList<int> paged = PagedList<int>.WithCount(items, p, 3);
        ICursorPagedList<int> cursorPaged = CursorPagedList<int>.Create(items, "s", "e", false, false);

        PagedListMetadataMessage pm1 = paged.ToMessage();
        PagedListMetadataMessage pm2 = ((IPagedList)paged).ToMessage();
        CursorPagedListMetadataMessage cm1 = cursorPaged.ToMessage();
        CursorPagedListMetadataMessage cm2 = ((ICursorPagedList)cursorPaged).ToMessage();

        var customPagedMsg = paged.ToMessage(new PagedListMetadataMessage(), (resp, meta) => resp.TotalCount = meta.TotalCount);
        var customCursorMsg = cursorPaged.ToMessage(new CursorPagedListMetadataMessage(), (resp, meta) => resp.EndCursor = meta.EndCursor ?? "");

        if (p.Page != 2 || cp.First != 15 || !f.HasValue || !s.HasValue ||
            pm1.Page != 2 || pm2.Page != 2 || cm1.StartCursor != "s" || cm2.EndCursor != "e" ||
            customPagedMsg.TotalCount != 3 || customCursorMsg.EndCursor != "e")
        {
            throw new InvalidOperationException("gRPC metadata mapping failed.");
        }

        Console.WriteLine($"  gRPC Protobuf : page={pm1.Page}, startCursor={cm1.StartCursor}");
    }

    private static async Task VerifyOpenApiAsync()
    {
        var swaggerOpts = new SwaggerGenOptions();
        swaggerOpts.AddPaginationSupport();

        var openApiOpts = new OpenApiOptions();
        openApiOpts.AddPaginationSupport();

        var filter = new PaginationOperationFilter();
        var op1 = new OpenApiOperation();
        var apiDesc = new ApiDescription();
        filter.Apply(op1, new OperationFilterContext(apiDesc, null!, null!, null!, null!));

        var transformer = new PaginationOperationTransformer();
        var op2 = new OpenApiOperation();
        var ctx = new OpenApiOperationTransformerContext
        {
            Description = apiDesc,
            DocumentName = "v1",
            ApplicationServices = new ServiceCollection().BuildServiceProvider()
        };
        await transformer.TransformAsync(op2, ctx, CancellationToken.None);

        Console.WriteLine("  OpenAPI       : PaginationOperationFilter.Apply & PaginationOperationTransformer.TransformAsync verified.");
    }

    private static async Task VerifyBlazorAsync()
    {
        var services = new ServiceCollection();
        services.AddPaginationBlazor(o =>
        {
            o.ContainerClass = "nav";
            o.PaginationClass = "pagination";
            o.ListClass = "pagination-list";
            o.ItemClass = "page-item";
            o.LinkClass = "page-link";
            o.ActiveClass = "active";
            o.DisabledClass = "disabled";
        });

        string? invokedPrevCursor = null;
        string? invokedNextCursor = null;

#pragma warning disable BL0005 // Programmatic verification of Blazor component parameter properties without Razor renderer
        var offsetPager = new PagedListPager
        {
            PagedList = PagedList<int>.WithCount([1, 2, 3], PaginationParameters.Default, 30),
            AlwaysShow = true,
            MaxVisiblePages = 5,
            ShowFirstLast = true,
            Preset = PaginationUIOptions.Bootstrap5,
            OnPageChanged = EventCallback.Factory.Create<int>(new object(), _ => Task.CompletedTask)
        };

        var cursorPager = new CursorPagedListPager
        {
            PagedList = CursorPagedList<int>.Create([1, 2, 3], "s1", "e1", hasPreviousPage: true, hasNextPage: true),
            AlwaysShow = true,
            Preset = PaginationUIOptions.Tailwind,
            OnPreviousPage = EventCallback.Factory.Create<string>(new object(), cursor =>
            {
                invokedPrevCursor = cursor;
                return Task.CompletedTask;
            }),
            OnNextPage = EventCallback.Factory.Create<string>(new object(), cursor =>
            {
                invokedNextCursor = cursor;
                return Task.CompletedTask;
            })
        };
#pragma warning restore BL0005

        await cursorPager.GoPreviousAsync();
        await cursorPager.GoNextAsync();

        if (offsetPager.MaxVisiblePages != 5 || cursorPager.Preset is null ||
            invokedPrevCursor != "s1" || invokedNextCursor != "e1")
        {
            throw new InvalidOperationException("Blazor pager component setup or navigation failed.");
        }

        Console.WriteLine($"  Blazor UI     : PagedListPager & CursorPagedListPager verified (prev={invokedPrevCursor}, next={invokedNextCursor}).");
    }

    private static async Task VerifyEfCoreProviderHelpersAsync()
    {
        var (sql, parameters) = PostgreSqlPaginationExtensions.BuildRowValuePredicate(
            ["CreatedAt", "Id"],
            [DateTimeOffset.UtcNow, 42],
            lessThan: false);

        if (string.IsNullOrEmpty(sql) || parameters.Count != 2)
        {
            throw new InvalidOperationException("BuildRowValuePredicate failed.");
        }

        using var db = ShowcaseDbContext.CreateSeeded(nameof(VerifyEfCoreProviderHelpersAsync));
        // Provider-specific raw SQL approximate counts fail gracefully on EF InMemory (no relational provider).
        try { await db.GetApproximateCountAsync("Products"); } catch (InvalidOperationException) { }
        try { await db.GetSqlServerApproximateCountAsync("Products"); } catch (InvalidOperationException) { }
        try { await SqlServerPaginationExtensions.GetApproximateCountAsync(db, "Products"); } catch (InvalidOperationException) { }
        try { await db.GetOracleApproximateCountAsync("Products"); } catch (InvalidOperationException) { }

        Console.WriteLine($"  EF Dialects   : BuildRowValuePredicate SQL='{sql}'");
    }
}
