# EricksonLopez.Pagination.Blazor

Headless and preset-styled Blazor UI pagination components (`PagedListPager<T>`, `CursorPagedListPager<T>`) for `EricksonLopez.Pagination`, targeting `net10.0` with full Native AOT compatibility (`IsAotCompatible=true`).

> **Full Ecosystem Documentation:** [Repository README](https://github.com/ericksonlopezf/dotnet-pagination#readme) | [Official Docs](https://github.com/ericksonlopezf/dotnet-pagination/tree/main/docs) | [Web Portal](https://ericksonlopez.dev/pagination)

## Installation

```bash
dotnet add package EricksonLopez.Pagination.Blazor
```

## Quick Start

Register optional global theme presets in `Program.cs`, then render `PagedListPager<T>` or `CursorPagedListPager<T>` in Razor components:

```csharp
using EricksonLopez.Pagination.Blazor;
using Microsoft.AspNetCore.Builder;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddPaginationBlazor(static options =>
{
    var preset = PaginationUIOptions.Bootstrap;
    options.PaginationClass = preset.PaginationClass;
    options.ListClass = preset.ListClass;
    options.ItemClass = preset.ItemClass;
    options.LinkClass = preset.LinkClass;
    options.ActiveClass = preset.ActiveClass;
    options.DisabledClass = preset.DisabledClass;
});
```

```razor
@using EricksonLopez.Pagination.Blazor

<PagedListPager
    PagedList="@_pagedProducts"
    OnPageChanged="LoadPageAsync"
    Preset="PaginationUIOptions.Tailwind" />

<CursorPagedListPager
    PagedList="@_cursorProducts"
    OnNextPage="LoadNextAsync"
    OnPreviousPage="LoadPreviousAsync"
    Preset="PaginationUIOptions.Bootstrap" />
```

## Key Types & Capabilities

| Type / Extension | Responsibility | Native AOT |
|---|---|:---:|
| `PagedListPager<T>` | Accessible Razor pager component for `IPagedList<T>` offset pages with `HeadlessTemplate` | ✅ |
| `CursorPagedListPager<T>` | Accessible Razor pager component for `ICursorPagedList<T>` forward/backward cursor pages | ✅ |
| `PaginationUIOptions` | CSS class configuration with `Bootstrap`, `Bootstrap5`, and `Tailwind` presets | ✅ |
| `PaginationBlazorServiceCollectionExtensions` | `AddPaginationBlazor(...)` DI registration for `IOptions<PaginationUIOptions>` | ✅ |
