# EricksonLopez.Pagination.LinqToDB

LinqToDB `IQueryable<T>` offset, count-less $N+1$, N-column keyset, and `IAsyncEnumerable<T>` streaming pagination extensions for `EricksonLopez.Pagination`, targeting `net10.0` (`IsAotCompatible=false` due to LINQ expression compilation).

> **Full Ecosystem Documentation:** [Repository README](https://github.com/ericksonlopezf/dotnet-pagination#readme) | [Official Docs](https://github.com/ericksonlopezf/dotnet-pagination/tree/main/docs) | [Web Portal](https://ericksonlopez.dev/pagination)

## Installation

```bash
dotnet add package EricksonLopez.Pagination.LinqToDB
```

## Quick Start

Execute offset (`ToPagedListAsync`), count-less (`ToPagedListWithoutCountAsync`), or multi-column keyset (`Keyset(...).ToCursorPagedListAsync`) queries over a LinqToDB `IDataContext`:

```csharp
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.LinqToDB;
using LinqToDB;

public sealed record ProductRow(Guid Id, string Name, DateTimeOffset CreatedAt, bool IsActive);
public sealed record ProductSummaryDto(Guid Id, string Name);

public static class LinqToDbProductQueries
{
    public static Task<ICursorPagedList<ProductSummaryDto>> GetKeysetPageAsync(
        IDataContext db,
        CursorPaginationParameters parameters,
        ICursorEncoder encoder,
        CancellationToken cancellationToken)
    {
        return db.GetTable<ProductRow>()
            .Where(static p => p.IsActive)
            .Keyset(parameters, cursorEncoder: encoder)
            .Descending(static p => p.CreatedAt)
            .Ascending(static p => p.Id)
            .ToCursorPagedListAsync(
                static p => new ProductSummaryDto(p.Id, p.Name),
                cancellationToken);
    }
}
```

## Key Types & Capabilities

| Type / Extension | Responsibility | Native AOT |
|---|---|:---:|
| `QueryableLinqToDBExtensions` | `Keyset(...)`, `ToPagedListAsync(...)`, and `ToPagedListWithoutCountAsync(...)` extensions over `IQueryable<T>` | ❌ |
| `KeysetBuilder<T>` | Fluent N-column keyset builder (`Ascending`, `Descending`, `ToCursorPagedListAsync`) | ❌ |
| `QueryableCursorProjectionExtensions` | Database-projected keyset queries (`ToCursorPagedListAsync(selector, ...)`) | ❌ |
| `KeysetStreamingLinqToDBExtensions` | Constant-memory `IAsyncEnumerable<T>` keyset batch streaming | ❌ |
