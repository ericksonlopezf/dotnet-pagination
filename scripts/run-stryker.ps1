# Copyright (c) Erickson Lopez. MIT License.
[CmdletBinding()]
param (
    [string]$Package = "All",
    [ValidateSet("Basic", "Standard", "Advanced")]
    [string]$MutationLevel = "Standard",
    [string]$OutputRoot = "StrykerOutput"
)

$ErrorActionPreference = "Stop"

$packages = [ordered]@{
    "Core"                = @{ config = "stryker-config.json"; output = "core"; testDir = "tests/EricksonLopez.Pagination.Tests" }
    "Abstractions"        = @{ config = "stryker-abstractions-config.json"; output = "abstractions"; testDir = "tests/EricksonLopez.Pagination.Abstractions.Tests" }
    "Analyzers"           = @{ config = "stryker-analyzers-config.json"; output = "analyzers"; testDir = "tests/EricksonLopez.Pagination.Analyzers.Tests" }
    "SourceGenerators"    = @{ config = "stryker-sourcegen-config.json"; output = "sourcegen"; testDir = "tests/EricksonLopez.Pagination.SourceGenerators.Tests" }
    "AspNetCore"          = @{ config = "stryker-aspnetcore-config.json"; output = "aspnetcore"; testDir = "tests/EricksonLopez.Pagination.AspNetCore.Tests" }
    "Blazor"              = @{ config = "stryker-blazor-config.json"; output = "blazor"; testDir = "tests/EricksonLopez.Pagination.Blazor.Tests" }
    "Cosmos"              = @{ config = "stryker-cosmos-config.json"; output = "cosmos"; testDir = "tests/EricksonLopez.Pagination.Cosmos.Tests" }
    "Dapper"              = @{ config = "stryker-dapper-config.json"; output = "dapper"; testDir = "tests/EricksonLopez.Pagination.Dapper.Tests" }
    "Elasticsearch"       = @{ config = "stryker-elasticsearch-config.json"; output = "elasticsearch"; testDir = "tests/EricksonLopez.Pagination.Elasticsearch.Tests" }
    "EntityFrameworkCore" = @{ config = "stryker-efcore-config.json"; output = "efcore"; testDir = "tests/EricksonLopez.Pagination.EntityFrameworkCore.Tests" }
    "Grpc"                = @{ config = "stryker-grpc-config.json"; output = "grpc"; testDir = "tests/EricksonLopez.Pagination.Grpc.Tests" }
    "LinqToDB"            = @{ config = "stryker-linqtodb-config.json"; output = "linqtodb"; testDir = "tests/EricksonLopez.Pagination.LinqToDB.Tests" }
    "MongoDB"             = @{ config = "stryker-mongodb-config.json"; output = "mongodb"; testDir = "tests/EricksonLopez.Pagination.MongoDB.Tests" }
    "OpenApi"             = @{ config = "stryker-openapi-config.json"; output = "openapi"; testDir = "tests/EricksonLopez.Pagination.OpenApi.Tests" }
    "Redis"               = @{ config = "stryker-redis-config.json"; output = "redis"; testDir = "tests/EricksonLopez.Pagination.Redis.Tests" }
    "Relay"               = @{ config = "stryker-relay-config.json"; output = "relay"; testDir = "tests/EricksonLopez.Pagination.Relay.Tests" }
    "Result"              = @{ config = "stryker-result-config.json"; output = "result"; testDir = "tests/EricksonLopez.Pagination.Result.Tests" }
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
Set-Location $repoRoot

$targets = @()
if ($Package -eq "All") {
    $targets = $packages.Keys
} elseif ($packages.Contains($Package)) {
    $targets = @($Package)
} else {
    Write-Error "Unknown package '$Package'. Available options: $($packages.Keys -join ', '), All"
    exit 1
}

dotnet tool restore 2>$null
$useLocalTool = ($LASTEXITCODE -eq 0)

$prevStrykerRun = $env:STRYKER_MUTATION_RUN
$env:STRYKER_MUTATION_RUN = "true"
$failed = $false

try {
    foreach ($t in $targets) {
        $entry = $packages[$t]
        $cfgPath = Join-Path $repoRoot $entry.config
        $testDir = Join-Path $repoRoot $entry.testDir
        $localCfg = Join-Path $testDir "stryker-config.json"
        $effectiveCfg = if (Test-Path $localCfg) { "stryker-config.json" } else { $cfgPath }
        $outDir = Join-Path $repoRoot (Join-Path $OutputRoot $entry.output)
        if (-not (Test-Path $cfgPath)) {
            Write-Warning "Missing Stryker config '$($entry.config)'. Skipping $t."
            continue
        }
        Write-Host "`n[RUN] Executing Stryker for $t ($($entry.config))..." -ForegroundColor Yellow
        Push-Location $testDir
        try {
            if ($useLocalTool) {
                dotnet tool run dotnet-stryker --config-file $effectiveCfg --mutation-level $MutationLevel --output $outDir
            } else {
                dotnet stryker --config-file $effectiveCfg --mutation-level $MutationLevel --output $outDir
            }
            $strykerExit = $LASTEXITCODE
        } finally {
            Pop-Location
        }
        if ($strykerExit -ne 0) {
            Write-Host "[FAIL] Stryker failed for $t" -ForegroundColor Red
            $failed = $true
        } else {
            Write-Host "[OK] Stryker passed for $t" -ForegroundColor Green
        }
        if (Test-Path "scripts/record-stryker-result.js") {
            node scripts/record-stryker-result.js $outDir $t $cfgPath
        }
    }
} finally {
    if ($null -eq $prevStrykerRun) {
        Remove-Item Env:STRYKER_MUTATION_RUN -ErrorAction SilentlyContinue
    } else {
        $env:STRYKER_MUTATION_RUN = $prevStrykerRun
    }
}

if ($failed) {
    exit 1
}
exit 0
