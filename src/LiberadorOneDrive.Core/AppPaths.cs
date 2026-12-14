namespace LiberadorOneDrive.Core;

/// <summary>
/// Rutas y nombres compartidos entre la app de escritorio y el servicio.
/// Todo vive en C:\ProgramData\LiberadorOneDrive para que ambos procesos
/// (usuario y servicio) lean la misma configuración.
/// </summary>
public static class AppPaths
{
    public const string ServiceName = "LiberadorOneDrive";
    public const string ServiceDisplayName = "Liberador OneDrive (Xbox)";
    public const string ServiceDescription =
        "Mueve periódicamente las capturas y clips de Xbox desde OneDrive a una carpeta local para liberar espacio.";
    public const string ServiceExeName = "LiberadorOneDrive.Service.exe";
    public const string AppExeName = "LiberadorOneDrive.exe";
    /// <summary>Subcarpeta (junto a la app) donde se publica el servicio.</summary>
    public const string ServiceSubfolder = "servicio";

    /// <summary>
    /// Copia del servicio que usa Windows: en Archivos de programa, donde solo escriben los administradores.
    /// La instala la app (elevada) a partir de la subcarpeta «servicio» que está junto a ella.
    /// </summary>
    public static string CarpetaServicioProtegida => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Liberador OneDrive", ServiceSubfolder);
    public static string EjecutableServicioProtegido => Path.Combine(CarpetaServicioProtegida, ServiceExeName);

    /// <summary>Clave de HKLM donde la app anota desde qué carpeta (qué copia de la app) se instaló el servicio.</summary>
    public const string ClaveRegistro = @"SOFTWARE\LiberadorOneDrive";
    public const string ValorCarpetaDeOrigen = "CarpetaDeOrigen";

    public static string DataDir { get; private set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "LiberadorOneDrive");

    /// <summary>Datos propios de cada usuario de Windows, que el servicio no necesita (aviso de versión nueva).</summary>
    public static string CarpetaUsuario { get; private set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LiberadorOneDrive");

    /// <summary>Cambia la carpeta de datos (lo usa el modo demo para no tocar la configuración real).</summary>
    public static void UseDataDir(string dir) => DataDir = CarpetaUsuario = dir;

    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string StatusFile => Path.Combine(DataDir, "status.json");
    public static string RunNowFlag => Path.Combine(DataDir, "run-now.flag");
    public static string LogDir => Path.Combine(DataDir, "logs");
    public static string LogFile => Path.Combine(LogDir, "actividad.log");
    public static string ArchivoActualizaciones => Path.Combine(CarpetaUsuario, "actualizaciones.json");
}
