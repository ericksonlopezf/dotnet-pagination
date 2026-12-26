# EricksonLopez.Pagination.Cosmos

Azure Cosmos DB forward continuation-token cursor pagination extensions (`ToCursorPagedListAsync`) for `EricksonLopez.Pagination`, targeting `net10.0` (`IsAotCompatible=false` due to `Microsoft.Azure.Cosmos` SDK reflection/serialization).

> **Full Ecosystem Documentation:** [Repository README](https://github.com/ericksonlopezf/dotnet-pagination#readme) | [Official Docs](https://github.com/ericksonlopezf/dotnet-pagination/tree/main/docs) | [Web Portal](https://ericksonlopez.dev/pagination)

## Installation

```bash
dotnet add package EricksonLopez.Pagination.Cosmos
```

## Quick Start

Paginate a Cosmos DB `Container` forward-only with signed/compressed continuation tokens via `ICursorEncoder` (`Last`/`Before` throw `NotSupportedException`):

```csharp
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Cosmos;
using Microsoft.Azure.Cosmos;

public sealed record UserDocument(string Id, string PartitionKey, string DisplayName);

public static class CosmosUserQueries
{
    public static Task<ICursorPagedList<UserDocument>> GetUsersPageAsync(
        Container container,
        CursorPaginationParameters parameters,
        ICursorEncoder cursorEncoder,
        CancellationToken cancellationToken)
    {
        var query = new QueryDefinition("SELECT * FROM c WHERE c.partitionKey = @pk")
            .WithParameter("@pk", "users");

        return container.ToCursorPagedListAsync<UserDocument>(
            query,
            parameters,
            cursorEncoder,
            maxPageSize: 100,
            cancellationToken: cancellationToken);
    }
}
```

## Key Types & Capabilities

| Type / Extension | Responsibility | Native AOT |
|---|---|:---:|
| `CosmosPaginationExtensions` | `Container.ToCursorPagedListAsync<T>` wrapping Cosmos `ContinuationToken` with Brotli compression, chunking, and `ICursorEncoder` signing | ❌ |
| `CosmosPaginationExtensions.DefaultEncoder` | Fallback `ICursorEncoder` property when no explicit encoder or `IServiceProvider` is passed | ❌ |
