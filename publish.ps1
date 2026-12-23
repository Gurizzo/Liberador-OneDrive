# Compila la app de escritorio (la misma que corre como tarea programada) lista para usar.
#   .\publish.ps1                 -> dist\ (requiere el runtime de .NET 10 instalado)
#   .\publish.ps1 -SelfContained  -> dist\ (incluye el runtime, no requiere instalar .NET)
#   .\publish.ps1 -SelfContained -UnArchivo -> un solo .exe (así se arma el Release;
#                                             lo usa armar-release.ps1)
#
# Resultado:
#   dist\LiberadorOneDrive.exe            <- la aplicación (ábrela con doble clic)
param(
    [switch]$SelfContained,
    [switch]$UnArchivo,
    [string]$Output = (Join-Path $PSScriptRoot 'dist')
)

$ErrorActionPreference = 'Stop'
$sc = if ($SelfContained) { 'true' } else { 'false' }

$extra = @()
if ($UnArchivo) {
    if (-not $SelfContained) { throw '-UnArchivo va junto con -SelfContained.' }
    # Sin IncludeNativeLibrariesForSelfExtract: las DLL nativas de WPF quedan sueltas junto al .exe en lugar de
    # extraerse en %TEMP%.
    $extra = @('-p:PublishSingleFile=true', '-p:EnableCompressionInSingleFile=true', '-p:DebugType=none')
}

dotnet publish (Join-Path $PSScriptRoot 'src\LiberadorOneDrive.App\LiberadorOneDrive.App.csproj') `
    -c Release -r win-x64 --self-contained $sc -o $Output @extra
if ($LASTEXITCODE -ne 0) { throw 'Falló la publicación de la aplicación' }

# Avisos de terceros (licencias MIT de .NET y WPF), coherentes con la ventana «Acerca de».
Copy-Item (Join-Path $PSScriptRoot 'THIRD-PARTY-NOTICES.txt') $Output -Force

Write-Host ''
Write-Host "Listo. Abre: $Output\LiberadorOneDrive.exe" -ForegroundColor Green
