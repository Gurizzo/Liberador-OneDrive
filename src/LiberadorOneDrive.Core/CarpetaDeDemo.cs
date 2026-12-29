namespace LiberadorOneDrive.Core;

/// <summary>
/// Prepara la carpeta del modo demo sin borrar nada ajeno: la demo marca con un archivo propio lo que crea y, en las
/// corridas siguientes, limpia solo sus subcarpetas por nombre (sin seguir enlaces ni junctions).
/// </summary>
public static class CarpetaDeDemo
{
    public const string Marcador = ".liberador-demo";

    /// <summary>Lo único que la demo crea dentro de su carpeta; es lo único que limpia.</summary>
    public static readonly string[] SubcarpetasPropias = ["OneDrive", "datos", "Xbox multimedia"];

    /// <summary>
    /// Deja la carpeta lista para usarse y devuelve null, o devuelve el motivo por el que no se puede usar
    /// (y en ese caso no borra ni escribe nada).
    /// </summary>
    public static string? Preparar(string raiz)
    {
        try
        {
            if (!Directory.Exists(raiz))
            {
                if (File.Exists(raiz)) return $"«{raiz}» es un archivo, no una carpeta.";
                Directory.CreateDirectory(raiz);
                PonerMarcador(raiz);
                return null;
            }
            if (EsEnlace(raiz)) return $"«{raiz}» es un enlace o un junction: el modo demo no lo usa.";

            var marcador = Path.Combine(raiz, Marcador);
            if (!File.Exists(marcador))
            {
                if (Directory.EnumerateFileSystemEntries(raiz).Any())
                    return $"La carpeta «{raiz}» ya existe y tiene archivos que no son de la demo, así que no se usa ni se borra nada. " +
                           "Elegí otra carpeta (--demo <carpeta>) o una vacía.";
                PonerMarcador(raiz);
                return null;
            }
            if (EsEnlace(marcador)) return $"El marcador de la demo en «{raiz}» es un enlace: no se usa esa carpeta.";

            foreach (var nombre in SubcarpetasPropias)
                BorrarSinSeguirEnlaces(Path.Combine(raiz, nombre));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"No se pudo preparar la carpeta de la demo «{raiz}»: {ex.Message}";
        }
    }

    /// <summary>
    /// Carpeta por defecto: la de siempre si está libre, vacía o es de una demo; si no (por ejemplo, una de una versión
    /// anterior, sin marcador), la primera con número que sirva. Devuelve la ruta ya preparada, o null con el motivo en <paramref name="error"/>.
    /// </summary>
    public static string? ElegirPorDefecto(string baseTemporal, out string? error)
    {
        error = null;
        for (var n = 1; n <= 9; n++)
        {
            var ruta = Path.Combine(baseTemporal, n == 1 ? "LiberadorOneDrive-demo" : $"LiberadorOneDrive-demo-{n}");
            error = Preparar(ruta);
            if (error is null) return ruta;
        }
        return null;
    }

    private static void PonerMarcador(string raiz) =>
        File.WriteAllText(Path.Combine(raiz, Marcador), "Carpeta de la demo de Liberador OneDrive: solo se limpia lo que la demo creó.");

    private static bool EsEnlace(string ruta) => (File.GetAttributes(ruta) & FileAttributes.ReparsePoint) != 0;

    private static void BorrarSinSeguirEnlaces(string ruta)
    {
        if (!File.Exists(ruta) && !Directory.Exists(ruta)) return;
        var atributos = File.GetAttributes(ruta);
        if ((atributos & FileAttributes.ReparsePoint) != 0)
        {
            // Solo se quita el enlace: lo que hay detrás no se toca.
            if ((atributos & FileAttributes.Directory) != 0) Directory.Delete(ruta, recursive: false); else File.Delete(ruta);
            return;
        }
        if ((atributos & FileAttributes.Directory) == 0)
        {
            File.SetAttributes(ruta, FileAttributes.Normal);
            File.Delete(ruta);
            return;
        }
        foreach (var hijo in Directory.EnumerateFileSystemEntries(ruta).ToList()) BorrarSinSeguirEnlaces(hijo);
        Directory.Delete(ruta, recursive: false);
    }
}
