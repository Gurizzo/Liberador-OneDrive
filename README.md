# Liberador OneDrive (Xbox)

Una app de escritorio (WPF, .NET 10) y una **tarea programada de Windows** que mueven periódicamente los clips y capturas de Xbox fuera de OneDrive a una carpeta local. Así OneDrive no se llena y puedes seguir guardando desde la Xbox.

![Demostración](docs/demo.gif)

| Origen (se detecta automáticamente) | Destino (configurable) |
|---|---|
| `%OneDrive%\Vídeos\Xbox Game DVR` | `<unidad de OneDrive>\Xbox multimedia\Videos` |
| `%OneDrive%\Imágenes\Xbox Screenshots` | `<unidad de OneDrive>\Xbox multimedia\Imagenes` |

Todas las rutas se pueden cambiar desde la app. Las subcarpetas de destino se crean solas si no existen.

## Descargar

En [Releases](../../releases) hay dos formas de bajarla. Las dos incluyen el runtime de .NET, así que no hace falta instalar nada más (Windows 10/11 de 64 bits):

| Archivo | Para qué |
|---|---|
| `LiberadorOneDrive-vX.Y.Z-setup.exe` | **Instalador.** Se instala solo para tu usuario, sin permisos de administrador, en `%LOCALAPPDATA%\Programs\Liberador OneDrive`. Deja accesos directos en el menú Inicio y, si quieres, en el escritorio, y se desinstala desde **Configuración > Aplicaciones**. |
| `LiberadorOneDrive-vX.Y.Z-win-x64.zip` | **Portable.** Descomprímelo en una carpeta tuya y abre `LiberadorOneDrive.exe`. |

> **Aviso de Windows SmartScreen:** los archivos no están firmados digitalmente (un certificado cuesta dinero), así que la primera vez Windows puede mostrar «Windows protegió su PC». Toca **Más información** y luego **Ejecutar de todas formas**. Si prefieres comprobar el archivo, compara su SHA-256 con el que figura en las notas del Release (`Get-FileHash <archivo>`).

La app no pide permisos de administrador: la tarea que mueve los archivos corre con tu usuario. Solo si vienes de la 1.0.0 o la 1.1.0 (que usaban un servicio de Windows), Windows pide permiso una vez para quitar ese servicio (ver [Migrar desde la 1.0.0 o la 1.1.0](#migrar-desde-la-100-o-la-110)).

### Actualizar y desinstalar

- **Actualizar**: instala la versión nueva encima (o reemplaza la carpeta de la portable). La configuración queda igual. El instalador detiene la tarea antes de copiar los archivos y, si estaba corriendo, la vuelve a iniciar al terminar (con el asistente o en silencio). Con la portable: cierra la tarea desde la app vieja (**Desinstalar**), reemplaza la carpeta y toca **Instalar tarea** en la nueva.
- **Desinstalar** (versión instalada): el desinstalador quita la tarea programada si es la de esa carpeta (la de otra copia no se toca). Si no puede, avisa y desinstala igual: la tarea se puede borrar desde el Programador de tareas de Windows.
- Después pregunta si borrar también la configuración, con **No** por defecto. Si dices que sí, borra solo los archivos propios de la app (ver [Archivos](#archivos)) y no toca tus clips ni capturas ni nada de OneDrive. En una desinstalación silenciosa (`/SILENT`) no borra nada.
- **Portable**: desde la app, toca **Desinstalar** (quita la tarea) y luego borra la carpeta.

### Migrar desde la 1.0.0 o la 1.1.0

Esas versiones movían los archivos con un servicio de Windows. En la 1.1.1 lo reemplaza una tarea programada, porque la cuenta del servicio no podía tocar los clips que Xbox deja con permisos propios (fallaban con «Access to the path is denied»). Al abrir la 1.1.1 la ventana lo detecta y ofrece **Migrar a la tarea**:

- Copia tu configuración y tus totales a `%LOCALAPPDATA%\LiberadorOneDrive` (no se pierden ni se borran antes de tiempo).
- Si la carpeta anterior (`C:\ProgramData\LiberadorOneDrive`) no es de SYSTEM ni de Administradores, la app te muestra las rutas y pide confirmación antes de leerla.
- Windows pide permiso de administrador **una sola vez** para detener y quitar el servicio, su copia en Archivos de programa (`C:\Program Files\Liberador OneDrive`) y su clave del registro (`HKLM\SOFTWARE\LiberadorOneDrive`). Después, ya sin ese permiso, la app quita la regla de «Modificar» que la 1.1.0 puso en tus carpetas (solo esa regla; no toca carpetas que sean enlaces). Esta versión **no borra** `C:\ProgramData\LiberadorOneDrive`: la deja como estaba y, cuando quieras, la puedes borrar a mano, igual que las carpetas `C:\ProgramData\LiberadorOneDrive.anterior-*` que dejó la 1.1.0.
- La tarea se instala recién cuando la app comprueba que el servicio ya no existe (o está detenido y marcado para borrar), para que no muevan los dos a la vez. La app solo da por buena la limpieza si el guion termina con éxito (0) o con «quedó algo sin quitar» (2, con el detalle en el registro); cualquier otro resultado se informa como falla y no se instala la tarea.
- Si el servicio no se pudo quitar, el guion lo vuelve a iniciar para dejarlo como estaba; si ni eso pudo, la ventana dice que quedó detenido. Si no se puede quitar un permiso, la app lo avisa, guarda la lista de carpetas y lo vuelve a intentar al abrirse. Si cancelas el aviso de Windows, no se cambia ningún permiso.

Si prefieres hacerlo a mano, en «Terminal (Administrador)»: `sc.exe stop LiberadorOneDrive` y `sc.exe delete LiberadorOneDrive`.

### Probarlo sin tocar nada (modo demo)

```powershell
.\LiberadorOneDrive.exe --demo
```

Crea carpetas de ejemplo en `%TEMP%\LiberadorOneDrive-demo` con clips y capturas ficticios, y simula la tarea. No instala nada, no toca OneDrive y no usa la configuración real. Si indicas otra carpeta con `--demo <carpeta>`, tiene que estar vacía o ser de una demo anterior; si tiene otros archivos, la app avisa y no toca nada. En cada arranque borra lo que haya en sus subcarpetas `OneDrive`, `datos` y `Xbox multimedia`, aunque lo hayas guardado tú. El resto no lo toca.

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
dist\LiberadorOneDrive.exe     <- la aplicación: ábrela con doble clic (la tarea programada corre este mismo .exe con «--tarea»)
```

Usa `.\publish.ps1 -SelfContained` si quieres que funcione en un PC que no tenga .NET 10 instalado.

Para armar los dos archivos del Release (instalador y zip portable) hace falta [Inno Setup 6](https://jrsoftware.org/isinfo.php) (gratis, `winget install JRSoftware.InnoSetup`):

```powershell
.\armar-release.ps1
```

Deja en `release\` el `-setup.exe`, el `-win-x64.zip` y muestra el SHA-256 de cada uno. La versión sale del `<Version>` de `src\LiberadorOneDrive.App\LiberadorOneDrive.App.csproj`.

## Uso

1. Abre `LiberadorOneDrive.exe` con doble clic (no hace falta «Ejecutar como administrador»; de hecho conviene que no).
2. Revisa las carpetas, el intervalo y las opciones, y pulsa **Guardar configuración**.
3. En **Tarea programada**, pulsa **Instalar tarea**. Se crea una tarea de Windows que corre con **tu usuario**, solo cuando tienes la sesión iniciada, sin contraseña y con privilegios limitados (no los más altos). Se llama `LiberadorOneDrive-<SID de tu usuario>` (puedes verla con `Get-ScheduledTask LiberadorOneDrive-*`). Arranca cuando inicias sesión, no tiene límite de tiempo, corre también con batería, se reinicia si falla y no admite dos copias a la vez. No abre ninguna ventana.
4. Si cambias algo en la app, la tarea lo aplica a los pocos segundos de guardar.
5. **Ejecutar ahora** le pide a la tarea un ciclo inmediato (la inicia antes si estaba detenida). Los archivos los mueve la tarea; en el modo demo los mueve la app, dentro de la carpeta de la demo.
6. Si un ciclo no pudo mover archivos por falta de permisos, la tarjeta **Tarea programada** lo muestra en naranja («no pudo mover N archivo(s) por falta de permisos») sin que tengas que abrir el registro.
7. **Desinstalar** quita la tarea. Los archivos ya movidos y tu configuración no se tocan.

Si abres la app con otra cuenta de administrador (por ejemplo, aceptando el aviso de Windows con las credenciales de otro usuario), la app no instala la tarea: tiene que ser del usuario que tiene la sesión abierta. Si no puede saber quién es, tampoco instala.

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
- **Aviso de versión nueva** (en las versiones posteriores a la 1.0.0): al abrir la ventana, como mucho una vez por día, la app mira si hay un Release más nuevo. Si lo hay, muestra un aviso con **Descargar** (abre en el navegador el archivo que corresponde: el instalador si la app se instaló con él, el zip si es la portable) y **Ahora no** (no vuelve a avisar de esa versión). No descarga ni instala nada sola.

## Cosas a tener en cuenta

- **Archivos «solo en línea»**: OneDrive deja los clips solo en la nube. La app y la tarea marcan las carpetas de origen como «Mantener siempre en este dispositivo», y OneDrive los descarga en tu sesión. La tarea solo mueve los archivos que ya están completos en el disco; los demás se quedan para el siguiente ciclo. Para que se descarguen, OneDrive tiene que estar abierto. El primer ciclo puede tardar y gasta ancho de banda.
- **Papelera de OneDrive**: lo que se borra de OneDrive pasa a su papelera online. Esa papelera puede seguir ocupando cuota hasta que la vacíes o hasta que pasen unos 30 días. Si necesitas el espacio enseguida, vacíala desde onedrive.live.com.
- Si mover un archivo falla, se intenta copiar → verificar el tamaño → borrar el original. Si el original no se puede borrar y sigue ahí, se elimina la copia para no dejar duplicados. Si el original ya no está, se conserva la copia.

## Privacidad

- Las carpetas, los archivos y la configuración no salen de la PC.
- Lo único que la app consulta por Internet es `https://api.github.com/repos/Gurizzo/Liberador-OneDrive/releases/latest`, al abrir la ventana y como mucho una vez por día, para saber si hay una versión nueva. Es un pedido público, sin cuentas ni claves, que no manda datos tuyos, de la PC ni de los archivos: solo se identifica como `LiberadorOneDrive`. Como en cualquier conexión, GitHub ve la dirección IP.
- Sin conexión o con un error no pasa nada: la app sigue igual y no muestra errores.
- La tarea programada no consulta nada en Internet.

## Seguridad

- **La tarea corre con tu usuario, sin elevar.** Es una tarea del Programador de tareas de Windows con tu cuenta, token interactivo y nivel de ejecución «limitado». No usa contraseñas, no corre como SYSTEM ni como administrador, y puede tocar lo mismo que ya puedes tocar tú (incluidos los clips que Xbox deja con permisos propios). La app instala la tarea solo si el usuario del proceso es el mismo que tiene la sesión abierta.
- **La app ya no pide administrador.** Todo lo que escribe (configuración, estado, registro) está en `%LOCALAPPDATA%\LiberadorOneDrive`, tu carpeta. Lo único que necesita permisos es quitar el servicio de la 1.0.0/1.1.0, y eso lo hace un PowerShell de Windows elevado con un guion que viaja en la línea de comandos. El guion con permiso de administrador no ejecuta archivos de la app ni módulos del usuario. Solo quita el servicio, su copia y su clave. No se afirma que sea imposible de abusar: es una reducción del riesgo.
- Las carpetas tienen que tener la forma `X:\carpeta` (un disco de esta PC): no se aceptan rutas de red, `\\?\`, `\\.\` ni `:` después de la unidad. La tarea rechaza mover o escribir archivos dentro de Windows, Archivos de programa y ProgramData, y no sigue enlaces simbólicos, junctions ni unidades hechas con `subst` (compara la ruta real de cada carpeta).
- Al migrar, la configuración anterior se copia solo si es válida (la de la 1.0.0 podía modificarla cualquier usuario de la PC) y, si la carpeta de origen no es de SYSTEM ni de Administradores, solo después de que lo confirmes.
- Si la configuración existe pero no se puede leer (archivo roto, vacío o un enlace), la tarea **no mueve nada** y lo avisa en la ventana, en vez de usar las carpetas por defecto. La ventana muestra valores por defecto y te pide confirmar antes de sobrescribir la configuración guardada.
- Entre discos distintos, la tarea copia siempre a un archivo `.partial` y lo renombra al final: si se corta a mitad (por ejemplo al detenerla), no queda un archivo incompleto con el nombre final. Un `.partial` viejo se sobrescribe en el ciclo siguiente.
- Los archivos que Xbox deja en OneDrive tienen una lista de permisos protegida (solo SYSTEM, Administradores y tu usuario) y la carpeta de OneDrive niega borrar archivos a «Todos»: tu usuario puede mover los clips porque es su dueño con control total.

## Archivos

- Configuración: `%LOCALAPPDATA%\LiberadorOneDrive\settings.json`
- Estado de la tarea y totales: `%LOCALAPPDATA%\LiberadorOneDrive\status.json`
- Registro (también visible en la app): `%LOCALAPPDATA%\LiberadorOneDrive\logs\actividad.log` (con su `.old.log`)
- Pedido de «Ejecutar ahora»: `%LOCALAPPDATA%\LiberadorOneDrive\run-now.flag`
- Lista de carpetas que quedaron por revisar al migrar: `%LOCALAPPDATA%\LiberadorOneDrive\permisos-pendientes.json` (solo existe si quedó algo pendiente)
- Marcador de instalación: `instalado.txt` junto a `LiberadorOneDrive.exe` (lo deja el instalador; la portable no lo tiene). Solo sirve para que el aviso de versión nueva ofrezca el instalador.
- Aviso de versión nueva: `%LOCALAPPDATA%\LiberadorOneDrive\actualizaciones.json` (la fecha de la última consulta y la versión a la que se le dijo «Ahora no»). En modo demo va dentro de la carpeta de la demo.
- La tarea se llama `LiberadorOneDrive-<SID de tu usuario>` en el Programador de tareas de Windows.

## Estructura

```
src/LiberadorOneDrive.Core      Configuración, registro, lógica de movimiento (FileMover), tarea programada, migración y aviso de versión nueva
src/LiberadorOneDrive.App       App de escritorio WPF (tema oscuro) y Acerca de; con «--tarea» corre sin ventana como la tarea programada
tests/LiberadorOneDrive.Pruebas Pruebas unitarias (MSTest)
instalador/                     Instalador de Inno Setup (LiberadorOneDrive.iss) y el marcador instalado.txt
armar-release.ps1               Arma el instalador y el zip portable del Release
assets/                         Icono (app.ico); se regenera con generar-icono.ps1
docs/demo.gif                   Demostración, grabada con tools/grabar-demo.ps1 (modo --demo + UI Automation + ffmpeg)
```

## Créditos

Lo mismo que muestra la ventana **Acerca de**:

- **.NET, WPF y sus librerías** (el instalador y el `.zip` traen el runtime de .NET): Microsoft y .NET Foundation, licencia MIT ([dotnet/runtime](https://github.com/dotnet/runtime/blob/main/LICENSE.TXT), [dotnet/wpf](https://github.com/dotnet/wpf/blob/main/LICENSE.TXT)).
- **Fuentes e íconos de Windows** (Segoe UI, Segoe Fluent Icons, Cascadia Mono, Consolas): Microsoft. Se usan las que ya trae Windows; no se incluyen en la app.
- **Ícono de la app**: diseño propio de Gurizzo, generado con `assets/generar-icono.ps1`.
- Los textos de las licencias van en `THIRD-PARTY-NOTICES.txt`, que `publish.ps1` copia junto a la app.
- Solo para armar el instalador (no va en la app): [Inno Setup](https://jrsoftware.org/isinfo.php), Jordan Russell y Martijn Laan, [licencia de Inno Setup](https://jrsoftware.org/files/is/license.txt) (gratuita, también para uso comercial). El instalador y el desinstalador que genera son de Inno Setup.
- Solo para las pruebas (no va en la app): [MSTest](https://github.com/microsoft/testfx), Microsoft, licencia MIT.

Autor: Gurizzo · [Portfolio](https://gurizzo.github.io/Portfolio/)
