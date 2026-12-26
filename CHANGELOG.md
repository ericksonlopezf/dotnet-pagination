# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [3.0.0] - 2026-12-26
### Breaking Changes

- **BC-009 (Security/Runtime Breaking): `CursorSqlBuilder.From` Enforces Strict `ValidateTableName` Regex and Length Cap (`<= 200`) (`SEC-001`, `DEF-001`)**
  - **Component**: `CursorSqlBuilder.From(string table)` (`src/EricksonLopez.Pagination.Dapper/CursorSqlBuilder.cs:39-281`) now validates the table identifier via `ValidateTableName(table)` before storing `_table`.
  - **Previous State**: `CursorSqlBuilder.From` only checked for null or whitespace and did not validate the table string against a compiled identifier regex.
  - **Current State**: Enforces `table.Length <= 200`, balanced brackets/quotes, and `^[a-zA-Z_\[\]"'][a-zA-Z0-9_.\[\]"']*(\s+(?:AS\s+)?[a-zA-Z_\[\]"'][a-zA-Z0-9_\[\]"']*)?$`, throwing `ArgumentException` on invalid syntax, semicolons, comments, or inline subqueries.
  - **Impact**: Throws `ArgumentException` synchronously when `From(...)` receives non-identifier SQL fragments.
  - **Migration**: Pass only a valid table or view identifier (with optional schema prefix and single alias) to `CursorSqlBuilder.From(...)`.
    ```csharp
    // Before: Passed inline subquery or JOIN clause into From()
    using EricksonLopez.Pagination.Dapper;

    builder.From("(SELECT * FROM Orders) o"); // Throws ArgumentException

    // After: Pass clean table or view identifier with optional schema/alias
    using EricksonLopez.Pagination.Dapper;

    builder.From("dbo.Orders o");
    ```

- **BC-010 (Security/Runtime Breaking): `SortParameters.ValidateColumnName` Unconditionally Validates Identifier Syntax Before Checking `allowedProperties` (`SEC-002`)**
  - **Component**: `SortParameters.ValidateColumnName` (`src/EricksonLopez.Pagination.Abstractions/SortParameters.cs:143-205`) now invokes `ValidateColumnNameSyntax(columnName)` *before* checking `allowedProperties`.
  - **Previous State**: When `allowedProperties` was provided, set membership was checked before `ValidColumnNameRegex` and the 200-character length guard, allowing non-conforming strings in dynamically constructed allowlists to bypass syntax validation.
  - **Current State**: Unconditionally enforces non-empty, `Length <= 200`, and `^[a-zA-Z_][a-zA-Z0-9_]*(\.[a-zA-Z_][a-zA-Z0-9_]*)*$` before checking `allowedProperties`, throwing `ArgumentException` on invalid syntax even if present in `allowedProperties`.
  - **Impact**: Throws `ArgumentException` for any sort column failing alphanumeric dot-identifier syntax.
  - **Migration**: Ensure all sort column names in `allowedProperties` are valid alphanumeric property paths `<= 200` characters.
    ```csharp
    // Before: SQL expression inside allowlist bypassed syntax check
    using System.Collections.Generic;

    var allowed = new HashSet<string> { "COALESCE(UpdatedAt, CreatedAt)" };

    // After: Restrict allowlist entries to valid alphanumeric property paths
    using System.Collections.Generic;

    var allowed = new HashSet<string> { "UpdatedAt", "CreatedAt" };
    ```

- **BC-011 (Runtime/Behavioral Breaking): 64-Bit Offset Multiplication Overflow Throws `ArgumentOutOfRangeException` Instead of Silently Clamping to `int.MaxValue` (`DEF-004`)**
  - **Component**: `MongoOffsetPaginationExtensions` (`src/EricksonLopez.Pagination.MongoDB/MongoOffsetPaginationExtensions.cs:48-125`), `QueryableOptimizedExtensions`, and `QueryableLinqToDBExtensions` now throw `ArgumentOutOfRangeException` when `((long)parameters.Page - 1L) * effectivePageSize > int.MaxValue`.
  - **Previous State**: Silently clamped `skip` to `int.MaxValue` (`2,147,483,647`), returning an incorrect page of results when deep offset multiplication overflowed 32-bit signed integers.
  - **Current State**: Throws `ArgumentOutOfRangeException(nameof(parameters), "Page is too large, resulting in a skip offset that exceeds int.MaxValue...")`.
  - **Impact**: Throws `ArgumentOutOfRangeException` instead of silently returning items at offset `2,147,483,647`.
  - **Migration**: Use keyset/cursor pagination for deep datasets or validate maximum page numbers at the API boundary.
    ```csharp
    // Before: Extreme offset silently clamped skip to int.MaxValue
    using EricksonLopez.Pagination.Abstractions;

    var page = await query.ToPagedListAsync(new PaginationParameters(Page: 200_000_000, PageSize: 50), cancellationToken: ct);

    // After: Use keyset cursor pagination for deep traversal
    using EricksonLopez.Pagination.Abstractions;
    using EricksonLopez.Pagination.EntityFrameworkCore;

    var cursorPage = await query.Keyset(cursorParams).Ascending(x => x.Id).ToCursorPagedListAsync(cancellationToken: ct);
    ```

- **BC-012 (Runtime/Behavioral Breaking): `HmacCursorEncoder.Decode` Rejects Oversized Signature Segments (`> 44` chars) with `InvalidPaginationCursorException` on .NET 8.0 (`SEC-006`)**
  - **Component**: Added an explicit signature length guard before stackalloc buffer copying (`src/EricksonLopez.Pagination/HmacCursorEncoder.cs`).
  - **Previous State**: On `.NET 8.0`, `providedHmacSpan.CopyTo(hmacChars)` threw an unhandled `ArgumentException` ("Destination is too short", resulting in HTTP 500) when a tampered cursor contained a signature segment longer than 44 characters.
  - **Current State**: Consistently throws `InvalidPaginationCursorException` (mapped to HTTP 400 Bad Request).
  - **Impact**: Oversized HMAC signature segments throw `InvalidPaginationCursorException` instead of `ArgumentException`.
  - **Migration**: Catch `InvalidPaginationCursorException` or use `HmacCursorEncoder.TryDecode`.
    ```csharp
    // Before: Caught ArgumentException on .NET 8.0 for oversized signature segments
    using System;
    using EricksonLopez.Pagination;

    try { encoder.Decode(cursorToken); }
    catch (ArgumentException) { /* ... */ }

    // After: Catch InvalidPaginationCursorException or call TryDecode
    using EricksonLopez.Pagination.Abstractions;

    if (!encoder.TryDecode(cursorToken, out string? payload)) { /* invalid cursor */ }
    ```

- **BC-013 (Runtime/Behavioral Breaking): Symmetric Percent-Encoding (`%25`, `%7C`, `%1F`) and Keyset Arity Validation in `DapperKeysetBuilder` and `ElasticsearchCursorHelper` (`SEC-004`, `SEC-005`, `DEF-002`, `DEF-003`)**
  - **Component**: `DapperKeysetBuilder` (`src/EricksonLopez.Pagination.Dapper/DapperKeysetBuilder.cs:358-462`) now applies symmetric percent-encoding (`%` -> `%25`, `|` -> `%7C`) to single-column cursors as well as composite cursors and validates that keyset value selectors match `ORDER BY` column arity; `ElasticsearchCursorHelper` escapes `%` -> `%25` and `\x1F` -> `%1F`.
  - **Previous State**: Single-column Dapper cursors did not escape `%` on encode while unescaping `%25`/`%7C` on decode; Elasticsearch cursors did not escape literal `\x1F` unit separators; and `DapperKeysetBuilder` did not validate selector-to-`ORDER BY` count parity.
  - **Current State**: Symmetric percent-encoding is applied across all cursor columns, and mismatched `ORDER BY` / keyset selector counts throw `InvalidOperationException`.
  - **Impact**: Throws `InvalidOperationException` when `DapperKeysetBuilder` selector arity mismatches `ORDER BY` columns.
  - **Migration**: Ensure every `ORDER BY` column in `DapperKeysetBuilder` has a corresponding keyset value selector.
    ```csharp
    // Before: Mismatched ORDER BY columns and value selectors did not fail upfront
    using EricksonLopez.Pagination.Dapper;

    keyset.OrderBy("CreatedAt").OrderBy("Id").SelectKey(x => x.CreatedAt);

    // After: Provide matching value selectors for every ORDER BY column
    using EricksonLopez.Pagination.Dapper;

    keyset.OrderBy("CreatedAt").OrderBy("Id").SelectKey(x => x.CreatedAt).SelectKey(x => x.Id);
    ```

- **BC-014 (API/Namespace Breaking): `ICursorEncoder` Relocated to `EricksonLopez.Pagination.Abstractions` with `DecodeAsync`**
  - **Component**: `ICursorEncoder` moved from namespace `EricksonLopez.Pagination` into `EricksonLopez.Pagination.Abstractions` (`src/EricksonLopez.Pagination.Abstractions/ICursorEncoder.cs:40`) and added `ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)`.
  - **Previous State**: `ICursorEncoder` resided in namespace `EricksonLopez.Pagination` (forcing `EricksonLopez.Pagination.Relay` and `EricksonLopez.Pagination.OpenApi` to reference the `EricksonLopez.Pagination` core package) and exposed only synchronous `Encode` and `Decode` methods.
  - **Current State**: `ICursorEncoder` resides in `EricksonLopez.Pagination.Abstractions` with a default-implemented `ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default)` method, allowing `Relay` and `OpenApi` to depend solely on `Abstractions`.
  - **Impact**: Code importing only `EricksonLopez.Pagination` fails to compile (`CS0246`) when referencing `ICursorEncoder`, pre-compiled binaries referencing `EricksonLopez.Pagination.ICursorEncoder` throw `TypeLoadException`, and custom implementations should override `DecodeAsync` when non-blocking async replay stores are used.
  - **Migration**: Import `EricksonLopez.Pagination.Abstractions` where referencing `ICursorEncoder`, recompile callers, and override `DecodeAsync` on custom `ICursorEncoder` types.
    ```csharp
    // Before (2.0.0 imported ICursorEncoder from EricksonLopez.Pagination)
    using EricksonLopez.Pagination;

    public sealed class CustomEncoder : ICursorEncoder
    {
        public string? Encode(string? rawCursor) => rawCursor;
        public string? Decode(string? opaqueCursor) => opaqueCursor;
    }

    // After (3.0.0 imports ICursorEncoder from EricksonLopez.Pagination.Abstractions)
    using System.Threading;
    using System.Threading.Tasks;
    using EricksonLopez.Pagination.Abstractions;

    public sealed class CustomEncoder : ICursorEncoder
    {
        public string? Encode(string? rawCursor) => rawCursor;
        public string? Decode(string? opaqueCursor) => opaqueCursor;
        public ValueTask<string?> DecodeAsync(string? opaqueCursor, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Decode(opaqueCursor));
    }
    ```

- **BC-015 (Security/Behavioral Breaking): `PaginationCoreOptions.AcceptLegacyCursors` Defaults to `false`**
  - **Component**: `PaginationCoreOptions.AcceptLegacyCursors` (`src/EricksonLopez.Pagination/PaginationCoreOptions.cs:85`) and `KeysetBuilder<T>` (`src/EricksonLopez.Pagination.EntityFrameworkCore`, `src/EricksonLopez.Pagination.LinqToDB`).
  - **Previous State**: `AcceptLegacyCursors` defaulted to `true`, permitting unversioned legacy cursor tokens to be decoded during upgrades.
  - **Current State**: `PaginationCoreOptions.AcceptLegacyCursors` and `KeysetBuilder<T>` default `acceptLegacyCursors` to `false`. Unversioned legacy cursors are rejected with `InvalidPaginationCursorException`, and legacy cursors are unconditionally forbidden when `WithTenant(...)` is active.
  - **Impact**: In-flight unversioned legacy cursors submitted after upgrading to `3.0.0` are rejected with `InvalidPaginationCursorException` (HTTP 400 Bad Request) unless explicitly opted in on non-tenant endpoints.
  - **Migration**: Issue v2+ cursors (`M|v2|<fp>|...`) or v3 HMAC frames before upgrading, or temporarily opt in via `AcceptLegacyCursors = true` on non-tenant endpoints during rolling upgrades.
    ```csharp
    // Before (2.0.0 accepted unversioned legacy cursors by default)
    using EricksonLopez.Pagination;

    var options = new PaginationCoreOptions(); // AcceptLegacyCursors == true

    // After (3.0.0 rejects legacy cursors by default; opt in explicitly for non-tenant rollouts)
    using EricksonLopez.Pagination;

    var options = new PaginationCoreOptions { AcceptLegacyCursors = true };
    ```

- **BC-016 (Security/Startup Breaking): `HmacCursorEncoder.DevelopmentDefault` Fails Closed in Production**
  - **Component**: `PaginationCoreOptions.AllowDevelopmentDefaultInProduction` (`src/EricksonLopez.Pagination/PaginationCoreOptions.cs:92`) and `AddPagination()` startup validation.
  - **Previous State**: `HmacCursorEncoder.DevelopmentDefault` was permitted in `Production` host environments with only a warning log, risking predictable cursor signatures in deployed services.
  - **Current State**: `PaginationCoreOptions.AllowDevelopmentDefaultInProduction` defaults to `false`, causing `AddPagination()` to throw `InvalidOperationException` at startup when `HostEnvironment.IsProduction()` is `true` and `HmacCursorEncoder.DevelopmentDefault` remains active.
  - **Impact**: Production deployments that have not configured a dedicated HMAC secret key throw `InvalidOperationException` during application startup instead of silently signing cursors with the development fallback key.
  - **Migration**: Configure `options.Cursor.Encoder = new HmacCursorEncoder(secretKey: ...)` using a 32+ byte production secret key from Vault/Secrets Manager, or explicitly set `options.AllowDevelopmentDefaultInProduction = true` only for non-sensitive sandboxes.
    ```csharp
    // Before (2.0.0 allowed DevelopmentDefault in Production with warning log only)
    using EricksonLopez.Pagination.AspNetCore;

    services.AddPagination();

    // After (3.0.0 requires explicit production HMAC secret key)
    using EricksonLopez.Pagination;
    using EricksonLopez.Pagination.AspNetCore;

    services.AddPagination(options =>
    {
        options.Cursor.Encoder = new HmacCursorEncoder(secretKey: configuration["Pagination:HmacKey"]!);
    });
    ```

- **BC-017 (Contract/Validation Breaking): `CursorPaginationParameters` Enforces `First`/`After` vs. `Last`/`Before` Mutual Exclusion**
  - **Component**: `CursorPaginationParameters` (`src/EricksonLopez.Pagination.Abstractions/CursorPaginationParameters.cs:10-30`).
  - **Previous State**: Callers could combine forward (`First`/`After`) and backward (`Last`/`Before`) properties on `CursorPaginationParameters` without throwing at property initialization time.
  - **Current State**: Property `init` accessors and `CursorPaginationParameters.TryParse` throw `ArgumentException` (or return `false` in `TryParse`) if forward parameters (`First` or `After`) are combined with backward parameters (`Last` or `Before`), aligning strictly with Relay Cursor Connections invariants.
  - **Impact**: Requests or instantiations combining `First`/`After` with `Last`/`Before` fail immediately with `ArgumentException` (or `FormatException` via `Parse`) rather than exhibiting undefined directional behavior.
  - **Migration**: Supply either forward (`First`/`After`) OR backward (`Last`/`Before`) parameters per request, never both simultaneously.
    ```csharp
    // Before (2.0.0 allowed mixing forward and backward properties)
    using EricksonLopez.Pagination.Abstractions;

    var invalid = new CursorPaginationParameters { First = 10, Last = 5 };

    // After (3.0.0 enforces single traversal direction)
    using EricksonLopez.Pagination.Abstractions;

    var forward = new CursorPaginationParameters { First = 10, After = afterToken };
    ```

- **BC-018 (HTTP/Behavioral Breaking): ASP.NET Core Rejects Oversized `pageSize` with HTTP 400 ProblemDetails by Default**
  - **Component**: `PaginationAspNetCoreOptions.ClampPageSizeToMax` (`src/EricksonLopez.Pagination.AspNetCore/PaginationAspNetCoreOptions.cs:25`), MVC model binders, and Minimal API `PaginationEndpointFilter`.
  - **Previous State**: Oversized `pageSize` values exceeding `PaginationCoreOptions.MaxPageSize` were silently clamped to `MaxPageSize` by ASP.NET Core binders and endpoint filters.
  - **Current State**: `PaginationAspNetCoreOptions.ClampPageSizeToMax` defaults to `false`; MVC model binders and Minimal API validation reject `pageSize > MaxPageSize` (or invalid page/cursor combinations) with `400 Bad Request` RFC 9110/7807 `ProblemDetails` instead of silently clamping.
  - **Impact**: Clients requesting `pageSize > MaxPageSize` receive HTTP `400 Bad Request` ProblemDetails instead of a silently clamped page.
  - **Migration**: Update API clients to respect `MaxPageSize`, or opt into clamping with `configureAspNetCore: o => o.ClampPageSizeToMax = true` if backward-compatible silent clamping is required.
    ```csharp
    // Before (2.0.0 silently clamped oversized pageSize)
    using EricksonLopez.Pagination.AspNetCore;

    services.AddPagination();

    // After (3.0.0 rejects oversized pageSize with HTTP 400 unless clamping is opted in)
    using EricksonLopez.Pagination.AspNetCore;

    services.AddPagination(
        configureCore: core => core.MaxPageSize = 100,
        configureAspNetCore: aspNetCore => aspNetCore.ClampPageSizeToMax = true);
    ```

- **BC-019 (Packaging/Security Enhancement): `EricksonLopez.Pagination.Relay` Adds `ICursorEncoder`-Signed Overloads and Depends Only on `Abstractions`**
  - **Component**: `RelayPaginationExtensions` (`src/EricksonLopez.Pagination.Relay/RelayPaginationExtensions.cs:47-125`) and `EricksonLopez.Pagination.Relay.csproj`.
  - **Previous State**: `EricksonLopez.Pagination.Relay` referenced `EricksonLopez.Pagination` (core) and offered only unencoded `ToRelayConnection(list, cursorSelector)` overloads without built-in `ICursorEncoder` edge signing.
  - **Current State**: `RelayPaginationExtensions` retains the existing 2-argument `ToRelayConnection(list, cursorSelector)`, adds `ICursorEncoder`-signed overloads (`ToRelayConnection(list, cursorSelector, cursorEncoder)` and `ToRelayConnection(list, nodeSelector, cursorSelector, cursorEncoder)`), and drops the `Core` dependency in favor of `Abstractions` only.
  - **Impact**: Downstream consumers referencing `EricksonLopez.Pagination` transitively through `EricksonLopez.Pagination.Relay` fail compilation (`CS0246`) unless an explicit package reference to `EricksonLopez.Pagination` is added.
  - **Migration**: Add an explicit reference to `EricksonLopez.Pagination` where core types are needed, and pass `ICursorEncoder` when exposing Relay edge cursors to untrusted clients.
    ```csharp
    // Before (2.0.0 exposed raw cursor strings via Relay without ICursorEncoder overload)
    using EricksonLopez.Pagination.Relay;

    var connection = pagedList.ToRelayConnection(item => item.Id.ToString());

    // After (3.0.0 signs Relay edge cursors with ICursorEncoder)
    using EricksonLopez.Pagination.Abstractions;
    using EricksonLopez.Pagination.Relay;

    var connection = pagedList.ToRelayConnection(item => item.Id.ToString(), cursorEncoder);
    ```

- **BC-020 (Protobuf Wire Schema): `EricksonLopez.Pagination.Grpc` Uses `optional int64` for Counts/Pages**
  - **Component**: `pagination.proto` (`src/EricksonLopez.Pagination.Grpc/Protos/pagination.proto:44`).
  - **Previous State**: `PagedListMetadataMessage` used non-optional `int32` for `total_count` and `total_pages`, and `CursorPaginationParametersMessage`/`PaginationParametersMessage` used non-optional `int32` fields that could not distinguish omitted parameters from `0`.
  - **Current State**: `PagedListMetadataMessage` uses `optional int64 total_count` and `optional int64 total_pages`, and `CursorPaginationParametersMessage`/`PaginationParametersMessage` use `optional int32` so 64-bit counts and omitted fields are preserved cleanly.
  - **Impact**: Protobuf wire serialization and generated C# gRPC message properties (`long` counts, `Has*` presence flags) break binary and source compatibility with `v2.0.0` gRPC clients and servers.
  - **Migration**: Regenerate gRPC client/server stubs from the updated `pagination.proto`, update `total_count`/`total_pages` consumers from `int` to `long`, and redeploy producers and consumers in lockstep.
    ```protobuf
    // Before (v2.0.0 pagination.proto)
    int32 total_count = 1;
    int32 total_pages = 2;

    // After (v3.0.0 pagination.proto)
    optional int64 total_count = 1;
    optional int64 total_pages = 2;
    ```

- **BC-021 (Security/HTTP Caching): `ApplyETagHeaders` Defaults to `Cache-Control: private, no-cache`**
  - **Component**: `PaginationResultExtensions.ApplyETagHeaders` (`src/EricksonLopez.Pagination.AspNetCore/PaginationResultExtensions.cs:78-135`).
  - **Previous State**: Conditional caching responses emitted `Cache-Control: public, no-cache` when `maxAge` was omitted, allowing shared proxies or CDNs to cache responses across callers.
  - **Current State**: `ApplyCommonCacheHeaders` defaults to `Cache-Control: private, no-cache` when `maxAge` is omitted and `Cache-Control: private, max-age={seconds}` when `maxAge` is provided, preventing shared CDN/proxy caches from serving tenant-specific pages cross-tenant.
  - **Impact**: Shared reverse proxies and CDNs no longer cache paginated responses generated by `ApplyETagHeaders` or `ToPagedResult`/`ToCursorPagedResult`.
  - **Migration**: No change is required for private or tenant-scoped endpoints; if shared public caching is intentionally desired for non-tenant public endpoints, explicitly overwrite `httpContext.Response.Headers.CacheControl` after calling `ApplyETagHeaders`.
    ```csharp
    // Before (2.0.0 emitted Cache-Control: public, no-cache by default)
    using EricksonLopez.Pagination.AspNetCore;

    pagedResponse.ApplyETagHeaders(httpContext);

    // After (3.0.0 defaults to private; override CacheControl explicitly only for public endpoints)
    using EricksonLopez.Pagination.AspNetCore;

    pagedResponse.ApplyETagHeaders(httpContext);
    httpContext.Response.Headers.CacheControl = "public, max-age=60"; // Only for non-tenant public data
    ```

- **BC-022 (Security/Performance): Binary Cursor Frame `v3` (`0x03`) and Parameterized `KeysetCursorValueBox<TValue>`**
  - **Component**: `HmacCursorEncoder` (`src/EricksonLopez.Pagination/HmacCursorEncoder.cs:26`) and `KeysetCursorValueBox<TValue>` (`src/EricksonLopez.Pagination.EntityFrameworkCore/KeysetCursorValueBox.cs`, `src/EricksonLopez.Pagination.LinqToDB`).
  - **Previous State**: `HmacCursorEncoder` used text-delimited v2 framing, and EF Core / LinqToDB `KeysetBuilder<T>` embedded cursor bounds via `Expression.Constant`, preventing SQL query plan caching across pages.
  - **Current State**: `HmacCursorEncoder` introduces binary v3 framing (`FrameVersion = 0x03`) with explicit flags for expiry, tenant binding, and single-use replay nonces; EF Core and LinqToDB `KeysetBuilder<T>` parameterize cursor bounds via `KeysetCursorValueBox<TValue>` field access instead of `Expression.Constant`.
  - **Impact**: Legacy text-based v2 HMAC cursor tokens issued prior to `3.0.0` are rejected by `HmacCursorEncoder.Decode` with `InvalidPaginationCursorException` unless `AcceptLegacyCursors = true`, and generated SQL predicates emit bind parameters rather than inline constants.
  - **Migration**: Rotate or reset active client cursors when deploying `3.0.0`, and update any SQL-snapshot tests that expect inline constant literals in keyset `WHERE` predicates.
    ```csharp
    // Before (2.0.0 emitted text v2 HMAC cursors and inline SQL constants)
    // WHERE [CreatedAt] > '2026-09-21T00:00:00Z'

    // After (3.0.0 emits binary v3 0x03 frames and parameterized KeysetCursorValueBox<T> queries)
    using System;
    using EricksonLopez.Pagination;

    var encoder = new HmacCursorEncoder(secretKey: configuration["Pagination:HmacKey"]!, timeToLive: TimeSpan.FromMinutes(15));
    string? cursor = encoder.Encode("12345"); // Binary 0x03 frame
    ```

- **BC-023 (Target Framework Breaking): Pure `.NET 10 LTS` (`net10.0`) Runtime Floor**
  - **Component**: `Directory.Build.props` and all 15 runtime and integration `.csproj` files under `src/` (`src/EricksonLopez.Pagination/EricksonLopez.Pagination.csproj:3`).
  - **Previous State**: Runtime packages multi-targeted `net8.0`, `net9.0`, and `net10.0` (with `netstandard2.0` on `Abstractions`) and relied on `#if` runtime polyfills.
  - **Current State**: All 15 runtime and integration packages target pure `net10.0` LTS (`LangVersion=14.0`, `Microsoft.EntityFrameworkCore 10.0.12`, `Microsoft.AspNetCore.OpenApi 10.0.12`, `Microsoft.OpenApi 2.13.0`, `Swashbuckle.AspNetCore 10.2.3`), purging legacy `net8.0`, `net9.0`, and `netstandard2.0` runtime polyfills. `netstandard2.0` is preserved exclusively on `EricksonLopez.Pagination.Analyzers` and `EricksonLopez.Pagination.SourceGenerators`.
  - **Impact**: Projects targeting `.NET 8.0`, `.NET 9.0`, or `netstandard2.0` can no longer restore or reference the `3.0.0` runtime packages (`NU1202`).
  - **Migration**: Upgrade consuming applications to `.NET 10 LTS` (`net10.0`) when adopting `v3.0.0`.
    ```xml
    <!-- Before (.csproj targeting legacy TFMs) -->
    <TargetFrameworks>net8.0;net9.0;net10.0</TargetFrameworks>

    <!-- After (.csproj targeting .NET 10 LTS) -->
    <TargetFramework>net10.0</TargetFramework>
    ```

- **BC-024 (Dependency & Behavioral Breaking): `EricksonLopez.Result 4.0.0` Upgrade & `ExecuteResultAsync` Exception Propagation**
  - **Component**: `EricksonLopez.Pagination.Result` (`Directory.Packages.props:81`, `src/EricksonLopez.Pagination.Result/PaginationResultExtensions.cs:25-53`)
  - **Previous State**: Referenced `EricksonLopez.Result 3.0.0`, and `PaginationResultExtensions.ExecuteResultAsync` caught all exceptions (including `OperationCanceledException` and `DbException`) and mapped them to `Result.Failure("Pagination.Error", ex.Message)`.
  - **Current State**: Upgraded dependency pin to `EricksonLopez.Result 4.0.0` (strong-name signed `PublicKeyToken=a4425c611138eb79`), and `ExecuteResultAsync` now lets `OperationCanceledException`, `OutOfMemoryException`, `StackOverflowException`, and `DbException` propagate directly to callers instead of wrapping them into `Result.Failure`.
  - **Impact**: Downstream projects pinned to `EricksonLopez.Result 3.x` fail restore (`NU1605`), and callers expecting `ExecuteResultAsync` to convert `OperationCanceledException` or `DbException` into `Result.Failure` observe thrown exceptions at runtime.
  - **Migration**: Upgrade `EricksonLopez.Result` to `4.0.0`, recompile, and handle `OperationCanceledException` / `DbException` explicitly outside `ExecuteResultAsync`.
    ```csharp
    // Before (2.0.0 caught DbException and OperationCanceledException inside ExecuteResultAsync)
    using EricksonLopez.Pagination.Result;
    using EricksonLopez.Result;

    Result<IPagedList<Order>> res = await PaginationResultExtensions.ExecuteResultAsync(
        () => query.ToPagedListAsync(parameters, cancellationToken: ct));

    // After (3.0.0 with Result 4.0.0 propagates DbException and OperationCanceledException)
    using System;
    using System.Data.Common;
    using EricksonLopez.Pagination.Result;
    using EricksonLopez.Result;

    try
    {
        Result<IPagedList<Order>> res = await PaginationResultExtensions.ExecuteResultAsync(
            () => query.ToPagedListAsync(parameters, cancellationToken: ct));
    }
    catch (DbException ex) { /* Handle transient DB fault */ }
    catch (OperationCanceledException) { /* Handle cancellation */ }
    ```

- **BC-025 (Compile-Time Analyzer Breaking): `PAG008` Expanded to Flag `HmacCursorEncoder.DevelopmentDefault` as `Warning`**
  - **Component**: `ExplicitBase64CursorEncoderAnalyzer` (`src/EricksonLopez.Pagination.Analyzers/ExplicitBase64CursorEncoderAnalyzer.cs:19-95`)
  - **Previous State**: `PAG008` (`DiagnosticSeverity.Warning`) only reported diagnostics for `Base64CursorEncoder`, allowing explicit references to `HmacCursorEncoder.DevelopmentDefault` without warnings.
  - **Current State**: `PAG008` also analyzes `OperationKind.PropertyReference` and emits `DiagnosticSeverity.Warning` whenever `HmacCursorEncoder.DevelopmentDefault` is referenced.
  - **Impact**: Builds referencing `HmacCursorEncoder.DevelopmentDefault` with `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` fail compilation with `PAG008` error.
  - **Migration**: Construct `new HmacCursorEncoder(secretKey)` with an injected key from configuration/secrets, or suppress `PAG008` explicitly in test-only harnesses.
    ```csharp
    // Before (2.0.0 compiled cleanly with TreatWarningsAsErrors)
    using EricksonLopez.Pagination;

    var encoder = HmacCursorEncoder.DevelopmentDefault;

    // After (3.0.0 triggers PAG008 Warning/Error; supply configured secret key)
    using EricksonLopez.Pagination;

    var encoder = new HmacCursorEncoder(secretKey: configuration["Pagination:HmacKey"]!);
    ```

### Fixed

- **Dapper Keyset Multicolumn & Single-Column Parsing (`EricksonLopez.Pagination.Dapper`)**: Fixed column delimiter splitting and symmetric percent-encoding in `DapperKeysetBuilder<T>` so percent-encoded pipe (`%7C`) and percent (`%25`) characters are preserved across both single and composite cursors (`SEC-004`, `DEF-002`).
- **Elasticsearch Cursor Delimiter Escaping (`EricksonLopez.Pagination.Elasticsearch`)**: Escaped literal unit-separator characters (`\x1F` -> `%1F`) in `ElasticsearchCursorHelper` (`SEC-005`).
- **Table & Sort Identifier Validation (`EricksonLopez.Pagination.Dapper` & `Abstractions`)**: Enforced `ValidateTableName` in `CursorSqlBuilder.From` (`SEC-001`) and unconditional syntax validation in `SortParameters.ValidateColumnName` (`SEC-002`).

## [2.0.0] - 2026-09-21

### Breaking Changes

- **BC-001 (Runtime/ABI Breaking): Optional parameter added to public `HmacCursorEncoder` constructor**
  - **Component**: Added an optional `Func<string?>? tenantContextProvider = null` parameter to the public `HmacCursorEncoder` constructor.
  - **Previous State**: 6-parameter constructor `HmacCursorEncoder(string secretKey, ICursorEncoder? innerEncoder = null, TimeSpan? timeToLive = null, TimeSpan? clockSkewTolerance = null, ICursorReplayStore? replayStore = null, Microsoft.Extensions.Logging.ILogger? logger = null)`.
  - **Current State**: 7-parameter constructor `HmacCursorEncoder(string secretKey, ICursorEncoder? innerEncoder = null, TimeSpan? timeToLive = null, TimeSpan? clockSkewTolerance = null, ICursorReplayStore? replayStore = null, Microsoft.Extensions.Logging.ILogger? logger = null, Func<string?>? tenantContextProvider = null)`.
  - **Impact**: Calling the constructor from pre-compiled binaries fails at runtime with `System.MissingMethodException: Method not found: 'Void EricksonLopez.Pagination.HmacCursorEncoder..ctor(...)'`. (Affected consumers: Downstream assemblies compiled against `EricksonLopez.Pagination` v1.0.0 that invoke `new HmacCursorEncoder(...)` without recompilation.)
  - **Migration**: Recompile consumer assemblies against the updated package.

- **BC-002 (Runtime/Behavioral Breaking): Keyset schema fingerprint algorithm updated in EF Core and LinqToDB**
  - **Component**: `KeysetBuilder<T>.GetKeysetFingerprint()` in `EricksonLopez.Pagination.EntityFrameworkCore` and `EricksonLopez.Pagination.LinqToDB` now incorporates the entity type full name (`typeof(T).FullName`), property member names (`me.Member.Name`), and tenant identifier (`_tenantId`) in the FNV-1a hash calculation.
  - **Previous State**: Keyset fingerprint was computed solely from column property type names and sort direction.
  - **Current State**: Keyset fingerprint is uniquely bound to the entity type, property member names, sort directions, and tenant context.
  - **Impact**: All v2 keyset cursors (`M|v2|<fingerprint>|...`) issued by v1.0.0 will fail fingerprint validation on updated servers and throw `InvalidPaginationCursorException("Cursor was generated for a different keyset and cannot be used here.")`. (Affected consumers: Applications running keyset pagination where users, API clients, or cached URLs submit in-flight v2 keyset cursors minted under v1.0.0.)
  - **Migration**: Plan deployment during low-traffic windows. Ensure API clients gracefully handle cursor validation failures by falling back to the initial page.

- **BC-003 (Security/Behavioral Breaking): Enforced hard 8192-character maximum length limit in `HmacCursorEncoder.Decode`**
  - **Component**: Added an explicit length boundary check `const int MaxCursorInputLength = 8192;` at the beginning of `HmacCursorEncoder.Decode`.
  - **Previous State**: `Decode` processed arbitrary length strings without an input length cap.
  - **Current State**: Inputs exceeding 8192 characters immediately throw `InvalidPaginationCursorException("The cursor exceeds the maximum allowed length of 8192 characters.", opaqueCursor)` and record a `tampered` metric.
  - **Impact**: Cursor strings longer than 8192 characters are rejected immediately with an exception instead of being processed. (Affected consumers: Consumers passing oversized multi-column keyset cursors or large embedded data payloads inside HMAC cursors.)
  - **Migration**: Ensure cursor payloads and composite key values fit within the 8192-character limit.

- **BC-004 (Behavioral/Configuration Breaking): Cryptographic tenant context binding and cross-tenant replay prevention in `HmacCursorEncoder`**
  - **Component**: Cursors generated when `TenantContextProvider` is configured now embed a `CTX:<tenant>:` segment. Decoding verifies tenant affinity.
  - **Previous State**: HMAC cursors had no tenant affinity; any cursor with a valid signature was accepted regardless of tenant.
  - **Current State**: When `TenantContextProvider` is active: cursors missing tenant context, matching a different tenant, or provided when no tenant context exists throw `InvalidPaginationCursorException`.
  - **Impact**: Enabling tenant isolation immediately invalidates untyped cursors minted before tenant configuration was active, and strictly blocks cross-tenant pagination. (Affected consumers: Multi-tenant applications enabling `PaginationCursorOptions.TenantContextProvider`.)
  - **Migration**: Enable `TenantContextProvider` during a planned release where active client cursor state can be reset.

- **BC-005 (Integration/Behavioral Breaking): `PaginationEndpointFilter` returns typed `PaginationErrorResponse` instead of anonymous object**
  - **Component**: Minimal API endpoint filter `PaginationEndpointFilter` now returns `Results.BadRequest(new PaginationErrorResponse(...))` using the new public record `PaginationErrorResponse(string Error)`.
  - **Previous State**: Returned `Results.BadRequest(new { error = "..." })` with an anonymous object.
  - **Current State**: Returns `PaginationErrorResponse` with public property `Error` (PascalCase).
  - **Impact**: The JSON wire format remains `{ "error": "..." }`, but in-memory object inspection or casting to dynamic expecting camelCase `error` property may fail. (Affected consumers: Unit and integration tests inspecting `Microsoft.AspNetCore.Http.HttpResults.BadRequest<object>.Value` or reflecting on property names.)
  - **Migration**: Update test assertions to inspect `response.Value as PaginationErrorResponse` or access `Error`.

- **BC-006 (Behavioral Breaking): Dapper parameter dictionary keys altered (`@__Pagination_Limit__` → `__Pagination_Limit__`)**
  - **Component**: Removed leading `@` character from parameter keys registered in `DynamicParameters` within `DbConnectionPaginationExtensions`.
  - **Previous State**: Parameters were registered as `@__Pagination_Limit__` and `@__Pagination_Skip__`.
  - **Current State**: Parameters are registered as `__Pagination_Limit__` and `__Pagination_Skip__` to allow Dapper to handle provider-specific prefixes automatically.
  - **Impact**: Downstream code expecting parameter names with the `@` prefix will not find them in the parameter dictionary. (Affected consumers: Custom Dapper command interceptors, diagnostic wrappers, or tests querying `DynamicParameters.ParameterNames`.)
  - **Migration**: Update parameter dictionary lookup keys in custom logging or query interceptors to omit `@`.

- **BC-007 (Observability/Integration Breaking): OpenTelemetry metric instruments declare explicit unit descriptors**
  - **Component**: `PaginationMetrics` instruments (`QueriesTotal`, `PageDepth`, `CursorErrors`) now declare standard unit descriptors (`{queries}`, `{pages}`, `{errors}`).
  - **Previous State**: Instruments created without unit parameters (`unit: null`).
  - **Current State**: Explicit units passed during meter instrument creation.
  - **Impact**: Some Prometheus scraping pipelines append unit strings to metric names (e.g. `pagination_queries_total_queries`), potentially affecting dashboards or alerts. (Affected consumers: Prometheus exporters, OpenTelemetry collectors, and metric alert systems with strict metric series naming rules.)
  - **Migration**: Verify Prometheus alert rules and Grafana queries for compatibility with OpenTelemetry unit annotations.

- **BC-008 (Configuration/Build Breaking): Assembly strong-naming key file migrated to `EricksonLopez.snk`**
  - **Component**: `Directory.Build.props` migrated assembly signing to check for `EricksonLopez.snk` and exports a public key token.
  - **Previous State**: Build referenced `DummyDevelopmentKey.snk`.
  - **Current State**: Standardized production key `EricksonLopez.snk` with explicit `<PublicKey>`.
  - **Impact**: Assembly identity changes. Consumers binding to internals or verifying public key tokens must update their key references. (Affected consumers: Downstream consumers referencing strong-named assemblies or configuring `[InternalsVisibleTo]`.)
  - **Migration**: Update `PublicKey` declarations in consuming test projects referencing internal members.

### Added

- **Foundational Pagination Ecosystem (Consolidated from Pre-Release `v1.0.0` Local Milestone)**:
  - Core abstractions (`EricksonLopez.Pagination.Abstractions`: `IPagedList<T>`, `ICountedPagedList<T>`, `ICursorPagedList<T>`, `PaginationParameters`, `CursorPaginationParameters`, `ICursorEncoder`, `ICursorDecoderRegistry`, `ICursorReplayStore`, `RawCursorValue`, `InvalidPaginationCursorException`, `ExpiredPaginationCursorException`).
  - Core engine (`EricksonLopez.Pagination`: `PagedList<T>`, `CountedPagedList<T>`, `CursorPagedList<T>`, `CountedCursorPagedList<T>`, `Base64CursorEncoder`, `HmacCursorEncoder`, `PaginationExpressionCache`, `InMemoryCursorReplayStore`, `PaginationMetrics`, `services.AddPagination()`).
  - Multi-storage adapters: `EntityFrameworkCore` (`KeysetBuilder<T>`, `ToPagedListWithoutCountAsync`, `ToPagedAsyncEnumerable<T>`), `Dapper`, `LinqToDB`, `MongoDB`, `Cosmos`, `Elasticsearch`, `Relay`, `Grpc`, `Blazor`, `OpenApi`, `Redis`, and `Result`.
  - Compile-time tooling: `EricksonLopez.Pagination.Analyzers` (`PAG002`–`PAG008`) and `EricksonLopez.Pagination.SourceGenerators`.
- **Multi-Tenant Keyset Pagination (`EricksonLopez.Pagination.EntityFrameworkCore` & `EricksonLopez.Pagination.LinqToDB`)**: Added fluent `.WithTenant(string tenantId)` to `KeysetBuilder<T>` to cryptographically bind keyset queries to a tenant.
- **Tenant Context Configuration (`EricksonLopez.Pagination`)**: Added `TenantContextProvider` property to `PaginationCursorOptions` for automatic HMAC tenant token binding.
- **Structured Error Response Model (`EricksonLopez.Pagination.AspNetCore`)**: Added `public sealed record PaginationErrorResponse(string Error)`.
- **Large Page Arithmetic Hardening**: Replaced 32-bit offset arithmetic with checked 64-bit `long` calculations across EF Core, LinqToDB, Dapper, and MongoDB extensions to eliminate integer overflow on deep pagination.
- **TotalPages Calculation Hardening (`EricksonLopez.Pagination`)**: Refactored `PagedList<T>.CalculateTotalPages` to protect against `long.MaxValue` overflow.
- **SourceLink Packaging**: Added `Microsoft.SourceLink.GitHub` package across all packable projects for Git-linked symbol debugging.

### Fixed

- **Native AOT Trimming Preservation (`EricksonLopez.Pagination`)**: Added `[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)]` to `PaginationExpressionCache.GetCompareToMethod<TKey>()` to prevent trimmer removal under Native AOT.

### Changed

- **Documentation Architecture**: Consolidated root documentation files (`aot.md`, `architecture.md`, `boundary.md`, `features.md`, `packages.md`, `performance.md`, `testing.md`) into structured documents under `docs/` according to ADR-0039. Renamed `roadmap.md` to `ROADMAP.md`.

[Unreleased]: https://github.com/ericksonlopezf/dotnet-pagination/compare/v3.0.0...HEAD
[3.0.0]: https://github.com/ericksonlopezf/dotnet-pagination/compare/v2.0.0...v3.0.0
[2.0.0]: https://github.com/ericksonlopezf/dotnet-pagination/releases/tag/v2.0.0

