using System.Text;

namespace LiberadorOneDrive.Core;

/// <summary>Registro sencillo en archivo, compartido por la app y el servicio.</summary>
public static class Log
{
    private const long MaxBytes = 2 * 1024 * 1024;
    private static readonly object Gate = new();

    public static string Source { get; set; } = "app";

    public static void Info(string message) => Write("INFO ", message);
    public static void Warn(string message) => Write("AVISO", message);
    public static void Error(string message) => Write("ERROR", message);

    private static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] ({Source}) {message}{Environment.NewLine}";
        lock (Gate)
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    Directory.CreateDirectory(AppPaths.LogDir);
                    // Nunca se escribe a través de un enlace (junction o simbólico): podría apuntar a otro archivo.
                    if (EsEnlace(AppPaths.DataDir) || EsEnlace(AppPaths.LogDir) || EsEnlace(AppPaths.LogFile)) return;
                    var fi = new FileInfo(AppPaths.LogFile);
                    if (fi.Exists && fi.Length > MaxBytes)
                        File.Move(AppPaths.LogFile, Path.ChangeExtension(AppPaths.LogFile, ".old.log"), overwrite: true);

                    using var fs = new FileStream(AppPaths.LogFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    var bytes = Encoding.UTF8.GetBytes(line);
                    fs.Write(bytes, 0, bytes.Length);
                    return;
                }
                catch (IOException)
                {
                    Thread.Sleep(50); // la app y el servicio pueden escribir a la vez
                }
                catch
                {
                    return;
                }
            }
        }
    }

    private static bool EsEnlace(string ruta) =>
        (File.Exists(ruta) || Directory.Exists(ruta)) && File.GetAttributes(ruta).HasFlag(FileAttributes.ReparsePoint);

    /// <summary>Lee las últimas <paramref name="maxLines"/> líneas del registro.</summary>
    public static string[] Tail(int maxLines)
    {
        try
        {
            if (!File.Exists(AppPaths.LogFile)) return [];
            using var fs = new FileStream(AppPaths.LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            const int window = 128 * 1024;
            if (fs.Length > window) fs.Seek(-window, SeekOrigin.End);
            using var reader = new StreamReader(fs, Encoding.UTF8);
            var lines = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.TrimEnd('\r')).ToArray();
            return lines.Length <= maxLines ? lines : lines[^maxLines..];
        }
        catch
        {
            return [];
        }
    }
}
