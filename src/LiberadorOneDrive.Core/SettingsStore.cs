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

    public static void Save(Settings settings)
    {
        Directory.CreateDirectory(AppPaths.DataDir);
        AtomicFile.WriteAllText(AppPaths.SettingsFile, JsonSerializer.Serialize(settings, JsonOptions));
    }

    public static DateTime LastWriteUtc() =>
        File.Exists(AppPaths.SettingsFile) ? File.GetLastWriteTimeUtc(AppPaths.SettingsFile) : DateTime.MinValue;
}

public sealed class ServiceStatus
{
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
            // El servicio puede estar escribiendo; se reintenta en el siguiente refresco.
        }
        return new ServiceStatus();
    }

    public static void Save(ServiceStatus status)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            AtomicFile.WriteAllText(AppPaths.StatusFile, JsonSerializer.Serialize(status, SettingsStore.JsonOptions));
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
