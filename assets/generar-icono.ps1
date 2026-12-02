# Genera assets\app.ico (mando verde sobre fondo oscuro) y assets\icon-256.png.
# Uso: powershell -ExecutionPolicy Bypass -File assets\generar-icono.ps1
Add-Type -AssemblyName System.Drawing

$bg     = [System.Drawing.ColorTranslator]::FromHtml('#0E1014')
$accent = [System.Drawing.ColorTranslator]::FromHtml('#2FBF5B')

function New-RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

# Dibuja el icono en un lienzo de 120x120 unidades escalado a $size píxeles.
function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 120.0
    $g.ScaleTransform($s, $s)

    $bgBrush = New-Object System.Drawing.SolidBrush $bg
    $acBrush = New-Object System.Drawing.SolidBrush $accent

    # Fondo redondeado
    $g.FillPath($bgBrush, (New-RoundRect 0 0 120 120 26))

    # Flecha de descarga
    $pen = New-Object System.Drawing.Pen $accent, 7
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    $g.DrawLine($pen, 60, 14, 60, 37)
    $g.DrawLines($pen, [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF 50, 28),
        (New-Object System.Drawing.PointF 60, 38),
        (New-Object System.Drawing.PointF 70, 28)))

    # Cuerpo del mando y empuñaduras
    $g.FillPath($acBrush, (New-RoundRect 14 46 92 46 23))
    $g.FillEllipse($acBrush, 10, 66, 32, 32)
    $g.FillEllipse($acBrush, 78, 66, 32, 32)

    # Cruceta y botones
    $g.FillRectangle($bgBrush, 29, 64, 20, 7)
    $g.FillRectangle($bgBrush, 35.5, 57.5, 7, 20)
    $g.FillEllipse($bgBrush, 75, 57, 10, 10)
    $g.FillEllipse($bgBrush, 85, 67, 10, 10)

    $g.Dispose()
    return $bmp
}

$dir = $PSScriptRoot
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = foreach ($sz in $sizes) {
    $bmp = New-IconBitmap $sz
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($sz -eq 256) { $bmp.Save((Join-Path $dir 'icon-256.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose()
    , $ms.ToArray()
}

# Formato ICO con imágenes PNG embebidas
$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $data = $pngs[$i]
    $dim = if ($sz -ge 256) { 0 } else { $sz }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32)
    $w.Write([UInt32]$data.Length); $w.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($data in $pngs) { $w.Write($data) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $dir 'app.ico'), $out.ToArray())
Write-Host "Generado: $(Join-Path $dir 'app.ico')"
