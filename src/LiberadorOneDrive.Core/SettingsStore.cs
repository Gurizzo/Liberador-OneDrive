using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiberadorOneDrive.Core;

public static class SettingsStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static Settings Load()
    {
        try
        {
            // Nunca se lee la configuración a través de un enlace: podría elegir las carpetas otra persona.
            if (Enlaces.TieneEnlace(AppPaths.DataDir))
            {
                Log.Warn($"{AppPaths.DataDir} es un enlace o está dentro de uno: no se lee la configuración.");
                return new Settings();
            }
            if (File.Exists(AppPaths.SettingsFile))
            {
                var json = File.ReadAllText(AppPaths.SettingsFile, Encoding.UTF8);
                return JsonSerializer.Deserialize<Settings>(json, JsonOptions) ?? new Settings();
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"No se pudo leer la configuración, se usan valores por defecto: {ex.Message}");
        }
        return new Settings();
    }

    /// <summary>
    /// Lectura para la tarea: si no hay archivo, la configuración por defecto; si el archivo existe pero no se puede
    /// leer (o está detrás de un enlace), devuelve el error en lugar de usar las carpetas por defecto.
    /// </summary>
    public static (Settings? Configuracion, string? Error) Leer()
    {
        try
        {
            if (Enlaces.TieneEnlace(AppPaths.DataDir)) return (null, $"{AppPaths.DataDir} es un enlace o está dentro de uno.");
            if (!File.Exists(AppPaths.SettingsFile)) return (new Settings(), null);
            var leida = JsonSerializer.Deserialize<Settings>(File.ReadAllText(AppPaths.SettingsFile, Encoding.UTF8), JsonOptions);
            return leida is null ? (null, "el archivo está vacío") : (leida, null);
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }

    public static void Save(Settings settings)
    {
        if (Enlaces.TieneEnlace(AppPaths.DataDir))
            throw new IOException($"{AppPaths.DataDir} es un enlace o está dentro de uno: no se guarda la configuración.");
        Directory.CreateDirectory(AppPaths.DataDir);
        AtomicFile.WriteAllText(AppPaths.SettingsFile, JsonSerializer.Serialize(settings, JsonOptions));
    }

    public static DateTime LastWriteUtc() =>
        File.Exists(AppPaths.SettingsFile) ? File.GetLastWriteTimeUtc(AppPaths.SettingsFile) : DateTime.MinValue;
}

public sealed class ServiceStatus
{
    /// <summary>Archivos que el último ciclo no pudo mover por falta de permisos.</summary>
    public int UltimosSinPermiso { get; set; }
    public DateTime? LastRunUtc { get; set; }
    public DateTime? NextRunUtc { get; set; }
    public DateTime? HeartbeatUtc { get; set; }
    public int LastMovedCount { get; set; }
    public long LastMovedBytes { get; set; }
    public int LastErrorCount { get; set; }
    public long TotalMovedCount { get; set; }
    public long TotalMovedBytes { get; set; }
    public string? LastMessage { get; set; }
}

public static class StatusStore
{
    public static ServiceStatus Load()
    {
        try
        {
            if (File.Exists(AppPaths.StatusFile))
            {
                using var fs = new FileStream(AppPaths.StatusFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return JsonSerializer.Deserialize<ServiceStatus>(fs, SettingsStore.JsonOptions) ?? new ServiceStatus();
            }
        }
        catch
        {
            // La tarea puede estar escribiendo; se reintenta en el siguiente refresco.
        }
        return new ServiceStatus();
    }

    /// <summary>Quien lo lee a mitad de escritura reintenta en el próximo refresco.</summary>
    public static void Save(ServiceStatus status)
    {
        try
        {
            var bytes = new UTF8Encoding(false).GetBytes(JsonSerializer.Serialize(status, SettingsStore.JsonOptions));
            using var fs = new FileStream(AppPaths.StatusFile, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            fs.Write(bytes, 0, bytes.Length);
            fs.SetLength(bytes.Length);
        }
        catch
        {
            // No es crítico.
        }
    }
}

internal static class AtomicFile
{
    public static void WriteAllText(string path, string content)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content, new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }
}
