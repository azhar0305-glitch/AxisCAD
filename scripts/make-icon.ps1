<#
.SYNOPSIS
  Generates AxisCAD's original application icon (src/AxisCAD.Desktop/Assets/AxisCAD.ico) from code, so it can be
  rebuilt and reviewed without a drawing program. Motif: a dark rounded tile in the app's own palette with two light
  drawing axes meeting at an origin and a teal construction line ending in a square snap marker.
  Each size (16-256 px) is drawn separately with strokes snapped to whole pixels, then stored as PNG frames in one .ico.
  Previews of every size are written to -PreviewDir for review.
#>
param(
    [string]$OutFile = (Join-Path $PSScriptRoot '..\src\AxisCAD.Desktop\Assets\AxisCAD.ico'),
    [string]$PreviewDir = (Join-Path $PSScriptRoot '..\smoke-output\icon')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$sizes = 16, 20, 24, 32, 40, 48, 64, 96, 128, 256

# Palette (docs/REFERENCE_GUIDE.md dark theme): background, axes text colour, accent.
$tile = [System.Drawing.Color]::FromArgb(255, 0x12, 0x18, 0x20)
$edge = [System.Drawing.Color]::FromArgb(255, 0x33, 0x41, 0x4D)
$axis = [System.Drawing.Color]::FromArgb(255, 0xE8, 0xEE, 0xF4)
$accent = [System.Drawing.Color]::FromArgb(255, 0x27, 0xC1, 0xB4)

function New-RoundedRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure(); return $p
}

function New-IconFrame([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.Clear([System.Drawing.Color]::Transparent)
    $u = $s / 16.0                                   # design grid: 16 units across
    $snap = { param([double]$v) [Math]::Round($v) }  # whole-pixel positions keep small sizes crisp

    # Tile (with a 1 px edge from 32 px up so it separates from dark taskbars).
    $inset = if ($s -ge 32) { 0.5 } else { 0 }
    $tilePath = New-RoundedRect $inset $inset ($s - 2 * $inset) ($s - 2 * $inset) ([Math]::Max(2, 3 * $u))
    $brush = New-Object System.Drawing.SolidBrush $tile; $g.FillPath($brush, $tilePath); $brush.Dispose()
    if ($s -ge 32) { $pen = New-Object System.Drawing.Pen $edge, 1; $g.DrawPath($pen, $tilePath); $pen.Dispose() }

    $w = [Math]::Max(1, (& $snap (1.25 * $u)))       # axis stroke width in px
    $half = if ($w % 2 -eq 1) { 0.5 } else { 0 }    # odd widths sit on pixel centres
    $ox = (& $snap (4 * $u)) + $half; $oy = (& $snap (12 * $u)) - $half   # origin, lower left
    $top = & $snap (3 * $u); $right = & $snap (13 * $u)

    # Axes: vertical and horizontal, square caps, with small arrow ticks from 32 px up.
    $pen = New-Object System.Drawing.Pen $axis, $w
    $pen.StartCap = 'Square'; $pen.EndCap = 'Flat'
    $g.SmoothingMode = 'None'
    $g.DrawLine($pen, [float]$ox, [float]$oy, [float]$ox, [float]$top)
    $g.DrawLine($pen, [float]$ox, [float]$oy, [float]$right, [float]$oy)
    $pen.Dispose()
    if ($s -ge 32) {
        $g.SmoothingMode = 'AntiAlias'
        $a = 1.4 * $u
        $b = New-Object System.Drawing.SolidBrush $axis
        $g.FillPolygon($b, [System.Drawing.PointF[]]@(
            (New-Object System.Drawing.PointF ([float]($ox - $a), [float]($top + $a))), (New-Object System.Drawing.PointF ([float]$ox, [float]($top - 0.6 * $u))),
            (New-Object System.Drawing.PointF ([float]($ox + $a), [float]($top + $a)))))
        $g.FillPolygon($b, [System.Drawing.PointF[]]@(
            (New-Object System.Drawing.PointF ([float]($right - $a), [float]($oy - $a))), (New-Object System.Drawing.PointF ([float]($right + 0.6 * $u), [float]$oy)),
            (New-Object System.Drawing.PointF ([float]($right - $a), [float]($oy + $a)))))
        $b.Dispose()
    }

    # Teal construction line from the origin to a snap marker (open square) in the upper right.
    $g.SmoothingMode = 'AntiAlias'
    $mx = 11 * $u; $my = 5 * $u
    $lw = [Math]::Max(1.25, 1.0 * $u)
    $pen = New-Object System.Drawing.Pen $accent, ([float]$lw)
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $k = 1.9 * $u                                    # stop the line at the marker's edge
    $len = [Math]::Sqrt(($mx - $ox) * ($mx - $ox) + ($my - $oy) * ($my - $oy))
    $ex = $mx - ($mx - $ox) / $len * $k * 1.2; $ey = $my - ($my - $oy) / $len * $k * 1.2
    $g.DrawLine($pen, [float]$ox, [float]$oy, [float]$ex, [float]$ey)
    $pen.Dispose()
    $g.SmoothingMode = 'None'
    $mw = [Math]::Max(1, (& $snap (0.7 * $u)))
    $m = & $snap (3.2 * $u); if ($s -le 16) { $m = 4 }
    $mxp = (& $snap $mx) - [Math]::Floor($m / 2); $myp = (& $snap $my) - [Math]::Floor($m / 2)
    $pen = New-Object System.Drawing.Pen $accent, $mw; $pen.Alignment = 'Inset'
    $g.DrawRectangle($pen, [float]$mxp, [float]$myp, [float]$m, [float]$m)
    $pen.Dispose()

    $g.Dispose(); $tilePath.Dispose()
    return $bmp
}

New-Item -ItemType Directory -Force (Split-Path $OutFile), $PreviewDir | Out-Null
$frames = @()
foreach ($s in $sizes) {
    $bmp = New-IconFrame $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Save((Join-Path $PreviewDir "icon-$s.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    $frames += , @{ Size = $s; Bytes = $ms.ToArray() }
}

# ICO container: ICONDIR, one ICONDIRENTRY per frame, then the PNG data (supported by Windows Vista and later).
$out = New-Object System.IO.MemoryStream
$wr = New-Object System.IO.BinaryWriter $out
$wr.Write([uint16]0); $wr.Write([uint16]1); $wr.Write([uint16]$frames.Count)
$offset = 6 + 16 * $frames.Count
foreach ($f in $frames) {
    $dim = if ($f.Size -ge 256) { 0 } else { $f.Size }
    $wr.Write([byte]$dim); $wr.Write([byte]$dim); $wr.Write([byte]0); $wr.Write([byte]0)
    $wr.Write([uint16]1); $wr.Write([uint16]32); $wr.Write([uint32]$f.Bytes.Length); $wr.Write([uint32]$offset)
    $offset += $f.Bytes.Length
}
foreach ($f in $frames) { $wr.Write($f.Bytes) }
$wr.Flush()
[System.IO.File]::WriteAllBytes((Resolve-Path (Split-Path $OutFile)).Path + '\' + (Split-Path $OutFile -Leaf), $out.ToArray())

# Review sheets: every size at 1:1 on light and dark strips, and 16/24/32 px enlarged 8x (nearest neighbour).
function Save-Sheet([string]$name, [int[]]$which, [int]$zoom) {
    $w = 10; foreach ($s in $which) { $w += $s * $zoom + 10 }
    $h = (($which | Measure-Object -Maximum).Maximum * $zoom + 20) * 2
    $sheet = New-Object System.Drawing.Bitmap $w, $h
    $g = [System.Drawing.Graphics]::FromImage($sheet)
    $g.Clear([System.Drawing.Color]::FromArgb(255, 0xF3, 0xF3, 0xF3))
    $dark = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 0x20, 0x20, 0x20)); $g.FillRectangle($dark, 0, $h / 2, $w, $h / 2); $dark.Dispose()
    $g.InterpolationMode = 'NearestNeighbor'; $g.PixelOffsetMode = 'Half'
    foreach ($band in 0, ($h / 2)) {
        $x = 10
        foreach ($s in $which) { $img = [System.Drawing.Image]::FromFile((Join-Path $PreviewDir "icon-$s.png")); $g.DrawImage($img, $x, $band + 10, $s * $zoom, $s * $zoom); $img.Dispose(); $x += $s * $zoom + 10 }
    }
    $g.Dispose(); $sheet.Save((Join-Path $PreviewDir $name), [System.Drawing.Imaging.ImageFormat]::Png); $sheet.Dispose()
}
Save-Sheet 'icon-sheet.png' $sizes 1
Save-Sheet 'icon-small-8x.png' @(16, 24, 32) 8
Write-Host "Wrote $OutFile ($((Get-Item $OutFile).Length) bytes, $($frames.Count) sizes)"
