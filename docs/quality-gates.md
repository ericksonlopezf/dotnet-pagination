# Quality Gates & Static Analysis

This repository enforces strict code quality through a combination of static analysis, code coverage, and mutation testing.

---

## 1. Analyzers & Static Analysis

Central quality configuration in `Directory.Build.props` enforces compiler warnings as errors across all builds:
- `EnforceCodeStyleInBuild`: `true`
- `AnalysisLevel`: `10.0-recommended`
- `TreatWarningsAsErrors`: `true`

### Configured Analyzers

1. **Microsoft.CodeAnalysis.NetAnalyzers** (v10.0.401):
   - Included globally across all non-test projects via `Directory.Build.props`.
   - Pinned centrally via `Directory.Packages.props`.

2. **SonarAnalyzer.CSharp** (v10.34.0.3385):
   - Enforces SonarQube best practices natively in the build pipeline.
   - Pinned centrally via `Directory.Packages.props`.

3. **Custom Roslyn Diagnostics** (`EricksonLopez.Pagination.SourceGenerators` & `EricksonLopez.Pagination.Analyzers`):
   - `PAG001` (`Error`, `SourceGenerators`): Unsupported cursor key type in `CursorDecoderGenerator` (lacks `IParsable` or `Parse`/`TryParse`).
   - `PAG002` (`Warning`, `Analyzers`): Warns when offset pagination (`ToPagedListAsync`) is invoked on an unsorted `IQueryable<T>`.
   - `PAG003` (`Warning`, `Analyzers`): Warns when `OrderBy` is used immediately prior to `ToCursorPagedListAsync` (cursor pagination manages its own keyset ordering).
   - `PAG004` (`Warning`, `Analyzers`): Warns when `OrderBy` is called before `Keyset()` (generates duplicate SQL `ORDER BY` clauses).
   - `PAG005` (`Info`, `Analyzers`): Recommends installing `EricksonLopez.Pagination.SourceGenerators` for reflection-free, Native AOT-safe cursor decoding.
   - `PAG006` (`Warning`, `Analyzers`): Warns on calls to `ToCursorPagedListAsync` unless an explicit secure `EricksonLopez.Pagination.Abstractions.ICursorEncoder` argument is passed (verifying `HmacCursorEncoder` is configured in DI).
   - `PAG007` (`Warning`, `Analyzers`): Warns when a `KeysetBuilder<T>` fluent chain exceeds 5 column registrations.
   - `PAG008` (`Warning`, `Analyzers`): Warns when `Base64CursorEncoder` or `HmacCursorEncoder.DevelopmentDefault` is instantiated or referenced directly, recommending `HmacCursorEncoder` with a secret key for tamper resistance (ADR-0031).

---

## 2. Warning Suppressions

All warning suppressions are declared centrally in `Directory.Build.props` with documented rationale:

### Global NuGet Audit Policy (Zero-CVE Invariant)
- NuGet vulnerability warnings (`NU1901`–`NU1904`) are **never** suppressed anywhere in `Directory.Build.props` or project files; `Directory.Build.props` actively strips any inherited `NU1901`–`NU1904` suppressions via MSBuild regex.

### Non-Test Projects Only
| Warning | Rationale |
|---|---|
| `CA1014` | `CLSCompliantAttribute` — library targets C# / modern .NET exclusively. |
| `CA1716` | Identifiers should not match VB.NET keywords (`Next`, `Error`, etc.) — irrelevant for C#-first API contracts. |
| `CA1000` | Static members on generic types — intentionally used in factory/builder APIs (`PagedList<T>.WithCount`, `KeysetBuilder<T>`). |
| Additional scoped style rules | Explicitly scoped non-test rules (`CA1032`, `CA1510`, `CA1307`, `CA1805`, `CA1019`, `CA1848`, `CA1865`, `CA1846`, `CA1310`, `CA1068`, `CA1822`, `CA1834`, `CA1861`, `CA1062`, `CA2007`, `CA1308`, `CA1031`). |

### Test Projects Only
Test projects suppress additional rules in `Directory.Build.props` (`IsTestProject == true`) that do not apply to unit or integration test suites:
- `CS1591`: Missing XML documentation comments (not required for test methods).
- `CA2007`: Consider calling `ConfigureAwait` on awaited tasks (not required in xUnit test runners).
- `IDE1006` / `CA1707`: Identifiers should not contain underscores (standard Osherove naming convention: `Method_Scenario_Result`).
- `xUnit1000`, `xUnit1030`: xUnit-specific analyzer nuances in parameterized tests.

---

## 3. Code Coverage & Testing Stack

* **Collection Engine**: **Coverlet** (`coverlet.collector`) collects cross-platform code coverage during `dotnet test`.
* **CI Integration**: The `dotnet-build-test.yml` workflow collects dual formats (`opencover` and `cobertura`) and uploads reports to **Codecov** via `codecov/codecov-action@v5` (`v5.5.5`).
* **Test Framework**: **xUnit** (`xunit` + `xunit.runner.visualstudio`).
* **Assertion Engine**: **AwesomeAssertions** fluent assertions.
* **Property-Based Testing**: **FsCheck.Xunit** for invariant testing across cursor encoders, token serialization, and filter AST parsing.
* **Mocking & Fixtures**: **NSubstitute**, **AutoFixture**, **AutoFixture.AutoNSubstitute**, and **Bogus**.
* **Integration Testing**: **Testcontainers** (MsSql, PostgreSql, MongoDb) for verifying real database dialect behavior.

### Coverage Exclusions

Configured centrally via `Directory.Build.props` and `.runsettings`:
- **Excluded Namespaces / Classes**:
  - `[*]__OptionValidationGeneratedAttributes`
  - `[*]__OptionValidationStaticInstances`
  - `[*]System.Text.RegularExpressions.Generated*`
  - `[*]EricksonLopez.Pagination.AspNetCore.PaginationJsonSerializerContext*`
  - `[*]EricksonLopez.Pagination.Grpc.*Message`
  - `[*]EricksonLopez.Pagination.Grpc.PaginationReflection`
- **Excluded Attributes**: `GeneratedCodeAttribute`, `CompilerGeneratedAttribute`, `ExcludeFromCodeCoverageAttribute`, `DebuggerNonUserCodeAttribute`.
- **Excluded File Patterns**: `**/*.g.cs`, `**/*.Designer.cs`, `**/obj/**/*.cs`, `**/Microsoft.CodeAnalysis.CodeGen/**/*.cs`.

---

## 4. Mutation Testing

Solution mutation testing is powered by **Stryker.NET** (`v5.0.0`) across **all 17 ecosystem packages** using dedicated `stryker-*-config.json` profiles (`stryker-config.json` for Core + 16 package configs):

* **Target Projects**: All 17 packable projects in `src/` (governed by `.github/workflows/mutation-testing.yml`).
* **Thresholds**: `high: 100`, `low: 98`, `break: 95`.
* **Concurrency**: `2` parallel workers.
* **Reporters**: `html`, `json`, `cleartext`, `progress`.
* **Ignored Methods**: `*ConfigureAwait*` (zero guard/exception/zero-memory suppressions).
* **Mutation Targets**:
  - Included: `**/*.cs`
  - Excluded: `!bin/**`, `!obj/**`, `!**/*.g.cs`, `!**/*.AssemblyInfo.cs`

### Quality Gate Thresholds
| Level | Score Threshold | Meaning & Enforcement |
|---|---|---|
| **High** | **100%** | Target quality score (✅ High). |
| **Low** | **98%** | Acceptable production score (🟡 Low). |
| **Break** | **95%** | Hard quality gate (❌ Break). Runs on `main` fail if score < 95.0%. |

### Deferred Release Gate
To prevent multi-hour release delays:
1. Stryker runs asynchronously on `main` merges and weekly cron schedules via `mutation-testing.yml`.
2. Commit status `mutation-testing/stryker` is posted on the commit SHA.
3. During release (`publish.yml`), `scripts/verify-mutation-gate.js` validates that the latest valid run on `main` satisfies the ≥95.0% gate before publishing packages to NuGet.org.
