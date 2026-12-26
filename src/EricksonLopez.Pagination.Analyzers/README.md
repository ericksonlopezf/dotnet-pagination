# EricksonLopez.Pagination.Analyzers

Compile-time Roslyn diagnostic analyzers (`PAG002`–`PAG008`) for `EricksonLopez.Pagination`, targeting `netstandard2.0` as a zero-runtime-overhead development dependency.

> **Full Ecosystem Documentation:** [Repository README](https://github.com/ericksonlopezf/dotnet-pagination#readme) | [Official Docs](https://github.com/ericksonlopezf/dotnet-pagination/tree/main/docs) | [Web Portal](https://ericksonlopez.dev/pagination)

## Installation

```bash
dotnet add package EricksonLopez.Pagination.Analyzers
```

```xml
<PackageReference Include="EricksonLopez.Pagination.Analyzers" PrivateAssets="all" />
```

## Quick Start

The analyzers activate automatically at build time. Follow deterministic ordering and explicit `ICursorEncoder` configuration to satisfy `PAG002`–`PAG008`:

```csharp
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

public sealed record ProductItem(Guid Id, DateTimeOffset CreatedAt);

public static class CatalogPaginationQueries
{
    public static Task<ICursorPagedList<ProductItem>> GetNextPageAsync(
        IQueryable<ProductItem> products,
        CursorPaginationParameters parameters,
        ICursorEncoder encoder,
        CancellationToken cancellationToken)
    {
        return products
            .Keyset(parameters)
            .Descending(static item => item.CreatedAt)
            .Ascending(static item => item.Id)
            .ToCursorPagedListAsync(cursorEncoder: encoder, cancellationToken: cancellationToken);
    }
}
```

## Key Types & Capabilities

| Type / Extension | Responsibility | Native AOT |
|---|---|:---:|
| `MissingOrderByAnalyzer` | Emits `PAG002` when offset pagination lacks deterministic `.OrderBy(...)` | ✅ Tool |
| `OrderByBeforeCursorAnalyzer` | Emits `PAG003` / `PAG004` when `OrderBy` conflicts with `.Keyset()` or `ToCursorPagedListAsync` | ✅ Tool |
| `SourceGeneratorRecommendationAnalyzer` | Emits `PAG005` recommending `EricksonLopez.Pagination.SourceGenerators` for Native AOT | ✅ Tool |
| `CursorSecurityAnalyzer` | Emits `PAG006` when `ToCursorPagedListAsync` lacks an explicit non-development `ICursorEncoder` | ✅ Tool |
| `KeysetColumnCountAnalyzer` | Emits `PAG007` when a `KeysetBuilder<T>` chain exceeds 5 columns | ✅ Tool |
| `ExplicitBase64CursorEncoderAnalyzer` | Emits `PAG008` when insecure `Base64CursorEncoder` or `HmacCursorEncoder.DevelopmentDefault` is referenced | ✅ Tool |

## Diagnostics

### PAG002

**Missing OrderBy before ToPagedListAsync** (`Warning`) — Offset pagination (`ToPagedListAsync`) requires a deterministic `OrderBy` or `OrderByDescending` clause before execution so SQL Server, PostgreSQL, MySQL, and SQLite return stable page boundaries.

### PAG003

**Unexpected OrderBy before ToCursorPagedListAsync** (`Warning`) — `ToCursorPagedListAsync` applies cursor ordering internally; pre-ordering the `IQueryable<T>` can emit duplicate `ORDER BY` clauses or degraded SQL plans.

### PAG004

**OrderBy before Cursor Pagination** (`Warning`) — Calling `OrderBy` or `OrderByDescending` before `.Keyset()` or keyset cursor execution conflicts with keyset ordering. Configure sort columns through `.Keyset(...).Ascending(...)` / `.Descending(...)`.

### PAG005

**Consider using EricksonLopez.Pagination.SourceGenerators** (`Info`) — Cursor pagination falls back to reflection-based cursor decoding unless `EricksonLopez.Pagination.SourceGenerators` is referenced for compile-time Native AOT decoder generation.
