namespace LiberadorOneDrive.Core;

/// <summary>
/// Compara la ruta con la que Windows tiene registrado el servicio (ImagePath) con un ejecutable.
/// Lo usan las órdenes del instalador: solo se toca el servicio que se instaló desde la misma carpeta,
/// nunca el de otra copia de la app (por ejemplo, una versión portable en otra carpeta).
/// </summary>
public static class ServicioRegistrado
{
    /// <summary>
    /// Saca la ruta del ejecutable de un ImagePath: «"C:\a b\x.exe" --algo» da «C:\a b\x.exe».
    /// Null si está vacío o no se puede leer.
    /// </summary>
    public static string? LeerEjecutable(string? rutaRegistrada)
    {
        var texto = rutaRegistrada?.Trim();
        if (string.IsNullOrEmpty(texto)) return null;
        if (texto[0] == '"')
        {
            var cierre = texto.IndexOf('"', 1);
            return cierre > 1 ? texto[1..cierre] : null;
        }
        // Sin comillas: hasta el «.exe» (las rutas sin comillas no deberían tener espacios, pero por las dudas).
        var fin = texto.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return fin > 0 ? texto[..(fin + 4)] : texto;
    }

    /// <summary>
    /// True si el servicio es el de esta copia de la app: corre la copia protegida de Archivos de programa y
    /// la carpeta de origen anotada en el registro es la carpeta de esta app.
    /// </summary>
    public static bool EsDeEstaCopia(string? rutaRegistrada, string? carpetaDeOrigen, string ejecutableProtegido, string carpetaDeLaApp) =>
        EsElMismoEjecutable(rutaRegistrada, ejecutableProtegido) && MismaCarpeta(carpetaDeOrigen, carpetaDeLaApp);

    /// <summary>Compara dos carpetas sin distinguir mayúsculas ni la barra final.</summary>
    public static bool MismaCarpeta(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        try
        {
            return string.Equals(PathUtil.Normalize(a), PathUtil.Normalize(b), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>True si el servicio registrado corre exactamente este ejecutable (sin distinguir mayúsculas).</summary>
    public static bool EsElMismoEjecutable(string? rutaRegistrada, string ejecutable)
    {
        var registrado = LeerEjecutable(rutaRegistrada);
        if (registrado is null) return false;
        try
        {
            return string.Equals(Path.GetFullPath(registrado), Path.GetFullPath(ejecutable), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}
