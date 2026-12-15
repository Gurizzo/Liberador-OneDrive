# Arma los dos archivos del Release en release\:
#   LiberadorOneDrive-vX.Y.Z-setup.exe    <- instalador (Inno Setup 6, por usuario, sin administrador)
#   LiberadorOneDrive-vX.Y.Z-win-x64.zip  <- portable: se descomprime y se usa
# La versión sale del <Version> del .csproj de la app (el único lugar donde se define).
#
#   .\armar-release.ps1
#   .\armar-release.ps1 -Iscc "C:\ruta\ISCC.exe"
#
# Inno Setup 6 es gratis: winget install JRSoftware.InnoSetup
param(
    [string]$Iscc
)

$ErrorActionPreference = 'Stop'
$raiz = $PSScriptRoot
$salida = Join-Path $raiz 'release'
$carpetaApp = Join-Path $salida 'LiberadorOneDrive'

[xml]$proyecto = Get-Content (Join-Path $raiz 'src\LiberadorOneDrive.App\LiberadorOneDrive.App.csproj')
$version = ($proyecto.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ }) | Select-Object -First 1
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "No se pudo leer la versión del .csproj (salió '$version')." }
$etiqueta = "v$version"

if (-not $Iscc) {
    $candidatos = @(
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
    )
    $Iscc = $candidatos | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $Iscc) { throw 'No se encontró Inno Setup 6 (ISCC.exe). Instalalo con: winget install JRSoftware.InnoSetup' }
}

# 1. Publicación autocontenida, un .exe por programa (como el zip de la v1.0.0).
if (Test-Path $carpetaApp) { Remove-Item $carpetaApp -Recurse -Force }
& (Join-Path $raiz 'publish.ps1') -SelfContained -UnArchivo -Output $carpetaApp
if (-not (Test-Path (Join-Path $carpetaApp 'LiberadorOneDrive.exe'))) { throw 'Falta LiberadorOneDrive.exe en la publicación.' }
if (-not (Test-Path (Join-Path $carpetaApp 'servicio\LiberadorOneDrive.Service.exe'))) { throw 'Falta el servicio en la publicación.' }

# 2. Zip portable: carpeta LiberadorOneDrive\ adentro, sin el marcador del instalador.
$zip = Join-Path $salida "LiberadorOneDrive-$etiqueta-win-x64.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
# Entrada por entrada con «/» como separador: Compress-Archive y ZipFile.CreateFromDirectory de Windows
# PowerShell 5.1 guardan las rutas con «\», que otras herramientas no entienden.
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$flujo = [IO.File]::Open($zip, [IO.FileMode]::CreateNew)
try {
    $archivoZip = New-Object IO.Compression.ZipArchive($flujo, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $base = (Get-Item $carpetaApp).FullName.TrimEnd('\') + '\'
        foreach ($archivo in Get-ChildItem $carpetaApp -Recurse -File) {
            $nombre = 'LiberadorOneDrive/' + $archivo.FullName.Substring($base.Length).Replace('\', '/')
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archivoZip, $archivo.FullName, $nombre, [IO.Compression.CompressionLevel]::Optimal)
        }
    } finally { $archivoZip.Dispose() }
} finally { $flujo.Dispose() }

# 3. Instalador.
& $Iscc /Q "/DVersion=$version" "/DCarpeta=$carpetaApp" "/DSalida=$salida" (Join-Path $raiz 'instalador\LiberadorOneDrive.iss')
if ($LASTEXITCODE -ne 0) { throw 'Falló Inno Setup.' }
$setup = Join-Path $salida "LiberadorOneDrive-$etiqueta-setup.exe"

Write-Host ''
foreach ($archivo in @($setup, $zip)) {
    $info = Get-Item $archivo
    $hash = (Get-FileHash $archivo -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-Host ("{0}  {1:N1} MB  SHA-256 {2}" -f $info.Name, ($info.Length / 1MB), $hash) -ForegroundColor Green
}
