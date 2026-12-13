# Liberador OneDrive (Xbox)

Una app de escritorio (WPF, .NET 10) y un **servicio de Windows** que mueven periódicamente los clips y capturas de Xbox fuera de OneDrive a una carpeta local. Así OneDrive no se llena y puedes seguir guardando desde la Xbox.

![Demostración](docs/demo.gif)

| Origen (se detecta automáticamente) | Destino (configurable) |
|---|---|
| `%OneDrive%\Vídeos\Xbox Game DVR` | `<unidad de OneDrive>\Xbox multimedia\Videos` |
| `%OneDrive%\Imágenes\Xbox Screenshots` | `<unidad de OneDrive>\Xbox multimedia\Imagenes` |

Todas las rutas se pueden cambiar desde la app. Las subcarpetas de destino se crean solas si no existen.

## Descargar

En [Releases](../../releases) está el `.zip` listo para usar: descomprímelo y abre `LiberadorOneDrive.exe`. Incluye el runtime de .NET, así que no hace falta instalar nada más.

### Probarlo sin tocar nada (modo demo)

```powershell
.\LiberadorOneDrive.exe --demo
```

Crea carpetas de ejemplo en `%TEMP%\LiberadorOneDrive-demo` con clips y capturas ficticios, y simula el servicio. No instala nada, no toca OneDrive y no usa la configuración real.

## Compilar

```powershell
.\publish.ps1
```

Pruebas (MSTest):

```powershell
dotnet test LiberadorOneDrive.sln -c Release
```

El resultado queda así:

```
dist\LiberadorOneDrive.exe                     <- la aplicación: ábrela con doble clic
dist\servicio\LiberadorOneDrive.Service.exe    <- el servicio: lo instala la app, no hace falta abrirlo
```

Usa `.\publish.ps1 -SelfContained` si quieres que funcione en un PC que no tenga .NET 10 instalado.

Si abres el `.exe` del servicio con doble clic, no aparece ninguna consola: se abre la aplicación.

> El servicio se registra apuntando a `dist\servicio\LiberadorOneDrive.Service.exe`. Si mueves la carpeta `dist`, primero desinstala el servicio y luego vuelve a instalarlo.

## Uso

1. Abre `dist\LiberadorOneDrive.exe`. Pide permisos de administrador porque instala y controla un servicio.
2. Revisa las carpetas, el intervalo y las opciones, y pulsa **Guardar configuración**.
3. En **Servicio de Windows**, pulsa **Instalar servicio**. Se instala con la cuenta del sistema (LocalSystem), así que no hace falta contraseña. Funciona aunque entres a Windows solo con PIN o tu cuenta Microsoft no tenga contraseña.
   - Opción avanzada **Usar otra cuenta con contraseña**: la app comprueba la contraseña antes de instalar y, si no es correcta, no instala nada.
4. El servicio arranca solo con Windows. Si cambias algo en la app, el servicio lo aplica a los pocos segundos de guardar.
5. **Ejecutar ahora** lanza un ciclo inmediato. Si el servicio está en marcha, el ciclo lo hace el servicio; si no, lo hace la propia app.

### Opciones

- **Intervalo**: en minutos, horas o días, con botones rápidos (15 min, 30 min, 1 h, 6 h, 1 día).
- **Antigüedad mínima**: no se mueven archivos más recientes que N minutos, para no tocar algo que OneDrive todavía está sincronizando.
- **Si el archivo ya existe en el destino**: renombrar (`archivo (1).mp4`), sobrescribir u omitir.
- **Incluir subcarpetas**: mueve también el contenido de las subcarpetas y conserva su estructura.
- **Organizar por mes**: guarda los archivos en `Videos\2026-12\…`.
- **Eliminar subcarpetas vacías** en OneDrive después de mover.
- **Mantener los archivos descargados** (activada por defecto): marca las carpetas de origen como «Mantener siempre en este dispositivo».
- Nunca se mueven `desktop.ini`, `thumbs.db`, los archivos ocultos o de sistema ni los temporales.

### Acerca de y aviso de versión nueva

- **Acerca de** (botón arriba a la derecha): nombre y versión de la app, autor, enlaces al [portfolio](https://gurizzo.github.io/Portfolio/) y a este repo, y los créditos de lo que es de terceros.
- **Aviso de versión nueva** (en las versiones posteriores a la 1.0.0): al abrir la ventana, como mucho una vez por día, la app mira si hay un Release más nuevo. Si lo hay, muestra un aviso con **Descargar** (abre la página del Release en el navegador) y **Ahora no** (no vuelve a avisar de esa versión). Nunca descarga ni instala nada sola.

## Cosas a tener en cuenta

- **Archivos «solo en línea»**: OneDrive deja los clips solo en la nube. La app y el servicio marcan las carpetas de origen como «Mantener siempre en este dispositivo», y OneDrive los descarga en tu sesión. El servicio solo mueve los archivos que ya están completos en el disco; los demás se quedan para el siguiente ciclo. Para que se descarguen, OneDrive tiene que estar abierto. El primer ciclo puede tardar y gasta ancho de banda.
- **Papelera de OneDrive**: lo que se borra de OneDrive pasa a su papelera online. Esa papelera puede seguir ocupando cuota hasta que la vacíes o hasta que pasen unos 30 días. Si necesitas el espacio enseguida, vacíala desde onedrive.live.com.
- Si mover un archivo falla, se intenta copiar → verificar el tamaño → borrar el original. Si el original no se puede borrar, se elimina la copia para no dejar duplicados.

## Privacidad

- Las carpetas, los archivos y la configuración no salen de la PC.
- Lo único que la app consulta por Internet es `https://api.github.com/repos/Gurizzo/Liberador-OneDrive/releases/latest`, al abrir la ventana y como mucho una vez por día, para saber si hay una versión nueva. Es un pedido público, sin cuentas ni claves, que no manda datos tuyos, de la PC ni de los archivos: solo se identifica como `LiberadorOneDrive`. Como en cualquier conexión, GitHub ve la dirección IP.
- Sin conexión o con un error no pasa nada: la app sigue igual y no muestra errores.
- El servicio de Windows no consulta nada en Internet.

## Archivos

- Configuración: `C:\ProgramData\LiberadorOneDrive\settings.json`
- Estado del servicio: `C:\ProgramData\LiberadorOneDrive\status.json`
- Registro: `C:\ProgramData\LiberadorOneDrive\logs\actividad.log` (también visible en la app)
- Aviso de versión nueva: `%LOCALAPPDATA%\LiberadorOneDrive\actualizaciones.json` (por usuario: la fecha de la última consulta y la versión a la que se le dijo «Ahora no»). En modo demo va dentro de la carpeta de la demo.

## Estructura

```
src/LiberadorOneDrive.Core      Configuración, registro, lógica de movimiento (FileMover) y aviso de versión nueva (Actualizaciones)
src/LiberadorOneDrive.Service   Servicio de Windows (Worker Service). "--once" ejecuta un ciclo y termina
src/LiberadorOneDrive.App       App de escritorio WPF (tema oscuro), instalación del servicio y ventana Acerca de
tests/LiberadorOneDrive.Pruebas Pruebas unitarias (MSTest)
assets/                         Icono (app.ico) compartido por la app y el servicio; se regenera con generar-icono.ps1
docs/demo.gif                   Demostración, grabada con tools/grabar-demo.ps1 (modo --demo + UI Automation + ffmpeg)
```

## Créditos

Lo mismo que muestra la ventana **Acerca de**:

- **.NET, WPF y sus librerías** (incluye `System.ServiceProcess.ServiceController` y `Microsoft.Extensions.Hosting.WindowsServices`; el `.zip` trae el runtime de .NET): Microsoft y .NET Foundation, licencia MIT ([dotnet/runtime](https://github.com/dotnet/runtime/blob/main/LICENSE.TXT), [dotnet/wpf](https://github.com/dotnet/wpf/blob/main/LICENSE.TXT)).
- **Fuentes e íconos de Windows** (Segoe UI, Segoe Fluent Icons, Cascadia Mono, Consolas): Microsoft. Se usan las que ya trae Windows; no se incluyen en la app.
- **Ícono de la app**: diseño propio de Gurizzo, generado con `assets/generar-icono.ps1`.
- Los textos de las licencias van en `THIRD-PARTY-NOTICES.txt`, que `publish.ps1` copia junto a la app.
- Solo para las pruebas (no va en la app): [MSTest](https://github.com/microsoft/testfx), Microsoft, licencia MIT.

Autor: Gurizzo · [Portfolio](https://gurizzo.github.io/Portfolio/)
