# Cambios

## 1.1.0 (14/12/2026)

- **Instalador** `LiberadorOneDrive-v1.1.0-setup.exe` (Inno Setup): se instala solo para el usuario, sin permisos de administrador, con accesos directos en el menú Inicio y (opcional) en el escritorio, y se desinstala desde Configuración > Aplicaciones. Sigue estando el **zip portable**.
- Al actualizar, si el servicio de Windows corre desde la carpeta instalada, el instalador lo detiene y lo vuelve a iniciar (Windows pide permiso de administrador).
- Al desinstalar, quita el servicio si se instaló desde esa carpeta (pide permiso de administrador; si no se da, explica cómo quitarlo a mano) y pregunta si borrar la configuración, con «No» por defecto. Solo borra archivos propios de la app, nunca clips, capturas ni nada de OneDrive, y en modo silencioso no borra nada.
- **Aviso de versión nueva**: «Descargar» abre directamente el instalador si la app se instaló con él, o el zip si es la portable.
- Nueva orden `LiberadorOneDrive.exe --servicio detener|iniciar|quitar`, que usa el instalador. Solo actúa sobre el servicio registrado con el ejecutable de la misma carpeta.
- `armar-release.ps1` arma los dos archivos del Release con su SHA-256. `publish.ps1` suma `-UnArchivo` y ya no frena si el servicio corre desde otra carpeta.
- Las propiedades del `.exe` muestran el autor (Gurizzo).

## 1.0.0 (02/12/2026)

- Primera versión: app de escritorio y servicio de Windows que mueven los clips y capturas de Xbox fuera de OneDrive. Se publica como zip portable.
