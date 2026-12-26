# EricksonLopez.Pagination.MongoDB

MongoDB C# Driver (`IMongoQueryable<T>`, `IFindFluent<T, P>`, and `ObjectId` keyset) offset, cursor, streaming, and filter extensions for `EricksonLopez.Pagination`, targeting `net10.0` (`IsAotCompatible=false` due to driver expression compilation).

> **Full Ecosystem Documentation:** [Repository README](https://github.com/ericksonlopezf/dotnet-pagination#readme) | [Official Docs](https://github.com/ericksonlopezf/dotnet-pagination/tree/main/docs) | [Web Portal](https://ericksonlopez.dev/pagination)

## Installation

```bash
dotnet add package EricksonLopez.Pagination.MongoDB
```

## Quick Start

Use single-key or N-column `MongoKeysetBuilder<T>` cursor pagination over an `IMongoCollection<T>` with an explicit `ICursorEncoder`:

```csharp
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.MongoDB;
using MongoDB.Bson;
using MongoDB.Driver;

public sealed record UserDocument(ObjectId Id, string Email, bool IsActive);

public static class MongoUserQueries
{
    public static Task<ICursorPagedList<UserDocument>> GetActiveUsersAsync(
        IMongoCollection<UserDocument> users,
        CursorPaginationParameters parameters,
        ICursorEncoder encoder,
        CancellationToken cancellationToken)
    {
        return users.AsQueryable()
            .Where(static u => u.IsActive)
            .Keyset(parameters, cursorEncoder: encoder)
            .Ascending(static u => u.Id)
            .ToCursorPagedListAsync(cancellationToken: cancellationToken);
    }
}
```

## Key Types & Capabilities

| Type / Extension | Responsibility | Native AOT |
|---|---|:---:|
| `MongoCursorPaginationExtensions` | `Keyset(...)` and `ToCursorPagedListAsync(...)` on MongoDB `IQueryable<T>` | ❌ |
| `MongoKeysetBuilder<T>` | Fluent N-column keyset cursor builder for MongoDB LINQ queries | ❌ |
| `MongoObjectIdPaginationExtensions` | `ObjectId` keyset pagination directly on `IMongoCollection<TDocument>` | ❌ |
| `MongoOffsetPaginationExtensions` | Offset `ToPagedListAsync` and count-less `ToPagedListWithoutCountAsync` extensions | ❌ |
| `FindFluentPaginationExtensions` | Pagination over MongoDB `IFindFluent<TDocument, TProjection>` builders | ❌ |
| `MongoAsyncEnumerableExtensions` | `IAsyncEnumerable<T>` keyset streaming over MongoDB collections | ❌ |
| `MongoQueryableFilterExtensions` | `FilterParameters` / `SortParameters` composition for MongoDB queries | ❌ |
| `DefaultMongoCursorDecoderRegistry` | Default `ObjectId` / primitive cursor decoder registry for MongoDB | ❌ |
