# Migration Guide: v2.0.0 to v3.0.0

> [!NOTE]
> Latest stable release on NuGet.org is **v2.0.0**. This guide covers all breaking API, ABI, wire-protocol, security, and behavioral changes when upgrading from **v2.0.0** to **v3.0.0**.
> For earlier upgrades (`1.0.0 -> 2.0.0` and `0.9.0 -> 1.0.0`), see [Migration Guide (Historical)](migration-guide.md).

---

## Summary of Breaking Changes (`2.0.0 -> 3.0.0`)

| ID | Category | Package(s) | Summary |
|---|---|---|---|
| **BC-009** | Security / Runtime | `Dapper` | `CursorSqlBuilder.From` enforces `ValidateTableName` regex and length <= 200 |
| **BC-010** | Security / Runtime | `Abstractions` | `SortParameters.ValidateColumnName` enforces identifier syntax before checking `allowedProperties` |
| **BC-011** | Runtime / Behavioral | `EntityFrameworkCore`, `LinqToDB`, `MongoDB` | 64-bit `(Page - 1L) * effectivePageSize > int.MaxValue` throws `ArgumentOutOfRangeException` instead of clamping to `int.MaxValue` |
| **BC-012** | Security / Behavioral | `Core` (`EricksonLopez.Pagination`) | `HmacCursorEncoder.Decode` rejects signature segments `> 44` chars with `InvalidPaginationCursorException` on `net8.0` (consistent with `net9.0`/`net10.0`) |
| **BC-013** | Runtime / Behavioral | `Dapper`, `Elasticsearch` | Symmetric percent-encoding (`%25`, `%7C`, `%1F`) and `ORDER BY` vs keyset selector arity validation |
| **BC-014** | API / Binary (`CP0001`/`CP0002`/`CP0008`) | `Abstractions`, `Core`, `AspNetCore`, `Dapper`, `Elasticsearch`, `EntityFrameworkCore`, `LinqToDB`, `MongoDB` | `ICursorEncoder` moved from `EricksonLopez.Pagination` to `EricksonLopez.Pagination.Abstractions` and added `DecodeAsync` |
| **BC-015** | Security / Behavioral | `Core`, `EntityFrameworkCore`, `LinqToDB`, `Dapper`, `MongoDB` | `PaginationCoreOptions.AcceptLegacyCursors` defaults to `false` (and is forbidden when `WithTenant(...)` is active) |
| **BC-016** | Security / Startup | `AspNetCore` | `AddPagination()` / `AddPaginationCursorEncoder()` fails closed in `Production` if `HmacCursorEncoder.DevelopmentDefault` is active |
| **BC-017** | Contract / Validation | `Abstractions` | `CursorPaginationParameters` enforces mutual exclusion between forward (`First`/`After`) and backward (`Last`/`Before`) parameters |
| **BC-018** | HTTP / Behavioral | `AspNetCore` | `PaginationAspNetCoreOptions.ClampPageSizeToMax` defaults to `false`, rejecting oversized `pageSize` with HTTP `400 Bad Request` RFC 9457/7807 `ProblemDetails` |
| **BC-019** | Packaging / Security | `Relay`, `OpenApi` | `Relay` & `OpenApi` depend solely on `Abstractions`; `RelayPaginationExtensions` adds `ICursorEncoder`-signed overloads |
| **BC-020** | Wire Protocol (Protobuf) | `Grpc` | `pagination.proto` switches `total_count`/`total_pages` to `optional int64` and `page`/`page_size`/`first`/`last` to `optional int32` |
| **BC-021** | Security / HTTP Caching | `AspNetCore` | `ApplyETagHeaders` defaults to `Cache-Control: private, no-cache` when `maxAge` is omitted |
| **BC-022** | Security / Wire Format | `Core`, `EntityFrameworkCore`, `LinqToDB` | Binary cursor frame `v3` (`0x03`) in `HmacCursorEncoder`; parameterized `KeysetCursorValueBox<TValue>` in keyset builders |
| **BC-023** | Target Framework / Packaging | All 15 runtime packages (`OpenApi` upgrades to `Microsoft.OpenApi` 2.x) | Pure `.NET 10 LTS` (`net10.0`) runtime floor; `net8.0` and `net9.0` dropped (`netstandard2.0` preserved exclusively for Roslyn `Analyzers` and `SourceGenerators`) |
| **BC-024** | Dependency / Behavioral | `Result` | `EricksonLopez.Result` upgraded from `3.0.0` to `4.0.0`; `ExecuteResultAsync` propagates `OperationCanceledException` and `DbException` |
| **BC-025** | Compile-Time Analyzer | `Analyzers` | `PAG008` expanded to report `Warning` on `HmacCursorEncoder.DevelopmentDefault` references |

---

## Detailed Migration Steps

### 1. Relocate `ICursorEncoder` Namespace & Implement `DecodeAsync` (`BC-014`, ApiCompat `CP0001`/`CP0002`/`CP0008`)

`ICursorEncoder` moved from namespace `EricksonLopez.Pagination` into `EricksonLopez.Pagination.Abstractions` (`Abstractions`) and now requires asynchronous decoding (`ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)`).

Affected binary contracts verified via `ApiCompat` against NuGet `2.0.0`:
- `EricksonLopez.Pagination`: `ICursorEncoder` type removed (`CP0001`); `Base64CursorEncoder` & `HmacCursorEncoder` implement `EricksonLopez.Pagination.Abstractions.ICursorEncoder` (`CP0008`); `HmacCursorEncoder` constructor, `PaginationCursorOptions.Encoder`, and `CursorPaginationParametersExtensions.*` parameter types updated (`CP0002`).
- `EricksonLopez.Pagination.AspNetCore`: `PaginationExtensions.ToCursorPagedResponse` and `PaginationResultExtensions.ToCursorPagedResult` `ICursorEncoder?` parameters updated (`CP0002`).
- `EricksonLopez.Pagination.Dapper`: `DapperKeysetBuilder<T>.WithEncoder` and `DbConnectionCursorExtensions.*` `ICursorEncoder?` parameters updated (`CP0002`).
- `EricksonLopez.Pagination.Elasticsearch`: `ElasticsearchCursorHelper` and `ElasticsearchCursorPaginationExtensions` `ICursorEncoder?` parameters updated (`CP0002`).
- `EricksonLopez.Pagination.EntityFrameworkCore`: `KeysetPartitioningExtensions`, `KeysetStreamingExtensions`, and `QueryableExtensions.Keyset` `ICursorEncoder?` parameters updated (`CP0002`).
- `EricksonLopez.Pagination.LinqToDB`: `QueryableCursorProjectionExtensions` and `QueryableLinqToDBExtensions.Keyset` `ICursorEncoder?` parameters updated (`CP0002`).
- `EricksonLopez.Pagination.MongoDB`: `FindFluentPaginationExtensions`, `MongoCursorPaginationExtensions`, and `MongoObjectIdPaginationExtensions` `ICursorEncoder?` parameters updated (`CP0002`).

**Migration:**
1. Replace `EricksonLopez.Pagination.ICursorEncoder` imports with `using EricksonLopez.Pagination.Abstractions;`.
2. Recompile all assemblies referencing the affected packages against `3.0.0`.
3. Implement `DecodeAsync` on any custom `ICursorEncoder`:
   ```csharp
   public ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)
       => ValueTask.FromResult(Decode(opaqueCursor));
   ```

---

### 2. Configure Production HMAC Key & Legacy Cursor Policy (`BC-015`, `BC-016`, `BC-022`)

- **Fail-closed startup (`BC-016`)**: `PaginationCoreOptions.AllowDevelopmentDefaultInProduction` defaults to `false`. Calling `AddPagination()` or `AddPaginationCursorEncoder()` in `Production` without setting a non-development `ICursorEncoder` throws `InvalidOperationException` at host startup.
  ```csharp
  builder.Services.AddPagination(options =>
  {
      options.Cursor.Encoder = new HmacCursorEncoder(secretKey: configuration["Pagination:HmacKey"]!);
  });
  ```
- **Legacy cursors rejected by default (`BC-015`)**: `PaginationCoreOptions.AcceptLegacyCursors` defaults to `false`. Unversioned legacy cursors throw `InvalidPaginationCursorException`, and `WithTenant(...)` unconditionally rejects legacy cursors. During non-tenant rolling upgrades, opt in temporarily via `options.AcceptLegacyCursors = true`.
- **Binary v3 frame (`BC-022`)**: `HmacCursorEncoder` emits binary `v3` (`0x03`) frames carrying expiration, tenant binding, and single-use replay nonces. Legacy `v2` (`M|v2|...`) HMAC cursors remain decodable unless expired or bound to a mismatched tenant/fingerprint.

---

### 3. Enforce Strict Direction & PageSize Validation (`BC-017`, `BC-018`, `BC-021`)

- **Mutual exclusion (`BC-017`)**: `CursorPaginationParameters` throws `ArgumentException` when forward (`First`/`After`) and backward (`Last`/`Before`) arguments are supplied together. Update clients and tests to send only one traversal direction per request.
- **HTTP 400 instead of silent clamping (`BC-018`)**: `PaginationAspNetCoreOptions.ClampPageSizeToMax` defaults to `false`. Oversized `pageSize`, `first`, or `last` values return HTTP `400 Bad Request` (`ProblemDetails`). To preserve `2.0.0` clamping behavior during migration:
  ```csharp
  builder.Services.AddPagination(
      configureCore: core => core.MaxPageSize = 100,
      configureAspNetCore: aspNetCore => aspNetCore.ClampPageSizeToMax = true);
  ```
- **Private ETag caching (`BC-021`)**: `ApplyETagHeaders` defaults `Cache-Control` to `private, no-cache` when `maxAge` is omitted so multi-tenant pages are not cached by shared proxies.

---

### 4. SQL Identifiers, Overflow Guards & Symmetric Escaping (`BC-009`..`BC-013`)

- **Dapper table identifiers (`BC-009`)**: `CursorSqlBuilder.From(string table)` rejects subqueries, `JOIN` clauses, comments, semicolons, and identifiers exceeding `200` chars with `ArgumentException`. Pass clean table/view names (with optional schema prefix and single alias).
- **Sort column syntax (`BC-010`)**: `SortParameters.ValidateColumnName` unconditionally enforces valid identifier syntax (`<= 200` chars) before checking `allowedProperties`. Remove SQL expressions from `allowedProperties`.
- **64-bit skip overflow (`BC-011`)**: `((long)Page - 1L) * effectivePageSize > int.MaxValue` now throws `ArgumentOutOfRangeException` across `EntityFrameworkCore`, `LinqToDB`, and `MongoDB`. Use keyset pagination for deep datasets.
- **Dapper keyset arity & escaping (`BC-013`)**: Ensure `DapperKeysetBuilder<T>` specifies one `SelectKey(...)` per `ORDER BY` column. Single-column Dapper cursors (`%25`, `%7C`) and Elasticsearch cursors (`%1F`) now percent-escape delimiters symmetrically.
- **Net8 HMAC decode consistency (`BC-012`)**: Signature segments longer than `44` characters throw `InvalidPaginationCursorException` instead of `ArgumentException` on `net8.0`.

---

### 5. Relay, OpenAPI, gRPC & Pure `.NET 10 LTS` Floor (`BC-019`, `BC-020`, `BC-023`)

- **Relay (`BC-019`)**: Pass `ICursorEncoder` to `ToRelayConnection(items, cursorSelector, cursorEncoder)` when exposing Relay edge cursors to untrusted clients.
- **gRPC (`BC-020`)**: Recompile protobuf stubs/clients against the updated `pagination.proto` (`optional int64 total_count` / `total_pages`, `optional int32 page` / `page_size` / `first` / `last`).
- **Pure `.NET 10 LTS` (`BC-023`)**: Upgrade consuming applications to `net10.0`. `EricksonLopez.Pagination.OpenApi` now uses `Microsoft.AspNetCore.OpenApi 10.0.12`, `Microsoft.OpenApi 2.13.0`, and `Swashbuckle.AspNetCore 10.2.3`.
- **`EricksonLopez.Result 4.0.0` & `ExecuteResultAsync` (`BC-024`)**: Upgrade `EricksonLopez.Result` to `4.0.0` and catch `DbException` / `OperationCanceledException` explicitly outside `PaginationResultExtensions.ExecuteResultAsync`.
- **Analyzer `PAG008` (`BC-025`)**: Replace `HmacCursorEncoder.DevelopmentDefault` references with `new HmacCursorEncoder(secretKey)` configured from secrets management.
