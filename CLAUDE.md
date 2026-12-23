# Liberador OneDrive

App de escritorio (WPF, .NET 10) y tarea programada de Windows que mueven los clips y capturas de Xbox fuera de OneDrive a una carpeta local. Repo público. Más detalle de uso en el `README.md`.

## Compilar, probar y correr
- Windows y SDK de .NET 10.
- `dotnet build LiberadorOneDrive.sln -c Release` y `dotnet test LiberadorOneDrive.sln -c Release` (MSTest, unos segundos).
- `.\publish.ps1` publica la app en `dist\`; `-SelfContained -UnArchivo` incluye el runtime en un solo `.exe`. `.\armar-release.ps1` arma el instalador (Inno Setup 6) y el zip portable en `release\` y muestra sus SHA-256.
- CI: `.github/workflows/ci.yml` (compilación y pruebas en `windows-latest`). Dependabot: `.github/dependabot.yml` (acciones y NuGet).
- `publish.ps1` copia `THIRD-PARTY-NOTICES.txt` (licencias MIT de .NET y WPF) junto a la app; tiene que coincidir con el Acerca de.
- La app **no pide administrador** (manifiesto `asInvoker`). Modo demo, aislado y sin tocar nada real: `LiberadorOneDrive.exe --demo <carpeta>` (crea archivos ficticios, usa su propia carpeta de datos y simula la tarea; el usuario se muestra como `PC-DEMO\usuario`). En capturas, usar una carpeta demo sin nombre de usuario (por ejemplo `C:\Users\Public\LiberadorDemo`).
- **Prueba real de la tarea** (a mano; en CI se omite): `$env:LIBERADOR_PRUEBA_TAREA = "<ruta de LiberadorOneDrive.exe compilado>"` y `dotnet test --filter Name~LaTareaReal`. Crea una tarea con **otro nombre** (`LiberadorOneDrive-prueba-…`) y datos inventados en una carpeta temporal (`--tarea --datos <carpeta>`), comprueba que corre sin elevar, sin ventana, sin duplicarse, que «Ejecutar ahora» mueve el archivo y que al quitarla el proceso se detiene, y la borra al terminar.
- **Nunca probar sobre la instalación real del dueño** ni sobre los archivos reales de OneDrive: ni la tarea `LiberadorOneDrive`, ni `%LOCALAPPDATA%\LiberadorOneDrive`, ni, si todavía existen de la 1.1.0, el servicio, `C:\ProgramData\LiberadorOneDrive`, `C:\Program Files\Liberador OneDrive` y `HKLM\SOFTWARE\LiberadorOneDrive`. La migración real se prueba con el dueño presente.
- Aviso de versión nueva: compilar con `-p:Version=0.9.0` simula que hay una versión nueva; la versión actual no tiene que avisar; con `HTTPS_PROXY=http://127.0.0.1:1` se simula estar sin conexión. En modo demo el estado (`actualizaciones.json`) va en la carpeta de la demo, que se borra en cada arranque, así que consulta cada vez.

## Estructura
- `src/LiberadorOneDrive.Core`: `Settings`/`SettingsStore`/`StatusStore`, `FileMover`, `Log`, `AppPaths` (todo en `%LOCALAPPDATA%\LiberadorOneDrive`), `TareaProgramada` (COM del Programador de tareas, definición XML y chequeo del usuario de la sesión), `CicloDeLaTarea` (el bucle de la tarea), `MigracionDeDatos` y `ServicioAnterior` (migración desde 1.0.0/1.1.0), `Seguridad` (`RutasProtegidas`, `Enlaces`), `ManejoSeguro` (ruta real), `Actualizaciones` (aviso de versión nueva).
- `src/LiberadorOneDrive.App`: `Program` (`Main` propio: `--tarea` corre sin WPF; `--orden-tarea detener|quitar` para el instalador), `MainWindow`, `GestorDeLaTarea` (la tarea de esta copia; simulada en la demo), `VentanaAcercaDe`, `Navegador`, `DemoMode`, `Theme.xaml` (tema oscuro propio, sin librerías de interfaz).
- `tests/LiberadorOneDrive.Pruebas`: MSTest, sin paralelismo porque `AppPaths` es estático.

## Decisiones
- El código viejo está en inglés; lo nuevo va en español (no renombrar lo existente).
- **Tarea programada en lugar de servicio (v1.1.1, decidido el 23/12/2026).** Los clips de Xbox llegan con una lista de permisos protegida y la cuenta virtual del servicio de la 1.1.0 no podía moverlos; se descartó volver a LocalSystem. La tarea corre con el usuario de la sesión, token interactivo (`InteractiveToken`), `LeastPrivilege`, sin contraseña, sin límite de tiempo (`PT0S`), con batería, `IgnoreNew`, reinicio si falla, disparador al iniciar sesión. `TareaProgramada.Xml` es la única definición y tiene pruebas.
- La tarea corre `LiberadorOneDrive.exe --tarea`: es la misma app (WinExe, sin consola) con un `Main` que no carga WPF. Un `Mutex` por sesión evita dos copias aunque se abra a mano; el `.exe` sale con código 3 si ya hay otra.
- **Usuario de la sesión:** `TareaProgramada.MotivoParaNoInstalar` compara el usuario del proceso con el de la sesión (`WTSQuerySessionInformation`). Si no coinciden (app elevada con otra cuenta) o no se puede saber, no se instala.
- **Datos en `%LOCALAPPDATA%\LiberadorOneDrive`** (escribibles con el usuario; lo comparten la ventana y la tarea). Nada que corra elevado confía en archivos o ejecutables que un programa sin privilegios pueda cambiar: lo único elevado es la limpieza del servicio viejo, que es un PowerShell de Windows con el guion en la línea de comandos (`ServicioAnterior.Guion`, probado sin administrador contra carpetas y una clave de HKCU de prueba), nunca la app.
- **Migración:** primero se copia la configuración (válida) y los totales (`MigracionDeDatos`, solo copia); después se quita el servicio y recién entonces se instala la tarea, para que nunca muevan los dos a la vez. El guion sale con 1 si no pudo detener/quitar el servicio (no toca nada más y no se instala la tarea), con 2 si el servicio se quitó pero algo del resto quedó. Los permisos del servicio se quitan por SID con la API de .NET: tras `sc delete` Windows ya no resuelve el nombre y `icacls` falla (error 1332).
- Si la tarea apunta a otra ruta (otra copia de la app), la ventana lo marca y ofrece «Reinstalar aquí». Al abrirse, la ventana inicia la tarea de esta copia si estaba detenida (después de actualizar).
- «Ejecutar ahora» escribe `run-now.flag` (la tarea ejecuta cuando cambia su fecha); si la tarea estaba detenida, la inicia y espera unos segundos antes de escribir el pedido, porque ignora los anteriores a su arranque. Así los archivos los mueve siempre un solo proceso.
- Los errores de permisos se cuentan aparte (`MoveResult.SinPermiso`, `ServiceStatus.UltimosSinPermiso`) y la ventana los muestra sin abrir el registro.
- Aviso de versión nueva: solo la ventana consulta `releases/latest`, como mucho una vez por día y sin mandar datos; la tarea no consulta nada. La fecha se anota antes de consultar (un intento fallido cuenta). El enlace se arma con la etiqueta validada, nunca con el `html_url` de la respuesta. Las etiquetas tienen que ser `vX.Y.Z`; otras (`-beta`, nombres) se ignoran. Modelo: `Actualizaciones.cs` de Quita-nodos-3000.
- Los enlaces se abren con la ruta completa de `explorer.exe` (`%WINDIR%\explorer.exe "<url>"`) (`Navegador.AbrirEnlace`). Solo acepta `https://`.
- La versión sale del ensamblado (`<Version>` del `.csproj` de la app); el Acerca de y el aviso la leen de ahí.
- Los créditos del Acerca de, la sección «Créditos» del README y `THIRD-PARTY-NOTICES.txt` tienen que coincidir.
- Se sigue en **.NET 10 (LTS)** (decidido el 13/12/2026): no se usan librerías del runtime de .NET 11 (STS). `dependabot.yml` ignora las versiones mayores de `Microsoft.Extensions.*`, `System.*` y `Microsoft.AspNetCore.*`, así que solo llegan los parches de la 10.x. El paso a la próxima LTS se hace a mano (SDK, `TargetFramework`, CI y paquetes juntos).
- Instalador (`instalador\LiberadorOneDrive.iss`): por usuario, mismo `AppId`; solo ejecuta `--orden-tarea` si la app instalada es 1.1.1 o más (una más vieja pediría administrador y abriría la ventana).

## Pendientes
- El repo no tiene licencia (`LICENSE`): decisión del dueño.
- `docs/demo.gif` es de la 1.1.0 (muestra «Instalar servicio»): volver a grabarlo con `tools\grabar-demo.ps1`.
- No se pudo probar con el dueño presente: la migración real con el aviso de administrador y el instalador sobre una 1.1.0 instalada.
- Con la ventana en su tamaño mínimo (1020×680) la tarjeta «Actividad» queda casi sin alto, y en la tarjeta «Carpetas» el texto «24 archivos…» se superpone con el título de imágenes. Ya pasaba antes del aviso de versión nueva.
