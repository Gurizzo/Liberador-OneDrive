# Compila la app de escritorio y el servicio listos para usar.
#   .\publish.ps1                 -> dist\ (requiere el runtime de .NET 10 instalado)
#   .\publish.ps1 -SelfContained  -> dist\ (incluye el runtime, no requiere instalar .NET)
#
# Resultado:
#   dist\LiberadorOneDrive.exe            <- la aplicación (ábrela con doble clic)
#   dist\servicio\LiberadorOneDrive.Service.exe   <- el servicio (lo instala la app)
param(
    [switch]$SelfContained,
    [string]$Output = (Join-Path $PSScriptRoot 'dist')
)

$ErrorActionPreference = 'Stop'
$sc = if ($SelfContained) { 'true' } else { 'false' }

$svc = Get-Service -Name 'LiberadorOneDrive' -ErrorAction SilentlyContinue
if ($svc -and $svc.Status -eq 'Running') {
    throw 'El servicio LiberadorOneDrive está en ejecución. Detenlo desde la app antes de volver a publicar.'
}

dotnet publish (Join-Path $PSScriptRoot 'src\LiberadorOneDrive.App\LiberadorOneDrive.App.csproj') `
    -c Release -r win-x64 --self-contained $sc -o $Output
if ($LASTEXITCODE -ne 0) { throw 'Falló la publicación de la aplicación' }

dotnet publish (Join-Path $PSScriptRoot 'src\LiberadorOneDrive.Service\LiberadorOneDrive.Service.csproj') `
    -c Release -r win-x64 --self-contained $sc -o (Join-Path $Output 'servicio')
if ($LASTEXITCODE -ne 0) { throw 'Falló la publicación del servicio' }

# Avisos de terceros (licencias MIT de .NET y WPF), coherentes con la ventana «Acerca de».
Copy-Item (Join-Path $PSScriptRoot 'THIRD-PARTY-NOTICES.txt') $Output -Force

Write-Host ''
Write-Host "Listo. Abre: $Output\LiberadorOneDrive.exe" -ForegroundColor Green
