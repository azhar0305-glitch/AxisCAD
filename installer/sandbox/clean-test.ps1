<#
.SYNOPSIS
  Runs INSIDE Windows Sandbox (started by scripts/sandbox-test.ps1). U-02 / NFR-06 clean-machine test:
  no .NET SDK, no network; verify the installer hash, per-user silent install, file association, open a sample
  through the association, plot it to PDF, close, silent uninstall that keeps drawings and preferences.
  Input is typed only into AxisCAD inside the sandbox (the sandbox has no other applications of the user).
  Results go to C:\Kit\out\clean-test.log; the last line is RESULT PASS or RESULT FAIL (n).
#>
$ErrorActionPreference = 'Stop'
$kit = 'C:\Kit'
$out = Join-Path $kit 'out'
$logPath = Join-Path $out 'clean-test.log'
$failures = 0
# Every line is written at once, so a run that stops part-way still shows how far it got.
# The host may be reading the shared log at the same moment: keep a full local copy and retry the shared write.
$localLog = Join-Path $env:TEMP 'clean-test.log'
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
$AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]
function Find-ByName($root, [string]$name, [int]$ms = 15000) {
    $c = New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name)
    $end = (Get-Date).AddMilliseconds($ms)
    do { $e = $root.FindFirst($TS::Descendants, $c); if ($e) { return $e }; Start-Sleep -Milliseconds 200 } while ((Get-Date) -lt $end)
    throw "'$name' not found"
}
function Prop($main, [string]$label) {
    $c = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $label)),
        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit)))
    $e = $main.FindFirst($TS::Descendants, $c)
    if ($e) { $e.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } else { '<none>' }
}

try {
    Start-Transcript -Path (Join-Path $out 'transcript.txt') | Out-Null
    Write-LogLine "Clean test $(Get-Date -Format s) on $([Environment]::OSVersion.VersionString), user profile only"

    Step 'Clean environment: no .NET installed, no network'
    $dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue) -or (Test-Path "$env:ProgramFiles\dotnet\dotnet.exe")
    Check (-not $dotnet) 'no dotnet on this machine'
    $online = $true
    try { Invoke-WebRequest 'https://www.microsoft.com' -UseBasicParsing -TimeoutSec 8 | Out-Null } catch { $online = $false }
    Check (-not $online) 'no internet access'

    Step 'Installer hash matches SHA256SUMS.txt'
    $setup = Get-ChildItem "$kit\release" -Filter 'AxisCAD-*-win-x64-setup.exe' | Select-Object -First 1
    $expected = (Get-Content "$kit\release\SHA256SUMS.txt" | Where-Object { $_ -match [regex]::Escape($setup.Name) }) -split '\s+' | Select-Object -First 1
    Check ((Get-FileHash $setup.FullName -Algorithm SHA256).Hash.ToLowerInvariant() -eq $expected) "hash of $($setup.Name)"

    Step 'Silent per-user install with the file association'
    $p = Start-Process $setup.FullName -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/TASKS=associate' -Wait -PassThru
    Check ($p.ExitCode -eq 0) "setup exit code 0 (got $($p.ExitCode))"
    $app = Join-Path $env:LOCALAPPDATA 'Programs\AxisCAD'
    Check (Test-Path "$app\AxisCAD.exe") "installed to $app"
    Check (Test-Path "$app\licenses\ACadSharp-3.8.67-LICENSE.txt") 'licence texts installed'
    Check (Test-Path "$app\Samples\two-bedroom-plan.axcad") 'samples installed'
    Check (Test-Path "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\AxisCAD.lnk") 'Start menu shortcut'
    $cmd = (Get-ItemProperty 'HKCU:\Software\Classes\AxisCAD.Drawing\shell\open\command' -ErrorAction SilentlyContinue).'(default)'
    Check ($cmd -like "*$app\AxisCAD.exe*%1*") "open command registered for the current user ($cmd)"
    $uninstallKey = Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall' | Where-Object { $_.PSChildName -like '*99F2AFC2*' }
    Check ($null -ne $uninstallKey) 'listed in Apps for the current user'
    Check (-not (Get-ChildItem 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall' | Where-Object { $_.PSChildName -like '*99F2AFC2*' })) 'nothing registered machine-wide'

    Step 'Open a sample by double-click (association) and check its content'
    $docs = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'AxisCAD clean test'
    New-Item -ItemType Directory -Force $docs | Out-Null
    $plan = Join-Path $docs 'plan.axcad'
    Copy-Item "$app\Samples\two-bedroom-plan.axcad" $plan
    $planHash = (Get-FileHash $plan).Hash
    Start-Process $plan
    $end = (Get-Date).AddSeconds(60)
    do { Start-Sleep -Milliseconds 500; $proc = Get-Process AxisCAD -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1 } while (-not $proc -and (Get-Date) -lt $end)
    if (-not $proc) { throw 'AxisCAD did not start from the association.' }
    Start-Sleep -Seconds 3
    $main = $AE::FromHandle($proc.MainWindowHandle)
    Check ($main.Current.Name -like 'plan*') "window shows the drawing ($($main.Current.Name))"
    if ((Prop $main 'Objects') -eq '<none>') {
        # The properties panel is hidden by default; PROPERTIES shows it.
        (Find-ByName $main 'Command line').SetFocus(); [System.Windows.Forms.SendKeys]::SendWait('PROPERTIES{ENTER}')
        Start-Sleep -Seconds 1
    }
    Check ((Prop $main 'Objects') -eq '19') "19 objects as in the fixture (got $(Prop $main 'Objects'))"
    Check ((Prop $main 'Units') -eq 'in') "units in (got $(Prop $main 'Units'))"

    Step 'PLOT the drawing to PDF'
    $pdf = Join-Path $docs 'plan.pdf'
    $cmdLine = Find-ByName $main 'Command line'
    $cmdLine.SetFocus(); [System.Windows.Forms.SendKeys]::SendWait('PLOT{ENTER}')
    $plot = Find-ByName $AE::RootElement "Plot $([char]0x2014) Model" 20000
    Start-Sleep -Seconds 2
    (Find-ByName $plot 'Plot').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Find-ByName $AE::RootElement 'Save plot as PDF' 20000
    Start-Sleep -Seconds 1
    [System.Windows.Forms.SendKeys]::SendWait(($pdf -replace '([+^%~(){}\[\]])', '{$1}') + '{ENTER}')
    $end = (Get-Date).AddSeconds(60)
    while (-not (Test-Path $pdf) -and (Get-Date) -lt $end) { Start-Sleep -Milliseconds 500 }
    Start-Sleep -Seconds 1
    Check (Test-Path $pdf) 'PDF written'
    if (Test-Path $pdf) {
        $text = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($pdf))
        Check ($text.StartsWith('%PDF-1.4') -and $text -match '/MediaBox') 'valid PDF with a page box'
        Check (-not ($text -match '/Image|/Font')) 'vector only'
    }

    Step 'Close AxisCAD normally; the drawing is unchanged and preferences were written'
    [void]$proc.CloseMainWindow()
    Check ($proc.WaitForExit(20000)) 'AxisCAD exited'
    Check ((Get-FileHash $plan).Hash -eq $planHash) 'drawing file unchanged'
    Check (Test-Path "$env:APPDATA\AxisCAD\Preferences.json") 'preferences file written'

    Step 'Silent uninstall keeps drawings, PDF and preferences'
    $un = Start-Process "$app\unins000.exe" -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait -PassThru
    $end = (Get-Date).AddSeconds(90)
    while ((Test-Path "$app\AxisCAD.exe") -and (Get-Date) -lt $end) { Start-Sleep -Milliseconds 500 }
    Start-Sleep -Seconds 2
    Check ($un.ExitCode -eq 0) "uninstaller exit code 0 (got $($un.ExitCode))"
    Check (-not (Test-Path "$app\AxisCAD.exe")) 'program files removed'
    Check (-not (Test-Path "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\AxisCAD.lnk")) 'shortcut removed'
    Check (-not (Test-Path 'HKCU:\Software\Classes\AxisCAD.Drawing')) 'association removed'
    Check (-not (Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall' | Where-Object { $_.PSChildName -like '*99F2AFC2*' })) 'no longer listed in Apps'
    Check ((Test-Path $plan) -and (Get-FileHash $plan).Hash -eq $planHash) 'drawing kept, unchanged'
    Check (Test-Path $pdf) 'PDF kept'
    Check (Test-Path "$env:APPDATA\AxisCAD\Preferences.json") 'preferences kept (silent uninstall does not delete them)'
}
catch {
    Write-LogLine "ERROR $($_.Exception.Message) (line $($_.InvocationInfo.ScriptLineNumber))"; $failures++
    if ($_.Exception.Message -match 'Application Control') {
        # Why Windows blocked a file: the guest's Smart App Control state and its latest Code Integrity events.
        try {
            $sac = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\CI\Policy' -ErrorAction Stop).VerifiedAndReputablePolicyState
            Write-LogLine "NOTE  Smart App Control state $sac (0 off, 1 on, 2 evaluation)"
        } catch { Write-LogLine 'NOTE  Smart App Control state not readable' }
        Get-WinEvent -LogName 'Microsoft-Windows-CodeIntegrity/Operational' -MaxEvents 30 -ErrorAction SilentlyContinue |
            Where-Object { $_.LevelDisplayName -ne 'Information' -or $_.Id -in 3033, 3034, 3076, 3077, 3089 } | Select-Object -First 6 |
            ForEach-Object { Write-LogLine ("NOTE  CI event {0}: {1}" -f $_.Id, (($_.Message -split "`n")[0].Trim())) }
    }
}
finally {
    Write-LogLine $(if ($failures -eq 0) { 'RESULT PASS' } else { "RESULT FAIL ($failures)" })
    try { Stop-Transcript | Out-Null } catch { }
    try { Copy-Item $localLog (Join-Path $out 'clean-test.full.log') -Force } catch { }
}
