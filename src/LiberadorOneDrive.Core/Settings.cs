using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiberadorOneDrive.Core;

public enum IntervalUnit { Minutos, Horas, Dias }

public enum ConflictPolicy
{
    /// <summary>Guarda el archivo nuevo como "nombre (1).ext".</summary>
    Renombrar,
    /// <summary>Reemplaza el archivo existente en el destino.</summary>
    Sobrescribir,
    /// <summary>Deja el archivo en OneDrive y no hace nada.</summary>
    Omitir
}

public sealed class Settings
{
    // Valores por defecto detectados a partir de la carpeta de OneDrive del usuario.
    public string VideosSource { get; set; } = DefaultPaths.Find(@"Vídeos\Xbox Game DVR", @"Videos\Xbox Game DVR");
    public string ImagesSource { get; set; } = DefaultPaths.Find(@"Imágenes\Xbox Screenshots", @"Pictures\Xbox Screenshots", @"Imagenes\Xbox Screenshots");
    public string Destination { get; set; } = DefaultPaths.Destination();

    public string VideosFolderName { get; set; } = "Videos";
    public string ImagesFolderName { get; set; } = "Imagenes";

    public bool MoveVideos { get; set; } = true;
    public bool MoveImages { get; set; } = true;

    public int IntervalValue { get; set; } = 30;
    public IntervalUnit IntervalUnit { get; set; } = IntervalUnit.Minutos;

    /// <summary>Antigüedad mínima de un archivo antes de moverlo (evita tocar archivos que se están escribiendo/sincronizando).</summary>
    public int MinFileAgeMinutes { get; set; } = 5;

    public ConflictPolicy Conflict { get; set; } = ConflictPolicy.Renombrar;
    public bool IncludeSubfolders { get; set; } = true;
    public bool OrganizeByMonth { get; set; }
    public bool DeleteEmptyFolders { get; set; } = true;

    /// <summary>
    /// Marca las carpetas de origen como "Mantener siempre en este dispositivo" para que OneDrive
    /// descargue los archivos "solo en línea" y el servicio pueda moverlos sin usar tu cuenta.
    /// </summary>
    public bool KeepSourcesDownloaded { get; set; } = true;

    [JsonIgnore]
    public TimeSpan Interval
    {
        get
        {
            var v = Math.Max(1, IntervalValue);
            var span = IntervalUnit switch
            {
                IntervalUnit.Horas => TimeSpan.FromHours(v),
                IntervalUnit.Dias => TimeSpan.FromDays(v),
                _ => TimeSpan.FromMinutes(v),
            };
            return span > TimeSpan.FromDays(365) ? TimeSpan.FromDays(365) : span;
        }
    }

    [JsonIgnore] public string VideosDestination => Path.Combine(Destination, VideosFolderName);
    [JsonIgnore] public string ImagesDestination => Path.Combine(Destination, ImagesFolderName);

    /// <summary>Devuelve la lista de problemas; vacía si la configuración es válida.</summary>
    public List<string> Validate()
    {
        var errors = new List<string>();
        if (!MoveVideos && !MoveImages)
            errors.Add("Activa al menos una carpeta de origen (vídeos o imágenes).");
        if (string.IsNullOrWhiteSpace(Destination) || !Path.IsPathFullyQualified(Destination))
            errors.Add("La carpeta de destino debe ser una ruta completa (por ejemplo E:\\xbox multimedia).");
        else if (!RutasProtegidas.FormaValida(Destination.Trim()))
            errors.Add(FormaNoValida("de destino"));
        else if (RutasProtegidas.EsProtegida(Destination))
            errors.Add("La carpeta de destino no puede estar dentro de Windows, Archivos de programa ni ProgramData.");
        if (IntervalValue < 1)
            errors.Add("El intervalo debe ser al menos 1.");
        if (MinFileAgeMinutes < 0)
            errors.Add("La antigüedad mínima no puede ser negativa.");

        CheckFolderName(VideosFolderName, "vídeos", errors);
        CheckFolderName(ImagesFolderName, "imágenes", errors);

        if (MoveVideos) CheckSource(VideosSource, "vídeos", errors);
        if (MoveImages) CheckSource(ImagesSource, "imágenes", errors);

        if (MoveVideos && MoveImages &&
            string.Equals(VideosFolderName.Trim(), ImagesFolderName.Trim(), StringComparison.OrdinalIgnoreCase))
            errors.Add("Las subcarpetas de vídeos e imágenes deben tener nombres distintos.");

        return errors;
    }

    private void CheckSource(string source, string label, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(source) || !Path.IsPathFullyQualified(source))
        {
            errors.Add($"La carpeta de {label} debe ser una ruta completa.");
            return;
        }
        if (!RutasProtegidas.FormaValida(source.Trim()))
        {
            errors.Add(FormaNoValida($"de {label}"));
            return;
        }
        if (RutasProtegidas.EsProtegida(source))
            errors.Add($"La carpeta de {label} no puede estar dentro de Windows, Archivos de programa ni ProgramData.");
        if (string.IsNullOrWhiteSpace(Destination) || !Path.IsPathFullyQualified(Destination)) return;

        if (PathUtil.IsSameOrInside(Destination, source))
            errors.Add($"El destino no puede estar dentro de la carpeta de {label}.");
        if (PathUtil.IsSameOrInside(source, Destination))
            errors.Add($"La carpeta de {label} no puede estar dentro del destino.");
    }

    private static string FormaNoValida(string cual) =>
        $"La carpeta {cual} tiene que estar en un disco de este equipo, con la forma X:\\carpeta (sin rutas de red ni \\\\?\\, y sin «:» después de la unidad).";

    private static void CheckFolderName(string name, string label, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Trim() is "." or "..")
            errors.Add($"El nombre de la subcarpeta de {label} no es válido.");
    }

    public Settings Clone() =>
        JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(this, SettingsStore.JsonOptions), SettingsStore.JsonOptions)!;
}

internal static class DefaultPaths
{
    private static string OneDriveRoot =>
        Environment.GetEnvironmentVariable("OneDriveConsumer")
        ?? Environment.GetEnvironmentVariable("OneDrive")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OneDrive");

    /// <summary>Primera ruta existente dentro de OneDrive (las carpetas cambian según el idioma de Windows).</summary>
    public static string Find(params string[] relativeCandidates)
    {
        var root = OneDriveRoot;
        return relativeCandidates.Select(r => Path.Combine(root, r)).FirstOrDefault(Directory.Exists)
               ?? Path.Combine(root, relativeCandidates[0]);
    }

    /// <summary>"Xbox multimedia" en la raíz de la misma unidad que OneDrive (mover dentro de una unidad es instantáneo).</summary>
    public static string Destination() =>
        Path.Combine(Path.GetPathRoot(OneDriveRoot) ?? @"C:\", "Xbox multimedia");
}

public static class PathUtil
{
    public static string Normalize(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Trim()));

    /// <summary>true si <paramref name="candidate"/> es igual a <paramref name="parent"/> o está dentro de ella.</summary>
    public static bool IsSameOrInside(string candidate, string parent)
    {
        try
        {
            var c = Normalize(candidate);
            var p = Normalize(parent);
            if (string.Equals(c, p, StringComparison.OrdinalIgnoreCase)) return true;
            return c.StartsWith(p + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var i = 0;
        while (value >= 1024 && i < units.Length - 1) { value /= 1024; i++; }
        return i == 0 ? $"{bytes} B" : $"{value:0.##} {units[i]}";
    }
}
