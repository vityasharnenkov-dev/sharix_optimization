# Draws the SX logo and writes app.ico with every size Windows needs.
param([string]$out, [string]$preview)
Add-Type -AssemblyName PresentationCore, WindowsBase
$s = [Windows.Media.Geometry]::Parse('M41.4,10 L24,10 L8,26 L8,41 L24,57 L70,57 L57.4,75 L8,75 L8,90 L65.1,90 L98,43 L30,43 L24,37 L24,31 L30,25 L51.9,25 Z')
$x = [Windows.Media.Geometry]::Parse('M46.9,10 L65.1,10 L84,37 L102.9,10 L121.1,10 L100.8,39 L67.2,39 Z M95.8,53.9 L121.1,90 L102.9,90 L86.8,66.9 Z')
function New-Brush($c) { New-Object Windows.Media.SolidColorBrush ([Windows.Media.ColorConverter]::ConvertFromString($c)) }
function New-Png([int]$n) {
    $v = New-Object Windows.Media.DrawingVisual; $d = $v.RenderOpen(); $d.PushTransform((New-Object Windows.Media.ScaleTransform ($n / 256), ($n / 256)))
    $small = $n -lt 40; $pen = if ($small) { $null } else { New-Object Windows.Media.Pen (New-Brush '#E30613'), 6 }
    $d.DrawRoundedRectangle((New-Brush '#0B0A0A'), $pen, (New-Object Windows.Rect 4, 4, 248, 248), 56, 56)
    $k = if ($small) { 2.0 } else { 1.68 }                       # small icons get a larger monogram
    $d.PushTransform((New-Object Windows.Media.TranslateTransform (128 - 64.55 * $k), (128 - 50 * $k))); $d.PushTransform((New-Object Windows.Media.ScaleTransform $k, $k))
    $d.DrawGeometry((New-Brush '#FFFFFF'), $null, $s); $d.DrawGeometry((New-Brush '#FF1E2B'), $null, $x); $d.Pop(); $d.Pop(); $d.Pop(); $d.Close()
    $b = New-Object Windows.Media.Imaging.RenderTargetBitmap $n, $n, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32); $b.Render($v)
    $e = New-Object Windows.Media.Imaging.PngBitmapEncoder; $e.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($b)); $m = New-Object IO.MemoryStream; $e.Save($m); , $m.ToArray()
}
$sizes = 16, 20, 24, 32, 48, 64, 128, 256; $png = @(); foreach ($n in $sizes) { $png += , (New-Png $n) }
$w = New-Object IO.BinaryWriter ([IO.File]::Create($out)); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count); $at = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) { $z = [byte]($sizes[$i] % 256); $w.Write($z); $w.Write($z); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$png[$i].Length); $w.Write([uint32]$at); $at += $png[$i].Length }
foreach ($p in $png) { $w.Write([byte[]]$p) }; $w.Close()
if ($preview) { [IO.File]::WriteAllBytes($preview, $png[$sizes.Count - 1]) }