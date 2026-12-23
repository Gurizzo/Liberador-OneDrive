using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace LiberadorOneDrive.Core;

/// <summary>
/// Rutas reales de archivos y carpetas (después de resolver junctions, enlaces y unidades de subst).
/// Las usa <see cref="Enlaces.TieneEnlace"/> para no seguir un enlace hacia otro lugar.
/// </summary>
public static class ManejoSeguro
{
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;

    /// <summary>Ruta real de una carpeta o archivo existente, siguiendo enlaces. Null si no se puede abrir.</summary>
    public static string? RutaFinal(string ruta)
    {
        using var h = CreateFile(ruta, 0, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero,
            FileMode.Open, FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
        if (h.IsInvalid) return null;
        try
        {
            var buffer = new StringBuilder(1024);
            var largo = GetFinalPathNameByHandle(h, buffer, (uint)buffer.Capacity, 0);
            if (largo == 0) throw new Win32Exception();
            if (largo >= buffer.Capacity)
            {
                buffer = new StringBuilder((int)largo + 1);
                largo = GetFinalPathNameByHandle(h, buffer, (uint)buffer.Capacity, 0);
                if (largo == 0) throw new Win32Exception();
            }
            var real = buffer.ToString();
            if (real.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + real[8..];
            if (real.StartsWith(@"\\?\", StringComparison.Ordinal)) return real[4..];
            return real;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Ruta con nombres largos (C:\Users\RUNNER~1 → C:\Users\runneradmin) y normalizada.</summary>
    public static string RutaLarga(string ruta)
    {
        var normal = PathUtil.Normalize(ruta);
        var buffer = new StringBuilder(1024);
        var largo = GetLongPathName(normal, buffer, (uint)buffer.Capacity);
        if (largo == 0 || largo >= buffer.Capacity) return normal;
        return PathUtil.Normalize(buffer.ToString());
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string name, uint access, FileShare share, IntPtr security,
        FileMode mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "GetFinalPathNameByHandleW")]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle h, StringBuilder ruta, uint tamanio, uint flags);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "GetLongPathNameW")]
    private static extern uint GetLongPathName(string corta, StringBuilder larga, uint tamanio);
}
