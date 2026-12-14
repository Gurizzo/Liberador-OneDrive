# Liberador OneDrive

App de escritorio (WPF, .NET 10) y servicio de Windows que mueven los clips y capturas de Xbox fuera de OneDrive a una carpeta local. Repo público. Más detalle de uso en el `README.md`.

## Compilar, probar y correr
- Windows y SDK de .NET 10.
- `dotnet build LiberadorOneDrive.sln -c Release` y `dotnet test LiberadorOneDrive.sln -c Release` (MSTest, unos segundos).
- `.\publish.ps1` publica la app en `dist\` y el servicio en `dist\servicio\`; `-SelfContained` incluye el runtime y `-UnArchivo` deja un `.exe` comprimido por programa, con las DLL nativas sueltas al lado (nunca `IncludeNativeLibrariesForSelfExtract`: extraería DLL en `%TEMP%` desde una app elevada).
- `.\armar-release.ps1` arma en `release\` los dos archivos del Release: `LiberadorOneDrive-vX.Y.Z-setup.exe` (Inno Setup 6, `instalador\LiberadorOneDrive.iss`) y `LiberadorOneDrive-vX.Y.Z-win-x64.zip` (portable), y muestra sus SHA-256. Necesita Inno Setup 6 (`winget install JRSoftware.InnoSetup`; en esta PC está en `%LOCALAPPDATA%\Programs\Inno Setup 6`).
- CI: `.github/workflows/ci.yml` (compilación y pruebas en `windows-latest`). Dependabot: `.github/dependabot.yml` (acciones y NuGet).
- `publish.ps1` copia `THIRD-PARTY-NOTICES.txt` (licencias MIT de .NET y WPF) junto a la app; tiene que coincidir con el Acerca de. Falla si el servicio está en ejecución desde la carpeta de salida (no detener el del dueño); si corre desde otra carpeta, sigue.
- La app pide administrador por su manifiesto. Para probarla sin UAC y sin tocar nada real: `$env:__COMPAT_LAYER='RunAsInvoker'` y `LiberadorOneDrive.exe --demo <carpeta>` (crea archivos ficticios, usa su propia carpeta de datos y simula el servicio).
- Probar el instalador sin tocar la configuración real: compilar un setup de prueba con `iscc /DVersion=X.Y.Z /DCarpeta=release\LiberadorOneDrive /DCarpetaDatos=C:\Users\Public\LiberadorPrueba\datos /DCarpetaUsuario=C:\Users\Public\LiberadorPrueba\usuario /FLiberador-prueba-setup /O<carpeta temporal> instalador\LiberadorOneDrive.iss`, con archivos ficticios en esa carpeta. Ese setup no se publica. El servicio real del dueño corre desde `dist\servicio` del clon principal: el instalador no lo toca porque es de otra carpeta.
- **Nunca probar sobre los archivos reales de OneDrive** ni instalar o cambiar el servicio de Windows sin que lo pida el dueño. En capturas, usar una carpeta demo sin nombre de usuario (por ejemplo `C:\Users\Public\LiberadorDemo`).
- Aviso de versión nueva: compilar con `-p:Version=0.9.0` simula que hay una versión nueva; la versión actual no tiene que avisar; con `HTTPS_PROXY=http://127.0.0.1:1` se simula estar sin conexión. En modo demo el estado (`actualizaciones.json`) va en la carpeta de la demo, que se borra en cada arranque, así que consulta cada vez.

## Estructura
- `src/LiberadorOneDrive.Core`: `Settings`/`SettingsStore`, `FileMover`, `Log`, `AppPaths` (rutas compartidas en `C:\ProgramData\LiberadorOneDrive`; `CarpetaUsuario` en `%LOCALAPPDATA%`), `Actualizaciones` (aviso de versión nueva).
- `src/LiberadorOneDrive.Service`: Worker Service (`--once` hace un ciclo y sale).
- `src/LiberadorOneDrive.App`: `MainWindow` (aviso de versión y botón Acerca de en el encabezado), `VentanaAcercaDe`, `Navegador`, `ServiceManager`, `DemoMode`, `Theme.xaml` (tema oscuro propio, sin librerías de interfaz).
- `instalador/`: `LiberadorOneDrive.iss` (Inno Setup) e `instalado.txt` (marcador que deja el instalador junto a la app).
- `tests/LiberadorOneDrive.Pruebas`: MSTest, sin paralelismo porque `AppPaths` es estático.

## Decisiones
- El código viejo está en inglés; lo nuevo va en español (no renombrar lo existente).
- Aviso de versión nueva: solo la ventana consulta `releases/latest`, como mucho una vez por día y sin mandar datos; el servicio no consulta nada. La fecha se anota antes de consultar (un intento fallido cuenta). El enlace se arma con la etiqueta validada, nunca con el `html_url` de la respuesta. Las etiquetas tienen que ser `vX.Y.Z`; otras (`-beta`, nombres) se ignoran. El estado va por usuario en `%LOCALAPPDATA%`. Modelo: `Actualizaciones.cs` de Quita-nodos-3000.
- La app elevada escribe `actualizaciones.json` en una carpeta del usuario: si la carpeta o el archivo son un enlace (junction o simbólico, `ReparsePoint`), no escribe ni consulta.
- Los enlaces se abren con la ruta completa de `explorer.exe` (`%WINDIR%\explorer.exe "<url>"`) (`Navegador.AbrirEnlace`): como la app corre elevada, así el navegador no queda con permisos de administrador. Solo acepta `https://`.
- La versión sale del ensamblado (`<Version>` del `.csproj` de la app, único lugar donde se define); el Acerca de, el aviso y `armar-release.ps1` la leen de ahí.
- Instalador (desde 1.1.0, decidido el 14/12/2026): Inno Setup por usuario (`PrivilegesRequired=lowest`, sin poder pasar a administrador), `AppId` fijo `{3E7A1C52-9B4D-4F86-A0E3-6D2C8B5F1A94}` (no cambiarlo). El servicio lo sigue instalando la app; el instalador solo lo toca con `LiberadorOneDrive.exe --servicio actualizar|quitar` (y `--borrar-configuracion`), que Windows eleva por el manifiesto, y solo si es el de esa misma copia (`ServicioRegistrado.EsDeEstaCopia`). Desinstalar quita el servicio en `InitializeUninstall` y, si no puede, cancela todo. Pregunta si borrar la configuración (No por defecto): solo archivos propios por nombre exacto (`ConfiguracionPropia`), exige `settings.json` (o `actualizaciones.json`), no entra en enlaces y en `/SILENT` no borra nada. Primero intenta sin elevar (sirve para el setup de prueba) y lo que queda en ProgramData lo borra la app elevada.
- Seguridad (auditoría del 14/12/2026, PR #10): el servicio puede correr como SYSTEM, así que:
  - `C:\ProgramData\LiberadorOneDrive` tiene permisos cerrados (`PermisosDeDatos`): SYSTEM y Administradores con control total, la cuenta del servicio (si no es LocalSystem) con Modificar y Usuarios con lectura. Sin herencia de ProgramData. La app al abrirse y al guardar, y el servicio al arrancar como SYSTEM, los reaplican (así se corrige la v1.0.0, que daba Modificar a usuarios autenticados). «Ejecutar ahora» (`run-now.flag`) lo escribe la app, que siempre corre elevada.
  - Windows ejecuta la copia de `%ProgramFiles%\Liberador OneDrive\servicio` (`CopiaDelServicio`, con SHA-256), nunca la de la carpeta de la app. `HKLM\SOFTWARE\LiberadorOneDrive\CarpetaDeOrigen` dice desde qué copia de la app se instaló. «Desinstalar» borra la copia y la clave. Si el servicio registrado no es la copia protegida (instalado con la v1.0.0), la ventana avisa que hay que reinstalarlo.
  - `RutasProtegidas`: ni la configuración (`Settings.Validate`) ni `FileMover` aceptan orígenes o destinos dentro de `%WINDIR%`, Archivos de programa (x64 y x86) ni ProgramData. `Enlaces`: `FileMover` no sigue enlaces simbólicos ni junctions (origen, destino, subcarpetas, archivos) y `Log` no escribe a través de enlaces. Las carpetas de OneDrive son «reparse points» de la nube pero no enlaces: se distinguen con `LinkTarget`.
- El aviso de versión arma el enlace al archivo con el prefijo fijo `releases/download/` y la etiqueta validada: con `instalado.txt` junto a la app ofrece el `-setup.exe`; sin él, el `-win-x64.zip`. Por eso **los dos archivos tienen que estar en cada Release con esos nombres exactos**.
- Los créditos del Acerca de, la sección "Créditos" del README y `THIRD-PARTY-NOTICES.txt` tienen que coincidir.
- Se sigue en **.NET 10 (LTS)** (decidido el 13/12/2026): no se usan librerías del runtime de .NET 11 (STS). `dependabot.yml` ignora las versiones mayores de `Microsoft.Extensions.*`, `System.*` y `Microsoft.AspNetCore.*`, así que solo llegan los parches de la 10.x. El paso a la próxima LTS se hace a mano (SDK, `TargetFramework`, CI y paquetes juntos).

## Pendientes
- La app corre elevada desde una carpeta que el usuario puede modificar (por usuario o portable). Es lo normal en una instalación por usuario y no da más permisos que los que ya pide el aviso de UAC, pero conviene tenerlo presente.
- Instalar, actualizar y quitar el servicio real (copia en Program Files, UAC, rechazo del UAC) no se probó en la PC del dueño porque su servicio está instalado con el mismo nombre: probarlo cuando él lo decida.
- El servicio (`LiberadorOneDrive.Service.exe`) no lleva la versión de la app en sus propiedades (dice 1.0.0).
- Los archivos no están firmados (SmartScreen avisa la primera vez).
- El repo no tiene licencia (`LICENSE`): decisión del dueño.
- Con la ventana en su tamaño mínimo (1020×680) la tarjeta "Actividad" queda casi sin alto, y en la tarjeta "Carpetas" el texto "24 archivos…" se superpone con el título de imágenes. Ya pasaba antes del aviso de versión.
