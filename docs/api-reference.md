# Public API Reference — EricksonLopez.Pagination

> Complete Microsoft Learn-grade API reference across all 17 `EricksonLopez.Pagination.*` packages (`v3.0.0`, `.NET 10 LTS`, `netstandard2.0` for Roslyn compile-time packages).  
> Every signature and example is strictly grounded in [`docs/showcase/api-inventory.md`](showcase/api-inventory.md).

---

## `EricksonLopez.Pagination.Abstractions.PaginationParameters.Create`

### 1. Signature
```csharp
public static PaginationParameters Create(int page, int pageSize)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `page` | `int` | 1-indexed page number. | Must be `>= 1` | None (required) |
| `pageSize` | `int` | Items per page. | Must be between `1` and `100,000` | None (required) |

### 3. Returns
A validated immutable `PaginationParameters` readonly record struct (`IParsable<PaginationParameters>`).

### 4. Exceptions & Failure Contracts
- Throws `ArgumentOutOfRangeException` when `page < 1`, `pageSize < 1`, or `pageSize > 100_000`.

### 5. Remarks
`PaginationParameters` implements `IParsable<PaginationParameters>` for native Minimal API `[AsParameters]` binding (`page=<n>&pageSize=<m>`). Call `GetOffset()` (`long`) or `GetCheckedSkip()` (`int`) to compute zero-based row offsets without silent 32-bit overflow.

### 6. Basic Example
```csharp
using EricksonLopez.Pagination.Abstractions;

var pagination = PaginationParameters.Create(page: 2, pageSize: 25);
int skip = pagination.GetCheckedSkip(); // 25
```

### 7. Advanced Example
```csharp
using System.Globalization;
using EricksonLopez.Pagination.Abstractions;

PaginationParameters parsed = PaginationParameters.Parse("page=4&pageSize=50", CultureInfo.InvariantCulture);
long offset = parsed.GetOffset(); // 150L (safe 64-bit multiplication)
```

### 8. Best Practices
- Always prefer `GetOffset()` or `GetCheckedSkip()` over manual `(Page - 1) * PageSize` arithmetic to prevent integer overflow.

### 9. Performance Profile
Zero heap allocation (`readonly record struct`, 8 bytes stack footprint); $O(1)$ validation and offset computation.

### 10. Common Errors
- Passing `page: 0` throws `ArgumentOutOfRangeException` because pages are strictly 1-indexed.

### 11. When to Use
Use for offset-paginated grids, admin tables, or Minimal API endpoints accepting `page` and `pageSize`.

### 12. When NOT to Use
Do not use for infinite feeds or tables >100,000 rows; use `CursorPaginationParameters` and `KeysetBuilder<T>` instead.

---

## `EricksonLopez.Pagination.Abstractions.CursorPaginationParameters.Create`

### 1. Signature
```csharp
public static CursorPaginationParameters Create(int? first = null, string? after = null, int? last = null, string? before = null)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `first` | `int?` | Forward page size (`1..100,000`). | Mutually exclusive with `last` and `before` | `null` |
| `after` | `string?` | Forward opaque cursor token. | Mutually exclusive with `last` and `before` | `null` |
| `last` | `int?` | Backward page size (`1..100,000`). | Mutually exclusive with `first` and `after` | `null` |
| `before` | `string?` | Backward opaque cursor token. | Mutually exclusive with `first` and `after` | `null` |

### 3. Returns
A validated `CursorPaginationParameters` readonly record struct (`IParsable<CursorPaginationParameters>`).

### 4. Exceptions & Failure Contracts
- Throws `ArgumentOutOfRangeException` when `first` or `last` is `< 1` or `> 100,000`.
- Throws `ArgumentException` (`BC-017`) when forward parameters (`First`/`After`) are mixed with backward parameters (`Last`/`Before`).

### 5. Remarks
Conforms strictly to the GraphQL Relay Cursor Connections specification. Use `GetPageSize(int defaultSize = 10)` to resolve effective page size against configured defaults.

### 6. Basic Example
```csharp
using EricksonLopez.Pagination.Abstractions;

var forward = CursorPaginationParameters.Create(first: 20, after: null);
int size = forward.GetPageSize(defaultSize: 10); // 20
```

### 7. Advanced Example
```csharp
using System.Globalization;
using EricksonLopez.Pagination.Abstractions;

if (CursorPaginationParameters.TryParse("last=15&before=opaqueToken", CultureInfo.InvariantCulture, out var backward))
{
    int pageSize = backward.GetPageSize(10); // 15
}
```

### 8. Best Practices
- Advance forward pagination using `cursor with { After = page.EndCursor }` rather than mutating parameters.

### 9. Performance Profile
Zero heap allocation struct (`readonly record struct`); $O(1)$ mutual-exclusion checks.

### 10. Common Errors
- Supplying both `First` and `Last` (or `After` and `Before`) throws `ArgumentException`.

### 11. When to Use
Use for all $O(\log N)$ keyset/cursor endpoints, Relay Connections, Cosmos DB, and Elasticsearch `search_after`.

### 12. When NOT to Use
Do not use when UI users require arbitrary random page jumps (e.g., "Jump to page 42"); use `PaginationParameters`.

---

## `EricksonLopez.Pagination.Abstractions.FilterParameters.From`

### 1. Signature
```csharp
public static FilterParameters From(string? filter)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `filter` | `string?` | Raw filter DSL string (`field=val,field2>=10`, `,` = AND, `\\|` = OR). Max length enforced at parse/evaluation (`AbsoluteMaxLength = 4096`). | Optional; may be `null` | None (required) |

### 3. Returns
A `FilterParameters` readonly record struct (`IParsable<FilterParameters>`).

### 4. Exceptions & Failure Contracts
- `From(string?)` does not throw; `Parse(string, IFormatProvider?)` throws `ArgumentNullException` or `FormatException` on invalid DSL syntax or exceeding `AbsoluteMaxComplexity` (`50`).

### 5. Remarks
Supports `=`, `!=`, `>`, `>=`, `<`, `<=`, `~=`, `^=`, `$=`, `!` negation, `,` (AND), and `|` (OR).

### 6. Basic Example
```csharp
using EricksonLopez.Pagination.Abstractions;

var filter = FilterParameters.From("Category=Cloud,Price>=100");
bool active = filter.HasValue; // true
```

### 7. Advanced Example
```csharp
using System.Globalization;
using EricksonLopez.Pagination.Abstractions;

FilterParameters parsed = FilterParameters.Parse("Name~=Pro|Name~=Max,IsActive=true", CultureInfo.InvariantCulture);
```

### 8. Best Practices
- Pair with `[Filterable]` attributes or `IFilterProvider<T>` to restrict exposed query fields.

### 9. Performance Profile
Zero-allocation struct wrapper (`Value` string reference); `TryParse` scans spans with zero regex allocations.

### 10. Common Errors
- Adding spaces around `|` changes literal string matching; write `a=1|a=2`.

### 11. When to Use
Use to carry URL filter expressions across Application/Presentation boundaries without ORM coupling.

### 12. When NOT to Use
Do not pass untrusted raw expressions directly to reflection `ApplyFilter` without `[Filterable]` or `allowedProperties`.

---

## `EricksonLopez.Pagination.Abstractions.SortParameters.ValidateColumnName`

### 1. Signature
```csharp
public static void ValidateColumnName(string columnName, IReadOnlySet<string> allowedProperties)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `columnName` | `string` | Dot-separated property path (`<= 200` chars, `[a-zA-Z_][a-zA-Z0-9_]*`). | Dot-separated property path (`<= 200` chars, `[a-zA-Z_][a-zA-Z0-9_]*`) | None (required) |
| `allowedProperties` | `IReadOnlySet<string>` | Non-null allowlist of permitted property names or root segments. | Non-null allowlist of permitted property names or root segments | None (required) |

### 3. Returns
`void`. Completes normally if syntax and allowlist checks pass.

### 4. Exceptions & Failure Contracts
- Throws `ArgumentNullException` if `allowedProperties` is `null`.
- Throws `ArgumentException` (`BC-010`) if `columnName` is empty, `> 200` chars, or fails alphanumeric dot-path syntax (checked *before* `allowedProperties`).
- Throws `InvalidOperationException` if `columnName` is absent from `allowedProperties`.

### 5. Remarks
Prevents SQL/LINQ property injection and ReDoS attacks via `GeneratedRegex` and length pre-checks. Also available with `IEnumerable<string>? allowedProperties = null`.

### 6. Basic Example
```csharp
using System;
using System.Collections.Generic;
using EricksonLopez.Pagination.Abstractions;

IReadOnlySet<string> allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Id", "Price", "Name" };
SortParameters.ValidateColumnName("Price", allowed);
```

### 7. Advanced Example
```csharp
using System.Collections.Frozen;
using EricksonLopez.Pagination.Abstractions;

var frozen = new[] { "CreatedAt", "Id", "Tenant.Code" }.ToFrozenSet(System.StringComparer.OrdinalIgnoreCase);
SortParameters.ValidateColumnName("Tenant.Code", frozen);
```

### 8. Best Practices
- Pass `HashSet<string>` or `FrozenSet<string>` to leverage zero-allocation `AlternateLookup<ReadOnlySpan<char>>`.

### 9. Performance Profile
Zero heap allocation on `HashSet<string>` and `FrozenSet<string>` fast paths; $O(1)$ allowlist lookup.

### 10. Common Errors
- Putting SQL expressions (e.g., `COALESCE(A, B)`) inside `allowedProperties` throws `ArgumentException` because syntax validation executes first.

### 11. When to Use
Use whenever user-supplied `SortParameters` drives `ApplySort` or dynamic SQL `ORDER BY` clauses.

### 12. When NOT to Use
Do not use for validating table names in Dapper; `CursorSqlBuilder.From` performs its own SQL table identifier validation.

---

## `EricksonLopez.Pagination.HmacCursorEncoder.Encode`

### 1. Signature
```csharp
public string? Encode(string? rawCursor)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `rawCursor` | `string?` | Plain boundary payload to authenticate. If `null` or empty, returns `null`. | Optional; may be `null` | None (required) |

### 3. Returns
`string?` containing a Base64Url-encoded binary v3 (`0x03`) frame authenticated with HMAC-SHA256, optional TTL, optional tenant binding, and optional replay nonce.

### 4. Exceptions & Failure Contracts
- Throws `ObjectDisposedException` if the encoder instance has been disposed.
- Constructors throw `ArgumentException` if `secretKey` is shorter than 32 bytes (256 bits).

### 5. Remarks
Implements `ICursorEncoder` and `IDisposable`. Verification in `Decode`/`DecodeAsync` uses `CryptographicOperations.FixedTimeEquals`, enforces `MaxCursorInputLength = 8192`, and validates optional `ICursorReplayStore` nonces.

### 6. Basic Example
```csharp
using System.Security.Cryptography;
using EricksonLopez.Pagination;

byte[] key = RandomNumberGenerator.GetBytes(32);
using var encoder = new HmacCursorEncoder(key);
string? token = encoder.Encode("1042");
string? raw = encoder.Decode(token); // "1042"
```

### 7. Advanced Example
```csharp
using System;
using System.Security.Cryptography;
using System.Threading.Tasks;
using EricksonLopez.Pagination;

byte[] key = RandomNumberGenerator.GetBytes(32);
var replayStore = new InMemoryCursorReplayStore();
using var encoder = new HmacCursorEncoder(
    secretKey: key,
    timeToLive: TimeSpan.FromMinutes(15),
    clockSkewTolerance: TimeSpan.FromSeconds(30),
    replayStore: replayStore,
    tenantContextProvider: static () => "tenant-alpha");

string? token = encoder.Encode("2026-01-01T00:00:00Z|1042");
string? verified = await encoder.DecodeAsync(token);
```

### 8. Best Practices
- Configure a singleton `HmacCursorEncoder` in `AddPagination(o => o.Cursor.Encoder = ...)` with a 32+ byte secret from Secrets Manager/Vault.

### 9. Performance Profile
Sub-microsecond encode/decode (< 0.5 us) using stack-allocated HMAC buffers and zero-allocation `FixedTimeEquals`.

### 10. Common Errors
- Using `HmacCursorEncoder.DevelopmentDefault` in `Production` throws `InvalidOperationException` at startup (`BC-016`) and triggers analyzer `PAG008`.

### 11. When to Use
Use in all production keyset pagination, Relay connections, Cosmos DB, and Elasticsearch deployments.

### 12. When NOT to Use
Do not use `HmacCursorEncoder` if cursor payloads contain sensitive PII that must be encrypted rather than merely tamper-proof (`ADR-0014`).

---

## `EricksonLopez.Pagination.PagedListExtensions.LazyMap`

### 1. Signature
```csharp
public static IPagedList<TResult> LazyMap<TSource, TResult>(this IPagedList<TSource> source, Func<TSource, TResult> selector)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `source` | `IPagedList<TSource>` | Non-null source paged list (also overloaded for `ICountedPagedList<TSource>`). | Non-null source paged list (also overloaded for `ICountedPagedList<TSource>`) | None (required) |
| `selector` | `Func<TSource, TResult>` | Non-null projection delegate executed lazily on element access or enumeration. | Non-null projection delegate executed lazily on element access or enumeration | None (required) |

### 3. Returns
A deferred `IPagedList<TResult>` (or `ICountedPagedList<TResult>`) preserving all pagination metadata (`Page`, `PageSize`, `TotalCount`, `TotalPages`, `HasNextPage`, `HasPreviousPage`).

### 4. Exceptions & Failure Contracts
- Throws `ArgumentNullException` if `source` or `selector` is `null`.

### 5. Remarks
Defers projection until JSON serialization or enumeration, eliminating intermediate `TResult[]` / `List<TResult>` heap allocations on hot API paths.

### 6. Basic Example
```csharp
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;

var entities = PagedList<int>.WithCount([1, 2, 3], PaginationParameters.Default, 3);
IPagedList<string> dtos = entities.LazyMap(id => $"Item-{id}");
```

### 7. Advanced Example
```csharp
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;

ICountedPagedList<int> counted = CountedPagedList<int>.WithCount([10, 20], new PaginationParameters(1, 2), 100);
ICountedPagedList<decimal> prices = counted.LazyMap(x => x * 1.15m);
```

### 8. Best Practices
- Use `LazyMap` when the resulting collection is serialized once over HTTP; use `Map` when callers index elements repeatedly.

### 9. Performance Profile
$O(1)$ wrapper allocation; zero intermediate array/list allocation.

### 10. Common Errors
- Enumerating a `LazyMap` result multiple times re-invokes `selector` on each pass; use `.Map(...)` if multiple enumerations occur.

### 11. When to Use
Use on high-throughput REST endpoints mapping entities to DTOs right before `ToPagedResponse()`.

### 12. When NOT to Use
Do not use when `selector` performs expensive I/O or is enumerated multiple times; use eager `.Map(...)` or server-side `Select(...)`.

---

## `EricksonLopez.Pagination.EntityFrameworkCore.QueryableExtensions.Keyset`

### 1. Signature
```csharp
public static KeysetBuilder<T> Keyset<T>(
    this IQueryable<T> source,
    CursorPaginationParameters parameters,
    int defaultPageSize = 10,
    ICursorEncoder? cursorEncoder = null,
    bool acceptLegacyCursors = false)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `source` | `IQueryable<T>` | Non-null EF Core `IQueryable<T>` (must NOT be pre-ordered; `PAG004`). | Non-null EF Core `IQueryable<T>` (must NOT be pre-ordered; `PAG004`) | None (required) |
| `parameters` | `CursorPaginationParameters` | Cursor pagination parameters (`First`/`After` or `Last`/`Before`). | Must satisfy contract type and state invariants | None (required) |
| `defaultPageSize` | `int` | Fallback page size when `First`/`Last` is null (`>= 1`). | Fallback page size when `First`/`Last` is null (`>= 1`) | `10` |
| `cursorEncoder` | `ICursorEncoder?` | Explicit secure cursor encoder (`PAG006`). | Optional; may be `null` | `null` |
| `acceptLegacyCursors` | `bool` | Legacy v1 cursor opt-in; defaults to `false` (`BC-015`). | Must satisfy contract type and state invariants | `false` |

### 3. Returns
A fluent `KeysetBuilder<T>` supporting `.WithTenant(...)`, `.Ascending(...)`, `.Descending(...)`, `.SortBy(...)`, `.ToCursorPagedListAsync(...)`, `.ToPagedAsyncEnumerable()`, `.ToStreamingAsyncEnumerable(...)`, and `.GetKeysetSchemaFingerprint()`.

### 4. Exceptions & Failure Contracts
- Throws `ArgumentNullException` if `source` is `null`.
- Terminal `ToCursorPagedListAsync` throws `InvalidOperationException` if no sort columns were registered, or `InvalidPaginationCursorException` / `ExpiredPaginationCursorException` / `ReplayedPaginationCursorException` on invalid cursors.

### 5. Remarks
Injects index-seek bounding conditions (`ADR-0019`), parameterizes cursor values via `KeysetCursorValueBox<TValue>` (`BC-022`), and validates 32-bit FNV-1a schema fingerprints (`ADR-0007`).

### 6. Basic Example
```csharp
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.EntityFrameworkCore;

public static Task<ICursorPagedList<Item>> FetchAsync(IQueryable<Item> query, CursorPaginationParameters cursor, ICursorEncoder encoder, CancellationToken ct)
    => query.Keyset(cursor, cursorEncoder: encoder)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync(cancellationToken: ct);

public sealed class Item { public int Id { get; set; } }
```

### 7. Advanced Example
```csharp
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.EntityFrameworkCore;

public static Task<ICursorPagedList<string>> FetchTenantAsync(
    IQueryable<TenantItem> query,
    CursorPaginationParameters cursor,
    ICursorEncoder encoder,
    CancellationToken ct)
    => query.Where(x => x.TenantId == "t1")
            .Keyset(cursor, defaultPageSize: 25, cursorEncoder: encoder)
            .WithTenant("t1")
            .Descending(x => x.CreatedAt)
            .Ascending(x => x.Id)
            .ToCursorPagedListAsync(x => x.Name, cancellationToken: ct);

public sealed class TenantItem { public int Id { get; set; } public string TenantId { get; set; } = ""; public string Name { get; set; } = ""; public DateTimeOffset CreatedAt { get; set; } }
```

### 8. Best Practices
- Keep keyset chains to `<= 5` columns (`PAG007`) and end with a unique tie-breaker.

### 9. Performance Profile
$O(\log N)$ B-Tree index seek regardless of page depth; fetches `PageSize + 1` in a single query.

### 10. Common Errors
- Calling `.OrderBy(...)` before `.Keyset(...)` triggers analyzer `PAG004`.

### 11. When to Use
Use for all large-table EF Core endpoints, infinite feeds, and multi-tenant cursor APIs.

### 12. When NOT to Use
Do not use when random page-number jumps (`page=42`) are mandatory; use `ToPagedListAsync` or `ToPagedListDeferredAsync`.

---

## `EricksonLopez.Pagination.EntityFrameworkCore.QueryableExtensions.ToPagedListAsync`

### 1. Signature
```csharp
public static Task<IPagedList<T>> ToPagedListAsync<T>(
    this IQueryable<T> source,
    PaginationParameters parameters,
    bool countTotal = true,
    int? maxPageSize = null,
    bool useApproximateCount = false,
    IPaginationOptions? options = null,
    CancellationToken cancellationToken = default)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `source` | `IQueryable<T>` | Ordered queryable (`OrderBy` required by `PAG002`). | Ordered queryable (`OrderBy` required by `PAG002`) | None (required) |
| `parameters` | `PaginationParameters` | Offset page and page size. | Must satisfy contract type and state invariants | None (required) |
| `countTotal` | `bool` | Whether to execute `COUNT(*)`. Set `false` for `N+1` lookahead. | Must satisfy contract type and state invariants | `true` |
| `maxPageSize` | `int?` | Upper clamp for `PageSize` (falls back to `options?.MaxPageSize` or default). | Optional; may be `null` | `null` |
| `useApproximateCount` | `bool` | Uses database catalog statistics when supported. | Must satisfy contract type and state invariants | `false` |
| `options` | `IPaginationOptions?` | Optional configuration contract. | Optional; may be `null` | `null` |
| `cancellationToken` | `CancellationToken` | Cooperative cancellation token. | Cooperative cancellation token; checked before I/O or async waits | `default` (`CancellationToken.None`) |

### 3. Returns
A `Task<IPagedList<T>>` (`CountedPagedList<T>` when `countTotal: true`, `PagedList<T>` otherwise).

### 4. Exceptions & Failure Contracts
- Throws `ArgumentNullException` if `source` is `null`.
- Throws `ArgumentOutOfRangeException` if `(Page - 1) * EffectivePageSize > int.MaxValue` (`BC-011`).

### 5. Remarks
Additional overloads support `Expression<Func<T, TResult>> selector` projection and integrated `FilterParameters` + `SortParameters` pipelines.

### 6. Basic Example
```csharp
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.EntityFrameworkCore;

public static Task<IPagedList<Row>> GetPageAsync(IQueryable<Row> rows, PaginationParameters p, CancellationToken ct)
    => rows.OrderBy(r => r.Id).ToPagedListAsync(p, cancellationToken: ct);

public sealed class Row { public int Id { get; set; } }
```

### 7. Advanced Example
```csharp
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.EntityFrameworkCore;

public static Task<IPagedList<string>> SearchAsync(
    IQueryable<Row> rows,
    FilterParameters filter,
    SortParameters sort,
    PaginationParameters p,
    CancellationToken ct)
    => rows.ToPagedListAsync(filter, sort, r => r.Name, p, allowedProperties: ["Id", "Name"], cancellationToken: ct);

public sealed class Row { public int Id { get; set; } public string Name { get; set; } = ""; }
```

### 8. Best Practices
- Use `ToPagedListWithoutCountAsync` when total counts are unnecessary.

### 9. Performance Profile
Two DB round-trips (`COUNT(*)` + `OFFSET/FETCH`) when `countTotal: true`; $O(N)$ relative to offset depth.

### 10. Common Errors
- Omitting `.OrderBy(...)` before `ToPagedListAsync` triggers `PAG002`.

### 11. When to Use
Use for small-to-medium datasets or admin data grids requiring numbered pages.

### 12. When NOT to Use
Do not use on deep pages (`PageDepth > 500`) over millions of rows; use `Keyset(...)` or `ToPagedListDeferredAsync`.

---

## `EricksonLopez.Pagination.EntityFrameworkCore.KeysetPartitioningExtensions.PartitionByKeysetAsync`

### 1. Signature
```csharp
public static Task<IReadOnlyList<KeysetPartition<int>>> PartitionByKeysetAsync<T>(
    this IQueryable<T> source,
    Expression<Func<T, int>> keySelector,
    int partitionCount,
    ICursorEncoder? cursorEncoder = null,
    CancellationToken cancellationToken = default)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `source` | `IQueryable<T>` | Queryable dataset to partition. | Non-null reference required (`ArgumentNullException` if `null`) | None (required) |
| `keySelector` | `Expression<Func<T, int>>` | Integer (or `long` overload) primary/unique key selector. | Must satisfy contract type and state invariants | None (required) |
| `partitionCount` | `int` | Desired number of disjoint ranges (`>= 1`). | Desired number of disjoint ranges (`>= 1`) | None (required) |
| `cursorEncoder` | `ICursorEncoder?` | Optional encoder for pre-signed boundary cursors. | Optional; may be `null` | `null` |
| `cancellationToken` | `CancellationToken` | Cancellation token. | Cooperative cancellation token; checked before I/O or async waits | `default` (`CancellationToken.None`) |

### 3. Returns
`Task<IReadOnlyList<KeysetPartition<int>>>` (or `<long>`) containing inclusive `[LowerBound, UpperBound]` boundaries.

### 4. Exceptions & Failure Contracts
- Throws `ArgumentNullException` if `source` or `keySelector` is `null`.
- Throws `ArgumentOutOfRangeException` if `partitionCount < 1`.

### 5. Remarks
Also exposed as `SplitKeysetPartitionsAsync`. Ideal for parallel ETL workers (`ADR-0036`).

### 6. Basic Example
```csharp
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.EntityFrameworkCore;

public static Task<IReadOnlyList<KeysetPartition<int>>> PartitionAsync(IQueryable<Item> q, CancellationToken ct)
    => q.SplitKeysetPartitionsAsync(x => x.Id, partitionCount: 4, cancellationToken: ct);

public sealed class Item { public int Id { get; set; } }
```

### 7. Advanced Example
```csharp
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.EntityFrameworkCore;

public static async Task StreamPartitionsAsync(IQueryable<Item> q, ICursorEncoder encoder, CancellationToken ct)
{
    var parts = await q.PartitionByKeysetAsync(x => (long)x.Id, 4, encoder, ct);
    foreach (var part in parts)
    {
        await foreach (var item in q.Where(x => x.Id >= part.LowerBound && x.Id <= part.UpperBound).AsKeysetStreamAsync(x => x.Id, cursorEncoder: encoder, cancellationToken: ct))
        {
            _ = item.Id;
        }
    }
}

public sealed class Item { public long Id { get; set; } }
```

### 8. Best Practices
- Pair with independent `IServiceScope` / `DbContext` instances per worker.

### 9. Performance Profile
Executes $O(P)$ `MIN`/`MAX`/percentile boundary probes once upfront; workers then stream in $O(\log N)$ per chunk.

### 10. Common Errors
- Forgetting `<= part.UpperBound` causes workers to overlap into adjacent partitions.

### 11. When to Use
Use for parallel batch backfills, ETL migrations, and distributed background processing.

### 12. When NOT to Use
Do not use for user-facing HTTP requests; use `Keyset(...)`.

---

## `EricksonLopez.Pagination.Dapper.DapperKeysetBuilder.ExecuteAsync`

### 1. Signature
```csharp
public Task<ICursorPagedList<T>> ExecuteAsync(CancellationToken cancellationToken = default)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `cancellationToken` | `CancellationToken` | Optional cancellation token forwarded to Dapper `CommandDefinition`. | Cooperative cancellation token; checked before I/O or async waits | `default` (`CancellationToken.None`) |

### 3. Returns
`Task<ICursorPagedList<T>>` containing materialized rows and signed `StartCursor` / `EndCursor`.

### 4. Exceptions & Failure Contracts
- Throws `ArgumentException` in `From(...)` if table identifier syntax fails `ValidateTableName` (`BC-009`).
- Throws `InvalidOperationException` if `OrderBy`/`ThenBy` count mismatches `WithCursorColumns`/`WithCursorDecoder` (`BC-013`).

### 5. Remarks
Supports `DatabaseDialect` (`PostgreSql`, `MySql`, `Sqlite`, `SqlServer`, `Oracle`), `.WithTenant(...)`, `.WithEncoder(...)`, symmetric percent-encoding (`%25`, `%7C`), and `Keyset` parameterization.

### 6. Basic Example
```csharp
using System.Data;
using System.Globalization;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Dapper;

public static Task<ICursorPagedList<Row>> RunAsync(IDbConnection conn, CursorPaginationParameters cursor, ICursorEncoder encoder)
    => new DapperKeysetBuilder<Row>(conn, cursor)
        .Select("Id, Name")
        .From("Products")
        .OrderBy("Id")
        .WithCursorColumns(static r => r.Id.ToString(CultureInfo.InvariantCulture))
        .WithCursorDecoder(static p => int.Parse(p[0], CultureInfo.InvariantCulture))
        .WithEncoder(encoder)
        .UseDialect(DatabaseDialect.PostgreSql)
        .ExecuteAsync();

public sealed record Row(int Id, string Name);
```

### 7. Advanced Example
```csharp
using System.Data;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Dapper;

public static Task<ICursorPagedList<Row>> RunCompositeAsync(IDbConnection conn, CursorPaginationParameters cursor, ICursorEncoder encoder, CancellationToken ct)
    => new DapperKeysetBuilder<Row>(conn, cursor)
        .Select("Id, Price")
        .From("Products")
        .Where("IsActive = @Active")
        .WithParam(new { Active = true })
        .OrderBy("Price", SortDirection.Descending)
        .ThenBy("Id", SortDirection.Ascending)
        .WithCursorColumns(
            static r => r.Price.ToString(CultureInfo.InvariantCulture),
            static r => r.Id.ToString(CultureInfo.InvariantCulture))
        .WithCursorDecoder(
            static p => decimal.Parse(p[0], CultureInfo.InvariantCulture),
            static p => int.Parse(p[1], CultureInfo.InvariantCulture))
        .WithTenant("tenant-alpha")
        .WithEncoder(encoder)
        .UseDialect(DatabaseDialect.SqlServer)
        .ExecuteAsync(ct);

public sealed record Row(int Id, decimal Price);
```

### 8. Best Practices
- Always specify `.UseDialect(...)` matching your target database engine and `.WithEncoder(...)` from DI.

### 9. Performance Profile
Single parameterized SQL round-trip fetching `PageSize + 1` rows with zero ORM change tracking overhead.

### 10. Common Errors
- Passing inline subqueries into `.From("(SELECT ...) x")` throws `ArgumentException` (`BC-009`).

### 11. When to Use
Use for raw SQL microservices requiring multi-column keyset pagination across PostgreSQL/SQL Server/MySQL/SQLite/Oracle.

### 12. When NOT to Use
Do not use when EF Core `IQueryable<T>` already models your domain entities; use `KeysetBuilder<T>` in `EntityFrameworkCore`.

---

## `EricksonLopez.Pagination.Dapper.SqlStatementAnalyzer.AppendCursorFilter`

### 1. Signature
```csharp
public static string AppendCursorFilter(string sql, string predicate)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `sql` | `string` | Non-empty base SQL query. | Non-empty base SQL query | None (required) |
| `predicate` | `string` | Non-empty seek/filter predicate to inject before trailing `GROUP BY` or `HAVING`. | Non-empty seek/filter predicate to inject before trailing `GROUP BY` or `HAVING` | None (required) |

### 3. Returns
`string` containing the rewritten SQL with `WHERE <predicate>` or `AND <predicate>` placed at the final top-level query branch.

### 4. Exceptions & Failure Contracts
- Throws `ArgumentException` if `sql` or `predicate` is `null` or whitespace.

### 5. Remarks
Uses `AnalyzeTopLevelQuery` (depth-0 lexical scanner skipping quoted identifiers, string literals, comments, and PostgreSQL `$$` dollar-quotes).

### 6. Basic Example
```csharp
using EricksonLopez.Pagination.Dapper;

string rewritten = SqlStatementAnalyzer.AppendCursorFilter("SELECT Id FROM Orders GROUP BY Id", "Id > @Cursor");
```

### 7. Advanced Example
```csharp
using EricksonLopez.Pagination.Dapper;

const string query = "SELECT Id, COUNT(*) AS C FROM Orders WHERE Status = 'Paid' GROUP BY Id HAVING COUNT(*) > 1";
bool hasWhere = SqlStatementAnalyzer.HasTopLevelWhereClause(query); // true
SqlStatementAnalyzer.AnalyzeTopLevelQuery(query, out bool foundWhere, out int tailIndex);
string safeSql = SqlStatementAnalyzer.AppendCursorFilter(query, "Id > @Cursor");
```

### 8. Best Practices
- Combine with parameterized predicates (`Id > @Cursor`), never interpolated user input.

### 9. Performance Profile
Single-pass $O(L)$ span scan over SQL string length $L$; zero regex backtracking.

### 10. Common Errors
- Passing SQL fragments containing unbalanced parentheses yields unexpected depth tracking.

### 11. When to Use
Use when injecting keyset seek conditions into arbitrary raw SQL templates before `GROUP BY`/`HAVING`.

### 12. When NOT to Use
Do not use when `DapperKeysetBuilder<T>` or `CursorSqlBuilder` already constructs the full query.

---

## `EricksonLopez.Pagination.Dapper.DbConnectionPaginationExtensions.ToPagedListWithWindowCountAsync`

### 1. Signature
```csharp
public static Task<IPagedList<T>> ToPagedListWithWindowCountAsync<T, TRow>(
    this IDbConnection connection,
    string sql,
    PaginationParameters parameters,
    Func<TRow, T> itemSelector,
    Func<TRow, long> windowCountSelector,
    string? fallbackCountSql = null,
    object? param = null,
    IDbTransaction? transaction = null,
    int? commandTimeout = null,
    CommandType? commandType = null,
    int? maxPageSize = 1000,
    IPagedListFactory? factory = null,
    CancellationToken cancellationToken = default)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `connection` | `IDbConnection` | Open or Dapper-managed DB connection. | Non-null reference required (`ArgumentNullException` if `null`) | None (required) |
| `sql` | `string` | SQL query returning `COUNT(*) OVER()` alongside row columns. | Non-null reference required (`ArgumentNullException` if `null`) | None (required) |
| `parameters` | `PaginationParameters` | Offset pagination parameters. | Must satisfy contract type and state invariants | None (required) |
| `itemSelector` | `Func<TRow, T>` | Maps row projection to item `T`. | Non-null reference required (`ArgumentNullException` if `null`) | None (required) |
| `windowCountSelector` | `Func<TRow, long>` | Extracts `COUNT(*) OVER()` total count from the first row. | Non-null reference required (`ArgumentNullException` if `null`) | None (required) |
| `fallbackCountSql` | `string?` | Optional scalar `COUNT(*)` executed only when `Page > 1` returns 0 rows. | Optional; may be `null` | `null` |
| `param` | `object?` | User query parameters (must not collide with `__Pagination_Skip__`, `__Pagination_PageSize__`, `__Pagination_Limit__`). | User query parameters (must not collide with `__Pagination_Skip__`, `__Pagination_PageSize__`, `__Pagination_Limit__`) | `null` |
| `transaction` | `IDbTransaction?` | Optional transaction. | Optional; may be `null` | `null` |
| `commandTimeout` | `int?` | Optional timeout in seconds. | Optional; may be `null` | `null` |
| `commandType` | `CommandType?` | Optional command type. | Optional; may be `null` | `null` |
| `maxPageSize` | `int?` | Page size cap (default `1000`). | Optional; may be `null` | `1000` |
| `factory` | `IPagedListFactory?` | Optional paged list factory. | Optional; may be `null` | `null` |
| `cancellationToken` | `CancellationToken` | Cancellation token. | Cooperative cancellation token; checked before I/O or async waits | `default` (`CancellationToken.None`) |

### 3. Returns
`Task<IPagedList<T>>` with exact total count when rows exist or `fallbackCountSql` is supplied, or `TotalCount == null` on empty out-of-range pages without fallback.

### 4. Exceptions & Failure Contracts
- Throws `ArgumentNullException` / `ArgumentException` for null arguments or invalid SQL.
- Throws `InvalidOperationException` if `param` declares reserved `__Pagination_*` keys.

### 5. Remarks
Prevents the classic `COUNT(*) OVER()` trap where requesting an empty page (`Page > 1`) falsely reports `TotalCount = 0`.

### 6. Basic Example
```csharp
using System.Data;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Dapper;

public static Task<IPagedList<Row>> FetchAsync(IDbConnection conn, PaginationParameters p)
    => conn.ToPagedListWithWindowCountAsync<Row, Row>(
        "SELECT Id, Name, COUNT(*) OVER() AS Total FROM Products ORDER BY Id LIMIT @__Pagination_Limit__ OFFSET @__Pagination_Skip__",
        p,
        static r => r,
        static r => r.Total,
        fallbackCountSql: "SELECT COUNT(*) FROM Products");

public sealed record Row(int Id, string Name, long Total);
```

### 7. Advanced Example
```csharp
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Dapper;

public static Task<IPagedList<ItemDto>> FetchProjectedAsync(IDbConnection conn, PaginationParameters p, CancellationToken ct)
    => conn.ToPagedListWithWindowCountAsync<ItemDto, Row>(
        "SELECT Id, Name, COUNT(*) OVER() AS Total FROM Products WHERE Category = @Cat ORDER BY Id LIMIT @__Pagination_Limit__ OFFSET @__Pagination_Skip__",
        p,
        static r => new ItemDto(r.Id, r.Name),
        static r => r.Total,
        fallbackCountSql: "SELECT COUNT(*) FROM Products WHERE Category = @Cat",
        param: new { Cat = "Cloud" },
        cancellationToken: ct);

public sealed record Row(int Id, string Name, long Total);
public sealed record ItemDto(int Id, string Name);
```

### 8. Best Practices
- Always pass `fallbackCountSql` when callers expect non-null `TotalCount` even if they request a page past the end.

### 9. Performance Profile
Single database round-trip for 99.9% of queries; fallback scalar query runs only on empty `Page > 1` requests.

### 10. Common Errors
- Using `@__Pagination_Limit__` in your custom `param` object throws `InvalidOperationException`.

### 11. When to Use
Use for Dapper offset grids needing exact total counts in one query.

### 12. When NOT to Use
Do not use when exact total count is unneeded; use `ToPagedListAsync(..., countTotal: false)` or `DapperKeysetBuilder<T>`.

---

## `EricksonLopez.Pagination.Cosmos.CosmosPaginationExtensions.ToCursorPagedListAsync`

### 1. Signature
```csharp
public static Task<ICursorPagedList<T>> ToCursorPagedListAsync<T>(
    this Container container,
    QueryDefinition queryDefinition,
    CursorPaginationParameters parameters,
    ICursorEncoder? cursorEncoder,
    int? maxPageSize = null,
    CancellationToken cancellationToken = default)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `container` | `Container` | Azure Cosmos DB `Container` instance. | Must satisfy contract type and state invariants | None (required) |
| `queryDefinition` | `QueryDefinition` | Cosmos SQL `QueryDefinition`. | Must satisfy contract type and state invariants | None (required) |
| `parameters` | `CursorPaginationParameters` | Forward-only (`First`/`After`) cursor parameters. | Must satisfy contract type and state invariants | None (required) |
| `cursorEncoder` | `ICursorEncoder?` | Signed cursor encoder (overloads also accept omitted encoder or `IServiceProvider`). | Optional; may be `null` | None (required) |
| `maxPageSize` | `int?` | Optional maximum item count (`>= 1`). | Optional maximum item count (`>= 1`) | `null` |
| `cancellationToken` | `CancellationToken` | Cooperative cancellation token. | Cooperative cancellation token; checked before I/O or async waits | `default` (`CancellationToken.None`) |

### 3. Returns
`Task<ICursorPagedList<T>>` wrapping page items and signed/compressed `EndCursor`.

### 4. Exceptions & Failure Contracts
- Throws `ArgumentNullException` if `container` or `queryDefinition` is `null`.
- Throws `ArgumentOutOfRangeException` if `maxPageSize < 1`.
- Throws `NotSupportedException` if `Last` or `Before` is specified (Cosmos continuation tokens are forward-only).
- Throws `InvalidPaginationCursorException` if chunked/compressed cursor tokens fail sequence or HMAC validation.

### 5. Remarks
Automatically drains empty cross-partition continuation responses until items appear, and applies Brotli compression (`$CMP1$:`) and chunking (`$CHK1$:`) for oversized Cosmos continuation tokens.

### 6. Basic Example
```csharp
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Cosmos;
using Microsoft.Azure.Cosmos;

public static Task<ICursorPagedList<OrderDoc>> QueryAsync(Container container, CursorPaginationParameters cursor, ICursorEncoder encoder, CancellationToken ct)
    => container.ToCursorPagedListAsync<OrderDoc>(new QueryDefinition("SELECT * FROM c"), cursor, encoder, maxPageSize: 50, cancellationToken: ct);

public sealed class OrderDoc { public string Id { get; set; } = ""; }
```

### 7. Advanced Example
```csharp
using System;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Cosmos;
using Microsoft.Azure.Cosmos;

public static Task<ICursorPagedList<OrderDoc>> QueryWithDiAsync(Container container, IServiceProvider sp, CursorPaginationParameters cursor, CancellationToken ct)
{
    var query = new QueryDefinition("SELECT * FROM c WHERE c.tenantId = @t").WithParameter("@t", "tenant-alpha");
    return container.ToCursorPagedListAsync<OrderDoc>(query, cursor, sp, maxPageSize: 100, cancellationToken: ct);
}

public sealed class OrderDoc { public string Id { get; set; } = ""; }
```

### 8. Best Practices
- Pass an explicit `ICursorEncoder` or `IServiceProvider` rather than mutating `CosmosPaginationExtensions.DefaultEncoder`.

### 9. Performance Profile
Drains cross-partition Cosmos feed pages with bounded `MaxItemCount`; Brotli-compresses tokens only when exceeding 8,192 chars.

### 10. Common Errors
- Passing `Last` or `Before` throws `NotSupportedException`.

### 11. When to Use
Use for Azure Cosmos DB SQL API forward continuation pagination.

### 12. When NOT to Use
Do not use if backward navigation (`Last`/`Before`) is required; store an indexed relational/Mongo keyset or invert sort order.

---

## `EricksonLopez.Pagination.LinqToDB.QueryableLinqToDBExtensions.ToPagedListWithoutCountAsync`

### 1. Signature
```csharp
public static Task<IPagedList<T>> ToPagedListWithoutCountAsync<T>(
    this IQueryable<T> source,
    PaginationParameters parameters,
    int? maxPageSize = null,
    IPaginationOptions? options = null,
    CancellationToken cancellationToken = default)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `source` | `IQueryable<T>` | Ordered LinqToDB `IQueryable<T>`. | Non-null reference required (`ArgumentNullException` if `null`) | None (required) |
| `parameters` | `PaginationParameters` | Offset page parameters. | Must satisfy contract type and state invariants | None (required) |
| `maxPageSize` | `int?` | Optional maximum page size cap. | Optional maximum page size cap | `null` |
| `options` | `IPaginationOptions?` | Optional pagination options. | Optional; may be `null` | `null` |
| `cancellationToken` | `CancellationToken` | Cooperative cancellation token. | Cooperative cancellation token; checked before I/O or async waits | `default` (`CancellationToken.None`) |

### 3. Returns
`Task<IPagedList<T>>` with `TotalCount == null` and `HasNextPage` computed via `PageSize + 1` lookahead.

### 4. Exceptions & Failure Contracts
- Throws `ArgumentOutOfRangeException` if `(Page - 1) * EffectivePageSize > int.MaxValue` (`BC-011`).

### 5. Remarks
Pair with `QueryableLinqToDBExtensions.Keyset(...)`, `QueryableCursorProjectionExtensions.ToCursorPagedListAsync`, and `KeysetStreamingLinqToDBExtensions.AsKeysetStreamAsync` for full LinqToDB coverage.

### 6. Basic Example
```csharp
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.LinqToDB;

public static Task<IPagedList<Row>> FetchAsync(IQueryable<Row> table, PaginationParameters p, CancellationToken ct)
    => table.OrderBy(x => x.Id).ToPagedListWithoutCountAsync(p, cancellationToken: ct);

public sealed class Row { public int Id { get; set; } }
```

### 7. Advanced Example
```csharp
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.LinqToDB;

public static Task<IPagedList<string>> FetchNamesAsync(IQueryable<Row> table, PaginationParameters p, CancellationToken ct)
    => table.OrderBy(x => x.Id).ToPagedListWithoutCountAsync(x => x.Name, p, maxPageSize: 50, cancellationToken: ct);

public sealed class Row { public int Id { get; set; } public string Name { get; set; } = ""; }
```

### 8. Best Practices
- Prefer `Keyset(...)` over offset queries on LinqToDB tables > 100k rows.

### 9. Performance Profile
Single SQL round-trip (`PageSize + 1` rows); eliminates `COUNT(*)`.

### 10. Common Errors
- Calling `ToPagedListAsync` on a non-LinqToDB `EnumerableQuery` fails because LinqToDB async extensions require a LinqToDB `DataConnection` provider.

### 11. When to Use
Use in LinqToDB-backed services needing fast count-less offset navigation.

### 12. When NOT to Use
Do not use when `TotalCount` or `TotalPages` is required by the UI; pass `countTotal: true` to `ToPagedListAsync`.

---

## `EricksonLopez.Pagination.MongoDB.FindFluentPaginationExtensions.ToCursorPagedListAsync`

### 1. Signature
```csharp
public static Task<ICursorPagedList<TDocument>> ToCursorPagedListAsync<TDocument, TKey>(
    this IFindFluent<TDocument, TDocument> find,
    Expression<Func<TDocument, TKey>> keySelector,
    CursorPaginationParameters parameters,
    EricksonLopez.Pagination.Abstractions.SortDirection direction = EricksonLopez.Pagination.Abstractions.SortDirection.Ascending,
    int defaultPageSize = 10,
    int? maxPageSize = null,
    ICursorEncoder? cursorEncoder = null,
    ICursorPagedListFactory? factory = null,
    ICursorDecoderRegistry? decoderRegistry = null,
    CancellationToken cancellationToken = default)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `find` | `IFindFluent<TDocument, TDocument>` | MongoDB fluent find handle. | Non-null reference required (`ArgumentNullException` if `null`) | None (required) |
| `keySelector` | `Expression<Func<TDocument, TKey>>` | Unique indexed cursor field selector. | Must satisfy contract type and state invariants | None (required) |
| `parameters` | `CursorPaginationParameters` | Forward or backward cursor parameters. | Must satisfy contract type and state invariants | None (required) |
| `direction` | `SortDirection` | `Ascending` or `Descending`. | Must satisfy contract type and state invariants | `EricksonLopez.Pagination.Abstractions.SortDirection.Ascending` |
| `defaultPageSize` | `int` | Default page size (`>= 1`). | Default page size (`>= 1`) | `10` |
| `maxPageSize` | `int?` | Maximum page size cap (`>= 1`). | Maximum page size cap (`>= 1`) | `null` |
| `cursorEncoder` | `ICursorEncoder?` | Signed cursor encoder. | Optional; may be `null` | `null` |
| `factory` | `ICursorPagedListFactory?` | Optional list factory. | Optional; may be `null` | `null` |
| `decoderRegistry` | `ICursorDecoderRegistry?` | Optional decoder registry (defaults to `DefaultMongoCursorDecoderRegistry.Instance`). | Optional; may be `null` | `null` |
| `cancellationToken` | `CancellationToken` | Cancellation token. | Cooperative cancellation token; checked before I/O or async waits | `default` (`CancellationToken.None`) |

### 3. Returns
`Task<ICursorPagedList<TDocument>>` with signed `StartCursor` and `EndCursor`.

### 4. Exceptions & Failure Contracts
- Throws `ArgumentNullException` if `find` or `keySelector` is `null`.
- Throws `ArgumentOutOfRangeException` if `maxPageSize < 1`.

### 5. Remarks
MongoDB BSON truncates `DateTime`/`DateTimeOffset` to millisecond precision; avoid relying on sub-millisecond ticks as unique cursor tie-breakers. See also `MongoObjectIdPaginationExtensions` and `MongoCursorPaginationExtensions.Keyset`.

### 6. Basic Example
```csharp
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.MongoDB;
using MongoDB.Driver;

public static Task<ICursorPagedList<Doc>> PageAsync(IFindFluent<Doc, Doc> find, CursorPaginationParameters c, ICursorEncoder encoder, CancellationToken ct)
    => find.ToCursorPagedListAsync(d => d.Seq, c, cursorEncoder: encoder, cancellationToken: ct);

public sealed class Doc { public long Seq { get; set; } }
```

### 7. Advanced Example
```csharp
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.MongoDB;
using MongoDB.Bson;
using MongoDB.Driver;

public static Task<ICursorPagedList<OidDoc>> PageByObjectIdAsync(IMongoCollection<OidDoc> col, CursorPaginationParameters c, ICursorEncoder encoder, CancellationToken ct)
    => col.ToCursorPagedListAsync(Builders<OidDoc>.Filter.Empty, d => d.Id, c, cursorEncoder: encoder, cancellationToken: ct);

public sealed class OidDoc { public ObjectId Id { get; set; } }
```

### 8. Best Practices
- Use `ObjectId` or an indexed monotonic `long` sequence as the cursor key.

### 9. Performance Profile
Executes single MongoDB `.Sort().Limit(pageSize + 1)` index scan.

### 10. Common Errors
- Using `MongoCursorPaginationExtensions.ToCursorPagedListAsync` on a non-Mongo `IQueryable<T>` throws `InvalidOperationException`.

### 11. When to Use
Use for MongoDB driver fluent queries and `ObjectId` cursor feeds.

### 12. When NOT to Use
Do not use in Native AOT trimmed deployments unless reflection-free decoder registries are verified (`[RequiresUnreferencedCode]`).

---

## `EricksonLopez.Pagination.Elasticsearch.ElasticsearchCursorPaginationExtensions.ApplyCursorPaginationAsync`

### 1. Signature
```csharp
public static ValueTask<SearchRequestDescriptor<T>> ApplyCursorPaginationAsync<T>(
    this SearchRequestDescriptor<T> descriptor,
    CursorPaginationParameters parameters,
    ICursorEncoder? encoder = null,
    string? pitId = null,
    Duration? keepAlive = null,
    CancellationToken cancellationToken = default)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `descriptor` | `SearchRequestDescriptor<T>` | Elasticsearch 8.x search request descriptor. | Must satisfy contract type and state invariants | None (required) |
| `parameters` | `CursorPaginationParameters` | Cursor parameters (`After`/`Before`, `First`/`Last`). | Must satisfy contract type and state invariants | None (required) |
| `encoder` | `ICursorEncoder?` | Signed cursor encoder (`FV2`/`FV2P` typed payload). | Optional; may be `null` | `null` |
| `pitId` | `string?` | Optional Point-in-Time ID (overrides embedded PIT when supplied). | Optional; may be `null` | `null` |
| `keepAlive` | `Duration?` | Optional PIT keep-alive window (e.g. `"5m"`). | Optional; may be `null` | `null` |
| `cancellationToken` | `CancellationToken` | Cancellation token. | Cooperative cancellation token; checked before I/O or async waits | `default` (`CancellationToken.None`) |

### 3. Returns
`ValueTask<SearchRequestDescriptor<T>>` configured with `Size(pageSize + 1)`, `SearchAfter(...)`, and `Pit(...)`.

### 4. Exceptions & Failure Contracts
- Throws `ArgumentNullException` if `descriptor` is `null`.
- Throws `InvalidPaginationCursorException` on tampered or legacy untagged cursors (`acceptLegacyCursors: false` by default).

### 5. Remarks
Pair with `CreateShardDocTieBreaker`, `ToCursorPagedList`, `TryGetExactTotalHits`, and `IsTotalCountApproximate`.

### 6. Basic Example
```csharp
using System.Threading;
using System.Threading.Tasks;
using Elastic.Clients.Elasticsearch;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Elasticsearch;

public static ValueTask<SearchRequestDescriptor<Item>> PrepareAsync(
    SearchRequestDescriptor<Item> descriptor,
    CursorPaginationParameters cursor,
    ICursorEncoder encoder,
    CancellationToken ct)
    => descriptor.ApplyCursorPaginationAsync(cursor, encoder, cancellationToken: ct);

public sealed class Item { public int Id { get; set; } }
```

### 7. Advanced Example
```csharp
using System.Threading;
using System.Threading.Tasks;
using Elastic.Clients.Elasticsearch;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Elasticsearch;

public static async Task<ICursorPagedList<Item>> ExecuteSearchAsync(
    ElasticsearchClient client,
    CursorPaginationParameters cursor,
    ICursorEncoder encoder,
    string pitId,
    CancellationToken ct)
{
    var req = new SearchRequestDescriptor<Item>();
    await req.ApplyCursorPaginationAsync(cursor, encoder, pitId: pitId, keepAlive: "5m", cancellationToken: ct);
    req.Sort(ElasticsearchCursorPaginationExtensions.CreateShardDocTieBreaker(cursor));
    SearchResponse<Item> response = await client.SearchAsync<Item>(_ => req, ct);
    return response.ToCursorPagedList(cursor, encoder);
}

public sealed class Item { public int Id { get; set; } }
```

### 8. Best Practices
- Always append `CreateShardDocTieBreaker(cursor)` when using Point-in-Time `search_after`.

### 9. Performance Profile
$O(1)$ cursor decode with exact `FieldValue` type fidelity (`long`, `double`, `bool`, `string`, `null`).

### 10. Common Errors
- Treating `HitsMetadata.Total` as exact when `IsTotalCountApproximate()` is `true` (`TotalHitsRelation.Gte`).

### 11. When to Use
Use for deep pagination beyond Elasticsearch's 10,000 `from+size` window.

### 12. When NOT to Use
Do not use for shallow search pages where simple `From`/`Size` suffices without PIT overhead.

---

## `EricksonLopez.Pagination.Redis.RedisCursorReplayStore.TryAcquireNonceAsync`

### 1. Signature
```csharp
public Task<bool> TryAcquireNonceAsync(string nonce, TimeSpan timeToLive, CancellationToken cancellationToken = default)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `nonce` | `string` | Unique cursor nonce extracted from the binary v3 cursor frame. | Non-null reference required (`ArgumentNullException` if `null`) | None (required) |
| `timeToLive` | `TimeSpan` | Expiration window matching cursor TTL. | Must satisfy method domain range / non-empty invariants | None (required) |
| `cancellationToken` | `CancellationToken` | Cancellation token. | Cooperative cancellation token; checked before I/O or async waits | `default` (`CancellationToken.None`) |

### 3. Returns
`Task<bool>` — `true` if the nonce was atomically claimed via Redis `SET NX`; `false` if already consumed (replay detected).

### 4. Exceptions & Failure Contracts
- Fails closed by default (`RedisCursorReplayStoreOptions.AllowFailOpenOnConnectionError = false`), propagating Redis connection errors unless explicitly configured to fail open.

### 5. Remarks
Register via `services.AddPaginationRedisReplayStore(connection, o => o.KeyPrefix = "app:cursor:")`. OpenTelemetry `ReplayMeter` (`"EricksonLopez.Pagination.Redis"`) emits meter version `"1.0.0"` (preserved ABI constant).

### 6. Basic Example
```csharp
using System;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Redis;
using StackExchange.Redis;

public static Task<bool> ClaimAsync(IConnectionMultiplexer mux, string nonce)
{
    var store = new RedisCursorReplayStore(mux);
    return store.TryAcquireNonceAsync(nonce, TimeSpan.FromMinutes(10));
}
```

### 7. Advanced Example
```csharp
using EricksonLopez.Pagination.Redis;
using Microsoft.Extensions.DependencyInjection;

public static void RegisterRedisReplay(IServiceCollection services)
{
    services.AddPaginationRedisReplayStore(options =>
    {
        options.KeyPrefix = "prod:pagination:nonce:";
        options.DatabaseIndex = 2;
        options.AllowFailOpenOnConnectionError = false;
    });
}
```

### 8. Best Practices
- Keep `AllowFailOpenOnConnectionError = false` on security-sensitive endpoints.

### 9. Performance Profile
Single atomic Redis `SET NX PX` network command (~0.2–1 ms intra-cluster).

### 10. Common Errors
- Using `InMemoryCursorReplayStore` in multi-pod Kubernetes clusters instead of `RedisCursorReplayStore`.

### 11. When to Use
Use in multi-instance/clustered deployments enforcing single-use anti-replay cursor tokens.

### 12. When NOT to Use
Do not use for single-process apps or local tests where `InMemoryCursorReplayStore` suffices.

---

## `EricksonLopez.Pagination.Relay.RelayPaginationExtensions.ToRelayConnection`

### 1. Signature
```csharp
public static Connection<T> ToRelayConnection<T>(
    this ICursorPagedList<T> list,
    Func<T, string> cursorSelector,
    ICursorEncoder cursorEncoder)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `list` | `ICursorPagedList<T>` | Cursor-paginated (or `IPagedList<T>` overload) source list. | Non-null reference required (`ArgumentNullException` if `null`) | None (required) |
| `cursorSelector` | `Func<T, string>` | Extracts the raw per-item cursor value. | Non-null reference required (`ArgumentNullException` if `null`) | None (required) |
| `cursorEncoder` | `ICursorEncoder` | Signs every `Edge<T>.Cursor` (`BC-019`). | Non-null reference required (`ArgumentNullException` if `null`) | None (required) |

### 3. Returns
`Connection<T>` containing `Edges` (`Edge<T>` with `Node` + `Cursor`), `PageInfo`, and `TotalCount` (when `list` implements `ICountedCursorPagedList` / `ICountedPagedList`).

### 4. Exceptions & Failure Contracts
- Throws `ArgumentNullException` if `list`, `cursorSelector`, or `cursorEncoder` is `null`.

### 5. Remarks
Six overloads cover `ICursorPagedList<T>`, `IPagedList<T>`, node projection `Func<TSource, TNode>`, and optional `ICursorEncoder` signing.

### 6. Basic Example
```csharp
using System.Globalization;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Relay;

var page = CursorPagedList<int>.Create([1, 2], "s", "e", false, true);
Connection<int> conn = page.ToRelayConnection(id => id.ToString(CultureInfo.InvariantCulture));
```

### 7. Advanced Example
```csharp
using System.Globalization;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Relay;

public static Connection<string> BuildSigned(ICursorPagedList<int> page, ICursorEncoder encoder)
    => page.ToRelayConnection(
        nodeSelector: id => $"Node-{id}",
        cursorSelector: id => id.ToString(CultureInfo.InvariantCulture),
        cursorEncoder: encoder);
```

### 8. Best Practices
- Always prefer the `ICursorEncoder`-accepting overloads when exposing Relay edge cursors to untrusted clients.

### 9. Performance Profile
$O(K)$ over page size $K$ items; Native AOT compatible (`IsAotCompatible=true`).

### 10. Common Errors
- Using the 2-argument overload over public APIs exposes unsigned raw cursor values.

### 11. When to Use
Use for GraphQL Relay Cursor Connections schemas (HotChocolate, GraphQL.NET, or REST Relay endpoints).

### 12. When NOT to Use
Do not use for standard REST offset pagination; use `PagedResponse<T>`.

---

## `EricksonLopez.Pagination.Result.PaginationResultExtensions.ExecuteResultAsync`

### 1. Signature
```csharp
public static Task<Result<TList>> ExecuteResultAsync<TList>(Func<Task<TList>> paginationQuery)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `paginationQuery` | `Func<Task<TList>>` | Asynchronous delegate executing a pagination query. | Non-null reference required (`ArgumentNullException` if `null`) | None (required) |

### 3. Returns
`Task<Result<TList>>` returning `Result.Success(list)` or `Result.Failure` wrapping `PaginationErrors.InvalidCursor`, `PaginationErrors.ExpiredCursor`, or `PaginationErrors.ReplayedCursor`.

### 4. Exceptions & Failure Contracts
- Catches `InvalidPaginationCursorException`, `ExpiredPaginationCursorException`, and `ReplayedPaginationCursorException` and converts them to structured `Error` values; unexpected infrastructure exceptions propagate normally.

### 5. Remarks
Designed for Clean Architecture CQRS handlers following functional Railway-Oriented Programming.

### 6. Basic Example
```csharp
using System.Threading.Tasks;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Result;
using EricksonLopez.Result;

Task<Result<IPagedList<int>>> res = PaginationResultExtensions.ExecuteResultAsync(
    () => Task.FromResult<IPagedList<int>>(PagedList<int>.WithCount([1, 2], PaginationParameters.Default, 2)));
```

### 7. Advanced Example
```csharp
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Result;
using EricksonLopez.Result;

public static async Task<string> FormatOutcomeAsync(Func<Task<ICursorPagedList<int>>> query)
{
    Result<ICursorPagedList<int>> result = await PaginationResultExtensions.ExecuteResultAsync(query);
    return result.IsSuccess ? $"Items={result.Value.Count}" : $"Error={result.Error.Code}";
}
```

### 8. Best Practices
- Map `PaginationErrors.ExpiredCursor` and `PaginationErrors.ReplayedCursor` to HTTP `410` / `409` at your presentation boundary.

### 9. Performance Profile
Zero extra allocation on the success path beyond `Task<Result<TList>>`.

### 10. Common Errors
- Ambiguous `PaginationResultExtensions` name when importing both `AspNetCore` and `Result` namespaces; qualify the namespace explicitly.

### 11. When to Use
Use in Application/Domain CQRS handlers returning `EricksonLopez.Result.Result<T>`.

### 12. When NOT to Use
Do not use if `PaginationExceptionHandler` in ASP.NET Core already handles cursor exceptions globally for your Minimal APIs.

---

## `EricksonLopez.Pagination.AspNetCore.PaginationServiceCollectionExtensions.AddPagination`

### 1. Signature
```csharp
public static IServiceCollection AddPagination(
    this IServiceCollection services,
    Action<PaginationCoreOptions>? configure = null,
    Action<PaginationAspNetCoreOptions>? configureAspNetCore = null)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `services` | `IServiceCollection` | Target DI container. | Non-null reference required (`ArgumentNullException` if `null`) | None (required) |
| `configure` | `Action<PaginationCoreOptions>?` | Configures page size limits, cursor encoder, anti-DoS filter limits, and tenant provider. | Optional; may be `null` | `null` |
| `configureAspNetCore` | `Action<PaginationAspNetCoreOptions>?` | Configures MVC model binder insert index and `ClampPageSizeToMax` (default `false`). | Optional; may be `null` | `null` |

### 3. Returns
The updated `IServiceCollection`.

### 4. Exceptions & Failure Contracts
- Hosted startup validation throws `InvalidOperationException` in `Production` (`BC-016`) if `HmacCursorEncoder.DevelopmentDefault` remains active without `AllowDevelopmentDefaultInProduction = true`.

### 5. Remarks
Registers `PaginationCoreOptions`, `PaginationAspNetCoreOptions`, `ICursorEncoder`, `IPagedListFactory`, `ICursorPagedListFactory`, `PaginationParametersModelBinderProvider`, and `PaginationStartupSecurityWarning`.

### 6. Basic Example
```csharp
using EricksonLopez.Pagination.AspNetCore;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();
services.AddPagination();
```

### 7. Advanced Example
```csharp
using System;
using System.Security.Cryptography;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.AspNetCore;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();
services.AddPagination(
    configure: o =>
    {
        o.DefaultPageSize = 20;
        o.MaxPageSize = 100;
        o.Cursor.Encoder = new HmacCursorEncoder(RandomNumberGenerator.GetBytes(32), timeToLive: TimeSpan.FromMinutes(30));
    },
    configureAspNetCore: asp => asp.ClampPageSizeToMax = false);
```

### 8. Best Practices
- Always configure a strong `HmacCursorEncoder` key in `configure` before deploying to Production.

### 9. Performance Profile
One-time DI registration at startup; singleton/scoped resolution per request.

### 10. Common Errors
- Omitting a production secret key causes startup failure in `ASPNETCORE_ENVIRONMENT=Production` (`BC-016`).

### 11. When to Use
Call once in `Program.cs` for all ASP.NET Core Minimal API and MVC applications.

### 12. When NOT to Use
Do not call in pure domain libraries; depend only on `EricksonLopez.Pagination.Abstractions`.

---

## `EricksonLopez.Pagination.AspNetCore.PaginationResultExtensions.ApplyETagHeaders`

### 1. Signature
```csharp
public static bool ApplyETagHeaders<T>(
    this PagedResponse<T> response,
    HttpContext httpContext,
    TimeSpan? maxAge = null,
    PaginationETagOptions? etagOptions = null)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `response` | `PagedResponse<T>` | Response envelope (also overloaded for `CursorPagedResponse<T>`). | Must satisfy contract type and state invariants | None (required) |
| `httpContext` | `HttpContext` | Current HTTP context (`Response.Headers` and `Request.Headers.IfNoneMatch`). | Must satisfy contract type and state invariants | None (required) |
| `maxAge` | `TimeSpan?` | Optional `Cache-Control: private, max-age=<sec>` duration. | Optional; may be `null` | `null` |
| `etagOptions` | `PaginationETagOptions?` | Optional custom ETag factory (`CustomETagFactory` / `CustomCursorETagFactory`) for Native AOT. | Optional; may be `null` | `null` |

### 3. Returns
`bool` — `true` if the client's `If-None-Match` header matches the computed ETag (caller should return `304 Not Modified`).

### 4. Exceptions & Failure Contracts
- Marked `[RequiresUnreferencedCode]` / `[RequiresDynamicCode]` when `etagOptions.CustomETagFactory` is omitted.

### 5. Remarks
Defaults to `Cache-Control: private` (`BC-021`) to prevent cross-tenant caching in shared proxies/CDNs.

### 6. Basic Example
```csharp
using System;
using EricksonLopez.Pagination.AspNetCore;
using Microsoft.AspNetCore.Http;

public static IResult WriteCached<T>(PagedResponse<T> response, HttpContext ctx)
    => response.ApplyETagHeaders(ctx, TimeSpan.FromMinutes(2))
        ? Results.StatusCode(StatusCodes.Status304NotModified)
        : Results.Ok(response);
```

### 7. Advanced Example
```csharp
using System;
using EricksonLopez.Pagination.AspNetCore;
using Microsoft.AspNetCore.Http;

public static bool ApplyAotETag<T>(PagedResponse<T> response, HttpContext ctx)
{
    var opts = new PaginationETagOptions
    {
        CustomETagFactory = static obj => obj is PagedResponse<T> r ? $"{r.Page}:{r.PageSize}:{r.Items.Count}" : "empty"
    };
    return response.ApplyETagHeaders(ctx, TimeSpan.FromMinutes(5), opts);
}
```

### 8. Best Practices
- Provide `CustomETagFactory` / `CustomCursorETagFactory` in Native AOT services.

### 9. Performance Profile
Computes deterministic 64-bit truncated SHA-256 ETag; eliminates body serialization on `304` hits.

### 10. Common Errors
- Expecting `Cache-Control: public` by default; `BC-021` enforces `private` for multi-tenant safety.

### 11. When to Use
Use on cacheable REST catalog and feed endpoints supporting RFC 7232 conditional requests.

### 12. When NOT to Use
Do not use when responses contain volatile per-request security nonces that invalidate ETags on every call.

---

## `EricksonLopez.Pagination.AspNetCore.PaginationExceptionHandler.TryHandleAsync`

### 1. Signature
```csharp
public ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `httpContext` | `HttpContext` | Current HTTP request/response context. | Must satisfy contract type and state invariants | None (required) |
| `exception` | `Exception` | Unhandled exception raised in the pipeline. | Must satisfy contract type and state invariants | None (required) |
| `cancellationToken` | `CancellationToken` | Request cancellation token. | Cooperative cancellation token; checked before I/O or async waits | None (required) |

### 3. Returns
`ValueTask<bool>` — `true` if `exception` is an `InvalidPaginationCursorException` (or subclass) and RFC 9457 `ProblemDetails` was written; `false` otherwise.

### 4. Exceptions & Failure Contracts
- Maps `ExpiredPaginationCursorException` -> `410 Gone`, `ReplayedPaginationCursorException` -> `409 Conflict`, `InvalidPaginationCursorException` -> `400 Bad Request`.

### 5. Remarks
Uses `PaginationJsonSerializerContext.Default.ProblemDetails` for Native AOT-safe `application/problem+json` serialization.

### 6. Basic Example
```csharp
using EricksonLopez.Pagination.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

var builder = WebApplication.CreateBuilder();
builder.Services.AddExceptionHandler<PaginationExceptionHandler>();
builder.Services.AddProblemDetails();
```

### 7. Advanced Example
```csharp
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.AspNetCore;
using Microsoft.AspNetCore.Http;

public static async Task<int> HandleExpiredAsync()
{
    var handler = new PaginationExceptionHandler();
    var ctx = new DefaultHttpContext();
    ctx.Response.Body = new MemoryStream();
    await handler.TryHandleAsync(ctx, new ExpiredPaginationCursorException("tok", System.DateTimeOffset.UtcNow), CancellationToken.None);
    return ctx.Response.StatusCode; // 410
}
```

### 8. Best Practices
- Register alongside `builder.Services.AddProblemDetails()` and `app.UseExceptionHandler()`.

### 9. Performance Profile
Zero reflection; uses source-generated `PaginationJsonSerializerContext.Default.ProblemDetails`.

### 10. Common Errors
- Forgetting `app.UseExceptionHandler()` leaves cursor exceptions unhandled (`500`).

### 11. When to Use
Use in ASP.NET Core Minimal APIs and MVC apps to standardize cursor error responses.

### 12. When NOT to Use
Do not use in Railway-Oriented APIs where `ExecuteResultAsync` already intercepts cursor errors into `Result<T>`.

---

## `EricksonLopez.Pagination.Blazor.PaginationBlazorServiceCollectionExtensions.AddPaginationBlazor`

### 1. Signature
```csharp
public static IServiceCollection AddPaginationBlazor(
    this IServiceCollection services,
    Action<PaginationUIOptions>? configure = null)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `services` | `IServiceCollection` | Blazor Server or WebAssembly DI container. | Non-null reference required (`ArgumentNullException` if `null`) | None (required) |
| `configure` | `Action<PaginationUIOptions>?` | Optional delegate configuring CSS classes (`ContainerClass`, `PaginationClass`, `ListClass`, `ItemClass`, `LinkClass`, `ActiveClass`, `DisabledClass`). | Optional; may be `null` | `null` |

### 3. Returns
The updated `IServiceCollection`.

### 4. Exceptions & Failure Contracts
- Throws `ArgumentNullException` if `services` is `null`.

### 5. Remarks
Pair with `<PagedListPager>` and `<CursorPagedListPager>` components and presets `PaginationUIOptions.Bootstrap`, `PaginationUIOptions.Bootstrap5`, or `PaginationUIOptions.Tailwind`.

### 6. Basic Example
```csharp
using EricksonLopez.Pagination.Blazor;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();
services.AddPaginationBlazor();
```

### 7. Advanced Example
```csharp
using EricksonLopez.Pagination.Blazor;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();
services.AddPaginationBlazor(o =>
{
    o.ContainerClass = "my-4";
    o.ActiveClass = "bg-blue-600 text-white";
    o.DisabledClass = "opacity-50 pointer-events-none";
});
```

### 8. Best Practices
- Use `HeadlessTemplate` on `<PagedListPager>` / `<CursorPagedListPager>` for custom design systems.

### 9. Performance Profile
Components override `ShouldRender()` and guard navigation clicks with `Interlocked.CompareExchange` to prevent duplicate server callbacks.

### 10. Common Errors
- Setting `[Parameter]` properties imperatively from external C# code triggers Razor analyzer `BL0005`.

### 11. When to Use
Use in Blazor Server and Blazor WebAssembly applications rendering offset or cursor pagers.

### 12. When NOT to Use
Do not reference in backend API-only microservices.

---

## `EricksonLopez.Pagination.Grpc.PaginationGrpcExtensions.ToMessage`

### 1. Signature
```csharp
public static PagedListMetadataMessage ToMessage<T>(this IPagedList<T> pagedList)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `pagedList` | `IPagedList<T>` | Non-null paged list (also overloaded for `IPagedList`, `ICursorPagedList`, `ICursorPagedList<T>`, and custom `TResponse : IMessage`). | Non-null paged list (also overloaded for `IPagedList`, `ICursorPagedList`, `ICursorPagedList<T>`, and custom `TResponse : IMessage`) | None (required) |

### 3. Returns
A Protobuf `PagedListMetadataMessage` (or `CursorPagedListMetadataMessage`) with `optional int64` counts and `optional string` cursors (`BC-020`).

### 4. Exceptions & Failure Contracts
- Throws `ArgumentNullException` if `pagedList` is `null`.

### 5. Remarks
Pairs with `ToParameters(...)` extensions on `PaginationParametersMessage`, `CursorPaginationParametersMessage`, `FilterParametersMessage`, and `SortParametersMessage`.

### 6. Basic Example
```csharp
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Grpc;

var list = PagedList<int>.WithCount([1, 2, 3], PaginationParameters.Default, 3);
PagedListMetadataMessage msg = list.ToMessage();
```

### 7. Advanced Example
```csharp
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Grpc;

public static PaginationParameters ReadRequest(PaginationParametersMessage request, IPaginationOptions opts)
    => request.ToParameters(opts);
```

### 8. Best Practices
- Use `ToMessage(response, (resp, meta) => ...)` to populate metadata directly inside your custom `.proto` response message.

### 9. Performance Profile
Direct field mapping with zero reflection; Native AOT compatible.

### 10. Common Errors
- Ignoring `HasTotalCount` on `PagedListMetadataMessage` when `countTotal: false` was used.

### 11. When to Use
Use in gRPC services transmitting pagination requests and metadata over Protobuf.

### 12. When NOT to Use
Do not use in REST/JSON APIs; use `PagedResponse<T>` or `CursorPagedResponse<T>`.

---

## `EricksonLopez.Pagination.OpenApi.PaginationOperationTransformer.TransformAsync`

### 1. Signature
```csharp
public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `operation` | `OpenApiOperation` | OpenAPI operation metadata being transformed. | Must satisfy contract type and state invariants | None (required) |
| `context` | `OpenApiOperationTransformerContext` | Operation transformer context containing parameter descriptions. | Must satisfy contract type and state invariants | None (required) |
| `cancellationToken` | `CancellationToken` | Cancellation token. | Cooperative cancellation token; checked before I/O or async waits | None (required) |

### 3. Returns
`Task` completing after enriching `page`, `pageSize`, `first`, `last`, `after`, `before`, `filter`, and `sortBy` parameter descriptions/examples.

### 4. Exceptions & Failure Contracts
- Gracefully handles null `context` or operations without pagination parameters (`Task.CompletedTask`).

### 5. Remarks
Register via `options.AddPaginationSupport()` on `Microsoft.AspNetCore.OpenApi.OpenApiOptions` (or `SwaggerGenOptions` for Swashbuckle `PaginationOperationFilter`).

### 6. Basic Example
```csharp
using EricksonLopez.Pagination.OpenApi;
using Microsoft.AspNetCore.OpenApi;

var openApiOptions = new OpenApiOptions();
openApiOptions.AddPaginationSupport();
```

### 7. Advanced Example
```csharp
using EricksonLopez.Pagination.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Swashbuckle.AspNetCore.SwaggerGen;

public static void ConfigureSwagger(IServiceCollection services)
{
    services.AddOpenApi(o => o.AddPaginationSupport());
    services.AddSwaggerGen(o => o.AddPaginationSupport());
}
```

### 8. Best Practices
- Use `Microsoft.AspNetCore.OpenApi` (`AddOpenApi(o => o.AddPaginationSupport())`) for new .NET 10 services.

### 9. Performance Profile
Runs once at OpenAPI document generation time; zero runtime request overhead.

### 10. Common Errors
- Using deprecated `.WithOpenApi()` (`ASPDEPR002`) instead of `AddOpenApi` + `IOpenApiOperationTransformer`.

### 11. When to Use
Use to automatically document pagination, filter DSL, and sort DSL query parameters in OpenAPI/Swagger specs.

### 12. When NOT to Use
Do not use in worker services or gRPC-only hosts without HTTP OpenAPI endpoints.

---

## `EricksonLopez.Pagination.SourceGenerators.FilterProviderGenerator.Initialize`

### 1. Signature
```csharp
public void Initialize(IncrementalGeneratorInitializationContext context)
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `context` | `IncrementalGeneratorInitializationContext` | Roslyn incremental generator host context (`netstandard2.0`). | Non-null reference required (`ArgumentNullException` if `null`) | None (required) |

### 3. Returns
`void`. Emits `<Namespace>.Generated.<Entity>FilterProvider` implementing `IFilterProvider<TEntity>` for every type annotated with `[GenerateFilterProvider]`.

### 4. Exceptions & Failure Contracts
- Generated `Build(FilterParameters)` throws `ArgumentOutOfRangeException` if clauses exceed `20` or value length exceeds `1000`, and `InvalidOperationException` if property depth exceeds `3`.

### 5. Remarks
Companion generator `CursorDecoderGenerator` emits `EricksonLopez.Pagination.Generated.CursorDecoderRegistryFactory` (`SharedRegistry`, `CreateRegistry()`, `AddAotCursorDecoders()`) and reports compile-time error `PAG001` on unsupported cursor key types. Companion analyzers (`EricksonLopez.Pagination.Analyzers`) enforce `PAG002`–`PAG008`.

### 6. Basic Example
```csharp
using EricksonLopez.Pagination.Abstractions;

[GenerateFilterProvider]
public sealed class ProductFilterTarget
{
    [Filterable]
    public int Id { get; set; }

    [Filterable("product_name")]
    public string Name { get; set; } = string.Empty;
}
```

### 7. Advanced Example
```csharp
using System.Linq;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.EntityFrameworkCore;

public static IQueryable<T> ApplyGeneratedFilter<T>(IQueryable<T> query, IFilterProvider<T> provider, FilterParameters filter)
    => query.ApplyFilter(provider, filter);
```

### 8. Best Practices
- Wire `EricksonLopez.Pagination.SourceGenerators` and `EricksonLopez.Pagination.Analyzers` as `OutputItemType="Analyzer" ReferenceOutputAssembly="false"` when referencing locally, or as standard development NuGet dependencies.

### 9. Performance Profile
Zero runtime reflection, zero `ExpressionCache` dynamic compilation overhead, 100% Native AOT compatible.

### 10. Common Errors
- Leaving unannotated public properties on a `[GenerateFilterProvider]` class alongside `[Filterable]` properties emits unreachable `break` warnings (`CS0162`) in the generated switch; annotate all intended filterable properties or avoid mixing when `TreatWarningsAsErrors` is active.

### 11. When to Use
Use in all Native AOT / trimmed `.NET 10` applications performing dynamic filtering or typed cursor decoding.

### 12. When NOT to Use
Do not use `FilterProviderGenerator` when custom runtime-only `IFilterOperatorProvider<T>` operators are required; use reflection `ApplyFilter` with `customOperatorProvider`.
