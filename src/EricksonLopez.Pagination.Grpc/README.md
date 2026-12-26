# EricksonLopez.Pagination.Grpc

Protobuf contracts (`pagination.proto`) and gRPC conversion extensions (`ToParameters`, `ToMessage`) for `EricksonLopez.Pagination`, targeting `net10.0` with full Native AOT compatibility (`IsAotCompatible=true`).

> **Full Ecosystem Documentation:** [Repository README](https://github.com/ericksonlopezf/dotnet-pagination#readme) | [Official Docs](https://github.com/ericksonlopezf/dotnet-pagination/tree/main/docs) | [Web Portal](https://ericksonlopez.dev/pagination)

## Installation

```bash
dotnet add package EricksonLopez.Pagination.Grpc
```

## Quick Start

Convert incoming Protobuf pagination messages with bounded page-size validation and map `IPagedList<T>` / `ICursorPagedList<T>` metadata back to strongly typed gRPC messages:

```csharp
using System.Collections.Generic;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Grpc;

public sealed record CatalogItemDto(string Sku, string Name);

public static class CatalogGrpcMapper
{
    public static (CursorPaginationParameters Parameters, CursorPagedListMetadataMessage Metadata) MapCursorMetadata(
        CursorPaginationParametersMessage? request,
        ICursorPagedList<CatalogItemDto> pagedList,
        IPaginationOptions? options = null)
    {
        CursorPaginationParameters parameters = request.ToParameters(options);
        CursorPagedListMetadataMessage metadata = pagedList.ToMessage();
        return (parameters, metadata);
    }
}
```

> **Protocol Note:** `PagedListMetadataMessage` and `CursorPagedListMetadataMessage` use `optional int64 total_count` / `total_pages` to avoid 32-bit truncation; prefer strongly typed domain response wrappers with `ToMessage<TSource, TResponse>` over `google.protobuf.Any`.

## Key Types & Capabilities

| Type / Extension | Responsibility | Native AOT |
|---|---|:---:|
| `PaginationGrpcExtensions` | `ToParameters(...)` and `ToMessage(...)` extensions for `PaginationParametersMessage`, `CursorPaginationParametersMessage`, `FilterParametersMessage`, `SortParametersMessage`, and metadata messages | ✅ |
| `PagedListMetadataMessage` | Protobuf metadata contract (`page`, `page_size`, `total_count`, `total_pages`, `has_previous_page`, `has_next_page`) | ✅ |
| `CursorPagedListMetadataMessage` | Protobuf cursor metadata contract (`has_previous_page`, `has_next_page`, `start_cursor`, `end_cursor`) | ✅ |
