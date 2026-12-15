using System.Security.Cryptography;
using System.Text;

namespace LiberadorOneDrive.Core;

/// <summary>
/// Copia los binarios del servicio desde la carpeta de la app a la carpeta protegida (Archivos de programa)
/// y comprueba con SHA-256 que quedaron iguales. La usa la app elevada al instalar y al actualizar el servicio.
/// </summary>
public static class CopiaDelServicio
{
    /// <summary>
    /// Copia todos los archivos de <paramref name="origen"/> a <paramref name="destino"/>. Primero copia a una carpeta
    /// temporal al lado del destino (dentro de la misma carpeta protegida) y comprueba su huella; solo si coincide
    /// reemplaza el destino (así no quedan archivos viejos). Si algo falla, la copia temporal se borra y el destino
    /// queda como estaba. Si se indica <paramref name="huellaEsperada"/> (la que se grabó en la app al compilar), esa
    /// es la referencia; si no, la del origen. Devuelve cuántos archivos copió.
    /// </summary>
    public static int Copiar(string origen, string destino, string? huellaEsperada = null)
    {
        if (!Directory.Exists(origen))
            throw new DirectoryNotFoundException($"No se encontró la carpeta del servicio: {origen}");
        destino = PathUtil.Normalize(destino);
        if (Enlaces.TieneEnlace(origen) || Enlaces.TieneEnlace(destino))
            throw new IOException("La carpeta del servicio es un enlace o está dentro de uno: no se copia.");

        var archivos = ArchivosDe(origen);
        if (archivos.Count == 0) throw new FileNotFoundException($"La carpeta del servicio está vacía: {origen}");
        var referencia = huellaEsperada ?? Huella(origen);
        if (!string.Equals(Huella(origen), referencia, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Los archivos del servicio que están junto a la app no son los de esta versión " +
                                  "(no coincide su SHA-256): no se instalan. Vuelve a descargar la app.");

        var nueva = destino + ".nuevo";
        var vieja = destino + ".viejo";
        BorrarSiExiste(nueva);
        BorrarSiExiste(vieja);
        try
        {
            Directory.CreateDirectory(nueva);
            foreach (var archivo in archivos)
            {
                var copia = Path.Combine(nueva, Path.GetRelativePath(origen, archivo));
                Directory.CreateDirectory(Path.GetDirectoryName(copia)!);
                File.Copy(archivo, copia, overwrite: false);
            }
            // Se compara la copia con la referencia (no con el origen, que alguien pudo cambiar mientras tanto).
            if (!string.Equals(Huella(nueva), referencia, StringComparison.OrdinalIgnoreCase))
                throw new IOException("La copia del servicio no coincide con la huella esperada (SHA-256): no se instala.");

            if (Directory.Exists(destino)) Directory.Move(destino, vieja);
            try
            {
                Directory.Move(nueva, destino);
            }
            catch
            {
                if (Directory.Exists(vieja) && !Directory.Exists(destino)) Directory.Move(vieja, destino); // vuelve la anterior
                throw;
            }
        }
        catch
        {
            BorrarSiExiste(nueva);
            throw;
        }
        try
        {
            BorrarSiExiste(vieja);
        }
        catch (Exception ex)
        {
            // El reemplazo ya salió bien: que quede la carpeta vieja no impide seguir (se borra la próxima vez).
            Log.Warn($"No se pudo borrar {vieja}: {ex.Message}");
        }
        return archivos.Count;
    }

    private static void BorrarSiExiste(string carpeta)
    {
        if (!Directory.Exists(carpeta)) return;
        if (Enlaces.EsEnlace(carpeta)) Directory.Delete(carpeta); // solo el enlace
        else Directory.Delete(carpeta, recursive: true);
    }

    private static List<string> ArchivosDe(string carpeta) =>
        Directory.EnumerateFiles(carpeta, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
            .Where(a => !Enlaces.EsEnlace(a))
            .ToList();

    /// <summary>
    /// Huella de una carpeta: SHA-256 (en hexadecimal, minúsculas) del texto «ruta relativa en minúsculas con /»,
    /// un tabulador, el SHA-256 del archivo y un salto de línea (\n), por cada archivo, ordenados por ruta.
    /// publish.ps1 calcula la misma y la graba en la app (HuellaDelServicio).
    /// </summary>
    public static string Huella(string carpeta)
    {
        var lineas = ArchivosDe(carpeta)
            .Select(a => (Ruta: Path.GetRelativePath(carpeta, a).Replace('\\', '/').ToLowerInvariant(), Archivo: a))
            .OrderBy(x => x.Ruta, StringComparer.Ordinal)
            .Select(x => $"{x.Ruta}\t{Convert.ToHexStringLower(Sha256(x.Archivo))}\n");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(lineas))));
    }

    /// <summary>True si los dos archivos tienen el mismo SHA-256.</summary>
    public static bool MismoContenido(string a, string b) =>
        File.Exists(a) && File.Exists(b) && Sha256(a).AsSpan().SequenceEqual(Sha256(b));

    private static byte[] Sha256(string ruta)
    {
        using var flujo = File.OpenRead(ruta);
        return SHA256.HashData(flujo);
    }

    /// <summary>Borra la copia del servicio y las carpetas que quedan vacías. Reintenta unos segundos si sigue en uso.</summary>
    public static void Borrar(string carpeta)
    {
        if (!Directory.Exists(carpeta)) return;
        if (Enlaces.TieneEnlace(carpeta)) throw new IOException($"{carpeta} es un enlace: no se borra.");
        for (var intento = 0; ; intento++)
        {
            try
            {
                Directory.Delete(carpeta, recursive: true);
                break;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && intento < 20)
            {
                Thread.Sleep(500); // el proceso del servicio tarda un momento en terminar
            }
        }
        var padre = Path.GetDirectoryName(carpeta);
        if (padre is not null && Directory.Exists(padre) && !Directory.EnumerateFileSystemEntries(padre).Any())
            Directory.Delete(padre);
    }
}
