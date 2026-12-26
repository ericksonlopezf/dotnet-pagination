# System Architecture

`EricksonLopez.Pagination` is a zero-allocation pagination library for .NET 10 LTS applications (`net10.0`).
It establishes a strict separation of concerns by defining clean, framework-agnostic pagination contracts (interfaces, structs, and primitives) independent of any specific data access technology, paired with specialized, high-performance integration extensions for relational ORMs, NoSQL databases, search engines, and modern transport protocols.

---

## Core Design Principles

1. **Persistence-Agnostic Core**: Core contracts (`IPagedList<T>`, `ICursorPagedList<T>`, `PaginationParameters`, `CursorPaginationParameters`, `ICursorEncoder`) have zero database dependencies.
2. **Zero-Coupling to HTTP in Domain**: Pagination semantics model dataset traversal independently of HTTP headers, query strings, or JSON response envelopes.
3. **Explicit over Magic**: No implicit `COUNT(*)` queries, no silent fallback to sequential scans, and no hidden round trips without consumer opt-in.
4. **Deterministic Keyset Seeking ($O(\log N)$)**: Keyset queries require a strictly unique tiebreaker column and compile-time safety enforced via Roslyn analyzers (`PAG002`–`PAG008` and SourceGenerator `PAG001`).
5. **Index-Seek Bounding Optimization (ADR-0019)**: Injects primary column seek bounds (`WHERE CreatedAt >= @p1 AND ...`) to guarantee relational query planners execute B-Tree Index Seeks rather than degraded index scans.
6. **Cryptographic Tamper-Proof Cursors (ADR-0017)**: High-throughput HMAC-SHA256 authenticated binary v3 wire formats (`0x03`, `S|` single-column, `M|` multi-column) with optional TTL, tenant binding, and distributed nonce replay protection (ADR-0035).
7. **Schema Drift Immunity (ADR-0007)**: FNV-1a 32-bit deterministic fingerprinting binds cursor tokens to keyset sort signatures (entity type, member names, property types, directions, and tenant scope), preventing corrupt page traversal during rolling deployments.
8. **Native AOT First**: Zero runtime reflection on hot paths; compile-time code generation via Roslyn Source Generators for cursor decoding and filter expression providers.

---

## System Topology & Package Dependencies (Mermaid 12)

All 17 packages in the ecosystem adhere to a strict layered dependency structure:

```mermaid
flowchart TD
    Abstractions["EricksonLopez.Pagination.Abstractions (Zero Dependencies)"]
    Core["EricksonLopez.Pagination (Core Engine)"]

    AspNetCore["EricksonLopez.Pagination.AspNetCore"]
    EFCore["EricksonLopez.Pagination.EntityFrameworkCore"]
    Dapper["EricksonLopez.Pagination.Dapper"]
    LinqToDB["EricksonLopez.Pagination.LinqToDB"]
    MongoDB["EricksonLopez.Pagination.MongoDB"]
    Cosmos["EricksonLopez.Pagination.Cosmos"]
    Elasticsearch["EricksonLopez.Pagination.Elasticsearch"]
    Redis["EricksonLopez.Pagination.Redis"]
    Relay["EricksonLopez.Pagination.Relay"]
    Grpc["EricksonLopez.Pagination.Grpc"]
    Blazor["EricksonLopez.Pagination.Blazor"]
    OpenApi["EricksonLopez.Pagination.OpenApi"]
    Result["EricksonLopez.Pagination.Result"]
    SrcGen["EricksonLopez.Pagination.SourceGenerators (Roslyn netstandard2.0)"]
    Analyzers["EricksonLopez.Pagination.Analyzers (Roslyn netstandard2.0)"]

    Core --> Abstractions
    AspNetCore --> Core
    EFCore --> Core
    Dapper --> Core
    Dapper --> Abstractions
    LinqToDB --> Core
    MongoDB --> Core
    Cosmos --> Core
    Elasticsearch --> Core
    Elasticsearch --> Abstractions
    Redis --> Abstractions
    Relay --> Abstractions
    OpenApi --> Abstractions
    Result --> Abstractions
    Blazor --> Abstractions
    Grpc --> Abstractions
    SrcGen -.->|"Emits AOT Initializers"| Core
    Analyzers -.->|"Enforces PAG002..PAG008"| Core
```

---

## Component Architecture & Layer Flow

```mermaid
flowchart LR
    Entry["Entry: PaginationParameters / CursorPaginationParameters / ModelBinders"] --> Guard["Guard: PaginationEndpointFilter / SortParameters.ValidateColumnName"]
    Guard --> Security["Security: HmacCursorEncoder / ICursorReplayStore"]
    Security --> Builders["Builders: KeysetBuilder&lt;T&gt; / DapperKeysetBuilder&lt;T&gt; / FilterProviderGenerator"]
    Builders --> Storage["Storage: EF Core / Dapper / LinqToDB / MongoDB / Cosmos / Elasticsearch"]
    Storage --> Output["Output: PagedResponse&lt;T&gt; / CursorPagedResponse&lt;T&gt; / Connection&lt;TNode&gt; / Result&lt;T&gt;"]
```

---

## Contract Structural Model

```mermaid
classDiagram
    class IPagedList~T~ {
        +int Page
        +int PageSize
        +long? TotalCount
        +long? TotalPages
        +bool HasPreviousPage
        +bool HasNextPage
    }
    class ICursorPagedList~T~ {
        +string? StartCursor
        +string? EndCursor
        +bool HasPreviousPage
        +bool HasNextPage
    }
    class ICursorEncoder {
        +Encode(string?) string?
        +Decode(string?) string?
        +DecodeAsync(string?, CancellationToken) ValueTask
    }
    class ICursorReplayStore {
        +TryAcquireNonce(string, TimeSpan) bool
        +TryAcquireNonceAsync(string, TimeSpan, CancellationToken) Task
    }
    class HmacCursorEncoder {
        +IsDevelopmentDefault bool
        +Dispose() void
    }
    class RedisCursorReplayStore
    class InMemoryCursorReplayStore

    ICursorEncoder <|.. HmacCursorEncoder
    ICursorReplayStore <|.. RedisCursorReplayStore
    ICursorReplayStore <|.. InMemoryCursorReplayStore
    HmacCursorEncoder --> ICursorReplayStore
```

---

## Keyset Index-Seek Mechanics (ADR-0019)

Traditional multi-column keyset queries without bounding conditions often cause relational query planners to choose suboptimal index skip-scans. `KeysetBuilder<T>` injects **Seek Bounding Predicates**:

```sql
-- Query generated for ORDER BY CreatedAt DESC, Id ASC with Cursor (CreatedAt=@c1, Id=@c2)
SELECT "Id", "CreatedAt", "Name"
FROM "Products"
WHERE "CreatedAt" <= @c1
  AND ("CreatedAt" < @c1 OR ("CreatedAt" = @c1 AND "Id" > @c2))
ORDER BY "CreatedAt" DESC, "Id" ASC
LIMIT 21;
```

1. **Bounding Guard (`"CreatedAt" <= @c1`)**: Immediately restricts the B-Tree index scan to pages matching or preceding `@c1`.
2. **Composite Tuple Disjunction**: Eliminates skipped or duplicate rows when adjacent records share identical timestamps.
3. **Lookahead Slicing (`LIMIT pageSize + 1`)**: Fetches one extra record to compute `HasNextPage` without running a separate `COUNT(*)` query.

---

## Cryptographic Cursor Lifecycle & State Machine (ADR-0017 / ADR-0035)

```mermaid
stateDiagram-v2
    [*] --> OpaqueString: "Client supplies cursor token (?after=...)"
    OpaqueString --> Base64UrlDecode: "Span-based decode (Length <= 8192)"
    Base64UrlDecode --> FormatCheck: "Header validation (v3 binary / S| / M|)"
    FormatCheck --> InvalidException: "Invalid token format"
    FormatCheck --> VerifyHmac: "Compute HMAC-SHA256 with FixedTimeEquals"
    VerifyHmac --> InvalidException: "Signature or tenant mismatch"
    VerifyHmac --> ValidateFingerprint: "Compare 32-bit FNV-1a query hash"
    ValidateFingerprint --> InvalidException: "Schema drift / sort order changed"
    ValidateFingerprint --> CheckTTL: "Verify timestamp against TTL + ClockSkew"
    CheckTTL --> ExpiredException: "Cursor exceeded TTL"
    CheckTTL --> CheckReplay: "Query ICursorReplayStore (Redis / In-Memory)"
    CheckReplay --> ReplayedException: "Nonce already consumed"
    CheckReplay --> ExtractValues: "Parse typed key values"
    ExtractValues --> KeysetSeek: "KeysetBuilder executes O(log N) seek"
    InvalidException --> [*]: "InvalidPaginationCursorException (HTTP 400)"
    ExpiredException --> [*]: "ExpiredPaginationCursorException (HTTP 410)"
    ReplayedException --> [*]: "ReplayedPaginationCursorException (HTTP 409)"
    KeysetSeek --> [*]: "Return ICursorPagedList<T>"
```

---

## Primary Execution Flows

### 1. Count-less Offset Lookahead Query

```mermaid
sequenceDiagram
    participant Client
    participant API as "ASP.NET Core Minimal API"
    participant Filter as "PaginationEndpointFilter"
    participant EF as "EF Core QueryableExtensions"
    participant DB as "Relational Database"

    Client->>API: "GET /products?page=3&pageSize=20"
    API->>Filter: "Validates page >= 1 and pageSize <= MaxPageSize"
    Filter->>API: "Valid parameters accepted"
    API->>EF: "ToPagedListWithoutCountAsync(pagination, ct)"
    EF->>DB: "SELECT * FROM products ORDER BY Id OFFSET 40 LIMIT 21"
    DB-->>EF: "21 rows returned"
    EF-->>API: "PagedList<Product> (HasNextPage = true, TotalCount = null)"
    API-->>Client: "200 OK PagedResponse<Product>"
```

### 2. High-Performance Keyset Traversal

```mermaid
sequenceDiagram
    participant Client
    participant API as "ASP.NET Core Minimal API"
    participant Codec as "HmacCursorEncoder"
    participant Store as "ICursorReplayStore"
    participant Keyset as "KeysetBuilder<Product>"
    participant DB as "Database Engine"

    Client->>API: "GET /products?first=20&after=token"
    API->>Codec: "DecodeAsync(afterToken, ct)"
    Codec->>Codec: "Verify HMAC-SHA256 & FNV-1a fingerprint"
    Codec->>Store: "TryAcquireNonceAsync(nonce, ttl, ct)"
    Store-->>Codec: "Nonce valid (not seen before)"
    Codec-->>API: "Raw boundary key values"
    API->>Keyset: "Keyset(params).Descending(CreatedAt).Ascending(Id).ToCursorPagedListAsync()"
    Keyset->>DB: "SELECT ... WHERE CreatedAt <= @c1 AND (...) ORDER BY CreatedAt DESC, Id ASC LIMIT 21"
    DB-->>Keyset: "21 rows (Index Seek)"
    Keyset->>Codec: "Encode(lastRow boundary)"
    Codec-->>Keyset: "newEndCursor"
    Keyset-->>API: "CursorPagedList<Product>"
    API-->>Client: "200 OK CursorPagedResponse<Product>"
```

---

## Error & Decision Tree

```mermaid
flowchart TD
    Req["Incoming Request / Cursor"] --> CheckMode{"Forward vs Backward Exclusive?"}
    CheckMode -->|No| ArgEx["ArgumentException"]
    CheckMode -->|Yes| HasToken{"Cursor Token Present?"}
    HasToken -->|No| ExecQuery["Execute Keyset or Offset Query"]
    HasToken -->|Yes| VerifyMac["HmacCursorEncoder.DecodeAsync"]
    VerifyMac -->|"Invalid/Tampered/Drift"| InvEx["InvalidPaginationCursorException"]
    VerifyMac -->|Expired| ExpEx["ExpiredPaginationCursorException"]
    VerifyMac -->|Replayed Nonce| RepEx["ReplayedPaginationCursorException"]
    VerifyMac -->|Valid| ExecQuery
    ExecQuery --> Boundary{"Consumer Uses Result Pattern?"}
    Boundary -->|Yes| ResultErr["PaginationResultExtensions.ExecuteResultAsync -> Result&lt;T&gt;"]
    Boundary -->|No| ProblemDetails["PaginationExceptionHandler -> RFC 9457 ProblemDetails"]
```
