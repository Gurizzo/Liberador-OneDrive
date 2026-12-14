# Cambios

## 1.1.0 (14/12/2026)

> **Aviso de seguridad para quien usa la v1.0.0:** en esa versión cualquier usuario de la PC podía cambiar la configuración que lee el servicio (que corre como SYSTEM) o el propio ejecutable del servicio, y con eso hacer que el sistema moviera o escribiera archivos donde quisiera. **Actualizá a la 1.1.0 y volvé a instalar el servicio** (en la app: «Desinstalar» y después «Instalar servicio»). La app te lo recuerda al abrirse.

### Seguridad

- La carpeta `C:\ProgramData\LiberadorOneDrive` queda solo para SYSTEM, Administradores y la cuenta del servicio; el resto de los usuarios solo lee. La app y el servicio quitan el permiso «Modificar» para usuarios autenticados que dejaba la v1.0.0.
- El servicio se copia a `C:\Program Files\Liberador OneDrive\servicio` (verificado con SHA-256) y Windows lo ejecuta desde ahí, no desde la carpeta de la app.
- El servicio rechaza orígenes y destinos dentro de Windows, Archivos de programa y ProgramData, y no sigue enlaces simbólicos ni junctions al recorrer, al mover ni al escribir el registro.
- La app ya no extrae DLL nativas en `%TEMP%`: van sueltas junto al `.exe`.
- El README recomienda instalar el servicio con la cuenta propia (opción «Usar otra cuenta con contraseña») como la opción más segura.

### Instalador y descarga

- **Instalador** `LiberadorOneDrive-v1.1.0-setup.exe` (Inno Setup): se instala solo para el usuario, sin permisos de administrador, con accesos directos en el menú Inicio y (opcional) en el escritorio, y se desinstala desde Configuración > Aplicaciones. Sigue estando el **zip portable**.
- Al actualizar, si el servicio se instaló desde esa carpeta y cambió, el instalador copia la versión nueva a Archivos de programa (Windows pide permiso de administrador).
- Al desinstalar, primero quita el servicio si se instaló desde esa carpeta (pide permiso de administrador). Si no se puede, cancela la desinstalación y explica cómo quitarlo a mano. Después pregunta si borrar la configuración, con «No» por defecto. Solo borra archivos propios de la app, nunca clips, capturas ni nada de OneDrive, y en modo silencioso no borra nada.
- **Aviso de versión nueva**: «Descargar» abre directamente el instalador si la app se instaló con él, o el zip si es la portable (si la etiqueta no es exactamente `vX.Y.Z`, abre la página del Release).
- Nuevas órdenes `LiberadorOneDrive.exe --servicio detener|iniciar|quitar|actualizar` y `--borrar-configuracion`, que usa el instalador. Solo actúan sobre el servicio que se instaló desde esa misma carpeta.
- `armar-release.ps1` arma los dos archivos del Release con su SHA-256. `publish.ps1` suma `-UnArchivo` y ya no frena si el servicio corre desde otra carpeta.
- Las propiedades del `.exe` muestran el autor (Gurizzo).

## 1.0.0 (02/12/2026)

- Primera versión: app de escritorio y servicio de Windows que mueven los clips y capturas de Xbox fuera de OneDrive. Se publica como zip portable.
