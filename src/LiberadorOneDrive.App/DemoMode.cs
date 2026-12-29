using System.IO;
using LiberadorOneDrive.Core;

namespace LiberadorOneDrive.App;

/// <summary>
/// Modo demostración ("LiberadorOneDrive.exe --demo [carpeta]"): crea carpetas de ejemplo con
/// archivos ficticios, usa su propia carpeta de datos y simula la tarea programada.
/// No instala nada, no toca OneDrive ni la configuración real.
/// </summary>
public static class DemoMode
{
    public static bool Enabled { get; private set; }
    public static EstadoDeLaTarea Estado { get; set; } = EstadoDeLaTarea.NoInstalada;

    private static readonly string[] Games = ["Neon Drift", "Skyforge Arena", "Pixel Rally", "Starfall Odyssey"];

    /// <summary>Prepara la demo. Devuelve el motivo si no se puede usar la carpeta (no se borra ni escribe nada ajeno), o null.</summary>
    public static string? Start(string? root)
    {
        string? error;
        if (root is null)
        {
            root = CarpetaDeDemo.ElegirPorDefecto(Path.GetTempPath(), out error);
            if (root is null) return error;
        }
        else if ((error = CarpetaDeDemo.Preparar(root)) is not null) return error;
        Enabled = true;

        var oneDrive = Path.Combine(root, "OneDrive");
        var videos = Directory.CreateDirectory(Path.Combine(oneDrive, "Vídeos", "Xbox Game DVR")).FullName;
        var images = Directory.CreateDirectory(Path.Combine(oneDrive, "Imágenes", "Xbox Screenshots")).FullName;

        var rnd = new Random(7);
        var start = DateTime.Now.AddDays(-6);
        for (var i = 0; i < 9; i++)
            CreateFake(videos, Games[i % Games.Length], start.AddHours(i * 13), ".mp4", rnd.Next(60, 240) * 1024L * 1024);
        for (var i = 0; i < 24; i++)
            CreateFake(images, Games[(i + 1) % Games.Length], start.AddHours(i * 5 + 2), ".png", rnd.Next(900, 4200) * 1024L);

        AppPaths.UseDataDir(Path.Combine(root, "datos"));
        SettingsStore.Save(new Settings
        {
            VideosSource = videos,
            ImagesSource = images,
            Destination = Path.Combine(root, "Xbox multimedia"),
        });
        Log.Info("Modo demostración: carpetas de ejemplo creadas. La tarea programada se simula.");
        return null;
    }

    /// <summary>Simula lo que la tarea escribiría en status.json tras un ciclo.</summary>
    public static void RecordRun(MoveResult result, Settings settings)
    {
        var st = StatusStore.Load();
        st.LastRunUtc = DateTime.UtcNow;
        st.LastMovedCount = result.Moved;
        st.LastMovedBytes = result.Bytes;
        st.LastErrorCount = result.Errors;
        st.UltimosSinPermiso = result.SinPermiso;
        st.TotalMovedCount += result.Moved;
        st.TotalMovedBytes += result.Bytes;
        st.LastMessage = result.ToString();
        st.NextRunUtc = DateTime.UtcNow + settings.Interval;
        StatusStore.Save(st);
    }

    private static void CreateFake(string dir, string game, DateTime when, string ext, long size)
    {
        var path = Path.Combine(dir, $"{game}-{when:yyyy_MM_dd-HH-mm-ss}{ext}");
        using (var fs = new FileStream(path, FileMode.CreateNew))
        {
            // Archivo "disperso" (sparse): aparenta el tamaño indicado sin ocupar espacio en disco.
            DeviceIoControl(fs.SafeFileHandle, FsctlSetSparse, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero);
            fs.SetLength(size);
        }
        File.SetCreationTime(path, when);
        File.SetLastWriteTime(path, when);
    }

    private const uint FsctlSetSparse = 0x000900C4;

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle device, uint code,
        IntPtr inBuffer, uint inSize, IntPtr outBuffer, uint outSize, out uint returned, IntPtr overlapped);
}
