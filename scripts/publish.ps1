<#
.SYNOPSIS
  Self-contained win-x64 publish (no trimming, no single-file; see docs/DECISIONS.md D-007) into a clean folder,
  plus the release documents (notices, licence texts, changelog, user guide, sample drawings), followed by a launch
  smoke test of the published executable.
#>
param(
    [string]$Output = 'artifacts/publish/win-x64',
    [switch]$SkipSmoke
)
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

# A clean folder, so no file from an earlier build ends up in the package.
if (Test-Path $Output) { Remove-Item $Output -Recurse -Force }

dotnet restore AxisCAD.sln --locked-mode
if ($LASTEXITCODE -ne 0) { throw "locked restore failed with exit code $LASTEXITCODE (lock files out of date?)." }
dotnet publish src/AxisCAD.Desktop/AxisCAD.Desktop.csproj -c Release -r win-x64 --self-contained true -o $Output -p:ContinuousIntegrationBuild=true
if ($LASTEXITCODE -ne 0) { throw "publish failed with exit code $LASTEXITCODE." }

$native = Join-Path $Output 'libSkiaSharp.dll'
if (-not (Test-Path $native)) { throw "Native Skia library missing from publish output: $native" }

# Release documents next to the executable.
Copy-Item LICENSE, PRIVACY.md, THIRD_PARTY_NOTICES.md, CHANGELOG.md $Output
Copy-Item docs/USER_GUIDE.md (Join-Path $Output 'USER_GUIDE.md')
New-Item -ItemType Directory -Force (Join-Path $Output 'licenses'), (Join-Path $Output 'Samples') | Out-Null
Copy-Item licenses/* (Join-Path $Output 'licenses')
Copy-Item fixtures/two-bedroom-plan.axcad, fixtures/subdivision-30x20m.axcad (Join-Path $Output 'Samples')

if (-not $SkipSmoke) {
    & (Join-Path $PSScriptRoot 'smoke.ps1') -ExePath (Join-Path $Output 'AxisCAD.exe')
}
