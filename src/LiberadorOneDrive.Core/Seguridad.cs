using System.Text.RegularExpressions;

namespace LiberadorOneDrive.Core;

/// <summary>
/// Carpetas del sistema donde la app nunca mueve ni escribe archivos, aunque la configuración lo pida:
/// Windows, Archivos de programa y ProgramData. También define qué forma de ruta se acepta.
/// </summary>
public static class RutasProtegidas
{
    // Solo «X:\...»: nada de rutas de red (\\servidor), \\?\, \\.\, ni «:» después de la unidad
    // (flujos alternativos como «carpeta::$INDEX_ALLOCATION»).
    private static readonly Regex Forma = new(@"\A[A-Za-z]:\\[^:*?""<>|\x00-\x1f]*\z", RegexOptions.CultureInvariant);

    /// <summary>True si la ruta tiene la forma «X:\carpeta\...» (unidad local, sin caracteres raros).</summary>
    public static bool FormaValida(string? ruta) => ruta is not null && Forma.IsMatch(ruta);

    public static IReadOnlyList<string> Carpetas()
    {
        var lista = new List<string>();
        void Sumar(string? ruta)
        {
            if (!string.IsNullOrWhiteSpace(ruta) && Path.IsPathFullyQualified(ruta)) lista.Add(PathUtil.Normalize(ruta));
        }
        Sumar(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        Sumar(Environment.GetEnvironmentVariable("windir"));
        Sumar(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        Sumar(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        Sumar(Environment.GetEnvironmentVariable("ProgramW6432"));
        Sumar(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
        return lista.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>True si la ruta es una de las carpetas protegidas o está dentro de alguna.</summary>
    public static bool EsProtegida(string ruta, IEnumerable<string>? protegidas = null) =>
        (protegidas ?? Carpetas()).Any(p => PathUtil.IsSameOrInside(ruta, p));
}

/// <summary>Detecta enlaces simbólicos, junctions y unidades redirigidas, que la app no sigue.</summary>
public static class Enlaces
{
    /// <summary>
    /// True si la ruta no tiene la forma «X:\...», si ella o alguna carpeta por encima es un enlace simbólico o
    /// un junction, o si su ruta real (GetFinalPathNameByHandle) no es la misma (por ejemplo, una unidad hecha
    /// con subst). Los marcadores de OneDrive (archivos «solo en línea») no cuentan: no tienen destino de enlace.
    /// </summary>
    public static bool TieneEnlace(string ruta)
    {
        string? actual;
        try
        {
            if (!RutasProtegidas.FormaValida(ruta)) return true;
            actual = PathUtil.Normalize(ruta);
        }
        catch
        {
            return true; // una ruta que no se puede leer no se usa
        }
        string? existente = null;
        while (!string.IsNullOrEmpty(actual))
        {
            if (EsEnlace(actual)) return true;
            if (existente is null && (Directory.Exists(actual) || File.Exists(actual))) existente = actual;
            actual = Path.GetDirectoryName(actual);
        }
        if (existente is null) return false; // no existe nada todavía (ni la unidad): no hay enlace que seguir

        var real = ManejoSeguro.RutaFinal(existente);
        if (real is null) return true;
        return !string.Equals(PathUtil.Normalize(real), ManejoSeguro.RutaLarga(existente), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True si este archivo o carpeta (sin mirar las de arriba) es un enlace simbólico o un junction.</summary>
    public static bool EsEnlace(string ruta)
    {
        try
        {
            FileSystemInfo info = Directory.Exists(ruta) ? new DirectoryInfo(ruta) : new FileInfo(ruta);
            return info.Exists && info.LinkTarget is not null;
        }
        catch
        {
            return true;
        }
    }
}
