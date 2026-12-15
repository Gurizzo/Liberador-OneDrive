; Instalador de Windows (Inno Setup 6, gratis). Lo arma armar-release.ps1 después de publicar:
;   iscc /DVersion=X.Y.Z /DCarpeta=release\LiberadorOneDrive /DSalida=release instalador\LiberadorOneDrive.iss
;
; - Por usuario, sin permisos de administrador (%LOCALAPPDATA%\Programs\Liberador OneDrive).
; - Accesos directos con el ícono de la app en el menú Inicio y (opcional) en el escritorio.
; - Deja «instalado.txt» junto a la app: así el aviso de versión nueva ofrece el instalador y no el zip.
; - El servicio de Windows lo sigue instalando la app (pide administrador por su manifiesto), que lo copia
;   a %ProgramFiles%\Liberador OneDrive\servicio (solo escriben los administradores) y anota en
;   HKLM\SOFTWARE\LiberadorOneDrive desde qué carpeta se instaló. El instalador solo lo toca si es el de
;   ESTA carpeta, y siempre con «LiberadorOneDrive.exe --servicio actualizar|quitar», que pide permiso a
;   Windows en ese momento:
;     · al actualizar, si los binarios cambiaron, copia los nuevos a la carpeta protegida;
;     · al desinstalar, lo detiene y lo quita ANTES de empezar. Si no se puede (por ejemplo, se rechaza el
;       permiso), la desinstalación se cancela y explica cómo quitarlo a mano.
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
#define ClaveOrigen "SOFTWARE\LiberadorOneDrive"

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

function EjecutableProtegido: String;
begin
  Result := ExpandConstant('{commonpf64}\Liberador OneDrive\servicio\LiberadorOneDrive.Service.exe');
end;

function ServicioInstalado: Boolean;
begin
  Result := RegKeyExists(HKLM64, '{#ClaveServicio}');
end;

function SinComillas(Ruta: String): String;
var
  Cierre: Integer;
begin
  Result := Trim(Ruta);
  if (Length(Result) > 1) and (Result[1] = '"') then
  begin
    Delete(Result, 1, 1);
    Cierre := Pos('"', Result);
    if Cierre > 0 then Result := Copy(Result, 1, Cierre - 1);
  end;
end;

{ True si el servicio es el de esta copia: corre la copia protegida de Archivos de programa y en el
  registro figura que se instaló desde esta carpeta. El de otra copia de la app no se toca. }
function ServicioEsDe(Carpeta: String): Boolean;
var
  Ruta, Origen: String;
begin
  Result := False;
  if not RegQueryStringValue(HKLM64, '{#ClaveServicio}', 'ImagePath', Ruta) then Exit;
  if CompareText(SinComillas(Ruta), EjecutableProtegido) <> 0 then Exit;
  if not RegQueryStringValue(HKLM64, '{#ClaveOrigen}', 'CarpetaDeOrigen', Origen) then Exit;
  Result := CompareText(RemoveBackslashUnlessRoot(Origen), RemoveBackslashUnlessRoot(Carpeta)) = 0;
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

{ True si algún archivo de A no está en B o tiene otro SHA-256 (sin entrar en subcarpetas: el servicio es plano). }
function FaltaOCambiaAlgo(A, B: String): Boolean;
var
  Datos: TFindRec;
begin
  Result := False;
  if FindFirst(AddBackslash(A) + '*', Datos) then
  try
    repeat
      if (Datos.Attributes and FILE_ATTRIBUTE_DIRECTORY) = 0 then
        if not FileExists(AddBackslash(B) + Datos.Name) or
           (GetSHA256OfFile(AddBackslash(A) + Datos.Name) <> GetSHA256OfFile(AddBackslash(B) + Datos.Name)) then
        begin
          Result := True;
          Exit;
        end;
    until not FindNext(Datos);
  finally
    FindClose(Datos);
  end;
end;

{ True si la copia protegida del servicio no es igual, archivo por archivo, a la que trae esta versión. }
function ServicioCambio(Carpeta: String): Boolean;
var
  Nueva, Protegida: String;
begin
  Nueva := AddBackslash(Carpeta) + 'servicio';
  Protegida := ExtractFileDir(EjecutableProtegido);
  Result := not FileExists(EjecutableProtegido) or FaltaOCambiaAlgo(Nueva, Protegida) or FaltaOCambiaAlgo(Protegida, Nueva);
end;

{ Si el servicio es de esta carpeta y sus binarios cambiaron, se copian los nuevos a la carpeta protegida. }
procedure CurStepChanged(CurStep: TSetupStep);
var
  Carpeta: String;
begin
  if CurStep <> ssPostInstall then Exit;
  Carpeta := ExpandConstant('{app}');
  if not ServicioEsDe(Carpeta) then Exit;
  if not ServicioCambio(Carpeta) then Exit;

  if WizardSilent then
  begin
    Log('El servicio quedó con la versión anterior (instalación silenciosa).');
    Exit;
  end;
  MsgBox('Hay que actualizar también el servicio de Windows de Liberador OneDrive.' + Salto + Salto +
    'Windows va a pedir permiso de administrador para copiar la versión nueva a Archivos de programa.',
    mbInformation, MB_OK);
  if not OrdenAlServicio(Carpeta, 'actualizar') then
    MsgBox('No se pudo actualizar el servicio: sigue funcionando con la versión anterior. Para actualizarlo, ' +
      'abrí Liberador OneDrive, tocá «Desinstalar» y después «Instalar servicio».', mbInformation, MB_OK);
end;

{ ---------------- Desinstalar ---------------- }

{ Antes de empezar: si el servicio es de esta carpeta, se quita. Si no se puede, no se desinstala nada,
  para no dejar un servicio de Windows apuntando a archivos que ya no están. }
function InitializeUninstall: Boolean;
var
  Carpeta: String;
  Espera: Integer;
begin
  Result := True;
  Carpeta := ExpandConstant('{app}');
  if not ServicioEsDe(Carpeta) then Exit;

  if not UninstallSilent then
    if MsgBox('El servicio de Windows de Liberador OneDrive está instalado desde esta carpeta y hay que ' +
        'quitarlo antes de desinstalar la app.' + Salto + Salto +
        'Windows va a pedir permiso de administrador para detenerlo y quitarlo. ¿Seguir?',
        mbConfirmation, MB_YESNO) <> IDYES then
    begin
      Result := False;
      Exit;
    end;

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
    Log('El servicio sigue instalado: se cancela la desinstalación.');
    Result := False;
    if not UninstallSilent then
      MsgBox('No se pudo quitar el servicio de Windows (¿se rechazó el permiso de administrador?), así que ' +
        'no se desinstaló nada.' + Salto + Salto +
        'Podés volver a intentarlo, o quitar el servicio desde Liberador OneDrive con «Desinstalar». ' +
        'También a mano: abrí «Terminal (Administrador)» y ejecutá estas dos órdenes:' + Salto + Salto +
        '    sc.exe stop {#NombreServicio}' + Salto +
        '    sc.exe delete {#NombreServicio}' + Salto + Salto +
        'y después borrá la carpeta ' + ExtractFileDir(ExtractFileDir(EjecutableProtegido)) + '. ' +
        'Con «Desinstalar» de la app también se quita el permiso que tenía el servicio en tus carpetas; a mano, ' +
        'en cada carpeta de origen y destino: Propiedades > Seguridad, quitá «LiberadorOneDrive».',
        mbError, MB_OK);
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
  Codigo: Integer;
begin
  if HayConfiguracionDeDatos(Datos) then
  begin
    BorrarSiExiste(AddBackslash(Datos) + 'settings.json');
    BorrarSiExiste(AddBackslash(Datos) + 'settings.json.tmp');
    BorrarSiExiste(AddBackslash(Datos) + 'status.json');
    BorrarSiExiste(AddBackslash(Datos) + 'status.json.tmp');
    BorrarSiExiste(AddBackslash(Datos) + 'run-now.flag');
    BorrarSiExiste(AddBackslash(Datos) + 'app.log');
    BorrarSiExiste(AddBackslash(Datos) + 'app.old.log');
    Logs := AddBackslash(Datos) + 'logs';
    if DirExists(Logs) and not EsEnlace(Logs) then
    begin
      BorrarSiExiste(AddBackslash(Logs) + 'servicio.log');
      BorrarSiExiste(AddBackslash(Logs) + 'servicio.old.log');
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

  { Desde la 1.1.0 la carpeta de datos es solo para administradores: lo que quedó lo borra la app elevada. }
  if FileExists(AddBackslash(Datos) + 'settings.json') and
     (CompareText(Datos, ExpandConstant('{commonappdata}\LiberadorOneDrive')) = 0) then
  begin
    MsgBox('Para borrar la configuración de ' + Datos + ' Windows va a pedir permiso de administrador.',
      mbInformation, MB_OK);
    if not ShellExec('', ExpandConstant('{app}\LiberadorOneDrive.exe'), '--borrar-configuracion', '',
       SW_HIDE, ewWaitUntilTerminated, Codigo) then
      Log(Format('No se pudo correr --borrar-configuracion (%d)', [Codigo]));
  end;

  if FileExists(AddBackslash(Datos) + 'settings.json') or FileExists(AddBackslash(Usuario) + 'actualizaciones.json') then
    MsgBox('No se pudieron borrar todos los archivos de configuración (¿se rechazó el permiso de ' +
      'administrador?). Podés borrarlos a mano en:' + Salto + Salto + Datos + Salto + Usuario, mbInformation, MB_OK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Datos, Usuario, Aviso: String;
begin
  if CurUninstallStep <> usUninstall then Exit;
  { En modo silencioso no se borra nada de la configuración. }
  if UninstallSilent then Exit;
  Datos := ExpandConstant('{#CarpetaDatos}');
  Usuario := ExpandConstant('{#CarpetaUsuario}');
  if not (HayConfiguracionDeDatos(Datos) or HayConfiguracionDeUsuario(Usuario)) then Exit;

  Aviso := '';
  if ServicioInstalado then
    Aviso := Salto + Salto + 'Ojo: hay un servicio de Liberador OneDrive instalado desde otra copia de la app que usa ' +
      'esta misma configuración. Ese servicio no se toca.';

  if MsgBox('¿Borrar también la configuración de Liberador OneDrive?' + Salto + Salto +
      'Se borran solo los archivos de la app: la configuración, el estado y el registro de actividad (' +
      Datos + ') y el estado del aviso de versión nueva.' + Salto + Salto +
      'Tus clips y capturas no se tocan: ni los de OneDrive ni los de la carpeta de destino.' + Salto + Salto +
      'Si elegís No, quedan guardados y una nueva instalación los vuelve a usar.' + Aviso,
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    BorrarConfiguracion(Datos, Usuario);
end;
