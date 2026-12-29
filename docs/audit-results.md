# Audit Results — v3.0.0 Baseline

## 1. Repository Classification

* **Type Detected**: Multi-Package .NET Library Ecosystem (NuGet).
* **Scope**: `17` packable `.csproj` packages (`<IsPackable>true</IsPackable>`) orchestrated via `EricksonLopez.Pagination.slnx`.
* **Runtime**: Targets pure `net10.0` LTS across all 15 runtime library assemblies (and `netstandard2.0` exclusively for `Analyzers` and `SourceGenerators`).

---

## 2. Artifact Inventory (Verified for v3.0.0)

### Build & Governance Artifacts
| Artifact | Status | Details |
|---|---|---|
| `EricksonLopez.Pagination.slnx` | Present | Primary ecosystem solution |
| 17 source `.csproj` files | Present | All packable (`VersionPrefix=3.0.0`) |
| `Directory.Build.props` | Present | Central analyzers, Strong Naming (`EricksonLopez.snk`), SBOM (`GenerateSBOM=true`), `EnablePackageValidation=true`, `PackageValidationBaselineVersion=2.0.0`, `NoWarn` regex stripping `NU1901`–`NU1904` |
| `Directory.Packages.props` | Present | Central Package Management (`ManagePackageVersionsCentrally=true`, `CentralPackageTransitivePinningEnabled=true`) |
| `global.json` | Present | Pins .NET SDK toolchain with `rollForward` policy |
| `NuGet.config` | Present | `PackageSourceMapping` configured |
| `.editorconfig` & `tests/.editorconfig` | Present | Enforces `CS1591`, `CS0618`, `CS0619`, `IDE1006`, `CA1707`, `CA1852`, `CA1305`, `xUnit1051`; test-scoped `IDE1006` override per ADR-0038 |
| `dotnet-tools.json` | Present | Registers `dotnet-stryker` `v5.2.0` |
| 17 `stryker-*-config.json` files | Present | One profile per packable assembly (`High 100% / Low 98% / Break 95%`, `concurrency: 2`, `*ConfigureAwait*` only) |
| `.runsettings` | Present | Coverlet coverage exclusions |

### CI/CD Artifacts (`.github/`)
| Artifact | Trigger / Purpose |
|---|---|
| `.github/workflows/ci.yml` | Master CI orchestrator (`push`, `pull_request` on `main`/`develop`) |
| `.github/workflows/dotnet-build-test.yml` | Reusable build, test, Coverlet coverage, SonarCloud & Codecov upload |
| `.github/workflows/aot-smoke-test.yml` | Linux Native AOT publish & execution of `EricksonLopez.Pagination.AotSmokeTest` |
| `.github/workflows/repo-compliance.yml` | Executes `scripts/verify-compliance.ps1` |
| `.github/workflows/benchmark-regression-gate.yml` | PR latency (`<= 5%`) & zero-alloc regression gate via `scripts/verify-benchmark-gate.ps1` |
| `.github/workflows/nightly.yml` | Daily (`02:00 UTC`) compliance, tests, benchmark gate, & mutation matrix |
| `.github/workflows/mutation-testing.yml` | 17-package Stryker.NET matrix + `mutation-testing/stryker` status gate |
| `.github/workflows/release-please.yml` | Release Please automation (tracks `.release-please-manifest.json`, triggers `publish.yml`) |
| `.github/workflows/publish.yml` | Deferred mutation gate (`verify-mutation-gate.js`), `dotnet pack` (17 packages + `.snupkg`), Sigstore provenance, NuGet OIDC push, GitHub Release |
| `.github/CODEOWNERS`, `dependabot.yml`, Templates | `@ericksonlopezf` ownership, weekly NuGet & monthly Actions Dependabot |

---

## 3. Source Packages Matrix (Verified from `.csproj` files)

| Package | Target Frameworks | AOT / Trim Declarations | Direct `src/` Dependencies |
|---|---|---|---|
| `EricksonLopez.Pagination.Abstractions` | `net10.0` | `IsAotCompatible=true` | None (Pure Contracts, including `ICursorEncoder` & `DecodeAsync`) |
| `EricksonLopez.Pagination` | `net10.0` | `IsAotCompatible=true` | `Abstractions` |
| `EricksonLopez.Pagination.EntityFrameworkCore` | `net10.0` | Not AOT (`Expression.Compile` in dynamic `FilterExpression`), `EnableTrimAnalyzer` | `Core`, `Abstractions` |
| `EricksonLopez.Pagination.AspNetCore` | `net10.0` | `IsAotCompatible=true` | `Core`, `Abstractions` |
| `EricksonLopez.Pagination.Dapper` | `net10.0` | `EnableTrimAnalyzer` | `Core`, `Abstractions` |
| `EricksonLopez.Pagination.MongoDB` | `net10.0` | `IsAotCompatible=false` (driver) | `Core`, `Abstractions` |
| `EricksonLopez.Pagination.Cosmos` | `net10.0` | `IsAotCompatible=false` (SDK) | `Core`, `Abstractions` |
| `EricksonLopez.Pagination.Elasticsearch` | `net10.0` | `IsAotCompatible=false` (client) | `Core`, `Abstractions` |
| `EricksonLopez.Pagination.LinqToDB` | `net10.0` | `IsAotCompatible=false` (LINQ expressions) | `Core`, `Abstractions` |
| `EricksonLopez.Pagination.Redis` | `net10.0` | `IsAotCompatible=true` | `Abstractions` |
| `EricksonLopez.Pagination.Relay` | `net10.0` | `IsAotCompatible=true` | `Abstractions` |
| `EricksonLopez.Pagination.Blazor` | `net10.0` | `IsAotCompatible=true` | `Abstractions` |
| `EricksonLopez.Pagination.Grpc` | `net10.0` | `IsAotCompatible=true` | `Abstractions` |
| `EricksonLopez.Pagination.OpenApi` | `net10.0` | `IsAotCompatible=false` (uses `Swashbuckle.AspNetCore` 10.x + `Microsoft.AspNetCore.OpenApi` 10.x) | `Abstractions` |
| `EricksonLopez.Pagination.Result` | `net10.0` | `IsAotCompatible=true`, `IsTrimmable=true` | `Abstractions` (+ `EricksonLopez.Result`) |
| `EricksonLopez.Pagination.Analyzers` | `netstandard2.0` | N/A (Roslyn Analyzer) | None (compile-time only) |
| `EricksonLopez.Pagination.SourceGenerators` | `netstandard2.0` | N/A (Incremental Generator) | None (compile-time only) |

---

## 4. Security & Supply Chain Verification (v3.0.0)

* **Fail-Closed Cursor Security**: `HmacCursorEncoder` (binary frame `0x03`, HMAC-SHA256, `CryptographicOperations.FixedTimeEquals`) is the default encoder in `AddPagination()`. Production environments fail closed with `InvalidOperationException` at startup if `DevelopmentDefault` is left active unless `AllowDevelopmentDefaultInProduction = true`.
* **No Legacy Downgrade by Default**: `PaginationCoreOptions.AcceptLegacyCursors` defaults to `false` in `v3.0.0`, and is unconditionally rejected under `WithTenant(...)`.
* **Mutual Exclusion & Strict Input Validation**: `CursorPaginationParameters` enforces mutual exclusion between `First`/`After` and `Last`/`Before`; `PaginationAspNetCoreOptions.ClampPageSizeToMax` defaults to `false` (HTTP 400 ProblemDetails by default); `CursorSqlBuilder.From` and `SortParameters.ValidateColumnName` enforce strict identifier syntax and bounds.
* **Keyless Publishing & Standard 2A Signing**: `publish.yml` verifies `EricksonLopez.snk` in the repository root (`PublicSign=false`, `PublicKeyToken=f3a287785b2818a1`), authenticates to NuGet.org via OIDC (`NuGet/login`), attaches Sigstore build provenance (`actions/attest-build-provenance`), and packs all 17 `.nupkg` + `.snupkg` artifacts.

---

## 5. Deep v3.0.0 Remediation Summary

* Eliminated CVE / NuGet warning suppressions (`NU1901`–`NU1904`) across source, test, sample, and benchmark projects (`Directory.Build.props`, `Benchmarks.csproj`, `DemoApp.Api.csproj`).
* Replaced `Expression.Constant` cursor inlining with `KeysetCursorValueBox<TValue>` field access in EF Core and LinqToDB (superseding ADR-0018) to prevent query plan cache bloat and SQL injection risk.
* Relocated `ICursorEncoder` (with virtual default interface method `DecodeAsync`) into `EricksonLopez.Pagination.Abstractions`, decoupling `Relay`, `OpenApi`, `Grpc`, and `Blazor` from `Core`.
* Enforced script-injection hardening (`env:` indirection), explicit minimal `permissions:`, valid script CLI flags across all 9 GitHub Actions workflows, and narrowed `.sonarcloud.properties` + CI exclusions strictly to test/sample/benchmark/generated paths.
* Verified `samples/DemoApp/DemoApp.slnx` and both benchmark suites (`tests/EricksonLopez.Pagination.Benchmarks` and `benchmarks/src/EricksonLopez.Pagination.Benchmarks.slnx`) build cleanly (`0` errors, `0` warnings) and execute against v3.0.0.
* Verified full multi-TFM suite (`7,430 / 7,430` passed across `50` runs, `0` failed, `0` skipped), consolidated XPlat coverage (`99.74%` lines, `97.65%` branches), and `linux-x64` Docker Native AOT publish & binary execution (`0` `IL*` warnings, exit `0`).

---

## 6. Stryker.NET 17-Package Mutation Verification (`v3.0.0`, Zero Suppressions)

All 17 packages were verified with `dotnet-stryker v5.2.0` (`High 100% / Low >= 98% / Break >= 95%`, `--target-framework net10.0`) after purging all legacy `// Stryker disable` suppressions: **`17 / 17`** pass `Break >= 95%` (`ExitCode 0`, aggregate **`96.75%`**: `7,937` Killed, `69` Timeout, `250` Survived, `19` NoCoverage, `0` Errors):

| Package | Score | Status (`>= 95%`) | Killed | Timeout | Survived | NoCov |
|---|---:|---|---:|---:|---:|---:|
| `EricksonLopez.Pagination.Blazor` | `100.00%` | PASS | 21 | 0 | 0 | 0 |
| `EricksonLopez.Pagination.Result` | `100.00%` | PASS | 18 | 0 | 0 | 0 |
| `EricksonLopez.Pagination.Relay` | `100.00%` | PASS | 70 | 0 | 0 | 0 |
| `EricksonLopez.Pagination.Redis` | `99.08%` | PASS | 108 | 0 | 1 | 0 |
| `EricksonLopez.Pagination.Abstractions` | `98.63%` | PASS | 423 | 8 | 6 | 0 |
| `EricksonLopez.Pagination.Grpc` | `98.60%` | PASS | 141 | 0 | 2 | 0 |
| `EricksonLopez.Pagination.OpenApi` | `98.48%` | PASS | 195 | 0 | 3 | 0 |
| `EricksonLopez.Pagination.SourceGenerators` | `98.36%` | PASS | 1,136 | 2 | 17 | 2 |
| `EricksonLopez.Pagination.Dapper` | `97.48%` | PASS | 1,053 | 30 | 28 | 0 |
| `EricksonLopez.Pagination.Cosmos` | `97.04%` | PASS | 128 | 3 | 4 | 0 |
| `EricksonLopez.Pagination.MongoDB` | `96.96%` | PASS | 669 | 0 | 20 | 1 |
| `EricksonLopez.Pagination.Elasticsearch` | `96.64%` | PASS | 230 | 0 | 6 | 2 |
| `EricksonLopez.Pagination.AspNetCore` | `95.89%` | PASS | 512 | 1 | 21 | 1 |
| `EricksonLopez.Pagination.Analyzers` | `95.74%` | PASS | 493 | 2 | 16 | 6 |
| `EricksonLopez.Pagination.EntityFrameworkCore` | `95.70%` | PASS | 1,131 | 5 | 48 | 3 |
| `EricksonLopez.Pagination` (Core) | `95.28%` | PASS | 1,017 | 13 | 50 | 1 |
| `EricksonLopez.Pagination.LinqToDB` | `95.06%` | PASS | 592 | 5 | 28 | 3 |
