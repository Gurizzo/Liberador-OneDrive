# Graba docs\demo.gif: abre la app en modo demo (--demo), la maneja con UI Automation
# y captura la ventana cuadro a cuadro. Necesita ffmpeg en el PATH.
#   powershell -ExecutionPolicy Bypass -File tools\grabar-demo.ps1 -Exe release\LiberadorOneDrive\LiberadorOneDrive.exe
param(
    [Parameter(Mandatory)] [string]$Exe,
    [string]$Out = '',
    [string]$DemoDir = 'C:\Demo',
    [int]$Width = 960,
    [int]$Fps = 10
)

$ErrorActionPreference = 'Stop'
if (-not $Out) { $Out = Join-Path $PSScriptRoot '..\docs\demo.gif' }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Win {
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint f);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
}
'@

$AE = [System.Windows.Automation.AutomationElement]
$frames = Join-Path $env:TEMP 'liberador-demo-frames'
if (Test-Path $frames) { Remove-Item $frames -Recurse -Force }
New-Item -ItemType Directory $frames | Out-Null

# La app pide administrador por su manifiesto; para grabar la demo no hace falta.
$env:__COMPAT_LAYER = 'RunAsInvoker'
$proc = Start-Process (Resolve-Path $Exe) -ArgumentList "--demo `"$DemoDir`"" -PassThru
Remove-Item Env:\__COMPAT_LAYER

$h = [IntPtr]::Zero
for ($t = 0; $t -lt 100 -and $h -eq [IntPtr]::Zero; $t++) { Start-Sleep -Milliseconds 200; $proc.Refresh(); $h = $proc.MainWindowHandle }
if ($h -eq [IntPtr]::Zero) { throw 'La ventana de la app no apareció.' }
Start-Sleep -Milliseconds 2500
$root = $AE::FromHandle($h)

function Get-El([string]$name) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name)
    $el = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    if (-not $el) { throw "No se encontró el control '$name'." }
    return $el
}

$script:n = 0
$script:cur = New-Object System.Drawing.PointF 640, 430
$cursorShape = @(@(0,0), @(0,21), @(5,16), @(9,25), @(13,23), @(9,15), @(16,15))

function Save-Frame([int]$ring = 0) {
    $r = New-Object Win+RECT
    [Win]::GetWindowRect($h, [ref]$r) | Out-Null
    $bmp = New-Object System.Drawing.Bitmap ($r.Right - $r.Left), ($r.Bottom - $r.Top)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $hdc = $g.GetHdc(); [Win]::PrintWindow($h, $hdc, 2) | Out-Null; $g.ReleaseHdc($hdc)
    $g.SmoothingMode = 'AntiAlias'
    $x = $script:cur.X; $y = $script:cur.Y
    if ($ring -gt 0) {
        $rad = 10 + (4 - $ring) * 6
        $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(200, 47, 191, 91)), 3
        $g.DrawEllipse($pen, $x - $rad, $y - $rad, 2 * $rad, 2 * $rad)
    }
    $pts = [System.Drawing.PointF[]]($cursorShape | ForEach-Object { New-Object System.Drawing.PointF ($x + $_[0]), ($y + $_[1]) })
    $g.FillPolygon([System.Drawing.Brushes]::White, $pts)
    $g.DrawPolygon((New-Object System.Drawing.Pen ([System.Drawing.Color]::Black), 1.6), $pts)
    $g.Dispose()
    $bmp.Save((Join-Path $frames ('f{0:D4}.png' -f $script:n)), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    $script:n++
}

function Wait-Frames([double]$seconds) {
    $count = [int]($seconds * $Fps)
    for ($i = 0; $i -lt $count; $i++) {
        $sw = [Diagnostics.Stopwatch]::StartNew()
        Save-Frame
        $left = [int](1000 / $Fps) - $sw.ElapsedMilliseconds
        if ($left -gt 0) { Start-Sleep -Milliseconds $left }
    }
}

function Get-Center($el) {
    $b = $el.Current.BoundingRectangle
    $r = New-Object Win+RECT
    [Win]::GetWindowRect($h, [ref]$r) | Out-Null
    return New-Object System.Drawing.PointF ($b.X + $b.Width / 2 - $r.Left), ($b.Y + $b.Height / 2 - $r.Top)
}

function Move-To($el, [int]$steps = 9) {
    $from = $script:cur; $to = Get-Center $el
    for ($i = 1; $i -le $steps; $i++) {
        $t = $i / $steps; $e = 1 - [math]::Pow(1 - $t, 3)
        $script:cur = New-Object System.Drawing.PointF ($from.X + ($to.X - $from.X) * $e), ($from.Y + ($to.Y - $from.Y) * $e)
        Save-Frame
    }
}

function Click-El([string]$name, [double]$after = 1.2) {
    $el = Get-El $name
    Move-To $el
    Save-Frame 3; Save-Frame 2
    $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Save-Frame 1
    Wait-Frames $after
}

function Scroll-Left([double]$toPercent) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::IsScrollPatternAvailableProperty, $true)
    $sv = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cond) |
        Sort-Object { $_.Current.BoundingRectangle.Height } -Descending | Select-Object -First 1
    $sp = $sv.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    $from = $sp.Current.VerticalScrollPercent
    for ($i = 1; $i -le 6; $i++) {
        $sp.SetScrollPercent(-1, $from + ($toPercent - $from) * $i / 6)
        Save-Frame
    }
}

try {
    Wait-Frames 1.5
    Click-El 'Analizar carpetas' 1.5
    Scroll-Left 45
    Click-El '1 hora' 1.0
    Scroll-Left 0
    Click-El 'Guardar configuración' 1.2
    Click-El 'Instalar servicio' 2.5
    Click-El 'Ejecutar ahora' 1.0
    Click-El 'Analizar carpetas' 3.5
}
finally {
    if (-not $proc.HasExited) { $proc.Kill() }
    Start-Sleep -Milliseconds 500
    if (Test-Path $DemoDir) { Remove-Item $DemoDir -Recurse -Force }
}

$outFull = [IO.Path]::GetFullPath($Out)
New-Item -ItemType Directory -Force (Split-Path $outFull) | Out-Null
$filter = "scale=${Width}:-1:flags=lanczos,split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=5:diff_mode=rectangle"
& ffmpeg -hide_banner -loglevel error -y -framerate $Fps -i (Join-Path $frames 'f%04d.png') -vf $filter -loop 0 $outFull
if ($LASTEXITCODE -ne 0) { throw 'ffmpeg falló.' }
Remove-Item $frames -Recurse -Force
Write-Host ("GIF: {0} ({1:N1} MB, {2} cuadros)" -f $outFull, ((Get-Item $outFull).Length / 1MB), $script:n)
