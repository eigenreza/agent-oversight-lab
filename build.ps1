<#
.SYNOPSIS
    Builds the solution, runs the tests and draws the figures from the committed results.

.DESCRIPTION
    Mirrors what the CI workflow does, on a Windows machine:
      1. dotnet restore and build, with warnings treated as errors
      2. dotnet test (unit and integration tests; no model is needed)
      3. python analysis/figures.py, when results/summary.json exists

    Running the experiment itself (which calls a model) is a separate step; see docs/experiment.md.

.PARAMETER SkipTests
    Build and analyze without running the tests.

.PARAMETER SkipAnalysis
    Build and test without running the Python analysis.
#>
[CmdletBinding()]
param(
    [switch]$SkipTests,
    [switch]$SkipAnalysis
)

$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

Write-Host "Restoring and building..." -ForegroundColor Cyan
dotnet restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
dotnet build --no-restore --configuration Release -p:ContinuousIntegrationBuild=true
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if (-not $SkipTests) {
    Write-Host "Running tests..." -ForegroundColor Cyan
    dotnet test --no-build --configuration Release
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

if (-not $SkipAnalysis) {
    if (Test-Path "results/summary.json") {
        Write-Host "Drawing figures from results/summary.json..." -ForegroundColor Cyan
        python -m pip install --quiet -r analysis/requirements.txt
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
        python analysis/figures.py
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
    else {
        Write-Host "results/summary.json does not exist; run the harness's summarize command first." -ForegroundColor Yellow
    }
}

Write-Host "Done." -ForegroundColor Green
