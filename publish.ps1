# Compila la app de escritorio y el servicio listos para usar.
#   .\publish.ps1                 -> dist\ (requiere el runtime de .NET 10 instalado)
#   .\publish.ps1 -SelfContained  -> dist\ (incluye el runtime, no requiere instalar .NET)
#   .\publish.ps1 -SelfContained -UnArchivo -> un solo .exe por programa (así se arma el Release;
#                                             lo usa armar-release.ps1)
#
# Resultado:
#   dist\LiberadorOneDrive.exe            <- la aplicación (ábrela con doble clic)
#   dist\servicio\LiberadorOneDrive.Service.exe   <- el servicio (lo instala la app)
param(
    [switch]$SelfContained,
    [switch]$UnArchivo,
    [string]$Output = (Join-Path $PSScriptRoot 'dist')
)

$ErrorActionPreference = 'Stop'
$sc = if ($SelfContained) { 'true' } else { 'false' }

# Si el servicio corre desde la carpeta de salida, sus archivos están en uso: se frena (no se detiene
# el servicio de nadie). Si corre desde otra carpeta, no molesta.
$svc = Get-Service -Name 'LiberadorOneDrive' -ErrorAction SilentlyContinue
if ($svc -and $svc.Status -eq 'Running') {
    $rutaServicio = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\LiberadorOneDrive' -ErrorAction SilentlyContinue).ImagePath
    $salidaCompleta = [IO.Path]::GetFullPath($Output).TrimEnd('\') + '\'
    if (-not $rutaServicio -or $rutaServicio.IndexOf($salidaCompleta, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
        throw "El servicio LiberadorOneDrive está en ejecución desde $Output. Detenlo desde la app antes de volver a publicar."
    }
}

$extra = @()
if ($UnArchivo) {
    if (-not $SelfContained) { throw '-UnArchivo va junto con -SelfContained.' }
    # Sin IncludeNativeLibrariesForSelfExtract: las DLL nativas de WPF quedan sueltas junto al .exe en lugar de
    # extraerse en %TEMP% (que cualquier proceso del usuario puede escribir) desde una app que corre elevada.
    $extra = @('-p:PublishSingleFile=true', '-p:EnableCompressionInSingleFile=true', '-p:DebugType=none')
}

dotnet publish (Join-Path $PSScriptRoot 'src\LiberadorOneDrive.App\LiberadorOneDrive.App.csproj') `
    -c Release -r win-x64 --self-contained $sc -o $Output @extra
if ($LASTEXITCODE -ne 0) { throw 'Falló la publicación de la aplicación' }

dotnet publish (Join-Path $PSScriptRoot 'src\LiberadorOneDrive.Service\LiberadorOneDrive.Service.csproj') `
    -c Release -r win-x64 --self-contained $sc -o (Join-Path $Output 'servicio') @extra
if ($LASTEXITCODE -ne 0) { throw 'Falló la publicación del servicio' }

# Avisos de terceros (licencias MIT de .NET y WPF), coherentes con la ventana «Acerca de».
Copy-Item (Join-Path $PSScriptRoot 'THIRD-PARTY-NOTICES.txt') $Output -Force

Write-Host ''
Write-Host "Listo. Abre: $Output\LiberadorOneDrive.exe" -ForegroundColor Green
