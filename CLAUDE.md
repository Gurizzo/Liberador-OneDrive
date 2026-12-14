# Liberador OneDrive

App de escritorio (WPF, .NET 10) y servicio de Windows que mueven los clips y capturas de Xbox fuera de OneDrive a una carpeta local. Repo público. Más detalle de uso en el `README.md`.

## Compilar, probar y correr
- Windows y SDK de .NET 10.
- `dotnet build LiberadorOneDrive.sln -c Release` y `dotnet test LiberadorOneDrive.sln -c Release` (MSTest, unos segundos).
- `.\publish.ps1` publica la app en `dist\` y el servicio en `dist\servicio\`; `-SelfContained` incluye el runtime (así se arma el `.zip` del Release).
- CI: `.github/workflows/ci.yml` (compilación y pruebas en `windows-latest`). Dependabot: `.github/dependabot.yml` (acciones y NuGet).
- `publish.ps1` copia `THIRD-PARTY-NOTICES.txt` (licencias MIT de .NET y WPF) junto a la app; tiene que coincidir con el Acerca de. Falla si el servicio está en ejecución (no detener el del dueño).
- La app pide administrador por su manifiesto. Para probarla sin UAC y sin tocar nada real: `$env:__COMPAT_LAYER='RunAsInvoker'` y `LiberadorOneDrive.exe --demo <carpeta>` (crea archivos ficticios, usa su propia carpeta de datos y simula el servicio).
- **Nunca probar sobre los archivos reales de OneDrive** ni instalar o cambiar el servicio de Windows sin que lo pida el dueño. En capturas, usar una carpeta demo sin nombre de usuario (por ejemplo `C:\Users\Public\LiberadorDemo`).
- Aviso de versión nueva: compilar con `-p:Version=0.9.0` simula que hay una versión nueva; la versión actual no tiene que avisar; con `HTTPS_PROXY=http://127.0.0.1:1` se simula estar sin conexión. En modo demo el estado (`actualizaciones.json`) va en la carpeta de la demo, que se borra en cada arranque, así que consulta cada vez.

## Estructura
- `src/LiberadorOneDrive.Core`: `Settings`/`SettingsStore`, `FileMover`, `Log`, `AppPaths` (rutas compartidas en `C:\ProgramData\LiberadorOneDrive`; `CarpetaUsuario` en `%LOCALAPPDATA%`), `Actualizaciones` (aviso de versión nueva).
- `src/LiberadorOneDrive.Service`: Worker Service (`--once` hace un ciclo y sale).
- `src/LiberadorOneDrive.App`: `MainWindow` (aviso de versión y botón Acerca de en el encabezado), `VentanaAcercaDe`, `Navegador`, `ServiceManager`, `DemoMode`, `Theme.xaml` (tema oscuro propio, sin librerías de interfaz).
- `tests/LiberadorOneDrive.Pruebas`: MSTest, sin paralelismo porque `AppPaths` es estático.

## Decisiones
- El código viejo está en inglés; lo nuevo va en español (no renombrar lo existente).
- Aviso de versión nueva: solo la ventana consulta `releases/latest`, como mucho una vez por día y sin mandar datos; el servicio no consulta nada. La fecha se anota antes de consultar (un intento fallido cuenta). El enlace se arma con la etiqueta validada, nunca con el `html_url` de la respuesta. Las etiquetas tienen que ser `vX.Y.Z`; otras (`-beta`, nombres) se ignoran. El estado va por usuario en `%LOCALAPPDATA%`. Modelo: `Actualizaciones.cs` de Quita-nodos-3000.
- La app elevada escribe `actualizaciones.json` en una carpeta del usuario: si la carpeta o el archivo son un enlace (junction o simbólico, `ReparsePoint`), no escribe ni consulta.
- Los enlaces se abren con la ruta completa de `explorer.exe` (`%WINDIR%\explorer.exe "<url>"`) (`Navegador.AbrirEnlace`): como la app corre elevada, así el navegador no queda con permisos de administrador. Solo acepta `https://`.
- La versión sale del ensamblado (`<Version>` del `.csproj` de la app); el Acerca de y el aviso la leen de ahí.
- Los créditos del Acerca de, la sección "Créditos" del README y `THIRD-PARTY-NOTICES.txt` tienen que coincidir.
- Se sigue en **.NET 10 (LTS)** (decidido el 13/12/2026): no se usan librerías del runtime de .NET 11 (STS). `dependabot.yml` ignora las versiones mayores de `Microsoft.Extensions.*`, `System.*` y `Microsoft.AspNetCore.*`, así que solo llegan los parches de la 10.x. El paso a la próxima LTS se hace a mano (SDK, `TargetFramework`, CI y paquetes juntos).

## Pendientes
- El repo no tiene licencia (`LICENSE`): decisión del dueño.
- Falta `.gitattributes`.
- Con la ventana en su tamaño mínimo (1020×680) la tarjeta "Actividad" queda casi sin alto, y en la tarjeta "Carpetas" el texto "24 archivos…" se superpone con el título de imágenes. Ya pasaba antes del aviso de versión.
