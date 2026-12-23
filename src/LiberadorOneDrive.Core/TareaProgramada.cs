using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;

namespace LiberadorOneDrive.Core;

public enum EstadoDeLaTarea { NoInstalada, Corriendo, Detenida, OtraCopia, Desconocido }

/// <summary>
/// Tarea del Programador de tareas de Windows que mueve los archivos: corre con el usuario de la sesión, con su
/// token interactivo (sin contraseña) y con privilegios limitados. Se maneja por COM («Schedule.Service»), sin
/// librerías extra. El nombre lleva el SID del usuario (así dos usuarios de la misma PC no chocan) y se puede cambiar para las pruebas.
/// </summary>
public static class TareaProgramada
{
    public const string ArgumentoDeLaTarea = "--tarea";
    /// <summary>Solo para pruebas: «--tarea --datos &lt;carpeta&gt;» usa otra carpeta de datos en vez de la real.</summary>
    public const string ArgumentoDeDatos = "--datos";
    /// <summary>Solo para pruebas: «--orden-tarea ... --nombre &lt;nombre&gt;» actúa sobre una tarea de otro nombre.</summary>
    public const string ArgumentoDeNombre = "--nombre";

    private const int CrearOActualizar = 6;       // TASK_CREATE_OR_UPDATE
    private const int TokenInteractivo = 3;       // TASK_LOGON_INTERACTIVE_TOKEN
    private const int EstadoCorriendo = 4;        // TASK_STATE_RUNNING
    private const int ArchivoNoEncontrado = unchecked((int)0x80070002);

    /// <summary>
    /// Definición de la tarea. Solo el usuario indicado, token interactivo y «LeastPrivilege» (nunca los privilegios
    /// más altos); se inicia al iniciar sesión ese usuario; sin límite de tiempo (el valor por defecto corta a las
    /// 72 horas), con batería, se reinicia si falla y no admite dos instancias.
    /// </summary>
    /// <summary>«LiberadorOneDrive-&lt;SID del usuario&gt;».</summary>
    public static string NombreDeLaTarea()
    {
        using var yo = WindowsIdentity.GetCurrent();
        return "LiberadorOneDrive-" + yo.User!.Value;
    }

    public static string Xml(string sid, string usuario, string ejecutable, string argumentos = ArgumentoDeLaTarea) => $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo>
            <Author>Gurizzo</Author>
            <Description>Mueve los clips y capturas de Xbox fuera de OneDrive a una carpeta local. Corre con tu usuario, sin permisos de administrador.</Description>
          </RegistrationInfo>
          <Triggers>
            <LogonTrigger>
              <Enabled>true</Enabled>
              <UserId>{SecurityElement.Escape(usuario)}</UserId>
            </LogonTrigger>
          </Triggers>
          <Principals>
            <Principal id="Author">
              <UserId>{SecurityElement.Escape(sid)}</UserId>
              <LogonType>InteractiveToken</LogonType>
              <RunLevel>LeastPrivilege</RunLevel>
            </Principal>
          </Principals>
          <Settings>
            <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <AllowHardTerminate>true</AllowHardTerminate>
            <StartWhenAvailable>true</StartWhenAvailable>
            <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
            <IdleSettings>
              <StopOnIdleEnd>false</StopOnIdleEnd>
              <RestartOnIdle>false</RestartOnIdle>
            </IdleSettings>
            <AllowStartOnDemand>true</AllowStartOnDemand>
            <Enabled>true</Enabled>
            <Hidden>false</Hidden>
            <RunOnlyIfIdle>false</RunOnlyIfIdle>
            <WakeToRun>false</WakeToRun>
            <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
            <Priority>7</Priority>
            <RestartOnFailure>
              <Interval>PT1M</Interval>
              <Count>999</Count>
            </RestartOnFailure>
          </Settings>
          <Actions Context="Author">
            <Exec>
              <Command>{SecurityElement.Escape(ejecutable)}</Command>
              <Arguments>{SecurityElement.Escape(argumentos)}</Arguments>
            </Exec>
          </Actions>
        </Task>
        """;

    /// <summary>
    /// Null si se puede instalar la tarea: el usuario de este proceso es el mismo que tiene la sesión abierta.
    /// Si la app está elevada con la cuenta de otro administrador, o no se puede saber quién es, devuelve el motivo.
    /// </summary>
    public static string? MotivoParaNoInstalar()
    {
        try
        {
            using var yo = WindowsIdentity.GetCurrent();
            var sesion = UsuarioDeLaSesion();
            if (sesion is null)
                return "No se pudo saber qué usuario tiene la sesión abierta, así que no se instala la tarea.";
            if (yo.User is null || !yo.User.Equals(sesion))
                return $"Esta ventana corre como {yo.Name}, pero la sesión es de otro usuario. Cerrala y abrila de nuevo " +
                       "con un doble clic normal (sin «Ejecutar como administrador»): la tarea tiene que ser del usuario de la sesión.";
            return null;
        }
        catch (Exception ex)
        {
            return "No se pudo comprobar el usuario de la sesión (" + ex.Message + "): no se instala la tarea.";
        }
    }

    public static (EstadoDeLaTarea Estado, string? Ejecutable) Estado(string ejecutableDeEstaCopia, string? nombre = null)
    {
        try
        {
            var tarea = Buscar(nombre);
            if (tarea is null) return (EstadoDeLaTarea.NoInstalada, null);
            string ejecutable = tarea.Definition.Actions.Item(1).Path;
            if (!string.Equals(Path.GetFullPath(ejecutable), Path.GetFullPath(ejecutableDeEstaCopia), StringComparison.OrdinalIgnoreCase))
                return (EstadoDeLaTarea.OtraCopia, ejecutable);
            int estado = tarea.State;
            return (estado == EstadoCorriendo ? EstadoDeLaTarea.Corriendo : EstadoDeLaTarea.Detenida, ejecutable);
        }
        catch
        {
            return (EstadoDeLaTarea.Desconocido, null);
        }
    }

    /// <summary>Crea la tarea (o la actualiza) para este ejecutable y este usuario. Lanza si no se puede.</summary>
    public static void Instalar(string ejecutable, string? nombre = null, string argumentos = ArgumentoDeLaTarea)
    {
        if (MotivoParaNoInstalar() is { } motivo) throw new InvalidOperationException(motivo);
        nombre ??= NombreDeLaTarea();
        using var yo = WindowsIdentity.GetCurrent();
        var carpeta = Servicio().GetFolder("\\");
        carpeta.RegisterTask(nombre, Xml(yo.User!.Value, yo.Name, ejecutable, argumentos), CrearOActualizar, yo.Name, null, TokenInteractivo);
    }

    /// <summary>Inicia la tarea ahora (si ya está corriendo, no hace nada: no admite dos instancias).</summary>
    public static void Iniciar(string? nombre = null) =>
        (Buscar(nombre) ?? throw new InvalidOperationException("La tarea no está instalada.")).Run(null);

    /// <summary>
    /// Detiene lo que esté corriendo (sin quitar la tarea) y espera hasta 15 s a que el proceso termine, para que el
    /// instalador no encuentre el .exe en uso. Si no está instalada, no hace nada.
    /// </summary>
    public static void Detener(string? nombre = null)
    {
        var tarea = Buscar(nombre);
        if (tarea is null || (int)tarea.State != EstadoCorriendo) return;
        tarea.Stop(0);
        for (var i = 0; i < 150 && (int)tarea.State == EstadoCorriendo; i++) Thread.Sleep(100);
    }

    /// <summary>Detiene y quita la tarea. Si no está instalada, no hace nada.</summary>
    public static void Quitar(string? nombre = null)
    {
        nombre ??= NombreDeLaTarea();
        if (Buscar(nombre) is null) return;
        Detener(nombre);
        Servicio().GetFolder("\\").DeleteTask(nombre, 0);
    }

    private static dynamic Servicio()
    {
        dynamic servicio = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!)!;
        servicio.Connect();
        return servicio;
    }

    private static dynamic? Buscar(string? nombre)
    {
        nombre ??= NombreDeLaTarea();
        try
        {
            return Servicio().GetFolder("\\").GetTask(nombre);
        }
        catch (Exception ex) when (ex.HResult == ArchivoNoEncontrado) // el binder dinámico lo muestra como FileNotFoundException
        {
            return null;
        }
    }

    /// <summary>SID del usuario que tiene abierta la sesión de este proceso (null si no se puede saber).</summary>
    private static SecurityIdentifier? UsuarioDeLaSesion()
    {
        if (!ProcessIdToSessionId((uint)Environment.ProcessId, out var sesion)) return null;
        var usuario = Consultar(sesion, 5);   // WTSUserName
        var dominio = Consultar(sesion, 7);   // WTSDomainName
        if (string.IsNullOrEmpty(usuario)) return null;
        var cuenta = string.IsNullOrEmpty(dominio) ? usuario : dominio + "\\" + usuario;
        return (SecurityIdentifier)new NTAccount(cuenta).Translate(typeof(SecurityIdentifier));
    }

    private static string? Consultar(uint sesion, int clase)
    {
        if (!WTSQuerySessionInformation(IntPtr.Zero, sesion, clase, out var buffer, out _))
            throw new Win32Exception();
        try
        {
            return Marshal.PtrToStringUni(buffer);
        }
        finally
        {
            WTSFreeMemory(buffer);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ProcessIdToSessionId(uint proceso, out uint sesion);

    [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool WTSQuerySessionInformation(IntPtr servidor, uint sesion, int clase, out IntPtr buffer, out uint bytes);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memoria);
}
