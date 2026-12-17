# Генерация иконки NumTag Studio: бирка с круглым отверстием и цифрой "01".
# Цвета: #1E5AFF (синий) и #FF8A00 (оранжевый). Размеры 16/24/32/48/64/128/256.
Add-Type -AssemblyName System.Drawing

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$root = $PSScriptRoot
$assetsDir = Join-Path $root "src\NumTag.App\Assets"
New-Item -ItemType Directory -Force -Path $assetsDir | Out-Null

function Draw-Tag([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAlias

    $scale = $size / 256.0
    $blue = [System.Drawing.Color]::FromArgb(0x1E, 0x5A, 0xFF)
    $orange = [System.Drawing.Color]::FromArgb(0xFF, 0x8A, 0x00)

    # Бирка: скруглённый прямоугольник с наклоном (векторная бирка)
    $tagW = [int](190 * $scale)
    $tagH = [int](130 * $scale)
    $x = [int](33 * $scale)
    $y = [int](70 * $scale)
    $r = [int](24 * $scale)

    $g.TranslateTransform($size / 2, $size / 2)
    $g.RotateTransform(-18)
    $g.TranslateTransform(-$size / 2, -$size / 2)

    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($x, $y, 2 * $r, 2 * $r, 180, 90)
    $path.AddArc($x + $tagW - 2 * $r, $y, 2 * $r, 2 * $r, 270, 90)
    $path.AddArc($x + $tagW - 2 * $r, $y + $tagH - 2 * $r, 2 * $r, 2 * $r, 0, 90)
    $path.AddArc($x, $y + $tagH - 2 * $r, 2 * $r, 2 * $r, 90, 90)
    $path.CloseFigure()

    $brush = New-Object System.Drawing.SolidBrush($blue)
    $g.FillPath($brush, $path)

    # Отверстие (круглое) сверху по центру бирки
    $holeR = [int](16 * $scale)
    $hx = $x + $tagW / 2
    $hy = $y + [int](24 * $scale)
    $holeBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $g.FillEllipse($holeBrush, ($hx - $holeR), ($hy - $holeR), 2 * $holeR, 2 * $holeR)

    # Цифра "01"
    $fontSize = [int](64 * $scale)
    if ($fontSize -lt 6) { $fontSize = 6 }
    $font = New-Object System.Drawing.Font("Arial", $fontSize, [System.Drawing.FontStyle]::Bold)
    $textBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $sf = New-Object System.Drawing.StringFormat
    $sf.Alignment = [System.Drawing.StringAlignment]::Center
    $sf.LineAlignment = [System.Drawing.StringAlignment]::Center
    $textRect = New-Object System.Drawing.RectangleF($x, ($y + [int](30 * $scale)), $tagW, ($tagH - [int](40 * $scale)))
    $g.DrawString("01", $font, $textBrush, $textRect, $sf)

    # Оранжевая полоска-акцент (шнур)
    $pen = New-Object System.Drawing.Pen($orange, [float](10 * $scale))
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawLine($pen, [float]($hx), [float]($hy - $holeR), [float]($hx - 40 * $scale), [float]($hy - 60 * $scale))

    $g.ResetTransform()
    $g.Dispose()
    return $bmp
}

# Сохранение PNG для каждого размера
$tempDir = Join-Path $env:TEMP "numtag_icons"
New-Item -ItemType Directory -Force -Path $tempDir | Out-Null
$pngPaths = @()
foreach ($s in $sizes) {
    $bmp = Draw-Tag $s
    $p = Join-Path $tempDir "icon_$s.png"
    $bmp.Save($p, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    $pngPaths += $p
}

# Сборка .ico из PNG
$ms = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($ms)

# ICO header
$bw.Write([UInt16]0)      # reserved
$bw.Write([UInt16]1)      # type: icon
$bw.Write([UInt16]$sizes.Count)

$offset = 6 + 16 * $sizes.Count
$images = @()
foreach ($p in $pngPaths) {
    $bytes = [System.IO.File]::ReadAllBytes($p)
    $images += , $bytes
}

for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $bytes = $images[$i]
    $bw.Write([byte]$(if ($s -ge 256) { 0 } else { $s }))   # width
    $bw.Write([byte]$(if ($s -ge 256) { 0 } else { $s }))   # height
    $bw.Write([byte]0)   # palette
    $bw.Write([byte]0)   # reserved
    $bw.Write([UInt16]1) # color planes
    $bw.Write([UInt16]32) # bpp
    $bw.Write([UInt32]$bytes.Length)
    $bw.Write([UInt32]$offset)
    $offset += $bytes.Length
}

foreach ($bytes in $images) {
    $bw.Write($bytes)
}
$bw.Flush()

$icoPath = Join-Path $assetsDir "favicon.ico"
[System.IO.File]::WriteAllBytes($icoPath, $ms.ToArray())
$bw.Close()
Write-Host "Icon saved: $icoPath ($((Get-Item $icoPath).Length) bytes)"
