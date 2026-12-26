# EricksonLopez.Pagination.OpenApi

OpenAPI / Swagger parameter and schema enrichment extensions for `EricksonLopez.Pagination`, supporting both native `.NET 10` `Microsoft.AspNetCore.OpenApi` and `Swashbuckle.AspNetCore` (`IsAotCompatible=false` overall due to Swashbuckle reflection).

> **Full Ecosystem Documentation:** [Repository README](https://github.com/ericksonlopezf/dotnet-pagination#readme) | [Official Docs](https://github.com/ericksonlopezf/dotnet-pagination/tree/main/docs) | [Web Portal](https://ericksonlopez.dev/pagination)

## Installation

```bash
dotnet add package EricksonLopez.Pagination.OpenApi
```

## Quick Start

Register `AddPaginationSupport()` on native `.NET 10` `OpenApiOptions` (trim-friendly) or on `SwaggerGenOptions` when using Swashbuckle:

```csharp
using EricksonLopez.Pagination.OpenApi;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);

// Native .NET 10 OpenAPI (Microsoft.AspNetCore.OpenApi)
builder.Services.AddOpenApi(static options =>
{
    options.AddPaginationSupport();
});

// Or for Swashbuckle (non-AOT):
// builder.Services.AddSwaggerGen(static c => c.AddPaginationSupport());
```

## Key Types & Capabilities

| Type / Extension | Responsibility | Native AOT |
|---|---|:---:|
| `PaginationOpenApiOptionsExtensions` | `OpenApiOptions.AddPaginationSupport()` for `.NET 10` `Microsoft.AspNetCore.OpenApi` | ⚠️ |
| `PaginationOperationTransformer` | `IOpenApiOperationTransformer` enriching `page`, `pageSize`, `first`, `last`, `after`, `before`, `filter`, and `sortBy` | ⚠️ |
| `PaginationSwaggerGenOptionsExtensions` | `SwaggerGenOptions.AddPaginationSupport()` (`[RequiresUnreferencedCode]`, `[RequiresDynamicCode]`) | ❌ |
| `PaginationOperationFilter` | Swashbuckle `IOperationFilter` documenting pagination, filter, and sort query parameters | ❌ |
