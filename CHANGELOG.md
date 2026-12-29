# Cambios

## 1.1.1 (29/12/2026)

> **Si usabas la 1.0.0 o la 1.1.0, actualizá y tocá «Migrar a la tarea»** en la app. Desde la 1.1.0 casi todos los archivos nuevos fallaban con «Access to the path is denied» y la app no lo mostraba.

### Qué se arregló

- **Los clips y capturas de Xbox no se movían.** En la 1.1.0 los movía un servicio con la cuenta virtual `NT SERVICE\LiberadorOneDrive`. Xbox deja los clips con una lista de permisos protegida (sin herencia, solo SYSTEM, Administradores y el usuario), así que esa cuenta quedaba afuera y el permiso de la carpeta no los alcanzaba; volver a instalar no lo arreglaba. Ahora los mueve una **tarea programada de Windows que corre con tu usuario**, que es el dueño de esos archivos y puede moverlos aunque la carpeta de OneDrive niegue borrar a «Todos».
- **Los errores de permisos ahora se ven.** La tarjeta «Tarea programada» muestra en naranja «el último ciclo no pudo mover N archivo(s) por falta de permisos» (o los errores del ciclo), sin abrir el registro. Antes solo se veía en el registro.

### Cambios

- **Tarea programada en lugar del servicio.** Corre con el usuario de la sesión, con token interactivo (sin contraseña, solo con la sesión abierta) y privilegios limitados (no los más altos). Se llama `LiberadorOneDrive-<SID del usuario>`. Se inicia al iniciar sesión y al instalarla, no tiene límite de tiempo (el valor por defecto de Windows la cortaba a las 72 horas), corre también con batería, se reinicia si falla y no admite dos copias a la vez. Corre `LiberadorOneDrive.exe --tarea`, sin ventana ni consola y sin cargar WPF. Si la app se abre elevada con la cuenta de otro administrador, o no puede saber quién tiene la sesión, avisa y no la instala.
- **La app ya no pide administrador.** Los datos (configuración, estado, registro y aviso de versión) están en `%LOCALAPPDATA%\LiberadorOneDrive`, escribibles con el usuario. Ya no hay carpeta de datos «solo para administradores» ni permisos que repartir.
- **Migración desde la 1.0.0 y la 1.1.0** (con el instalador o con el zip portable): al abrir la 1.1.1 copia tu configuración (solo si es válida) y tus totales; después, con un solo aviso de Windows, detiene y quita el servicio, la regla de «Modificar» que la 1.1.0 puso en tus carpetas (solo esa regla exacta, y no se tocan rutas con enlaces), su clave `HKLM\SOFTWARE\LiberadorOneDrive` y su copia en Archivos de programa. **No borra** `C:\ProgramData\LiberadorOneDrive`: queda como estaba y se puede borrar a mano. Antes de crear la tarea la app comprueba que el servicio ya no existe (o está detenido y marcado para borrar). Solo acepta los resultados 0 (todo) y 2 (quedó algo, con el detalle en el registro); otro código se informa como falla. Si no se pudo quitar el servicio se lo vuelve a iniciar (o se dice que quedó detenido) y no se instala la tarea; si falla un permiso, la clave de `HKLM` se conserva para reintentar. Lo quita un PowerShell elevado con un guion en la línea de comandos que fija `PSModulePath` a los módulos de Windows, usa `sc.exe` y `cmd.exe` por ruta completa y no ejecuta archivos que pueda cambiar un programa sin privilegios. Si la carpeta anterior no es de SYSTEM ni de Administradores, la app pide confirmación mostrando las rutas.
- **Ventana:** el estado, «Ejecutar ahora», «Instalar tarea» (o «Migrar a la tarea») y «Desinstalar» hablan de la tarea. «Ejecutar ahora» inicia la tarea si estaba detenida. Si la tarea apunta a otra copia de la app, ofrece «Reinstalar aquí».
- **Instalador:** mismo `AppId` y mismos nombres de archivos del Release. Al actualizar detiene la tarea (en `PrepareToInstall`, esperando a que el proceso termine) antes de copiar archivos y, si estaba corriendo, la vuelve a iniciar al terminar (con el asistente o en silencio); quita `{app}\servicio` de la 1.1.0; al desinstalar quita la tarea. Ya no instala ni actualiza servicios.
- **Aviso de versión nueva:** sin cambios. El instalador y el zip se siguen llamando `LiberadorOneDrive-vX.Y.Z-setup.exe` y `LiberadorOneDrive-vX.Y.Z-win-x64.zip`.

### Más cambios de esta versión

- Si la configuración existe pero no se puede leer, la tarea no mueve nada y lo avisa en la ventana.
- Entre discos distintos se copia siempre por un `.partial` y se renombra al final; un `.partial` viejo no molesta al ciclo siguiente.

### Se quitó

- «Usar otra cuenta con contraseña», «Comprobar contraseña», «Reinstalar servicio», «Iniciar» y «Detener», el reparto de permisos en las carpetas, «cerrar» la carpeta de destino, la copia protegida en Archivos de programa con su huella SHA-256, el proyecto `LiberadorOneDrive.Service` y las órdenes `--servicio` y `--borrar-configuracion`. Sigue la protección de rutas (formas `X:\carpeta`, carpetas del sistema, enlaces y `subst`).
- Dependencias: `Microsoft.Extensions.Hosting.WindowsServices` y `System.ServiceProcess.ServiceController`.

### Pruebas

- Un clip con la lista de permisos protegida de Xbox, dentro de una carpeta con «Todos: denegar borrar archivos», se mueve con el usuario común; también uno con permisos heredados, y un archivo sin permiso se cuenta como error de permisos sin perder el original.
- Definición de la tarea (usuario, token interactivo, privilegio limitado, sin límite de tiempo, sin dos instancias), migración de la configuración y de los totales (con y sin confirmación), y el guion de limpieza (corrido de verdad, sin administrador, contra carpetas y una clave de prueba: regla exacta, permiso de una cuenta que ya no existe, enlaces, clave conservada si falla un permiso y un módulo plantado en `PSModulePath` que no se ejecuta). El instalador se probó con otro `AppId` y otro nombre de tarea, reinstalando con la tarea corriendo.

## 1.1.0 (14/12/2026)

> **Aviso de seguridad para quien usa la v1.0.0:** en esa versión cualquier usuario de la PC podía cambiar la configuración que lee el servicio (que corre como SYSTEM) o el propio ejecutable del servicio, y con eso hacer que el sistema moviera o escribiera archivos donde quisiera. **Actualizá a la 1.1.0 y tocá «Reinstalar servicio»** en la app: el servicio queda con su propia cuenta, sin permisos de SYSTEM. La app te lo recuerda al abrirse.

### Seguridad

- **El servicio ya no corre como SYSTEM**: se instala con la cuenta virtual `NT SERVICE\LiberadorOneDrive`, sin contraseña. La app le da «Modificar» solo en las carpetas de origen y destino (y se lo quita a las que dejan de usarse y al desinstalar), y en `C:\ProgramData\LiberadorOneDrive` solo puede escribir `status.json` y la carpeta `logs`. La opción «Usar otra cuenta con contraseña» recibe los mismos permisos y rechaza las cuentas de administrador. «Ejecutar ahora» ya no mueve archivos desde la app (que corre como administrador): si el servicio está detenido, ofrece iniciarlo.
- Botón **Reinstalar servicio** para pasar un servicio de la v1.0.0 (SYSTEM, desde la carpeta de la app) a la cuenta virtual.
- Si la carpeta de destino no existe, la app la crea con permisos propios (sin heredar el «Modificar» para todos los usuarios de la raíz de `C:\`). Si ya existe y otros usuarios pueden escribir en ella o en sus subcarpetas, ofrece cerrarla (con todo lo de adentro).
- Si `C:\ProgramData\LiberadorOneDrive` la podían modificar otros usuarios (v1.0.0) o es de otro usuario, la app la aparta (`LiberadorOneDrive.anterior-…`), crea una nueva y copia la configuración solo si es válida, avisando que se revisen las carpetas. El registro de actividad anterior queda en la carpeta apartada.
- Si `C:\ProgramData\LiberadorOneDrive` es un enlace, la app lo quita y crea la carpeta de verdad; si no puede asegurarla, no lee ni guarda la configuración, no instala y no actualiza.
- La carpeta `C:\ProgramData\LiberadorOneDrive` queda solo para SYSTEM y Administradores; el resto de los usuarios y el servicio solo leen. La app quita el permiso «Modificar» para usuarios autenticados que dejaba la v1.0.0 y borra lo que haya adentro que sea un enlace o un archivo con varios enlaces duros. Los permisos se ponen por handle, sin seguir enlaces; lo que no se puede ajustar se borra.
- La app y el servicio escriben registros separados (`app.log` y `logs\servicio.log`); la app nunca escribe donde puede escribir el servicio, y lo que borra en `logs` lo hace por handle comprobando la ruta real. «Ejecutar ahora» ya no necesita que el servicio borre nada: mira la fecha de `run-now.flag`.
- El servicio se copia a `C:\Program Files\Liberador OneDrive\servicio` y Windows lo ejecuta desde ahí, no desde la carpeta de la app. Antes de copiarlo, la app comprueba la huella SHA-256 de sus archivos, grabada al compilar; los archivos viejos que ya no vienen con el servicio se borran.
- Las carpetas tienen que tener la forma `X:\carpeta`: se rechazan rutas de red, `\\?\`, `\\.\` y `:` después de la unidad (flujos alternativos). El servicio rechaza orígenes y destinos dentro de Windows, Archivos de programa y ProgramData, y no sigue enlaces simbólicos, junctions ni unidades de `subst` (compara la ruta real con `GetFinalPathNameByHandle`).
- La app ya no extrae DLL nativas en `%TEMP%`: van sueltas junto al `.exe`.
- Desinstalar el servicio: si no se puede detener, se quita igual; si Windows no lo quita, no se toca nada más (sigue usando su copia y sus permisos). Una vez quitado, borra los permisos, la copia y la clave del registro por separado: si falla un paso, los demás se hacen igual. Las carpetas se anotan antes de darles permiso, para poder quitarlo siempre.
- La copia del servicio se hace en una carpeta temporal dentro de Archivos de programa y solo reemplaza la anterior si coincide la huella. Instalar con un servicio ya instalado no toca nada. El instalador compara todos los archivos del servicio, no solo el `.exe`.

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
