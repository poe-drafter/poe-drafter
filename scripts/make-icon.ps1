param(
    [Parameter(Mandatory = $true)]
    [string]$SourceImage,
    [Parameter(Mandatory = $true)]
    [string]$OutPng,
    [Parameter(Mandatory = $true)]
    [string]$OutIco
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$src = [System.Drawing.Bitmap]::new($SourceImage)
$w = $src.Width
$h = $src.Height

# Copy into 32bpp ARGB
$bmp = [System.Drawing.Bitmap]::new($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.DrawImage($src, 0, 0, $w, $h)
$g.Dispose()
$src.Dispose()

# Sample corner background color (top-left)
$bg = $bmp.GetPixel(4, 4)
$bgR = [int]$bg.R; $bgG = [int]$bg.G; $bgB = [int]$bg.B

# Flood-fill outer background from border pixels to transparent alpha
$visited = New-Object 'bool[,]' $w, $h
$queue = New-Object 'System.Collections.Generic.Queue[int]'

function EnqueueIfBg([int]$x, [int]$y) {
    if ($x -lt 0 -or $x -ge $w -or $y -lt 0 -or $y -ge $h) { return }
    if ($visited[$x, $y]) { return }
    $c = $bmp.GetPixel($x, $y)
    $dist = [Math]::Abs([int]$c.R - $bgR) + [Math]::Abs([int]$c.G - $bgG) + [Math]::Abs([int]$c.B - $bgB)
    if ($dist -le 36) {
        $visited[$x, $y] = $true
        $queue.Enqueue($y * $w + $x)
    }
}

for ($x = 0; $x -lt $w; $x++) {
    EnqueueIfBg $x 0
    EnqueueIfBg $x ($h - 1)
}
for ($y = 0; $y -lt $h; $y++) {
    EnqueueIfBg 0 $y
    EnqueueIfBg ($w - 1) $y
}

while ($queue.Count -gt 0) {
    $idx = $queue.Dequeue()
    $cx = $idx % $w
    $cy = [int][Math]::Floor($idx / $w)
    $bmp.SetPixel($cx, $cy, [System.Drawing.Color]::FromArgb(0, 0, 0, 0))
    EnqueueIfBg ($cx + 1) $cy
    EnqueueIfBg ($cx - 1) $cy
    EnqueueIfBg $cx ($cy + 1)
    EnqueueIfBg $cx ($cy - 1)
}

# Find tight bounding box of non-transparent crest
$minX = $w; $minY = $h; $maxX = 0; $maxY = 0
for ($y = 0; $y -lt $h; $y++) {
    for ($x = 0; $x -lt $w; $x++) {
        if ($bmp.GetPixel($x, $y).A -gt 10) {
            if ($x -lt $minX) { $minX = $x }
            if ($y -lt $minY) { $minY = $y }
            if ($x -gt $maxX) { $maxX = $x }
            if ($y -gt $maxY) { $maxY = $y }
        }
    }
}

$bw = $maxX - $minX + 1
$bh = $maxY - $minY + 1
$side = [int]([Math]::Max($bw, $bh) * 1.08)
$square = [System.Drawing.Bitmap]::new($side, $side, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$sg = [System.Drawing.Graphics]::FromImage($square)
$sg.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
$sg.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$sg.Clear([System.Drawing.Color]::Transparent)
$ox = [int](($side - $bw) / 2)
$oy = [int](($side - $bh) / 2)
$sg.DrawImage($bmp, (New-Object System.Drawing.Rectangle $ox, $oy, $bw, $bh), (New-Object System.Drawing.Rectangle $minX, $minY, $bw, $bh), [System.Drawing.GraphicsUnit]::Pixel)
$sg.Dispose()
$bmp.Dispose()

function RenderSize([System.Drawing.Bitmap]$img, [int]$sz) {
    $res = [System.Drawing.Bitmap]::new($sz, $sz, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $rg = [System.Drawing.Graphics]::FromImage($res)
    $rg.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $rg.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $rg.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $rg.Clear([System.Drawing.Color]::Transparent)
    $rg.DrawImage($img, 0, 0, $sz, $sz)
    $rg.Dispose()
    return $res
}

# Save crisp 256x256 transparent PNG
New-Item -ItemType Directory -Force -Path (Split-Path $OutPng) | Out-Null
$png256 = RenderSize $square 256
$png256.Save($OutPng, [System.Drawing.Imaging.ImageFormat]::Png)
$png256.Dispose()

# Pack multi-resolution Windows ICO (16, 24, 32, 48, 64, 128, 256) using Vista+ PNG-in-ICO format
$sizes = @(16, 24, 32, 48, 64, 128, 256)
$pngBlobs = @()
foreach ($sz in $sizes) {
    $r = RenderSize $square $sz
    $ms = New-Object System.IO.MemoryStream
    $r.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngBlobs += ,($ms.ToArray())
    $ms.Dispose()
    $r.Dispose()
}
$square.Dispose()

New-Item -ItemType Directory -Force -Path (Split-Path $OutIco) | Out-Null
$fs = [System.IO.File]::Open($OutIco, [System.IO.FileMode]::Create)
$bwOut = New-Object System.IO.BinaryWriter $fs
# ICONDIR header (6 bytes)
$bwOut.Write([UInt16]0)
$bwOut.Write([UInt16]1)
$bwOut.Write([UInt16]$sizes.Count)

$offset = 6 + (16 * $sizes.Count)
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]
    $blob = $pngBlobs[$i]
    $bwOut.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $bwOut.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $bwOut.Write([byte]0)   # color count
    $bwOut.Write([byte]0)   # reserved
    $bwOut.Write([UInt16]1) # planes
    $bwOut.Write([UInt16]32)# bit count
    $bwOut.Write([UInt32]$blob.Length)
    $bwOut.Write([UInt32]$offset)
    $offset += $blob.Length
}
foreach ($blob in $pngBlobs) {
    $bwOut.Write($blob)
}
$bwOut.Flush()
$bwOut.Dispose()
$fs.Dispose()

Write-Host "Generated transparent PNG ($OutPng) and multi-res Windows ICO ($OutIco) successfully."
