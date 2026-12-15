using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace LiberadorOneDrive.Core;

/// <summary>
/// Operaciones sobre archivos y carpetas a través de un handle, sin seguir enlaces: la app elevada las usa
/// en carpetas donde otra cuenta (la del servicio) puede escribir, para no terminar escribiendo, borrando o
/// cambiando permisos en otro lugar si alguien cambió una carpeta por un junction o un enlace duro.
/// </summary>
public static class ManejoSeguro
{
    public const uint LeerPermisos = 0x00020000;   // READ_CONTROL
    public const uint CambiarPermisos = 0x00040000; // WRITE_DAC
    public const uint CambiarDueno = 0x00080000;    // WRITE_OWNER
    public const uint Borrar = 0x00010000;          // DELETE
    public const uint LeerAtributos = 0x80;          // FILE_READ_ATTRIBUTES

    private const uint IO_REPARSE_TAG_MOUNT_POINT = 0xA0000003;
    private const uint IO_REPARSE_TAG_SYMLINK = 0xA000000C;

    /// <summary>Datos de un archivo o carpeta abierto sin seguir enlaces.</summary>
    public readonly record struct Datos(FileAttributes Atributos, uint Enlaces, uint EtiquetaReparse)
    {
        public bool EsCarpeta => Atributos.HasFlag(FileAttributes.Directory);

        /// <summary>Junction o enlace simbólico (los marcadores de OneDrive son «reparse points» pero no enlaces).</summary>
        public bool EsEnlace => Atributos.HasFlag(FileAttributes.ReparsePoint) &&
                                EtiquetaReparse is IO_REPARSE_TAG_MOUNT_POINT or IO_REPARSE_TAG_SYMLINK;

        public bool EsReparse => Atributos.HasFlag(FileAttributes.ReparsePoint);
    }

    /// <summary>
    /// Abre el archivo o la carpeta en sí (si es un enlace, el enlace, no su destino). Null si no existe.
    /// </summary>
    public static SafeFileHandle? AbrirSinSeguir(string ruta, uint acceso)
    {
        var h = Nativo.CreateFile(ruta, acceso | LeerAtributos, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero,
            FileMode.Open, Nativo.FILE_FLAG_BACKUP_SEMANTICS | Nativo.FILE_FLAG_OPEN_REPARSE_POINT, IntPtr.Zero);
        if (!h.IsInvalid) return h;
        var error = Marshal.GetLastWin32Error();
        h.Dispose();
        if (error is 2 or 3) return null; // no existe
        throw new Win32Exception(error, $"No se pudo abrir {ruta}");
    }

    public static Datos LeerDatos(SafeFileHandle h)
    {
        if (!Nativo.GetFileInformationByHandle(h, out var info)) throw new Win32Exception();
        uint etiqueta = 0;
        if (((FileAttributes)info.dwFileAttributes).HasFlag(FileAttributes.ReparsePoint) &&
            Nativo.GetFileInformationByHandleEx(h, Nativo.FileAttributeTagInfo, out var tag, (uint)Marshal.SizeOf<Nativo.FILE_ATTRIBUTE_TAG_INFO>()))
            etiqueta = tag.ReparseTag;
        return new Datos((FileAttributes)info.dwFileAttributes, info.nNumberOfLinks, etiqueta);
    }

    /// <summary>Ruta real (después de resolver junctions, enlaces y unidades de subst) del archivo abierto.</summary>
    public static string RutaFinal(SafeFileHandle h)
    {
        var buffer = new StringBuilder(1024);
        var largo = Nativo.GetFinalPathNameByHandle(h, buffer, (uint)buffer.Capacity, 0);
        if (largo == 0) throw new Win32Exception();
        if (largo >= buffer.Capacity)
        {
            buffer = new StringBuilder((int)largo + 1);
            largo = Nativo.GetFinalPathNameByHandle(h, buffer, (uint)buffer.Capacity, 0);
            if (largo == 0) throw new Win32Exception();
        }
        var ruta = buffer.ToString();
        if (ruta.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + ruta[8..];
        if (ruta.StartsWith(@"\\?\", StringComparison.Ordinal)) return ruta[4..];
        return ruta;
    }

    /// <summary>Ruta real de una carpeta o archivo existente, siguiendo enlaces. Null si no se puede abrir.</summary>
    public static string? RutaFinal(string ruta)
    {
        using var h = Nativo.CreateFile(ruta, 0, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero,
            FileMode.Open, Nativo.FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
        if (h.IsInvalid) return null;
        try
        {
            return RutaFinal(h);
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
        var largo = Nativo.GetLongPathName(normal, buffer, (uint)buffer.Capacity);
        if (largo == 0 || largo >= buffer.Capacity) return normal;
        return PathUtil.Normalize(buffer.ToString());
    }

    /// <summary>True si el archivo abierto es justo el que se esperaba (nada en el camino lo redirigió a otro lado).</summary>
    public static bool EsLaRutaEsperada(SafeFileHandle h, string rutaEsperada)
    {
        try
        {
            return string.Equals(PathUtil.Normalize(RutaFinal(h)), RutaLarga(rutaEsperada), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Abre sin seguir enlaces y comprueba que el handle apunta a <paramref name="ruta"/> (ninguna carpeta del
    /// camino era un junction). Null si no existe. Lanza si la ruta real es otra.
    /// </summary>
    public static SafeFileHandle? AbrirVerificado(string ruta, uint acceso)
    {
        var h = AbrirSinSeguir(ruta, acceso);
        if (h is null) return null;
        if (!EsLaRutaEsperada(h, ruta))
        {
            h.Dispose();
            throw new IOException($"{ruta} lleva a otro lugar (hay un enlace en el camino): no se toca.");
        }
        return h;
    }

    /// <summary>Borra lo que está abierto (si es un enlace, el enlace). El handle tiene que tener acceso de borrado.</summary>
    public static void BorrarPorHandle(SafeFileHandle h)
    {
        var info = new Nativo.FILE_DISPOSITION_INFO { DeleteFile = 1 };
        if (!Nativo.SetFileInformationByHandle(h, Nativo.FileDispositionInfo, ref info, (uint)Marshal.SizeOf<Nativo.FILE_DISPOSITION_INFO>()))
            throw new Win32Exception();
    }

    /// <summary>
    /// Borra el archivo o la carpeta vacía de <paramref name="ruta"/> sin seguir enlaces y solo si el camino no
    /// fue redirigido. False si no existía.
    /// </summary>
    public static bool BorrarVerificado(string ruta)
    {
        using var h = AbrirVerificado(ruta, Borrar);
        if (h is null) return false;
        BorrarPorHandle(h);
        return true;
    }

    /// <summary>Lee el descriptor de seguridad (dueño y permisos) del archivo o carpeta abierto.</summary>
    /// <summary>La seguridad leída por handle, como DirectorySecurity (para revisar sus reglas).</summary>
    public static DirectorySecurity ComoSeguridadDeCarpeta(RawSecurityDescriptor sd)
    {
        var bytes = new byte[sd.BinaryLength];
        sd.GetBinaryForm(bytes, 0);
        var seguridad = new DirectorySecurity();
        seguridad.SetSecurityDescriptorBinaryForm(bytes, AccessControlSections.Owner | AccessControlSections.Access);
        return seguridad;
    }

    public static RawSecurityDescriptor LeerSeguridad(SafeFileHandle h)
    {
        var error = Nativo.GetSecurityInfo(h, Nativo.SE_FILE_OBJECT, Nativo.OWNER_SECURITY_INFORMATION | Nativo.DACL_SECURITY_INFORMATION,
            out _, out _, out _, out _, out var sd);
        if (error != 0) throw new Win32Exception((int)error);
        try
        {
            var largo = Nativo.GetSecurityDescriptorLength(sd);
            var bytes = new byte[largo];
            Marshal.Copy(sd, bytes, 0, (int)largo);
            return new RawSecurityDescriptor(bytes, 0);
        }
        finally
        {
            Nativo.LocalFree(sd);
        }
    }

    /// <summary>
    /// Pone los permisos propios (<paramref name="propios"/>, sin los heredados) del archivo o carpeta abierto y,
    /// si se indica, su dueño. Con <paramref name="protegida"/> false hereda además los de la carpeta de arriba.
    /// Windows pasa los permisos heredables a lo que haya adentro.
    /// </summary>
    public static void AplicarSeguridad(SafeFileHandle h, RawAcl propios, bool protegida, SecurityIdentifier? dueno = null)
    {
        var acl = new byte[propios.BinaryLength];
        propios.GetBinaryForm(acl, 0);
        byte[]? sid = null;
        if (dueno is not null)
        {
            sid = new byte[dueno.BinaryLength];
            dueno.GetBinaryForm(sid, 0);
        }
        var info = Nativo.DACL_SECURITY_INFORMATION |
                   (protegida ? Nativo.PROTECTED_DACL_SECURITY_INFORMATION : Nativo.UNPROTECTED_DACL_SECURITY_INFORMATION) |
                   (sid is not null ? Nativo.OWNER_SECURITY_INFORMATION : 0);
        var error = Nativo.SetSecurityInfo(h, Nativo.SE_FILE_OBJECT, info, sid, null, acl, null);
        if (error != 0) throw new Win32Exception((int)error);
    }

    /// <summary>Lista de permisos propios: una regla «permitir» por cada (cuenta, derechos, se hereda).</summary>
    public static RawAcl CrearAcl(params (SecurityIdentifier Cuenta, FileSystemRights Derechos, bool Hereda)[] reglas)
    {
        var acl = new RawAcl(GenericAcl.AclRevision, reglas.Length);
        foreach (var (cuenta, derechos, hereda) in reglas)
        {
            var flags = hereda ? AceFlags.ContainerInherit | AceFlags.ObjectInherit : AceFlags.None;
            acl.InsertAce(acl.Count, new CommonAce(flags, AceQualifier.AccessAllowed, (int)derechos, cuenta, false, null));
        }
        return acl;
    }

    private static class Nativo
    {
        public const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
        public const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
        public const int FileAttributeTagInfo = 9;
        public const int FileDispositionInfo = 4;
        public const int SE_FILE_OBJECT = 1;
        public const uint OWNER_SECURITY_INFORMATION = 0x1;
        public const uint DACL_SECURITY_INFORMATION = 0x4;
        public const uint PROTECTED_DACL_SECURITY_INFORMATION = 0x80000000;
        public const uint UNPROTECTED_DACL_SECURITY_INFORMATION = 0x20000000;

        [StructLayout(LayoutKind.Sequential, Pack = 4)] // FILETIME va alineado a 4 bytes, no a 8
        public struct BY_HANDLE_FILE_INFORMATION
        {
            public uint dwFileAttributes;
            public long ftCreationTime;
            public long ftLastAccessTime;
            public long ftLastWriteTime;
            public uint dwVolumeSerialNumber;
            public uint nFileSizeHigh;
            public uint nFileSizeLow;
            public uint nNumberOfLinks;
            public uint nFileIndexHigh;
            public uint nFileIndexLow;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct FILE_ATTRIBUTE_TAG_INFO
        {
            public uint FileAttributes;
            public uint ReparseTag;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct FILE_DISPOSITION_INFO
        {
            public byte DeleteFile;
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateFileW")]
        public static extern SafeFileHandle CreateFile(string name, uint access, FileShare share, IntPtr security,
            FileMode mode, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetFileInformationByHandle(SafeFileHandle h, out BY_HANDLE_FILE_INFORMATION info);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int clase, out FILE_ATTRIBUTE_TAG_INFO info, uint tamanio);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool SetFileInformationByHandle(SafeFileHandle h, int clase, ref FILE_DISPOSITION_INFO info, uint tamanio);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "GetFinalPathNameByHandleW")]
        public static extern uint GetFinalPathNameByHandle(SafeFileHandle h, StringBuilder ruta, uint tamanio, uint flags);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "GetLongPathNameW")]
        public static extern uint GetLongPathName(string corta, StringBuilder larga, uint tamanio);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern uint GetSecurityInfo(SafeFileHandle h, int tipo, uint info, out IntPtr dueno, out IntPtr grupo,
            out IntPtr dacl, out IntPtr sacl, out IntPtr sd);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern uint SetSecurityInfo(SafeFileHandle h, int tipo, uint info, byte[]? dueno, byte[]? grupo,
            byte[]? dacl, byte[]? sacl);

        [DllImport("advapi32.dll")]
        public static extern uint GetSecurityDescriptorLength(IntPtr sd);

        [DllImport("kernel32.dll")]
        public static extern IntPtr LocalFree(IntPtr p);
    }
}
