using System.Security.AccessControl;
using System.Security.Principal;

namespace LiberadorOneDrive.Core;

/// <summary>
/// Carpetas del sistema donde el servicio (que puede correr como LocalSystem) nunca mueve ni escribe
/// archivos, aunque la configuración lo pida: Windows, Archivos de programa y ProgramData.
/// </summary>
public static class RutasProtegidas
{
    public static IReadOnlyList<string> Carpetas()
    {
        var lista = new List<string>();
        void Sumar(string? ruta)
        {
            if (!string.IsNullOrWhiteSpace(ruta) && Path.IsPathFullyQualified(ruta)) lista.Add(PathUtil.Normalize(ruta));
        }
        Sumar(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        Sumar(Environment.GetEnvironmentVariable("windir"));
        Sumar(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        Sumar(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        Sumar(Environment.GetEnvironmentVariable("ProgramW6432"));
        Sumar(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
        return lista.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>True si la ruta es una de las carpetas protegidas o está dentro de alguna.</summary>
    public static bool EsProtegida(string ruta, IEnumerable<string>? protegidas = null) =>
        (protegidas ?? Carpetas()).Any(p => PathUtil.IsSameOrInside(ruta, p));
}

/// <summary>Detecta enlaces simbólicos y junctions, que el servicio no sigue.</summary>
public static class Enlaces
{
    /// <summary>
    /// True si la ruta, o alguna carpeta por encima de ella, es un enlace simbólico o un junction.
    /// Los marcadores de OneDrive (archivos «solo en línea») no cuentan: no tienen destino de enlace.
    /// </summary>
    public static bool TieneEnlace(string ruta)
    {
        string? actual;
        try
        {
            actual = PathUtil.Normalize(ruta);
        }
        catch
        {
            return true; // una ruta que no se puede leer no se usa
        }
        while (!string.IsNullOrEmpty(actual))
        {
            if (EsEnlace(actual)) return true;
            actual = Path.GetDirectoryName(actual);
        }
        return false;
    }

    /// <summary>True si este archivo o carpeta (sin mirar las de arriba) es un enlace simbólico o un junction.</summary>
    public static bool EsEnlace(string ruta)
    {
        try
        {
            FileSystemInfo info = Directory.Exists(ruta) ? new DirectoryInfo(ruta) : new FileInfo(ruta);
            return info.Exists && info.LinkTarget is not null;
        }
        catch
        {
            return true;
        }
    }
}

/// <summary>
/// Permisos de C:\ProgramData\LiberadorOneDrive: SYSTEM y Administradores con control total, la cuenta del
/// servicio (si no es LocalSystem) con modificación y el resto de los usuarios solo con lectura. Así nadie
/// sin permisos de administrador puede cambiar la configuración que lee el servicio.
/// </summary>
public static class PermisosDeDatos
{
    private const InheritanceFlags Herencia = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;

    public static DirectorySecurity CrearSeguridad(SecurityIdentifier? cuentaDelServicio)
    {
        var seguridad = new DirectorySecurity();
        seguridad.SetAccessRuleProtection(isProtected: true, preserveInheritance: false); // sin permisos heredados
        seguridad.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
        Permitir(seguridad, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl);
        Permitir(seguridad, new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl);
        Permitir(seguridad, new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute);
        if (cuentaDelServicio is not null && !EsDelSistema(cuentaDelServicio))
            Permitir(seguridad, cuentaDelServicio, FileSystemRights.Modify);
        return seguridad;
    }

    private static bool EsDelSistema(SecurityIdentifier sid) =>
        sid.IsWellKnown(WellKnownSidType.LocalSystemSid) || sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid);

    private static void Permitir(DirectorySecurity seguridad, SecurityIdentifier sid, FileSystemRights derechos) =>
        seguridad.AddAccessRule(new FileSystemAccessRule(sid, derechos, Herencia, PropagationFlags.None, AccessControlType.Allow));

    /// <summary>
    /// Aplica los permisos a la carpeta y deja que todo lo de adentro los herede (quita los permisos sueltos,
    /// como el «Modificar» para usuarios autenticados de la v1.0.0). Los enlaces que haya adentro se borran
    /// (solo el enlace, nunca su destino). Necesita administrador o SYSTEM.
    /// </summary>
    public static void Proteger(string carpeta, SecurityIdentifier? cuentaDelServicio)
    {
        if (Enlaces.EsEnlace(carpeta))
            throw new IOException($"{carpeta} es un enlace: no se cambian sus permisos.");
        var directorio = Directory.CreateDirectory(carpeta);
        directorio.SetAccessControl(CrearSeguridad(cuentaDelServicio));

        var administradores = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        foreach (var elemento in directorio.EnumerateFileSystemInfos("*", new EnumerationOptions
                 {
                     RecurseSubdirectories = true,
                     IgnoreInaccessible = true,
                     AttributesToSkip = 0,
                 }))
        {
            try
            {
                if (elemento.LinkTarget is not null)
                {
                    if (elemento is DirectoryInfo d) d.Delete(); else elemento.Delete();
                    Log.Warn($"Se quitó un enlace en la carpeta de datos: {elemento.FullName}");
                    continue;
                }
                if (elemento is DirectoryInfo carpetaHija)
                {
                    var s = new DirectorySecurity();
                    s.SetOwner(administradores);
                    s.SetAccessRuleProtection(isProtected: false, preserveInheritance: true);
                    carpetaHija.SetAccessControl(s);
                }
                else if (elemento is FileInfo archivo)
                {
                    var s = new FileSecurity();
                    s.SetOwner(administradores);
                    s.SetAccessRuleProtection(isProtected: false, preserveInheritance: true);
                    archivo.SetAccessControl(s);
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"No se pudieron ajustar los permisos de {elemento.FullName}: {ex.Message}");
            }
        }
    }

    /// <summary>True si algún usuario que no sea SYSTEM, Administradores o la cuenta del servicio puede escribir.</summary>
    public static bool OtrosPuedenEscribir(DirectorySecurity seguridad, SecurityIdentifier? cuentaDelServicio)
    {
        const FileSystemRights escritura = FileSystemRights.WriteData | FileSystemRights.AppendData |
            FileSystemRights.WriteAttributes | FileSystemRights.WriteExtendedAttributes | FileSystemRights.Delete |
            FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
        foreach (FileSystemAccessRule regla in seguridad.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (regla.AccessControlType != AccessControlType.Allow) continue;
            var sid = (SecurityIdentifier)regla.IdentityReference;
            if (EsDelSistema(sid) || (cuentaDelServicio is not null && sid.Equals(cuentaDelServicio))) continue;
            if ((regla.FileSystemRights & escritura) != 0) return true;
        }
        return false;
    }
}
