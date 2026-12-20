<#
.SYNOPSIS
  Restore, build and test the AxisCAD solution (same steps as CI).
.PARAMETER Configuration
  Debug (default) or Release.
.PARAMETER Locked
  Use locked-mode restore (fails if packages.lock.json files are out of date).
#>
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [switch]$Locked
)
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')

# No telemetry from developer tooling (runtime app has none by design).
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

function Invoke-Step([string]$Name, [scriptblock]$Body) {
    Write-Host "==> $Name" -ForegroundColor Cyan
    & $Body
    if ($LASTEXITCODE -ne 0) { throw "$Name failed with exit code $LASTEXITCODE." }
}

Invoke-Step 'dotnet --info (SDK)' { dotnet --version }
if ($Locked) {
    Invoke-Step 'restore (locked)' { dotnet restore AxisCAD.sln --locked-mode }
} else {
    Invoke-Step 'restore' { dotnet restore AxisCAD.sln }
}
Invoke-Step 'build' { dotnet build AxisCAD.sln -c $Configuration --no-restore }
Invoke-Step 'test' { dotnet test AxisCAD.sln -c $Configuration --no-build }
Write-Host 'All steps succeeded.' -ForegroundColor Green
