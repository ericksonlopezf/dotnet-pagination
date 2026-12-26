# EricksonLopez.Pagination.SourceGenerators

Roslyn Incremental Source Generators emitting zero-reflection Native AOT cursor decoders (`AddAotCursorDecoders()`, `PAG001` diagnostic) and `[GenerateFilterProvider]` filter implementations for `EricksonLopez.Pagination`, targeting `netstandard2.0`.

> **Full Ecosystem Documentation:** [Repository README](https://github.com/ericksonlopezf/dotnet-pagination#readme) | [Official Docs](https://github.com/ericksonlopezf/dotnet-pagination/tree/main/docs) | [Web Portal](https://ericksonlopez.dev/pagination)

## Installation

```bash
dotnet add package EricksonLopez.Pagination.SourceGenerators
```

```xml
<PackageReference Include="EricksonLopez.Pagination.SourceGenerators" PrivateAssets="all" />
```

## Quick Start

Annotate filterable models with `[GenerateFilterProvider]` and call `AddAotCursorDecoders()` from the generated `EricksonLopez.Pagination.Generated` namespace during startup:

```csharp
using System;
using System.Linq;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Pagination.Generated;
using Microsoft.Extensions.DependencyInjection;

[GenerateFilterProvider]
public sealed class ProductEntity
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
}

public static class PaginationAotSetup
{
    public static void Configure(IServiceCollection services)
    {
        services.AddAotCursorDecoders();
    }

    public static IQueryable<ProductEntity> FilterProducts(IQueryable<ProductEntity> query, string rawFilter)
    {
        var filter = FilterParameters.From(rawFilter);
        var predicate = ProductEntityFilterProvider.Instance.Build(filter);
        return predicate is null ? query : query.Where(predicate);
    }
}
```

## Key Types & Capabilities

| Type / Extension | Responsibility | Native AOT |
|---|---|:---:|
| `CursorDecoderGenerator` | Synthesizes compile-time `ICursorDecoderRegistry` decoders and `AddAotCursorDecoders()`; emits `PAG001` on unsupported key types | ✅ Tool |
| `FilterProviderGenerator` | Synthesizes `IFilterProvider<T>` (`<Type>FilterProvider.Instance`) for types marked with `[GenerateFilterProvider]` | ✅ Tool |

## Diagnostics

### PAG001

**Unsupported Cursor Key Type** (`DiagnosticSeverity.Error`) — Emitted when a cursor key type passed to `Keyset()` / `DecodeAfter<T>()` / `DecodeBefore<T>()` is not a built-in primitive/enum and does not implement `IParsable<T>` or expose a valid static `Parse` / `TryParse` method. Implement `IParsable<T>` (recommended for Native AOT) or add a public static `Parse`/`TryParse` method on the key type.
