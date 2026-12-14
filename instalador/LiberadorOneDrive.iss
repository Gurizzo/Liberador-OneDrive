; Instalador de Windows (Inno Setup 6, gratis). Lo arma armar-release.ps1 después de publicar:
;   iscc /DVersion=X.Y.Z /DCarpeta=release\LiberadorOneDrive /DSalida=release instalador\LiberadorOneDrive.iss
;
; - Por usuario, sin permisos de administrador (%LOCALAPPDATA%\Programs\Liberador OneDrive).
; - Accesos directos con el ícono de la app en el menú Inicio y (opcional) en el escritorio.
; - Deja «instalado.txt» junto a la app: así el aviso de versión nueva ofrece el instalador y no el zip.
; - El servicio de Windows lo sigue instalando la app (pide administrador por su manifiesto). El
;   instalador solo lo toca si está registrado con el ejecutable de ESTA carpeta, y siempre a través de
;   «LiberadorOneDrive.exe --servicio detener|iniciar|quitar», que pide permiso a Windows en ese momento:
;     · al actualizar, si está en ejecución, lo detiene y al terminar lo vuelve a iniciar;
;     · al desinstalar, lo detiene y lo quita (si la persona no da permiso, explica cómo quitarlo a mano).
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
; Solo para probar el instalador sin tocar la configuración real: /DCarpetaDatos=... /DCarpetaUsuario=...
#ifndef CarpetaDatos
  #define CarpetaDatos "{commonappdata}\LiberadorOneDrive"
#endif
#ifndef CarpetaUsuario
  #define CarpetaUsuario "{localappdata}\LiberadorOneDrive"
#endif

#define NombreServicio "LiberadorOneDrive"
#define ClaveServicio "SYSTEM\CurrentControlSet\Services\LiberadorOneDrive"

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

[Files]
Source: "{#Carpeta}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "instalado.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\Liberador OneDrive"; Filename: "{app}\LiberadorOneDrive.exe"; IconFilename: "{app}\LiberadorOneDrive.exe"
Name: "{group}\Desinstalar Liberador OneDrive"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Liberador OneDrive"; Filename: "{app}\LiberadorOneDrive.exe"; IconFilename: "{app}\LiberadorOneDrive.exe"; Tasks: escritorio

[Run]
; shellexec: la app pide administrador por su manifiesto y así Windows muestra el permiso.
Filename: "{app}\LiberadorOneDrive.exe"; Description: "Abrir Liberador OneDrive"; Flags: nowait postinstall skipifsilent shellexec

[Code]
const
  AtributoEnlace = $400; { FILE_ATTRIBUTE_REPARSE_POINT: junction o enlace simbólico }
  Salto = #13#10;

var
  ReiniciarServicio: Boolean;

function EjecutableDelServicio(Carpeta: String): String;
begin
  Result := AddBackslash(Carpeta) + 'servicio\LiberadorOneDrive.Service.exe';
end;

function ServicioInstalado: Boolean;
begin
  Result := RegKeyExists(HKLM, '{#ClaveServicio}');
end;

{ True si el servicio está registrado con el ejecutable de esta carpeta (no el de otra copia de la app). }
function ServicioEsDe(Carpeta: String): Boolean;
var
  Ruta: String;
  Cierre: Integer;
begin
  Result := False;
  if not RegQueryStringValue(HKLM, '{#ClaveServicio}', 'ImagePath', Ruta) then Exit;
  Ruta := Trim(Ruta);
  if (Length(Ruta) > 1) and (Ruta[1] = '"') then
  begin
    Delete(Ruta, 1, 1);
    Cierre := Pos('"', Ruta);
    if Cierre > 0 then Ruta := Copy(Ruta, 1, Cierre - 1);
  end;
  Result := CompareText(Ruta, EjecutableDelServicio(Carpeta)) = 0;
end;

{ sc.exe no traduce los nombres de estado: si no dice STOPPED, está corriendo, arrancando o deteniéndose. }
function ServicioActivo: Boolean;
var
  Salida: TExecOutput;
  Codigo: Integer;
begin
  Result := False;
  if ExecAndCaptureOutput(ExpandConstant('{sys}\sc.exe'), 'query {#NombreServicio}', '', SW_HIDE,
     ewWaitUntilTerminated, Codigo, Salida) and (Codigo = 0) then
    Result := Pos('STOPPED', Uppercase(StringJoin(' ', Salida.StdOut))) = 0;
end;

{ Corre «LiberadorOneDrive.exe --servicio <orden>»; Windows pide permiso de administrador. }
function OrdenAlServicio(Carpeta, Orden: String): Boolean;
var
  Codigo: Integer;
begin
  Result := ShellExec('', AddBackslash(Carpeta) + 'LiberadorOneDrive.exe', '--servicio ' + Orden, '',
    SW_HIDE, ewWaitUntilTerminated, Codigo) and (Codigo = 0);
  Log(Format('Orden al servicio "%s": resultado %d', [Orden, Codigo]));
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

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Carpeta: String;
begin
  Result := '';
  Carpeta := ExpandConstant('{app}');
  if not (ServicioEsDe(Carpeta) and ServicioActivo) then Exit;

  if WizardSilent then
  begin
    Result := 'El servicio de Liberador OneDrive está en ejecución desde esta carpeta. ' +
      'Detenelo desde la app y volvé a correr el instalador.';
    Exit;
  end;

  MsgBox('El servicio de Windows de Liberador OneDrive está en ejecución desde esta carpeta.' + Salto + Salto +
    'Para actualizar hay que detenerlo un momento y después volver a iniciarlo. Windows va a pedir ' +
    'permiso de administrador para cada paso.', mbInformation, MB_OK);
  if OrdenAlServicio(Carpeta, 'detener') then
    ReiniciarServicio := True
  else
    Result := 'No se pudo detener el servicio (¿se rechazó el permiso de administrador?). ' +
      'Detenelo desde la app con el botón «Detener» y volvé a correr el instalador.';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and ReiniciarServicio then
    if not OrdenAlServicio(ExpandConstant('{app}'), 'iniciar') then
      MsgBox('La app se actualizó, pero el servicio quedó detenido. Abrí Liberador OneDrive y ' +
        'tocá «Iniciar».', mbInformation, MB_OK);
end;

{ ---------------- Desinstalar ---------------- }

procedure QuitarServicio(Carpeta: String);
var
  Espera: Integer;
begin
  if not UninstallSilent then
    MsgBox('El servicio de Windows de Liberador OneDrive está instalado desde esta carpeta y hay que ' +
      'quitarlo antes de borrar la app.' + Salto + Salto +
      'Windows va a pedir permiso de administrador para detenerlo y quitarlo.', mbInformation, MB_OK);

  OrdenAlServicio(Carpeta, 'quitar');
  { Windows borra el registro del servicio cuando termina de detenerse. }
  Espera := 0;
  while ServicioInstalado and (Espera < 30) do
  begin
    Sleep(500);
    Espera := Espera + 1;
  end;

  if ServicioInstalado then
  begin
    Log('El servicio sigue instalado.');
    if not UninstallSilent then
      MsgBox('No se pudo quitar el servicio de Windows (¿se rechazó el permiso de administrador?).' + Salto + Salto +
        'Para quitarlo a mano, abrí «Terminal (Administrador)» y ejecutá estas dos órdenes:' + Salto + Salto +
        '    sc.exe stop {#NombreServicio}' + Salto +
        '    sc.exe delete {#NombreServicio}' + Salto + Salto +
        'Si los archivos de la app no se pueden borrar ahora, se borran al reiniciar o podés borrar a mano la carpeta:' + Salto +
        Carpeta, mbError, MB_OK);
  end;
end;

procedure BorrarSiExiste(Ruta: String);
begin
  if FileExists(Ruta) and not DeleteFile(Ruta) then
    Log('No se pudo borrar: ' + Ruta);
end;

function HayConfiguracionDeDatos(Datos: String): Boolean;
begin
  Result := FileExists(AddBackslash(Datos) + 'settings.json') and not EsEnlace(Datos);
end;

function HayConfiguracionDeUsuario(Usuario: String): Boolean;
begin
  Result := FileExists(AddBackslash(Usuario) + 'actualizaciones.json') and not EsEnlace(Usuario);
end;

{ Solo archivos propios de la app, por nombre exacto. Las carpetas se quitan solo si quedan vacías. }
procedure BorrarConfiguracion(Datos, Usuario: String);
var
  Logs: String;
begin
  if HayConfiguracionDeDatos(Datos) then
  begin
    BorrarSiExiste(AddBackslash(Datos) + 'settings.json');
    BorrarSiExiste(AddBackslash(Datos) + 'settings.json.tmp');
    BorrarSiExiste(AddBackslash(Datos) + 'status.json');
    BorrarSiExiste(AddBackslash(Datos) + 'status.json.tmp');
    BorrarSiExiste(AddBackslash(Datos) + 'run-now.flag');
    Logs := AddBackslash(Datos) + 'logs';
    if DirExists(Logs) and not EsEnlace(Logs) then
    begin
      BorrarSiExiste(AddBackslash(Logs) + 'actividad.log');
      BorrarSiExiste(AddBackslash(Logs) + 'actividad.old.log');
      RemoveDir(Logs);
    end;
    RemoveDir(Datos);
  end;

  if HayConfiguracionDeUsuario(Usuario) then
  begin
    BorrarSiExiste(AddBackslash(Usuario) + 'actualizaciones.json');
    RemoveDir(Usuario);
  end;

  if FileExists(AddBackslash(Datos) + 'settings.json') or FileExists(AddBackslash(Usuario) + 'actualizaciones.json') then
    MsgBox('No se pudieron borrar todos los archivos de configuración. Podés borrarlos a mano en:' + Salto + Salto +
      Datos + Salto + Usuario, mbInformation, MB_OK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Carpeta, Datos, Usuario, Aviso: String;
begin
  { Antes de borrar los archivos: el ejecutable todavía está para quitar el servicio. }
  if CurUninstallStep <> usUninstall then Exit;
  Carpeta := ExpandConstant('{app}');
  Datos := ExpandConstant('{#CarpetaDatos}');
  Usuario := ExpandConstant('{#CarpetaUsuario}');

  if ServicioEsDe(Carpeta) then QuitarServicio(Carpeta);

  { En modo silencioso no se borra nada de la configuración. }
  if UninstallSilent then Exit;
  if not (HayConfiguracionDeDatos(Datos) or HayConfiguracionDeUsuario(Usuario)) then Exit;

  Aviso := '';
  if ServicioInstalado and not ServicioEsDe(Carpeta) then
    Aviso := Salto + Salto + 'Ojo: hay un servicio de Liberador OneDrive instalado desde otra carpeta que usa ' +
      'esta misma configuración. Ese servicio no se toca.';

  if MsgBox('¿Borrar también la configuración de Liberador OneDrive?' + Salto + Salto +
      'Se borran solo los archivos de la app: la configuración, el estado y el registro de actividad (' +
      Datos + ') y el estado del aviso de versión nueva.' + Salto + Salto +
      'Tus clips y capturas no se tocan: ni los de OneDrive ni los de la carpeta de destino.' + Salto + Salto +
      'Si elegís No, quedan guardados y una nueva instalación los vuelve a usar.' + Aviso,
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    BorrarConfiguracion(Datos, Usuario);
end;
