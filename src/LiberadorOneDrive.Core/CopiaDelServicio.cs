using System.Security.Cryptography;

namespace LiberadorOneDrive.Core;

/// <summary>
/// Copia los binarios del servicio desde la carpeta de la app a la carpeta protegida (Archivos de programa)
/// y comprueba con SHA-256 que quedaron iguales. La usa la app elevada al instalar y al actualizar el servicio.
/// </summary>
public static class CopiaDelServicio
{
    /// <summary>Copia todos los archivos de <paramref name="origen"/> a <paramref name="destino"/>. Devuelve cuántos copió.</summary>
    public static int Copiar(string origen, string destino)
    {
        if (!Directory.Exists(origen))
            throw new DirectoryNotFoundException($"No se encontró la carpeta del servicio: {origen}");
        if (Enlaces.TieneEnlace(origen) || Enlaces.TieneEnlace(destino))
            throw new IOException("La carpeta del servicio es un enlace o está dentro de uno: no se copia.");

        var archivos = Directory.EnumerateFiles(origen, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
            .Where(a => !Enlaces.EsEnlace(a))
            .ToList();
        if (archivos.Count == 0) throw new FileNotFoundException($"La carpeta del servicio está vacía: {origen}");

        Directory.CreateDirectory(destino);
        foreach (var archivo in archivos)
        {
            var relativo = Path.GetRelativePath(origen, archivo);
            var copia = Path.Combine(destino, relativo);
            Directory.CreateDirectory(Path.GetDirectoryName(copia)!);
            if (Enlaces.EsEnlace(copia)) File.Delete(copia); // se borra el enlace, nunca su destino
            File.Copy(archivo, copia, overwrite: true);
            if (!MismoContenido(archivo, copia))
                throw new IOException($"La copia de {relativo} no coincide con el original (SHA-256).");
        }
        return archivos.Count;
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
