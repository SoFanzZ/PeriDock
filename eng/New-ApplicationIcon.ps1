#Requires -Version 7.0
# Render the same battery and base line used in the WPF title bar at native shell icon sizes.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, WindowsBase
$frames = foreach ($size in 16, 20, 24, 32, 40, 48, 64, 128, 256) {
    $visual = [Windows.Media.DrawingVisual]::new()
    $canvas = $visual.RenderOpen()
    try {
        $canvas.PushTransform([Windows.Media.ScaleTransform]::new($size/64, $size/64))
        $teal = [Windows.Media.SolidColorBrush]::new([Windows.Media.Color]::FromRgb(0, 118, 100))
        $mint = [Windows.Media.SolidColorBrush]::new([Windows.Media.Color]::FromRgb(114, 241, 195))
        $pen = [Windows.Media.Pen]::new([Windows.Media.Brushes]::White, 4)
        $pen.StartLineCap = 'Round'
        $pen.EndLineCap = 'Round'
        $canvas.DrawRoundedRectangle($teal, $null, [Windows.Rect]::new(0,0,64,64), 15, 15)
        $canvas.DrawRoundedRectangle($null, $pen, [Windows.Rect]::new(14,16,32,21), 5, 5)
        $canvas.DrawRoundedRectangle($mint, $null, [Windows.Rect]::new(20,22,14,9), 2, 2)
        $canvas.DrawLine($pen, [Windows.Point]::new(52,24), [Windows.Point]::new(52,29))
        $canvas.DrawLine($pen, [Windows.Point]::new(13,47), [Windows.Point]::new(50,47))
        $canvas.Pop()
    } finally { $canvas.Close() }
    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($size, $size, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $png = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = [IO.MemoryStream]::new()
    try {
        $png.Save($stream)
        [pscustomobject]@{ Size = $size; Bytes = $stream.ToArray() }
    } finally { $stream.Dispose() }
}
$target = Join-Path $PSScriptRoot '../src/PeriDock.Desktop/PeriDock.ico'
$writer = [IO.BinaryWriter]::new([IO.File]::Create($target))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$frames.Count)
    $offset = 6 + 16 * $frames.Count
    foreach ($frame in $frames) {
        $writer.Write([byte]($frame.Size % 256))
        $writer.Write([byte]($frame.Size % 256))
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$frame.Bytes.Length)
        $writer.Write([uint32]$offset)
        $offset += $frame.Bytes.Length
    }
    foreach ($frame in $frames) { $writer.Write([byte[]]$frame.Bytes) }
} finally { $writer.Dispose() }
