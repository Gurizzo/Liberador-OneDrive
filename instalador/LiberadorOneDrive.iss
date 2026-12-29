; Instalador de Windows (Inno Setup 6, gratis). Lo arma armar-release.ps1 después de publicar:
;   iscc /DVersion=X.Y.Z /DCarpeta=release\LiberadorOneDrive /DSalida=release instalador\LiberadorOneDrive.iss
;
; - Por usuario, sin permisos de administrador (%LOCALAPPDATA%\Programs\Liberador OneDrive).
; - Accesos directos con el ícono de la app en el menú Inicio y (opcional) en el escritorio.
; - Deja «instalado.txt» junto a la app: así el aviso de versión nueva ofrece el instalador y no el zip.
; - Desde la 1.1.1 no hay servicio de Windows: los archivos los mueve una tarea programada del usuario (sin
;   administrador) que instala la app desde su ventana. El instalador solo la toca con
;   «LiberadorOneDrive.exe --orden-tarea detener|quitar», y solo si es la tarea de ESTA copia:
;     · al actualizar, la detiene antes de copiar archivos (si no, el .exe estaría en uso). Si estaba corriendo,
;       la vuelve a iniciar al terminar (silenciosa o no);
;     · al desinstalar, la quita (una vez confirmada la desinstalación).
; - El servicio de la 1.0.0 o 1.1.0 lo migra la app (pide administrador una sola vez, desde su ventana).
; - Al desinstalar pregunta si borrar la configuración (No por defecto). Borra solo archivos propios, por
;   nombre exacto, y solo si existe el archivo de configuración. En modo silencioso no borra nada.
;   Nunca toca clips ni capturas ni nada de OneDrive.

#ifndef Version
  #error Falta /DVersion=X.Y.Z (lo pasa armar-release.ps1)
#endif
#ifndef Carpeta
  #define Carpeta "..\release\LiberadorOneDrive"
#endif
#ifndef Salida
  #define Salida "..\release"
#endif
; Solo para probar el instalador sin tocar la configuración real: /DCarpetaDatos=... y /DNombreTarea=...
#ifndef NombreTarea
  #define ArgumentoNombre ""
#else
  #define ArgumentoNombre " --nombre " + NombreTarea
#endif
#ifndef CarpetaDatos
  #define CarpetaDatos "{localappdata}\LiberadorOneDrive"
#endif

#define ClaveServicioAnterior "SYSTEM\CurrentControlSet\Services\LiberadorOneDrive"

[Setup]
; El AppId identifica la app para actualizar y desinstalar: no cambiarlo nunca.
AppId={{3E7A1C52-9B4D-4F86-A0E3-6D2C8B5F1A94}
AppName=Liberador OneDrive
AppVersion={#Version}
AppVerName=Liberador OneDrive {#Version}
AppPublisher=Gurizzo
AppPublisherURL=https://gurizzo.github.io/Portfolio/
AppSupportURL=https://github.com/Gurizzo/Liberador-OneDrive
AppUpdatesURL=https://github.com/Gurizzo/Liberador-OneDrive/releases
AppCopyright=Gurizzo
VersionInfoVersion={#Version}
VersionInfoCompany=Gurizzo
VersionInfoCopyright=Gurizzo
VersionInfoDescription=Instalador de Liberador OneDrive
VersionInfoProductName=Liberador OneDrive
VersionInfoProductVersion={#Version}
PrivilegesRequired=lowest
DefaultDirName={autopf}\Liberador OneDrive
DefaultGroupName=Liberador OneDrive
DisableProgramGroupPage=yes
OutputDir={#Salida}
OutputBaseFilename=LiberadorOneDrive-v{#Version}-setup
SetupIconFile=..\assets\app.ico
UninstallDisplayIcon={app}\LiberadorOneDrive.exe
UninstallDisplayName=Liberador OneDrive
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "escritorio"; Description: "Crear un acceso directo en el escritorio"; GroupDescription: "Accesos directos:"

[InstallDelete]
; La 1.1.0 dejaba una copia del servicio en {app}\servicio; la migración la quita, esto cubre una actualización sin migrar.
Type: filesandordirs; Name: "{app}\servicio"

[Files]
Source: "{#Carpeta}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "instalado.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\Liberador OneDrive"; Filename: "{app}\LiberadorOneDrive.exe"; IconFilename: "{app}\LiberadorOneDrive.exe"
Name: "{group}\Desinstalar Liberador OneDrive"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Liberador OneDrive"; Filename: "{app}\LiberadorOneDrive.exe"; IconFilename: "{app}\LiberadorOneDrive.exe"; Tasks: escritorio

[Run]
Filename: "{app}\LiberadorOneDrive.exe"; Description: "Abrir Liberador OneDrive"; Flags: nowait postinstall skipifsilent

[Code]
const
  AtributoEnlace = $400; { FILE_ATTRIBUTE_REPARSE_POINT: junction o enlace simbólico }
  Salto = #13#10;

var
  TareaEstabaCorriendo: Boolean;

{ True si la app instalada ya conoce «--orden-tarea» (desde la 1.1.1). Una más vieja es de administrador y
  abriría su ventana: no se la ejecuta. }
function AppConOrdenesDeTarea(Carpeta: String): Boolean;
var
  Exe: String;
  MS, LS: Cardinal;
begin
  Exe := AddBackslash(Carpeta) + 'LiberadorOneDrive.exe';
  Result := FileExists(Exe) and GetVersionNumbers(Exe, MS, LS) and ((MS > $00010001) or ((MS = $00010001) and (LS >= $00010000)));
end;

{ Corre «LiberadorOneDrive.exe --orden-tarea <orden>» y devuelve su código de salida (-1 si no se pudo correr). }
function OrdenALaTarea(Carpeta, Orden: String): Integer;
var
  Codigo: Integer;
begin
  if not Exec(AddBackslash(Carpeta) + 'LiberadorOneDrive.exe', '--orden-tarea ' + Orden + '{#ArgumentoNombre}', '', SW_HIDE, ewWaitUntilTerminated, Codigo) then
    Codigo := -1;
  Log(Format('Orden a la tarea "%s": resultado %d', [Orden, Codigo]));
  Result := Codigo;
end;

function EsEnlace(Ruta: String): Boolean;
var
  Datos: TFindRec;
begin
  Result := False;
  if FindFirst(RemoveBackslashUnlessRoot(Ruta), Datos) then
  try
    Result := (Datos.Attributes and AtributoEnlace) <> 0;
  finally
    FindClose(Datos);
  end;
end;

{ ---------------- Instalar / actualizar ---------------- }

{ Antes de copiar archivos: si la tarea es de esta carpeta, se detiene (si no, el .exe estaría en uso). La orden devuelve
  10 si la frenó estando en marcha. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Carpeta: String;
begin
  Result := '';
  TareaEstabaCorriendo := False;
  Carpeta := ExpandConstant('{app}');
  if AppConOrdenesDeTarea(Carpeta) then
    TareaEstabaCorriendo := OrdenALaTarea(Carpeta, 'detener') = 10;
end;

{ Si la tarea corría, se vuelve a iniciar al terminar (en la actualización normal también: la persona puede no abrir la app). }
procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and TareaEstabaCorriendo then
    OrdenALaTarea(ExpandConstant('{app}'), 'iniciar');
end;

{ ---------------- Desinstalar ---------------- }

{ La tarea de esta carpeta se quita en CurUninstallStepChanged (la de otra copia no se toca), no acá: si la persona
  contesta «No» a «¿Desea desinstalar?», la app tiene que quedar con su tarea. }
function InitializeUninstall: Boolean;
begin
  Result := True;
  if RegKeyExists(HKLM64, '{#ClaveServicioAnterior}') and not UninstallSilent then
    MsgBox('Ojo: sigue instalado el servicio de Windows de una versión anterior (1.0.0 o 1.1.0). Esta desinstalación no lo ' +
      'toca. Para quitarlo, instalá la última versión y tocá «Migrar a la tarea», o ejecutá en «Terminal (Administrador)»: ' +
      'sc.exe stop LiberadorOneDrive y después sc.exe delete LiberadorOneDrive.', mbInformation, MB_OK);
end;

procedure BorrarSiExiste(Ruta: String);
begin
  if FileExists(Ruta) and not DeleteFile(Ruta) then
    Log('No se pudo borrar: ' + Ruta);
end;

function HayConfiguracion(Datos: String): Boolean;
begin
  Result := (FileExists(AddBackslash(Datos) + 'settings.json') or FileExists(AddBackslash(Datos) + 'actualizaciones.json'))
    and not EsEnlace(Datos);
end;

{ Solo archivos propios de la app, por nombre exacto. Las carpetas se quitan solo si quedan vacías. }
procedure BorrarConfiguracion(Datos: String);
var
  Logs: String;
  Codigo: Integer;
begin
  { Si quedaron permisos del servicio anterior sin quitar, se intenta quitarlos (sin elevar y en silencio) antes de borrar la lista. }
  if FileExists(AddBackslash(Datos) + 'permisos-pendientes.json') and not EsEnlace(Datos) and AppConOrdenesDeTarea(ExpandConstant('{app}')) then
  begin
    if not Exec(AddBackslash(ExpandConstant('{app}')) + 'LiberadorOneDrive.exe', '--orden-tarea permisos --datos "' + RemoveBackslashUnlessRoot(Datos) + '"', '', SW_HIDE, ewWaitUntilTerminated, Codigo) then
      Codigo := -1;
    Log(Format('Permisos pendientes del servicio anterior: resultado %d', [Codigo]));
  end;
  BorrarSiExiste(AddBackslash(Datos) + 'permisos-pendientes.json');
  BorrarSiExiste(AddBackslash(Datos) + 'permisos-pendientes.json.tmp');
  BorrarSiExiste(AddBackslash(Datos) + 'settings.json');
  BorrarSiExiste(AddBackslash(Datos) + 'settings.json.tmp');
  BorrarSiExiste(AddBackslash(Datos) + 'status.json');
  BorrarSiExiste(AddBackslash(Datos) + 'run-now.flag');
  BorrarSiExiste(AddBackslash(Datos) + 'actualizaciones.json');
  Logs := AddBackslash(Datos) + 'logs';
  if DirExists(Logs) and not EsEnlace(Logs) then
  begin
    BorrarSiExiste(AddBackslash(Logs) + 'actividad.log');
    BorrarSiExiste(AddBackslash(Logs) + 'actividad.old.log');
    RemoveDir(Logs);
  end;
  RemoveDir(Datos);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Datos: String;
begin
  if CurUninstallStep <> usUninstall then Exit;
  { Si no se puede quitar la tarea, se avisa y se sigue: una tarea que apunta a un programa que ya no está solo falla sin
    molestar, y se puede borrar desde el Programador de tareas. }
  Datos := ExpandConstant('{app}');
  if AppConOrdenesDeTarea(Datos) and (OrdenALaTarea(Datos, 'quitar') = 1) and not UninstallSilent then
    MsgBox('No se pudo quitar la tarea programada «LiberadorOneDrive-<SID de tu usuario>». Se desinstala igual: podés ' +
      'borrarla a mano desde el Programador de tareas de Windows.', mbInformation, MB_OK);
  { En modo silencioso no se borra nada de la configuración. }
  if UninstallSilent then Exit;
  Datos := ExpandConstant('{#CarpetaDatos}');
  if not HayConfiguracion(Datos) then Exit;

  if MsgBox('¿Borrar también la configuración de Liberador OneDrive?' + Salto + Salto +
      'Se borran solo los archivos de la app: la configuración, el estado y el registro de actividad (' +
      Datos + ') y el estado del aviso de versión nueva.' + Salto + Salto +
      'Tus clips y capturas no se tocan: ni los de OneDrive ni los de la carpeta de destino.' + Salto + Salto +
      'Si elegís No, quedan guardados y una nueva instalación los vuelve a usar.',
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    BorrarConfiguracion(Datos);
end;
