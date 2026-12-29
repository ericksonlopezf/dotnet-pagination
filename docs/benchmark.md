# 📊 Benchmark Results (v3.0.0 Verified Suite)

All measurements below are sourced directly from the **8 committed BenchmarkDotNet artifacts** (`*-report-github.md`) in:
- `tests/EricksonLopez.Pagination.Benchmarks/BenchmarkDotNet.Artifacts/results/` (5 micro/EF Core suites)
- `benchmarks/src/EricksonLopez.Pagination.Benchmarks.Runner/BenchmarkDotNet.Artifacts/results/` (3 multi-engine suites)
- `benchmarks/results/baseline.json` (CI regression gate baseline)

## 🖥️ Environment & Setup
- **Hardware**: AMD Ryzen 7 9800X3D 4.70GHz, 1 CPU, 8 logical and 8 physical cores, Windows 11 (10.0.26200.8875/25H2)
- **Runtime**: .NET 10.0.10 (SDK `10.0.302`), X64 RyuJIT x86-64-v4, Release configuration
- **Harness**: BenchmarkDotNet v0.15.8 (`DefaultJob` for microbenchmarks / EF Core comparison; `InvocationCount=1, UnrollFactor=1` for 1,000,000-row database benchmarks)
- **Dataset**: 1,000,000 rows in PostgreSQL 16 (and SQL Server, MySQL, Oracle, SQLite for multi-engine suites) with `AsNoTracking()` and without ambient transactions

## 🏆 Legend
- **🚀 EricksonLopez**: Reference implementation (`EricksonLopez.Pagination` / `EricksonLopez.Pagination.EntityFrameworkCore` v3.0.0 with `HmacCursorEncoder` cursors)
- **🔧 RawSqlOffset**: Hand-crafted parameterized EF Core / SQL offset baseline
- **🛡️ MR.EntityFrameworkCore.KeysetPagination**: Unsecured keyset comparison library (raw key objects, no signed cursor strings)

---

## 🚀 1. Deep Pagination Scaling (1,000,000 Rows, PostgreSQL 16)
`EFCoreDeepPaginationBenchmarks-report-github.md` fetching `PageSize = 100` at Page 1 (0 skipped), Page 100 (9,900 skipped), and Page 10,000 (999,900 skipped):

| Method | TargetPage | Rows Skipped | Mean Latency | Median Latency | StdDev | Allocated | Speedup vs Offset |
|---|---:|---:|---:|---:|---:|---:|---:|
| `Offset_Degradation` | 1 | 0 | 16.826 ms | 15.803 ms | 4.088 ms | 46.91 KB | 1.0x (Baseline) |
| **`Keyset_Stability`** | 1 | 0 | **2.619 ms** | **2.115 ms** | 1.081 ms | 54.16 KB | **6.4x faster** |
| `Offset_Degradation` | 100 | 9,900 | 14.784 ms | 14.379 ms | 1.797 ms | 47.57 KB | 1.0x (Baseline) |
| **`Keyset_Stability`** | 100 | 9,900 | **3.442 ms** | **2.324 ms** | 2.185 ms | 56.01 KB | **4.3x faster** |
| `Offset_Degradation` | 10,000 | 999,900 | 74.486 ms | 70.477 ms | 12.236 ms | 47.70 KB | 1.0x (Baseline) |
| **`Keyset_Stability`** | 10,000 | 999,900 | **5.665 ms** | **4.446 ms** | 4.275 ms | 56.52 KB | **13.1x faster** |

### 📊 PostgreSQL `EXPLAIN (ANALYZE, BUFFERS)` Proof (ADR-0019)
Executed directly on the 1,000,000-row `"Products"` table with composite B-Tree index `"IX_Products_CreatedAt_Id"`:

| Query Pattern | Planner Execution | Shared Buffer Hits | Rows Removed by Filter | Execution Time |
|---|---|---:|---:|---:|
| **Keyset w/ ADR-0019 Bounding** (`"CreatedAt" >= @p AND (...)`) | `Index Scan using "IX_Products_CreatedAt_Id"` with `Index Cond` | **104** | **0** | **0.132 ms** |
| Keyset w/o Bounding (`"CreatedAt" > @p OR (...)`) | `Index Scan` without `Index Cond` | 240,224 | 238,933 | 87.875 ms |
| `OFFSET 999900 LIMIT 100` | Full leading index walk | 1,004,879 | 999,900 | 384.586 ms |

---

## 🔐 2. Cryptographic Cursor Codec Benchmark (`Base64` vs `HMAC-SHA256`)
In-memory microbenchmark (`CursorEncoderBenchmarks-report-github.md`) measuring cursor encoding and HMAC-SHA256 constant-time verification:

| Method | Mean Latency | Error | StdDev | Gen0 | Allocated | Security Guarantee |
|---|---:|---:|---:|---:|---:|---|
| `EncodeBase64` | **20.93 ns** | 0.361 ns | 0.355 ns | 0.0025 | 128 B | None (Obfuscation only) |
| `DecodeBase64` | **25.37 ns** | 0.220 ns | 0.195 ns | 0.0019 | 96 B | None (Obfuscation only) |
| `EncodeHmac` | 283.31 ns | 3.510 ns | 3.283 ns | 0.0153 | 768 B | 🔒 HMAC-SHA256 Authenticated |
| `DecodeHmac` | 416.24 ns | 4.240 ns | 3.967 ns | 0.0119 | 616 B | 🔒 Constant-Time Signature Verified |

---

## ⚡ 3. Warm Start vs Cold Start EF Core Benchmark
`EFCoreBenchmarks-report-github.md` on PostgreSQL 16 (`PageSize = 100`):

| Method | Mean Latency | Median Latency | StdDev | Allocated Memory | State Type |
|---|---:|---:|---:|---:|---|
| **`WarmStart_Keyset`** | **1.351 ms** | **1.353 ms** | 0.0102 ms | 47.17 KB | Warm (Cached + HMAC) |
| `WarmStart_Offset` | 1.762 ms | 1.761 ms | 0.0147 ms | 43.30 KB | Warm (Offset) |
| **`ColdStart_Keyset`** | **7.079 ms** | **6.966 ms** | 0.2403 ms | 1,400.98 KB | Cold (New DbContext) |
| `ColdStart_Offset` | 8.416 ms | 8.305 ms | 0.2047 ms | 1,447.24 KB | Cold (New DbContext) |

---

## ⚡ 4. Filter Expression AST Compilation & Cache Benchmark
`FilterExpressionBenchmarks-report-github.md` measuring `FilterExpression.Build<T>()`:

| Method | Mean Latency | Error | StdDev | Gen0 | Gen1 | Allocated | Speedup |
|---|---:|---:|---:|---:|---:|---:|---:|
| **`BuildExpression_Warm`** | **29.05 ns** | 0.251 ns | 0.235 ns | 0.0035 | — | **176 B** | **29.3x faster** |
| `BuildExpression_Cold` | 851.56 ns | 8.515 ns | 7.965 ns | 0.0381 | 0.0343 | 1,968 B | Baseline |

---

## 🏁 5. Multi-Engine Competitive Offset, Filter & TotalCount Suites (5 Database Engines)
Executed via `benchmarks/src/EricksonLopez.Pagination.Benchmarks.Runner` across PostgreSQL, SQL Server, MySQL, Oracle, and SQLite (`FilterPaginationBenchmark-report-github.md`, `OffsetPaginationBenchmark-report-github.md`, `TotalCountPaginationBenchmark-report-github.md`). Representative PostgreSQL 16 highlights below:

### Offset Pagination Benchmark (`OffsetPaginationBenchmark-report-github.md`, PostgreSQL 16)
| Method | PageSize | PageNumber | Mean Latency | Median Latency | Allocated |
|---|---:|---:|---:|---:|---:|
| **EricksonLopez** | 10 | 1 | **774.3 μs** | **772.7 μs** | 23.39 KB |
| RawSqlOffset | 10 | 1 | 807.1 μs | 806.2 μs | 22.20 KB |
| Ardalis | 10 | 1 | 814.9 μs | 816.8 μs | 20.44 KB |
| Sieve | 10 | 1 | 881.4 μs | 874.6 μs | 29.24 KB |
| XPagedList | 10 | 1 | 32,797.8 μs | 29,227.2 μs | 27.07 KB |
| **EricksonLopez** | 100 | 1 | **1,207.2 μs** | **1,087.2 μs** | 106.99 KB |
| RawSqlOffset | 100 | 1 | 1,900.4 μs | 1,622.4 μs | 103.80 KB |
| XPagedList | 100 | 1 | 20,233.1 μs | 19,288.5 μs | 109.61 KB |
| **EricksonLopez** | 100 | 10,000 | **124,805.3 μs** | **124,374.2 μs** | 99.81 KB |
| RawSqlOffset | 100 | 10,000 | 126,734.3 μs | 122,585.7 μs | 97.28 KB |
| XPagedList | 100 | 10,000 | 137,723.9 μs | 137,340.2 μs | 107.85 KB |

### Filter Pagination Benchmark (`FilterPaginationBenchmark-report-github.md`, PostgreSQL 16)
| Method | PageSize | PageNumber | Mean Latency | Median Latency | Allocated |
|---|---:|---:|---:|---:|---:|
| **EricksonLopez** | 10 | 1 | **915.6 μs** | **903.7 μs** | 28.24 KB |
| Ardalis | 10 | 1 | 949.2 μs | 944.5 μs | 28.61 KB |
| RawSqlOffset | 10 | 1 | 957.4 μs | 954.3 μs | 31.08 KB |
| Sieve | 10 | 1 | 1,492.7 μs | 1,483.9 μs | 54.57 KB |
| **EricksonLopez** | 10 | 100 | **969.5 μs** | **965.2 μs** | 28.37 KB |
| RawSqlOffset | 10 | 100 | 9,118.5 μs | 8,280.5 μs | 31.41 KB |

> **Deep Filtered Offset Caveat**: At `PageSize = 100, PageNumber = 10000` under dynamic expression filtering without covering composite indexes, `FilterPaginationBenchmark-report-github.md` measures `EricksonLopez` offset slower than `RawSqlOffset` (e.g., PostgreSQL `150.59 ms` vs `12.50 ms`, MySQL `301.27 ms` vs `17.14 ms`, SQLite `464.82 ms` vs `45.59 ms`). Always use Keyset pagination for deep filtered traversal.

---

## 🥊 6. Head-to-Head: `EricksonLopez` vs. `MR.EntityFrameworkCore.KeysetPagination`
`MRKeysetComparisonBenchmark-report-github.md` (`Age ASC, Id ASC` composite keyset on PostgreSQL 16):

| Method | Mean Latency | Median Latency | StdDev | Allocated | Security Guarantee |
|---|---:|---:|---:|---:|---|
| **🚀 `EricksonLopez_Keyset_2Col`** | **2.261 ms** | **2.252 ms** | 0.0371 ms | 62.77 KB | 🔒 Cryptographically Signed (HMAC-SHA256 + Schema Fingerprint) |
| 🛡️ `MR_Keyset_2Col` | 1.314 ms | 1.208 ms | 0.2716 ms | 63.84 KB | 🔓 Unsecured (Plain In-Memory Key Object Reference) |

> **Engineering Takeaway**: `EricksonLopez` provides opaque URL-safe cursor serialization, HMAC-SHA256 tamper protection, constant-time signature checks (`CryptographicOperations.FixedTimeEquals`), and schema drift fingerprinting for ~0.95 ms overhead (and slightly lower allocation: `62.77 KB` vs `63.84 KB`) over raw key-object comparison.
