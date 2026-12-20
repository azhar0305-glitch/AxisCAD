<#
.SYNOPSIS
  Accessibility / keyboard / DPI-layout audit of the running app (U-01, UI-02, UI-03). Uses UI Automation and
  keystrokes sent only to AxisCAD (aborts if another application takes focus), a private preferences file and
  recovery folder.
  1. Accessible names: every interactive control (button, toggle, edit, combo, list item, tab, check/radio box)
     must have a non-empty UIA Name.
  2. Keyboard: Tab from the command line through the whole window; records the focus order, reports controls that
     can take keyboard focus but were never reached, and checks that focus does not get stuck.
  3. Layout: resizes the window to the DIP sizes that 100/125/150/200 % scaling leave on 1366x768 and 1920x1080
     screens, and checks that the command line, status toggles, Model tab, layer panel and inspector stay inside
     the window with non-zero size. WPF lays out in DIPs, so a window of N DIPs lays out the same at any scale.
  4. Dialogs: PLOT and NEW opened from the keyboard, names checked, closed with Esc.
  Writes a report and screenshots to -OutDir; exit code 1 when anything fails.
#>
param(
    [string]$ExePath = (Join-Path $PSScriptRoot '..\src\AxisCAD.Desktop\bin\Debug\net10.0-windows10.0.19041.0\AxisCAD.exe'),
    [string]$OutDir = (Join-Path $PSScriptRoot '..\smoke-output\a11y-audit')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class A11yNative {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint f);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hgt, bool repaint);
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
}
'@
[void][A11yNative]::SetProcessDPIAware()
New-Item -ItemType Directory -Force $OutDir | Out-Null
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("axiscad-a11y-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $tmp | Out-Null
$report = New-Object System.Collections.Generic.List[string]
$failures = 0
$skipped = 0
function Note([string]$t) { $report.Add($t); Write-Host $t }
function Check([bool]$ok, [string]$t) { Note $(if ($ok) { "PASS  $t" } else { "FAIL  $t" }); if (-not $ok) { $script:failures++ } }
$AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]; $CT = [System.Windows.Automation.ControlType]
$interactive = @($CT::Button, $CT::CheckBox, $CT::ComboBox, $CT::Edit, $CT::ListItem, $CT::RadioButton, $CT::TabItem, $CT::MenuItem, $CT::Hyperlink, $CT::Slider)

function Assert-AppFocus {
    $owner = $AE::FocusedElement.Current.ProcessId
    if ($owner -ne $proc.Id) {
        [void][A11yNative]::SetForegroundWindow($proc.MainWindowHandle); Start-Sleep -Milliseconds 300
        if ($AE::FocusedElement.Current.ProcessId -ne $proc.Id) { throw "Keyboard focus is in another process ($($AE::FocusedElement.Current.ProcessId), AxisCAD is $($proc.Id)); audit aborted without sending input." }
    }
}
function Test-CanType {
    # Retries for a few seconds: right after a display-scale change Windows may hold the foreground briefly.
    for ($i = 0; $i -lt 6; $i++) {
        if ($AE::FocusedElement.Current.ProcessId -eq $proc.Id) { return $true }
        [void][A11yNative]::SetForegroundWindow($proc.MainWindowHandle); Start-Sleep -Milliseconds 900
    }
    # Windows refuses SetForegroundWindow while another app owns the foreground. Last resort: click AxisCAD's own
    # title bar, but only if the window under that point is AxisCAD's (never a click into another application).
    $r = New-Object A11yNative+RECT; [void][A11yNative]::GetWindowRect($proc.MainWindowHandle, [ref]$r)
    $pt = New-Object A11yNative+POINT; $pt.X = [int](($r.Left + $r.Right) / 2); $pt.Y = $r.Top + [int](12 * [A11yNative]::GetDpiForWindow($proc.MainWindowHandle) / 96)
    if ([A11yNative]::GetAncestor([A11yNative]::WindowFromPoint($pt), 2) -eq $proc.MainWindowHandle) {
        [void][A11yNative]::SetCursorPos($pt.X, $pt.Y); Start-Sleep -Milliseconds 100
        [A11yNative]::mouse_event(0x2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60
        [A11yNative]::mouse_event(0x4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 600
        if ($AE::FocusedElement.Current.ProcessId -eq $proc.Id) { Note 'NOTE  focus taken back by clicking AxisCAD''s own title bar'; return $true }
    }
    $owner = $AE::FocusedElement.Current.ProcessId
    $script:focusOwner = try { (Get-Process -Id $owner -ErrorAction Stop).ProcessName } catch { "process $owner" } # name only, never titles
    return ($owner -eq $proc.Id)
}
function Skip([string]$t) { Note "SKIP  $t"; $script:skipped++ }
function ConvertTo-CapsSafe([string]$keys) {
    # SendKeys types letters as key presses, so Caps Lock inverts their case. When it is on, invert plain letters here
    # (not braced keys like {ENTER}, nor keys after the ^ % + modifiers) so the app gets the intended text; the user's
    # Caps Lock state is never changed.
    if (-not [Console]::CapsLock) { return $keys }
    $sb = New-Object System.Text.StringBuilder
    $i = 0
    while ($i -lt $keys.Length) {
        $c = $keys[$i]
        if ($c -eq '{') {
            $close = $keys.IndexOf('}', $i + 2); if ($close -lt 0) { $close = $keys.Length - 1 }
            [void]$sb.Append($keys.Substring($i, $close - $i + 1)); $i = $close + 1
        }
        elseif ('^%+'.Contains([string]$c)) {
            [void]$sb.Append($c); $i++
            if ($i -lt $keys.Length -and $keys[$i] -eq '(') { $close = $keys.IndexOf(')', $i); if ($close -lt 0) { $close = $keys.Length - 1 }; [void]$sb.Append($keys.Substring($i, $close - $i + 1)); $i = $close + 1 }
            elseif ($i -lt $keys.Length -and $keys[$i] -eq '{') { $close = $keys.IndexOf('}', $i + 2); if ($close -lt 0) { $close = $keys.Length - 1 }; [void]$sb.Append($keys.Substring($i, $close - $i + 1)); $i = $close + 1 }
            elseif ($i -lt $keys.Length) { [void]$sb.Append($keys[$i]); $i++ }
        }
        elseif ([char]::IsLetter($c)) { [void]$sb.Append($(if ([char]::IsUpper($c)) { [char]::ToLowerInvariant($c) } else { [char]::ToUpperInvariant($c) })); $i++ }
        else { [void]$sb.Append($c); $i++ }
    }
    $sb.ToString()
}
function Send([string]$keys) { Assert-AppFocus; [System.Windows.Forms.SendKeys]::SendWait((ConvertTo-CapsSafe $keys)); Start-Sleep -Milliseconds 120 }
function Describe($e) { if (-not $e) { return '<none>' }; $c = $e.Current; "{0} '{1}'{2}" -f $c.ControlType.ProgrammaticName.Replace('ControlType.', ''), $c.Name, $(if ($c.AutomationId) { " #$($c.AutomationId)" } else { '' }) }
function Find-ByName($root, [string]$name, [int]$ms = 8000) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name)
    $end = (Get-Date).AddMilliseconds($ms)
    do { $e = $root.FindFirst($TS::Descendants, $cond); if ($e) { return $e }; Start-Sleep -Milliseconds 150 } while ((Get-Date) -lt $end)
    throw "'$name' not found"
}
function Shot([string]$name, [IntPtr]$h) {
    $r = New-Object A11yNative+RECT; [void][A11yNative]::GetWindowRect($h, [ref]$r)
    $bmp = New-Object System.Drawing.Bitmap ($r.Right - $r.Left), ($r.Bottom - $r.Top); $g = [System.Drawing.Graphics]::FromImage($bmp); $dc = $g.GetHdc()
    [void][A11yNative]::PrintWindow($h, $dc, 2); $g.ReleaseHdc($dc); $g.Dispose(); $bmp.Save((Join-Path $OutDir "$name.png")); $bmp.Dispose()
}
function Get-Unnamed($root) {
    @($root.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | Where-Object {
        $c = $_.Current; ($interactive -contains $c.ControlType) -and -not $c.IsOffscreen -and [string]::IsNullOrWhiteSpace($c.Name)
    })
}

try {
    # The inspector is hidden by default (D-039); the audit checks its fields, so its private preferences show it.
    [IO.File]::WriteAllText("$tmp\prefs.json", '{"format":"AxisCAD.Preferences","version":1,"showInspector":true}')
    $proc = Start-Process -FilePath $ExePath -ArgumentList @("--recovery-dir=`"$tmp\rec`"", "--preferences=`"$tmp\prefs.json`"", '--autosave-minutes=0') -PassThru
    $end = (Get-Date).AddSeconds(30)
    while ($proc.MainWindowHandle -eq [IntPtr]::Zero -and (Get-Date) -lt $end) { Start-Sleep -Milliseconds 200; $proc.Refresh() }
    Start-Sleep -Seconds 2
    [void][A11yNative]::SetForegroundWindow($proc.MainWindowHandle)
    $main = $AE::FromHandle($proc.MainWindowHandle)
    $dpi = [A11yNative]::GetDpiForWindow($proc.MainWindowHandle) / 96.0
    Note "AxisCAD a11y audit $(Get-Date -Format s); window DPI scale $dpi"
    # The window as it opens (before this audit moves it) must lie inside the work area (physical pixels, DPI-aware host).
    $wa = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    $sr = New-Object A11yNative+RECT; [void][A11yNative]::GetWindowRect($proc.MainWindowHandle, [ref]$sr)
    $slack = [int](2 * $dpi)
    Check ($sr.Left -ge $wa.Left - $slack -and $sr.Top -ge $wa.Top - $slack -and $sr.Right -le $wa.Right + $slack -and $sr.Bottom -le $wa.Bottom + $slack) `
        "window opens inside the work area (window $($sr.Left),$($sr.Top)-$($sr.Right),$($sr.Bottom); work area $($wa.Left),$($wa.Top)-$($wa.Right),$($wa.Bottom))"
    # ---------------------------------------------------------------- 1. accessible names
    Note '== 1. Accessible names (main window)'
    $unnamed = Get-Unnamed $main
    foreach ($u in $unnamed) { Note "      unnamed: $(Describe $u) class $($u.Current.ClassName)" }
    Check ($unnamed.Count -eq 0) "every visible interactive control in the main window has a name ($($unnamed.Count) without)"

    # ---------------------------------------------------------------- 3. layout at scaled sizes
    Note '== 3. Layout at the DIP sizes left by display scaling (work area minus a 48 DIP taskbar)'
    [void][A11yNative]::ShowWindow($proc.MainWindowHandle, 9)   # restore (not maximised)
    $sizes = @(
        @{ Name = '1366x768 at 100%';  W = 1366; H = 720 }, @{ Name = '1366x768 at 125%';  W = 1093; H = 566 },
        @{ Name = '1366x768 at 150%';  W = 911;  H = 464 }, @{ Name = '1920x1080 at 150%'; W = 1280; H = 672 }, @{ Name = '1280x720 at 150%'; W = 853; H = 432 },
        @{ Name = '1920x1080 at 200%'; W = 960;  H = 492 })
    $essential = 'Command line', 'Drawing canvas', 'Model space tab, active', 'Toggle theme', 'Recent drawings',
        'Drawing tab Drawing1, active', 'Close Drawing1', 'New drawing tab', 'New layer', 'Delete layer', '#LayerList',
        'Draft tab', 'View tab', 'Hide toolbar', 'Line', 'Current layer'
    # '#Id' looks a control up by automation id: the layer list shares its name 'Layers' with the toolbar's group caption.
    function Get-Condition([string]$n) { if ($n.StartsWith('#')) { New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $n.Substring(1)) } else { New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $n) } }
    function Get-Bounds([string]$n) { $e = $main.FindFirst($TS::Descendants, (Get-Condition $n)); if ($e) { $e.Current.BoundingRectangle } else { [System.Windows.Rect]::Empty } }
    foreach ($s in $sizes) {
        [void][A11yNative]::MoveWindow($proc.MainWindowHandle, 0, 0, [int]($s.W * $dpi), [int]($s.H * $dpi), $true)
        Start-Sleep -Milliseconds 900
        $r = New-Object A11yNative+RECT; [void][A11yNative]::GetWindowRect($proc.MainWindowHandle, [ref]$r)
        $wDip = [Math]::Round(($r.Right - $r.Left) / $dpi); $hDip = [Math]::Round(($r.Bottom - $r.Top) / $dpi)
        Check ($wDip -le $s.W + 2 -and $hDip -le $s.H + 2) "$($s.Name): window fits the work area ($wDip x $hDip DIP for $($s.W) x $($s.H))"
        $outside = @()
        # Below 540 DIP of height the toolbar panels hide themselves (D-039): the tabs and the show button must then be there.
        $short = $hDip -lt 540
        $expected = if ($short) { @($essential | Where-Object { $_ -notin 'Line', 'Current layer', 'Hide toolbar' }) + 'Show toolbar' } else { $essential }
        $lineBounds = Get-Bounds 'Line'
        $toolsShown = (-not $lineBounds.IsEmpty) -and $lineBounds.Width -gt 0
        Check ($toolsShown -ne $short) "$($s.Name): toolbar panels $(if ($short) { 'hidden on this short window' } else { 'shown' })"
        foreach ($n in $expected + @('GRID F7', 'OSNAP F3')) {
            $e = $main.FindFirst($TS::Descendants, (Get-Condition $n))
            if (-not $e) { $outside += "$n (missing)"; continue }
            $b = $e.Current.BoundingRectangle
            if ($b.IsEmpty -or $b.Width -lt 4 -or $b.Height -lt 4 -or $b.Left -lt $r.Left - 1 -or $b.Top -lt $r.Top - 1 -or $b.Right -gt $r.Right + 1 -or $b.Bottom -gt $r.Bottom + 1) { $outside += $n }
        }
        Check ($outside.Count -eq 0) "$($s.Name): essential controls visible inside the window$(if ($outside) { ' - not: ' + ($outside -join ', ') })"
        # Overlap: controls laid out under another one are inside the window but cannot be seen or clicked.
        $theme = Get-Bounds 'Toggle theme'
        $covered = @('Drawing tab Drawing1, active', 'Close Drawing1', 'New drawing tab', 'Undo', 'Redo', 'Plot', 'View tab', 'Hide toolbar' | Where-Object { (Get-Bounds $_).IntersectsWith($theme) })
        Check ($covered.Count -eq 0) "$($s.Name): nothing in the top bar lies under the theme button$(if ($covered) { ' - covered: ' + ($covered -join ', ') })"
        $layersHeight = [Math]::Round((Get-Bounds '#LayerList').Height / $dpi)
        Check ($layersHeight -ge 40) "$($s.Name): layer list is at least 40 DIP high (got $layersHeight)"
        Shot ("layout-" + ($s.Name -replace '[^\w]+', '-')) $proc.MainWindowHandle
    }
    [void][A11yNative]::ShowWindow($proc.MainWindowHandle, 3)   # maximise again
    Start-Sleep -Milliseconds 600

    $canType = Test-CanType
    if (-not $canType) {
        Note "NOTE  another process ($script:focusOwner) has keyboard focus (for example the lock screen); keyboard checks are skipped, no input is sent"
        Skip '2. Tab order and keyboard commands'; Skip '4. Dialogs opened and closed from the keyboard'
    } else {
        # Some content so the inspector, layer panel and status bar have their usual controls.
        $cmd = Find-ByName $main 'Command line'
        foreach ($t in 'LAYER', 'N', 'Walls', '', 'LINE', '0,0', '100,0', '', 'RECTANG', '10,10', '50,40') { $cmd.SetFocus(); Send (($t -replace '([+^%~(){}\[\]])', '{$1}') + '{ENTER}') }

        # ---------------------------------------------------------------- 2. keyboard traversal
        Note '== 2. Tab order from the command line'
        $cmd.SetFocus(); Start-Sleep -Milliseconds 200
        $seen = New-Object System.Collections.Generic.List[string]; $stuck = 0; $prev = ''
        # Groups of buttons (quick access, toolbar tabs and groups, status-bar toggles, layer buttons, drawing and layout
        # tabs) are one Tab stop each; the arrow keys move inside them (D-056). From each button or tab stop, Right and Down are
        # pressed until focus comes back or leaves the buttons, so a list's value is never changed by an arrow key.
        $byArrow = New-Object System.Collections.Generic.HashSet[string]
        $arrowGroups = 0
        for ($i = 0; $i -lt 160; $i++) {
            Send '{TAB}'
            $f = $AE::FocusedElement
            $d = Describe $f
            if ($d -eq $prev) { $stuck++ } else { $stuck = 0 }
            $prev = $d
            if ($seen.Count -gt 3 -and $d -eq $seen[0]) { break }   # back at the start: one full cycle
            $seen.Add($d)
            if ($stuck -ge 3) { break }
            if ($f -and ($f.Current.ControlType -eq $CT::Button -or $f.Current.ControlType -eq $CT::RadioButton -or $f.Current.ControlType -eq $CT::TabItem)) {
                $found = 0
                foreach ($arrow in '{RIGHT}', '{DOWN}') {
                    $f.SetFocus(); Start-Sleep -Milliseconds 60
                    for ($k = 0; $k -lt 60; $k++) {
                        Send $arrow
                        $g = $AE::FocusedElement
                        if (-not $g -or -not ($g.Current.ControlType -eq $CT::Button -or $g.Current.ControlType -eq $CT::RadioButton -or $g.Current.ControlType -eq $CT::TabItem)) { break }
                        $gd = Describe $g
                        if ($gd -eq $d) { break }
                        if ($byArrow.Add($gd)) { $found++ }
                    }
                }
                if ($found -gt 0) { $arrowGroups++ }
                $f.SetFocus(); Start-Sleep -Milliseconds 60
            }
        }
        Note ("      arrow keys reach {0} more controls from {1} Tab stops" -f $byArrow.Count, $arrowGroups)
        Note ("      focus order ({0} stops): {1}" -f $seen.Count, ($seen -join ' -> '))
        Check ($stuck -lt 3) 'Tab never gets stuck on one control'
        Check ($seen.Count -lt 160) 'Tab cycles back to the start (no endless trap)'
        $focusable = @($main.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | Where-Object {
            $c = $_.Current; $c.IsKeyboardFocusable -and -not $c.IsOffscreen -and ($interactive -contains $c.ControlType) })
        # Not Tab stops by design: read-only value fields (inspector values, command history; read by screen readers through
        # UI Automation) and the rows of a list other than the current one (arrow keys move between rows, then Tab reaches
        # the row's own buttons; checked below).
        $byDesign = { param($e) $c = $e.Current
            ($c.ControlType -eq $CT::Edit -and $e.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.IsReadOnly) -or
            ($c.Name -like 'Layer *' -and ($c.ControlType -eq $CT::ListItem -or $c.Name -match ' (shown|hidden|frozen|thawed|locked|unlocked|plotted)$')) }
        $missed = @($focusable | Where-Object { $d = Describe $_; $seen -notcontains $d -and -not $byArrow.Contains($d) -and -not (& $byDesign $_) })
        foreach ($m in $missed) { Note "      focusable but not reached by Tab or the arrow keys: $(Describe $m)" }
        Check ($missed.Count -eq 0) "every keyboard-focusable control is reached by Tab, or by the arrow keys inside its group ($($missed.Count) missed of $($focusable.Count); $($seen.Count) Tab stops)"
        $row0 = Find-ByName $main 'Layer 0 current'; $row0.SetFocus(); Send '{DOWN}'
        $onWalls = Describe $AE::FocusedElement
        Send '{TAB}'; $afterTab = Describe $AE::FocusedElement
        Check ($onWalls -like "ListItem 'Layer Walls*" -and $afterTab -like "Button 'Layer Walls *") "layer rows: Down moves to the next layer ($onWalls), Tab then reaches its toggles ($afterTab)"
        foreach ($want in 'Command line', 'Drawing canvas') { Check (@($seen | Where-Object { $_ -like "*'$want'*" }).Count -ge 1) "Tab reaches '$want'" }

        # Esc, Ctrl+Z and Enter from the canvas behave as documented.
        $canvas = Find-ByName $main 'Drawing canvas'
        $canvas.SetFocus(); Send '^z'; Start-Sleep -Milliseconds 300
        $objects = $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.AndCondition(
            (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, 'Objects')),
            (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Edit)))))
        Check ($objects.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -eq '1') 'Ctrl+Z on the canvas undoes the rectangle'
        $canvas.SetFocus(); Send '^y'

        # ---------------------------------------------------------------- 4. dialogs
        Note '== 4. Dialogs opened and closed from the keyboard'
        $dialogs = @(
            @{ Cmd = 'PLOT'; Title = "Plot $([char]0x2014) Model" }, @{ Cmd = 'NEW'; Title = 'New drawing' },
            @{ Button = 'Rename layer'; Title = 'Rename layer' }, @{ Tab = 'Output tab'; Button = 'Page setup'; Title = "Page setup $([char]0x2014) Model" })
        foreach ($d in $dialogs) {
            if ($d.Cmd) { $cmd = Find-ByName $main 'Command line'; $cmd.SetFocus(); Send ($d.Cmd + '{ENTER}') }
            else {
                # Toolbar buttons on another tab: select the tab first (as a user would), then press the button.
                if ($d.Tab) { (Find-ByName $main $d.Tab).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 300 }
                $b = Find-ByName $main $d.Button; $b.SetFocus(); Send ' '
            }
            $wc = New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $d.Title)),
                (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $CT::Window)))
            $w = $null; $end = (Get-Date).AddSeconds(15)
        $mainHandle = [int]$proc.MainWindowHandle
            $findDialog = { @(@($main.FindAll($TS::Children, $wc)) + @($AE::RootElement.FindAll($TS::Children, $wc)) |
                Where-Object { $_.Current.NativeWindowHandle -ne $mainHandle -and $_.Current.ProcessId -eq $proc.Id }) | Select-Object -First 1 }
            while (-not $w -and (Get-Date) -lt $end) { $w = & $findDialog; if (-not $w) { Start-Sleep -Milliseconds 200 } }
            if (-not $w) { throw "dialog '$($d.Title)' did not open" }
            Start-Sleep -Milliseconds 800
            $un = Get-Unnamed $w
            foreach ($u in $un) { Note "      unnamed in $($d.Title): $(Describe $u)" }
            Check ($un.Count -eq 0) "$($d.Title): every interactive control has a name ($($un.Count) without)"
            $first = Describe $AE::FocusedElement
            Check ($AE::FocusedElement.Current.ProcessId -eq $proc.Id -and $AE::FocusedElement.Current.ControlType -ne $CT::Window -and $first -ne '<none>') "$($d.Title): keyboard focus starts on a control in the dialog ($first)"
            Shot ("dialog-" + $d.Cmd) ([IntPtr]$w.Current.NativeWindowHandle)
            Send '{ESC}'; Start-Sleep -Milliseconds 800
        $still = & $findDialog
            Check ($null -eq $still) "$($d.Title): Esc closes it"
        }
    }
}
catch {
    Note "ERROR $($_.Exception.Message)"; $failures++
}
finally {
    if ($proc -and -not $proc.HasExited) {
        [void]$proc.CloseMainWindow()
        if (-not $proc.WaitForExit(5000)) {
            Start-Sleep -Milliseconds 500
            try { Send 'n' } catch { }   # "save changes?" -> No (only if AxisCAD has focus)
            if (-not $proc.WaitForExit(5000)) { Stop-Process -Id $proc.Id -Force; Note 'NOTE  AxisCAD stopped (did not close)' }
        }
    }
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
    Note $(if ($failures -ne 0) { "RESULT FAIL ($failures)" } elseif ($skipped -ne 0) { "RESULT PARTIAL (no failures, $skipped sections skipped)" } else { 'RESULT PASS' })
    $report | Set-Content (Join-Path $OutDir 'a11y-audit.log') -Encoding utf8
}
if ($failures -ne 0) { exit 1 }
