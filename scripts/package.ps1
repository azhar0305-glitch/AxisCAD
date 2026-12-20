<#
.SYNOPSIS
  Release packaging: clean self-contained publish (scripts/publish.ps1), the per-user Inno Setup installer and a
  zip of the same files, then SHA256SUMS.txt. Both packages are unsigned (D-034).
  Requires Inno Setup 6 (ISCC.exe); pass -Iscc if it is not in a standard location.
  Refuses to run with uncommitted changes (modified or untracked files): the product version names the current
  commit, so packages built from other code would carry a wrong stamp. -AllowUncommitted builds anyway, for trials only.
.OUTPUTS
  artifacts/release/AxisCAD-<version>-win-x64-setup.exe, AxisCAD-<version>-win-x64.zip, SHA256SUMS.txt
#>
param(
    [string]$Iscc = '',
    [switch]$SkipSmoke,
    [switch]$AllowUncommitted
)
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$root = (Get-Location).Path

# The version stamp (+commit) must describe the packaged code.
$changes = @(git status --porcelain --untracked-files=all)
if ($LASTEXITCODE -ne 0) { throw 'git status failed; cannot confirm that the packages match a commit.' }
if ($changes.Count -gt 0) {
    $list = ($changes | Select-Object -First 20) -join [Environment]::NewLine
    if (-not $AllowUncommitted) {
        throw "Uncommitted changes ($($changes.Count)); commit them first, so the version stamp names the packaged code:$([Environment]::NewLine)$list"
    }
    Write-Warning "Building with $($changes.Count) uncommitted change(s) (-AllowUncommitted): the version stamp does NOT match the packaged code. Do not release these packages."
}

[xml]$props = Get-Content Directory.Build.props -Raw
$version = @($props.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
if (-not $version) { throw 'No <Version> in Directory.Build.props.' }
$numeric = ($version -split '[-+]')[0] + '.0'
Write-Host "AxisCAD $version ($numeric)"

$publish = Join-Path $root 'artifacts/publish/win-x64'
$release = Join-Path $root 'artifacts/release'
& (Join-Path $PSScriptRoot 'publish.ps1') -Output $publish -SkipSmoke:$SkipSmoke
if (Test-Path $release) { Remove-Item $release -Recurse -Force }
New-Item -ItemType Directory $release | Out-Null

# Installer.
if (-not $Iscc) {
    $Iscc = @((Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
              (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
              (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')) | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $Iscc) { throw 'Inno Setup 6 (ISCC.exe) not found; install it or pass -Iscc.' }
& $Iscc /Q "/DAppVersion=$version" "/DAppNumericVersion=$numeric" "/DPublishDir=$publish" "/DOutputDir=$release" (Join-Path $root 'installer/AxisCAD.iss')
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed with exit code $LASTEXITCODE." }

# Zip with a fixed entry order and timestamps, so the same files always give the same archive.
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zipPath = Join-Path $release "AxisCAD-$version-win-x64.zip"
$stamp = [DateTimeOffset]::new(2026, 12, 17, 0, 0, 0, [TimeSpan]::Zero)
$files = Get-ChildItem $publish -Recurse -File | Sort-Object { $_.FullName.Substring($publish.Length + 1).Replace('\', '/') } -Culture ([Globalization.CultureInfo]::InvariantCulture) -CaseSensitive
$stream = [IO.File]::Create($zipPath)
try {
    $zip = New-Object IO.Compression.ZipArchive($stream, [IO.Compression.ZipArchiveMode]::Create)
    foreach ($f in $files) {
        $name = 'AxisCAD/' + $f.FullName.Substring($publish.Length + 1).Replace('\', '/')
        $entry = $zip.CreateEntry($name, [IO.Compression.CompressionLevel]::Optimal)
        $entry.LastWriteTime = $stamp
        $out = $entry.Open(); $in = [IO.File]::OpenRead($f.FullName)
        try { $in.CopyTo($out) } finally { $in.Dispose(); $out.Dispose() }
    }
    $zip.Dispose()
}
finally { $stream.Dispose() }

$sums = Get-ChildItem $release -File | Where-Object Name -ne 'SHA256SUMS.txt' | Sort-Object Name | ForEach-Object {
    '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name
}
[IO.File]::WriteAllText((Join-Path $release 'SHA256SUMS.txt'), (($sums -join "`n") + "`n"))
Get-ChildItem $release | Select-Object Name, Length | Format-Table -AutoSize
Get-Content (Join-Path $release 'SHA256SUMS.txt')
Write-Host 'Signing status: UNSIGNED (no code-signing certificate).'
