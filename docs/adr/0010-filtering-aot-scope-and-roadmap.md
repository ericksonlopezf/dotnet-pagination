# ADR-0010: Filtering AOT Scope and Resolution

## Status
Accepted — Implemented in v3.0.0 (`IFilterProvider<TEntity>` per ADR-0032 and `FilterProviderGenerator` `[GenerateFilterProvider]`)

## Date
2026-09-04

## Context

The library markets itself as "AOT-compatible." The `CursorDecoderGenerator` source generator and `ICursorDecoderRegistry` infrastructure correctly supports Native AOT for cursor decoding. However, the filtering DSL (`FilterExpression`) uses:

- `[RequiresUnreferencedCode]` — uses reflection to locate entity properties by name
- `[RequiresDynamicCode]` — uses `MakeGenericType` and `MakeGenericMethod` for expression building

This means **filtering is NOT AOT-safe** in its current form.

## Decision

Acknowledge that string-based runtime `FilterExpression` reflection is partially AOT-incompatible, annotate it explicitly with `[RequiresUnreferencedCode]` / `[RequiresDynamicCode]`, and provide compile-time AOT-safe filter providers (`IFilterProvider<TEntity>` and `[GenerateFilterProvider]`).

## Current AOT Status (Accurate as of v2.x)

| Feature | AOT Safe | Notes |
|---|---|---|
| Cursor encoding/decoding | ✅ | Source-generated `ICursorDecoderRegistry` |
| Offset pagination | ✅ | Pure LINQ expressions |
| Keyset pagination | ✅ | Compile-time expressions via `KeysetBuilder<T>` |
| `PagedList<T>` / serialization | ✅ | Plain record/class with `[JsonSerializable]` support |
| Filtering (`FilterExpression`) | ❌ | Reflection + `MakeGenericType` |
| Dynamic sort (`ApplySort`) | ⚠️ | Uses reflection for property lookup; `[RequiresUnreferencedCode]` annotated |

## Why Not Suppress the Attributes?

`[RequiresUnreferencedCode]` and `[RequiresDynamicCode]` are not "warnings" — they are compiler-enforced contracts. Suppressing them with `[UnconditionalSuppressMessage]` without a corresponding `[DynamicDependency]` or source generator would cause the linker to trim the property metadata that the filter engine needs, causing `NullReferenceException` or silent wrong behavior in published NativeAOT binaries.

## AOT-Safe Filtering Architecture (Implemented in v3.0.0)

`EricksonLopez.Pagination` provides two reflection-free, NativeAOT-compatible filtering paths alongside the annotated dynamic `FilterExpression` engine:

1. **Source Generator approach (`EricksonLopez.Pagination.Generators`)**: `FilterProviderGenerator` inspects `[GenerateFilterProvider]` and `[Filterable]` attributes on entity types at compile time and emits a strongly-typed `IFilterProvider<TEntity>` dispatch implementation with zero runtime reflection.
2. **Interface-based approach (`IFilterProvider<TEntity>`)**: Consumers can also implement `IFilterProvider<TEntity>` directly, returning typed `Expression<Func<TEntity, bool>>` predicates with full compile-time control over filterable properties.

## Consequences

### Positive
- Honest, compiler-enforced documentation of AOT compatibility scope on dynamic `FilterExpression` APIs
- Full NativeAOT filtering support via `[GenerateFilterProvider]` and `IFilterProvider<TEntity>`

### Negative
- Dynamic unannotated arbitrary-property string filtering remains `[RequiresUnreferencedCode]` / `[RequiresDynamicCode]` by design

## Resolution

Public documentation (`README.md`, XML docs, and NuGet metadata) documents the `[RequiresUnreferencedCode]` boundary on dynamic `FilterExpression` and directs NativeAOT consumers to `[GenerateFilterProvider]` and `IFilterProvider<TEntity>`.
