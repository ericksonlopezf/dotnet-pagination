# Cookbook — Practical Recipes for EricksonLopez.Pagination

A collection of end-to-end, production-ready recipes derived exclusively from [`docs/showcase/api-inventory.md`](showcase/api-inventory.md) (`v3.0.0`, `.NET 10 LTS`).

---

## Recipe 1: Basic Offset Pagination in ASP.NET Core Minimal APIs

### Problem
You need to expose a paginated REST endpoint returning an offset-paginated JSON envelope with total count metadata and navigation links without manual `Skip`/`Take` math.

### Solution
Bind `PaginationParameters` with `[AsParameters]`, order deterministically with `OrderBy` (enforced by analyzer `PAG002`), call `ToPagedListAsync`, and project via `ToPagedResponse`.

### Complete Code
```csharp
using System.Linq;
using System.Threading;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.AspNetCore;
using EricksonLopez.Pagination.EntityFrameworkCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddPagination();

var app = builder.Build();

app.MapGet("/api/products", async (
    [AsParameters] PaginationParameters pagination,
    HttpRequest request,
    DbContext db,
    CancellationToken ct) =>
{
    var pagedList = await db.Set<Product>()
        .AsNoTracking()
        .OrderBy(p => p.Id)
        .ToPagedListAsync(pagination, cancellationToken: ct);

    return Results.Ok(pagedList.ToPagedResponse(request));
});

public sealed class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}
```

### Explanation
1. `PaginationParameters` binds `page` and `pageSize` from query parameters using `IParsable<PaginationParameters>`.
2. `ToPagedListAsync` executes `COUNT(*)` followed by `OFFSET ... FETCH` (or `ToPagedListWithoutCountAsync` to skip `COUNT(*)`).
3. `ToPagedResponse(request)` formats `PagedResponse<Product>` with `NextPageUrl` and `PreviousPageUrl`.

### Best Practices
- Use `AsNoTracking()` on read-only paginated queries to eliminate EF Core change-tracker allocations.
- Pass `CancellationToken` to abort abandoned HTTP requests at the database driver level.

### Common Pitfalls
- Omitting `OrderBy` before `ToPagedListAsync` triggers Roslyn diagnostic `PAG002` because SQL `OFFSET/FETCH` ordering is otherwise non-deterministic.

---

## Recipe 2: Keyset (Cursor) Pagination for High-Traffic Feeds

### Problem
On tables exceeding 100,000 rows, SQL `OFFSET` degrades linearly ($O(N)$) as page depth grows. You need constant-time $O(\log N)$ keyset traversal with drift immunity.

### Solution
Use `Keyset(cursor, cursorEncoder: encoder)` with an explicit `HmacCursorEncoder` (`PAG006`), a primary sort column, and a unique tie-breaker column.

### Complete Code
```csharp
using System;
using System.Threading;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.AspNetCore;
using EricksonLopez.Pagination.EntityFrameworkCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddPagination(o =>
    o.Cursor.Encoder = new HmacCursorEncoder(builder.Configuration["Pagination:SecretKey"]!));

var app = builder.Build();

app.MapGet("/api/feed", async (
    [AsParameters] CursorPaginationParameters cursor,
    ICursorEncoder encoder,
    DbContext db,
    CancellationToken ct) =>
{
    var page = await db.Set<FeedItem>()
        .AsNoTracking()
        .Keyset(cursor, cursorEncoder: encoder)
        .Descending(x => x.CreatedAt)
        .Ascending(x => x.Id)
        .ToCursorPagedListAsync(cancellationToken: ct);

    return Results.Ok(page.ToCursorPagedResponse(x => new RawCursorValue($"{x.CreatedAt:O}|{x.Id}"), encoder));
});

public sealed class FeedItem
{
    public int Id { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
```

### Explanation
1. `KeysetBuilder<T>` injects an index-seek bounding condition (`ADR-0019`) and a composite tuple predicate.
2. It fetches `PageSize + 1` rows in a single round-trip to compute `HasNextPage` without `COUNT(*)`.
3. `ToCursorPagedResponse` signs `StartCursor` and `EndCursor` using the configured `HmacCursorEncoder`.

### Best Practices
- Always finish the `Keyset(...)` chain with a strictly unique tie-breaker column such as `.Ascending(x => x.Id)`.
- Create a matching composite index (`CreatedAt DESC, Id ASC`) so the database executes a B-Tree seek.

### Common Pitfalls
- Calling `.OrderBy(...)` before `.Keyset(...)` triggers analyzer `PAG004` because `KeysetBuilder<T>` manages SQL ordering internally.

---

## Recipe 3: Secure Dynamic Filtering and Multi-Column Sorting

### Problem
Clients require dynamic filtering (`?filter=name~=Cloud,price>=100`) and sorting (`?sortBy=price desc,id asc`) without exposing SQL injection or arbitrary private property traversal.

### Solution
Apply `ApplyFilter` and `ApplySort` with an explicit `allowedProperties` allowlist (`SortParameters.ValidateColumnName`).

### Complete Code
```csharp
using System;
using System.Collections.Generic;
using System.Threading;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.AspNetCore;
using EricksonLopez.Pagination.EntityFrameworkCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddPagination();
var app = builder.Build();

var allowedSortColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Name", "Price", "Id" };

app.MapGet("/api/catalog/search", async (
    [AsParameters] PaginationParameters pagination,
    [AsParameters] FilterParameters filter,
    [AsParameters] SortParameters sortBy,
    DbContext db,
    CancellationToken ct) =>
{
    var pagedList = await db.Set<CatalogItem>()
        .AsNoTracking()
        .ToPagedListAsync(
            filter,
            sortBy,
            pagination,
            allowedProperties: allowedSortColumns,
            cancellationToken: ct);

    return Results.Ok(pagedList.ToPagedResponse());
});

public sealed class CatalogItem
{
    public int Id { get; set; }
    [Filterable]
    public string Name { get; set; } = string.Empty;
    [Filterable]
    public decimal Price { get; set; }
}
```

### Explanation
1. `[Filterable]` restricts which properties `ApplyFilter` permits in query strings.
2. `SortParameters.ValidateColumnName` validates alphanumeric dot-path syntax *before* checking `allowedSortColumns` (`BC-010`).
3. `ToPagedListAsync(filter, sortBy, pagination, ...)` composes `ApplyFilter`, `ApplySort`, and pagination in one call.

### Best Practices
- Always pass an explicit `allowedProperties` set on public search endpoints.
- Combine `,` (AND) and `|` (OR) carefully without extra whitespace around `|`.

### Common Pitfalls
- Leaving entities without `[Filterable]` exposes all public scalar properties to filtering if `FilterUnknownFieldBehavior.ThrowException` is used.

---

## Recipe 4: Cryptographically Signed Cursors with TTL and Replay Protection

### Problem
Opaque Base64 cursors can be decoded, tampered with, or replayed indefinitely across requests.

### Solution
Configure `HmacCursorEncoder` with a 32+ byte secret key from configuration, a `TimeSpan` TTL, clock-skew tolerance, and `InMemoryCursorReplayStore` (single node) or `RedisCursorReplayStore` (multi-node).

### Complete Code
```csharp
using System;
using System.Security.Cryptography;
using System.Threading;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.AspNetCore;
using EricksonLopez.Pagination.EntityFrameworkCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
byte[] ephemeralDemoKey = RandomNumberGenerator.GetBytes(32);

builder.Services.AddSingleton<ICursorReplayStore>(_ => new InMemoryCursorReplayStore(maxCapacity: 50_000));
builder.Services.AddPagination((options) =>
{
    var replayStore = new InMemoryCursorReplayStore();
    options.Cursor.Encoder = new HmacCursorEncoder(
        secretKey: ephemeralDemoKey,
        timeToLive: TimeSpan.FromMinutes(15),
        clockSkewTolerance: TimeSpan.FromSeconds(30),
        replayStore: replayStore);
});

var app = builder.Build();
app.Services.GetRequiredService<ICursorEncoder>();
```

### Explanation
1. `HmacCursorEncoder` signs binary v3 (`0x03`) frames with HMAC-SHA256 and validates signatures via `CryptographicOperations.FixedTimeEquals`.
2. Expiration is checked against `DateTimeOffset.UtcNow` plus `clockSkewTolerance`.
3. Single-use nonces are claimed atomically via `ICursorReplayStore.TryAcquireNonceAsync`.

### Best Practices
- In production, load the 32+ byte key from Vault/Secrets Manager via configuration; never embed static literal keys in code.
- Use `EricksonLopez.Pagination.Redis` (`AddPaginationRedisReplayStore`) in multi-pod Kubernetes clusters.

### Common Pitfalls
- Relying on `HmacCursorEncoder.DevelopmentDefault` in `Production` causes `AddPagination()` to fail closed at startup (`BC-016`).

---

## Recipe 5: Micro-ORM Keyset Pagination with `DapperKeysetBuilder<T>` and `SqlStatementAnalyzer`

### Problem
You need high-throughput raw SQL keyset pagination across PostgreSQL, SQL Server, MySQL, SQLite, or Oracle without writing brittle string concatenation.

### Solution
Use `DapperKeysetBuilder<T>` with explicit `DatabaseDialect`, `WithCursorColumns`, `WithCursorDecoder`, and `WithEncoder`, or `SqlStatementAnalyzer.AppendCursorFilter` for custom SQL queries.

### Complete Code
```csharp
using System;
using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Dapper;

public static class DapperOrderQueries
{
    public static async Task<ICursorPagedList<OrderRow>> FetchPageAsync(
        IDbConnection connection,
        CursorPaginationParameters cursor,
        ICursorEncoder encoder,
        CancellationToken ct)
    {
        return await new DapperKeysetBuilder<OrderRow>(connection, cursor)
            .Select("Id, Price, CreatedAt")
            .From("Orders")
            .Where("Status = @Status")
            .OrderBy("Price", SortDirection.Ascending)
            .ThenBy("Id", SortDirection.Ascending)
            .UseDialect(DatabaseDialect.PostgreSql)
            .WithParam(new { Status = "Completed" })
            .WithCursorColumns(
                static r => r.Price.ToString(CultureInfo.InvariantCulture),
                static r => r.Id.ToString(CultureInfo.InvariantCulture))
            .WithCursorDecoder(
                static parts => decimal.Parse(parts[0], CultureInfo.InvariantCulture),
                static parts => int.Parse(parts[1], CultureInfo.InvariantCulture))
            .WithEncoder(encoder)
            .ExecuteAsync(ct);
    }
}

public sealed record OrderRow(int Id, decimal Price, DateTimeOffset CreatedAt);
```

### Explanation
1. `DapperKeysetBuilder<T>` validates the table name (`BC-009`), verifies arity parity between `OrderBy`/`ThenBy` and `WithCursorColumns`/`WithCursorDecoder` (`BC-013`), and applies symmetric percent-encoding (`%25`, `%7C`).
2. Dialect-specific seek predicates and `LIMIT` / `OFFSET` / `TOP` clauses are generated automatically.

### Best Practices
- Always format numeric and date cursor components with `CultureInfo.InvariantCulture`.
- Register `ICursorEncoder` from DI via `.WithEncoder(encoder)`.

### Common Pitfalls
- Passing mismatched counts to `OrderBy`/`ThenBy` vs. `WithCursorColumns` throws `InvalidOperationException`.

---

## Recipe 6: Background Batch Streaming and Parallel Keyset Partitioning

### Problem
Exporting or migrating millions of rows via `OFFSET` causes lock contention and memory spikes.

### Solution
Use `AsKeysetStreamAsync` for sequential $O(1)$-memory streaming, or `PartitionByKeysetAsync` to split integer/long primary keys across parallel workers.

### Complete Code
```csharp
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

public static class ParallelOrderProcessor
{
    public static async Task RunAsync(
        IServiceProvider services,
        ICursorEncoder encoder,
        int workerCount,
        CancellationToken ct)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DbContext>();

        IReadOnlyList<KeysetPartition<int>> partitions = await db.Set<OrderEntity>()
            .AsNoTracking()
            .PartitionByKeysetAsync(o => o.Id, partitionCount: workerCount, cursorEncoder: encoder, cancellationToken: ct);

        await Parallel.ForEachAsync(partitions, new ParallelOptions { MaxDegreeOfParallelism = workerCount, CancellationToken = ct },
            async (partition, token) =>
            {
                using var workerScope = services.CreateScope();
                var workerDb = workerScope.ServiceProvider.GetRequiredService<DbContext>();

                await foreach (var order in workerDb.Set<OrderEntity>()
                    .AsNoTracking()
                    .Where(o => o.Id >= partition.LowerBound && o.Id <= partition.UpperBound)
                    .AsKeysetStreamAsync(o => o.Id, SortDirection.Ascending, batchSize: 500, cursorEncoder: encoder, cancellationToken: token))
                {
                    _ = order.Id;
                }
            });
    }
}

public sealed class OrderEntity
{
    public int Id { get; set; }
}
```

### Explanation
1. `PartitionByKeysetAsync` computes balanced, non-overlapping `[LowerBound, UpperBound]` ranges.
2. Each worker creates an independent `DbContext` scope and streams its range using `AsKeysetStreamAsync`.

### Best Practices
- Always create a fresh `IServiceScope` (and `DbContext`) per parallel worker because `DbContext` is not thread-safe.

### Common Pitfalls
- Sharing a single `DbContext` instance across `Parallel.ForEachAsync` iterations throws `InvalidOperationException`.

---

## Recipe 7: Native AOT Filtering and Cursor Decoding with Source Generators

### Problem
Reflection-based `ApplyFilter` and runtime `Convert.ChangeType` cursor parsing emit trim/AOT warnings (`IL2026`/`IL3050`) when publishing with `PublishAot=true`.

### Solution
Decorate filterable entities with `[GenerateFilterProvider]` and reference `EricksonLopez.Pagination.SourceGenerators` to generate compile-time `IFilterProvider<T>` and `CursorDecoderRegistryFactory` (`AddAotCursorDecoders()`).

### Complete Code
```csharp
using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.EntityFrameworkCore;
using EricksonLopez.Pagination.Generated;
using Microsoft.Extensions.DependencyInjection;

[GenerateFilterProvider]
public sealed class AotProduct
{
    [Filterable]
    public ProductId Id { get; set; }

    [Filterable("product_name")]
    public string Name { get; set; } = string.Empty;
}

public readonly record struct ProductId(int Value) : IParsable<ProductId>
{
    public static ProductId Parse(string s, IFormatProvider? provider)
        => new(int.Parse(s, NumberStyles.Integer, provider ?? CultureInfo.InvariantCulture));

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out ProductId result)
    {
        if (int.TryParse(s, NumberStyles.Integer, provider ?? CultureInfo.InvariantCulture, out int v))
        {
            result = new ProductId(v);
            return true;
        }
        result = default;
        return false;
    }
}

public static class AotSetup
{
    public static void Configure(IServiceCollection services)
    {
        services.AddAotCursorDecoders();
    }
}
```

### Explanation
1. `FilterProviderGenerator` emits `<Namespace>.Generated.AotProductFilterProvider` implementing `IFilterProvider<AotProduct>` without reflection.
2. `CursorDecoderGenerator` scans cursor calls and emits `CursorDecoderRegistryFactory` with `[ModuleInitializer]`.

### Best Practices
- Mark every public readable property you intend to filter on a `[GenerateFilterProvider]` type with `[Filterable]` to avoid unreachable-throw warnings.
- Implement `IParsable<T>` on custom value-object cursor keys so `CursorDecoderGenerator` does not emit `PAG001`.

### Common Pitfalls
- Using a non-`IParsable` custom struct as a cursor key fails compilation with `PAG001` error when `SourceGenerators` is active.

---

## Recipe 8: RFC 7232 Conditional ETag Caching & 304 Not Modified

### Problem
High-traffic catalog endpoints re-serialize identical JSON payloads on repeated client polls.

### Solution
Use `ApplyETagHeaders` (with optional `PaginationETagOptions.CustomETagFactory` for Native AOT) or `ToPagedResult` / `ToCursorPagedResult` to emit deterministic SHA-256 `ETag` and `private` `Cache-Control` headers.

### Complete Code
```csharp
using System;
using System.Linq;
using System.Threading;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.AspNetCore;
using EricksonLopez.Pagination.EntityFrameworkCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddPagination();
var app = builder.Build();

app.MapGet("/api/catalog/cached", async (
    [AsParameters] PaginationParameters pagination,
    HttpContext httpContext,
    DbContext db,
    CancellationToken ct) =>
{
    var paged = await db.Set<CachedItem>()
        .AsNoTracking()
        .OrderBy(x => x.Id)
        .ToPagedListAsync(pagination, cancellationToken: ct);

    var response = paged.ToPagedResponse(httpContext.Request);
    var aotEtagOptions = new PaginationETagOptions
    {
        CustomETagFactory = static obj => obj is PagedResponse<CachedItem> r
            ? $"{r.Page}:{r.PageSize}:{r.Items.Count}"
            : "empty"
    };

    if (response.ApplyETagHeaders(httpContext, maxAge: TimeSpan.FromMinutes(5), etagOptions: aotEtagOptions))
    {
        return Results.StatusCode(StatusCodes.Status304NotModified);
    }

    return Results.Ok(response);
});

public sealed class CachedItem
{
    public int Id { get; set; }
}
```

### Explanation
1. `ApplyETagHeaders` computes an RFC 7232 quoted ETag, sets `Vary: Accept-Encoding` and `Cache-Control: private, max-age=...` (`BC-021`).
2. If `If-None-Match` matches, it returns `true` so the endpoint short-circuits with `304 Not Modified`.

### Best Practices
- Supply `PaginationETagOptions.CustomETagFactory` / `CustomCursorETagFactory` under Native AOT (`PublishAot=true`) to avoid reflection-based JSON hashing.

### Common Pitfalls
- Pre-quoting strings returned by `CustomETagFactory` is unnecessary; `ApplyETagHeaders` normalizes quotes automatically.

---

## Recipe 9: Global ProblemDetails & Railway-Oriented `Result<T>` Handling

### Problem
You need consistent RFC 9457 `ProblemDetails` responses in HTTP pipelines and functional `Result<T>` error handling inside CQRS handlers without `try/catch` boilerplate.

### Solution
Register `PaginationExceptionHandler` in ASP.NET Core or wrap cursor queries with `EricksonLopez.Pagination.Result.PaginationResultExtensions.ExecuteResultAsync`.

### Complete Code
```csharp
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.AspNetCore;
using EricksonLopez.Pagination.EntityFrameworkCore;
using EricksonLopez.Pagination.Result;
using EricksonLopez.Result;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddPagination();
builder.Services.AddExceptionHandler<PaginationExceptionHandler>();
builder.Services.AddProblemDetails();

var app = builder.Build();
app.UseExceptionHandler();

app.MapGet("/api/safe-feed", async (
    [AsParameters] CursorPaginationParameters cursor,
    ICursorEncoder encoder,
    DbContext db,
    CancellationToken ct) =>
{
    Result<ICursorPagedList<SafeItem>> result = await EricksonLopez.Pagination.Result.PaginationResultExtensions.ExecuteResultAsync(
        () => db.Set<SafeItem>()
            .AsNoTracking()
            .Keyset(cursor, cursorEncoder: encoder)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync(cancellationToken: ct));

    return result.IsSuccess
        ? Results.Ok(result.Value.ToCursorPagedResponse(x => x.Id, encoder))
        : Results.BadRequest(new PaginationErrorResponse($"{result.Error.Code}: {result.Error.Description}"));
});

public sealed class SafeItem
{
    public int Id { get; set; }
}
```

### Explanation
1. `PaginationExceptionHandler` intercepts `InvalidPaginationCursorException`, `ExpiredPaginationCursorException`, and `ReplayedPaginationCursorException` globally.
2. `ExecuteResultAsync` maps those exceptions to `PaginationErrors.InvalidCursor`, `PaginationErrors.ExpiredCursor`, and `PaginationErrors.ReplayedCursor`.

### Best Practices
- Qualify `EricksonLopez.Pagination.Result.PaginationResultExtensions` when both `AspNetCore` and `Result` namespaces are imported.

### Common Pitfalls
- Forgetting `builder.Services.AddProblemDetails()` causes `PaginationExceptionHandler` to emit a plain status code without a ProblemDetails body.

---

## Recipe 10: GraphQL Relay, gRPC, Cosmos DB, and Elasticsearch Adapters

### Problem
Enterprise systems span REST, GraphQL Relay, gRPC, Azure Cosmos DB, and Elasticsearch 8.x while requiring uniform cursor security and pagination semantics.

### Solution
Use `EricksonLopez.Pagination.Relay`, `Grpc`, `Cosmos`, and `Elasticsearch` adapters sharing `ICursorEncoder` and `CursorPaginationParameters`.

### Complete Code
```csharp
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Elastic.Clients.Elasticsearch;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Cosmos;
using EricksonLopez.Pagination.Elasticsearch;
using EricksonLopez.Pagination.Grpc;
using EricksonLopez.Pagination.Relay;
using Microsoft.Azure.Cosmos;

public static class MultiAdapterSamples
{
    public static Connection<T> BuildSignedRelay<T>(ICursorPagedList<T> list, ICursorEncoder encoder, System.Func<T, string> keyFn)
        => list.ToRelayConnection(keyFn, encoder);

    public static Task<ICursorPagedList<T>> QueryCosmosAsync<T>(
        Container container,
        string sql,
        CursorPaginationParameters cursor,
        ICursorEncoder encoder,
        CancellationToken ct)
        => container.ToCursorPagedListAsync<T>(new QueryDefinition(sql), cursor, encoder, maxPageSize: 50, cancellationToken: ct);

    public static ValueTask<SearchRequestDescriptor<T>> PrepareElasticAsync<T>(
        SearchRequestDescriptor<T> descriptor,
        CursorPaginationParameters cursor,
        ICursorEncoder encoder,
        string pitId,
        CancellationToken ct)
        => descriptor.ApplyCursorPaginationAsync(cursor, encoder, pitId: pitId, keepAlive: "5m", cancellationToken: ct);

    public static CursorPagedListMetadataMessage ToGrpcMetadata<T>(ICursorPagedList<T> list)
        => list.ToMessage();
}
```

### Explanation
1. `ToRelayConnection(list, keyFn, encoder)` signs every Relay `Edge<T>.Cursor` (`BC-019`).
2. `CosmosPaginationExtensions` handles Brotli compression and chunking for large Cosmos continuation tokens.
3. `ElasticsearchCursorPaginationExtensions` preserves `FieldValue` numeric/string types (`FV2`/`FV2P`) and Point-in-Time (`PIT`) context.
4. `PaginationGrpcExtensions` maps `ICursorPagedList` to Protobuf `optional` wire fields (`BC-020`).

### Best Practices
- Always pass an explicit `HmacCursorEncoder` to `ToRelayConnection`, `CosmosPaginationExtensions`, and `ElasticsearchCursorPaginationExtensions` in production.

### Common Pitfalls
- Passing `Last`/`Before` to `CosmosPaginationExtensions.ToCursorPagedListAsync` throws `NotSupportedException` because Cosmos continuation tokens are forward-only.
