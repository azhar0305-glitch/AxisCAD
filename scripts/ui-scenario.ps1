<#
.SYNOPSIS
  Interactive Windows UI scenario for the Milestone 1 and 2 gates, driven through UI Automation and real
  keyboard/mouse input. M1: draw a 12 ft x 14 ft room by coordinate entry, select by clicking, erase with
  Delete, undo/redo with Ctrl+Z/Ctrl+Y, Save As through the file dialog, New, then Open the saved file.
  M2: layer create/current, inspector edit, MOVE, mouse OFFSET, TRIM, grip edit, mouse FILLET, ARRAY and
  undo, OSNAP endpoint feedback, locked-layer selection, ELLIPSE, SAVE. M3: TEXT, associative DIMLINEAR that
  follows a MOVE, solid HATCH by internal point, BLOCK and INSERT, a second drawing tab with isolated content,
  closing a changed tab without saving, SAVE with the new entity types. M4: EXPORT DXF with its report, IMPORT it back
  into a new tab, autosave, a forced stop, recovery on restart (originals untouched), clean exit. M5: a new layout
  from the + tab, MVIEW and VPSCALE 1/4"=1'-0" (1:48), PLOT to PDF through the plot dialog (page size and vector-only
  content checked), back to the Model tab. M6: the Recent list survives the forced stop, LAYER LT Dashed with
  LTSCALE 48, XLINE, Ctrl+A, PEDIT insert vertex, PAN. Uses a private recovery folder (-RecoveryDir) and a private
  preferences file, so the user's own settings and recent list are never read or changed. Aborts (without sending input) if another
  application takes keyboard focus.
  Writes screenshots and a step log to -OutDir. Requires an interactive desktop session; do not touch
  the mouse/keyboard while it runs.
#>
param(
    [string]$ExePath = (Join-Path $PSScriptRoot '..\src\AxisCAD.Desktop\bin\Debug\net10.0-windows10.0.19041.0\AxisCAD.exe'),
    [string]$OutDir = (Join-Path $PSScriptRoot '..\smoke-output\ui-scenario'),
    [string]$DrawingPath = (Join-Path ([IO.Path]::GetTempPath()) ("axiscad-room-{0}.axcad" -f [guid]::NewGuid().ToString('N'))),
    [string]$DxfPath = (Join-Path ([IO.Path]::GetTempPath()) ("axiscad-room-{0}.dxf" -f [guid]::NewGuid().ToString('N'))),
    # A private recovery folder, so the scenario never touches (or is prompted by) the user's own autosave copies.
    [string]$RecoveryDir = (Join-Path ([IO.Path]::GetTempPath()) ("axiscad-recovery-{0}" -f [guid]::NewGuid().ToString('N')))
)
# A private preferences file too, so the user's own settings and recent list are never read or changed.
$PrefsPath = Join-Path ([IO.Path]::GetTempPath()) ("axiscad-prefs-{0}.json" -f [guid]::NewGuid().ToString('N'))
# The inspector (hidden by default since the toolbar layout, D-039) is shown: the scenario reads values from it.
[IO.File]::WriteAllText($PrefsPath, '{"format":"AxisCAD.Preferences","version":1,"showInspector":true}')
$AppArgs = @('--autosave-seconds=2', "--recovery-dir=`"$RecoveryDir`"", "--preferences=`"$PrefsPath`"")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class UiNative {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint f);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, string l);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
}
'@
Add-Type -ReferencedAssemblies System.Drawing @'
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
public static class InkCounter {
    // Pixels in the rectangle that differ from its most common colour (the canvas background) by more than 40 in any channel.
    public static int Count(Bitmap bmp, Rectangle area) {
        area.Intersect(new Rectangle(0, 0, bmp.Width, bmp.Height));
        var data = bmp.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try {
            var px = new int[area.Width * area.Height];
            for (var y = 0; y < area.Height; y++)
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, px, y * area.Width, area.Width);
            var counts = new Dictionary<int, int>();
            foreach (var c in px) { int n; counts.TryGetValue(c, out n); counts[c] = n + 1; }
            var bg = 0; var best = -1;
            foreach (var kv in counts) if (kv.Value > best) { best = kv.Value; bg = kv.Key; }
            var ink = 0;
            foreach (var c in px) {
                if (System.Math.Abs(((c >> 16) & 255) - ((bg >> 16) & 255)) > 40 || System.Math.Abs(((c >> 8) & 255) - ((bg >> 8) & 255)) > 40
                    || System.Math.Abs((c & 255) - (bg & 255)) > 40) ink++;
            }
            return ink;
        } finally { bmp.UnlockBits(data); }
    }
}
'@
[void][UiNative]::SetProcessDPIAware()
New-Item -ItemType Directory -Force $OutDir | Out-Null
$log = New-Object System.Collections.Generic.List[string]
$failures = 0
function Step([string]$text) { $log.Add("STEP  $text"); Write-Host "STEP  $text" }
function Check([bool]$ok, [string]$text) {
    $line = if ($ok) { "PASS  $text" } else { "FAIL  $text" }
    $log.Add($line); Write-Host $line
    if (-not $ok) { $script:failures++ }
}

$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]
function Find-Name($root, [string]$name, [int]$timeoutMs = 5000) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name)
    $deadline = (Get-Date).AddMilliseconds($timeoutMs)
    do {
        $el = $root.FindFirst($TS::Descendants, $cond)
        if ($el) { return $el }
        Start-Sleep -Milliseconds 100
    } while ((Get-Date) -lt $deadline)
    throw "UI element '$name' not found."
}
function Find-Window([string]$title, [int]$timeoutMs = 8000) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $title)
    $deadline = (Get-Date).AddMilliseconds($timeoutMs)
    do {
        # Top-level windows, then inside AxisCAD's own top-level windows (main window with its owned dialogs, menus).
        # Not a desktop-wide descendant search: with large applications open, one such scan took 8.5 s, longer than
        # the whole timeout.
        $w = $AE::RootElement.FindFirst($TS::Children, $cond)
        if (-not $w -and $script:proc) {
            $mine = New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $script:proc.Id)
            foreach ($top in $AE::RootElement.FindAll($TS::Children, $mine)) {
                try { $w = $top.FindFirst($TS::Descendants, $cond) } catch { }
                if ($w) { break }
            }
        }
        if ($w) { return $w }
        Start-Sleep -Milliseconds 150
    } while ((Get-Date) -lt $deadline)
    throw "Window '$title' did not appear."
}
function Find-TopWindow([string]$title, [int]$timeoutMs = 20000) {
    # Top-level windows only (a desktop-wide descendant search can time out on busy desktops); also looks one level
    # into this process's own windows, where owned file dialogs can appear.
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $title)
    $deadline = (Get-Date).AddMilliseconds($timeoutMs)
    do {
        try {
            $w = $AE::RootElement.FindFirst($TS::Children, $cond)
            if (-not $w) { $w = $main.FindFirst($TS::Children, $cond) }
            if (-not $w -and $plot) { $w = $plot.FindFirst($TS::Children, $cond) }
            if ($w) { return $w }
        } catch { }
        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)
    throw "Window '$title' did not appear."
}
function Get-Value($el) { $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value }
function Assert-AppFocus {
    # Never type or click into another application: if something else took the foreground, try once to get it back, else abort.
    $owner = $AE::FocusedElement.Current.ProcessId
    if ($owner -ne $proc.Id) {
        [void][UiNative]::SetForegroundWindow($proc.MainWindowHandle); Start-Sleep -Milliseconds 300
        $owner = $AE::FocusedElement.Current.ProcessId
        if ($owner -ne $proc.Id) {   # AxisCAD's file dialogs run in its own process, so they pass
            throw "Keyboard focus is in another application (process $owner); scenario aborted without sending input. Do not use the desktop while it runs."
        }
    }
}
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
function Send([string]$keys) {
    Assert-AppFocus
    [System.Windows.Forms.SendKeys]::SendWait((ConvertTo-CapsSafe $keys)); Start-Sleep -Milliseconds 120
}
function Type-Command([string]$text) {
    $cmdLine.SetFocus()
    Send ($text -replace '([+^%~(){}\[\]])', '{$1}')
    Send '{ENTER}'
}
function Prop([string]$label) {
    # Inspector values are read-only Edit controls named after their label (the label TextBlock shares the name).
    $cond = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $label)),
        (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit)))
    $el = $main.FindFirst($TS::Descendants, $cond)
    if (-not $el) { return "<no field '$label'>" }
    Get-Value $el
}
function Shot([string]$name, $window = $null) {
    Start-Sleep -Milliseconds 400
    $h = if ($window) { [IntPtr]$window.Current.NativeWindowHandle } else { $proc.MainWindowHandle }
    $r = New-Object UiNative+RECT
    if ($h -eq [IntPtr]::Zero -or -not [UiNative]::GetWindowRect($h, [ref]$r) -or $r.Right -le $r.Left -or $r.Bottom -le $r.Top) { $log.Add("NOTE  no screenshot '$name' (window handle unavailable)"); return }
    $bmp = New-Object System.Drawing.Bitmap ($r.Right - $r.Left), ($r.Bottom - $r.Top)
    $g = [System.Drawing.Graphics]::FromImage($bmp); $hdc = $g.GetHdc()
    [void][UiNative]::PrintWindow($h, $hdc, 2); $g.ReleaseHdc($hdc); $g.Dispose()
    $p = Join-Path $OutDir "$name.png"; $bmp.Save($p, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    $log.Add("SHOT  $p")
}

function Measure-CanvasInk {
    # Counts drawn (non-background) pixels on the canvas from a PrintWindow capture of AxisCAD's own window only.
    Start-Sleep -Milliseconds 400
    $h = $proc.MainWindowHandle
    $w = New-Object UiNative+RECT
    [void][UiNative]::GetWindowRect($h, [ref]$w)
    $bmp = New-Object System.Drawing.Bitmap ($w.Right - $w.Left), ($w.Bottom - $w.Top)
    $g = [System.Drawing.Graphics]::FromImage($bmp); $hdc = $g.GetHdc()
    [void][UiNative]::PrintWindow($h, $hdc, 2); $g.ReleaseHdc($hdc); $g.Dispose()
    try {
        $c = (Find-Name $main 'Drawing canvas').Current.BoundingRectangle
        # Only the canvas above the floating command line (D-039), whose own text and panel would dilute the count.
        $lineTop = (Find-Name $main 'Command history').Current.BoundingRectangle.Top - 8
        $height = [Math]::Min($c.Height, $lineTop - $c.Y)
        $area = New-Object System.Drawing.Rectangle ([int]$c.X - $w.Left + 4), ([int]$c.Y - $w.Top + 4), ([int]$c.Width - 8), ([int]$height - 8)
        [InkCounter]::Count($bmp, $area)
    } finally { $bmp.Dispose() }
}

function Start-App {
    $script:proc = Start-Process -FilePath $ExePath -ArgumentList $AppArgs -PassThru
    $deadline = (Get-Date).AddSeconds(30)
    while ($proc.MainWindowHandle -eq [IntPtr]::Zero -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 200; $proc.Refresh() }
    if ($proc.MainWindowHandle -eq [IntPtr]::Zero) { throw 'Main window did not appear.' }
    Start-Sleep -Seconds 1
    [void][UiNative]::SetForegroundWindow($proc.MainWindowHandle)
    $script:main = $AE::FromHandle($proc.MainWindowHandle)
    $script:cmdLine = Find-Name $main 'Command line'
}

try {
    Start-App

    Step '-UNITS -> FT on the empty drawing (UNITS opens the dialog)'
    Type-Command '-UNITS'; Type-Command 'FT'
    Check ((Prop 'Units') -eq 'ft') "inspector shows units ft (got '$(Prop 'Units')')"

    Step "RECTANG 0,0 then @12',14' (12 ft x 14 ft room)"
    Type-Command 'RECTANG'; Type-Command '0,0'; Type-Command "@12',14'"
    Step "CIRCLE centre 6',7' radius 1'6`""
    Type-Command 'CIRCLE'; Type-Command "6',7'"; Type-Command "1'6`""
    Type-Command 'ZOOM'; Type-Command 'E'
    Check ((Prop 'Objects') -eq '2') "two objects in drawing (got '$(Prop 'Objects')')"
    Check ($main.Current.Name -like "*$([char]0x2022)*") "title shows unsaved marker ('$($main.Current.Name)')"
    Shot '01-room-drawn'

    Step 'Click the right wall (world 12,7) to select it'
    $canvas = Find-Name $main 'Drawing canvas'
    $rect = $canvas.Current.BoundingRectangle         # physical pixels (DPI-aware host)
    $dpi = [UiNative]::GetDpiForWindow($proc.MainWindowHandle) / 96.0
    # ZOOM E fits with a 5 % margin into the canvas above the floating command line (D-039). The line's panel starts
    # 5 DIP above the history box (1 border + 4 margin).
    function Get-FitHeight { [Math]::Max(1, ((Find-Name $main 'Command history').Current.BoundingRectangle.Top - $rect.Top) / $dpi - 5) }
    $wDip = $rect.Width / $dpi; $hDip = Get-FitHeight
    $scale = [Math]::Min($wDip * 0.9 / 12.0, $hDip * 0.9 / 14.0)
    $xDip = $wDip / 2 + (12 - 6) * $scale; $yDip = $hDip / 2 - (7 - 7) * $scale
    $sx = [int]($rect.Left + $xDip * $dpi); $sy = [int]($rect.Top + $yDip * $dpi)
    Assert-AppFocus; [void][UiNative]::SetCursorPos($sx, $sy); Start-Sleep -Milliseconds 150
    [UiNative]::mouse_event(0x2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60
    [UiNative]::mouse_event(0x4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 300
    Check ((Prop 'Type') -eq 'Polyline') "clicked object is the room polyline (got '$(Prop 'Type')')"
    Check ((Prop 'Width') -eq "12'-0`"") "room width 12'-0`" (got '$(Prop 'Width')')"
    Check ((Prop 'Height') -eq "14'-0`"") "room height 14'-0`" (got '$(Prop 'Height')')"
    Check ((Prop 'Vertex 3') -eq "12'-0`", 14'-0`"") "far corner at 12',14' (got '$(Prop 'Vertex 3')')"
    Shot '02-room-selected'

    Step 'Delete erases the selection; Ctrl+Z restores; Ctrl+Y re-erases; Ctrl+Z restores'
    $canvas.SetFocus(); Send '{DELETE}'
    Check ((Prop 'Objects') -eq '1') "after Delete one object remains (got '$(Prop 'Objects')')"
    $canvas.SetFocus(); Send '^z'
    Check ((Prop 'Objects') -eq '2') "after Ctrl+Z two objects (got '$(Prop 'Objects')')"
    $canvas.SetFocus(); Send '^y'
    Check ((Prop 'Objects') -eq '1') "after Ctrl+Y one object (got '$(Prop 'Objects')')"
    $canvas.SetFocus(); Send '^z'
    Check ((Prop 'Objects') -eq '2') "after second Ctrl+Z two objects (got '$(Prop 'Objects')')"

    Step 'Esc cancels a staged LINE without creating anything'
    Type-Command 'LINE'; Type-Command '0,0'; Type-Command '@5,0'
    $canvas.SetFocus(); Send '{ESC}'
    Check ((Prop 'Objects') -eq '2') "staged line discarded (got '$(Prop 'Objects')')"

    Step "SAVEAS to $DrawingPath"
    Type-Command 'SAVEAS'
    $dlg = Find-Window 'Save drawing as'
    Start-Sleep -Milliseconds 500
    Send ($DrawingPath -replace '([+^%~(){}\[\]])', '{$1}'); Send '{ENTER}'
    # The save completes after the dialog closes; allow it a few seconds rather than a fixed pause.
    $deadline = (Get-Date).AddSeconds(10)
    while (-not (Test-Path $DrawingPath) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 200 }
    Start-Sleep -Milliseconds 300
    Check (Test-Path $DrawingPath) 'file exists after Save As'
    Check (-not ($main.Current.Name -like "*$([char]0x2022)*")) "title no longer dirty ('$($main.Current.Name)')"
    $json = Get-Content $DrawingPath -Raw | ConvertFrom-Json
    Check ($json.format -eq 'AxisCAD' -and $json.schemaVersion -eq 6) "file header is AxisCAD schema 6 (got $($json.schemaVersion))"
    Check ($json.units -eq 'foot') "file units foot (got $($json.units))"
    Check (@($json.entities).Count -eq 2) "file has 2 entities (got $(@($json.entities).Count))"
    $poly = @($json.entities) | Where-Object type -eq 'polyline'
    Check (($poly.vertices[2][0] -eq 12) -and ($poly.vertices[2][1] -eq 14)) "stored corner exactly [12, 14] (got $($poly.vertices[2] -join ', '))"

    Step 'CLOSE the saved drawing, NEW, then OPEN the saved file (read back from disk)'
    Type-Command 'CLOSE'
    Start-Sleep -Milliseconds 300
    Check ((Prop 'Objects') -eq '0') "closing the only tab leaves an empty drawing (got '$(Prop 'Objects')')"
    Type-Command 'NEW'
    $newDlg = Find-Window 'New drawing'
    Start-Sleep -Milliseconds 300; Send '{ENTER}'
    Start-Sleep -Milliseconds 500
    Check ((Prop 'Objects') -eq '0') "new drawing is empty (got '$(Prop 'Objects')')"
    Type-Command 'OPEN'
    $openDlg = Find-Window 'Open drawing'
    Start-Sleep -Milliseconds 500
    Send ($DrawingPath -replace '([+^%~(){}\[\]])', '{$1}'); Send '{ENTER}'
    $openDeadline = (Get-Date).AddSeconds(5)
    do { Start-Sleep -Milliseconds 250 } while ((Prop 'Objects') -ne '2' -and (Get-Date) -lt $openDeadline) # reading the file can take over a second
    Check ((Prop 'Objects') -eq '2') "reopened drawing has 2 objects (got '$(Prop 'Objects')')"
    Check ((Prop 'Units') -eq 'ft') "reopened units ft (got '$(Prop 'Units')')"
    Check ($main.Current.Name -like "$([IO.Path]::GetFileNameWithoutExtension($DrawingPath))*") "title shows file name ('$($main.Current.Name)')"
    Shot '03-reopened'

    # ------------------------------------------------------------------ Milestone 2 (editing and precision)
    Type-Command 'ZOOM'; Type-Command 'E'
    $canvas = Find-Name $main 'Drawing canvas'
    $rect = $canvas.Current.BoundingRectangle
    $wDip = $rect.Width / $dpi; $hDip = Get-FitHeight
    $scale = [Math]::Min($wDip * 0.9 / 12.0, $hDip * 0.9 / 14.0)    # extents still 12' x 14', centre 6',7'; above the command line
    function Screen([double]$x, [double]$y) {
        @([int]($rect.Left + ($wDip / 2 + ($x - 6) * $scale) * $dpi), [int]($rect.Top + ($hDip / 2 - ($y - 7) * $scale) * $dpi))
    }
    function Reset-ClickView {
        # Mouse picks assume the view ZOOM E gave the 12' x 14' room (5% margin, centre 6',7'). After the restart and the
        # layout steps the window and view differ, so re-read the canvas and zoom to that same window explicitly.
        $script:canvas = Find-Name $main 'Drawing canvas'
        $script:rect = $canvas.Current.BoundingRectangle
        $script:wDip = $rect.Width / $dpi; $script:hDip = Get-FitHeight
        $script:scale = [Math]::Min($wDip * 0.9 / 12.0, $hDip * 0.9 / 14.0)
        $inv = [Globalization.CultureInfo]::InvariantCulture
        $corner = { param($x, $y) "$(([double]$x).ToString('0.######', $inv))',$(([double]$y).ToString('0.######', $inv))'" }
        Type-Command 'ZOOM'; Type-Command (& $corner (6 - 6 / 0.9) (7 - 7 / 0.9)); Type-Command (& $corner (6 + 6 / 0.9) (7 + 7 / 0.9))
        Start-Sleep -Milliseconds 300
    }
    function Hover([double]$x, [double]$y) { $p = Screen $x $y; [void][UiNative]::SetCursorPos($p[0], $p[1]); Start-Sleep -Milliseconds 250 }
    function Click([double]$x, [double]$y) {
        Assert-AppFocus; Hover $x $y
        [UiNative]::mouse_event(0x2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60
        [UiNative]::mouse_event(0x4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 300
    }
    function Click-Element($el) {
        Assert-AppFocus
        if ($el.Current.IsOffscreen) {
            # Scrolled out of its list (a short window at high display scaling): scroll its row into view first, as a person would.
            $row = $el
            while ($row -and $row.Current.ControlType -ne [System.Windows.Automation.ControlType]::ListItem) { $row = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($row) }
            if ($row) { $row.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView(); Start-Sleep -Milliseconds 300 }
        }
        $b = $el.Current.BoundingRectangle
        [void][UiNative]::SetCursorPos([int]($b.Left + $b.Width / 2), [int]($b.Top + $b.Height / 2)); Start-Sleep -Milliseconds 150
        [UiNative]::mouse_event(0x2, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 60
        [UiNative]::mouse_event(0x4, 0, 0, 0, [UIntPtr]::Zero); Start-Sleep -Milliseconds 400
    }
    function Clear-Selection { $canvas.SetFocus(); Send '{ESC}'; Send '{ESC}' }
    function Set-Prop([string]$label, [string]$value) {
        $cond = New-Object System.Windows.Automation.AndCondition(
            (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $label)),
            (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit)))
        $el = $main.FindFirst($TS::Descendants, $cond)
        $el.SetFocus(); Send '^a'; Send ($value -replace '([+^%~(){}\[\]])', '{$1}'); Send '{ENTER}'
    }
    $info = $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'CursorInfoText')))

    Step 'LAYER: new layer Walls, make it current'
    Type-Command 'LAYER'; Type-Command 'N'; Type-Command 'Walls'; Type-Command 'S'; Type-Command 'Walls'; Type-Command ''
    Check ($null -ne $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, 'Layer Walls current')))) 'layer panel lists Walls as current'

    Step "LINE -2',7' to 14',7' on layer Walls"
    Type-Command 'LINE'; Type-Command "-2',7'"; Type-Command "14',7'"; Type-Command ''
    Check ((Prop 'Objects') -eq '3') "three objects (got '$(Prop 'Objects')')"

    Step "Click the circle's top quadrant and set Radius to 2' in the inspector"
    Click 6 8.5
    Check ((Prop 'Type') -eq 'Circle') "circle selected (got '$(Prop 'Type')')"
    Set-Prop 'Radius' "2'"
    Start-Sleep -Milliseconds 300
    Check ((Prop 'Radius') -eq "2'-0`"") "radius now 2'-0`" (got '$(Prop 'Radius')')"
    Shot '04-circle-edited'

    Step "MOVE the selected circle by @1',0"
    Type-Command 'MOVE'; Type-Command '0,0'; Type-Command "@1',0"
    Click 7 9
    Check ((Prop 'Centre') -eq "7'-0`", 7'-0`"") "circle centre 7',7' (got '$(Prop 'Centre')')"
    Clear-Selection

    Step "OFFSET 6`" picking the right wall and clicking outside"
    Type-Command 'OFFSET'; Type-Command '6"'
    Click 12 3; Click 13 3
    $canvas.SetFocus(); Send '{ENTER}'
    Check ((Prop 'Objects') -eq '4') "offset added one object (got '$(Prop 'Objects')')"
    Click 12.5 3
    Check ((Prop 'Width') -eq "13'-0`"" -and (Prop 'Height') -eq "15'-0`"") "offset room 13' x 15' (got '$(Prop 'Width')' x '$(Prop 'Height')')"
    Clear-Selection

    Step "TRIM (all boundaries) the line's right end beyond the offset wall"
    Type-Command 'TRIM'; Type-Command ''; Type-Command "13.75',7'"; Type-Command ''
    Click 2 7
    Check ((Prop 'Type') -eq 'Line') "line selected (got '$(Prop 'Type')')"
    Check ((Prop 'End') -eq "12'-6`", 7'-0`"") "line trimmed to 12'-6`" (got '$(Prop 'End')')"
    Shot '05-line-grips'

    Step "Grip edit: click the line's start grip and type -1',7'"
    Click -2 7
    $log.Add("NOTE  after grip click: prompt '$(($main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'PromptText')))).Current.Name)'")
    Type-Command "-1',7'"
    Check ((Prop 'Start') -eq "-1'-0`", 7'-0`"") "line start moved by grip (got '$(Prop 'Start')')"
    Clear-Selection

    Step "FILLET radius 1' between the room's bottom and left walls (mouse picks)"
    Type-Command 'FILLET'; Type-Command 'R'; Type-Command "1'"
    Click 3 0; Click 0 3
    Click 6 0
    Check ((Prop 'Vertices') -eq '5') "room polyline has 5 vertices after fillet (got '$(Prop 'Vertices')')"
    Clear-Selection

    Step "ARRAY the circle: 1 row x 3 columns at 3'; then Ctrl+Z removes the copies in one step"
    Click 7 9
    Type-Command 'ARRAY'; Type-Command 'R'; Type-Command '1'; Type-Command '3'; Type-Command "3'"
    Check ((Prop 'Objects') -eq '6') "array added two circles (got '$(Prop 'Objects')')"
    Shot '06-array'
    $canvas.SetFocus(); Send '^z'
    Check ((Prop 'Objects') -eq '4') "Ctrl+Z removed both copies (got '$(Prop 'Objects')')"

    Step 'OSNAP: hover near the room corner 12'',14'' during LINE shows an Endpoint snap'
    Type-Command 'LINE'
    Hover 11.95 13.93
    Check ($info.Current.Name -like 'Endpoint*') "info strip shows Endpoint (got '$($info.Current.Name)')"
    Shot '07-osnap-endpoint'
    $canvas.SetFocus(); Send '{ESC}'

    Step 'Lock layer Walls: clicking the line no longer selects it; unlock'
    $lock = Find-Name $main 'Layer Walls locked'
    Click-Element $lock
    $lockState = (Find-Name $main 'Layer Walls locked').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
    Check ($lockState -eq 'On') "Lck toggle of Walls is on after the click (got $lockState; selection '$(Prop 'Selection')')"
    Click 2 7
    Check ((Prop 'Selection') -eq 'None') "locked line not selectable (got '$(Prop 'Selection')'; type '$(Prop 'Type')', layer '$(Prop 'Layer')')"
    Clear-Selection
    $lock = Find-Name $main 'Layer Walls locked'
    Click-Element $lock
    $lockState = (Find-Name $main 'Layer Walls locked').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
    Check ($lockState -eq 'Off') "Lck toggle of Walls is off again (got $lockState)"
    Click 2 7
    Check ((Prop 'Type') -eq 'Line') "unlocked line selectable again (got '$(Prop 'Type')')"
    Clear-Selection

    Step "ELLIPSE centre 6',11'6`" axis @3',0 other axis 1'; click its top to select it"
    Type-Command 'ELLIPSE'; Type-Command "6',11'6`""; Type-Command "@3',0"; Type-Command "1'"
    Check ((Prop 'Objects') -eq '5') "ellipse added (got '$(Prop 'Objects')')"
    Click 6 12.5
    Check ((Prop 'Type') -eq 'Ellipse') "ellipse selected by clicking its curve (got '$(Prop 'Type')')"
    Check ((Prop 'Major radius') -eq "3'-0`"" -and (Prop 'Minor radius') -eq "1'-0`"") "radii 3' and 1' (got '$(Prop 'Major radius')' / '$(Prop 'Minor radius')')"
    Shot '08-ellipse'
    Clear-Selection

    Step 'SAVE and inspect the file'
    Type-Command 'SAVE'
    Start-Sleep -Seconds 1
    $json = Get-Content $DrawingPath -Raw | ConvertFrom-Json
    Check (@($json.entities).Count -eq 5) "saved 5 entities (got $(@($json.entities).Count))"
    Check (@($json.entities | Where-Object type -eq 'ellipse').Count -eq 1) 'saved one ellipse'
    Check (@($json.layers | Where-Object name -eq 'Walls').Count -eq 1) 'saved layer Walls'
    Shot '09-m2-final'

    # ------------------------------------------------------------------ Milestone 3 (annotation, blocks, tabs)
    Step "TEXT at 1'6`",1'6`" height 6`": LIVING ROOM"
    Type-Command 'TEXT'; Type-Command "1'6`",1'6`""; Type-Command '6"'; Type-Command ''; Type-Command 'LIVING ROOM'; Type-Command ''
    Check ((Prop 'Objects') -eq '6') "text added (got '$(Prop 'Objects')')"
    Click 2.5 1.75
    Check ((Prop 'Type') -eq 'Text') "text selected by clicking inside its frame (got '$(Prop 'Type')')"
    Check ((Prop 'Contents') -eq 'LIVING ROOM') "contents LIVING ROOM (got '$(Prop 'Contents')')"
    Clear-Selection

    Step "DIMLINEAR on the room's right wall corners 12',0 and 12',14', line at 13'6`""
    Type-Command 'DLI'; Type-Command "12',0"; Type-Command "12',14'"; Type-Command "13'6`",7'"
    Check ((Prop 'Objects') -eq '7') "dimension added (got '$(Prop 'Objects')')"
    Click 13.5 3
    Check ((Prop 'Type') -eq 'Linear dimension') "dimension selected (got '$(Prop 'Type')')"
    Check ((Prop 'Measurement') -eq "14'-0`"") "measures 14'-0`" (got '$(Prop 'Measurement')')"
    Check ((Prop 'Associative') -eq 'Yes') "associative to the room (got '$(Prop 'Associative')')"
    Shot '10-dimension'
    Clear-Selection

    Step "MOVE the room @1',0: the dimension follows in the same undo step"
    Click 6 0
    Check ((Prop 'Type') -eq 'Polyline') "room selected (got '$(Prop 'Type')')"
    Type-Command 'MOVE'; Type-Command '0,0'; Type-Command "@1',0"
    Clear-Selection
    Click 14.5 3
    Check ((Prop 'Type') -eq 'Linear dimension') "dimension found at its new place (got '$(Prop 'Type')')"
    Check ((Prop 'Line location') -eq "14'-6`", 7'-0`"") "dimension line moved with the room (got '$(Prop 'Line location')')"
    Check ((Prop 'Measurement') -eq "14'-0`"") "still 14'-0`" (got '$(Prop 'Measurement')')"
    Clear-Selection
    $canvas.SetFocus(); Send '^z'
    Click 13.5 3
    Check ((Prop 'Line location') -eq "13'-6`", 7'-0`"") "one Ctrl+Z restores room and dimension (got '$(Prop 'Line location')')"
    Clear-Selection

    Step "HATCH solid by internal point 7',8': the circle above the wall line at 7' (the line crosses the circle's centre)"
    Type-Command 'H'; Type-Command 'P'; Type-Command 'S'; Type-Command 'I'; Type-Command "7',8'"; Type-Command ''
    Check ((Prop 'Objects') -eq '8') "hatch added (got '$(Prop 'Objects')')"
    Click 7 8.2
    Check ((Prop 'Type') -eq 'Hatch') "hatch selected (got '$(Prop 'Type')')"
    # The line crossing the circle is part of the boundary (D-049): the upper half is filled, with its computed outline.
    Check ((Prop 'Area') -eq '6.28 sq ft') "hatch area = half the circle, 6.28 sq ft (got '$(Prop 'Area')')"
    Check ((Prop 'Associative') -eq 'No') "a boundary made of two objects is not associative (got '$(Prop 'Associative')')"
    Shot '11-hatch'
    Clear-Selection

    Step "BLOCK Table from the ellipse (base 6',11'6`"), then INSERT Table at 6',3'"
    Type-Command 'B'; Type-Command 'Table'; Type-Command "6',11'6`""
    Click 6 12.5
    $canvas.SetFocus(); Send '{ENTER}'
    Check ((Prop 'Objects') -eq '8') "ellipse replaced by one reference (got '$(Prop 'Objects')')"
    Click 6 12.5
    Check ((Prop 'Type') -eq 'Block reference') "reference selected (got '$(Prop 'Type')')"
    Check ((Prop 'Block') -eq 'Table') "block Table (got '$(Prop 'Block')')"
    Clear-Selection
    Type-Command 'I'; Type-Command 'Table'; Type-Command "6',3'"
    Check ((Prop 'Objects') -eq '9') "second reference inserted (got '$(Prop 'Objects')')"
    Shot '12-blocks'

    Step 'NEW opens a second tab; its content stays separate; Ctrl+Tab switches; Ctrl+W closes it without saving'
    Type-Command 'NEW'
    $newDlg = Find-Window 'New drawing'
    Start-Sleep -Milliseconds 300; Send '{ENTER}'
    Start-Sleep -Milliseconds 500
    Check ((Prop 'Objects') -eq '0') "new tab is empty (got '$(Prop 'Objects')')"
    Check ($null -ne $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, 'Drawing tab Drawing3, active')))) 'tab Drawing3 is active'
    Type-Command 'LINE'; Type-Command '0,0'; Type-Command '10,0'; Type-Command ''
    Check ((Prop 'Objects') -eq '1') "line drawn in the new tab (got '$(Prop 'Objects')')"
    Shot '13-second-tab'
    $canvas.SetFocus(); Send '^{TAB}'
    Start-Sleep -Milliseconds 300
    Check ((Prop 'Objects') -eq '9') "first tab still has its 9 objects (got '$(Prop 'Objects')')"
    $canvas.SetFocus(); Send '^{TAB}'
    Start-Sleep -Milliseconds 300
    Check ((Prop 'Objects') -eq '1') "second tab still has its line (got '$(Prop 'Objects')')"
    $canvas.SetFocus(); Send '^w'
    $ask = Find-Window 'AxisCAD'
    Start-Sleep -Milliseconds 300; Send 'n'
    Start-Sleep -Milliseconds 500
    Check ((Prop 'Objects') -eq '9') "after closing the changed tab without saving, the first drawing is active (got '$(Prop 'Objects')')"
    Check ($null -eq $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, 'Close Drawing3')))) 'tab Drawing3 is gone'

    Step 'SAVE and inspect the M3 content in the file'
    Type-Command 'SAVE'
    Start-Sleep -Seconds 1
    $json = Get-Content $DrawingPath -Raw | ConvertFrom-Json
    $types = @($json.entities | ForEach-Object type)
    Check (@($json.entities).Count -eq 9) "saved 9 entities (got $(@($json.entities).Count))"
    Check ((@($types | Where-Object { $_ -eq 'text' }).Count -eq 1) -and (@($types | Where-Object { $_ -eq 'dimension' }).Count -eq 1) -and (@($types | Where-Object { $_ -eq 'hatch' }).Count -eq 1) -and (@($types | Where-Object { $_ -eq 'insert' }).Count -eq 2)) "saved text, dimension, hatch and two inserts (got $($types -join ', '))"
    Check ((@($json.blocks).Count -eq 1) -and ($json.blocks[0].name -eq 'Table')) 'saved block definition Table'
    Shot '14-m3-final'

    # ------------------------------------------------------------------ Milestone 4 (DXF and recovery)
    Step "EXPORT the drawing as DXF R2018 to $DxfPath; the report is shown before writing"
    Type-Command 'EXPORT'
    $null = Find-Window 'Export DXF'
    Start-Sleep -Milliseconds 500
    Send ($DxfPath -replace '([+^%~(){}\[\]])', '{$1}'); Send '{ENTER}'
    Start-Sleep -Seconds 1
    $report = Find-Window 'Export DXF'   # the report dialog (the file dialog has closed)
    $box = Find-Name $report 'Conversion report'
    $reportText = Get-Value $box
    Check ($reportText -match 'associativity not exported') 'export report discloses lost dimension/hatch associativity'
    Check (-not (Test-Path $DxfPath)) 'nothing is written before the report is accepted'
    Shot '15-export-report'
    Send '{ENTER}'
    Start-Sleep -Seconds 1
    Check (Test-Path $DxfPath) 'DXF file written after accepting'
    $dxfText = Get-Content $DxfPath -Raw
    Check ($dxfText -match '\$ACADVER\s+1\s+AC1032') 'file declares AC1032 (R2018)'
    Check ($dxfText -match '\$INSUNITS\s+70\s+2\b') 'file declares $INSUNITS 2 (feet)'
    Check (([regex]::Matches($dxfText, '(?m)^INSERT\s*$')).Count -ge 2) 'file holds the block references'

    Step 'IMPORT the DXF back: report, then a new tab with the same content and units'
    Type-Command 'IMPORT'
    $null = Find-Window 'Import DXF'
    Start-Sleep -Milliseconds 500
    Send ($DxfPath -replace '([+^%~(){}\[\]])', '{$1}'); Send '{ENTER}'
    Start-Sleep -Seconds 2
    $report = Find-Window 'Import DXF'
    $reportText = Get-Value (Find-Name $report 'Conversion report')
    Check ($reportText -match 'converted \(\d+ degraded\), 0 skipped') "import report: nothing skipped ($((($reportText -split "`n") | Select-String 'Objects:') -join ''))"
    Shot '16-import-report'
    Send '{ENTER}'
    Start-Sleep -Seconds 1
    $dxfName = [IO.Path]::GetFileNameWithoutExtension($DxfPath)
    Check ((Prop 'Objects') -eq '9') "imported drawing has 9 objects (got '$(Prop 'Objects')')"
    Check ((Prop 'Units') -eq 'ft') "imported units ft (got '$(Prop 'Units')')"
    Check ($null -ne $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, "Drawing tab $dxfName, active")))) 'imported drawing opens in its own active tab'
    Type-Command 'ZOOM'; Type-Command 'E'
    Shot '17-imported'

    Step 'Scenario F: change the imported drawing, wait for autosave, then end AxisCAD abruptly'
    Type-Command 'LINE'; Type-Command '0,0'; Type-Command "@3',3'"; Type-Command ''
    Check ((Prop 'Objects') -eq '10') "line added (got '$(Prop 'Objects')')"
    $deadline = (Get-Date).AddSeconds(15)
    do { Start-Sleep -Milliseconds 500; $copies = @(Get-ChildItem $RecoveryDir -Recurse -Filter '*.axcad' -ErrorAction SilentlyContinue) } while ($copies.Count -eq 0 -and (Get-Date) -lt $deadline)
    Check ($copies.Count -ge 1) "autosave copy written to the recovery folder ($($copies.Count) file(s))"
    $nativeHash = (Get-FileHash $DrawingPath).Hash
    $dxfHash = (Get-FileHash $DxfPath).Hash
    Stop-Process -Id $proc.Id -Force
    $proc.WaitForExit(5000) | Out-Null
    $log.Add('NOTE  AxisCAD stopped with Stop-Process -Force (simulated crash)')

    Step 'Restart: the recovery prompt offers the drawing; recover it into a new unsaved tab'
    Start-App
    $rec = Find-Window 'Recover drawings'
    Shot '18-recovery-prompt'
    $recoverButton = Find-Name $rec 'Recover selected'
    $recoverButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Seconds 1
    Check ((Prop 'Objects') -eq '10') "recovered drawing has the 10 objects including the unsaved line (got '$(Prop 'Objects')')"
    Check ($main.Current.Name -like "*(recovered)*$([char]0x2022)*") "recovered drawing is named '(recovered)' and unsaved ('$($main.Current.Name)')"
    Check ((Get-FileHash $DrawingPath).Hash -eq $nativeHash) 'the native drawing file is unchanged'
    Check ((Get-FileHash $DxfPath).Hash -eq $dxfHash) 'the DXF file is unchanged'
    Type-Command 'ZOOM'; Type-Command 'E'
    $zoomText = $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'ZoomText'))).Current.Name
    $unitsCombo = $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'UnitsCombo')))
    $unitsShown = @($unitsCombo.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection() | ForEach-Object { $_.Current.Name }) -join ','
    Check ($zoomText -like '* DIP/ft' -and $unitsShown -eq 'Feet') "status bar follows the recovered drawing: '$zoomText', units '$unitsShown'"
    Shot '19-recovered'

    # ------------------------------------------------------------------ Milestone 5 (layouts and plotting)
    Step 'New layout from the + tab: paper space opens with an empty A3 sheet'
    (Find-Name $main 'New layout').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 500
    Check ($null -ne $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, 'Layout tab Layout1, active')))) 'Layout1 tab is active'
    Check ((Prop 'Objects') -eq '0') "layout starts empty (got '$(Prop 'Objects')')"

    Step 'MVIEW 20,20 to 200,150 (paper mm in a foot drawing), then VPSCALE 1/4"=1''-0" on its left edge'
    Type-Command 'MVIEW'; Type-Command '20,20'; Type-Command '200,150'
    Check ((Prop 'Objects') -eq '1') "viewport created (got '$(Prop 'Objects')')"
    Type-Command 'VPSCALE'; Type-Command '20,80'; Type-Command '1/4"=1''-0"'
    Start-Sleep -Milliseconds 300
    $history = Get-Value (Find-Name $main 'Command history')
    Check ($history -match '1:48') "viewport scale reported as 1:48 ($((($history -split "`n") | Select-String '1:48' | Select-Object -Last 1) -join ''))"
    Shot '20-layout'

    Step 'PLOT the layout to a vector PDF through the plot dialog'
    $PdfPath = Join-Path ([IO.Path]::GetTempPath()) ("axiscad-plot-{0}.pdf" -f [guid]::NewGuid().ToString('N'))
    Type-Command 'PLOT'
    $plot = Find-Window "Plot $([char]0x2014) Layout1"
    Start-Sleep -Milliseconds 800
    $texts = @($plot.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | ForEach-Object { $_.Current.Name })
    Check (@($texts | Where-Object { $_ -match 'Paper A3, 420 . 297 mm landscape' -and $_ -match 'scale 1:1 \(layout\)' }).Count -eq 1) 'dialog summary: A3 420 x 297 landscape, 1:1 layout'
    Shot '21-plot-dialog' $plot
    (Find-Name $plot 'Plot').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Find-Window 'Save plot as PDF'
    Start-Sleep -Milliseconds 500
    Send ($PdfPath -replace '([+^%~(){}\[\]])', '{$1}'); Send '{ENTER}'
    $deadline = (Get-Date).AddSeconds(15)
    while (-not (Test-Path $PdfPath) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 300 }
    Start-Sleep -Milliseconds 500
    Check (Test-Path $PdfPath) 'PDF written'
    if (Test-Path $PdfPath) {
        $pdf = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($PdfPath))
        Check ($pdf.StartsWith('%PDF-1.4')) 'file is a PDF 1.4 document'
        $m = [regex]::Match($pdf, '/MediaBox \[0 0 ([\d.]+) ([\d.]+)\]')
        $w = [double]::Parse($m.Groups[1].Value, [Globalization.CultureInfo]::InvariantCulture) * 25.4 / 72
        $h = [double]::Parse($m.Groups[2].Value, [Globalization.CultureInfo]::InvariantCulture) * 25.4 / 72
        Check ($m.Success -and [math]::Abs($w - 420) -lt 0.01 -and [math]::Abs($h - 297) -lt 0.01) ("page is 420 x 297 mm (got {0:0.###} x {1:0.###})" -f $w, $h)
        Check (-not ($pdf -match '/Image|/Font')) 'no raster images or fonts: vector paths only'
        $statusText = @($main.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | ForEach-Object { $_.Current.Name } | Where-Object { $_ -like 'Saved axiscad-plot-*' })
        Check ($statusText.Count -ge 1) "status bar reports the saved PDF ($($statusText | Select-Object -First 1))"
        # Kept for the PDFIMPORT step; removed there and in the final cleanup.
    }

    Step 'PLOT the same layout to the Microsoft Print to PDF queue (a real Windows print driver) and measure its output'
    $DriverPdf = Join-Path $OutDir 'driver-print.pdf'
    if (Test-Path $DriverPdf) { Remove-Item $DriverPdf }
    Type-Command 'PLOT'
    $plot = Find-Window "Plot $([char]0x2014) Layout1"
    Start-Sleep -Milliseconds 800
    $targetCombo = Find-Name $plot 'Plot to'
    $targetCombo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); Start-Sleep -Milliseconds 500
    $items = $targetCombo.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)))
    $pdfQueue = @($items | Where-Object { $_.Current.Name -like 'Microsoft Print to PDF*' }) | Select-Object -First 1
    if (-not $pdfQueue) {
        $targetCombo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse()
        $log.Add('NOTE  Microsoft Print to PDF is not installed; driver check skipped')
        (Find-Name $plot 'Cancel').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    }
    else {
        $pdfQueue.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $targetCombo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse(); Start-Sleep -Milliseconds 400
        Check ((Find-Name $plot 'Plot').Current.Name -eq 'Plot' -and $null -ne $plot.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, "Print$([char]0x2026)")))) 'choosing a printer turns the button into Print...'
        (Find-Name $plot 'Plot').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        # Windows 11 shows its own print dialog in a system process, so no keystrokes are sent there: its buttons
        # and the driver's file dialog are operated only through UI Automation and messages to specific controls.
        $printDlg = $null
        $deadline = (Get-Date).AddSeconds(60)
        do {
            Start-Sleep -Milliseconds 400
            try { $printDlg = @($AE::RootElement.FindAll($TS::Children, [System.Windows.Automation.Condition]::TrueCondition)) | Where-Object { $_.Current.Name -match '(^|- )Print$' } | Select-Object -First 1 } catch { }
            if (-not $printDlg) { try { $printDlg = @($plot.FindAll($TS::Children, [System.Windows.Automation.Condition]::TrueCondition)) | Where-Object { $_.Current.Name -match 'Print$' -and $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::Window } | Select-Object -First 1 } catch { } }
        } while (-not $printDlg -and (Get-Date) -lt $deadline)
        if (-not $printDlg) { throw 'The print dialog did not appear.' }
        $log.Add("NOTE  print dialog: '$($printDlg.Current.Name)' [$($printDlg.Current.ClassName)]")
        $printButtonCond = New-Object System.Windows.Automation.AndCondition(
            (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, 'Print')),
            (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)))
        $deadline = (Get-Date).AddSeconds(20)
        do { Start-Sleep -Milliseconds 300; try { $printButton = $printDlg.FindFirst($TS::Descendants, $printButtonCond) } catch { } } while (-not ($printButton -and $printButton.Current.IsEnabled) -and (Get-Date) -lt $deadline)
        Start-Sleep -Milliseconds 800
        $printerShown = $printDlg.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, 'Microsoft Print to PDF')))
        Check ($null -ne $printerShown) 'system print dialog opens with Microsoft Print to PDF selected'
        $printButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        $saveAs = Find-TopWindow 'Save Print Output As' 30000
        Start-Sleep -Milliseconds 800
        $deadline = (Get-Date).AddSeconds(15)
        do {
            Start-Sleep -Milliseconds 300
            # Across processes the dialog's Win32 edit and buttons are exposed as panes (class Edit / Button).
            $nameBox = @($saveAs.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ClassNameProperty, 'Edit')))) | Where-Object { $_.Current.AutomationId -eq '1001' } | Select-Object -First 1
        } while (-not $nameBox -and (Get-Date) -lt $deadline)
        if (-not $nameBox) { throw "The driver's Save dialog has no file name box." }
        $saveButton = @($saveAs.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ClassNameProperty, 'Button')))) |
            Where-Object { $_.Current.AutomationId -eq '1' } | Select-Object -First 1
        # Window messages to these two controls only (WM_SETTEXT, BM_CLICK): no keystrokes go to another process.
        [void][UiNative]::SendMessage([IntPtr]$nameBox.Current.NativeWindowHandle, 0x000C, [IntPtr]::Zero, $DriverPdf)
        Start-Sleep -Milliseconds 300
        [void][UiNative]::SendMessage([IntPtr]$saveButton.Current.NativeWindowHandle, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero)
        $deadline = (Get-Date).AddSeconds(60)
        $size = -1
        do {
            Start-Sleep -Milliseconds 700
            $now = if (Test-Path $DriverPdf) { (Get-Item $DriverPdf).Length } else { -1 }
            $stable = ($now -gt 0 -and $now -eq $size); $size = $now
        } while (-not $stable -and (Get-Date) -lt $deadline)
        Check $stable "driver wrote its PDF ($size bytes)"
        $statusText = @($main.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) | ForEach-Object { $_.Current.Name } | Where-Object { $_ -like 'Plot sent to the*print queue*' })
        Check ($statusText.Count -ge 1) "status reports queue submission, not printing ($($statusText | Select-Object -First 1))"
        $testProject = Join-Path $PSScriptRoot '..\tests\AxisCAD.Plotting.Tests\AxisCAD.Plotting.Tests.csproj'
        $env:AXISCAD_DRIVER_PDF = $DriverPdf
        $testOut = & dotnet test $testProject -c Debug --no-build -- --filter-class '*DriverOutputTests' 2>&1 | Out-String
        Remove-Item Env:AXISCAD_DRIVER_PDF
        Check ($testOut -match 'succeeded: 1' -and $testOut -match 'failed: 0' -and $testOut -notmatch 'skipped: 1') "driver PDF: A3 420 x 297 mm page, 12 ft wall = 76.2 mm and 13 ft wall = 82.55 mm (DriverOutputTests)"
        if ($testOut -notmatch 'succeeded: 1') { $log.Add("NOTE  $($testOut -replace "`r?`n", ' | ')") }
    }

    Step 'Back to the Model tab: model space and its 10 objects return'
    (Find-Name $main 'Model space tab').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 500
    Check ((Prop 'Objects') -eq '10') "model space shows its 10 objects (got '$(Prop 'Objects')')"
    Shot '22-model-again'

    # ------------------------------------------------------------------ Milestone 6 (core gaps)
    Step 'Recent drawings: the list written before the forced stop survives the restart'
    (Find-Name $main 'Recent drawings').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $recentItem = $null
    try { $recentItem = Find-Window "Recent drawing $([IO.Path]::GetFileName($DrawingPath))" 5000 } catch { }
    Check ($null -ne $recentItem) 'Recent menu lists the saved drawing'
    $recentDxf = $null
    try { $recentDxf = Find-Window "Recent drawing $([IO.Path]::GetFileName($DxfPath))" 2000 } catch { }
    Check ($null -ne $recentDxf) 'Recent menu lists the imported DXF'
    Shot '23-recent'
    Send '{ESC}'
    Start-Sleep -Milliseconds 300
    Check (Test-Path $PrefsPath) 'preferences written to the private file'

    Step 'LAYER LT: layer Walls drawn Dashed; LTSCALE 48'
    Type-Command 'LAYER'; Type-Command 'LT'; Type-Command 'Walls'; Type-Command 'dashed'; Type-Command ''
    $wallsRow = @($main.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Custom))) | Where-Object { $_.Current.Name -like 'Layer Walls*linetype Dashed*' })
    if ($wallsRow.Count -eq 0) { $wallsRow = @($main.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -like 'Layer Walls*linetype Dashed*' }) }
    Check ($wallsRow.Count -ge 1) "layer panel shows Walls with linetype Dashed ($($wallsRow | ForEach-Object { $_.Current.Name } | Select-Object -First 1))"
    # Patterns are in mm (D-032): a 12 mm dash in a foot drawing needs LTSCALE 48 (1/4"=1'-0") to read at plan size.
    Type-Command 'LTSCALE'; Type-Command '48'
    Check ((Prop 'Linetype scale') -eq '48') "drawing linetype scale 48 (got '$(Prop 'Linetype scale')')"
    Shot '24-dashed-walls'

    Step 'PRECISION 32: the feet drawing shows lengths to 1/32 inch; D restores the default'
    Type-Command 'PRECISION'; Type-Command '32'
    Check ((Prop 'Precision') -eq '1/32 inch') "inspector precision 1/32 inch (got '$(Prop 'Precision')')"
    Type-Command 'PREC'; Type-Command 'D'
    Check ((Prop 'Precision') -eq '1/16 inch') "default precision 1/16 inch again (got '$(Prop 'Precision')')"

    Step 'LAYER LW Walls 2 mm, then LWT shows the weight on screen (pixel count of the canvas)'
    Type-Command 'LAYER'; Type-Command 'LW'; Type-Command 'Walls'; Type-Command '2'; Type-Command 'NP'; Type-Command 'Walls'; Type-Command ''
    $wallsRow = @($main.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -like 'Layer Walls*lineweight 2 mm*not plotted*' })
    Check ($wallsRow.Count -ge 1) "layer panel shows Walls with lineweight 2 mm, not plotted ($($wallsRow | ForEach-Object { $_.Current.Name } | Select-Object -First 1))"
    Type-Command 'LAYER'; Type-Command 'P'; Type-Command 'Walls'; Type-Command ''
    $lwt = Find-Name $main 'Show lineweights'
    $toggle = $lwt.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    Check ($toggle.Current.ToggleState -eq 'Off') 'LWT is off by default'
    $inkOff = Measure-CanvasInk
    $lwt.SetFocus(); Send ' '
    Check ($toggle.Current.ToggleState -eq 'On') 'LWT toggled on from the keyboard (Space)'
    $inkOn = Measure-CanvasInk
    Shot '24b-lineweights'
    Check ($inkOn -gt ($inkOff * 1.5) -and $inkOn -gt ($inkOff + 500)) "lineweights widen the walls on screen (ink pixels $inkOff off, $inkOn on)"
    $lwt.SetFocus(); Send ' '
    $inkBack = Measure-CanvasInk
    Check ($toggle.Current.ToggleState -eq 'Off' -and [Math]::Abs($inkBack - $inkOff) -le [Math]::Max(50, $inkOff * 0.02)) "LWT off draws hairlines again (ink pixels $inkBack)"
    # Screen readers and voice control use UI Automation's Toggle; it must act like a click, not only flip the button.
    $toggle.Toggle()
    $inkUia = Measure-CanvasInk
    Check ($toggle.Current.ToggleState -eq 'On' -and $inkUia -gt ($inkOff + 500)) "UI Automation Toggle turns LWT on and widens the walls (ink pixels $inkUia)"
    $toggle.Toggle()
    Check ($toggle.Current.ToggleState -eq 'Off') 'and Toggle again turns it off'
    $grid = (Find-Name $main 'GRID F7').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    $gridInk = Measure-CanvasInk
    $grid.Toggle()
    $noGridInk = Measure-CanvasInk
    $gridStatus = $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'StatusMessage'))).Current.Name
    Check ($grid.Current.ToggleState -eq 'Off' -and $noGridInk -lt $gridInk -and $gridStatus -eq 'Grid off') "UI Automation Toggle turns the grid off (status '$gridStatus', ink pixels $gridInk -> $noGridInk)"
    $grid.Toggle()
    $gridStatus = $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'StatusMessage'))).Current.Name
    Check ($grid.Current.ToggleState -eq 'On' -and $gridStatus -eq 'Grid on') "and Toggle again turns it back on (status '$gridStatus')"

    Step 'Screen-reader live region: prompts, results and errors are announced (D-055)'
    function Get-Announcement {
        Start-Sleep -Milliseconds 300
        $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'ScreenReaderAnnouncement'))).Current.Name
    }
    $said = Get-Announcement
    Check ($said -eq 'Grid on.') "the grid toggle is announced ('$said')"
    Type-Command 'LINE'
    $said = Get-Announcement
    Check ($said -like '*first point*' -and $said -notlike '*LINE*') "starting LINE announces its prompt, not the typed command ('$said')"
    Type-Command 'abc'
    $said = Get-Announcement
    Check ($said -like '*abc*' -and $said -like '*point*') "a bad point is announced ('$said')"
    Type-Command '0,0'
    $said = Get-Announcement
    Check ($said -like '*next point*' -and $said -notlike '*abc*') "a good point moves on to the next prompt ('$said')"
    (Find-Name $main 'Drawing canvas').SetFocus(); Send '{ESC}'
    $said = Get-Announcement
    Check ($said -like '*Select objects or type a command*') "Escape announces the command is over ('$said')"

    Step 'Keyboard: grouped Tab stops, arrow keys inside groups, F6 between areas (D-056)'
    function Get-FocusName { Start-Sleep -Milliseconds 150; $f = $AE::FocusedElement; if ($f) { $f.Current.Name } else { '<none>' } }
    (Find-Name $main 'Drawing canvas').SetFocus()
    $stops = New-Object System.Collections.Generic.List[string]
    for ($i = 0; $i -lt 150; $i++) {
        Send '{TAB}'
        $name = Get-FocusName
        if ($name -eq 'Drawing canvas') { break }
        $stops.Add($name)
    }
    $log.Add("NOTE  Tab cycle ($($stops.Count) stops): " + ($stops -join ' | '))
    $toLine = $stops.IndexOf('Line') + 1
    Check ($stops.Count -gt 10 -and $stops.Count -le 60) "one Tab cycle returns to the canvas in $($stops.Count) stops (91 before)"
    Check ($toLine -gt 0 -and $toLine -le 35) "the toolbar's Line button is $toLine Tabs from the canvas"
    $layerToggles = @($stops | Where-Object { $_ -like 'Layer * shown' }).Count
    Check ($layerToggles -eq 1) "only the highlighted layer's toggles are Tab stops ($layerToggles 'shown' toggles in the cycle)"
    Check (@($stops | Where-Object { $_ -in 'Open drawing', 'Save drawing', 'SNAP F9', 'ORTHO F8', 'Rename layer' }).Count -eq 0) 'quick access, status-bar toggles and layer buttons are one Tab stop each'

    (Find-Name $main 'Drawing canvas').SetFocus()
    Send '{F6}'
    $first = Get-FocusName
    $said = Get-Announcement
    Check ($first -eq 'Command line' -and $said -eq 'Command line.') "F6 from the drawing goes to the command line and says so ('$first', '$said')"
    $areas = New-Object System.Collections.Generic.List[string]
    for ($i = 0; $i -lt 12; $i++) {
        Send '{F6}'
        $name = Get-FocusName
        $areas.Add($name)
        if ($name -eq 'Drawing canvas') { break }
    }
    $log.Add('NOTE  F6 cycle: Command line | ' + ($areas -join ' | '))
    Check ($areas[-1] -eq 'Drawing canvas' -and $areas.Count -le 9) "F6 visits every area and comes back to the drawing ($($areas.Count + 1) presses)"
    Check (($areas -contains 'Model space tab, active') -and ($areas -contains 'New drawing') -and @($areas | Where-Object { $_ -like 'Drawing tab *, active' }).Count -eq 1 -and @($areas | Where-Object { $_ -like 'Layer *' }).Count -eq 1) 'F6 lands on the open layout tab, quick access, the open drawing tab and the highlighted layer'
    Send '+{F6}'
    $back = Get-FocusName
    Check ($back -like 'Drawing tab *, active') "Shift+F6 from the drawing goes back to the drawing tabs ('$back')"
    (Find-Name $main 'New drawing').SetFocus()
    Send '{RIGHT}'
    $right = Get-FocusName
    Send '{TAB}'
    $after = Get-FocusName
    Check ($right -eq 'Open drawing' -and $after -notin 'Recent drawings', 'Save drawing', 'Open drawing') "arrow keys move inside quick access ('$right'); Tab leaves it ('$after')"
    $plotToggle = (Find-Name $main 'Layer 0 plotted').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    $plotToggle.Toggle(); Start-Sleep -Milliseconds 300
    $plotState = (Find-Name $main 'Layer 0 plotted').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
    # The Undo button names the last edit, so this proves the layer changed (the status bar may already show an autosave).
    $undoHelp = (Find-Name $main 'Undo').Current.HelpText
    Check ($plotState -eq 'Off' -and $undoHelp -like '*Do not plot layer*') "UI Automation Toggle on a layer's Plt toggle edits the layer (Undo: '$undoHelp')"
    (Find-Name $main 'Layer 0 plotted').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle(); Start-Sleep -Milliseconds 300
    $plotState = (Find-Name $main 'Layer 0 plotted').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
    Check ($plotState -eq 'On') 'and Toggle again makes it plotted again'
    (Find-Name $main 'Drawing canvas').SetFocus()

    Step 'Drawing for screen readers: summary, one item per object in view, select by UI Automation (D-057)'
    Type-Command 'ZOOM'; Type-Command 'E'
    Start-Sleep -Milliseconds 1200
    $canvasEl = Find-Name $main 'Drawing canvas'
    function Get-Items { @($canvasEl.FindAll($TS::Children, [System.Windows.Automation.Condition]::TrueCondition)) }
    $summary = $canvasEl.Current.HelpText
    $items = Get-Items
    $log.Add("NOTE  canvas summary: $summary")
    Check ($summary -match '^(Model space|Layout .+)\. \d+ objects?, \d+ in view\.' -and $items.Count -gt 0) "the canvas gives a summary ('$summary') and lists $($items.Count) objects"
    $first = $items[0].Current
    $log.Add("NOTE  first item: $($first.Name)")
    $cr = $canvasEl.Current.BoundingRectangle
    $ir = $first.BoundingRectangle
    Check ($first.ControlType -eq [System.Windows.Automation.ControlType]::ListItem -and $first.Name -match '^[A-Z][A-Za-z ]+, layer .+\. ' -and -not $ir.IsEmpty -and $ir.Left -ge ($cr.Left - 1) -and $ir.Right -le ($cr.Right + 1)) "an item names the object, its layer and values, and lies on the canvas ('$($first.Name)')"
    $items[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $said = Get-Announcement
    $isSel = $items[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected
    $selCount = $canvasEl.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection().Count
    Check ($isSel -and $selCount -eq 1 -and $said -like 'Selected: *') "selecting an item selects the object and reads it out ('$said')"
    (Find-Name $main 'Drawing canvas').SetFocus(); Send '{ESC}'
    $said = Get-Announcement
    Check ($said -eq 'Selection cleared.') "Esc clears the selection and says so ('$said')"
    $flat = @(Get-Items | Where-Object { $_.Current.BoundingRectangle.IsEmpty }).Count
    Check ($flat -eq 0) "every item has a rectangle, flat lines included ($flat without)"
    (Find-Name $main 'Drawing canvas').SetFocus(); Send '^a'
    $said = Get-Announcement
    Check ($said -match '^\d+ selected: ' -and $said -notmatch 'objects? selected') "Ctrl+A says the selection once ('$said')"
    (Find-Name $main 'Drawing canvas').SetFocus(); Send '{ESC}'
    $draftTab = (Find-Name $main 'Draft tab').Current
    Check ($draftTab.ControlType -eq [System.Windows.Automation.ControlType]::TabItem) "toolbar tabs are tab items for screen readers ($($draftTab.LocalizedControlType))"
    (Find-Name $main 'Layer colour').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 1200
    $field = $AE::FocusedElement.Current
    Check ($field.Name -like 'Colour for *' -and $field.HelpText -like '*#RRGGBB*') "the Layer colour field carries its format hint ('$($field.Name)', help '$($field.HelpText)')"
    Send 'zzz{ENTER}'
    Start-Sleep -Milliseconds 400
    $colourDialog = $main.FindFirst($TS::Children, (New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, 'Layer colour')), (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window)))))
    $errorShown = if ($colourDialog) { @($colourDialog.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -like 'Enter Foreground or a colour*' }).Count } else { 0 }
    Check ($errorShown -ge 1) 'a rejected colour shows its error in the dialog'
    Send '{ESC}'; Start-Sleep -Milliseconds 500
    Check (-not $main.FindFirst($TS::Children, (New-Object System.Windows.Automation.AndCondition((New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, 'Layer colour')), (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window)))))) 'Esc closes it without a change'
    $before = (Get-Items).Count
    Type-Command 'LINE'; Type-Command '0,0'; Type-Command '@1,1'; Type-Command ''
    Type-Command 'ZOOM'; Type-Command 'E'
    Start-Sleep -Milliseconds 1200
    $after = (Get-Items).Count
    Check ($before -lt 300 -and $after -eq $before + 1) "a new line appears as a new item ($before -> $after)"
    (Find-Name $main 'Drawing canvas').SetFocus(); Send '^z'
    Start-Sleep -Milliseconds 1200
    $undone = (Get-Items).Count
    Check ($undone -eq $before) "and goes again on undo ($undone)"

    Step 'OSNAP button menu: Shift+F10 lists all 14 snaps; ticking Extension turns it on, then off again'
    $osnap = Find-Name $main 'OSNAP F3'
    Check ($osnap.Current.HelpText -like '*Shift+F10*') "the OSNAP button says how to open its menu ('$($osnap.Current.HelpText)')"
    $osnap.SetFocus(); Send '+{F10}'; Start-Sleep -Milliseconds 500
    $snapMenu = Find-Window 'Object snap modes'
    $snapItems = @($snapMenu.FindAll($TS::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -like 'Snap *' })
    Check ($snapItems.Count -eq 14) "the menu lists 14 snaps (got $($snapItems.Count))"
    $extItem = Find-Name $snapMenu 'Snap Extension'
    $extToggle = $extItem.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    Check ($extToggle.Current.ToggleState -eq 'Off') 'Extension is off by default'
    $insToggle = (Find-Name $snapMenu 'Snap Insertion').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    Check ($insToggle.Current.ToggleState -eq 'On') 'Insertion is on by default'
    $extItem.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 300
    $statusEl = $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'StatusMessage')))
    Check ($extToggle.Current.ToggleState -eq 'On' -and $statusEl.Current.Name -like 'Object snap modes:*Extension*') "ticking Extension turns it on and says so ('$($statusEl.Current.Name)')"
    $extItem.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 300
    Check ($extToggle.Current.ToggleState -eq 'Off' -and $statusEl.Current.Name -notlike '*Extension*') 'ticking it again turns it off'
    Send '{ESC}'; Start-Sleep -Milliseconds 300

    Step "XLINE Horizontal through 0,20': an unbounded construction line"
    Type-Command 'XLINE'; Type-Command 'H'; Type-Command "0,20'"; Type-Command ''
    Check ((Prop 'Objects') -eq '11') "construction line added (got '$(Prop 'Objects')')"

    Step 'Ctrl+A selects every object in the space'
    $canvas = Find-Name $main 'Drawing canvas'
    $canvas.SetFocus(); Send '^a'
    Start-Sleep -Milliseconds 300
    Check ((Prop 'Selection') -eq '11 objects') "Ctrl+A selected 11 objects (got '$(Prop 'Selection')')"
    Clear-Selection

    Step "PEDIT the room: insert a vertex on the right wall at 12',10'"
    Type-Command 'PEDIT'; Type-Command "12',10'"
    $promptEl = $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'PromptText')))
    Check ($promptEl.Current.Name -like 'Polyline with 5 vertices*') "PEDIT picked the 5-vertex room (prompt '$($promptEl.Current.Name)')"
    Type-Command 'I'; Type-Command "12',10'"
    Start-Sleep -Milliseconds 200
    Check ($promptEl.Current.Name -like 'Polyline with 6 vertices*') "vertex inserted (prompt '$($promptEl.Current.Name)')"
    Type-Command ''

    Step "PAN 0,0 to @2',0 moves the view, not the drawing"
    Type-Command 'PAN'; Type-Command '0,0'; Type-Command "@2',0"
    Check ((Prop 'Objects') -eq '11') "PAN left the objects alone (got '$(Prop 'Objects')')"
    $history = Get-Value (Find-Name $main 'Command history')
    Check ($history -match 'Linetype scale set to 48\.') 'history reports the linetype scale change'
    Shot '25-m6'

    Step 'Toolbar: Line from the Draft tab, the Annotate tab, the layer panel toggle and hiding the toolbar'
    function Test-Shown([string]$name) {
        $e = $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name)))
        [bool]($e -and -not $e.Current.IsOffscreen)
    }
    $lineButton = Find-Name $main 'Line'
    $lineToggle = $lineButton.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    $lineButton.SetFocus(); Send ' '
    Start-Sleep -Milliseconds 300
    $toolName = $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'ToolNameText')))
    Check ($lineToggle.Current.ToggleState -eq 'On' -and $toolName.Current.Name -eq 'LINE') "the Line button starts LINE and shows pressed (tool '$($toolName.Current.Name)')"
    Type-Command ''
    Check ($lineToggle.Current.ToggleState -eq 'Off') 'the Line button is released when LINE ends'
    $lineToggle.Toggle(); Start-Sleep -Milliseconds 300
    Check ($lineToggle.Current.ToggleState -eq 'On' -and $toolName.Current.Name -eq 'LINE') "UI Automation Toggle on the Line button starts LINE (tool '$($toolName.Current.Name)')"
    $lineToggle.Toggle(); Start-Sleep -Milliseconds 300
    Check ($lineToggle.Current.ToggleState -eq 'Off' -and $toolName.Current.Name -ne 'LINE') "and Toggle again cancels it (tool '$($toolName.Current.Name)')"
    (Find-Name $main 'Annotate tab').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 300
    Check ((Test-Shown 'Hatch') -and -not (Test-Shown 'Line')) 'the Annotate tab shows the annotation tools instead of the drawing tools'
    Shot '25b-toolbar-annotate'
    (Find-Name $main 'Draft tab').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $panelButton = Find-Name $main 'Layer panel'
    $panelButton.SetFocus(); Send ' '
    Start-Sleep -Milliseconds 300
    Check (-not (Test-Shown 'New layer')) 'the Layer panel button hides the properties and layers panel'
    $panelButton.SetFocus(); Send ' '
    Start-Sleep -Milliseconds 300
    Check (Test-Shown 'New layer') 'pressed again, it shows the panel'
    # Screen readers and voice control use UI Automation's Toggle, which raises no Click.
    $panelToggle = $panelButton.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    $panelToggle.Toggle(); Start-Sleep -Milliseconds 300
    Check ((-not (Test-Shown 'New layer')) -and $panelToggle.Current.ToggleState -eq 'Off') 'UI Automation Toggle (as a screen reader does) hides the panel'
    $panelToggle.Toggle(); Start-Sleep -Milliseconds 300
    Check ((Test-Shown 'New layer') -and $panelToggle.Current.ToggleState -eq 'On') 'and Toggle again shows it'
    (Find-Name $main 'Hide toolbar').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 300
    Check (-not (Test-Shown 'Line') -and (Test-Shown 'Draft tab')) 'Hide toolbar leaves only the tabs'
    (Find-Name $main 'Show toolbar').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 300
    Check (Test-Shown 'Line') 'Show toolbar brings the tools back'

    Step 'Toolbar colour list: pick 93,187,99 for the selection, then Ctrl+Z'
    $colorList = Find-Name $main 'Object colour'
    Check (-not $colorList.Current.IsEnabled) 'the colour list is disabled with nothing selected'
    $canvas = Find-Name $main 'Drawing canvas'
    $canvas.SetFocus(); Send '^a'
    Start-Sleep -Milliseconds 300
    $colorList.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    Start-Sleep -Milliseconds 300
    (Find-Name $colorList 'Colour 93,187,99').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $colorList.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse()
    Start-Sleep -Milliseconds 400
    # The inspector rebuilds its rows after every change, so look its colour field up afresh each time.
    function Get-InspectorColour {
        $f = $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.AndCondition(
            (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, 'Colour')),
            (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::ComboBox)))))
        if ($f) { $f.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value } else { '<no colour field>' }
    }
    $shown = Get-InspectorColour
    Check ($shown -eq '#5DBB63') "the selection's colour is now #5DBB63 (inspector shows '$shown')"
    Shot '25c-toolbar-colour'
    $canvas.SetFocus(); Send '^z'
    Start-Sleep -Milliseconds 300
    $shown = Get-InspectorColour
    Check ($shown -ne '#5DBB63') "one Ctrl+Z undoes the colour change (inspector shows '$shown')"
    Clear-Selection

    Step 'Toolbar Symbols: place the North arrow symbol as a block, then Ctrl+Z removes it and its definition'
    $before = Prop 'Objects'
    (Find-Name $main 'Annotate tab').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 300
    Check (Test-Shown 'Insert from file') 'the Blocks group offers Insert from file'
    (Find-Name $main 'Symbols').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $symbolItem = $null
    try { $symbolItem = Find-Window 'Symbol North arrow' 5000 } catch { }
    Check ($null -ne $symbolItem) 'the Symbols menu lists North arrow'
    if ($symbolItem) {
        $symbolItem.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 400
        Type-Command "3',3'"
        $history = Get-Value (Find-Name $main 'Command history')
        Check ($history -match "Block 'North arrow' inserted\.") 'history reports the inserted symbol'
        Check ([int](Prop 'Objects') -eq [int]$before + 1) "one reference added (objects $before -> $(Prop 'Objects'))"
        Shot '25d-symbol'
        $canvas.SetFocus(); Send '^z'
        Start-Sleep -Milliseconds 300
        Check ((Prop 'Objects') -eq $before) "one Ctrl+Z removes the symbol (objects $(Prop 'Objects'))"
    }

    Step 'INSERTFILE: the saved room drawing placed as a block named after its file, then Ctrl+Z'
    Type-Command 'INSERTFILE'
    $null = Find-Window 'Insert drawing as a block'
    Start-Sleep -Milliseconds 500
    Send ($DrawingPath -replace '([+^%~(){}\[\]])', '{$1}'); Send '{ENTER}'
    Start-Sleep -Seconds 1
    Type-Command "20',3'"
    $fileBlock = [IO.Path]::GetFileNameWithoutExtension($DrawingPath)
    $history = Get-Value (Find-Name $main 'Command history')
    Check ($history -match ("Block '" + [regex]::Escape($fileBlock) + "' inserted\.")) "history reports block '$fileBlock' inserted"
    Check ([int](Prop 'Objects') -eq [int]$before + 1) "one reference added for the whole drawing (objects $before -> $(Prop 'Objects'))"
    Shot '25e-insert-file'
    $canvas.SetFocus(); Send '^z'
    Start-Sleep -Milliseconds 300
    Check ((Prop 'Objects') -eq $before) "one Ctrl+Z removes it (objects $(Prop 'Objects'))"

    Step 'PDFIMPORT: the layout plotted earlier comes back as separate objects at 1:1 paper size, then Ctrl+Z'
    if ($PdfPath -and (Test-Path $PdfPath)) {
        Type-Command 'PDFIMPORT'
        $null = Find-Window 'Choose a PDF to import'
        Start-Sleep -Milliseconds 500
        Send ($PdfPath -replace '([+^%~(){}\[\]])', '{$1}'); Send '{ENTER}'
        $pdfDialog = Find-Window 'Import PDF'
        Start-Sleep -Milliseconds 300
        $scaleBox = Find-Name $pdfDialog 'Scale denominator'
        Check ((Get-Value $scaleBox) -eq '1') "the scale starts at 1 (got '$(Get-Value $scaleBox)')"
        Shot '25f-pdf-dialog' $pdfDialog
        (Find-Name $pdfDialog 'Import').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Seconds 2
        $pdfReport = $null
        try { $pdfReport = Find-Window 'Import PDF' 2000 } catch { }
        if ($pdfReport) {
            $log.Add("NOTE  PDF import report: " + ((Get-Value (Find-Name $pdfReport 'Conversion report')) -replace "`r?`n", ' | '))
            (Find-Name $pdfReport 'Place page').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            Start-Sleep -Milliseconds 500
        }
        Type-Command "40',0"
        $history = Get-Value (Find-Name $main 'Command history')
        $placed = [regex]::Match($history, "(\d+) objects? placed from 'axiscad-plot-")
        Check ($placed.Success -and [int]$placed.Groups[1].Value -gt 0) "history reports the placed PDF objects ($($placed.Value))"
        Check ([int](Prop 'Objects') -gt [int]$before) "objects added (objects $before -> $(Prop 'Objects'))"
        Shot '25g-pdf-import'
        $canvas.SetFocus(); Send '^z'
        Start-Sleep -Milliseconds 300
        Check ((Prop 'Objects') -eq $before) "one Ctrl+Z removes the whole page (objects $(Prop 'Objects'))"
        Remove-Item $PdfPath -ErrorAction SilentlyContinue
    }
    else { Check $false 'the plotted PDF from the earlier step is available' }
    (Find-Name $main 'Draft tab').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()

    Step "Toolbar Leader: arrow at the room corner 12',14', landing 9',11' (note on the left), a two-line note in the editor, then Ctrl+Z"
    $before = Prop 'Objects'
    (Find-Name $main 'Annotate tab').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 300
    $leaderStyleList = Find-Name $main 'Current leader style'
    Check ($leaderStyleList.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()[0].Current.Name -eq 'Standard') 'the Leaders group shows the current leader style, Standard'
    Check ((Test-Shown 'Add leader') -and (Test-Shown 'Remove leader') -and (Test-Shown 'Leader style')) 'the Leaders group shows Add leader, Remove leader and Leader style'
    $leaderButton = Find-Name $main 'Leader'
    $leaderButton.SetFocus(); Send ' '
    Start-Sleep -Milliseconds 300
    Type-Command "12',14'"; Type-Command "9',11'"
    $noteDialog = Find-Window 'MLEADER'
    $noteBox = $noteDialog.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'ContentBox')))
    $noteBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue("BEAM B1`r`nSEE DETAIL 4")
    Shot '25h-leader-note' $noteDialog
    (Find-Name $noteDialog 'OK').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 500
    Check ([int](Prop 'Objects') -eq [int]$before + 1) "one leader added (objects $before -> $(Prop 'Objects'))"
    Reset-ClickView
    Click 8.5 11
    Check ((Prop 'Type') -eq 'Leader') "the leader is selected by clicking its landing (got '$(Prop 'Type')')"
    Check ((Prop 'Contents') -eq 'BEAM B1\PSEE DETAIL 4') "contents keep both lines (got '$(Prop 'Contents')')"
    Shot '25i-leader'
    Clear-Selection
    $canvas = Find-Name $main 'Drawing canvas'
    $canvas.SetFocus(); Send '^z'
    Start-Sleep -Milliseconds 300
    Check ((Prop 'Objects') -eq $before) "one Ctrl+Z removes the leader (objects $(Prop 'Objects'))"

    Step "Toolbar Ordinate at the room corner 12',14' (leader up to 12',17'), then Continue from it to 16',14', then two Ctrl+Z"
    Check ((Test-Shown 'Arc length') -and (Test-Shown 'Ordinate') -and (Test-Shown 'Baseline') -and (Test-Shown 'Continue') -and (Test-Shown 'Quick dim') -and (Test-Shown 'Align')) 'the Annotate tab shows Arc length, Ordinate, Baseline, Continue, Quick dim and Align'
    $ordButton = Find-Name $main 'Ordinate'
    $ordButton.SetFocus(); Send ' '
    Start-Sleep -Milliseconds 300
    Type-Command "12',14'"; Type-Command "12',17'"
    Start-Sleep -Milliseconds 300
    Check ([int](Prop 'Objects') -eq [int]$before + 1) "one ordinate dimension added (objects $before -> $(Prop 'Objects'))"
    $history = Get-Value (Find-Name $main 'Command history')
    Check ($history -match 'Ordinate dimension: ') 'history reports the ordinate dimension and its value'
    $contButton = Find-Name $main 'Continue'
    $contButton.SetFocus(); Send ' '
    Start-Sleep -Milliseconds 300
    Type-Command "12',15'"; Type-Command "16',14'"; Type-Command ''
    Start-Sleep -Milliseconds 300
    Check ([int](Prop 'Objects') -eq [int]$before + 2) "Continue adds a second ordinate (objects $before -> $(Prop 'Objects'))"
    Shot '25j-ordinate'
    $canvas.SetFocus(); Send '^z'; Start-Sleep -Milliseconds 300; Send '^z'
    Start-Sleep -Milliseconds 300
    Check ((Prop 'Objects') -eq $before) "two Ctrl+Z remove both (objects $(Prop 'Objects'))"
    (Find-Name $main 'Draft tab').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()

    Step "Toolbar Spline through 15',2' 17',5' 19',2' 21',5', select it by clicking its middle fit point, then Ctrl+Z"
    Start-Sleep -Milliseconds 300
    Check ((Test-Shown 'Spline') -and (Test-Shown 'Donut') -and (Test-Shown 'Revision cloud') -and (Test-Shown 'Wipeout') -and (Test-Shown 'Lengthen')) 'the Draft tab shows Spline, Donut, Revision cloud, Wipeout and Lengthen'
    $splineButton = Find-Name $main 'Spline'
    $splineButton.SetFocus(); Send ' '
    Start-Sleep -Milliseconds 300
    Type-Command "15',2'"; Type-Command "17',5'"; Type-Command "19',2'"; Type-Command "21',5'"; Type-Command ''
    Start-Sleep -Milliseconds 300
    Check ([int](Prop 'Objects') -eq [int]$before + 1) "one spline added (objects $before -> $(Prop 'Objects'))"
    Click 17 5
    Check ((Prop 'Type') -eq 'Spline') "the spline is selected by clicking it (got '$(Prop 'Type')')"
    Check ((Prop 'Fit points') -eq '4') "the inspector shows 4 fit points (got '$(Prop 'Fit points')')"
    Shot '25k-spline'
    Clear-Selection
    $canvas.SetFocus(); Send '^z'
    Start-Sleep -Milliseconds 300
    Check ((Prop 'Objects') -eq $before) "one Ctrl+Z removes the spline (objects $(Prop 'Objects'))"

    Step "TABLE 2 x 2 at 15',2' (columns 2', text 3`"), type two cells, FIND Qty -> Count, then four Ctrl+Z"
    (Find-Name $main 'Annotate tab').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 300
    Check ((Test-Shown 'Table') -and (Test-Shown 'Find and replace') -and (Test-Shown 'Block editor') -and (Test-Shown 'Define attribute')) 'the Annotate tab shows Table, Find and replace, Block editor and Define attribute'
    Type-Command 'TABLE'; Type-Command '2'; Type-Command '2'; Type-Command 'W'; Type-Command "2'"; Type-Command 'H'; Type-Command "0.25'"
    Type-Command "15',2'"; Type-Command 'Item'; Type-Command 'Qty'; Type-Command ''
    Start-Sleep -Milliseconds 300
    Check ([int](Prop 'Objects') -eq [int]$before + 1) "one table added (objects $before -> $(Prop 'Objects'))"
    Type-Command 'FIND'; Type-Command 'Qty'; Type-Command 'Count'
    Start-Sleep -Milliseconds 300
    $history = Get-Value (Find-Name $main 'Command history')
    Check ($history -match 'Replaced 1 occurrence in 1 object') 'FIND replaces the word in the table cell'
    Click 16 1.7
    Check ((Prop 'Type') -eq 'Table') "the table is selected by clicking a cell (got '$(Prop 'Type')')"
    Check ((Prop 'Columns') -eq '2') "the inspector shows 2 columns (got '$(Prop 'Columns')')"
    Shot '25l-table'
    Clear-Selection
    foreach ($k in 1..4) { $canvas.SetFocus(); Send '^z'; Start-Sleep -Milliseconds 250 }
    Check ((Prop 'Objects') -eq $before) "four Ctrl+Z remove the replacement, both cells and the table (objects $(Prop 'Objects'))"

    Step "NEW tab: ATTDEF ROOM (default Hall) and a line, Ctrl+A, BLOCK Tag from them, INSERT Tag at 15',6' with ROOM = Lobby"
    Type-Command 'NEW'
    $newDlg = Find-Window 'New drawing'
    Start-Sleep -Milliseconds 300; Send '{ENTER}'
    Start-Sleep -Milliseconds 500
    Type-Command 'ATTDEF'; Type-Command 'ROOM'; Type-Command 'Room name'; Type-Command 'Hall'; Type-Command "16',4'"; Type-Command "0.25'"; Type-Command ''
    Type-Command 'LINE'; Type-Command "15',3.5'"; Type-Command "20',3.5'"; Type-Command ''
    Check ((Prop 'Objects') -eq '2') "an attribute definition and a line (objects $(Prop 'Objects'))"
    $canvas = Find-Name $main 'Drawing canvas'
    $canvas.SetFocus(); Send '^a'
    Start-Sleep -Milliseconds 300
    Type-Command 'BLOCK'; Type-Command 'Tag'; Type-Command "15',3.5'"; Type-Command ''
    Start-Sleep -Milliseconds 300
    Check ((Prop 'Objects') -eq '1') "the line and the attribute became one block reference (objects $(Prop 'Objects'))"
    Type-Command 'INSERT'; Type-Command 'Tag'; Type-Command "15',6'"
    $promptShown = $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'PromptText'))).Current.Name
    Check ($promptShown -match 'Room name <Hall>') "INSERT asks for the attribute: '$promptShown'"
    Type-Command 'Lobby'
    Start-Sleep -Milliseconds 300
    Check ((Prop 'Objects') -eq '2') "a second reference was inserted (objects $(Prop 'Objects'))"
    Type-Command 'ZOOM'; Type-Command 'E'
    Shot '25m-attributes'

    Step "BEDIT Tag: a tab opens; add a circle, Ctrl+S puts it back, BCLOSE returns; Ctrl+W closes the new drawing without saving"
    Type-Command 'BEDIT'; Type-Command 'Tag'
    Start-Sleep -Milliseconds 500
    Check ($null -ne $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, 'Drawing tab Block Tag, active')))) 'a tab "Block Tag" is open and active'
    Check ((Prop 'Objects') -eq '2') "the editor shows the block's 2 objects (got '$(Prop 'Objects')')"
    Type-Command 'CIRCLE'; Type-Command "1',0'"; Type-Command "0.25'"
    Type-Command 'ZOOM'; Type-Command 'E'
    Start-Sleep -Milliseconds 300
    Shot '25n-block-editor'
    $canvas = Find-Name $main 'Drawing canvas'
    $canvas.SetFocus(); Send '^s'
    Start-Sleep -Milliseconds 500
    $history = Get-Value (Find-Name $main 'Command history')
    Check ($history -match "Block 'Tag' saved; 2 references show the new contents") 'Ctrl+S puts the block back and reports both references'
    Type-Command 'BCLOSE'
    Start-Sleep -Milliseconds 500
    Check ($null -eq $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, 'Drawing tab Block Tag, active')))) 'BCLOSE closes the block tab'
    Check ((Prop 'Objects') -eq '2') "back in the drawing with its 2 references (objects $(Prop 'Objects'))"
    Shot '25o-block-saved'
    $canvas = Find-Name $main 'Drawing canvas'
    $canvas.SetFocus(); Send '^z'
    Start-Sleep -Milliseconds 300
    $history = Get-Value (Find-Name $main 'Command history')
    Check ($history -match 'Edit block Tag') 'one Ctrl+Z undoes the block edit in the drawing'

    Step 'Status bar: OTRACK (F11) starts off and DYN (F12) on; dynamic input beside the pointer; ISO with F5 and an isocircle; transparency; annotation scale button'
    $otrack = (Find-Name $main 'Object snap tracking').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    $dyn = (Find-Name $main 'Dynamic input').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    Check ($otrack.Current.ToggleState -eq 'Off' -and $dyn.Current.ToggleState -eq 'On') 'OTRACK starts off and DYN on'
    $statusEl = $main.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'StatusMessage')))
    $canvas = Find-Name $main 'Drawing canvas'
    $canvas.SetFocus(); Send '{F11}'
    Start-Sleep -Milliseconds 200
    # The 5-minute autosave can replace the status message at this moment; the toggle state is the real check.
    Check ($otrack.Current.ToggleState -eq 'On' -and ($statusEl.Current.Name -eq 'Object snap tracking on' -or $statusEl.Current.Name -like 'Autosaved*')) "F11 turns object snap tracking on ('$($statusEl.Current.Name)')"
    $canvas.SetFocus(); Send '{F11}'
    Start-Sleep -Milliseconds 200
    Check ($otrack.Current.ToggleState -eq 'Off') 'F11 again turns it off'

    $dynId = New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'DynamicValueText')
    Type-Command 'LINE'; Type-Command "15',8'"
    Assert-AppFocus; Hover 6 7; Hover 6.3 7.2
    Start-Sleep -Milliseconds 300
    $dynValue = $main.FindFirst($TS::Descendants, $dynId)
    Check ($null -ne $dynValue -and $dynValue.Current.Name -match '<\s+\d') "dynamic input shows the length and angle beside the pointer ('$(if ($dynValue) { $dynValue.Current.Name })')"
    Shot '26a-dynamic-input'
    $canvas.SetFocus(); Send '{ESC}'; Send '{F12}'
    Start-Sleep -Milliseconds 200
    Check ($dyn.Current.ToggleState -eq 'Off') 'F12 turns dynamic input off'
    Type-Command 'LINE'; Type-Command "15',8'"
    Assert-AppFocus; Hover 6.1 7; Hover 6.4 7.3
    Start-Sleep -Milliseconds 300
    Check ($null -eq $main.FindFirst($TS::Descendants, $dynId)) 'with DYN off nothing is shown beside the pointer'
    $canvas.SetFocus(); Send '{ESC}'; Send '{F12}'
    Start-Sleep -Milliseconds 200
    Check ($dyn.Current.ToggleState -eq 'On') 'F12 turns it back on'

    $iso = Find-Name $main 'Isometric drafting'
    Click-Element $iso
    Start-Sleep -Milliseconds 200
    Check ($statusEl.Current.Name -like 'Isometric drafting on, top plane*') "the ISO button turns isometric drafting on ('$($statusEl.Current.Name)')"
    $canvas.SetFocus(); Send '{F5}'
    Start-Sleep -Milliseconds 200
    Check ($statusEl.Current.Name -eq 'Isometric plane: right') "F5 moves to the right plane ('$($statusEl.Current.Name)')"
    Type-Command 'ELLIPSE'; Type-Command 'I'; Type-Command "17',9'"; Type-Command "1'"
    Start-Sleep -Milliseconds 300
    Check ((Prop 'Objects') -eq '3') "an isocircle was added (objects $(Prop 'Objects'))"
    Type-Command 'ZOOM'; Type-Command 'E'
    Shot '26b-isometric'
    Click-Element $iso
    Start-Sleep -Milliseconds 200
    Check ($statusEl.Current.Name -eq 'Isometric drafting off') "the ISO button turns it off again ('$($statusEl.Current.Name)')"

    $canvas.SetFocus(); Send '^a'
    Start-Sleep -Milliseconds 300
    Set-Prop 'Transparency' '50'
    Start-Sleep -Milliseconds 300
    Check ((Prop 'Transparency') -eq '50%') "the inspector sets 50% transparency on all three objects (got '$(Prop 'Transparency')')"
    Clear-Selection

    Click-Element (Find-Name $main 'Annotation scale 1:1')
    Type-Command '1:50'
    Start-Sleep -Milliseconds 300
    $history = Get-Value (Find-Name $main 'Command history')
    Check ($history -match 'Annotation scale set to 1:50') 'the annotation scale button runs ANNOSCALE; 1:50 is set'
    Check ($null -ne (Find-Name $main 'Annotation scale 1:50' 2000)) 'the status bar shows Anno 1:50'

    Step "Regions toolbar; BOUNDARY inside four crossing lines (a polyline, then a region); GRADIENT by internal point; PUBLISH model and layout to one PDF"
    (Find-Name $main 'Draft tab').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 300
    Check ((Test-Shown 'Region') -and (Test-Shown 'Boundary') -and (Test-Shown 'Union') -and (Test-Shown 'Subtract') -and (Test-Shown 'Intersect')) 'the Draft tab shows Region, Boundary, Union, Subtract and Intersect'
    $start = [int](Prop 'Objects')
    Type-Command 'LINE'; Type-Command "30',3'"; Type-Command "40',3'"; Type-Command ''
    Type-Command 'LINE'; Type-Command "30',7'"; Type-Command "40',7'"; Type-Command ''
    Type-Command 'LINE'; Type-Command "33',0'"; Type-Command "33',10'"; Type-Command ''
    Type-Command 'LINE'; Type-Command "37',0'"; Type-Command "37',10'"; Type-Command ''
    Type-Command 'BO'; Type-Command "35',5'"; Type-Command ''
    Start-Sleep -Milliseconds 300
    Check ([int](Prop 'Objects') -eq $start + 5) "BOUNDARY added one polyline around the middle square (objects $start -> $(Prop 'Objects'))"
    Type-Command 'BO'; Type-Command "35',1'"
    Start-Sleep -Milliseconds 300
    $history = Get-Value (Find-Name $main 'Command history')
    Check ($history -match 'No closed boundary') 'below the square the lines leave the area open: BOUNDARY says so and waits'
    Type-Command 'O'; Type-Command 'R'; Type-Command "35',5'"; Type-Command ''
    Start-Sleep -Milliseconds 300
    Check ([int](Prop 'Objects') -eq $start + 6) "with Object type Region it added a region in the square (objects $(Prop 'Objects'))"
    (Find-Name $main 'Annotate tab').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 300
    Check ((Test-Shown 'Gradient') -and (Test-Shown 'Attach drawing') -and (Test-Shown 'Attach image')) 'the Annotate tab shows Gradient, Attach drawing and Attach image'
    Type-Command 'GD'; Type-Command 'P'; Type-Command 'GR'; Type-Command 'L'; Type-Command '#3070FF'; Type-Command 'I'; Type-Command "35',5'"; Type-Command ''
    Start-Sleep -Milliseconds 300
    Check ([int](Prop 'Objects') -eq $start + 7) "GRADIENT filled the middle square (objects $(Prop 'Objects'))"
    Type-Command 'ZOOM'; Type-Command 'E'
    Start-Sleep -Milliseconds 300
    Shot '27a-boundary-gradient'

    $PublishPath = Join-Path ([IO.Path]::GetTempPath()) ("axiscad-publish-{0}.pdf" -f [guid]::NewGuid().ToString('N'))
    Type-Command 'PUBLISH'
    $pub = Find-Window 'Publish sheets to PDF'
    Start-Sleep -Milliseconds 500
    $sheetNames = @($pub.FindAll($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::CheckBox))) | ForEach-Object { $_.Current.Name })
    Check ($sheetNames.Count -ge 1 -and $sheetNames[0] -match 'Model$') "the dialog lists the drawing's sheets, model first ($($sheetNames -join '; '))"
    Shot '27b-publish-dialog' $pub
    (Find-Name $pub 'Publish to PDF').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Find-Window 'Publish to PDF'
    Start-Sleep -Milliseconds 500
    Send ($PublishPath -replace '([+^%~(){}\[\]])', '{$1}'); Send '{ENTER}'
    $deadline = (Get-Date).AddSeconds(20)
    while (-not (Test-Path $PublishPath) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 300 }
    Start-Sleep -Milliseconds 800
    Check (Test-Path $PublishPath) 'the published PDF was written'
    if (Test-Path $PublishPath) {
        $pdf = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($PublishPath))
        $pages = [regex]::Matches($pdf, '/Type /Page[^s]').Count
        Check ($pages -eq $sheetNames.Count) "one page per sheet ($pages pages for $($sheetNames.Count) sheets)"
        Check ($pdf -match '/ShadingType 2') 'the gradient is a PDF shading'
    }
    $pubStatus = $pub.FindFirst($TS::Descendants, (New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, 'StatusText')))
    Check ($null -ne $pubStatus -and $pubStatus.Current.Name -match '^Published \d+ sheet') "the dialog reports the result ('$(if ($pubStatus) { $pubStatus.Current.Name })')"
    Shot '27c-published' $pub
    (Find-Name $pub 'Close').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 500
    $history = Get-Value (Find-Name $main 'Command history')
    Check ($history -match 'Published to .*axiscad-publish-') 'the command history reports the published file'

    Step "Parametric tab: GCHORIZONTAL, GCCOINCIDENT, DCALIGNED 12', PARAMETERS d1=15', markers on screen hidden and shown, DELCONSTRAINT"
    (Find-Name $main 'Parametric tab').GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 300
    Check ((Test-Shown 'Auto constrain') -and (Test-Shown 'Coincident') -and (Test-Shown 'Aligned distance') -and (Test-Shown 'Parameters') -and (Test-Shown 'Show constraints') -and (Test-Shown 'Delete constraints')) 'the Parametric tab shows the geometric, dimensional and manage tools'
    Type-Command 'LINE'; Type-Command "60',0'"; Type-Command "70',1'"; Type-Command ''
    Type-Command 'LINE'; Type-Command "70',1'"; Type-Command "70',6'"; Type-Command ''
    Type-Command 'GCHORIZONTAL'; Type-Command "65',0.5'"
    Start-Sleep -Milliseconds 300
    $history = Get-Value (Find-Name $main 'Command history')
    Check ($history -match 'Horizontal constraint added\. \d+ degrees? of freedom') 'GCHORIZONTAL levels the sloped line and reports the freedom left'
    Type-Command 'GCCOINCIDENT'; Type-Command "69',0.5'"; Type-Command "70',3'"
    Start-Sleep -Milliseconds 300
    $history = Get-Value (Find-Name $main 'Command history')
    Check ($history -match 'Coincident constraint added') 'GCCOINCIDENT joins the second line to the end of the first'
    Type-Command 'DCALIGNED'; Type-Command "61',0.5'"; Type-Command "69',0.5'"; Type-Command "65',-2'"; Type-Command "12'"
    Start-Sleep -Milliseconds 300
    $history = Get-Value (Find-Name $main 'Command history')
    Check ($history -match 'Distance d1 constraint added') 'DCALIGNED names the distance d1 and makes the line 12 ft'
    Type-Command 'PAR'; Type-Command "d1=15'"; Type-Command ''
    Start-Sleep -Milliseconds 300
    $history = Get-Value (Find-Name $main 'Command history')
    Check ($history -match "d1 = 12'") 'PARAMETERS lists d1 = 12 ft'
    Check ($history -match "d1 = 15'") 'PARAMETERS d1=15 ft changes it'
    Type-Command 'ZOOM'; Type-Command "55',-5'"; Type-Command "80',10'"
    Start-Sleep -Milliseconds 300
    Shot '28a-constraints'
    $showToggle = (Find-Name $main 'Show constraints').GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    Check ($showToggle.Current.ToggleState -eq 'On') 'Show constraints starts on'
    $inkShown = Measure-CanvasInk
    $showToggle.Toggle(); Start-Sleep -Milliseconds 300
    $inkHidden = Measure-CanvasInk
    Check ($inkHidden -lt $inkShown) "hiding the markers removes ink from the canvas ($inkShown -> $inkHidden pixels)"
    $showToggle.Toggle(); Start-Sleep -Milliseconds 300
    Check ($showToggle.Current.ToggleState -eq 'On') 'Show constraints is on again'
    Type-Command 'DELCONSTRAINT'; Type-Command 'A'
    Start-Sleep -Milliseconds 300
    $history = Get-Value (Find-Name $main 'Command history')
    Check ($history -match '3 constraints removed') 'DELCONSTRAINT All removes the three constraints'
    $canvas.SetFocus(); Send '^w'
    Start-Sleep -Milliseconds 1200; Send 'n'
    Start-Sleep -Milliseconds 800
    Check ((Prop 'Objects') -eq '11') "the new drawing closed without saving; the recovered drawing is shown again (objects $(Prop 'Objects'))"

    Step 'Close the recovered drawing without saving, then exit normally: no recovery copies remain'
    $canvas = Find-Name $main 'Drawing canvas'
    $canvas.SetFocus(); Send '^w'
    Start-Sleep -Milliseconds 1200; Send 'n'
    Start-Sleep -Milliseconds 500
    [void]$proc.CloseMainWindow()
    Check ($proc.WaitForExit(10000)) 'AxisCAD exited normally'
    Check (@(Get-ChildItem $RecoveryDir -Recurse -File -ErrorAction SilentlyContinue).Count -eq 0) 'clean exit leaves no recovery files'
}
catch {
    $log.Add("ERROR $($_.Exception.Message)"); Write-Host "ERROR $($_.Exception.Message)"; $failures++
}
finally {
    if ($proc -and -not $proc.HasExited) {
        [void]$proc.CloseMainWindow()
        if (-not $proc.WaitForExit(5000)) { Shot '99-exit-blocked'; $log.Add('NOTE  window did not close (likely unsaved prompt); process stopped'); Stop-Process -Id $proc.Id -Force }
        else { $log.Add("NOTE  exited cleanly with code $($proc.ExitCode)") }
    }
    $summary = if ($failures -eq 0) { 'RESULT PASS' } else { "RESULT FAIL ($failures)" }
    $log.Add($summary)
    $log | Set-Content (Join-Path $OutDir 'ui-scenario.log') -Encoding utf8
    Write-Host $summary
    if ($PdfPath -and (Test-Path $PdfPath)) { Remove-Item $PdfPath -ErrorAction SilentlyContinue }
    if (Test-Path $DrawingPath) { Remove-Item $DrawingPath, "$DrawingPath.bak" -ErrorAction SilentlyContinue }
    if (Test-Path $DxfPath) { Remove-Item $DxfPath -ErrorAction SilentlyContinue }
    if ($PublishPath -and (Test-Path $PublishPath)) { Remove-Item $PublishPath -ErrorAction SilentlyContinue }
    if (Test-Path $RecoveryDir) { Remove-Item $RecoveryDir -Recurse -Force -ErrorAction SilentlyContinue }
    if (Test-Path $PrefsPath) { Remove-Item $PrefsPath -ErrorAction SilentlyContinue }
}
if ($failures -ne 0) { exit 1 }
