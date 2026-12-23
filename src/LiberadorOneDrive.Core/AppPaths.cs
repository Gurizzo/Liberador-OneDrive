namespace LiberadorOneDrive.Core;

/// <summary>
/// Rutas y nombres de la app. Todo vive en la carpeta del usuario (%LOCALAPPDATA%\LiberadorOneDrive): la app y la
/// tarea programada corren con el mismo usuario y la escriben sin permisos de administrador.
/// </summary>
public static class AppPaths
{
    public const string NombreTarea = "LiberadorOneDrive";
    public const string AppExeName = "LiberadorOneDrive.exe";

    // Instalaciones 1.0.0 y 1.1.0: servicio de Windows. Solo se usan para migrar y quitar lo viejo.
    public const string NombreServicioAnterior = "LiberadorOneDrive";
    public const string ClaveRegistroAnterior = @"SOFTWARE\LiberadorOneDrive";
    public static string CarpetaDatosAnterior => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "LiberadorOneDrive");
    public static string CarpetaProgramasAnterior => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Liberador OneDrive");

    public static string DataDir { get; private set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LiberadorOneDrive");

    /// <summary>Cambia la carpeta de datos (lo usan el modo demo y las pruebas para no tocar la configuración real).</summary>
    public static void UseDataDir(string dir) => DataDir = dir;

    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string StatusFile => Path.Combine(DataDir, "status.json");
    public static string RunNowFlag => Path.Combine(DataDir, "run-now.flag");
    public static string LogDir => Path.Combine(DataDir, "logs");
    /// <summary>Registro de actividad: lo escriben la ventana y la tarea; la ventana lo muestra.</summary>
    public static string LogFile => Path.Combine(LogDir, "actividad.log");
    public static string ArchivoActualizaciones => Path.Combine(DataDir, "actualizaciones.json");
}
