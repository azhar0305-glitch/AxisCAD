<#
.SYNOPSIS
  U-02 / NFR-06 clean-machine test in Windows Sandbox (a fresh, disposable Windows with no .NET and, here, no
  network). Requires the Windows Sandbox feature and artifacts/release from scripts/package.ps1.
  Writes artifacts/sandbox/AxisCAD-clean-test.wsb, starts it, waits for installer/sandbox/clean-test.ps1 to finish
  inside the sandbox and prints its log. Then closes the sandbox it started (everything in it is discarded), because an
  open sandbox keeps artifacts\release mapped and locked; -KeepOpen leaves it open for inspection.
  -Test UninstallPrompts runs installer/sandbox/uninstall-prompts-test.ps1 instead: three interactive uninstalls that
  answer the data-removal questions (default, Yes/No, No/Yes) through the real dialogs.
#>
param([int]$TimeoutMinutes = 20, [switch]$PrepareOnly, [switch]$KeepOpen,
      [ValidateSet('Clean', 'UninstallPrompts')][string]$Test = 'Clean')
$testScript = @{ Clean = 'clean-test'; UninstallPrompts = 'uninstall-prompts-test' }[$Test]
$testLog = @{ Clean = 'clean-test.log'; UninstallPrompts = 'uninstall-prompts.log' }[$Test]
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$release = Join-Path $root 'artifacts\release'
$scripts = Join-Path $root 'installer\sandbox'
$work = Join-Path $root 'artifacts\sandbox'
$out = Join-Path $work 'out'
if (-not (Get-ChildItem $release -Filter 'AxisCAD-*-setup.exe' -ErrorAction SilentlyContinue)) { throw 'No installer in artifacts\release; run scripts/package.ps1 first.' }
# Empty the folder rather than deleting it: a sandbox VM that is still shutting down can hold the mapped folder itself.
if (Test-Path $out) { Get-ChildItem $out -Force | Remove-Item -Recurse -Force }
New-Item -ItemType Directory -Force $out | Out-Null

$wsb = @"
<Configuration>
  <Networking>Disable</Networking>
  <vGPU>Disable</vGPU>
  <ClipboardRedirection>Disable</ClipboardRedirection>
  <PrinterRedirection>Disable</PrinterRedirection>
  <AudioInput>Disable</AudioInput>
  <VideoInput>Disable</VideoInput>
  <MappedFolders>
    <MappedFolder><HostFolder>$release</HostFolder><SandboxFolder>C:\Kit\release</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$scripts</HostFolder><SandboxFolder>C:\Kit\scripts</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$out</HostFolder><SandboxFolder>C:\Kit\out</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
  </MappedFolders>
  <LogonCommand>
    <Command>cmd.exe /c "echo logon-command-started > C:\Kit\out\logon.txt &amp; powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\Kit\scripts\$testScript.ps1 > C:\Kit\out\console.txt 2>&amp;1"</Command>
  </LogonCommand>
</Configuration>
"@
$wsbPath = Join-Path $work "AxisCAD-$testScript.wsb"
[IO.File]::WriteAllText($wsbPath, $wsb)
Write-Host "Sandbox configuration: $wsbPath"
if ($PrepareOnly) { return }

if (-not (Test-Path "$env:SystemRoot\System32\WindowsSandbox.exe")) { throw 'Windows Sandbox is not enabled (Windows Features: "Windows Sandbox").' }
# Only one sandbox can run at a time; a new window would attach to the running (possibly shutting-down) one.
$wsbCli = Get-Command wsb -ErrorAction SilentlyContinue
$running = if ($wsbCli) { @(wsb list | Where-Object { $_ -match '^[0-9a-f-]{36}$' }) } else { @() }
if ($running.Count -gt 0) { throw "A Windows Sandbox is already running ($($running -join ', ')). Close it (or: wsb stop --id <id>) and run again." }
$before = @(Get-Process -Name WindowsSandboxRemoteSession, WindowsSandboxServer -ErrorAction SilentlyContinue | ForEach-Object Id)
Start-Process $wsbPath
$logPath = Join-Path $out $testLog
$end = (Get-Date).AddMinutes($TimeoutMinutes)
while ((Get-Date) -lt $end) {
    if ((Test-Path $logPath) -and ((Get-Content $logPath -Tail 1) -match ' RESULT ')) { break }
    Start-Sleep -Seconds 5
}
try {
    if (-not (Test-Path $logPath)) { throw "No result after $TimeoutMinutes minutes." }
    Get-Content $logPath
}
finally {
    if (-not $KeepOpen) {
        Start-Sleep -Seconds 10   # the test copies its full log and transcript after the RESULT line
        # Stop the sandbox this run started (none was running before it, checked above). Closing only the window leaves
        # the VM shutting down for minutes, and the next run would attach to it, so stop it through the wsb CLI.
        if ($wsbCli) { wsb list | Where-Object { $_ -match '^[0-9a-f-]{36}$' } | ForEach-Object { wsb stop --id $_ | Out-Null } }
        Get-Process -Name WindowsSandboxRemoteSession, WindowsSandboxServer -ErrorAction SilentlyContinue |
            Where-Object { $before -notcontains $_.Id } | ForEach-Object { Stop-Process -Id $_.Id -Confirm:$false -ErrorAction SilentlyContinue }
        Write-Host 'Sandbox closed (use -KeepOpen to leave it open).'
    }
}
