# Functional Map — EricksonLopez.Pagination

> **Architectural Archetype II**: Mediation, Cross-Cutting State, Security, Resilience & Data (`v3.0.0`, `.NET 10 LTS`).  
> All types, methods, and transitions below map 1:1 to [`docs/showcase/api-inventory.md`](api-inventory.md).

---

## 1. End-to-End Archetype II Execution Flow

```mermaid
flowchart LR
    S1["1. Application Entry & Parameter/Cursor Resolution"] --> S2["2. Pipeline Validation & Policy/Allowlist Guard"]
    S2 --> S3["3. Query/Seek Construction & Parameterized Persistence"]
    S3 --> S4["4. Core Execution & Lookahead/Streaming Materialization"]
    S4 --> S5["5. Telemetry, Result/Error Wrapping & Publication"]
    S5 --> S6["6. Deterministic Disposal, Replay Eviction & Cancellation"]
```

---

## 2. Five Formal Invariant Axes

### (a) Caller Preconditions
- **Offset Bounds**: `PaginationParameters` enforces `Page >= 1` and `PageSize >= 1`. `GetCheckedSkip()` guards against 32-bit signed multiplication overflow (`ArgumentOutOfRangeException`).
- **Relay Cursor Mutual Exclusion (`BC-017`)**: `CursorPaginationParameters` prohibits mixing forward (`First`/`After`) with backward (`Last`/`Before`) arguments simultaneously (`ArgumentException`).
- **Deterministic Ordering (`PAG002` / `PAG003`)**: Offset pagination requires an ordered `IQueryable<T>` (`OrderBy` / `ApplySort`), whereas `KeysetBuilder<T>` manages its own ordering and forbids pre-ordered inputs (`PAG004`).
- **SQL & Column Hygiene (`BC-009` / `BC-010`)**: `SortParameters.ValidateColumnName` validates alphanumeric dot-path syntax (`<= 200` chars) *before* checking `allowedProperties`; `CursorSqlBuilder.From` validates table identifiers (`<= 200` chars); `DbConnectionPaginationExtensions` rejects reserved `__Pagination_*` parameter collisions upfront.
- **Anti-DoS Filter Caps**: `FilterParameters` enforces `AbsoluteMaxLength = 4096` and `AbsoluteMaxComplexity = 50`; `FilterProviderGenerator` and `PaginationCoreOptions` enforce configurable complexity/depth ceilings.

### (b) Atomicity & Consistency Boundary
- **Single-Roundtrip Consistency**: Count-less offset (`ToPagedListWithoutCountAsync`) and keyset (`ToCursorPagedListAsync`) queries fetch `PageSize + 1` rows in a **single query** so `HasNextPage` never suffers cross-query phantom drift.
- **Keyset Index-Seek Stability**: `KeysetBuilder<T>` / `DapperKeysetBuilder<T>` / `MongoKeysetBuilder<T>` seek strictly past the last boundary tuple with a unique tie-breaker column, preventing skipped or duplicate rows during concurrent inserts.
- **Single-Query Window Count**: `ToPagedListWithWindowCountAsync` computes `COUNT(*) OVER()` atomically alongside page rows (falling back only if `Page > 1` yields 0 rows and `fallbackCountSql` is supplied).
- **Atomic Replay Nonce Claim**: `InMemoryCursorReplayStore` (bounded FIFO+TTL lock/eviction) and `RedisCursorReplayStore` (`SET NX PX` atomic Redis command) guarantee at-most-once acceptance per cursor nonce.

### (c) Failure Model (`Result`/`Error` vs. Guard Exceptions vs. Cursor Exceptions)
- **Guard Exceptions (Programmer Contract Violations)**: `ArgumentNullException`, `ArgumentOutOfRangeException`, `ArgumentException`, `InvalidOperationException`, and `NotSupportedException` (e.g., Cosmos backward pagination) fail fast on invalid caller setup.
- **Operational Cursor Exceptions (Untrusted Input)**:
  - `InvalidPaginationCursorException` (HTTP `400 Bad Request` via `PaginationExceptionHandler`): malformed framing, constant-time HMAC mismatch, oversized input (`> 8192` chars), FNV-1a schema fingerprint drift, or tenant mismatch.
  - `ExpiredPaginationCursorException` (HTTP `410 Gone` via `PaginationExceptionHandler`): token age exceeds `timeToLive + clockSkewTolerance`.
  - `ReplayedPaginationCursorException` (HTTP `409 Conflict` via `PaginationExceptionHandler`): single-use nonce already claimed in `ICursorReplayStore`.
- **Functional `Result<T>` Railway (`EricksonLopez.Pagination.Result`)**: `PaginationResultExtensions.ExecuteResultAsync` maps all three cursor exceptions cleanly into `PaginationErrors.InvalidCursor`, `PaginationErrors.ExpiredCursor`, and `PaginationErrors.ReplayedCursor` without throwing across application boundaries.

### (d) Temporal Semantics
- **HMAC Cursor TTL & Clock Skew**: `HmacCursorEncoder` embeds UTC issuance/expiry ticks inside binary v3 (`0x03`) frames and verifies against `UtcNow` with configurable `clockSkewTolerance`.
- **Single-Use Replay TTL**: `InMemoryCursorReplayStore` and `RedisCursorReplayStore` evict nonces automatically when `timeToLive` expires, bounding memory and Redis keyspace.
- **Elasticsearch PIT Keep-Alive**: `ApplyCursorPaginationAsync` embeds and forwards Point-in-Time (`pitId` + `Duration` `keepAlive`) across `search_after` traversals to preserve snapshot consistency.
- **HTTP Conditional Cache Window**: `PaginationResultExtensions.ApplyETagHeaders` defaults to `Cache-Control: private, no-cache` (`BC-021`) or `private, max-age=<seconds>` to prevent cross-tenant CDN caching.

### (e) Safety & Liveness Under Concurrency, Rolling Deployments & Partitions
- **Constant-Time Verification**: `HmacCursorEncoder` validates signatures via `CryptographicOperations.FixedTimeEquals` to eliminate timing side-channels; production startup fails closed if `HmacCursorEncoder.DevelopmentDefault` is active (`BC-016`).
- **Rolling Deployment Safety (`ADR-0007`)**: `KeysetBuilder<T>.GetKeysetSchemaFingerprint()` computes a 32-bit FNV-1a digest over entity type, property names, sort directions, and tenant ID so incompatible cursors across pods fail cleanly with `InvalidPaginationCursorException`.
- **Disjoint Partition Liveness (`ADR-0036`)**: `SplitKeysetPartitionsAsync` / `PartitionByKeysetAsync` compute non-overlapping `[LowerBound, UpperBound]` ranges so parallel ETL workers progress independently without row overlap or lock contention.
- **Thread-Safe Blazor Navigation**: `PagedListPager` and `CursorPagedListPager` use `Interlocked.CompareExchange` guards to drop re-entrant double-clicks.

---

## 3. Per-Transition Contract Specification

| Stage | Input Type | Responsible Component | Observable Mutation / Effect | Output Type |
|---|---|---|---|---|
| **1. Entry & Resolution** | HTTP Query / gRPC Protobuf / Raw Strings | `PaginationParameters`, `CursorPaginationParameters`, `FilterParameters`, `SortParameters`, `*ModelBinder`, `PaginationGrpcExtensions` | Parses and validates bounds (`IParsable<T>`), mutual exclusion, and string lengths | Validated parameter value structs |
| **2. Pipeline & Security Guard** | Parameter structs + opaque cursor token | `PaginationEndpointFilter`, `HmacCursorEncoder`, `ICursorReplayStore`, `SortParameters.ValidateColumnName` | Enforces `MaxPageSize`, verifies HMAC-SHA256 + TTL + tenant context, claims replay nonce | Verified raw cursor values or `ProblemDetails` / `Error` |
| **3. Query / Seek Construction** | `IQueryable<T>` / `IDbConnection` / `SearchRequestDescriptor<T>` | `KeysetBuilder<T>`, `DapperKeysetBuilder<T>`, `FilterProviderGenerator` (`IFilterProvider<T>`), `CursorSqlBuilder`, `SqlStatementAnalyzer` | Compiles expression trees or parameterized dialect SQL with seek-bounding predicates (`KeysetCursorValueBox<T>`) | Executable query / command |
| **4. Execution & Materialization** | Executable query + `CancellationToken` | `QueryableExtensions`, `DbConnectionPaginationExtensions`, `CosmosPaginationExtensions`, `FindFluentPaginationExtensions`, `ElasticsearchCursorPaginationExtensions` | Fetches `PageSize + 1` or streams `IAsyncEnumerable<T>` chunks; slices lookahead row | `IPagedList<T>` / `ICursorPagedList<T>` / `IAsyncEnumerable<T>` |
| **5. Telemetry & Publication** | Paged collection + `HttpContext` | `PagedListExtensions.LazyMap`, `PaginationExtensions`, `PaginationResultExtensions`, `RelayPaginationExtensions`, `PaginationMetrics`, `PaginationJsonSerializerContext` | Projects DTOs, signs fresh cursors, computes SHA-256 ETag (`304`/`200`), emits OTel metrics, serializes via AOT context | `PagedResponse<T>`, `CursorPagedResponse<T>`, `Connection<T>`, `Result<T>` |
| **6. Disposal & Cleanup** | `HmacCursorEncoder`, `DbContext`, `CancellationToken` | `HmacCursorEncoder.Dispose`, `ICursorReplayStore`, `CancellationToken` | Zeroes/disposes HMAC key material, expires replay nonces by TTL, aborts cancelled DB commands | Clean terminal resource state |

---

## 4. Runtime Interaction & State Machine Diagrams (Mermaid 12)

### Sequence: Signed Keyset Traversal with Replay Store & ETag Caching

```mermaid
sequenceDiagram
    participant Client
    participant Endpoint as "PaginationEndpointFilter"
    participant Encoder as "HmacCursorEncoder"
    participant Replay as "ICursorReplayStore"
    participant Builder as "KeysetBuilder<T>"
    participant Store as "Database / EF Core"
    participant Result as "PaginationResultExtensions"

    Client->>Endpoint: "GET /catalog?first=10&after=token"
    Endpoint->>Encoder: "DecodeAsync(token, ct)"
    Encoder->>Replay: "TryAcquireNonceAsync(nonce, ttl, ct)"
    Replay-->>Encoder: "true (nonce claimed)"
    Encoder-->>Endpoint: "Raw boundary key values"
    Endpoint->>Builder: "ToCursorPagedListAsync(ct)"
    Builder->>Store: "SELECT ... WHERE seek_bound ORDER BY ... LIMIT 11"
    Store-->>Builder: "11 rows (10 page + 1 lookahead)"
    Builder-->>Result: "ICursorPagedList<T> (HasNextPage=true)"
    Result-->>Client: "200 OK CursorPagedResponse<T> + ETag"
```

### State Machine: Cryptographic Cursor Lifecycle

```mermaid
stateDiagram-v2
    [*] --> OpaqueToken: "Client supplies cursor token"
    OpaqueToken --> LengthCheck: "Validate length <= 8192"
    LengthCheck --> InvalidCursor: "Length exceeded or null"
    LengthCheck --> HmacVerify: "Verify HMAC-SHA256 FixedTimeEquals"
    HmacVerify --> InvalidCursor: "Signature or tenant mismatch"
    HmacVerify --> TtlCheck: "Check UtcNow vs Expiry + ClockSkew"
    TtlCheck --> ExpiredCursor: "Token expired"
    TtlCheck --> NonceClaim: "ICursorReplayStore.TryAcquireNonceAsync"
    NonceClaim --> ReplayedCursor: "Nonce already consumed"
    NonceClaim --> FingerprintCheck: "Compare FNV-1a schema digest"
    FingerprintCheck --> InvalidCursor: "Sort schema or entity mismatch"
    FingerprintCheck --> KeysetSeek: "Execute O(log N) seek query"
    InvalidCursor --> [*]: "InvalidPaginationCursorException / PaginationErrors.InvalidCursor"
    ExpiredCursor --> [*]: "ExpiredPaginationCursorException / PaginationErrors.ExpiredCursor"
    ReplayedCursor --> [*]: "ReplayedPaginationCursorException / PaginationErrors.ReplayedCursor"
    KeysetSeek --> [*]: "Return ICursorPagedList<T>"
```
