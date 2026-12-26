# Architectural Decision Record: REJECT-009

## Status
Rejected (Historical — `CursorPaginationParameters` accepts opaque cursor strings decoded into typed keys via `ICursorDecoderRegistry` / `CursorDecoderGenerator`, while domain-typed `Cursor<TKey>` remains optional in consumer domain layers.)

## Date
2026-09-04

## Rejection of Untyped Opaque String Cursors in Core Pagination

### Status
**REJECTED (Permanent Directorial Invariant)**

### Context
Suggestions evaluated using opaque Base64-encoded strings as the universal cursor parameter across all domain contracts.

### Decision
Permanently rejected. `EricksonLopez.Pagination.Abstractions` enforces strongly-typed keyset cursors (`Cursor<TKey>`) with typed serialization tokens. Opaque token encoding is an optional presentation concern, not a domain contract constraint.

### Consequences
- Type safety and compile-time index matching on keyset queries.
- Zero unnecessary string allocations on database query execution.
