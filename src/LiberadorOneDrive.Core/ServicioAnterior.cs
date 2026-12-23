using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Microsoft.Win32;

namespace LiberadorOneDrive.Core;

/// <summary>
/// Quita lo que dejaron la v1.0.0 y la v1.1.0: el servicio de Windows, los permisos que se le dieron en las carpetas,
/// la clave de HKLM, la copia de Archivos de programa y la carpeta de datos de ProgramData. Hace falta administrador,
/// así que lo hace un PowerShell elevado con un guion que se pasa por la línea de comandos: no se ejecuta ningún
/// archivo que un programa sin privilegios pueda cambiar (ni la app, que está en una carpeta del usuario).
/// </summary>
public static class ServicioAnterior
{
    /// <summary>Resultado de <see cref="Quitar"/>: el servicio no se pudo quitar; no se tocó nada más.</summary>
    public const int NoSeQuito = 1;
    /// <summary>El servicio ya no existe, pero algo del resto no se pudo borrar (queda aviso en el registro).</summary>
    public const int QuedaAlgo = 2;
    /// <summary>La persona no aceptó el permiso de administrador (o Windows no pudo pedirlo).</summary>
    public const int SinPermiso = -1;

    /// <summary>True si queda algo de una instalación anterior (el servicio, su clave o su copia protegida).</summary>
    public static bool Hay()
    {
        try
        {
            using var servicio = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{AppPaths.NombreServicioAnterior}");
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
    /// Guion de PowerShell. Sale con 0 (todo quitado), 1 (el servicio no se pudo detener o quitar: no se tocó
    /// nada más y el viejo sigue como estaba) o 2 (servicio quitado, pero algo del resto quedó).
    /// </summary>
    public static string Guion(string servicio, string raizRegistro, string clave, string carpetaProgramas,
        string carpetaDatos, bool borrarDatos) => $$"""
        $ErrorActionPreference = 'Stop'
        $fallos = 0
        function Intentar([scriptblock]$bloque, [string]$que) {
          try { & $bloque } catch { $script:fallos++; Write-Output ("No se pudo " + $que + ": " + $_.Exception.Message) }
        }
        function QuitarCarpeta([string]$ruta) {
          if (-not (Test-Path -LiteralPath $ruta)) { return }
          if ((Get-Item -LiteralPath $ruta -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { [IO.Directory]::Delete($ruta) }
          else { & cmd.exe /c rd /s /q ('"' + $ruta + '"') | Out-Null }
          if (Test-Path -LiteralPath $ruta) { throw 'la carpeta sigue ahí' }
        }
        try {
          $s = Get-Service -Name '{{servicio}}' -ErrorAction SilentlyContinue
          if ($s) {
            if ($s.Status -ne 'Stopped') { Stop-Service -Name '{{servicio}}' -Force; $s.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30)) }
            & sc.exe delete '{{servicio}}' | Out-Null
            if ($LASTEXITCODE -ne 0 -and $LASTEXITCODE -ne 1072) { throw ('sc.exe delete devolvió ' + $LASTEXITCODE) }
          }
        } catch { Write-Output ('No se pudo quitar el servicio: ' + $_.Exception.Message); exit 1 }
        $k = '{{raizRegistro}}\{{clave}}'
        $p = Get-ItemProperty -Path $k -ErrorAction SilentlyContinue
        if ($p -and $p.CarpetasConPermiso -and ($p.CuentaConPermiso -match '^S-1-5-(80|21)-[0-9-]+$')) {
          foreach ($c in $p.CarpetasConPermiso) {
            Intentar {
              if ((Test-Path -LiteralPath $c -PathType Container) -and -not ((Get-Item -LiteralPath $c -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                # Por SID y con la API de .NET: al quitar el servicio, Windows ya no sabe a qué nombre corresponde y icacls no puede.
                $d = Get-Item -LiteralPath $c -Force
                $acl = $d.GetAccessControl([Security.AccessControl.AccessControlSections]::Access)
                $regla = New-Object Security.AccessControl.FileSystemAccessRule((New-Object Security.Principal.SecurityIdentifier $p.CuentaConPermiso), 'FullControl', 'Allow')
                $acl.RemoveAccessRuleAll($regla)
                $d.SetAccessControl($acl)
              }
            } ('quitar el permiso del servicio en ' + $c)
          }
        }
        Intentar { QuitarCarpeta '{{carpetaProgramas}}\servicio' } 'borrar la copia del servicio'
        Intentar { if ((Test-Path -LiteralPath '{{carpetaProgramas}}') -and -not (Get-ChildItem -LiteralPath '{{carpetaProgramas}}' -Force)) { [IO.Directory]::Delete('{{carpetaProgramas}}') } } 'borrar la carpeta de Archivos de programa'
        Intentar { if (Test-Path -Path $k) { Remove-Item -Path $k -Recurse -Force } } 'borrar la clave del registro'
        {{(borrarDatos ? "Intentar { QuitarCarpeta '" + carpetaDatos + "' } 'borrar la carpeta de datos anterior'" : "")}}
        if ($fallos -gt 0) { exit 2 } else { exit 0 }
        """;

    /// <summary>Corre el guion con permisos de administrador (Windows pregunta). Devuelve su código de salida.</summary>
    public static int Quitar(bool borrarDatos)
    {
        var guion = Guion(AppPaths.NombreServicioAnterior, "HKLM:", AppPaths.ClaveRegistroAnterior,
            AppPaths.CarpetaProgramasAnterior, AppPaths.CarpetaDatosAnterior, borrarDatos);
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
