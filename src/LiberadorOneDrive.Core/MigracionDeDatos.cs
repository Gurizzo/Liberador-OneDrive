using System.Text;
using System.Text.Json;

namespace LiberadorOneDrive.Core;

public enum ResultadoDeCopia { NadaQueCopiar, Copiada, ConfiguracionInvalida, YaExiste }

/// <summary>
/// Copia la configuración y los totales de la v1.0.0/1.1.0 (C:\ProgramData\LiberadorOneDrive) a la carpeta del
/// usuario. Solo copia, nunca borra ni mueve: lo viejo se quita después, recién cuando la copia ya está.
/// </summary>
public static class MigracionDeDatos
{
    /// <summary>
    /// Si en <paramref name="nueva"/> todavía no hay configuración y en <paramref name="anterior"/> sí, la copia.
    /// La configuración de la v1.0.0 podía modificarla cualquier usuario: solo se copia si es válida (rutas «X:\...»,
    /// fuera de carpetas del sistema, sin enlaces). Los totales (status.json) se copian siempre que se pueda leer.
    /// </summary>
    public static ResultadoDeCopia Copiar(string anterior, string nueva)
    {
        var settingsNueva = Path.Combine(nueva, "settings.json");
        if (File.Exists(settingsNueva)) return ResultadoDeCopia.YaExiste;
        var settingsAnterior = Path.Combine(anterior, "settings.json");
        if (!File.Exists(settingsAnterior) || Enlaces.TieneEnlace(anterior)) return ResultadoDeCopia.NadaQueCopiar;

        Directory.CreateDirectory(nueva);
        CopiarTotales(anterior, nueva);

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

    private static void CopiarTotales(string anterior, string nueva)
    {
        var origen = Path.Combine(anterior, "status.json");
        var destino = Path.Combine(nueva, "status.json");
        if (!File.Exists(origen) || File.Exists(destino)) return;
        try
        {
            using var fs = new FileStream(origen, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var estado = JsonSerializer.Deserialize<ServiceStatus>(fs, SettingsStore.JsonOptions);
            if (estado is null) return;
            // Solo los totales y el último ciclo: lo demás (próximo ciclo, latido) era del servicio viejo.
            estado.NextRunUtc = null;
            estado.HeartbeatUtc = null;
            File.WriteAllText(destino, JsonSerializer.Serialize(estado, SettingsStore.JsonOptions), new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Warn("No se pudieron copiar los totales anteriores: " + ex.Message);
        }
    }
}
