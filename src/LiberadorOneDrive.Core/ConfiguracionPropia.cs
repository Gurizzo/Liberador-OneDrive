namespace LiberadorOneDrive.Core;

/// <summary>
/// Borra la configuración de la app («LiberadorOneDrive.exe --borrar-configuracion», lo usa el desinstalador
/// cuando la persona dice que sí). Solo archivos propios, por nombre exacto, y solo si existe settings.json.
/// No entra en enlaces y quita las carpetas solo si quedan vacías. Nunca toca clips, capturas ni OneDrive.
/// </summary>
public static class ConfiguracionPropia
{
    public static readonly IReadOnlyList<string> Archivos =
    [
        "settings.json", "settings.json.tmp", "status.json", "status.json.tmp", "run-now.flag",
        Path.Combine("logs", "actividad.log"), Path.Combine("logs", "actividad.old.log"),
    ];

    /// <summary>True si borró la configuración; false si no había (o la carpeta es un enlace) y no tocó nada.</summary>
    public static bool Borrar(string carpeta)
    {
        if (!File.Exists(Path.Combine(carpeta, "settings.json")) || Enlaces.TieneEnlace(carpeta)) return false;
        var logs = Path.Combine(carpeta, "logs");
        var logsEsEnlace = Enlaces.EsEnlace(logs);
        foreach (var nombre in Archivos)
        {
            if (logsEsEnlace && nombre.StartsWith("logs", StringComparison.OrdinalIgnoreCase)) continue;
            var ruta = Path.Combine(carpeta, nombre);
            if (File.Exists(ruta)) File.Delete(ruta); // si fuera un enlace, se borra el enlace y no su destino
        }
        BorrarSiEstaVacia(logs);
        BorrarSiEstaVacia(carpeta);
        return true;
    }

    private static void BorrarSiEstaVacia(string carpeta)
    {
        if (Directory.Exists(carpeta) && !Enlaces.EsEnlace(carpeta) && !Directory.EnumerateFileSystemEntries(carpeta).Any())
            Directory.Delete(carpeta);
    }
}
