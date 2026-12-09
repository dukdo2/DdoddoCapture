# Generates src\DdoddoCapture\app.ico (16-256 px, PNG entries). Run once when the design changes.
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'
$out = Join-Path $PSScriptRoot '..\src\DdoddoCapture\app.ico'
$sizes = 16, 24, 32, 48, 64, 128, 256

function New-RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

$pngs = @()
foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $m = [Math]::Max(1, $s * 0.04)
    $bg = New-RoundRect $m $m ($s - 2 * $m) ($s - 2 * $m) ($s * 0.22)
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF $s, $s), ([System.Drawing.Color]::FromArgb(255, 20, 83, 45)), ([System.Drawing.Color]::FromArgb(255, 47, 158, 91))
    $g.FillPath($brush, $bg)

    # viewfinder corners
    $light = [System.Drawing.Color]::FromArgb(255, 230, 244, 234)
    $pw = [Math]::Max(1.5, $s * 0.085)
    $pen = New-Object System.Drawing.Pen $light, $pw
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $a = $s * 0.18; $b = $s * 0.82; $l = $s * 0.16
    $g.DrawLine($pen, $a, $a + $l, $a, $a); $g.DrawLine($pen, $a, $a, $a + $l, $a)
    $g.DrawLine($pen, $b - $l, $a, $b, $a); $g.DrawLine($pen, $b, $a, $b, $a + $l)
    $g.DrawLine($pen, $a, $b - $l, $a, $b); $g.DrawLine($pen, $a, $b, $a + $l, $b)
    $g.DrawLine($pen, $b - $l, $b, $b, $b); $g.DrawLine($pen, $b, $b, $b, $b - $l)
    # brand mark: four squares in a row, gap 0.41 of a side, snapped to whole pixels
    $g.SmoothingMode = 'None'
    $q = [Math]::Max(1, [Math]::Round($s * 0.096))
    $gap = [Math]::Max(1, [Math]::Round($q * 0.41))
    $x = [Math]::Round(($s - 4 * $q - 3 * $gap) / 2)
    $y = [Math]::Round(($s - $q) / 2)
    $dot = New-Object System.Drawing.SolidBrush $light
    for ($k = 0; $k -lt 4; $k++) { $g.FillRectangle($dot, [float]($x + $k * ($q + $gap)), [float]$y, [float]$q, [float]$q) }

    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    $pngs += , $ms.ToArray()
}

$fs = [System.IO.File]::Create($out)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $pngs[$i].Length
    $dim = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$len); $w.Write([UInt32]$offset)
    $offset += $len
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Close()
Write-Host "wrote $out"
