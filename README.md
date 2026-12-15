# Liberador OneDrive (Xbox)

Una app de escritorio (WPF, .NET 10) y un **servicio de Windows** que mueven periódicamente los clips y capturas de Xbox fuera de OneDrive a una carpeta local. Así OneDrive no se llena y puedes seguir guardando desde la Xbox.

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

La app pide permiso de administrador al abrirse porque instala y controla un servicio de Windows; el instalador no.

### Actualizar y desinstalar

- **Actualizar**: instala la versión nueva encima (o reemplaza la carpeta de la portable). La configuración queda igual. Si el servicio se instaló desde la carpeta instalada y cambió, el instalador copia la versión nueva del servicio (Windows pide permiso de administrador). Con la portable: desinstala el servicio desde la app vieja y vuelve a instalarlo desde la nueva.
- **Desinstalar** (versión instalada): si el servicio de Windows se instaló desde esa carpeta, el desinstalador lo detiene y lo quita antes de empezar, y para eso Windows pide permiso de administrador. Si no se puede, **no desinstala nada** y explica cómo quitarlo a mano (`sc.exe stop LiberadorOneDrive` y `sc.exe delete LiberadorOneDrive` en una terminal de administrador, y borrar `C:\Program Files\Liberador OneDrive`). Un servicio instalado desde otra copia de la app no se toca.
- Después pregunta si borrar también la configuración, con **No** por defecto. Si dices que sí, borra solo los archivos propios de la app (ver [Archivos](#archivos)) y nunca tus clips ni capturas ni nada de OneDrive. En una desinstalación silenciosa (`/SILENT`) no borra nada.
- **Portable**: desde la app, desinstala el servicio y luego borra la carpeta.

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

Para armar los dos archivos del Release (instalador y zip portable) hace falta [Inno Setup 6](https://jrsoftware.org/isinfo.php) (gratis, `winget install JRSoftware.InnoSetup`):

```powershell
.\armar-release.ps1
```

Deja en `release\` el `-setup.exe`, el `-win-x64.zip` y muestra el SHA-256 de cada uno. La versión sale del `<Version>` de `src\LiberadorOneDrive.App\LiberadorOneDrive.App.csproj`.

Si abres el `.exe` del servicio con doble clic, no aparece ninguna consola: se abre la aplicación.

> Al instalar el servicio, la app copia `servicio\` a `C:\Program Files\Liberador OneDrive\servicio\` y Windows lo ejecuta desde ahí. Si publicas una versión nueva del servicio, desinstálalo y vuelve a instalarlo desde la app (el instalador lo hace solo).

## Uso

1. Abre `dist\LiberadorOneDrive.exe`. Pide permisos de administrador porque instala y controla un servicio.
2. Revisa las carpetas, el intervalo y las opciones, y pulsa **Guardar configuración**.
3. En **Servicio de Windows**, pulsa **Instalar servicio**. La app copia el servicio a `C:\Program Files\Liberador OneDrive\servicio` (donde solo escriben los administradores) y lo registra desde ahí. Se instala con **su propia cuenta**, `NT SERVICE\LiberadorOneDrive` (una «cuenta virtual» que Windows crea con el servicio): no hace falta contraseña, funciona aunque entres a Windows solo con PIN y el servicio **solo puede escribir en tus carpetas de origen y destino** (ver [Seguridad](#seguridad)).
   - Opción avanzada **Usar otra cuenta con contraseña**: el servicio corre con esa cuenta y la app le da los mismos permisos en las carpetas. Tiene que ser una **cuenta estándar, sin permisos de administrador** (la app rechaza las de administrador, que suele ser la tuya). Comprueba la contraseña antes de instalar y, si no es correcta, no instala nada. Necesita la contraseña de la cuenta (el PIN no sirve). Lo normal es dejar la casilla sin marcar.
4. El servicio arranca solo con Windows. Si cambias algo en la app, el servicio lo aplica a los pocos segundos de guardar.
5. **Ejecutar ahora** le pide al servicio un ciclo inmediato. Si está detenido, la app ofrece iniciarlo: los archivos los mueve siempre el servicio, con su cuenta, nunca la app (que corre como administrador). En el modo demo los mueve la app, dentro de la carpeta de la demo.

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
- **Aviso de versión nueva** (en las versiones posteriores a la 1.0.0): al abrir la ventana, como mucho una vez por día, la app mira si hay un Release más nuevo. Si lo hay, muestra un aviso con **Descargar** (abre en el navegador el archivo que corresponde: el instalador si la app se instaló con él, el zip si es la portable) y **Ahora no** (no vuelve a avisar de esa versión). Nunca descarga ni instala nada sola.

## Cosas a tener en cuenta

- **Archivos «solo en línea»**: OneDrive deja los clips solo en la nube. La app y el servicio marcan las carpetas de origen como «Mantener siempre en este dispositivo», y OneDrive los descarga en tu sesión. El servicio solo mueve los archivos que ya están completos en el disco; los demás se quedan para el siguiente ciclo. Para que se descarguen, OneDrive tiene que estar abierto. El primer ciclo puede tardar y gasta ancho de banda.
- **Papelera de OneDrive**: lo que se borra de OneDrive pasa a su papelera online. Esa papelera puede seguir ocupando cuota hasta que la vacíes o hasta que pasen unos 30 días. Si necesitas el espacio enseguida, vacíala desde onedrive.live.com.
- Si mover un archivo falla, se intenta copiar → verificar el tamaño → borrar el original. Si el original no se puede borrar, se elimina la copia para no dejar duplicados.

## Privacidad

- Las carpetas, los archivos y la configuración no salen de la PC.
- Lo único que la app consulta por Internet es `https://api.github.com/repos/Gurizzo/Liberador-OneDrive/releases/latest`, al abrir la ventana y como mucho una vez por día, para saber si hay una versión nueva. Es un pedido público, sin cuentas ni claves, que no manda datos tuyos, de la PC ni de los archivos: solo se identifica como `LiberadorOneDrive`. Como en cualquier conexión, GitHub ve la dirección IP.
- Sin conexión o con un error no pasa nada: la app sigue igual y no muestra errores.
- El servicio de Windows no consulta nada en Internet.

## Seguridad

- **Cuenta del servicio.** Desde la 1.1.0 el servicio no corre como SYSTEM sino como `NT SERVICE\LiberadorOneDrive`, una cuenta sin contraseña que solo tiene los permisos que le da la app:
  - **Modificar** en las carpetas de origen (vídeos e imágenes) y en la de destino, y en lo que haya adentro. La app se lo da al instalar y al guardar, y se lo quita a las carpetas que dejas de usar y al desinstalar (solo quita la regla que agregó ella; las carpetas quedan anotadas en `HKLM\SOFTWARE\LiberadorOneDrive`).
  - En `C:\ProgramData\LiberadorOneDrive`: lectura de la configuración y escritura solo en `status.json` y en la carpeta `logs`.
  - Si la carpeta de destino no existe (por ejemplo `C:\Xbox multimedia`), la app la crea con permisos propios: tú, el sistema, los administradores y el servicio. Así no hereda el «Modificar» para todos los usuarios que tiene la raíz de `C:\`. Si ya existe y otros usuarios pueden escribir en ella o en sus subcarpetas (por ejemplo, la creó la v1.0.0), la app ofrece cerrarla: todo lo de adentro queda a nombre de Administradores y sin reglas propias, y se quitan los enlaces que haya. Los archivos no se tocan.
  - Si `C:\ProgramData\LiberadorOneDrive` es un enlace (cualquier usuario puede crear carpetas en ProgramData), la app quita el enlace y crea la carpeta de verdad.
  - Si la carpeta la podían modificar otros usuarios (así la dejaba la v1.0.0) o la creó otro usuario, la app no la arregla en el lugar: la aparta como `LiberadorOneDrive.anterior-…` y crea una nueva. Copia la configuración solo si es válida y pide revisar las carpetas de origen y destino. La carpeta apartada se puede borrar; el desinstalador no la toca. Si no puede dejarla a nombre de Administradores, no guarda, no instala y no actualiza nada, y lo avisa.
  - **OneDrive**: el servicio entra a tu carpeta de OneDrive sin permiso sobre tu perfil (Windows deja atravesar carpetas a todas las cuentas) y solo mueve los archivos que ya están descargados; los «solo en línea» los salta hasta que OneDrive los baje en tu sesión.
- La carpeta de datos (`C:\ProgramData\LiberadorOneDrive`) solo la pueden modificar los administradores y el sistema; el resto de los usuarios solo la lee. La app (que corre como administrador) cierra los permisos al arrancar y al guardar, y borra lo que haya adentro que sea un enlace o un archivo con varios enlaces duros. Así se corrigen también los permisos que dejaba la v1.0.0. La app escribe su registro en la carpeta principal y el servicio el suyo en `logs`: la app nunca escribe donde puede escribir el servicio, y lo que borra o ajusta en `logs` lo hace por handle, comprobando la ruta real.
- Las carpetas tienen que tener la forma `X:\carpeta` (un disco de esta PC): no se aceptan rutas de red, `\\?\`, `\\.\` ni `:` después de la unidad. El servicio nunca mueve ni escribe archivos dentro de Windows, Archivos de programa ni ProgramData, y no sigue enlaces simbólicos, junctions ni unidades hechas con `subst` (compara la ruta real de cada carpeta): ni en las carpetas de origen y destino, ni al recorrer subcarpetas, ni en el registro de actividad.
- Windows ejecuta el servicio desde una copia en `C:\Program Files\Liberador OneDrive\servicio`, no desde la carpeta de la app, que tu usuario puede modificar. Antes de copiarlo, la app comprueba que sus archivos tienen la huella SHA-256 que se grabó al compilar esa versión.
- **Si instalaste el servicio con la v1.0.0** (o con una versión que lo dejaba como SYSTEM), actualiza la app y toca **Reinstalar servicio**: lo quita y lo vuelve a instalar con su propia cuenta y desde Archivos de programa. La app te lo recuerda al abrirse.

## Archivos

- Configuración: `C:\ProgramData\LiberadorOneDrive\settings.json`
- Estado del servicio: `C:\ProgramData\LiberadorOneDrive\status.json`
- Registro (también visible en la app): `C:\ProgramData\LiberadorOneDrive\app.log` (lo que hace la app) y `logs\servicio.log` (lo que hace el servicio), cada uno con su `.old.log`. El de la v1.0.0, `logs\actividad.log`, se sigue mostrando.
- Permisos que la app dio al servicio: en `HKLM\SOFTWARE\LiberadorOneDrive` (`CarpetasConPermiso` y `CuentaConPermiso`), para poder quitarlos.
- Copia del servicio que ejecuta Windows: `C:\Program Files\Liberador OneDrive\servicio\` y, en `HKLM\SOFTWARE\LiberadorOneDrive`, la carpeta de la app desde la que se instaló.
- Marcador de instalación: `instalado.txt` junto a `LiberadorOneDrive.exe` (lo deja el instalador; la portable no lo tiene). Solo sirve para que el aviso de versión nueva ofrezca el instalador.
- Aviso de versión nueva: `%LOCALAPPDATA%\LiberadorOneDrive\actualizaciones.json` (por usuario: la fecha de la última consulta y la versión a la que se le dijo «Ahora no»). En modo demo va dentro de la carpeta de la demo.

## Estructura

```
src/LiberadorOneDrive.Core      Configuración, registro, lógica de movimiento (FileMover) y aviso de versión nueva (Actualizaciones)
src/LiberadorOneDrive.Service   Servicio de Windows (Worker Service). "--once" ejecuta un ciclo y termina
src/LiberadorOneDrive.App       App de escritorio WPF (tema oscuro), instalación del servicio y ventana Acerca de
tests/LiberadorOneDrive.Pruebas Pruebas unitarias (MSTest)
instalador/                     Instalador de Inno Setup (LiberadorOneDrive.iss) y el marcador instalado.txt
armar-release.ps1               Arma el instalador y el zip portable del Release
assets/                         Icono (app.ico) compartido por la app y el servicio; se regenera con generar-icono.ps1
docs/demo.gif                   Demostración, grabada con tools/grabar-demo.ps1 (modo --demo + UI Automation + ffmpeg)
```

## Créditos

Lo mismo que muestra la ventana **Acerca de**:

- **.NET, WPF y sus librerías** (incluye `System.ServiceProcess.ServiceController` y `Microsoft.Extensions.Hosting.WindowsServices`; el instalador y el `.zip` traen el runtime de .NET): Microsoft y .NET Foundation, licencia MIT ([dotnet/runtime](https://github.com/dotnet/runtime/blob/main/LICENSE.TXT), [dotnet/wpf](https://github.com/dotnet/wpf/blob/main/LICENSE.TXT)).
- **Fuentes e íconos de Windows** (Segoe UI, Segoe Fluent Icons, Cascadia Mono, Consolas): Microsoft. Se usan las que ya trae Windows; no se incluyen en la app.
- **Ícono de la app**: diseño propio de Gurizzo, generado con `assets/generar-icono.ps1`.
- Los textos de las licencias van en `THIRD-PARTY-NOTICES.txt`, que `publish.ps1` copia junto a la app.
- Solo para armar el instalador (no va en la app): [Inno Setup](https://jrsoftware.org/isinfo.php), Jordan Russell y Martijn Laan, [licencia de Inno Setup](https://jrsoftware.org/files/is/license.txt) (gratuita, también para uso comercial). El instalador y el desinstalador que genera son de Inno Setup.
- Solo para las pruebas (no va en la app): [MSTest](https://github.com/microsoft/testfx), Microsoft, licencia MIT.

Autor: Gurizzo · [Portfolio](https://gurizzo.github.io/Portfolio/)
