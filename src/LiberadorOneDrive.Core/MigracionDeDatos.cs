using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace LiberadorOneDrive.Core;

public enum ResultadoDeCopia { NadaQueCopiar, Copiada, ConfiguracionInvalida, YaExiste, RequiereConfirmacion }

/// <summary>
/// Copia la configuración y los totales de la v1.0.0/1.1.0 (C:\ProgramData\LiberadorOneDrive) a la carpeta del
/// usuario. Solo copia: no borra ni mueve nada de la carpeta anterior.
/// </summary>
public static class MigracionDeDatos
{
    /// <summary>
    /// Si en <paramref name="nueva"/> todavía no hay configuración y en <paramref name="anterior"/> sí, la copia.
    /// La configuración de la v1.0.0 podía modificarla cualquier usuario: solo se copia si es válida (rutas «X:\...»,
    /// fuera de carpetas del sistema, sin enlaces). Si el dueño de la carpeta anterior no es SYSTEM ni
    /// Administradores devuelve <see cref="ResultadoDeCopia.RequiereConfirmacion"/> y no lee nada, salvo que
    /// <paramref name="confirmado"/> sea true (la persona vio las rutas y aceptó). Los totales se copian aparte:
    /// ver <see cref="CopiarTotales"/>.
    /// </summary>
    public static ResultadoDeCopia Copiar(string anterior, string nueva, bool confirmado = false)
    {
        var settingsAnterior = Path.Combine(anterior, "settings.json");
        if (!File.Exists(settingsAnterior) || Enlaces.TieneEnlace(anterior)) return ResultadoDeCopia.NadaQueCopiar;
        var settingsNueva = Path.Combine(nueva, "settings.json");
        if (!confirmado && !DuenoDeConfianza(anterior) && !(File.Exists(settingsNueva) && TieneLatido(nueva, anteDuda: false)))
            return ResultadoDeCopia.RequiereConfirmacion;

        Directory.CreateDirectory(nueva);
        CopiarTotales(anterior, nueva);
        if (File.Exists(settingsNueva)) return ResultadoDeCopia.YaExiste;

        Settings? configuracion;
        try
        {
            configuracion = JsonSerializer.Deserialize<Settings>(File.ReadAllText(settingsAnterior, Encoding.UTF8), SettingsStore.JsonOptions);
        }
        catch (JsonException)
        {
            configuracion = null;
        }
        if (configuracion is null || configuracion.Validate().Count > 0) return ResultadoDeCopia.ConfiguracionInvalida;

        // Se escribe por .tmp: si algo se corta, nunca queda un settings.json a medias.
        var tmp = settingsNueva + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(configuracion, SettingsStore.JsonOptions), new UTF8Encoding(false));
        File.Move(tmp, settingsNueva, overwrite: false);
        return ResultadoDeCopia.Copiada;
    }

    /// <summary>Las carpetas de origen y destino de la configuración anterior, para mostrarlas antes de copiarla (solo lectura; null si no se puede leer).</summary>
    public static string? ResumenDeCarpetas(string anterior)
    {
        try
        {
            var c = JsonSerializer.Deserialize<Settings>(File.ReadAllText(Path.Combine(anterior, "settings.json"), Encoding.UTF8), SettingsStore.JsonOptions);
            return c is null ? null : $"Origen de vídeos: {c.VideosSource}\nOrigen de imágenes: {c.ImagesSource}\nDestino: {c.Destination}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>True si el dueño de la carpeta es SYSTEM o el grupo Administradores.</summary>
    public static bool DuenoDeConfianza(string carpeta)
    {
        try
        {
            var dueno = new DirectoryInfo(carpeta).GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier));
            return dueno is not null && (dueno.Equals(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null)) ||
                                         dueno.Equals(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null)));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Copia los totales del servicio anterior. Sobrescribe una copia hecha antes (que todavía no pasó por la tarea),
    /// pero no un status.json que la tarea ya escribió (tiene latido). Devuelve false si no se pudo leer o escribir:
    /// se reintenta la próxima vez que se abre la app.
    /// </summary>
    public static bool CopiarTotales(string anterior, string nueva)
    {
        var origen = Path.Combine(anterior, "status.json");
        var destino = Path.Combine(nueva, "status.json");
        if (!File.Exists(origen)) return true;
        // Si el status.json de la tarea existe pero no se puede leer ahora, no se lo pisa: se reintenta al abrir la app.
        if (File.Exists(destino) && TieneLatido(nueva, anteDuda: true)) return true;
        try
        {
            using var fs = new FileStream(origen, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var estado = JsonSerializer.Deserialize<ServiceStatus>(fs, SettingsStore.JsonOptions);
            if (estado is null) return false;
            // Solo los totales y el último ciclo: lo demás (próximo ciclo, latido) era del servicio viejo.
            estado.NextRunUtc = null;
            estado.HeartbeatUtc = null;
            File.WriteAllText(destino, JsonSerializer.Serialize(estado, SettingsStore.JsonOptions), new UTF8Encoding(false));
            return true;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Warn("No se pudieron copiar los totales anteriores (se reintenta al abrir la app): " + ex.Message);
            return false;
        }
    }

    /// <summary>True si el status.json lo escribió la tarea (tiene latido). <paramref name="anteDuda"/> es lo que devuelve si no se puede leer por un error de acceso.</summary>
    private static bool TieneLatido(string carpeta, bool anteDuda)
    {
        try
        {
            using var fs = new FileStream(Path.Combine(carpeta, "status.json"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize<ServiceStatus>(fs, SettingsStore.JsonOptions)?.HeartbeatUtc is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return anteDuda;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
