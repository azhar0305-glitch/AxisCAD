<#
.SYNOPSIS
  Runs the UI scenario and the accessibility audit at real Windows display scales (UI-02, U-01).
.DESCRIPTION
  CHANGES THE USER'S DISPLAY SCALING while it runs: only run it with their permission.
  - Changes the scale of the single active display through the display-configuration API that the Settings app
    uses. With more than one active display it stops without changing anything.
  - Each scale is checked from a fresh process (system DPI) and in AxisCAD's own window, as the audit reports it.
  - The original scale is always restored in `finally`, also after a failure or Ctrl+C.
  - -Probe only reports the current, minimum and maximum scale and changes nothing.
#>
param(
    [string]$Scales = '100,150,200', # comma-separated: powershell -File passes it as one string
    [string]$OutDir = (Join-Path $PSScriptRoot '..\smoke-output\display-scale'),
    [switch]$Probe,
    # Scripts to run at each scale: names in this folder, or full paths (each gets -OutDir).
    [string]$Checks = 'a11y-audit.ps1,ui-scenario.ps1'
)
$ErrorActionPreference = 'Stop'
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class DisplayScale {
    [StructLayout(LayoutKind.Sequential)] public struct LUID { public uint Low; public int High; }
    [StructLayout(LayoutKind.Sequential)] public struct Header { public int Type; public uint Size; public LUID Adapter; public uint Id; }
    [StructLayout(LayoutKind.Sequential)] public struct GetDpi { public Header H; public int Min; public int Cur; public int Max; }
    [StructLayout(LayoutKind.Sequential)] public struct SetDpi { public Header H; public int Rel; }
    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, IntPtr pathArray, ref uint modes, IntPtr modeArray, IntPtr topology);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref GetDpi info);
    [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(ref SetDpi info);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern uint GetDpiForSystem();
    const uint OnlyActivePaths = 2;
    const int PathSize = 72, ModeSize = 64; // DISPLAYCONFIG_PATH_INFO, DISPLAYCONFIG_MODE_INFO

    // Adapter and source id of every active path; the source info sits at the start of each path record.
    public static Header[] ActiveSources() {
        uint np, nm;
        int r = GetDisplayConfigBufferSizes(OnlyActivePaths, out np, out nm);
        if (r != 0) throw new InvalidOperationException("GetDisplayConfigBufferSizes failed: " + r);
        IntPtr p = Marshal.AllocHGlobal((int)(np * PathSize)), m = Marshal.AllocHGlobal((int)(nm * ModeSize));
        try {
            r = QueryDisplayConfig(OnlyActivePaths, ref np, p, ref nm, m, IntPtr.Zero);
            if (r != 0) throw new InvalidOperationException("QueryDisplayConfig failed: " + r);
            var result = new Header[np];
            for (int i = 0; i < np; i++) {
                IntPtr at = p + i * PathSize;
                result[i].Adapter.Low = (uint)Marshal.ReadInt32(at, 0);
                result[i].Adapter.High = Marshal.ReadInt32(at, 4);
                result[i].Id = (uint)Marshal.ReadInt32(at, 8);
            }
            return result;
        } finally { Marshal.FreeHGlobal(p); Marshal.FreeHGlobal(m); }
    }

    // Scale steps relative to the display's recommended scale: minimum, current, maximum.
    public static int[] Get(Header source) {
        var info = new GetDpi();
        info.H = source; info.H.Type = -3; info.H.Size = (uint)Marshal.SizeOf(typeof(GetDpi));
        int r = DisplayConfigGetDeviceInfo(ref info);
        if (r != 0) throw new InvalidOperationException("Reading the display scale failed: " + r);
        return new[] { info.Min, info.Cur, info.Max };
    }

    public static void Set(Header source, int rel) {
        var info = new SetDpi();
        info.H = source; info.H.Type = -4; info.H.Size = (uint)Marshal.SizeOf(typeof(SetDpi)); info.Rel = rel;
        int r = DisplayConfigSetDeviceInfo(ref info);
        if (r != 0) throw new InvalidOperationException("Setting the display scale failed: " + r);
    }
}
'@
# The scale steps Windows offers, in order; relative values count steps from the recommended scale.
$Steps = @(100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500)

function Get-FreshSystemScale {
    # A new DPI-aware process sees the system DPI as it is now (this process keeps the one it started with).
    $code = 'Add-Type -Name N -Namespace W -MemberDefinition ''[DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); [DllImport("user32.dll")] public static extern uint GetDpiForSystem();''; [void][W.N]::SetProcessDPIAware(); [W.N]::GetDpiForSystem()'
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($code)) # quotes survive only when encoded
    $dpi = [int](& powershell -NoProfile -EncodedCommand $encoded)
    [int][Math]::Round($dpi * 100 / 96)
}

$sources = [DisplayScale]::ActiveSources()
if ($sources.Count -ne 1) { throw "$($sources.Count) active displays; this check changes only a single display and has changed nothing." }
$source = $sources[0]
$min, $cur, $max = [DisplayScale]::Get($source)
$startScale = Get-FreshSystemScale
$startIndex = [Array]::IndexOf($Steps, $startScale)
if ($startIndex -lt 0) { throw "Current scale $startScale % is not a standard step; nothing changed." }
$recommended = $startIndex - $cur
$offered = @($Steps | Where-Object { $i = [Array]::IndexOf($Steps, $_); ($i - $recommended) -ge $min -and ($i - $recommended) -le $max })
Write-Host "Current scale $startScale % (step $cur from recommended $($Steps[$recommended]) %); Windows offers: $($offered -join ', ') %"
if ($Probe) { return }

$scaleList = @($Scales -split ',' | ForEach-Object { [int]$_.Trim() })
New-Item -ItemType Directory -Force $OutDir | Out-Null
$summary = New-Object System.Collections.Generic.List[string]
try {
    foreach ($scale in $scaleList) {
        if ($offered -notcontains $scale) { $summary.Add("SKIP  $scale %: Windows does not offer it for this display"); continue }
        [DisplayScale]::Set($source, [Array]::IndexOf($Steps, $scale) - $recommended)
        Start-Sleep -Seconds 10 # Windows re-lays out the desktop and may hold the foreground meanwhile
        $seen = Get-FreshSystemScale
        if ($seen -ne $scale) { $summary.Add("FAIL  $scale %: a new process sees $seen %"); continue }
        $dir = Join-Path $OutDir "$scale"
        foreach ($script in @($Checks -split ',' | ForEach-Object { $_.Trim() })) {
            $run = @{ Name = [IO.Path]::GetFileNameWithoutExtension($script); Script = $(if ([IO.Path]::IsPathRooted($script)) { $script } else { Join-Path $PSScriptRoot $script }) }
            $log = Join-Path $dir "$($run.Name).log"
            New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null
            & powershell -NoProfile -ExecutionPolicy Bypass -File $run.Script -OutDir (Join-Path $dir $run.Name) *> $log
            $result = (Select-String -Path $log -Pattern '^RESULT' | Select-Object -Last 1).Line
            $fails = @(Select-String -Path $log -Pattern '^FAIL').Count
            $summary.Add("$scale %  $($run.Name): $(if ($result) { $result } else { 'no RESULT line (aborted)' }); $fails failed checks")
        }
        $audit = Join-Path $dir 'a11y-audit.log'
        if (Test-Path $audit) { $summary.Add("$scale %  AxisCAD window: $((Select-String -Path $audit -Pattern 'window DPI scale' | Select-Object -First 1).Line)") }
    }
}
finally {
    [DisplayScale]::Set($source, $cur)
    Start-Sleep -Seconds 4
    $summary.Add("Restored: a new process sees $(Get-FreshSystemScale) % (expected $startScale %)")
    $summary | ForEach-Object { Write-Host $_ }
    $summary | Set-Content -Encoding utf8 (Join-Path $OutDir 'summary.txt')
}
