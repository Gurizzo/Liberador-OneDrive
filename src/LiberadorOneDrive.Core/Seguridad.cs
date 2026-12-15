using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace LiberadorOneDrive.Core;

/// <summary>
/// Carpetas del sistema donde el servicio nunca mueve ni escribe archivos, aunque la configuración lo pida:
/// Windows, Archivos de programa y ProgramData. También define qué forma de ruta se acepta.
/// </summary>
public static class RutasProtegidas
{
    // Solo «X:\...»: nada de rutas de red (\\servidor), \\?\, \\.\, ni «:» después de la unidad
    // (flujos alternativos como «carpeta::$INDEX_ALLOCATION»).
    private static readonly Regex Forma = new(@"\A[A-Za-z]:\\[^:*?""<>|\x00-\x1f]*\z", RegexOptions.CultureInvariant);

    /// <summary>True si la ruta tiene la forma «X:\carpeta\...» (unidad local, sin caracteres raros).</summary>
    public static bool FormaValida(string? ruta) => ruta is not null && Forma.IsMatch(ruta);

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

/// <summary>Detecta enlaces simbólicos, junctions y unidades redirigidas, que el servicio no sigue.</summary>
public static class Enlaces
{
    /// <summary>
    /// True si la ruta no tiene la forma «X:\...», si ella o alguna carpeta por encima es un enlace simbólico o
    /// un junction, o si su ruta real (GetFinalPathNameByHandle) no es la misma (por ejemplo, una unidad hecha
    /// con subst). Los marcadores de OneDrive (archivos «solo en línea») no cuentan: no tienen destino de enlace.
    /// </summary>
    public static bool TieneEnlace(string ruta)
    {
        string? actual;
        try
        {
            if (!RutasProtegidas.FormaValida(ruta)) return true;
            actual = PathUtil.Normalize(ruta);
        }
        catch
        {
            return true; // una ruta que no se puede leer no se usa
        }
        string? existente = null;
        while (!string.IsNullOrEmpty(actual))
        {
            if (EsEnlace(actual)) return true;
            if (existente is null && (Directory.Exists(actual) || File.Exists(actual))) existente = actual;
            actual = Path.GetDirectoryName(actual);
        }
        if (existente is null) return false; // no existe nada todavía (ni la unidad): no hay enlace que seguir

        var real = ManejoSeguro.RutaFinal(existente);
        if (real is null) return true;
        return !string.Equals(PathUtil.Normalize(real), ManejoSeguro.RutaLarga(existente), StringComparison.OrdinalIgnoreCase);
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
/// Cuenta virtual del servicio («NT SERVICE\LiberadorOneDrive»): Windows la crea sola con el servicio, no tiene
/// contraseña y solo puede escribir donde se le dio permiso.
/// </summary>
public static class CuentaVirtual
{
    public static string Nombre(string servicio) => @"NT SERVICE\" + servicio;

    public static bool Es(string? cuenta, string servicio) =>
        string.Equals(cuenta?.Trim(), Nombre(servicio), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// SID de la cuenta (S-1-5-80-…): el SHA-1 del nombre del servicio en mayúsculas. Es el mismo que muestra
    /// «sc showsid» y se puede calcular aunque el servicio todavía no exista.
    /// </summary>
    public static SecurityIdentifier Sid(string servicio)
    {
        var hash = SHA1.HashData(Encoding.Unicode.GetBytes(servicio.ToUpperInvariant()));
        var partes = Enumerable.Range(0, 5).Select(i => BitConverter.ToUInt32(hash, i * 4).ToString());
        return new SecurityIdentifier("S-1-5-80-" + string.Join("-", partes));
    }
}

/// <summary>
/// Permisos de C:\ProgramData\LiberadorOneDrive. La carpeta y settings.json: SYSTEM y Administradores con control
/// total, Usuarios y la cuenta del servicio solo lectura. La cuenta del servicio puede modificar solo status.json
/// y la carpeta logs. Así nadie sin permisos de administrador cambia la configuración que lee el servicio, y la
/// app elevada nunca escribe en carpetas donde el servicio puede escribir (salvo con handles verificados).
/// </summary>
public static class PermisosDeDatos
{
    public const string ArchivoDeEstado = "status.json";
    public const string CarpetaDeRegistros = "logs";

    private static SecurityIdentifier Sistema => new(WellKnownSidType.LocalSystemSid, null);
    private static SecurityIdentifier Administradores => new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static SecurityIdentifier Usuarios => new(WellKnownSidType.BuiltinUsersSid, null);

    private const uint AccesoParaAjustar = ManejoSeguro.LeerPermisos | ManejoSeguro.CambiarPermisos | ManejoSeguro.Borrar;

    /// <summary>Permisos de la carpeta principal (protegidos: no hereda los de ProgramData).</summary>
    public static RawAcl PermisosDeLaCarpeta(SecurityIdentifier? cuentaDelServicio)
    {
        var reglas = new List<(SecurityIdentifier, FileSystemRights, bool)>
        {
            (Sistema, FileSystemRights.FullControl, true),
            (Administradores, FileSystemRights.FullControl, true),
            (Usuarios, FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize, true),
        };
        if (cuentaDelServicio is not null && !EsDelSistema(cuentaDelServicio))
            reglas.Add((cuentaDelServicio, FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize, true));
        return ManejoSeguro.CrearAcl(reglas.ToArray());
    }

    /// <summary>Permisos propios (además de los heredados) de cada cosa de la carpeta, según su nombre.</summary>
    public static RawAcl PermisosPropios(string nombre, bool esCarpeta, SecurityIdentifier? cuentaDelServicio)
    {
        if (cuentaDelServicio is null || EsDelSistema(cuentaDelServicio)) return ManejoSeguro.CrearAcl();
        const FileSystemRights modificar = FileSystemRights.Modify | FileSystemRights.Synchronize;
        if (!esCarpeta && nombre.Equals(ArchivoDeEstado, StringComparison.OrdinalIgnoreCase))
            return ManejoSeguro.CrearAcl((cuentaDelServicio, modificar, false));
        if (esCarpeta && nombre.Equals(CarpetaDeRegistros, StringComparison.OrdinalIgnoreCase))
            return ManejoSeguro.CrearAcl((cuentaDelServicio, modificar, true));
        return ManejoSeguro.CrearAcl();
    }

    public static bool EsDelSistema(SecurityIdentifier sid) =>
        sid.IsWellKnown(WellKnownSidType.LocalSystemSid) || sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid);

    /// <summary>
    /// Aplica los permisos a la carpeta y a todo lo de adentro, siempre por handle y sin seguir enlaces: los
    /// enlaces (junctions, simbólicos) y los archivos con más de un enlace duro se borran (solo el enlace, nunca su
    /// destino); lo que no se pueda ajustar, también. Crea status.json y logs si el servicio tiene cuenta propia.
    /// Necesita administrador o SYSTEM (con <paramref name="cambiarDueno"/> false sirve para las pruebas).
    /// </summary>
    public static void Proteger(string carpeta, SecurityIdentifier? cuentaDelServicio, bool cambiarDueno = true)
    {
        carpeta = PathUtil.Normalize(carpeta);
        var padre = Path.GetDirectoryName(carpeta);
        if (padre is null || Enlaces.TieneEnlace(padre))
            throw new IOException($"{padre} es un enlace o está dentro de uno: no se usa {carpeta}.");
        // En ProgramData cualquier usuario puede crear carpetas: si alguien dejó un enlace (o un archivo) con este
        // nombre, se borra el enlace (nunca su destino) y se crea una carpeta de verdad.
        QuitarSiNoEsCarpetaComun(carpeta);
        Directory.CreateDirectory(carpeta);
        var dueno = cambiarDueno ? Administradores : null;
        var conCuentaPropia = cuentaDelServicio is not null && !EsDelSistema(cuentaDelServicio);
        if (conCuentaPropia) CrearLoDelServicio(carpeta); // antes de cerrar la carpeta (sirve también sin ser administrador)

        using (var h = ManejoSeguro.AbrirVerificado(carpeta, AccesoParaAjustar | (cambiarDueno ? ManejoSeguro.CambiarDueno : 0))
                       ?? throw new DirectoryNotFoundException(carpeta))
        {
            var datos = ManejoSeguro.LeerDatos(h);
            if (datos.EsReparse || !datos.EsCarpeta) throw new IOException($"{carpeta} no es una carpeta común: no se cambian sus permisos.");
            ManejoSeguro.AplicarSeguridad(h, PermisosDeLaCarpeta(cuentaDelServicio), protegida: true, dueno);
            // Se comprueba lo que quedó: sin enlaces y con dueño SYSTEM o Administradores.
            var quedo = ManejoSeguro.LeerSeguridad(h);
            if (ManejoSeguro.LeerDatos(h).EsReparse ||
                (cambiarDueno && (quedo.Owner is null || !EsDelSistema(quedo.Owner))))
                throw new IOException($"No se pudo dejar {carpeta} a nombre de Administradores.");
        }

        // Desde acá solo SYSTEM y Administradores pueden crear cosas en la carpeta principal.
        AjustarContenido(carpeta, cuentaDelServicio, dueno, nivel: 0);

        // Si algo de eso se borró por ser un enlace, se vuelve a crear (en la carpeta ya cerrada).
        if (conCuentaPropia)
            foreach (var creado in CrearLoDelServicio(carpeta))
                Ajustar(creado, cuentaDelServicio, dueno, nivel: 0);
    }

    private static void QuitarSiNoEsCarpetaComun(string carpeta)
    {
        using var h = ManejoSeguro.AbrirSinSeguir(carpeta, ManejoSeguro.Borrar);
        if (h is null) return;
        var datos = ManejoSeguro.LeerDatos(h);
        if (datos.EsCarpeta && !datos.EsReparse) return;
        ManejoSeguro.BorrarPorHandle(h); // si es un enlace, se borra el enlace y no su destino
        Log.Warn($"{carpeta} era un enlace o un archivo: se quitó y se crea la carpeta de datos de nuevo.");
    }

    /// <summary>
    /// La cuenta del servicio no puede crear archivos en la carpeta principal: se le dejan creados status.json y
    /// logs. Devuelve lo que creó.
    /// </summary>
    private static List<string> CrearLoDelServicio(string carpeta)
    {
        var creados = new List<string>();
        var estado = Path.Combine(carpeta, ArchivoDeEstado);
        if (!File.Exists(estado) && !Directory.Exists(estado))
        {
            try
            {
                using (new FileStream(estado, FileMode.CreateNew, FileAccess.Write)) { }
                creados.Add(estado);
            }
            catch (IOException) { /* lo creó otro proceso al mismo tiempo */ }
        }
        var registros = Path.Combine(carpeta, CarpetaDeRegistros);
        if (!Directory.Exists(registros) && !File.Exists(registros))
        {
            Directory.CreateDirectory(registros);
            creados.Add(registros);
        }
        return creados;
    }

    private static void AjustarContenido(string carpeta, SecurityIdentifier? cuenta, SecurityIdentifier? dueno, int nivel)
    {
        List<string> elementos;
        try
        {
            elementos = Directory.EnumerateFileSystemEntries(carpeta, "*", new EnumerationOptions
            {
                IgnoreInaccessible = true,
                AttributesToSkip = 0,
            }).ToList();
        }
        catch (Exception ex)
        {
            Log.Warn($"No se pudo revisar {carpeta}: {ex.Message}");
            return;
        }
        foreach (var elemento in elementos) Ajustar(elemento, cuenta, dueno, nivel);
    }

    private static void Ajustar(string ruta, SecurityIdentifier? cuenta, SecurityIdentifier? dueno, int nivel)
    {
        var nombre = Path.GetFileName(ruta);
        bool esCarpeta;
        try
        {
            using var h = ManejoSeguro.AbrirVerificado(ruta, AccesoParaAjustar | (dueno is not null ? ManejoSeguro.CambiarDueno : 0));
            if (h is null) return;
            var datos = ManejoSeguro.LeerDatos(h);
            esCarpeta = datos.EsCarpeta;
            if (datos.EsReparse || (!esCarpeta && datos.Enlaces > 1) || EsTemporalViejo(nombre, nivel))
            {
                ManejoSeguro.BorrarPorHandle(h); // si es un enlace, se borra el enlace y no su destino
                Log.Warn($"Se quitó {ruta} de la carpeta de datos (enlace o archivo temporal).");
                return;
            }
            var propios = nivel == 0 ? PermisosPropios(nombre, esCarpeta, cuenta) : ManejoSeguro.CrearAcl();
            try
            {
                ManejoSeguro.AplicarSeguridad(h, propios, protegida: false, dueno);
            }
            catch (Exception ex)
            {
                // Lo que no se puede dejar con los permisos correctos no se deja: se borra (una carpeta, solo si está vacía).
                try
                {
                    ManejoSeguro.BorrarPorHandle(h);
                    Log.Warn($"Se borró {ruta}: no se pudieron ajustar sus permisos ({ex.Message}).");
                }
                catch (Exception ex2)
                {
                    Log.Warn($"No se pudieron ajustar los permisos de {ruta} ni borrarlo: {ex2.Message}");
                }
                return;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"No se pudieron ajustar los permisos de {ruta}: {ex.Message}");
            return;
        }
        if (esCarpeta && nivel < 8) AjustarContenido(ruta, cuenta, dueno, nivel + 1);
    }

    private static bool EsTemporalViejo(string nombre, int nivel) =>
        nivel == 0 && nombre.EndsWith(".json.tmp", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True si algún usuario que no sea SYSTEM, Administradores, la cuenta del servicio o <paramref name="persona"/>
    /// puede escribir (CREATOR OWNER no cuenta: es quien crea cada cosa).
    /// </summary>
    public static bool OtrosPuedenEscribir(FileSystemSecurity seguridad, SecurityIdentifier? cuentaDelServicio,
        SecurityIdentifier? persona = null)
    {
        var creador = new SecurityIdentifier(WellKnownSidType.CreatorOwnerSid, null);
        const FileSystemRights escritura = FileSystemRights.WriteData | FileSystemRights.AppendData |
            FileSystemRights.WriteAttributes | FileSystemRights.WriteExtendedAttributes | FileSystemRights.Delete |
            FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
        foreach (FileSystemAccessRule regla in seguridad.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (regla.AccessControlType != AccessControlType.Allow) continue;
            var sid = (SecurityIdentifier)regla.IdentityReference;
            if (EsDelSistema(sid) || sid.Equals(creador) || sid == cuentaDelServicio || sid == persona) continue;
            if ((regla.FileSystemRights & escritura) != 0) return true;
        }
        return false;
    }

    /// <summary>True si la cuenta tiene algún permiso de escritura en la regla de esa seguridad.</summary>
    public static bool PuedeEscribir(FileSystemSecurity seguridad, SecurityIdentifier cuenta)
    {
        const FileSystemRights escritura = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete |
            FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
        foreach (FileSystemAccessRule regla in seguridad.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            if (regla.AccessControlType == AccessControlType.Allow && regla.IdentityReference.Equals(cuenta) &&
                (regla.FileSystemRights & escritura) != 0)
                return true;
        return false;
    }
}

/// <summary>
/// Permiso «Modificar» de la cuenta del servicio en las carpetas de origen y destino. Se pone y se quita por
/// handle, sin seguir enlaces y comprobando la ruta real, y solo se toca la regla que agrega la app.
/// </summary>
public static class PermisosDeCarpetas
{
    public const FileSystemRights Derechos = FileSystemRights.Modify | FileSystemRights.Synchronize;
    private const AceFlags Herencia = AceFlags.ContainerInherit | AceFlags.ObjectInherit;

    /// <summary>Agrega el permiso. False si ya estaba. Lanza si la carpeta no existe, es un enlace o es del sistema.</summary>
    public static bool Conceder(string carpeta, SecurityIdentifier cuenta) => Cambiar(carpeta, cuenta, conceder: true);

    /// <summary>Quita solo la regla que agregó <see cref="Conceder"/>. False si no estaba o la carpeta ya no existe.</summary>
    public static bool Quitar(string carpeta, SecurityIdentifier cuenta)
    {
        if (!Directory.Exists(carpeta)) return false;
        return Cambiar(carpeta, cuenta, conceder: false);
    }

    private static bool Cambiar(string carpeta, SecurityIdentifier cuenta, bool conceder)
    {
        if (!RutasProtegidas.FormaValida(carpeta)) throw new IOException($"{carpeta} no es una ruta local (X:\\...).");
        if (RutasProtegidas.EsProtegida(carpeta)) throw new IOException($"{carpeta} es una carpeta del sistema.");
        if (Enlaces.TieneEnlace(carpeta)) throw new IOException($"{carpeta} es un enlace o está dentro de uno.");

        using var h = ManejoSeguro.AbrirVerificado(carpeta, ManejoSeguro.LeerPermisos | ManejoSeguro.CambiarPermisos)
                      ?? throw new DirectoryNotFoundException($"No existe la carpeta {carpeta}.");
        var datos = ManejoSeguro.LeerDatos(h);
        if (!datos.EsCarpeta || datos.EsEnlace) throw new IOException($"{carpeta} no es una carpeta común.");

        var seguridad = ManejoSeguro.LeerSeguridad(h);
        var dacl = seguridad.DiscretionaryAcl ?? throw new IOException($"{carpeta} no tiene lista de permisos: no se cambia.");
        var protegida = seguridad.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclProtected);

        var propios = new RawAcl(GenericAcl.AclRevision, dacl.Count + 1);
        var estaba = false;
        foreach (var ace in dacl)
        {
            if (ace.IsInherited) continue; // los heredados los vuelve a calcular Windows
            if (EsLaNuestra(ace, cuenta))
            {
                estaba = true;
                if (!conceder) continue;
            }
            propios.InsertAce(propios.Count, ace);
        }
        if (conceder == estaba) return false;
        if (conceder)
            propios.InsertAce(propios.Count, new CommonAce(Herencia, AceQualifier.AccessAllowed, (int)Derechos, cuenta, false, null));
        ManejoSeguro.AplicarSeguridad(h, propios, protegida);
        return true;
    }

    private static bool EsLaNuestra(GenericAce ace, SecurityIdentifier cuenta) =>
        ace is CommonAce comun && comun.AceQualifier == AceQualifier.AccessAllowed && comun.SecurityIdentifier.Equals(cuenta) &&
        comun.AccessMask == (int)Derechos &&
        (comun.AceFlags & (AceFlags.InheritanceFlags | AceFlags.Inherited)) == Herencia;

    /// <summary>
    /// Crea la carpeta de destino con permisos propios (sin heredar «Modificar» para usuarios autenticados, como
    /// pasa en la raíz de C:\): SYSTEM, Administradores y la persona con control total, el servicio con Modificar.
    /// False si ya existía (no se toca).
    /// </summary>
    public static bool CrearDestino(string carpeta, SecurityIdentifier? cuentaDelServicio, SecurityIdentifier persona)
    {
        if (!RutasProtegidas.FormaValida(carpeta) || RutasProtegidas.EsProtegida(carpeta) || Enlaces.TieneEnlace(carpeta))
            throw new IOException($"No se puede crear {carpeta}: no es una ruta local válida o pasa por un enlace.");
        if (Directory.Exists(carpeta)) return false;
        var padre = Path.GetDirectoryName(PathUtil.Normalize(carpeta));
        if (padre is not null) Directory.CreateDirectory(padre);

        var seguridad = new DirectorySecurity();
        seguridad.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        void Permitir(SecurityIdentifier sid, FileSystemRights derechos) => seguridad.AddAccessRule(new FileSystemAccessRule(
            sid, derechos, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        Permitir(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl);
        Permitir(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl);
        Permitir(persona, FileSystemRights.FullControl);
        if (cuentaDelServicio is not null && !PermisosDeDatos.EsDelSistema(cuentaDelServicio))
            Permitir(cuentaDelServicio, FileSystemRights.Modify);
        new DirectoryInfo(carpeta).Create(seguridad);
        if (Enlaces.TieneEnlace(carpeta)) throw new IOException($"{carpeta} quedó detrás de un enlace.");
        // Si otro la creó justo antes (Create no falla si ya existe), no es nuestra: lo dice EstaCerrado.
        return true;
    }

    /// <summary>
    /// True si la carpeta (abierta por handle, sin seguir enlaces) es de SYSTEM, Administradores o
    /// <paramref name="persona"/> y nadie más que ellos y el servicio puede escribir en ella.
    /// </summary>
    public static bool EstaCerrada(string carpeta, SecurityIdentifier? cuentaDelServicio, SecurityIdentifier persona)
    {
        using var h = ManejoSeguro.AbrirVerificado(carpeta, ManejoSeguro.LeerPermisos)
                      ?? throw new DirectoryNotFoundException($"No existe la carpeta {carpeta}.");
        if (ManejoSeguro.LeerDatos(h).EsEnlace) return false;
        var sd = ManejoSeguro.LeerSeguridad(h);
        if (sd.Owner is null || !(PermisosDeDatos.EsDelSistema(sd.Owner) || sd.Owner.Equals(persona))) return false;
        var bytes = new byte[sd.BinaryLength];
        sd.GetBinaryForm(bytes, 0);
        var seguridad = new DirectorySecurity();
        seguridad.SetSecurityDescriptorBinaryForm(bytes, AccessControlSections.Owner | AccessControlSections.Access);
        return !PermisosDeDatos.OtrosPuedenEscribir(seguridad, cuentaDelServicio, persona);
    }

    /// <summary>
    /// Deja la carpeta solo para SYSTEM, Administradores, <paramref name="persona"/> (control total) y el servicio
    /// (Modificar), sin heredar, con dueño Administradores. Por handle y sin seguir enlaces. Lo de adentro hereda
    /// esos permisos (las reglas propias de cada archivo, si las hay, quedan).
    /// </summary>
    public static void Cerrar(string carpeta, SecurityIdentifier? cuentaDelServicio, SecurityIdentifier persona, bool cambiarDueno = true)
    {
        if (!RutasProtegidas.FormaValida(carpeta) || RutasProtegidas.EsProtegida(carpeta) || Enlaces.TieneEnlace(carpeta))
            throw new IOException($"{carpeta} no es una ruta local válida o pasa por un enlace.");
        using var h = ManejoSeguro.AbrirVerificado(carpeta, ManejoSeguro.LeerPermisos | ManejoSeguro.CambiarPermisos |
                                                            (cambiarDueno ? ManejoSeguro.CambiarDueno : 0))
                      ?? throw new DirectoryNotFoundException($"No existe la carpeta {carpeta}.");
        var datos = ManejoSeguro.LeerDatos(h);
        if (!datos.EsCarpeta || datos.EsEnlace) throw new IOException($"{carpeta} no es una carpeta común.");
        var reglas = new List<(SecurityIdentifier, FileSystemRights, bool)>
        {
            (new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, true),
            (new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, true),
            (persona, FileSystemRights.FullControl, true),
        };
        if (cuentaDelServicio is not null && !PermisosDeDatos.EsDelSistema(cuentaDelServicio))
            reglas.Add((cuentaDelServicio, Derechos, true));
        ManejoSeguro.AplicarSeguridad(h, ManejoSeguro.CrearAcl(reglas.ToArray()), protegida: true,
            cambiarDueno ? new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) : null);
    }
}
