# Regenerate the multi-resolution app and notification area icon with Windows PowerShell.
using namespace System.Drawing
using namespace System.Drawing.Drawing2D
using namespace System.Drawing.Imaging

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-RoundedPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $path = [GraphicsPath]::new()
    $d = 2 * $r
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-FlowBitmap([int]$size) {
    $bitmap = [Bitmap]::new($size, $size)
    $g = [Graphics]::FromImage($bitmap)
    $g.SmoothingMode = [SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [PixelOffsetMode]::Half
    $g.ScaleTransform($size / 128.0, $size / 128.0)
    $tile = New-RoundedPath 2 2 124 124 31
    $capsule = New-RoundedPath 13 39 76 50 25
    $black = [LinearGradientBrush]::new([Point]::new(64,0), [Point]::new(64,128),
        [Color]::FromArgb(29,34,40), [Color]::FromArgb(2,4,7))
    $flow = [LinearGradientBrush]::new([Point]::new(33,33), [Point]::new(69,95),
        [Color]::FromArgb(119,255,208), [Color]::FromArgb(18,204,234))
    $rim = [Pen]::new([Color]::FromArgb(80,200,220,230), 2.0)
    $wave = [Pen]::new($black, 10.0)
    $dot = [SolidBrush]::new([Color]::FromArgb(143,255,219))
    try {
        $g.FillPath($black, $tile)
        $g.DrawPath($rim, $tile)
        $g.FillPath($flow, $capsule)
        $g.DrawBezier($wave, 10, 78, 50, 80, 52, 48, 92, 50)
        $g.FillEllipse($dot, 95, 39, 21, 21)
    } finally {
        foreach ($item in $tile,$capsule,$black,$flow,$rim,$wave,$dot,$g) { $item.Dispose() }
    }
    return $bitmap
}

function Write-IconFrame([System.IO.BinaryWriter]$writer, [Bitmap]$image) {
    $size = $image.Width
    if ($size -eq 256) {
        $image.Save($writer.BaseStream, [ImageFormat]::Png)
        return
    }
    # Classic bottom-up 32-bit DIB. ICO heights include the 1-bit mask.
    $writer.Write(40)
    $writer.Write($size)
    $writer.Write($size * 2)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([byte[]]::new(24))
    $rect = [Rectangle]::new(0,0,$size,$size)
    $pixels = $image.LockBits($rect, [ImageLockMode]::ReadOnly, [PixelFormat]::Format32bppArgb)
    try {
        $line = [byte[]]::new($size * 4)
        for ($row = $size - 1; $row -ge 0; $row--) {
            $pointer = [IntPtr]::Add($pixels.Scan0, $row * $pixels.Stride)
            [Runtime.InteropServices.Marshal]::Copy($pointer, $line, 0, $line.Length)
            $writer.Write($line)
        }
    } finally { $image.UnlockBits($pixels) }
    $writer.Write([byte[]]::new([Math]::Ceiling($size / 32) * 4 * $size))
}

$sizes = 16,20,24,32,40,48,64,128,256
$buffer = [System.IO.MemoryStream]::new()
$writer = [System.IO.BinaryWriter]::new($buffer)
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Count)
    $buffer.SetLength(6 + 16 * $sizes.Count)
    foreach ($size in $sizes) {
        $entry = $buffer.Position
        $start = $buffer.Position = $buffer.Length
        $image = New-FlowBitmap $size
        try { Write-IconFrame $writer $image } finally { $image.Dispose() }
        $buffer.Position = $entry
        $writer.Write([byte]($size % 256))
        $writer.Write([byte]($size % 256))
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]($buffer.Length - $start))
        $writer.Write([uint32]$start)
    }
    $assets = Join-Path (Split-Path $PSScriptRoot) 'assets'
    [void][System.IO.Directory]::CreateDirectory($assets)
    [System.IO.File]::WriteAllBytes((Join-Path $assets 'FlowIsland.ico'), $buffer.ToArray())
} finally { $writer.Dispose() }
