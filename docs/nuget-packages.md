# NuGet Packages Overview

This document details the public API surface, compatibility matrix, and package management strategies for the `EricksonLopez.Pagination` ecosystem.

## Compatibility Matrix

All external package versions are centrally managed via `Directory.Packages.props` (Central Package Management).

| Package | Purpose | Target Frameworks | Publish Status | Main Dependencies |
|---------|---------|-------------------|----------------|-------------------|
| `EricksonLopez.Pagination.Abstractions` | Defines interfaces and standard contracts. | `net10.0` | ✅ In `publish.yml` | None |
| `EricksonLopez.Pagination` | Core implementations, structs, and logic. | `net10.0` | ✅ In `publish.yml` | `Abstractions`, `Microsoft.Extensions.Options`, `Microsoft.Extensions.Logging.Abstractions` |
| `EricksonLopez.Pagination.EntityFrameworkCore` | IQueryable extensions and Keyset builders. | `net10.0` | ✅ In `publish.yml` | `Microsoft.EntityFrameworkCore`, `Microsoft.EntityFrameworkCore.Relational`, `Core` |
| `EricksonLopez.Pagination.AspNetCore` | API response wrappers (`PagedResponse`). | `net10.0` | ✅ In `publish.yml` | `Core`, `Microsoft.AspNetCore.App` (FrameworkReference) |
| `EricksonLopez.Pagination.Dapper` | Raw SQL offset & keyset pagination with `IDbConnection`. | `net10.0` | ✅ In `publish.yml` | `Dapper`, `Core`, `Abstractions` |
| `EricksonLopez.Pagination.LinqToDB` | LinqToDB LINQ provider keyset & offset pagination. | `net10.0` | ✅ In `publish.yml` | `linq2db`, `Core`, `Abstractions` |
| `EricksonLopez.Pagination.MongoDB` | MongoDB driver cursor and offset extensions. | `net10.0` | ✅ In `publish.yml` | `MongoDB.Driver`, `Core` |
| `EricksonLopez.Pagination.Redis` | Distributed cursor replay & nonce store. | `net10.0` | ✅ In `publish.yml` | `StackExchange.Redis`, `Abstractions` |
| `EricksonLopez.Pagination.Relay` | GraphQL Relay Cursor Connections specification adapter. | `net10.0` | ✅ In `publish.yml` | `Abstractions` |
| `EricksonLopez.Pagination.Elasticsearch` | Elasticsearch 8.x `search_after` cursor pagination. | `net10.0` | ✅ In `publish.yml` | `Elastic.Clients.Elasticsearch`, `Core` |
| `EricksonLopez.Pagination.Blazor` | Headless pager components for UI. | `net10.0` | ✅ In `publish.yml` | `Microsoft.AspNetCore.Components.Web`, `Abstractions` |
| `EricksonLopez.Pagination.Grpc` | Protobuf messages and gRPC mappings. | `net10.0` | ✅ In `publish.yml` | `Google.Protobuf`, `Abstractions` |
| `EricksonLopez.Pagination.OpenApi` | Swagger/OpenAPI schema filters for paginated models. | `net10.0` | ✅ In `publish.yml` | `Swashbuckle.AspNetCore.SwaggerGen`, `Microsoft.AspNetCore.OpenApi`, `Microsoft.OpenApi`, `Abstractions` |
| `EricksonLopez.Pagination.Cosmos` | Azure Cosmos DB pagination extensions. | `net10.0` | ✅ In `publish.yml` | `Microsoft.Azure.Cosmos`, `Core` |
| `EricksonLopez.Pagination.Result` | Railway-Oriented Programming integration with `EricksonLopez.Result`. | `net10.0` | ✅ In `publish.yml` | `Abstractions`, `EricksonLopez.Result` |
| `EricksonLopez.Pagination.SourceGenerators` | AOT-friendly cursor & filter generators (`PAG001` error). | `netstandard2.0` | ✅ In `publish.yml` | `Microsoft.CodeAnalysis.CSharp` (compile-time) |
| `EricksonLopez.Pagination.Analyzers` | Roslyn analyzers (`PAG002`–`PAG008`). | `netstandard2.0` | ✅ In `publish.yml` | `Microsoft.CodeAnalysis.CSharp` (compile-time) |

> [!NOTE]
> The `SourceGenerators` and `Analyzers` packages target `netstandard2.0` because Roslyn analyzers must run inside the compiler host process. They do not add runtime dependencies to consuming projects.

## AOT and Trimming Compatibility

| Package | AOT Compatible | Trimmable | Notes |
|---------|---------------|-----------|---|
| `Abstractions` | ✅ | ✅ | Pure contracts, zero runtime reflection (`IsAotCompatible=true`, `IsTrimmable=true`). |
| `Core` | ✅ | ✅ | Core implementations and cryptographic encoders (`IsAotCompatible=true`, `IsTrimmable=true`). |
| `AspNetCore` | ✅ | ✅ | Includes JSON serializer contexts for Native AOT (`IsAotCompatible=true`, `IsTrimmable=true`). |
| `EntityFrameworkCore` | ❌ | ⚠️ Partial | `IsAotCompatible=false`, `EnableTrimAnalyzer=false`, `IsTrimmable=true`; dynamic LINQ expression trees rely on `Expression.Compile()`. |
| `Dapper` | ❌ | ❌ | `IsAotCompatible=false`, `EnableTrimAnalyzer=false`; dynamic mapping relies on runtime IL emission in Dapper. |
| `LinqToDB` | ❌ | ⚠️ Partial | `IsAotCompatible=false`, `EnableTrimAnalyzer=false`, `IsTrimmable=true`; expression tree compilation (`IL3050`/`IL2026`). |
| `MongoDB` | ❌ | ❌ | `IsAotCompatible=false`, `EnableTrimAnalyzer=false`; MongoDB BSON serializer uses dynamic reflection. |
| `Redis` | ✅ | ✅ | `IsAotCompatible=true`; AOT compatible with `StackExchange.Redis`. |
| `Relay` | ✅ | ✅ | `IsAotCompatible=true`; zero-reflection GraphQL Relay specification models. |
| `Elasticsearch` | ❌ | ❌ | `IsAotCompatible=false`, `EnableTrimAnalyzer=false`; Elasticsearch 8.x client serializer dynamic dispatch. |
| `Blazor` | ✅ | ✅ | `IsAotCompatible=true`; headless Razor components fully AOT-ready. |
| `Grpc` | ✅ | ✅ | `IsAotCompatible=true`; Google Protobuf generated classes are AOT-compatible. |
| `OpenApi` | ❌ | ❌ | `IsAotCompatible=false`, `EnableTrimAnalyzer=false`; uses `Swashbuckle.AspNetCore` (`10.x`) and `Microsoft.AspNetCore.OpenApi` (`10.x`) with `Microsoft.OpenApi` (`2.x`) on `net10.0`. |
| `Cosmos` | ❌ | ❌ | `IsAotCompatible=false`, `EnableTrimAnalyzer=false`; Azure Cosmos DB SDK dynamic Newtonsoft/System.Text.Json paths. |
| `Result` | ✅ | ✅ | `IsAotCompatible=true`, `IsTrimmable=true`; struct-based zero-allocation Result pattern integration. |
| `SourceGenerators` | N/A | N/A | Compile-time Roslyn generator (`netstandard2.0`). |
| `Analyzers` | N/A | N/A | Compile-time Roslyn analyzer (`netstandard2.0`). |

## Public API Surface Summary

### `EricksonLopez.Pagination.Abstractions`
* **Interfaces**: `IPagedList<T>`, `ICursorPagedList<T>`, `ICountedPagedList<T>`, `ICountedCursorPagedList<T>`, `ICursorEncoder`, `ICursorDecoderRegistry`, `ICursorReplayStore`, `IFilterProvider<T>`, `IFilterOperatorProvider<TEntity>`
* **Attributes**: `FilterableAttribute`, `GenerateFilterProviderAttribute`
* **Enums/Structs**: `PaginationParameters`, `CursorPaginationParameters`, `FilterParameters`, `SortParameters`, `RawCursorValue`, `SortDirection`

### `EricksonLopez.Pagination` (Core)
* **Core Classes**: `PagedList<T>`, `CursorPagedList<T>`, `CountedPagedList<T>`, `CountedCursorPagedList<T>`
* **Security & Stores**: `HmacCursorEncoder`, `Base64CursorEncoder`, `InMemoryCursorReplayStore`, `InMemoryCursorDecoderRegistry`
* **Filtering AST**: `FilterExpression`, `FilterUnknownFieldBehavior`, `PaginationExpressionCache`, custom operator evaluation pipeline.

### Providers & Integrations
* **EntityFrameworkCore**: `ToPagedListAsync`, `ToCursorPagedListAsync`, `ToPagedAsyncEnumerable`, `AsKeysetStreamAsync`, `Keyset()` fluent builder (`KeysetBuilder<T>`).
* **Dapper**: `ToPagedListAsync` via `IDbConnection` and cursor-based SQL builders (`DapperKeysetBuilder<T>` returning `ICursorPagedList<T>`).
* **LinqToDB**: `ToPagedListAsync`, `Keyset()` fluent builder for LinqToDB query trees.
* **MongoDB**: `ToCursorPagedListAsync` via `IFindFluent`, `MongoOffsetPaginationExtensions`, `MongoCursorPaginationExtensions`.
* **Redis**: `RedisCursorReplayStore`, `AddPaginationRedisReplayStore()`.
* **Relay**: `Connection<TNode>`, `Edge<TNode>`, `PageInfo`, `ToRelayConnection()`.
* **Elasticsearch**: `ApplyCursorPagination()`, `ToCursorPagedList()`, `ElasticsearchCursorHelper`.
* **AspNetCore**: `ToPagedResponse()`, `ToCursorPagedResponse()`, `PaginationEndpointFilter`, `AddPagination()`.
* **Blazor**: `<PagedListPager />`, `<CursorPagedListPager />`.
* **Grpc**: Protobuf message mappings, `ToParameters()`, `ToMessage()`.
* **OpenApi**: `PaginationOperationTransformer` (`Microsoft.AspNetCore.OpenApi`), `PaginationOperationFilter` (Swashbuckle), `AddPaginationSupport()`.

## Breaking Changes & Semantic Versioning

* The project adheres to strict **Semantic Versioning** via `Release Please`.
* Major version bumps are required when changing contracts in `EricksonLopez.Pagination.Abstractions` due to downstream impacts on EF Core, Dapper, and all other provider extensions.
* Package API validation is enabled via `<EnablePackageValidation>true</EnablePackageValidation>` with a baseline version of `2.0.0` for all packable projects.

---

## Central Package Management — Pinned Versions

All dependency versions are centrally managed in [`Directory.Packages.props`](../Directory.Packages.props) (`<ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>`).

### Runtime Dependencies

| `Package` | `Version` | `Used By` |
|---|---|---|
| `Dapper` | 2.1.89 | `Pagination.Dapper` |
| `Elastic.Clients.Elasticsearch` | 8.17.1 | `Pagination.Elasticsearch` |
| `EricksonLopez.Result` | 4.0.0 | `Pagination.Result` |
| `Google.Protobuf` | 3.36.2 | `Pagination.Grpc` |
| `Grpc.Tools` | 2.84.0 | `Pagination.Grpc` (build-time) |
| `linq2db` | 5.4.1 | `Pagination.LinqToDB` |
| `Microsoft.AspNetCore.Components.Web` | 10.0.16 | `Pagination.Blazor` |
| `Microsoft.AspNetCore.OpenApi` | 10.0.12 | `Pagination.OpenApi` (`net10.0`) |
| `Microsoft.Azure.Cosmos` | 3.63.1 | `Pagination.Cosmos` |
| `Microsoft.EntityFrameworkCore` | 10.0.12 | `Pagination.EntityFrameworkCore` |
| `Microsoft.EntityFrameworkCore.Relational` | 10.0.12 | `Pagination.EntityFrameworkCore` |
| `Microsoft.Extensions.DependencyInjection` | 10.0.16 | `Pagination.Blazor`, `Pagination.EntityFrameworkCore` |
| `Microsoft.Extensions.DependencyInjection.Abstractions` | 10.0.16 | `Pagination.Redis` |
| `Microsoft.Extensions.Options` | 10.0.16 | `Pagination` (Core) |
| `Microsoft.Extensions.Logging.Abstractions` | 10.0.16 | `Pagination` (Core) |
| `Microsoft.OpenApi` | 2.13.0 | `Pagination.OpenApi` |
| `MongoDB.Driver` | 3.12.0 | `Pagination.MongoDB` |
| `StackExchange.Redis` | 3.3.0 | `Pagination.Redis` |
| `Swashbuckle.AspNetCore.SwaggerGen` | 10.2.3 | `Pagination.OpenApi` |
