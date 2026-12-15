namespace LiberadorOneDrive.Core;

/// <summary>
/// Borra la configuración de la app («LiberadorOneDrive.exe --borrar-configuracion», lo usa el desinstalador
/// cuando la persona dice que sí). Solo archivos propios, por nombre exacto, y solo si existe settings.json.
/// No entra en enlaces y quita las carpetas solo si quedan vacías. Nunca toca clips, capturas ni OneDrive.
/// </summary>
public static class ConfiguracionPropia
{
    /// <summary>Archivos de la carpeta principal (donde solo escriben los administradores).</summary>
    public static readonly IReadOnlyList<string> Archivos =
    [
        "settings.json", "settings.json.tmp", "status.json", "status.json.tmp", "run-now.flag", "app.log", "app.old.log",
    ];

    /// <summary>Archivos de la carpeta logs, donde puede escribir la cuenta del servicio: se borran por handle.</summary>
    public static readonly IReadOnlyList<string> ArchivosDeRegistro =
    [
        "servicio.log", "servicio.old.log", "actividad.log", "actividad.old.log",
    ];

    /// <summary>True si borró la configuración; false si no había (o la carpeta es un enlace) y no tocó nada.</summary>
    public static bool Borrar(string carpeta)
    {
        if (!File.Exists(Path.Combine(carpeta, "settings.json")) || Enlaces.TieneEnlace(carpeta)) return false;
        foreach (var nombre in Archivos)
        {
            var ruta = Path.Combine(carpeta, nombre);
            if (File.Exists(ruta)) File.Delete(ruta); // si fuera un enlace, se borra el enlace y no su destino
        }

        // En logs puede escribir el servicio: cada archivo se abre sin seguir enlaces y solo se borra si su ruta
        // real es la esperada (si logs fuera un junction a otro lado, no se borra nada de allá).
        var logs = Path.Combine(carpeta, "logs");
        foreach (var nombre in ArchivosDeRegistro)
        {
            try
            {
                ManejoSeguro.BorrarVerificado(Path.Combine(logs, nombre));
            }
            catch (Exception ex)
            {
                Log.Warn($"No se borró {nombre}: {ex.Message}");
            }
        }
        BorrarSiEstaVacia(logs);
        BorrarSiEstaVacia(carpeta);
        return true;
    }

    private static void BorrarSiEstaVacia(string carpeta)
    {
        try
        {
            // Si es un enlace, se borra solo el enlace (nunca lo de adentro).
            if (Enlaces.EsEnlace(carpeta) || (Directory.Exists(carpeta) && !Directory.EnumerateFileSystemEntries(carpeta).Any()))
                ManejoSeguro.BorrarVerificado(carpeta);
        }
        catch
        {
            // Si no está vacía o no se puede, queda.
        }
    }
}
