using System.Text.Json;
using System.Text.RegularExpressions;

namespace LiberadorOneDrive.Core;

/// <summary>Versión nueva publicada en GitHub: su etiqueta (por ejemplo "v1.1.0") y la página del Release.</summary>
public sealed record AvisoDeVersion(string Etiqueta, string Pagina)
{
    /// <summary>Enlace directo al archivo que corresponde: el instalador si la app se instaló con él, si no el zip portable.</summary>
    public string Descarga(bool instalada) => Actualizaciones.EnlaceDeDescarga(Etiqueta, instalada);
}

/// <summary>Lo único que se recuerda del aviso de versión nueva. Se guarda por usuario de Windows.</summary>
public sealed class EstadoActualizaciones
{
    public DateOnly? UltimaConsulta { get; set; }
    /// <summary>Etiqueta de la versión a la que se le dijo «Ahora no».</summary>
    public string? VersionDescartada { get; set; }
}

/// <summary>
/// Aviso de versión nueva: consulta el último Release público de GitHub, como mucho una vez por día.
/// No manda datos, no descarga ni instala nada y, si algo falla, se queda callado.
/// Solo lo usa la ventana: el servicio de Windows no consulta nada.
/// </summary>
public static class Actualizaciones
{
    public const string UrlUltimaVersion = "https://api.github.com/repos/Gurizzo/Liberador-OneDrive/releases/latest";
    private const string PrefijoDePagina = "https://github.com/Gurizzo/Liberador-OneDrive/releases/tag/";
    private const string PrefijoDeDescarga = "https://github.com/Gurizzo/Liberador-OneDrive/releases/download/";

    /// <summary>Marcador que deja el instalador junto a la app. La versión portable (zip) no lo tiene.</summary>
    public const string MarcadorDeInstalacion = "instalado.txt";

    /// <summary>La respuesta real pesa unos pocos KB: algo más grande que esto se descarta.</summary>
    public const int TamanioMaximoBytes = 256 * 1024;
    private static readonly TimeSpan EsperaMaxima = TimeSpan.FromSeconds(5);

    // Para armar el enlace directo al archivo, la etiqueta tiene que ser exactamente vX.Y.Z (así se publican).
    private static readonly Regex EtiquetaDeArchivo = new(@"\Av[0-9]{1,9}\.[0-9]{1,9}\.[0-9]{1,9}\z");

    // Solo números separados por puntos: "demo" no es una versión y "v1.1.0-beta" es una versión previa.
    private static readonly Regex FormatoDeVersion = new(@"\A[vV]?([0-9]{1,9}(?:\.[0-9]{1,9}){1,3})\z");

    /// <summary>Convierte "v1.10" en 1.10.0.0. Null si la etiqueta no es de una versión final.</summary>
    public static Version? LeerVersion(string? etiqueta)
    {
        var coincidencia = FormatoDeVersion.Match(etiqueta ?? "");
        return coincidencia.Success ? Completar(Version.Parse(coincidencia.Groups[1].Value)) : null;
    }

    /// <summary>Para <see cref="Version"/>, 1.2 es menor que 1.2.0: se completan con ceros las partes que faltan.</summary>
    private static Version Completar(Version version) =>
        new(version.Major, version.Minor, Math.Max(version.Build, 0), Math.Max(version.Revision, 0));

    /// <summary>
    /// Lee la respuesta de la API. Null si no es un Release final con etiqueta de versión.
    /// El enlace se arma con la etiqueta ya validada, sin usar el que viene en la respuesta:
    /// así solo puede ser un Release de este repo.
    /// </summary>
    public static AvisoDeVersion? LeerRespuesta(string? json)
    {
        if (json is null) return null;
        try
        {
            using var documento = JsonDocument.Parse(json);
            var raiz = documento.RootElement;
            if (raiz.ValueKind != JsonValueKind.Object) return null;
            if (!EsFalso(raiz, "draft") || !EsFalso(raiz, "prerelease")) return null;
            if (!raiz.TryGetProperty("tag_name", out var campo) || campo.ValueKind != JsonValueKind.String) return null;
            var etiqueta = campo.GetString();
            return LeerVersion(etiqueta) is null ? null : new AvisoDeVersion(etiqueta!, PrefijoDePagina + etiqueta);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Enlace al archivo del Release: «LiberadorOneDrive-vX.Y.Z-setup.exe» para la app instalada y
    /// «LiberadorOneDrive-vX.Y.Z-win-x64.zip» para la portable. Se arma con el prefijo fijo y la etiqueta
    /// validada. Si la etiqueta es de una versión final pero no tiene la forma exacta vX.Y.Z, devuelve la
    /// página del Release. Si no es de una versión final, lanza ArgumentException.
    /// </summary>
    public static string EnlaceDeDescarga(string etiqueta, bool instalada)
    {
        if (LeerVersion(etiqueta) is null)
            throw new ArgumentException("La etiqueta no es de una versión final.", nameof(etiqueta));
        if (!EtiquetaDeArchivo.IsMatch(etiqueta)) return PrefijoDePagina + etiqueta;
        var archivo = instalada ? $"LiberadorOneDrive-{etiqueta}-setup.exe" : $"LiberadorOneDrive-{etiqueta}-win-x64.zip";
        return PrefijoDeDescarga + etiqueta + "/" + archivo;
    }

    /// <summary>True si en la carpeta de la app está el marcador que deja el instalador.</summary>
    public static bool EsInstalada(string carpetaDeLaApp) =>
        File.Exists(Path.Combine(carpetaDeLaApp, MarcadorDeInstalacion));

    private static bool EsFalso(JsonElement raiz, string nombre) =>
        raiz.TryGetProperty(nombre, out var campo) && campo.ValueKind == JsonValueKind.False;

    /// <summary>Se avisa si la publicada es mayor que la instalada y no se le dijo «Ahora no» a esa misma versión.</summary>
    public static bool HayQueAvisar(string publicada, Version instalada, string? descartada) =>
        LeerVersion(publicada) is { } nueva && nueva > Completar(instalada) && nueva != LeerVersion(descartada);

    /// <summary>
    /// Devuelve el aviso a mostrar, o null si hoy ya se consultó, no hay nada nuevo o algo falló. Nunca lanza.
    /// </summary>
    public static async Task<AvisoDeVersion?> BuscarAsync(
        Version instalada, DateOnly hoy, string archivoEstado, Func<Task<string?>> consultar)
    {
        try
        {
            var estado = CargarEstado(archivoEstado);
            if (estado.UltimaConsulta == hoy) return null;

            // La fecha se anota antes de consultar: si no se puede guardar, no se consulta,
            // y así nunca hay más de una consulta por día.
            estado.UltimaConsulta = hoy;
            GuardarEstado(estado, archivoEstado);

            var aviso = LeerRespuesta(await consultar().ConfigureAwait(false));
            return aviso is not null && HayQueAvisar(aviso.Etiqueta, instalada, estado.VersionDescartada) ? aviso : null;
        }
        catch
        {
            return null; // el aviso es opcional: nunca molesta ni rompe la app
        }
    }

    /// <summary>«Ahora no»: no se vuelve a avisar de esa versión (sí de las siguientes).</summary>
    public static void Descartar(AvisoDeVersion aviso, string archivoEstado)
    {
        try
        {
            var estado = CargarEstado(archivoEstado);
            estado.VersionDescartada = aviso.Etiqueta;
            GuardarEstado(estado, archivoEstado);
        }
        catch
        {
            // Si no se pudo guardar, a lo sumo se vuelve a avisar otro día.
        }
    }

    /// <summary>Pide el último Release, sin claves ni datos. Null si no hay conexión, tarda, falla o pesa demasiado.</summary>
    public static async Task<string?> ConsultarAsync(HttpMessageHandler? manejador = null, TimeSpan? espera = null)
    {
        try
        {
            using var cliente = new HttpClient(manejador ?? new SocketsHttpHandler { UseCookies = false })
            {
                Timeout = espera ?? EsperaMaxima,
                MaxResponseContentBufferSize = TamanioMaximoBytes,
            };
            cliente.DefaultRequestHeaders.Add("Accept", "application/vnd.github+json");
            cliente.DefaultRequestHeaders.Add("User-Agent", "LiberadorOneDrive"); // GitHub lo exige; va sin versión ni datos de la PC
            return await cliente.GetStringAsync(UrlUltimaVersion).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    private static EstadoActualizaciones CargarEstado(string ruta)
    {
        if (!File.Exists(ruta)) return new EstadoActualizaciones();
        try
        {
            return JsonSerializer.Deserialize<EstadoActualizaciones>(File.ReadAllText(ruta)) ?? new EstadoActualizaciones();
        }
        catch (JsonException)
        {
            return new EstadoActualizaciones(); // archivo dañado: se empieza de nuevo
        }
    }

    private static void GuardarEstado(EstadoActualizaciones estado, string ruta)
    {
        var carpeta = Path.GetDirectoryName(ruta)!;
        Directory.CreateDirectory(carpeta);
        // La app corre elevada y la carpeta es del usuario: si alguien la cambió por un junction o un
        // enlace simbólico, escribir ahí podría pisar un archivo ajeno. En ese caso no se escribe nada.
        if (EsEnlace(carpeta) || EsEnlace(ruta))
            throw new IOException("La carpeta del aviso de versión es un enlace: no se escribe.");
        File.WriteAllText(ruta, JsonSerializer.Serialize(estado));
    }

    private static bool EsEnlace(string ruta) =>
        (File.Exists(ruta) || Directory.Exists(ruta)) && File.GetAttributes(ruta).HasFlag(FileAttributes.ReparsePoint);
}
