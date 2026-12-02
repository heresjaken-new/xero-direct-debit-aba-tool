<#
.SYNOPSIS
  Runs the tests and publishes DirectDebitTool.exe as a single self-contained file.

.EXAMPLE
  .\build.ps1                      # publishes to .\publish
  .\build.ps1 -OutputDir ..        # publishes next to this src folder (e.g. your app folder)
  .\build.ps1 -SkipTests
#>
param(
    [string]$OutputDir = (Join-Path $PSScriptRoot 'publish'),
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

if (-not $SkipTests) {
    Write-Host 'Running tests...' -ForegroundColor Cyan
    dotnet test --project DirectDebitTool.Tests
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed - not publishing.' }
}

$staging = Join-Path $PSScriptRoot 'publish\.staging'
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }

Write-Host 'Publishing...' -ForegroundColor Cyan
dotnet publish DirectDebitTool.App -c Release -o $staging --nologo
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }

New-Item -ItemType Directory -Force $OutputDir | Out-Null
$exe = Join-Path $staging 'DirectDebitTool.exe'
$target = Join-Path (Resolve-Path $OutputDir) 'DirectDebitTool.exe'
try {
    Copy-Item $exe $target -Force
} catch {
    throw "Couldn't replace $target. Close the app if it's running and try again."
}
Remove-Item $staging -Recurse -Force

$size = [math]::Round((Get-Item $target).Length / 1MB, 1)
Write-Host "Done: $target ($size MB)" -ForegroundColor Green
