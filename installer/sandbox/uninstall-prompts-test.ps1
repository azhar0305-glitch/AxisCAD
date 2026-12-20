<#
.SYNOPSIS
  Runs INSIDE Windows Sandbox (started by scripts/sandbox-test.ps1 -Test UninstallPrompts). Tests the interactive
  uninstall questions of installer/AxisCAD.iss with the real dialogs:
    A. Enter at both questions -> the default is No, preferences and recovery/log folders are both kept.
    B. Yes to preferences, No to recovery -> only %APPDATA%\AxisCAD is removed.
    C. No to preferences, Yes to recovery -> only %LOCALAPPDATA%\AxisCAD is removed.
  Each run installs silently, starts and closes AxisCAD (so both folders exist), then runs the uninstaller without
  silent switches and answers its dialogs through UI Automation. A drawing in Documents must survive every run.
  Input goes only to windows inside the sandbox. Results: C:\Kit\out\uninstall-prompts.log, last line RESULT.
#>
$ErrorActionPreference = 'Stop'
$kit = 'C:\Kit'
$out = Join-Path $kit 'out'
$logPath = Join-Path $out 'uninstall-prompts.log'
$localLog = Join-Path $env:TEMP 'uninstall-prompts.log'
$failures = 0
function Write-LogLine([string]$t) {
    $line = "{0:HH:mm:ss} {1}" -f (Get-Date), $t
    Add-Content -Path $localLog -Value $line -Encoding utf8
    for ($i = 0; $i -lt 20; $i++) {
        try { Add-Content -Path $logPath -Value $line -Encoding utf8 -ErrorAction Stop; return } catch { Start-Sleep -Milliseconds 250 }
    }
}
function Step([string]$t) { Write-LogLine "STEP  $t" }
function Check([bool]$ok, [string]$t) { Write-LogLine $(if ($ok) { "PASS  $t" } else { "FAIL  $t" }); if (-not $ok) { $script:failures++ } }

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class SbNative { [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l); }
'@
$AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]
$CT = [System.Windows.Automation.ControlType]
$TrueCond = [System.Windows.Automation.Condition]::TrueCondition

$setup = Get-ChildItem "$kit\release" -Filter 'AxisCAD-*-win-x64-setup.exe' | Select-Object -First 1
$app = Join-Path $env:LOCALAPPDATA 'Programs\AxisCAD'
$prefsDir = Join-Path $env:APPDATA 'AxisCAD'
$dataDir = Join-Path $env:LOCALAPPDATA 'AxisCAD'

function Get-DialogText($w) {
    # Names of the window and every element in it: classic message boxes expose their text as Text elements, task
    # dialogs as other element types, so all names are collected.
    (@($w.Current.Name) + @($w.FindAll($TS::Descendants, $TrueCond) | ForEach-Object { $_.Current.Name }) |
        Where-Object { $_ }) -join ' | '
}
function Write-WindowDump {
    # Diagnostics when an expected dialog does not appear (everything here is inside the disposable sandbox).
    foreach ($w in @($AE::RootElement.FindAll($TS::Children, $TrueCond))) {
        try {
            $c = $w.Current
            $pn = try { (Get-Process -Id $c.ProcessId).ProcessName } catch { '?' }
            $text = Get-DialogText $w
            Write-LogLine ("INFO  window '{0}' class {1} process {2}: {3}" -f $c.Name, $c.ClassName, $pn, $(if ($text.Length -gt 300) { $text.Substring(0, 300) } else { $text }))
        } catch { }
    }
    Write-LogLine ("INFO  uninstall processes: " + ((Get-Process | Where-Object { $_.ProcessName -match 'unins|_iu|\.tmp' } | ForEach-Object { $_.ProcessName }) -join ', '))
}
function Wait-Dialog([string]$pattern, [int]$seconds = 60) {
    # A top-level window (or one owned by it) whose text matches; uninstaller message boxes are plain Win32 dialogs.
    $end = (Get-Date).AddSeconds($seconds)
    do {
        foreach ($w in @($AE::RootElement.FindAll($TS::Children, $TrueCond))) {
            foreach ($cand in @($w) + @($w.FindAll($TS::Children, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Window))))) {
                try { $text = Get-DialogText $cand } catch { continue }
                if ($text -match $pattern) { return @{ Window = $cand; Text = $text } }
            }
        }
        Start-Sleep -Milliseconds 300
    } while ((Get-Date) -lt $end)
    Write-WindowDump
    throw "No dialog matching '$pattern' within $seconds s."
}
function Invoke-Button($w, [string]$name) {
    # Match by name and click whatever element supports Invoke (dialog styles expose their buttons differently).
    $all = @($w.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name))))
    foreach ($e in $all) {
        $pattern = $null
        if ($e.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) { $pattern.Invoke(); return }
    }
    # Classic Win32 buttons can appear as a Pane without Invoke: send BM_CLICK to the button's own window.
    foreach ($e in $all) {
        $h = $e.Current.NativeWindowHandle
        if ($h -ne 0 -and $e.Current.ClassName -eq 'Button') { [void][SbNative]::PostMessage([IntPtr]$h, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero); return }
    }
    $types = ($all | ForEach-Object { $_.Current.ControlType.ProgrammaticName + '/' + $_.Current.ClassName }) -join ', '
    throw "No clickable element named '$name' (found: $types)."
}
function Get-FocusedButton($w) {
    $f = $AE::FocusedElement
    if ($f -and $f.Current.ProcessId -eq $w.Current.ProcessId) { $f.Current.Name } else { '<none>' }
}
function Press-Enter($w) {
    [void][SbNative]::SetForegroundWindow([IntPtr]$w.Current.NativeWindowHandle); Start-Sleep -Milliseconds 400
    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
}

function Install-AndUse([string]$label) {
    Step "$label - silent install, start and close AxisCAD so its data folders exist"
    $p = Start-Process $setup.FullName -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait -PassThru
    Check ($p.ExitCode -eq 0) "setup exit code 0 (got $($p.ExitCode))"
    $proc = Start-Process "$app\AxisCAD.exe" -PassThru
    $end = (Get-Date).AddSeconds(60)
    while ($proc.MainWindowHandle -eq 0 -and (Get-Date) -lt $end) { Start-Sleep -Milliseconds 500; $proc.Refresh() }
    Start-Sleep -Seconds 3
    [void]$proc.CloseMainWindow()
    Check ($proc.WaitForExit(20000)) 'AxisCAD started and exited normally'
    Check (Test-Path "$prefsDir\Preferences.json") "preferences folder exists ($prefsDir)"
    Check (Test-Path $dataDir) "recovery/log folder exists ($dataDir)"
}

# One interactive uninstall. $prefsAnswer / $dataAnswer: 'Enter' (accept the default), 'Yes' or 'No'.
function Uninstall-Interactive([string]$label, [string]$prefsAnswer, [string]$dataAnswer) {
    Step "$label - interactive uninstall: preferences '$prefsAnswer', recovery/logs '$dataAnswer'"
    Start-Process "$app\unins000.exe"   # no silent switches: the real questions are shown
    $confirm = Wait-Dialog 'completely remove'
    Write-LogLine "INFO  confirmation: $($confirm.Text)"
    Invoke-Button $confirm.Window 'Yes'

    foreach ($q in @(@{ Pattern = 'preferences'; Folder = $prefsDir; Answer = $prefsAnswer },
                     @{ Pattern = 'recovery copies'; Folder = $dataDir; Answer = $dataAnswer })) {
        $d = Wait-Dialog ("Also remove.*" + $q.Pattern) 120
        Write-LogLine "INFO  question: $($d.Text)"
        Check ($d.Text -like "*$($q.Folder)*") "question names the folder $($q.Folder)"
        Check ($d.Text -match 'drawings are not stored there') 'question says drawings are not affected'
        if ($q.Answer -eq 'Enter') {
            Start-Sleep -Milliseconds 500
            $focused = Get-FocusedButton $d.Window
            Check ($focused -eq 'No') "default button is No (focused: $focused)"
            Press-Enter $d.Window
        } else {
            Invoke-Button $d.Window $q.Answer
        }
    }

    $done = Wait-Dialog 'successfully removed' 120
    Write-LogLine "INFO  final: $($done.Text)"
    Invoke-Button $done.Window 'OK'
    $end = (Get-Date).AddSeconds(30)
    while ((Test-Path "$app\AxisCAD.exe") -and (Get-Date) -lt $end) { Start-Sleep -Milliseconds 500 }
    Check (-not (Test-Path "$app\AxisCAD.exe")) 'program files removed'
    Check (-not (Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall' | Where-Object { $_.PSChildName -like '*99F2AFC2*' })) 'no longer listed in Apps'

    $prefsKept = Test-Path $prefsDir
    $dataKept = Test-Path $dataDir
    $wantPrefs = $prefsAnswer -ne 'Yes'
    $wantData = $dataAnswer -ne 'Yes'
    Check ($prefsKept -eq $wantPrefs) "preferences folder $(if ($wantPrefs) { 'kept' } else { 'removed' }) (exists: $prefsKept)"
    Check ($dataKept -eq $wantData) "recovery/log folder $(if ($wantData) { 'kept' } else { 'removed' }) (exists: $dataKept)"
    Check ((Test-Path $drawing) -and (Get-FileHash $drawing).Hash -eq $drawingHash) 'drawing in Documents kept, unchanged'
}

try {
    Start-Transcript -Path (Join-Path $out 'uninstall-transcript.txt') | Out-Null
    Write-LogLine "Uninstall prompt test $(Get-Date -Format s) on $([Environment]::OSVersion.VersionString); installer $($setup.Name)"
    $expected = (Get-Content "$kit\release\SHA256SUMS.txt" | Where-Object { $_ -match [regex]::Escape($setup.Name) }) -split '\s+' | Select-Object -First 1
    Check ((Get-FileHash $setup.FullName -Algorithm SHA256).Hash.ToLowerInvariant() -eq $expected) "hash of $($setup.Name)"

    $docs = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'AxisCAD uninstall test'
    New-Item -ItemType Directory -Force $docs | Out-Null
    $drawing = Join-Path $docs 'keep-me.axcad'

    Install-AndUse 'A'
    Copy-Item "$app\Samples\two-bedroom-plan.axcad" $drawing
    $drawingHash = (Get-FileHash $drawing).Hash
    Uninstall-Interactive 'A' 'Enter' 'Enter'

    Install-AndUse 'B'
    Uninstall-Interactive 'B' 'Yes' 'No'

    Install-AndUse 'C'
    Uninstall-Interactive 'C' 'No' 'Yes'
}
catch {
    Write-LogLine "ERROR $($_.Exception.Message) (line $($_.InvocationInfo.ScriptLineNumber))"; $failures++
}
finally {
    Write-LogLine $(if ($failures -eq 0) { 'RESULT PASS' } else { "RESULT FAIL ($failures)" })
    try { Stop-Transcript | Out-Null } catch { }
    try { Copy-Item $localLog (Join-Path $out 'uninstall-prompts.full.log') -Force } catch { }
}
