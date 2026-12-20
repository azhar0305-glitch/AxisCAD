<#
.SYNOPSIS
  Windows runtime smoke test: launches the built AxisCAD.exe, waits for its main window,
  captures a screenshot as evidence, then closes the process it started.
  The app runs with a private, temporary preferences file and recovery folder, so the user's own settings, recent list
  and recovery files are never read or changed; the test fails if they change while it runs.
.PARAMETER ExePath
  Path to AxisCAD.exe. Defaults to the Debug build output.
.PARAMETER OutDir
  Folder for screenshot/log evidence (ignored by git).
.PARAMETER Arguments
  Extra command-line arguments for AxisCAD, after the private preferences and recovery folder.
#>
param(
    [string]$ExePath = (Join-Path $PSScriptRoot '..\src\AxisCAD.Desktop\bin\Debug\net10.0-windows10.0.19041.0\AxisCAD.exe'),
    [string]$OutDir = (Join-Path $PSScriptRoot '..\smoke-output'),
    [int]$TimeoutSeconds = 30,
    [string[]]$Arguments = @()
)
$ErrorActionPreference = 'Stop'

if (-not (Test-Path $ExePath)) { throw "Executable not found: $ExePath. Build first." }
New-Item -ItemType Directory -Force $OutDir | Out-Null

Add-Type -AssemblyName System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class SmokeNative {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
}
'@
[void][SmokeNative]::SetProcessDPIAware()

# The user's own files, recorded so the test can show it left them alone.
$userPrefs = Join-Path $env:APPDATA 'AxisCAD\Preferences.json'
$userRecovery = Join-Path $env:LOCALAPPDATA 'AxisCAD\Recovery'
function Get-UserState {
    $prefs = if (Test-Path $userPrefs) { (Get-FileHash $userPrefs -Algorithm SHA256).Hash } else { '<none>' }
    $recovery = if (Test-Path $userRecovery) {
        (@(Get-ChildItem $userRecovery -Recurse -Force | ForEach-Object { '{0}|{1}|{2:o}' -f $_.FullName, $_.Length, $_.LastWriteTimeUtc }) +
            ('{0:o}' -f (Get-Item $userRecovery).LastWriteTimeUtc)) -join ';'
    } else { '<none>' }
    "$prefs#$recovery"
}
$userBefore = Get-UserState

$profileDir = Join-Path ([System.IO.Path]::GetTempPath()) ('axiscad-smoke-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $profileDir | Out-Null
$appArgs = @("--preferences=`"$(Join-Path $profileDir 'Preferences.json')`"", "--recovery-dir=`"$(Join-Path $profileDir 'Recovery')`"") + $Arguments

$started = Get-Date
$proc = Start-Process -FilePath $ExePath -ArgumentList $appArgs -PassThru
$result = $null
try {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 250
        $proc.Refresh()
        if ($proc.HasExited) { throw "AxisCAD exited early with code $($proc.ExitCode)." }
        if ($proc.MainWindowHandle -ne [IntPtr]::Zero -and $proc.MainWindowTitle) { break }
    }
    if ($proc.MainWindowHandle -eq [IntPtr]::Zero) { throw "Main window did not appear within $TimeoutSeconds s." }
    $startupMs = [int]((Get-Date) - $started).TotalMilliseconds

    Start-Sleep -Seconds 2   # allow first render
    $proc.Refresh()
    if ($proc.HasExited) { throw "AxisCAD exited after showing its window (code $($proc.ExitCode))." }

    $rect = New-Object SmokeNative+RECT
    [void][SmokeNative]::GetWindowRect($proc.MainWindowHandle, [ref]$rect)
    $w = $rect.Right - $rect.Left; $h = $rect.Bottom - $rect.Top
    $bmp = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $hdc = $g.GetHdc()
    # PW_RENDERFULLCONTENT (2) captures DirectX/WPF content even when partially covered.
    $ok = [SmokeNative]::PrintWindow($proc.MainWindowHandle, $hdc, 2)
    $g.ReleaseHdc($hdc); $g.Dispose()
    $shot = Join-Path $OutDir ("smoke-{0:yyyyMMdd-HHmmss}.png" -f (Get-Date))
    $bmp.Save($shot, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()

    $result = [pscustomobject]@{
        Result        = 'PASS'
        Title         = $proc.MainWindowTitle
        StartupMs     = $startupMs
        WindowPixels  = "${w}x${h}"
        PrintWindowOk = $ok
        Screenshot    = (Resolve-Path $shot).Path
        WorkingSetMB  = [math]::Round($proc.WorkingSet64 / 1MB, 1)
    }
}
finally {
    if (-not $proc.HasExited) {
        [void]$proc.CloseMainWindow()
        if (-not $proc.WaitForExit(5000)) { Stop-Process -Id $proc.Id -Force }
    }
    Remove-Item -Recurse -Force $profileDir -ErrorAction SilentlyContinue
}

# Checked after the app has closed, because preferences are written on close.
$untouched = (Get-UserState) -eq $userBefore
$result | Add-Member -NotePropertyName UserFilesUntouched -NotePropertyValue $untouched
$result
if (-not $untouched) { throw "The user's preferences or recovery folder changed during the smoke test." }
