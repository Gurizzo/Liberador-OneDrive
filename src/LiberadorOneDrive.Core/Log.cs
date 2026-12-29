using System.Text;
using System.Text.RegularExpressions;

namespace LiberadorOneDrive.Core;

/// <summary>Registro sencillo en archivo (logs\actividad.log). La ventana y la tarea escriben en el mismo.</summary>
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
                    var archivo = AppPaths.LogFile;
                    Directory.CreateDirectory(Path.GetDirectoryName(archivo)!);
                    var fi = new FileInfo(archivo);
                    if (fi.Exists && fi.Length > MaxBytes)
                        File.Move(archivo, Path.ChangeExtension(archivo, ".old.log"), overwrite: true);

                    using var fs = new FileStream(archivo, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    var bytes = Encoding.UTF8.GetBytes(line);
                    fs.Write(bytes, 0, bytes.Length);
                    return;
                }
                catch (IOException)
                {
                    Thread.Sleep(50); // la ventana y la tarea pueden escribir a la vez
                }
                catch
                {
                    return;
                }
            }
        }
    }

    /// <summary>Lee las últimas <paramref name="maxLines"/> líneas del registro.</summary>
    public static string[] Tail(int maxLines)
    {
        try
        {
            if (!File.Exists(AppPaths.LogFile)) return [];
            using var fs = new FileStream(AppPaths.LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            const int window = 128 * 1024;
            var recortado = fs.Length > window;
            if (recortado) fs.Seek(-window, SeekOrigin.End);
            using var reader = new StreamReader(fs, Encoding.UTF8);
            var lineas = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r'));
            var todas = (recortado ? lineas.Skip(1) : lineas).ToArray(); // la primera puede estar cortada
            return todas.Length <= maxLines ? todas : todas[^maxLines..];
        }
        catch
        {
            return [];
        }
    }
}
