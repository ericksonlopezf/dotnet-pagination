# 📊 Benchmark Results (v3.0.0 Verified Suite)

All measurements below were collected on the finalized **v3.0.0** codebase with zero `NoWarn` CVEs and real PostgreSQL 16 (Docker / Testcontainers) B-Tree indexing.

## 🖥️ Environment & Setup
- **Hardware**: 12th Gen Intel Core i7-12700K 3.60 GHz (20 logical / 12 physical cores), Windows 11 (10.0.26300.9974)
- **Runtime**: .NET 10.0.14 (SDK 10.0.403), X64 RyuJIT x86-64-v3, Release configuration
- **Harness**: BenchmarkDotNet v0.15.8 (`ShortRun`, `InProcessEmitToolchain`, `[MemoryDiagnoser]`)
- **Dataset**: 1,000,000 rows in PostgreSQL 16 (`IX_Users_Id` and composite `IX_Products_CreatedAt_Id`), plus in-memory microbenchmarks
- **EF Core**: All queries execute with `AsNoTracking()` and without ambient transactions

## 🏆 Legend
- **🚀 EricksonLopez**: Reference implementation (`EricksonLopez.Pagination.EntityFrameworkCore` v3.0.0 with `HmacCursorEncoder` + `M|v2|<fp>` cursors)
- **🔧 RawSqlOffset / RawSqlKeyset**: Hand-crafted parameterized SQL / ADO.NET baselines
- **🛡️ MR.EntityFrameworkCore.KeysetPagination**: Unsecured keyset comparison library (raw key objects, no signed cursor strings)

---

## 🚀 1. Deep Pagination Scaling (1,000,000 Rows, PostgreSQL 16)
`EFCoreDeepPaginationBenchmarks` fetching `PageSize = 100` at Page 1 (0 skipped), Page 100 (9,900 skipped), and Page 10,000 (999,900 skipped):

| Method | TargetPage | Rows Skipped | Mean Latency | Median Latency | StdDev | Allocated | Speedup vs Offset |
|---|---:|---:|---:|---:|---:|---:|---:|
| Offset_Degradation | 1 | 0 | 13.001 ms | 12.972 ms | 0.207 ms | 52.53 KB | 1.0x (Baseline) |
| **Keyset_Stability** | 1 | 0 | **1.407 ms** | **1.417 ms** | 0.031 ms | 59.55 KB | **9.2x faster** |
| Offset_Degradation | 100 | 9,900 | 14.046 ms | 14.099 ms | 0.147 ms | 52.98 KB | 1.0x (Baseline) |
| **Keyset_Stability** | 100 | 9,900 | **1.458 ms** | **1.435 ms** | 0.072 ms | 59.17 KB | **9.6x faster** |
| Offset_Degradation | 10,000 | 999,900 | 64.804 ms | 64.387 ms | 1.105 ms | 53.32 KB | 1.0x (Baseline) |
| **Keyset_Stability** | 10,000 | 999,900 | **1.381 ms** | **1.341 ms** | 0.101 ms | 59.45 KB | **46.9x faster** |

### 📊 PostgreSQL `EXPLAIN (ANALYZE, BUFFERS)` Proof (ADR-0019)
Executed directly on the 1,000,000-row `"Products"` table with composite B-Tree index `"IX_Products_CreatedAt_Id"`:

| Query Pattern | Planner Execution | Shared Buffer Hits | Rows Removed by Filter | Execution Time |
|---|---|---:|---:|---:|
| **Keyset w/ ADR-0019 Bounding** (`"CreatedAt" >= @p AND (...)`) | `Index Scan using "IX_Products_CreatedAt_Id"` with `Index Cond` | **104** | **0** | **0.132 ms** |
| Keyset w/o Bounding (`"CreatedAt" > @p OR (...)`) | `Index Scan` without `Index Cond` | 240,224 | 238,933 | 87.875 ms |
| `OFFSET 999900 LIMIT 100` | Full leading index walk | 1,004,879 | 999,900 | 384.586 ms |

---

## 🔒 2. Keyset vs Raw SQL ADO.NET Baseline & Isolated Codec Cost
`KeysetVsRawSqlBenchmark` comparing raw `NpgsqlCommand` SQL against the full EF Core + HMAC v3.0.0 cursor pipeline:

| Method | Mean Latency | Median Latency | StdDev | Allocated | Description |
|---|---:|---:|---:|---:|---|
| `Cursor_Codec_Only` | **1.005 μs** | **1.007 μs** | 0.005 μs | 872 B | Isolated HMAC-SHA256 cursor decode + encode |
| `RawSql_Keyset` | 334.414 μs | 337.131 μs | 11.201 μs | 2,334 B | Raw `NpgsqlCommand` index seek |
| `EricksonLopez_Keyset_Full` | **889.925 μs** | **906.038 μs** | 35.848 μs | 54,028 B | Full EF Core keyset + HMAC token pipeline |
| `RawSql_Offset` | 4,464.061 μs | 4,212.419 μs | 1,316.610 μs | 2,397 B | Raw `NpgsqlCommand` offset at depth 49,900 |

---

## 🔐 3. Cryptographic Cursor Codec Benchmark (`Base64` vs `HMAC-SHA256` vs `TTL`)
In-memory microbenchmark (`CursorCodecBenchmark`) measuring v3.0.0 binary token serialization and HMAC-SHA256 verification:

| Method | Mean Latency | StdDev | Gen0 / 1k Ops | Allocated | Ratio vs Base64 | Security Guarantee |
|---|---:|---:|---:|---:|---:|---|
| `Base64_Encode_Single` | **12.61 ns** | 0.069 ns | 0.0031 | 40 B | 1.00x | None (Obfuscation only) |
| `Base64_Decode_Single` | **20.74 ns** | 0.285 ns | 0.0030 | 40 B | 1.65x | None |
| `Base64_Encode_Multi` | **22.72 ns** | 0.421 ns | 0.0104 | 136 B | 1.80x | None |
| `Base64_Decode_Multi` | **34.01 ns** | 0.124 ns | 0.0079 | 104 B | 2.70x | None |
| `Hmac_Encode_Single` | 340.31 ns | 3.992 ns | 0.0377 | 496 B | 27.00x | 🔒 HMAC-SHA256 Authenticated |
| `Hmac_Decode_Single` | 478.51 ns | 8.706 ns | 0.0134 | 184 B | 37.96x | 🔒 Constant-Time Signature Verified |
| `Hmac_Encode_Multi` | 362.54 ns | 2.339 ns | 0.0620 | 816 B | 28.76x | 🔒 Multi-Column Authenticated |
| `Hmac_Decode_Multi` | 497.23 ns | 2.883 ns | 0.0257 | 344 B | 39.44x | 🔒 Multi-Column Verified |
| `Hmac_Encode_WithTTL` | 367.36 ns | 1.519 ns | 0.0439 | 576 B | 29.14x | 🔒 HMAC + TTL Timestamp |
| `Hmac_Decode_WithTTL` | 498.85 ns | 5.086 ns | 0.0153 | 208 B | 39.57x | 🔒 Signature & Expiration Checked |

> **Transparency Note**: Previous v1/v2 docs mistakenly showed HMAC faster than Base64 because the benchmark compared legacy UTF-8/JSON Base64 paths against binary buffers. In v3.0.0, raw binary Base64 runs in **12.6–34.0 ns**, while full HMAC-SHA256 signing/verification adds **~330–465 ns** (< 0.5 μs) of cryptographic security overhead.

---

## ⚡ 4. Warm Start vs Cold Start EF Core Benchmark
`EFCoreBenchmarks` on PostgreSQL 16 (`PageSize = 100`, target depth 50):

| Method | Mean Latency | Median Latency | StdDev | Allocated Memory | State Type |
|---|---:|---:|---:|---:|---|
| `WarmStart_MRKeyset` | 0.609 ms | 0.604 ms | 0.014 ms | 46.00 KB | Warm (Cached, Unsigned) |
| `WarmStart_Keyset` | **1.061 ms** | **1.070 ms** | 0.019 ms | 56.87 KB | Warm (Cached + HMAC v3.0.0) |
| `WarmStart_Offset` | 2.931 ms | 2.936 ms | 0.012 ms | 43.25 KB | Warm (Offset) |
| `WarmStart_XPagedList` | 3.027 ms | 2.994 ms | 0.116 ms | 43.92 KB | Warm (Offset + Count) |
| `ColdStart_MRKeyset` | 7.490 ms | 7.507 ms | 0.036 ms | 1,418.41 KB | Cold (New DbContext) |
| `ColdStart_Keyset` | **7.932 ms** | **7.886 ms** | 0.092 ms | 1,430.08 KB | Cold (New DbContext) |
| `ColdStart_XPagedList` | 11.523 ms | 11.394 ms | 0.250 ms | 1,474.06 KB | Cold (New DbContext) |
| `ColdStart_Offset` | 11.935 ms | 11.887 ms | 0.274 ms | 1,473.30 KB | Cold (New DbContext) |

---

## ⚡ 5. Filter Expression AST Compilation & Cache Benchmark
`FilterExpressionBenchmarks` measuring `FilterExpression.Build<T>()` (`Name~=John,Age>=18`):

| Method | Mean Latency | StdDev | Gen0 / 1k Ops | Allocated | Speedup |
|---|---:|---:|---:|---:|---:|
| `BuildExpression_Warm` | **32.68 ns** | 0.579 ns | 0.0085 | **112 B** | **37.9x faster** |
| `BuildExpression_Cold` | 1,237.90 ns | 23.343 ns | 0.1526 | 2,008 B | Baseline |

---

## 🏁 6. Competitive Benchmark Summary (PostgreSQL 16, 1,000,000 Rows)
Executed via `benchmarks/src/EricksonLopez.Pagination.Benchmarks.Runner` (`--engines PostgreSQL --job short --inProcess`):

### Keyset Pagination Benchmark (`CreatedAt ASC, Id ASC`)
| Method | PageSize | PageNumber | Mean Latency | Median Latency | Allocated |
|---|---:|---:|---:|---:|---:|
| RawSqlKeyset | 10 | 1 | 0.526 ms | 0.535 ms | 25.54 KB |
| MrKeyset | 10 | 1 | 0.818 ms | 0.806 ms | 45.17 KB |
| **EricksonLopez** | 10 | 1 | **1.497 ms** | **1.497 ms** | 64.01 KB |
| RawSqlKeyset | 10 | 100 | 0.785 ms | 0.781 ms | 25.60 KB |
| MrKeyset | 10 | 100 | 0.788 ms | 0.793 ms | 45.36 KB |
| **EricksonLopez** | 10 | 100 | **1.560 ms** | **1.567 ms** | 64.24 KB |
| MrKeyset | 10 | 10,000 | 0.751 ms | 0.750 ms | 45.41 KB |
| **EricksonLopez** | 10 | 10,000 | **1.501 ms** | **1.505 ms** | 64.23 KB |
| RawSqlKeyset *(no bound)* | 10 | 10,000 | 36.403 ms | 35.730 ms | 26.15 KB |
| RawSqlKeyset | 100 | 1 | 0.842 ms | 0.738 ms | 102.47 KB |
| MrKeyset | 100 | 1 | 0.973 ms | 0.972 ms | 122.09 KB |
| **EricksonLopez** | 100 | 1 | **1.682 ms** | **1.680 ms** | 142.61 KB |
| **EricksonLopez** | 100 | 100 | **1.654 ms** | **1.661 ms** | 142.72 KB |
| **EricksonLopez** | 100 | 10,000 | **1.690 ms** | **1.682 ms** | 142.02 KB |

### Offset Pagination Benchmark (`PageSize = 100`)
| Method | PageNumber | Mean Latency | Median Latency | Allocated |
|---|---:|---:|---:|---:|
| Ardalis | 1 | 1.108 ms | 1.099 ms | 101.34 KB |
| **EricksonLopez** | 1 | **1.196 ms** | **1.216 ms** | 105.66 KB |
| Sieve | 1 | 1.198 ms | 1.173 ms | 109.87 KB |
| RawSqlOffset | 1 | 1.204 ms | 1.180 ms | 102.80 KB |
| XPagedList | 1 | 18.656 ms | 18.541 ms | 112.29 KB |
| **EricksonLopez** | 10,000 | **90.588 ms** | **90.319 ms** | 106.53 KB |
| Ardalis | 10,000 | 91.274 ms | 91.422 ms | 104.44 KB |
| Sieve | 10,000 | 91.438 ms | 90.560 ms | 111.93 KB |
| RawSqlOffset | 10,000 | 91.823 ms | 91.365 ms | 104.08 KB |
| XPagedList | 10,000 | 110.726 ms | 111.050 ms | 113.25 KB |

### Filter Pagination Benchmark (`Name~=Product` + `Price>=100`, `PageSize = 10`, `Page 1`)
| Method | Mean Latency | Median Latency | Allocated |
|---|---:|---:|---:|
| RawSqlOffset | 1.160 ms | 1.179 ms | 31.41 KB |
| Ardalis | 1.164 ms | 1.170 ms | 32.97 KB |
| **EricksonLopez** | **1.216 ms** | **1.217 ms** | 37.28 KB |
| Sieve | 2.223 ms | 2.221 ms | 59.07 KB |

---

## 🥊 7. Head-to-Head: `EricksonLopez` vs. `MR.EntityFrameworkCore.KeysetPagination`
`MRKeysetComparisonBenchmark` (`Age ASC, Id ASC` composite keyset on PostgreSQL 16):

| Method | Mean Latency | Median Latency | StdDev | Allocated | Security Guarantee |
|---|---:|---:|---:|---:|---|
| **🚀 EricksonLopez_Keyset_2Col** | **1.322 ms** | **1.321 ms** | 7.17 μs | 67.22 KB | 🔒 Cryptographically Signed (`M\|v2\|` HMAC-SHA256 + Schema Fingerprint) |
| 🛡️ MR_Keyset_2Col | 0.936 ms | 0.937 ms | 10.04 μs | 64.60 KB | 🔓 Unsecured (Plain In-Memory Key Object Reference) |

> **Engineering Takeaway**: `EricksonLopez` provides opaque URL-safe cursor serialization, HMAC-SHA256 tamper protection, constant-time signature checks (`CryptographicOperations.FixedTimeEquals`), and schema drift fingerprinting for only ~0.38 ms and ~2.6 KB overhead over raw key-object comparison.
