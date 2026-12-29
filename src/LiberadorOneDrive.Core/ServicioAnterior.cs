using System.ComponentModel;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace LiberadorOneDrive.Core;

/// <summary>
/// Quita lo que dejaron la v1.0.0 y la v1.1.0: el servicio de Windows, los permisos que se le dieron en las carpetas,
/// la clave de HKLM y la copia de Archivos de programa. Hace falta administrador, así que lo hace un PowerShell
/// elevado con un guion que se pasa por la línea de comandos, sin ejecutar archivos de la app (que está en una
/// carpeta del usuario). No borra C:\ProgramData\LiberadorOneDrive: esa carpeta se conserva (se puede borrar a mano).
/// </summary>
public static class ServicioAnterior
{
    // Códigos de salida del guion (los que no están acá se toman como falla).
    public const int Listo = 0;
    /// <summary>No se pudo ni empezar: el servicio sigue como estaba.</summary>
    public const int NoSeQuito = 1;
    /// <summary>El servicio se quitó, pero algo del resto quedó (se puede reintentar).</summary>
    public const int QuedaAlgo = 2;
    /// <summary>Se detuvo el servicio, no se pudo quitar y se volvió a iniciar.</summary>
    public const int ReiniciadoSinQuitar = 3;
    /// <summary>Se detuvo el servicio, no se pudo quitar y tampoco volver a iniciarlo: queda detenido.</summary>
    public const int DetenidoSinQuitar = 4;
    /// <summary>La persona no aceptó el permiso de administrador (o Windows no pudo pedirlo).</summary>
    public const int SinPermiso = -1;

    private const int PermisoDelServicio = 0x1301BF; // Modify | Synchronize: lo que ponía la 1.1.0

    private static string ClaveDelServicio => $@"SYSTEM\CurrentControlSet\Services\{AppPaths.NombreServicioAnterior}";

    /// <summary>True si queda algo de una instalación anterior (el servicio, su clave o su copia protegida).</summary>
    public static bool Hay()
    {
        try
        {
            using var servicio = Registry.LocalMachine.OpenSubKey(ClaveDelServicio);
            using var clave = Registry.LocalMachine.OpenSubKey(AppPaths.ClaveRegistroAnterior);
            return servicio is not null || clave is not null ||
                   Directory.Exists(Path.Combine(AppPaths.CarpetaProgramasAnterior, "servicio"));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// True si el servicio anterior todavía puede moverse: existe y no está marcado para borrarse. Si no se puede
    /// saber, se supone que sí (es lo prudente: no se inicia la tarea).
    /// </summary>
    public static bool HayServicioActivo()
    {
        try
        {
            using var servicio = Registry.LocalMachine.OpenSubKey(ClaveDelServicio);
            return servicio is not null && Convert.ToInt32(servicio.GetValue("DeleteFlag") ?? 0) != 1;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>Lo que sigue sin quitar, para el registro (lo lee la app: el guion elevado no puede avisar los detalles).</summary>
    public static List<string> Restos()
    {
        var restos = new List<string>();
        try
        {
            if (HayServicioActivo()) restos.Add("el servicio sigue instalado");
            if (Directory.Exists(Path.Combine(AppPaths.CarpetaProgramasAnterior, "servicio")))
                restos.Add("la copia en " + Path.Combine(AppPaths.CarpetaProgramasAnterior, "servicio"));
            using var clave = Registry.LocalMachine.OpenSubKey(AppPaths.ClaveRegistroAnterior);
            if (clave is null) return restos;
            restos.Add("la clave HKLM\\" + AppPaths.ClaveRegistroAnterior);
            if (clave.GetValue("CarpetasConPermiso") is string[] carpetas && clave.GetValue("CuentaConPermiso") is string sid)
                foreach (var carpeta in carpetas.Where(Directory.Exists))
                    if (TienePermisoDelServicio(carpeta, new SecurityIdentifier(sid))) restos.Add("el permiso del servicio en " + carpeta);
        }
        catch (Exception ex)
        {
            restos.Add("no se pudo revisar el resto: " + ex.Message);
        }
        return restos;
    }

    private static bool TienePermisoDelServicio(string carpeta, SecurityIdentifier sid) =>
        new DirectoryInfo(carpeta).GetAccessControl(AccessControlSections.Access)
            .GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .Any(r => EsLaRegla(r, sid));

    private static bool EsLaRegla(FileSystemAccessRule r, SecurityIdentifier sid) =>
        r.IdentityReference.Equals(sid) && r.AccessControlType == AccessControlType.Allow &&
        (int)r.FileSystemRights == PermisoDelServicio &&
        r.InheritanceFlags == (InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit) &&
        r.PropagationFlags == PropagationFlags.None;

    /// <summary>
    /// Guion de PowerShell. Sale con <see cref="Listo"/>, <see cref="NoSeQuito"/>, <see cref="QuedaAlgo"/>,
    /// <see cref="ReiniciadoSinQuitar"/> o <see cref="DetenidoSinQuitar"/>. Solo quita la regla exacta que ponía la
    /// 1.1.0 (Modificar con herencia), no toca carpetas que sean enlaces o estén dentro de uno, y no borra la clave
    /// de HKLM si algún permiso no se pudo quitar (para poder reintentar).
    /// </summary>
    public static string Guion(string servicio, string raizRegistro, string clave, string carpetaProgramas) => $$"""
        $env:PSModulePath = "$PSHOME\Modules"
        $ErrorActionPreference = 'Stop'
        $sys = [Environment]::SystemDirectory
        $fallos = 0
        $fallosDePermisos = 0
        function Intentar([scriptblock]$bloque, [string]$que) {
          try { & $bloque } catch { $script:fallos++; Write-Output ("No se pudo " + $que + ": " + $_.Exception.Message) }
        }
        # OneDrive marca su carpeta raíz como punto de reanálisis, pero no es un enlace: LinkType queda vacío. Un junction o un enlace simbólico sí lo traen.
        Add-Type -Namespace Liberador -Name Archivos -MemberDefinition '[System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)] public static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string nombre, uint acceso, uint compartir, System.IntPtr seguridad, uint creacion, uint banderas, System.IntPtr plantilla);'
        # Abre la carpeta sin seguir enlaces y sin permitir que la renombren o reemplacen mientras se cambian sus permisos.
        function AbrirSinSeguirEnlaces([string]$ruta) {
          $h = [Liberador.Archivos]::CreateFile($ruta, 0x80, 3, [IntPtr]::Zero, 3, 0x02200000, [IntPtr]::Zero)
          if ($h.IsInvalid) { throw 'no se pudo abrir la carpeta' }
          return $h
        }
        function EsEnlace([string]$ruta) {
          [bool](Get-Item -LiteralPath $ruta -Force).LinkType
        }
        function ConEnlaceArriba([string]$ruta) {
          for ($r = $ruta; $r; $r = Split-Path -Parent $r) { if ((Test-Path -LiteralPath $r) -and (EsEnlace $r)) { return $true } }
          return $false
        }
        function QuitarCarpeta([string]$ruta) {
          if (-not (Test-Path -LiteralPath $ruta)) { return }
          if (EsEnlace $ruta) { [IO.Directory]::Delete($ruta) }
          else { & "$sys\cmd.exe" /d /c rd /s /q ('"' + $ruta + '"') | Out-Null }
          if (Test-Path -LiteralPath $ruta) { throw 'la carpeta sigue ahí' }
        }
        $intentoDetener = $false
        try {
          $s = Get-Service -Name '{{servicio}}' -ErrorAction SilentlyContinue
          if ($s) {
            if ($s.Status -ne 'Stopped') {
              $intentoDetener = $true
              Stop-Service -Name '{{servicio}}' -Force
              $s.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
            }
            & "$sys\sc.exe" delete '{{servicio}}' | Out-Null
            if ($LASTEXITCODE -ne 0 -and $LASTEXITCODE -ne 1072) { throw ('sc.exe delete devolvió ' + $LASTEXITCODE) }
          }
        } catch {
          Write-Output ('No se pudo quitar el servicio: ' + $_.Exception.Message)
          if (-not $intentoDetener) { exit 1 }
          try { Start-Service -Name '{{servicio}}'; exit 3 } catch { exit 4 }
        }
        $k = '{{raizRegistro}}\{{clave}}'
        $p = Get-ItemProperty -Path $k -ErrorAction SilentlyContinue
        if ($p -and $p.CarpetasConPermiso -and ($p.CuentaConPermiso -match '^S-1-5-(80|21)-[0-9-]+$')) {
          $sid = New-Object Security.Principal.SecurityIdentifier $p.CuentaConPermiso
          foreach ($c in $p.CarpetasConPermiso) {
            $h = $null
            try {
              if (-not (Test-Path -LiteralPath $c -PathType Container)) { continue }
              $h = AbrirSinSeguirEnlaces $c
              if (ConEnlaceArriba $c) { throw 'es un enlace o está dentro de uno' }
              $d = Get-Item -LiteralPath $c -Force
              $acl = $d.GetAccessControl([Security.AccessControl.AccessControlSections]::Access)
              # Solo la regla exacta que ponía la 1.1.0 (Modify + Synchronize, con herencia): por SID, porque sin el servicio Windows ya no resuelve el nombre.
              $reglas = @($acl.GetAccessRules($true, $false, [Security.Principal.SecurityIdentifier]) | Where-Object {
                $_.IdentityReference -eq $sid -and $_.AccessControlType -eq 'Allow' -and [int]$_.FileSystemRights -eq 0x1301BF -and
                $_.InheritanceFlags -eq 'ContainerInherit, ObjectInherit' -and $_.PropagationFlags -eq 'None' })
              if ($reglas.Count -eq 0) { continue }
              foreach ($r in $reglas) { [void]$acl.RemoveAccessRuleSpecific($r) }
              $d.SetAccessControl($acl)
            } catch { $fallos++; $fallosDePermisos++; Write-Output ('No se pudo quitar el permiso en ' + $c + ': ' + $_.Exception.Message) }
            finally { if ($h) { $h.Dispose() } }
          }
        }
        Intentar { QuitarCarpeta '{{carpetaProgramas}}\servicio' } 'borrar la copia del servicio'
        Intentar { if ((Test-Path -LiteralPath '{{carpetaProgramas}}') -and -not (Get-ChildItem -LiteralPath '{{carpetaProgramas}}' -Force)) { [IO.Directory]::Delete('{{carpetaProgramas}}') } } 'borrar la carpeta de Archivos de programa'
        if ($fallosDePermisos -eq 0) { Intentar { if (Test-Path -Path $k) { Remove-Item -Path $k -Recurse -Force } } 'borrar la clave del registro' }
        if ($fallos -gt 0) { exit 2 } else { exit 0 }
        """;

    /// <summary>
    /// Quita la regla de «Modificar» del servicio con los permisos del propio usuario (dueño de sus carpetas), sin
    /// elevar: así el guion elevado solo toca lo que el usuario no pudo. No hace nada si el proceso es de administrador
    /// (<paramref name="soloSiNoEsAdmin"/>) ni en carpetas que sean enlaces o estén dentro de uno. Los errores se ignoran:
    /// lo que quede lo reintenta el guion.
    /// </summary>
    public static void QuitarPermisosSinElevar(RegistryKey raiz, string clave, bool soloSiNoEsAdmin = true)
    {
        try
        {
            if (soloSiNoEsAdmin && new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) return;
            using var k = raiz.OpenSubKey(clave);
            if (k?.GetValue("CarpetasConPermiso") is not string[] carpetas || k.GetValue("CuentaConPermiso") is not string cuenta) return;
            if (!System.Text.RegularExpressions.Regex.IsMatch(cuenta, @"^S-1-5-(80|21)-[0-9-]+$")) return;
            var sid = new SecurityIdentifier(cuenta);
            foreach (var carpeta in carpetas)
            {
                try
                {
                    if (!Directory.Exists(carpeta) || Enlaces.TieneEnlace(carpeta)) continue;
                    var info = new DirectoryInfo(carpeta);
                    var acl = info.GetAccessControl(AccessControlSections.Access);
                    var reglas = acl.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Where(r => EsLaRegla(r, sid)).ToList();
                    if (reglas.Count == 0) continue;
                    foreach (var r in reglas) acl.RemoveAccessRuleSpecific(r);
                    info.SetAccessControl(acl);
                }
                catch (Exception ex)
                {
                    Log.Info($"No se quitó sin elevar el permiso en una carpeta (lo intenta el guion): {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            Log.Info("No se pudieron quitar permisos sin elevar: " + ex.Message);
        }
    }

    /// <summary>Corre el guion con permisos de administrador (Windows pregunta). Devuelve su código de salida.</summary>
    public static int Quitar()
    {
        var guion = Guion(AppPaths.NombreServicioAnterior, "HKLM:", AppPaths.ClaveRegistroAnterior, AppPaths.CarpetaProgramasAnterior);
        var comando = Convert.ToBase64String(Encoding.Unicode.GetBytes(guion));
        var inicio = new ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {comando}")
        {
            Verb = "runas",
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        try
        {
            using var proceso = Process.Start(inicio)!;
            proceso.WaitForExit();
            return proceso.ExitCode;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // la persona canceló el aviso de Windows
        {
            return SinPermiso;
        }
    }
}
