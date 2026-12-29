# Frequently Asked Questions

## 1. What is the difference between Offset and Cursor (Keyset) Pagination?

- **Offset** uses `Skip(n)` and `Take(m)`. As you navigate deeper into the data, the database must sequentially skip all preceding rows, making the query progressively slower — O(N) in the worst case.
- **Cursor (Keyset)** remembers a unique identifier from the last item seen and requests the next N records greater than that value (`WHERE Id > @cursor`). This uses B-Tree indexes efficiently, enabling O(log N) performance — **provided the keyset columns are indexed**. Without an index, the database falls back to a full scan.

## 2. Do I need to depend on ASP.NET Core in my Domain layer?

No. Use `EricksonLopez.Pagination.Abstractions` (or `EricksonLopez.Pagination` Core). Neither depends on `Microsoft.AspNetCore`. `Relay`, `Grpc`, `Blazor`, and `OpenApi` depend solely on `EricksonLopez.Pagination.Abstractions`. ASP.NET Core integration lives exclusively in `EricksonLopez.Pagination.AspNetCore`.

## 3. How does cursor keyset pagination work in v3.0.0?

Use the type-safe fluent `KeysetBuilder` API:
```csharp
await query
    .Keyset(cursorParameters)
    .Ascending(x => x.Id)
    .ToCursorPagedListAsync(cancellationToken: ct);
```
See the [Migration Guide](migration-v3.md) for v3.0.0 migration details.

## 4. Does the library support Dapper?

Yes. Reference `EricksonLopez.Pagination.Dapper` and use the `ToPagedListAsync` extension method on `IDbConnection` or `DapperKeysetBuilder<T>`:
```csharp
var page = await connection.ToPagedListAsync<Product>(
    sql: "SELECT COUNT(*) FROM Products; SELECT * FROM Products ORDER BY Name OFFSET @__Pagination_Skip__ ROWS FETCH NEXT @__Pagination_PageSize__ ROWS ONLY;",
    parameters: pagination,
    countTotal: true);
```

## 5. Are the generated cursors secure?

Yes. By default, `AddPagination()` registers `HmacCursorEncoder` (HMAC-SHA256 signed binary v3 cursor tokens). In Production, startup fails closed unless an explicit production `HmacCursorEncoder` key is configured (or `AllowDevelopmentDefaultInProduction = true` is explicitly set). Configure `timeToLive` and optional `ICursorReplayStore` for expiration and replay defense:
```csharp
options.Cursor.Encoder = new HmacCursorEncoder(
    secretKey: configuration["Pagination:CursorKey"]!,
    timeToLive: TimeSpan.FromMinutes(30));
```
Note: `AcceptLegacyCursors` defaults to `false` in v3.0.0. See [SECURITY.md](../SECURITY.md) for the full security boundary documentation.

## 6. What are the target frameworks for the Cosmos package?

`EricksonLopez.Pagination.Cosmos` targets `net10.0`, matching all other runtime integration packages. The package sets `IsAotCompatible=false` because the Azure Cosmos SDK has AOT limitations. Add `AzureCosmosDisableNewtonsoftJsonCheck=true` to suppress the SDK's Newtonsoft.Json compatibility check.

## 7. Is `dotnet-stryker` in the local tool manifest?

Yes. `dotnet-tools.json` (and `.config/dotnet-tools.json`) registers `dotnet-stryker` at `v5.2.0`. After cloning, run `dotnet tool restore` to install it locally, then run mutation tests against any of the 17 `stryker-*.json` profiles:
```bash
dotnet tool restore
dotnet stryker --config-file stryker-config.json
```
See the [Quality Gates](quality-gates.md) document for threshold configuration (`high=100`, `low=98`, `break=95`).

## 8. What happens if I call `ToPagedListAsync` without an `OrderBy`?

The Roslyn analyzer `PAG002` (from `EricksonLopez.Pagination.Analyzers`) raises a **warning** at compile time (`TreatWarningsAsErrors=true` promotes it to an error in solution builds). (`PAG001` is the SourceGenerators error for unsupported cursor key types.) Without an `OrderBy`, SQL results are non-deterministic and pagination can produce duplicate or skipped items. Always add at least one `.OrderBy(...)` before calling `ToPagedListAsync`.

## 9. What is the difference between `ToPagedListAsync` and `ToPagedListWithoutCountAsync`?

- `ToPagedListAsync` executes **two queries**: a `COUNT(*)` to determine `TotalCount`/`TotalPages`, and then the data query with `OFFSET/LIMIT`. Use this when your UI needs total page count.
- `ToPagedListWithoutCountAsync` executes **one query** using a `Take(N+1)` probe to determine `HasNextPage`. `TotalCount` and `TotalPages` are not available. Use this for infinite-scroll UIs or when COUNT is prohibitively expensive on large tables.
