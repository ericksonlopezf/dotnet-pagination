# Copyright (c) Erickson Lopez. MIT License.
<#
.SYNOPSIS
    Detects which packages are affected by a Git diff (e.g. Pull Request vs main).
.DESCRIPTION
    Analyzes changed files between a base commit and head commit across all 17 EricksonLopez.Pagination packages.
#>

[CmdletBinding()]
param (
    [string]$BaseRef = "origin/main",
    [string]$HeadRef = "HEAD",
    [switch]$RunAll,
    [string]$RunAllMode = "false"
)

$ErrorActionPreference = "Stop"

$shouldRunAll = $RunAll.IsPresent -or ($RunAllMode -eq "true" -or $RunAllMode -eq "True" -or $RunAllMode -eq "1" -or $RunAllMode -eq "all")

$packageMap = [ordered]@{
    "Abstractions" = @{
        patterns = @("src/EricksonLopez.Pagination.Abstractions/", "tests/EricksonLopez.Pagination.Abstractions.Tests/")
        config = "stryker-abstractions-config.json"
        outputDir = "StrykerOutput/abstractions"
        artifact = "stryker-report-abstractions"
    }
    "Core" = @{
        patterns = @("src/EricksonLopez.Pagination/", "tests/EricksonLopez.Pagination.Tests/")
        config = "stryker-config.json"
        outputDir = "StrykerOutput/core"
        artifact = "stryker-report-core"
    }
    "Analyzers" = @{
        patterns = @("src/EricksonLopez.Pagination.Analyzers/", "tests/EricksonLopez.Pagination.Analyzers.Tests/")
        config = "stryker-analyzers-config.json"
        outputDir = "StrykerOutput/analyzers"
        artifact = "stryker-report-analyzers"
    }
    "SourceGenerators" = @{
        patterns = @("src/EricksonLopez.Pagination.SourceGenerators/", "tests/EricksonLopez.Pagination.SourceGenerators.Tests/")
        config = "stryker-sourcegen-config.json"
        outputDir = "StrykerOutput/sourcegen"
        artifact = "stryker-report-sourcegen"
    }
    "AspNetCore" = @{
        patterns = @("src/EricksonLopez.Pagination.AspNetCore/", "tests/EricksonLopez.Pagination.AspNetCore.Tests/")
        config = "stryker-aspnetcore-config.json"
        outputDir = "StrykerOutput/aspnetcore"
        artifact = "stryker-report-aspnetcore"
    }
    "Blazor" = @{
        patterns = @("src/EricksonLopez.Pagination.Blazor/", "tests/EricksonLopez.Pagination.Blazor.Tests/")
        config = "stryker-blazor-config.json"
        outputDir = "StrykerOutput/blazor"
        artifact = "stryker-report-blazor"
    }
    "Cosmos" = @{
        patterns = @("src/EricksonLopez.Pagination.Cosmos/", "tests/EricksonLopez.Pagination.Cosmos.Tests/")
        config = "stryker-cosmos-config.json"
        outputDir = "StrykerOutput/cosmos"
        artifact = "stryker-report-cosmos"
    }
    "Dapper" = @{
        patterns = @("src/EricksonLopez.Pagination.Dapper/", "tests/EricksonLopez.Pagination.Dapper.Tests/")
        config = "stryker-dapper-config.json"
        outputDir = "StrykerOutput/dapper"
        artifact = "stryker-report-dapper"
    }
    "Elasticsearch" = @{
        patterns = @("src/EricksonLopez.Pagination.Elasticsearch/", "tests/EricksonLopez.Pagination.Elasticsearch.Tests/")
        config = "stryker-elasticsearch-config.json"
        outputDir = "StrykerOutput/elasticsearch"
        artifact = "stryker-report-elasticsearch"
    }
    "EntityFrameworkCore" = @{
        patterns = @("src/EricksonLopez.Pagination.EntityFrameworkCore/", "tests/EricksonLopez.Pagination.EntityFrameworkCore.Tests/")
        config = "stryker-efcore-config.json"
        outputDir = "StrykerOutput/efcore"
        artifact = "stryker-report-efcore"
    }
    "Grpc" = @{
        patterns = @("src/EricksonLopez.Pagination.Grpc/", "tests/EricksonLopez.Pagination.Grpc.Tests/")
        config = "stryker-grpc-config.json"
        outputDir = "StrykerOutput/grpc"
        artifact = "stryker-report-grpc"
    }
    "LinqToDB" = @{
        patterns = @("src/EricksonLopez.Pagination.LinqToDB/", "tests/EricksonLopez.Pagination.LinqToDB.Tests/")
        config = "stryker-linqtodb-config.json"
        outputDir = "StrykerOutput/linqtodb"
        artifact = "stryker-report-linqtodb"
    }
    "MongoDB" = @{
        patterns = @("src/EricksonLopez.Pagination.MongoDB/", "tests/EricksonLopez.Pagination.MongoDB.Tests/")
        config = "stryker-mongodb-config.json"
        outputDir = "StrykerOutput/mongodb"
        artifact = "stryker-report-mongodb"
    }
    "OpenApi" = @{
        patterns = @("src/EricksonLopez.Pagination.OpenApi/", "tests/EricksonLopez.Pagination.OpenApi.Tests/")
        config = "stryker-openapi-config.json"
        outputDir = "StrykerOutput/openapi"
        artifact = "stryker-report-openapi"
    }
    "Redis" = @{
        patterns = @("src/EricksonLopez.Pagination.Redis/", "tests/EricksonLopez.Pagination.Redis.Tests/")
        config = "stryker-redis-config.json"
        outputDir = "StrykerOutput/redis"
        artifact = "stryker-report-redis"
    }
    "Relay" = @{
        patterns = @("src/EricksonLopez.Pagination.Relay/", "tests/EricksonLopez.Pagination.Relay.Tests/")
        config = "stryker-relay-config.json"
        outputDir = "StrykerOutput/relay"
        artifact = "stryker-report-relay"
    }
    "Result" = @{
        patterns = @("src/EricksonLopez.Pagination.Result/", "tests/EricksonLopez.Pagination.Result.Tests/")
        config = "stryker-result-config.json"
        outputDir = "StrykerOutput/result"
        artifact = "stryker-report-result"
    }
}

$globalTriggers = @("Directory.Build.props", "Directory.Packages.props", "EricksonLopez.Pagination.slnx", ".editorconfig")

$hasCodeChanges = $false
$allAffected = $false
$affectedPackages = [System.Collections.Generic.HashSet[string]]::new()

if ($shouldRunAll) {
    Write-Host "Forced RunAll mode enabled: running Stryker across all $($packageMap.Count) packages." -ForegroundColor Cyan
    $hasCodeChanges = $true
    $allAffected = $true
    foreach ($pkg in $packageMap.Keys) {
        [void]$affectedPackages.Add($pkg)
    }
} else {
    $changedFiles = @()
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = "Continue"

    try {
        $rawOutput = git diff --name-only "$BaseRef...$HeadRef" 2>&1
        $changedFiles = @($rawOutput | Where-Object { $_ -is [string] -and $_ -notmatch '^(warning:|fatal:)' -and $_.Trim() -ne "" })

        if ($LASTEXITCODE -ne 0 -or $changedFiles.Count -eq 0) {
            $rawOutput2 = git diff --name-only "$BaseRef" "$HeadRef" 2>&1
            $changedFiles = @($rawOutput2 | Where-Object { $_ -is [string] -and $_ -notmatch '^(warning:|fatal:)' -and $_.Trim() -ne "" })
        }
    } catch {
        $changedFiles = @()
    }

    if ($changedFiles.Count -eq 0) {
        try {
            $rawOutput3 = git diff --name-only HEAD 2>&1
            $changedFiles = @($rawOutput3 | Where-Object { $_ -is [string] -and $_ -notmatch '^(warning:|fatal:)' -and $_.Trim() -ne "" })
        } catch {
            $changedFiles = @()
        }
    }
    $ErrorActionPreference = $prevEap

    Write-Host "Evaluating $(($changedFiles | Measure-Object).Count) changed file(s)..." -ForegroundColor Cyan

    foreach ($file in $changedFiles) {
        $norm = $file.Replace("\", "/")

        foreach ($gt in $globalTriggers) {
            if ($norm -eq $gt) {
                $hasCodeChanges = $true
                $allAffected = $true
                Write-Host "  Trigger: Global file modified -> $norm" -ForegroundColor Yellow
            }
        }

        foreach ($pkg in $packageMap.Keys) {
            foreach ($pat in $packageMap[$pkg].patterns) {
                if ($norm.StartsWith($pat)) {
                    $hasCodeChanges = $true
                    [void]$affectedPackages.Add($pkg)
                    Write-Host "  Trigger: $pkg affected by -> $norm" -ForegroundColor Green
                    if ($pkg -eq "Abstractions" -or $pkg -eq "Core") {
                        $allAffected = $true
                    }
                }
            }
        }
    }

    if ($allAffected) {
        foreach ($pkg in $packageMap.Keys) {
            [void]$affectedPackages.Add($pkg)
        }
    }
}

$matrixInclude = @()
foreach ($pkg in $packageMap.Keys) {
    if ($affectedPackages.Contains($pkg)) {
        $info = $packageMap[$pkg]
        $matrixInclude += [ordered]@{
            name = $pkg
            config = $info.config
            "test-dir" = $info.patterns[1].TrimEnd('/')
            "output-dir" = $info.outputDir
            "artifact-name" = $info.artifact
        }
    }
}

if ($matrixInclude.Count -eq 0) {
    $matrixJson = "[]"
} elseif ($matrixInclude.Count -eq 1) {
    $singleJson = $matrixInclude[0] | ConvertTo-Json -Compress
    $matrixJson = "[$singleJson]"
} else {
    $matrixJson = $matrixInclude | ConvertTo-Json -Compress
}

Write-Host "`nSummary:" -ForegroundColor Cyan
Write-Host "  Has code changes        : $hasCodeChanges"
Write-Host "  Affected packages count : $($affectedPackages.Count)"
Write-Host "  Matrix JSON             : $matrixJson"

if ($env:GITHUB_OUTPUT) {
    $hasChangesStr = if ($hasCodeChanges) { "true" } else { "false" }
    $hasPkgsStr = if ($affectedPackages.Count -gt 0) { "true" } else { "false" }

    "has_code_changes=$hasChangesStr" | Out-File -FilePath $env:GITHUB_OUTPUT -Append -Encoding utf8
    "has_affected_packages=$hasPkgsStr" | Out-File -FilePath $env:GITHUB_OUTPUT -Append -Encoding utf8
    "affected_count=$($affectedPackages.Count)" | Out-File -FilePath $env:GITHUB_OUTPUT -Append -Encoding utf8
    "matrix=$matrixJson" | Out-File -FilePath $env:GITHUB_OUTPUT -Append -Encoding utf8
}
