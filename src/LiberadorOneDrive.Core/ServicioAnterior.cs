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
            if (clave is not null) restos.Add("la clave HKLM\\" + AppPaths.ClaveRegistroAnterior);
            foreach (var carpeta in PermisosPendientesDeQuitar())
                restos.Add("el permiso del servicio en " + carpeta);
        }
        catch (Exception ex)
        {
            restos.Add("no se pudo revisar el resto: " + ex.Message);
        }
        return restos;
    }

    private static bool EsLaRegla(FileSystemAccessRule r, SecurityIdentifier sid) =>
        r.IdentityReference.Equals(sid) && r.AccessControlType == AccessControlType.Allow &&
        (int)r.FileSystemRights == PermisoDelServicio &&
        r.InheritanceFlags == (InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit) &&
        r.PropagationFlags == PropagationFlags.None;

    /// <summary>
    /// Guion de PowerShell (corre elevado). Solo quita el servicio, su copia en Archivos de programa y su clave de HKLM: no
    /// cambia permisos de carpetas ni compila código. Sale con <see cref="Listo"/>, <see cref="NoSeQuito"/>,
    /// <see cref="QuedaAlgo"/>, <see cref="ReiniciadoSinQuitar"/> o <see cref="DetenidoSinQuitar"/>. Los permisos los quita
    /// después la app, sin elevar (<see cref="QuitarPermisosPendientes"/>), con la lista que guardó antes
    /// (<see cref="GuardarListaDePermisos"/>).
    /// </summary>
    public static string Guion(string servicio, string raizRegistro, string clave, string carpetaProgramas) => $$"""
        $env:PSModulePath = "$PSHOME\Modules"
        $ErrorActionPreference = 'Stop'
        $sys = [Environment]::SystemDirectory
        $fallos = 0
        function Intentar([scriptblock]$bloque, [string]$que) {
          try { & $bloque } catch { $script:fallos++; Write-Output ("No se pudo " + $que + ": " + $_.Exception.Message) }
        }
        function EsEnlace([string]$ruta) {
          [bool](Get-Item -LiteralPath $ruta -Force).LinkType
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
        Intentar { QuitarCarpeta '{{carpetaProgramas}}\servicio' } 'borrar la copia del servicio'
        Intentar { if ((Test-Path -LiteralPath '{{carpetaProgramas}}') -and -not (Get-ChildItem -LiteralPath '{{carpetaProgramas}}' -Force)) { [IO.Directory]::Delete('{{carpetaProgramas}}') } } 'borrar la carpeta de Archivos de programa'
        Intentar { $k = '{{raizRegistro}}\{{clave}}'; if (Test-Path -Path $k) { Remove-Item -Path $k -Recurse -Force } } 'borrar la clave del registro'
        if ($fallos -gt 0) { exit 2 } else { exit 0 }
        """;

    private static string ArchivoDePermisosPendientes => Path.Combine(AppPaths.DataDir, "permisos-pendientes.json");

    private sealed class PermisosPendientes
    {
        public string Cuenta { get; set; } = "";
        public List<string> Carpetas { get; set; } = [];
    }

    /// <summary>
    /// Paso 1 de la limpieza: guarda en los datos del usuario las carpetas con el permiso del servicio y la cuenta (leídas de
    /// HKLM), para poder quitarlo después y reintentarlo si algo falla. No cambia ningún permiso.
    /// </summary>
    public static void GuardarListaDePermisos(RegistryKey raiz, string clave)
    {
        using var k = raiz.OpenSubKey(clave);
        if (k?.GetValue("CarpetasConPermiso") is not string[] carpetas || k.GetValue("CuentaConPermiso") is not string cuenta) return;
        if (!CuentaValida(cuenta, out _))
        {
            // Sin imprimir el SID: solo se deja constancia de que no se tocan permisos.
            Log.Warn("La cuenta que dejó el servicio anterior no es de un tipo aceptado: no se quitan sus permisos.");
            return;
        }
        var lista = new PermisosPendientes { Cuenta = cuenta, Carpetas = carpetas.ToList() };
        // Si ya había una lista pendiente (un intento anterior) se suman, para no perder carpetas.
        var previa = LeerPendientes();
        if (previa is not null && previa.Cuenta == cuenta) lista.Carpetas = lista.Carpetas.Union(previa.Carpetas, StringComparer.OrdinalIgnoreCase).ToList();
        EscribirPendientes(lista);
    }

    private static void EscribirPendientes(PermisosPendientes lista)
    {
        Directory.CreateDirectory(AppPaths.DataDir);
        var tmp = ArchivoDePermisosPendientes + ".tmp";
        File.WriteAllText(tmp, System.Text.Json.JsonSerializer.Serialize(lista), new UTF8Encoding(false));
        File.Move(tmp, ArchivoDePermisosPendientes, overwrite: true);
    }

    /// <summary>Solo se aceptan cuentas de servicio (S-1-5-80-…) o de usuario local (S-1-5-21-…) con un SID bien formado.</summary>
    private static bool CuentaValida(string? cuenta, out SecurityIdentifier? sid)
    {
        sid = null;
        try
        {
            if (cuenta is null || !System.Text.RegularExpressions.Regex.IsMatch(cuenta, @"^S-1-5-(80|21)-[0-9]+(-[0-9]+)+$")) return false;
            sid = new SecurityIdentifier(cuenta);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// La lista guardada son datos no confiables (están en una carpeta del usuario): se valida todo y cualquier problema
    /// (archivo roto, campos nulos, SID mal formado) devuelve null, sin excepciones.
    /// </summary>
    private static PermisosPendientes? LeerPendientes()
    {
        try
        {
            if (!File.Exists(ArchivoDePermisosPendientes) || Enlaces.TieneEnlace(ArchivoDePermisosPendientes)) return null;
            var lista = System.Text.Json.JsonSerializer.Deserialize<PermisosPendientes>(File.ReadAllText(ArchivoDePermisosPendientes, Encoding.UTF8));
            if (lista?.Carpetas is null || !CuentaValida(lista.Cuenta, out _)) return null;
            lista.Carpetas = lista.Carpetas.Where(c => !string.IsNullOrWhiteSpace(c) && RutasProtegidas.FormaValida(c) && !RutasProtegidas.EsProtegida(c)).ToList();
            return lista;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Carpetas de la lista guardada que todavía hay que revisar (para avisar y reintentar).</summary>
    public static List<string> PermisosPendientesDeQuitar() => LeerPendientes()?.Carpetas.ToList() ?? [];

    /// <summary>
    /// Paso 3: quita la regla exacta del servicio con los permisos de la propia persona (sin elevar), solo si el servicio ya
    /// no está activo. Las carpetas que sean enlaces o estén dentro de uno se rechazan, y solo se quita la regla exacta. Devuelve las carpetas donde no se pudo (la lista
    /// guardada se conserva con ellas para reintentar; si no queda ninguna, se borra). Con la app elevada no toca nada.
    /// </summary>
    public static List<string> QuitarPermisosPendientes(bool soloSiNoEsAdmin = true)
    {
        var lista = LeerPendientes();
        if (lista is null) return [];
        if (soloSiNoEsAdmin && new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
        {
            Log.Info("La app corre elevada: los permisos del servicio anterior se quitan al abrirla normal.");
            return lista.Carpetas;
        }
        if (!CuentaValida(lista.Cuenta, out var sid) || sid is null) return lista.Carpetas;
        var sinQuitar = new List<string>();
        foreach (var carpeta in lista.Carpetas)
        {
            try
            {
                if (!Directory.Exists(carpeta))
                {
                    // Si falta toda la unidad (desconectada), la carpeta no está resuelta: queda pendiente. Si la unidad está y la
                    // carpeta no, ya no hay nada que quitar.
                    var unidad = Path.GetPathRoot(carpeta);
                    if (string.IsNullOrEmpty(unidad) || !Directory.Exists(unidad)) throw new IOException("la unidad no está disponible");
                    continue;
                }
                if (Enlaces.TieneEnlace(carpeta)) throw new IOException("es un enlace o está dentro de uno");
                var info = new DirectoryInfo(carpeta);
                var acl = info.GetAccessControl(AccessControlSections.Access);
                var reglas = acl.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Where(r => EsLaRegla(r, sid)).ToList();
                if (reglas.Count == 0) continue;
                foreach (var r in reglas) acl.RemoveAccessRuleSpecific(r);
                info.SetAccessControl(acl);
            }
            catch (Exception ex)
            {
                Log.Warn($"No se pudo quitar el permiso del servicio anterior en «{carpeta}»: {ex.Message}");
                sinQuitar.Add(carpeta);
            }
        }
        try
        {
            if (sinQuitar.Count == 0) File.Delete(ArchivoDePermisosPendientes);
            else EscribirPendientes(new PermisosPendientes { Cuenta = lista.Cuenta, Carpetas = sinQuitar });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("No se pudo actualizar la lista de permisos pendientes: " + ex.Message);
        }
        return sinQuitar;
    }

    /// <summary>
    /// Limpieza completa, en este orden: 1) guardar la lista de permisos; 2) el guion elevado quita servicio, copia y clave;
    /// 3) solo con resultado 0 o 2 y el servicio ya ausente, quitar los permisos sin elevar. Si la persona cancela el aviso de
    /// Windows (o el servicio sigue) no se cambia ningún permiso. Devuelve el código del guion y las carpetas donde el
    /// permiso no se pudo quitar (no impiden instalar la tarea).
    /// </summary>
    public static (int Codigo, List<string> PermisosSinQuitar) Limpiar(Func<int> quitarServicio, Func<bool> servicioActivo, RegistryKey raiz, string clave, bool soloSiNoEsAdmin = true)
    {
        GuardarListaDePermisos(raiz, clave);
        var codigo = quitarServicio();
        var sinQuitar = codigo is Listo or QuedaAlgo && !servicioActivo() ? QuitarPermisosPendientes(soloSiNoEsAdmin) : PermisosPendientesDeQuitar();
        return (codigo, sinQuitar);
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
