namespace LiberadorOneDrive.Core;

public sealed class MoveResult
{
    public int Moved { get; set; }
    public long Bytes { get; set; }
    public int Pending { get; set; }
    public int Skipped { get; set; }
    public int Errors { get; set; }
    /// <summary>De los errores, los que fueron «acceso denegado» (hay que mirar los permisos del archivo).</summary>
    public int SinPermiso { get; set; }
    /// <summary>Archivos que siguen solo en la nube (OneDrive aún no los ha descargado).</summary>
    public int WaitingDownload { get; set; }

    public override string ToString() =>
        $"{Moved} movidos ({PathUtil.FormatBytes(Bytes)}), {WaitingDownload} esperando descarga de OneDrive, " +
        $"{Pending} pendientes por antigüedad, {Skipped} omitidos, {Errors} errores" +
        (SinPermiso > 0 ? $" ({SinPermiso} sin permiso)" : "");
}

public sealed record SourceScan(string Label, string Path, bool Exists, int Files, long Bytes, int CloudOnly);

/// <summary>Lógica que mueve los archivos de OneDrive al destino local.</summary>
public static class FileMover
{
    // Atributos de los marcadores de posición de OneDrive ("solo en línea").
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;
    private const FileAttributes RecallOnOpen = (FileAttributes)0x00040000;
    // "Mantener siempre en este dispositivo" (+P) y "Liberar espacio" (+U), igual que attrib.exe.
    private const FileAttributes Pinned = (FileAttributes)0x00080000;
    private const FileAttributes Unpinned = (FileAttributes)0x00100000;

    private static readonly HashSet<string> IgnoredNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "desktop.ini", "thumbs.db", ".ds_store",
    };

    private static readonly HashSet<string> IgnoredExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".tmp", ".partial", ".crdownload", ".part",
    };

    private static readonly SemaphoreSlim RunLock = new(1, 1);

    public static IEnumerable<(string Label, string Source, string Destination)> Jobs(Settings s)
    {
        if (s.MoveVideos) yield return ("vídeos", s.VideosSource, s.VideosDestination);
        if (s.MoveImages) yield return ("imágenes", s.ImagesSource, s.ImagesDestination);
    }

    /// <summary>Cuenta lo que hay en cada origen sin mover nada.</summary>
    public static List<SourceScan> Scan(Settings s)
    {
        var list = new List<SourceScan>();
        foreach (var (label, source, _) in Jobs(s))
        {
            if (!Directory.Exists(source))
            {
                list.Add(new SourceScan(label, source, false, 0, 0, 0));
                continue;
            }
            int files = 0, cloud = 0;
            long bytes = 0;
            foreach (var f in EnumerateCandidates(source, s.IncludeSubfolders))
            {
                files++;
                bytes += f.Length;
                if (IsCloudOnly(f)) cloud++;
            }
            list.Add(new SourceScan(label, source, true, files, bytes, cloud));
        }
        return list;
    }

    /// <summary>Ejecuta un ciclo completo de movimiento. Es seguro llamarlo desde varios hilos (se serializa).</summary>
    public static MoveResult Run(Settings s, CancellationToken ct = default)
    {
        var result = new MoveResult();
        var errors = s.Validate();
        if (errors.Count > 0)
        {
            foreach (var e in errors) Log.Error("Configuración no válida: " + e);
            result.Errors = errors.Count;
            return result;
        }

        if (!RunLock.Wait(0))
        {
            Log.Warn("Ya hay un movimiento en curso; se omite esta ejecución.");
            return result;
        }

        try
        {
            Log.Info("Inicio del ciclo de movimiento.");
            foreach (var (label, source, destination) in Jobs(s))
            {
                ct.ThrowIfCancellationRequested();
                if (s.KeepSourcesDownloaded) KeepDownloaded(source, s.IncludeSubfolders);
                ProcessFolder(s, label, source, destination, result, ct);
            }
            if (result.WaitingDownload > 0)
            {
                Log.Info(s.KeepSourcesDownloaded
                    ? $"{result.WaitingDownload} archivo(s) siguen solo en la nube; OneDrive los está descargando y se moverán en un próximo ciclo (OneDrive debe estar abierto)."
                    : $"{result.WaitingDownload} archivo(s) están solo en la nube y no se moverán. Activa «Mantener los archivos descargados» en Opciones.");
            }
            Log.Info("Fin del ciclo: " + result);
        }
        catch (OperationCanceledException)
        {
            Log.Warn("Ciclo cancelado: " + result);
        }
        finally
        {
            RunLock.Release();
        }
        return result;
    }

    private static void ProcessFolder(Settings s, string label, string source, string destRoot, MoveResult result, CancellationToken ct)
    {
        if (!Directory.Exists(source))
        {
            Log.Warn($"La carpeta de {label} no existe: {source}");
            return;
        }

        // No sigue enlaces simbólicos ni junctions y nunca toca carpetas del sistema, aunque alguien haya
        // cambiado la configuración o las carpetas.
        if (!RutaSegura(source, label) || !RutaSegura(destRoot, label))
        {
            result.Errors++;
            return;
        }

        try
        {
            Directory.CreateDirectory(destRoot);
        }
        catch (Exception ex)
        {
            Log.Error($"No se pudo crear la carpeta de destino {destRoot}: {ex.Message}");
            result.Errors++;
            return;
        }

        var minAge = TimeSpan.FromMinutes(Math.Max(0, s.MinFileAgeMinutes));
        var now = DateTime.UtcNow;

        // Se materializa la lista para no enumerar mientras se mueven archivos.
        var files = EnumerateCandidates(source, s.IncludeSubfolders).ToList();
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                file.Refresh();
                if (!file.Exists) continue;

                // Los archivos "solo en línea" no se tocan: OneDrive debe descargarlos primero
                // (lo hace en tu sesión gracias a "Mantener siempre en este dispositivo").
                if (IsCloudOnly(file))
                {
                    result.WaitingDownload++;
                    continue;
                }

                var newest = file.LastWriteTimeUtc > file.CreationTimeUtc ? file.LastWriteTimeUtc : file.CreationTimeUtc;
                if (now - newest < minAge)
                {
                    result.Pending++;
                    continue;
                }

                var targetDir = destRoot;
                if (s.IncludeSubfolders)
                {
                    var rel = Path.GetRelativePath(source, file.DirectoryName!);
                    if (rel != ".") targetDir = Path.Combine(targetDir, rel);
                }
                if (s.OrganizeByMonth)
                    targetDir = Path.Combine(targetDir, file.LastWriteTime.ToString("yyyy-MM"));

                if (file.LinkTarget is not null || Enlaces.TieneEnlace(file.DirectoryName!))
                {
                    result.Skipped++;
                    Log.Warn($"Se omite {file.FullName}: es un enlace o está dentro de uno.");
                    continue;
                }
                if (!RutaSegura(targetDir, label))
                {
                    result.Errors++;
                    continue;
                }
                Directory.CreateDirectory(targetDir);
                if (Enlaces.TieneEnlace(targetDir))
                {
                    result.Errors++;
                    Log.Error($"No se mueve {file.Name}: la carpeta de destino {targetDir} es un enlace o está dentro de uno.");
                    continue;
                }
                var target = Path.Combine(targetDir, file.Name);

                var overwrite = false;
                if (File.Exists(target))
                {
                    switch (s.Conflict)
                    {
                        case ConflictPolicy.Omitir:
                            result.Skipped++;
                            continue;
                        case ConflictPolicy.Sobrescribir:
                            overwrite = true;
                            break;
                        default:
                            target = UniqueName(target);
                            break;
                    }
                }

                var size = file.Length;
                MoveOne(file, target, overwrite);
                result.Moved++;
                result.Bytes += size;
                Log.Info($"Movido ({label}): {file.Name} → {target} [{PathUtil.FormatBytes(size)}]");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                result.Errors++;
                if (ex is UnauthorizedAccessException) result.SinPermiso++;
                Log.Error($"No se pudo mover {file.FullName}: {ex.Message}");
            }
        }

        if (s.DeleteEmptyFolders && s.IncludeSubfolders)
            DeleteEmptySubfolders(source);
    }

    /// <summary>False (y lo anota en el registro) si la ruta está en una carpeta del sistema o pasa por un enlace.</summary>
    private static bool RutaSegura(string ruta, string label)
    {
        if (!RutasProtegidas.FormaValida(ruta))
        {
            Log.Error($"Se omiten los {label}: {ruta} no es una ruta local (X:\\...).");
            return false;
        }
        if (RutasProtegidas.EsProtegida(ruta))
        {
            Log.Error($"Se omiten los {label}: {ruta} está dentro de una carpeta del sistema.");
            return false;
        }
        if (Enlaces.TieneEnlace(ruta))
        {
            Log.Error($"Se omiten los {label}: {ruta} es un enlace simbólico o un junction, o está dentro de uno.");
            return false;
        }
        return true;
    }

    /// <summary>Comparación por unidad (alcanza para rutas «X:\...», que es lo único que se acepta).</summary>
    internal static bool MismoVolumen(string a, string b) =>
        string.Equals(Path.GetPathRoot(a), Path.GetPathRoot(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>Solo para pruebas: se llama justo antes de borrar el original, para simular que desaparece.</summary>
    internal static Action<string>? AntesDeBorrarElOriginal;

    internal static void MoveOne(FileInfo file, string target, bool overwrite)
    {
        // Entre volúmenes, File.Move copia directo al nombre final: si el proceso se corta (la tarea puede
        // terminarla Windows) queda un archivo incompleto con ese nombre. Por eso ahí se copia siempre por .partial.
        if (MismoVolumen(file.FullName, target))
        {
            try
            {
                // Mismo volumen: es un simple renombrado (instantáneo). OneDrive descarga
                // primero el contenido si el archivo estaba solo en la nube.
                File.Move(file.FullName, target, overwrite);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (File.Exists(target) && !overwrite) throw; // conflicto real, no reintentar
                Log.Warn($"Movimiento directo fallido para {file.Name} ({ex.Message}); se intenta copiar y borrar.");
            }
        }

        // Copiar (fuerza la descarga), verificar y borrar el original. Un .partial viejo de un ciclo cortado se pisa
        // (overwrite) y los .partial se ignoran como origen, así que no molesta al ciclo siguiente.
        var partial = target + ".partial";
        try
        {
            File.Copy(file.FullName, partial, overwrite: true);
            var copied = new FileInfo(partial).Length;
            if (copied != file.Length)
                throw new IOException($"La copia está incompleta ({copied} de {file.Length} bytes).");
            File.Move(partial, target, overwrite);
        }
        catch
        {
            TryDelete(partial);
            throw;
        }

        // El atributo «solo lectura» se copia con el archivo y impide borrarlo: se saca del original para borrarlo
        // y, si el borrado falla igual, se restaura y se deshace la copia (sin perder nunca el original).
        var atributos = file.Attributes;
        try
        {
            AntesDeBorrarElOriginal?.Invoke(file.FullName);
            if ((atributos & FileAttributes.ReadOnly) != 0) File.SetAttributes(file.FullName, atributos & ~FileAttributes.ReadOnly);
            File.Delete(file.FullName);
        }
        catch
        {
            // La copia se deshace solo si se confirma que el original sigue ahí. Si ya no existe (o hay duda), la copia
            // es la única que queda: se conserva.
            if (File.Exists(file.FullName))
            {
                try { File.SetAttributes(file.FullName, atributos); } catch { /* ignorado */ }
                TryDelete(target);
                throw;
            }
            Log.Warn($"El original de {file.Name} ya no estaba al borrarlo; se conserva la copia en el destino.");
        }
    }

    private static IEnumerable<FileInfo> EnumerateCandidates(string source, bool recurse)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = recurse,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        };
        return new DirectoryInfo(source).EnumerateFiles("*", options)
            .Where(f => !IgnoredNames.Contains(f.Name)
                        && !IgnoredExtensions.Contains(f.Extension)
                        && !f.Name.StartsWith("~$", StringComparison.Ordinal));
    }

    /// <summary>
    /// Marca la carpeta (y su contenido) como "Mantener siempre en este dispositivo" para que
    /// OneDrive descargue los archivos. Devuelve cuántos elementos se marcaron.
    /// </summary>
    public static int KeepDownloaded(string folder, bool recurse)
    {
        if (!Directory.Exists(folder)) return 0;
        var changed = 0;
        try
        {
            if (Pin(new DirectoryInfo(folder))) changed++;
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = recurse,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.System,
            };
            foreach (var item in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options))
                if (Pin(item)) changed++;
            if (changed > 0)
                Log.Info($"Marcados {changed} elemento(s) como «Mantener siempre en este dispositivo» en {folder}.");
        }
        catch (Exception ex)
        {
            Log.Warn($"No se pudo pedir a OneDrive que descargue {folder}: {ex.Message}");
        }
        return changed;
    }

    private static bool Pin(FileSystemInfo item)
    {
        try
        {
            if (item.LinkTarget is not null) return false; // no se siguen enlaces
            var attrs = item.Attributes;
            if ((attrs & Pinned) != 0 && (attrs & Unpinned) == 0) return false;
            item.Attributes = (attrs | Pinned) & ~Unpinned;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsCloudOnly(FileInfo f)
    {
        try
        {
            return (f.Attributes & (RecallOnDataAccess | RecallOnOpen | FileAttributes.Offline)) != 0;
        }
        catch
        {
            return false;
        }
    }

    private static string UniqueName(string path)
    {
        var dir = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var i = 1; ; i++)
        {
            var candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
    }

    private static void DeleteEmptySubfolders(string root)
    {
        try
        {
            var dirs = Directory.EnumerateDirectories(root, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                .OrderByDescending(d => d.Length);
            foreach (var dir in dirs)
            {
                try
                {
                    if (Enlaces.EsEnlace(dir)) continue;
                    if (!Directory.EnumerateFileSystemEntries(dir).Any())
                        Directory.Delete(dir);
                }
                catch
                {
                    // Puede contener archivos ocultos o estar en uso; se ignora.
                }
            }
        }
        catch
        {
            // Ignorado.
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
            File.Delete(path);
        }
        catch { /* ignorado */ }
    }
}
