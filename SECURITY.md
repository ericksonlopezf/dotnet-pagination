# Security Policy

## Supported Versions

| Version | Supported | Notes |
|---------|-----------|-------|
| `3.0.x` | ✅ Supported | Current production release baseline (`VersionPrefix=3.0.0`) |
| `2.0.x` | ⚠️ Security Only | Previous major version; critical security patches only |
| `1.0.x` | ❌ End of Life | Superseded by `2.0.0` and `3.0.0` |
| `main` (HEAD) | ✅ Active | Active development branch; security patches applied directly |
| `< 1.0.0` | ❌ End of Life | Pre-release code baselines superseded by `1.0.0` |

> **Release Baseline**: Version `3.0.0` establishes the current fail-closed public API and security baseline. Versioning is automated by [Release Please](https://github.com/googleapis/release-please) based on Conventional Commits and git tags (format: `v*.*.*`). Security patches are backported or released as patch updates on `main`.

## Reporting a Vulnerability

**Please do not report security vulnerabilities through public GitHub issues.**

Instead, use one of the following channels:
1. **GitHub Private Security Advisory** (preferred): Navigate to [Security → Advisories](https://github.com/ericksonlopezf/dotnet-pagination/security/advisories) and create a new draft advisory.
2. **Direct Security Email**: Send details directly to [ericksonlopezf@gmail.com](mailto:ericksonlopezf@gmail.com).

We will acknowledge receipt within **48 hours** and provide regular updates. For critical vulnerabilities, we aim to release a patch within **48 hours** of confirmation.

## Known Security Boundaries

- **HMAC Signing by Default (Fail-Closed in Production)**: `AddPagination()` registers `HmacCursorEncoder` by default. If `HmacCursorEncoder.DevelopmentDefault` remains configured when running in a Production host environment, startup fails closed with `InvalidOperationException` unless `AllowDevelopmentDefaultInProduction = true` is explicitly set. For production deployments, configure `HmacCursorEncoder` with a 32+ byte secret key and an explicit `timeToLive` (e.g., `TimeSpan.FromMinutes(30)`).
- **SQL Injection Prevention**: When using `EricksonLopez.Pagination.Dapper`, rely exclusively on parameterized queries or the built-in `CursorSqlBuilder` strict identifier validation (`ValidateTableName`, `ValidateColumnName`) for any dynamic `ORDER BY` or `FROM` clauses. Never interpolate user-provided strings into SQL directly.
- **ReDoS Protection**: `SortParameters.ValidateColumnName` applies an O(1) length pre-check (max 200 chars) and timeout-bounded regex before checking allowlists.
- **Max Page Size Caps**: `PaginationCoreOptions.MaxPageSize` defaults to `1000` (with an upper range cap of `100,000`), and ASP.NET Core rejects oversized requests with HTTP 400 ProblemDetails by default (`ClampPageSizeToMax = false`).
- **Filter Length Caps**: `PaginationCoreOptions.MaxFilterStringLength` defaults to `1000` while `FilterParameters` enforces a hard binding-layer cap of `4096` characters across HTTP and gRPC entry points.

## Supply Chain Security

| Mechanism | Status | Details |
|---|---|---|
| **Strong Name Signing** | ✅ Active | Assemblies are signed with Standard 2A `EricksonLopez.snk` in the repository root (`<SignAssembly>true</SignAssembly>`, `<PublicSign>false</PublicSign>`, `PublicKeyToken=f3a287785b2818a1`), verified in `publish.yml`. |
| **NuGet Trusted Publishing (OIDC)** | ✅ Active | Keyless OIDC publishing configured in `publish.yml` using `NuGet/login@v1`. No static API keys stored in secrets. |
| **Sigstore Provenance Attestation** | ✅ Active | Cryptographic build provenance attestations generated via `actions/attest-build-provenance@v2` for all `.nupkg` artifacts. |
| **SBOM Generation** | ✅ Active | `<GenerateSBOM>true</GenerateSBOM>` is enabled globally in `Directory.Build.props` for all packable projects. |
| **NuGet Audit** | ✅ Active | Scans all direct and transitive dependencies for known vulnerabilities during package restore. |
| **Dependabot** | ✅ Active | Automated dependency updates configured weekly for NuGet and monthly for GitHub Actions (`.github/dependabot.yml`). |
| **Package Validation** | ✅ Active | `<EnablePackageValidation>true</EnablePackageValidation>` with `PackageValidationBaselineVersion=2.0.0` guards against unintended breaking binary changes. |
