# Performance & Optimization Guide — EricksonLopez.Pagination

> Benchmarks, latency analysis, memory profiling, and high-throughput tuning techniques.

---

## 1. Deep Offset Degradation vs. Keyset Seek

In relational databases (PostgreSQL, SQL Server, MySQL, SQLite), `OFFSET n` forces the database engine to read and discard `n` records before returning the requested page:

$$\text{Latency}_{\text{Offset}}(p) = O(p \cdot \text{pageSize})$$

In contrast, Keyset pagination translates into a direct B-Tree index seek:

$$\text{Latency}_{\text{Keyset}}(p) = O(\log N)$$

### Benchmark Latency Curve (`EFCoreDeepPaginationBenchmarks`)

> **Artifact Source:** [`EFCoreDeepPaginationBenchmarks-report-github.md`](../tests/EricksonLopez.Pagination.Benchmarks/BenchmarkDotNet.Artifacts/results/EricksonLopez.Pagination.Benchmarks.EFCoreDeepPaginationBenchmarks-report-github.md)

| Page Number | Offset Query Latency (`Offset_Degradation`) | Keyset Query Latency (`Keyset_Stability`) | Keyset Speedup |
|---|---:|---:|---:|
| **Page 1** | 16.826 ms | 2.619 ms | **6.4x** |
| **Page 100** | 14.784 ms | 3.442 ms | **4.3x** |
| **Page 10,000** | 74.486 ms | 5.665 ms | **13.1x** |

> [!TIP]
> Use Keyset pagination whenever tables contain more than 100,000 records or when deep navigation is common.

> [!WARNING]
> **Dynamic Filter Overhead Caveat (`FilterPaginationBenchmark`):** On deep offset pages (`PageNumber = 10000`) with dynamic expression-based filter predicates and without covering composite indexes, [`FilterPaginationBenchmark-report-github.md`](../benchmarks/src/EricksonLopez.Pagination.Benchmarks.Runner/BenchmarkDotNet.Artifacts/results/EricksonLopez.Pagination.Benchmarks.Benchmarks.FilterPaginationBenchmark-report-github.md) measures `EricksonLopez` slower than `RawSqlOffset` on MySQL (`40,005.0 μs` vs `15,916.2 μs` at `PageSize = 10`, `2.54x`; `301,271.8 μs` vs `17,143.6 μs` at `PageSize = 100`, `17.99x`) and SQLite (`464,823.0 μs` vs `45,594.4 μs` at `PageSize = 100`, `10.21x`). Always index filtered sort columns or switch to Keyset seek pagination for deep filtered traversal.

---

## 2. Memory Allocation Efficiency

### Zero-Allocation Parameter Binding
`PaginationParameters`, `CursorPaginationParameters`, `FilterParameters`, and `SortParameters` are declared as `readonly record struct` implementing `IParsable<T>`. In ASP.NET Core Minimal APIs and Native AOT, they bind with zero heap allocation.

### Immediate `Map()` vs. Deferred `LazyMap()`
- **`Map<TResult>()`**: Eagerly constructs a new `List<TResult>` with pre-allocated capacity `Items.Count`.
- **`LazyMap<TResult>()`**: Wraps the elements in an allocating-free deferred projection view. The mapping lambda executes item-by-item during JSON serialization:
  - Saves 50% heap allocations on large payloads (e.g. 200 items per page).
  - Eliminates intermediate Gen 0 garbage collection pressure under high concurrency.

---

## 3. High-Throughput Database Strategies

### 1. Countless Fast-Path Mode (`countTotal: false`)
```csharp
var paged = await query.ToPagedListAsync(pagination, countTotal: false, cancellationToken: ct);
```
- Omits the expensive `COUNT(*)` query.
- Executes `SELECT ... LIMIT (pageSize + 1) OFFSET skip`.
- Evaluates `HasNextPage = (items.Count > pageSize)` and slices the extra probe record in-memory.

### 2. Instantaneous PostgreSQL Approximate Count
For PostgreSQL databases where `COUNT(*)` creates table lock contention or disk I/O bottlenecks:
```csharp
var approximateCount = await db.GetApproximateCountAsync("Products", cancellationToken: ct);
```
- Queries `pg_class.reltuples` in $O(1)$ constant time without touching the table pages.

### 3. Parallel Keyset Table Partitioning
To process massive datasets with multi-core background workers (`SplitKeysetPartitionsAsync` or its alias `PartitionByKeysetAsync`):
```csharp
var partitions = await db.Products.SplitKeysetPartitionsAsync(p => p.Id, partitionCount: Environment.ProcessorCount, cancellationToken: ct);

await Parallel.ForEachAsync(partitions, async (partition, token) =>
{
    using var scope = serviceProvider.CreateScope();
    var localDb = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    var batch = await localDb.Products
        .Where(p => p.Id >= partition.LowerBound && p.Id <= partition.UpperBound)
        .ToListAsync(token);
    // Process partition concurrently without row contention
});
```

---

## 4. Dapper Micro-ORM Optimization

In performance-critical endpoints where EF Core tracking overhead is unacceptable, switch to `EricksonLopez.Pagination.Dapper`:
- Zero change tracker overhead.
- Direct parameter substitution via Dapper `DynamicParameters`.
- Uses `DapperKeysetBuilder<T>` for multi-column index seek queries.

---

## 5. Measured BenchmarkDotNet Microbenchmarks

> **Artifact Source:** `tests/EricksonLopez.Pagination.Benchmarks/BenchmarkDotNet.Artifacts/results/`  
> **Environment:** BenchmarkDotNet v0.15.8, Windows 11, AMD Ryzen 7 9800X3D 4.70 GHz (8 physical/logical cores), `.NET 10.0.10` (SDK `10.0.302`, X64 RyuJIT x86-64-v4).

| Benchmark Suite | Method | Mean | Allocated |
|---|---|---:|---:|
| `CursorEncoderBenchmarks` | `EncodeBase64` / `DecodeBase64` | 20.93 ns / 25.37 ns | 128 B / 96 B |
| `CursorEncoderBenchmarks` | `EncodeHmac` / `DecodeHmac` | 283.31 ns / 416.24 ns | 768 B / 616 B |
| `FilterExpressionBenchmarks` | `BuildExpression_Warm` / `Cold` | 29.05 ns / 851.56 ns | 176 B / 1,968 B |
| `EFCoreDeepPaginationBenchmarks` | `Offset_Degradation` vs `Keyset_Stability` (Page 10,000) | 74.486 ms vs **5.665 ms** | 47.7 KB vs 56.52 KB |
