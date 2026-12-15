using System.Text;
using System.Text.RegularExpressions;

namespace LiberadorOneDrive.Core;

/// <summary>
/// Registro sencillo en archivo. La app escribe en «app.log», en la carpeta principal de datos, donde solo escriben
/// los administradores; el servicio, en «logs\servicio.log», la única carpeta donde puede escribir su cuenta. Así la
/// app elevada nunca escribe dentro de una carpeta del servicio. La ventana muestra los dos juntos, por fecha.
/// </summary>
public static class Log
{
    private const long MaxBytes = 2 * 1024 * 1024;
    private static readonly object Gate = new();
    private static readonly Regex InicioDeLinea = new(@"\A\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2} ", RegexOptions.CultureInvariant);

    public static string Source { get; set; } = "app";

    /// <summary>True en el proceso del servicio: escribe en logs\servicio.log.</summary>
    public static bool EsElServicio { get; set; }

    private static string Archivo => EsElServicio ? AppPaths.LogDelServicio : AppPaths.LogDeLaApp;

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
                    var archivo = Archivo;
                    var carpeta = Path.GetDirectoryName(archivo)!;
                    // Nunca se escribe a través de un enlace (junction o simbólico): podría apuntar a otro archivo.
                    if (EsEnlace(AppPaths.DataDir) || EsEnlace(carpeta) || EsEnlace(archivo)) return;
                    if (!Directory.Exists(carpeta)) Directory.CreateDirectory(carpeta);
                    var fi = new FileInfo(archivo);
                    if (fi.Exists && fi.Length > MaxBytes)
                        File.Move(archivo, Path.ChangeExtension(archivo, ".old.log"), overwrite: true);

                    using var fs = new FileStream(archivo, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    // Se comprueba el archivo abierto: sin enlaces duros y en la ruta esperada.
                    var datos = ManejoSeguro.LeerDatos(fs.SafeFileHandle);
                    if (datos.Enlaces > 1 || datos.EsReparse || !ManejoSeguro.EsLaRutaEsperada(fs.SafeFileHandle, archivo)) return;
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

    /// <summary>
    /// Lee las últimas <paramref name="maxLines"/> líneas de los registros de la app y del servicio (y del registro
    /// de la v1.0.0, logs\actividad.log), ordenadas por fecha.
    /// </summary>
    public static string[] Tail(int maxLines)
    {
        var entradas = new List<(string Fecha, List<string> Lineas)>();
        foreach (var archivo in new[] { AppPaths.LogFile, AppPaths.LogDelServicio, AppPaths.LogDeLaApp })
        {
            foreach (var linea in UltimasLineas(archivo))
            {
                if (InicioDeLinea.IsMatch(linea) || entradas.Count == 0)
                    entradas.Add((linea.Length >= 19 ? linea[..19] : "", [linea]));
                else
                    entradas[^1].Lineas.Add(linea); // continuación de un mensaje de varias líneas
            }
        }
        var lineas = entradas.OrderBy(e => e.Fecha, StringComparer.Ordinal).SelectMany(e => e.Lineas).ToArray();
        return lineas.Length <= maxLines ? lineas : lineas[^maxLines..];
    }

    private static string[] UltimasLineas(string archivo)
    {
        try
        {
            if (!File.Exists(archivo)) return [];
            using var fs = new FileStream(archivo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (!ManejoSeguro.EsLaRutaEsperada(fs.SafeFileHandle, archivo)) return [];
            const int window = 128 * 1024;
            var recortado = fs.Length > window;
            if (recortado) fs.Seek(-window, SeekOrigin.End);
            using var reader = new StreamReader(fs, Encoding.UTF8);
            var lineas = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r'));
            return (recortado ? lineas.Skip(1) : lineas).ToArray(); // la primera puede estar cortada
        }
        catch
        {
            return [];
        }
    }
}
