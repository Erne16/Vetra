<#
.SYNOPSIS
  Uygulama simgesini (src\Vetra\Assets\app.ico) üretir: degrade zemin üzerinde kalkan.
  Dış bağımlılık yok; System.Drawing ile çizilir ve PNG katmanlı çok boyutlu .ico olarak yazılır.
#>
Add-Type -AssemblyName System.Drawing
$out = Join-Path (Split-Path $PSScriptRoot -Parent) "src\Vetra\Assets\app.ico"
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null

function New-IconPng([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    # yuvarlak köşeli kare zemin
    $r = [single]($size * 0.22)
    $rect = New-Object System.Drawing.RectangleF 0, 0, $size, $size
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($rect.X, $rect.Y, 2 * $r, 2 * $r, 180, 90)
    $path.AddArc($rect.Right - 2 * $r, $rect.Y, 2 * $r, 2 * $r, 270, 90)
    $path.AddArc($rect.Right - 2 * $r, $rect.Bottom - 2 * $r, 2 * $r, 2 * $r, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom - 2 * $r, 2 * $r, 2 * $r, 90, 90)
    $path.CloseFigure()
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 0x8E, 0xA9, 0xFF)), ([System.Drawing.Color]::FromArgb(255, 0x4C, 0x62, 0xE0)), 60
    $g.FillPath($bg, $path)

    # kalkan (24 birimlik Material yolunun yaklaşığı), zeminin ortasına
    $s = [single]($size * 0.62 / 24)
    $ox = [single](($size - 24 * $s) / 2)
    $oy = [single](($size - 24 * $s) / 2 + $size * 0.01)
    function P([double]$x, [double]$y) { New-Object System.Drawing.PointF ([single]($ox + $x * $s)), ([single]($oy + $y * $s)) }
    $shield = New-Object System.Drawing.Drawing2D.GraphicsPath
    $shield.AddLine((P 12 1), (P 3 5))
    $shield.AddLine((P 3 5), (P 3 11))
    $shield.AddBezier((P 3 11), (P 3 16.55), (P 6.84 21.74), (P 12 23))
    $shield.AddBezier((P 12 23), (P 17.16 21.74), (P 21 16.55), (P 21 11))
    $shield.AddLine((P 21 11), (P 21 5))
    $shield.CloseFigure()
    $g.FillPath([System.Drawing.Brushes]::White, $shield)

    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $ms.ToArray()
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$images = foreach ($sz in $sizes) { , (New-IconPng $sz) }

$fs = [System.IO.File]::Create($out)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $bytes = $images[$i]
    $w.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz }))); $w.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $w.Write([byte]0); $w.Write([byte]0); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$bytes.Length); $w.Write([uint32]$offset)
    $offset += $bytes.Length
}
foreach ($bytes in $images) { $w.Write($bytes) }
$w.Close(); $fs.Close()
"yazildi: $out ($((Get-Item $out).Length) bayt)"
