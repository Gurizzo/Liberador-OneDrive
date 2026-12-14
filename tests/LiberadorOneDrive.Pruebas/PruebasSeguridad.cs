using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using LiberadorOneDrive.Core;

namespace LiberadorOneDrive.Pruebas;

/// <summary>
/// Defensas del servicio (que puede correr como SYSTEM): carpetas del sistema, enlaces, permisos de la
/// carpeta de datos, copia protegida del servicio y borrado de la configuración.
/// </summary>
[TestClass]
public class PruebasSeguridad
{
    private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static readonly string Programas = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    private static readonly string Datos = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

    // ───────── Carpetas del sistema ─────────

    [TestMethod]
    public void LasCarpetasDelSistemaEstanProtegidas()
    {
        Assert.IsTrue(RutasProtegidas.EsProtegida(Windows));
        Assert.IsTrue(RutasProtegidas.EsProtegida(Path.Combine(Windows, "System32")));
        Assert.IsTrue(RutasProtegidas.EsProtegida(Path.Combine(Programas, "Algo")));
        Assert.IsTrue(RutasProtegidas.EsProtegida(Path.Combine(Datos, "LiberadorOneDrive")));
        Assert.IsTrue(RutasProtegidas.EsProtegida(Windows.ToUpperInvariant() + "\\"), "sin distinguir mayúsculas ni barra final");
        Assert.IsTrue(RutasProtegidas.EsProtegida(Path.Combine(Windows, "Temp", "..", "System32")), "se normaliza «..»");
    }

    [TestMethod]
    public void LasCarpetasDelUsuarioNoEstanProtegidas()
    {
        Assert.IsFalse(RutasProtegidas.EsProtegida(Path.Combine(Path.GetTempPath(), "x")));
        Assert.IsFalse(RutasProtegidas.EsProtegida(@"E:\xbox multimedia"));
        Assert.IsFalse(RutasProtegidas.EsProtegida(Windows + "x"), "un nombre que empieza igual no es la carpeta");
    }

    [TestMethod]
    public void LaConfiguracionRechazaCarpetasDelSistema()
    {
        using var carpeta = new CarpetaDePrueba();
        var s = ConfiguracionValida(carpeta.Raiz);
        Assert.AreEqual(0, s.Validate().Count, string.Join(" | ", s.Validate()));

        s.Destination = Path.Combine(Windows, "System32");
        Assert.IsTrue(s.Validate().Any(e => e.Contains("destino") && e.Contains("Windows")));

        s = ConfiguracionValida(carpeta.Raiz);
        s.VideosSource = Path.Combine(Programas, "Juego");
        Assert.IsTrue(s.Validate().Any(e => e.Contains("vídeos") && e.Contains("Windows")));

        s = ConfiguracionValida(carpeta.Raiz);
        s.ImagesSource = Path.Combine(Datos, "LiberadorOneDrive");
        Assert.IsTrue(s.Validate().Any(e => e.Contains("imágenes") && e.Contains("Windows")));
    }

    // ───────── Enlaces ─────────

    [TestMethod]
    public void DetectaJunctionsEnLaRuta()
    {
        using var carpeta = new CarpetaDePrueba();
        var real = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "real")).FullName;
        var enlace = Path.Combine(carpeta.Raiz, "enlace");
        CrearJunction(enlace, real);

        Assert.IsFalse(Enlaces.TieneEnlace(real));
        Assert.IsTrue(Enlaces.EsEnlace(enlace));
        Assert.IsTrue(Enlaces.TieneEnlace(enlace));
        Assert.IsTrue(Enlaces.TieneEnlace(Path.Combine(enlace, "sub", "archivo.mp4")), "también lo que está adentro");
        Assert.IsFalse(Enlaces.TieneEnlace(Path.Combine(real, "no-existe")));
    }

    [TestMethod]
    public void NoMueveNadaHaciaUnDestinoQueEsUnJunction()
    {
        using var carpeta = new CarpetaDePrueba();
        var s = ConfiguracionValida(carpeta.Raiz);
        var victima = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "victima")).FullName;
        File.WriteAllText(Path.Combine(s.VideosSource, "clip.mp4"), "clip");
        CrearJunction(s.Destination, victima); // el destino apunta a otra carpeta

        var resultado = ConDatosDePrueba(carpeta, () => FileMover.Run(s));

        Assert.AreEqual(0, resultado.Moved);
        Assert.IsTrue(resultado.Errors > 0);
        Assert.IsTrue(File.Exists(Path.Combine(s.VideosSource, "clip.mp4")), "el clip queda donde estaba");
        Assert.AreEqual(0, Directory.EnumerateFileSystemEntries(victima).Count(), "no se escribió nada en el destino del enlace");
    }

    [TestMethod]
    public void NoRecorreJunctionsDentroDelOrigen()
    {
        using var carpeta = new CarpetaDePrueba();
        var s = ConfiguracionValida(carpeta.Raiz);
        var ajena = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "ajena")).FullName;
        File.WriteAllText(Path.Combine(ajena, "ajeno.mp4"), "no tocar");
        CrearJunction(Path.Combine(s.VideosSource, "atajo"), ajena);
        File.WriteAllText(Path.Combine(s.VideosSource, "propio.mp4"), "clip");

        var resultado = ConDatosDePrueba(carpeta, () => FileMover.Run(s));

        Assert.AreEqual(1, resultado.Moved, "solo se mueve el clip propio");
        Assert.IsTrue(File.Exists(Path.Combine(ajena, "ajeno.mp4")), "lo que está detrás del enlace no se toca");
        Assert.IsTrue(File.Exists(Path.Combine(s.VideosDestination, "propio.mp4")));
    }

    // ───────── Permisos de la carpeta de datos ─────────

    [TestMethod]
    public void LosPermisosSoloDejanEscribirAlSistemaYAdministradores()
    {
        var seguridad = PermisosDeDatos.CrearSeguridad(null);
        Assert.IsTrue(seguridad.AreAccessRulesProtected, "no hereda permisos de ProgramData");
        Assert.IsFalse(PermisosDeDatos.OtrosPuedenEscribir(seguridad, null));

        var reglas = seguridad.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
        var usuarios = reglas.Single(r => ((SecurityIdentifier)r.IdentityReference).IsWellKnown(WellKnownSidType.BuiltinUsersSid));
        Assert.AreEqual(FileSystemRights.ReadAndExecute, usuarios.FileSystemRights & ~FileSystemRights.Synchronize);
        Assert.IsFalse(reglas.Any(r => ((SecurityIdentifier)r.IdentityReference).IsWellKnown(WellKnownSidType.AuthenticatedUserSid)),
            "ya no hay «Modificar» para usuarios autenticados");
    }

    [TestMethod]
    public void LaCuentaDelServicioPuedeEscribir()
    {
        using var yo = WindowsIdentity.GetCurrent();
        var cuenta = yo.User!;
        var seguridad = PermisosDeDatos.CrearSeguridad(cuenta);
        var regla = seguridad.GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .Single(r => r.IdentityReference.Equals(cuenta));
        Assert.AreEqual(FileSystemRights.Modify, regla.FileSystemRights & ~FileSystemRights.Synchronize);
        Assert.IsFalse(PermisosDeDatos.OtrosPuedenEscribir(seguridad, cuenta));
        Assert.IsTrue(PermisosDeDatos.OtrosPuedenEscribir(seguridad, null), "para cualquier otro, esa cuenta sería «otro usuario»");
    }

    [TestMethod]
    public void ElPermisoDeLaVersionAnteriorSeDetecta()
    {
        // Lo que dejaba la v1.0.0: «Modificar» para usuarios autenticados.
        var vieja = new DirectorySecurity();
        vieja.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            FileSystemRights.Modify, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Allow));
        Assert.IsTrue(PermisosDeDatos.OtrosPuedenEscribir(vieja, null));
    }

    // ───────── Copia protegida del servicio ─────────

    [TestMethod]
    public void CopiaElServicioYVerificaElContenido()
    {
        using var carpeta = new CarpetaDePrueba();
        var origen = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "app", "servicio")).FullName;
        File.WriteAllText(Path.Combine(origen, AppPaths.ServiceExeName), "binario v1");
        File.WriteAllText(Path.Combine(origen, "nativa.dll"), "dll");
        var destino = Path.Combine(carpeta.Raiz, "Archivos de programa", "Liberador OneDrive", "servicio");

        Assert.AreEqual(2, CopiaDelServicio.Copiar(origen, destino));
        Assert.IsTrue(CopiaDelServicio.MismoContenido(Path.Combine(origen, AppPaths.ServiceExeName), Path.Combine(destino, AppPaths.ServiceExeName)));

        File.WriteAllText(Path.Combine(origen, AppPaths.ServiceExeName), "binario v2"); // actualizar
        CopiaDelServicio.Copiar(origen, destino);
        Assert.AreEqual("binario v2", File.ReadAllText(Path.Combine(destino, AppPaths.ServiceExeName)));

        CopiaDelServicio.Borrar(destino);
        Assert.IsFalse(Directory.Exists(destino));
        Assert.IsFalse(Directory.Exists(Path.GetDirectoryName(destino)), "la carpeta de arriba vacía también se quita");
    }

    [TestMethod]
    public void NoCopiaElServicioAUnJunction()
    {
        using var carpeta = new CarpetaDePrueba();
        var origen = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "servicio")).FullName;
        File.WriteAllText(Path.Combine(origen, AppPaths.ServiceExeName), "binario");
        var otra = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "otra")).FullName;
        var destino = Path.Combine(carpeta.Raiz, "destino");
        CrearJunction(destino, otra);

        Assert.ThrowsExactly<IOException>(() => CopiaDelServicio.Copiar(origen, destino));
        Assert.AreEqual(0, Directory.EnumerateFileSystemEntries(otra).Count());
    }

    [TestMethod]
    public void SoloEsDeEstaCopiaConLaRutaProtegidaYElOrigenAnotado()
    {
        const string protegido = @"C:\Program Files\Liberador OneDrive\servicio\LiberadorOneDrive.Service.exe";
        const string app = @"C:\Users\Ejemplo\AppData\Local\Programs\Liberador OneDrive";
        Assert.IsTrue(ServicioRegistrado.EsDeEstaCopia("\"" + protegido + "\"", app + "\\", protegido, app));
        Assert.IsFalse(ServicioRegistrado.EsDeEstaCopia("\"" + protegido + "\"", @"D:\Portable\LiberadorOneDrive", protegido, app),
            "instalado desde otra copia");
        Assert.IsFalse(ServicioRegistrado.EsDeEstaCopia("\"" + protegido + "\"", null, protegido, app), "sin origen anotado");
        Assert.IsFalse(ServicioRegistrado.EsDeEstaCopia("\"" + app + "\\servicio\\LiberadorOneDrive.Service.exe\"", app, protegido, app),
            "un servicio de la v1.0.0 (sin copia protegida) no cuenta");
    }

    // ───────── Borrar la configuración ─────────

    [TestMethod]
    public void BorraSoloLosArchivosPropios()
    {
        using var carpeta = new CarpetaDePrueba();
        var datos = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "datos")).FullName;
        Directory.CreateDirectory(Path.Combine(datos, "logs"));
        foreach (var nombre in ConfiguracionPropia.Archivos) File.WriteAllText(Path.Combine(datos, nombre), "x");
        File.WriteAllText(Path.Combine(datos, "ajeno.txt"), "no tocar");

        Assert.IsTrue(ConfiguracionPropia.Borrar(datos));
        Assert.IsFalse(ConfiguracionPropia.Archivos.Any(n => File.Exists(Path.Combine(datos, n))));
        Assert.IsFalse(Directory.Exists(Path.Combine(datos, "logs")), "logs vacía se quita");
        Assert.IsTrue(File.Exists(Path.Combine(datos, "ajeno.txt")), "lo ajeno queda (y la carpeta también)");
    }

    [TestMethod]
    public void SinSettingsNoBorraNada()
    {
        using var carpeta = new CarpetaDePrueba();
        File.WriteAllText(Path.Combine(carpeta.Raiz, "status.json"), "x");
        Assert.IsFalse(ConfiguracionPropia.Borrar(carpeta.Raiz));
        Assert.IsTrue(File.Exists(Path.Combine(carpeta.Raiz, "status.json")));
    }

    [TestMethod]
    public void NoBorraAtravesDeUnJunction()
    {
        using var carpeta = new CarpetaDePrueba();
        var datos = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "datos")).FullName;
        File.WriteAllText(Path.Combine(datos, "settings.json"), "x");
        var ajena = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "ajena")).FullName;
        File.WriteAllText(Path.Combine(ajena, "actividad.log"), "no tocar");
        CrearJunction(Path.Combine(datos, "logs"), ajena);

        Assert.IsTrue(ConfiguracionPropia.Borrar(datos));
        Assert.IsTrue(File.Exists(Path.Combine(ajena, "actividad.log")), "el archivo detrás del enlace queda");

        var enlace = Path.Combine(carpeta.Raiz, "datos-enlace");
        Directory.CreateDirectory(Path.Combine(ajena, "x"));
        File.WriteAllText(Path.Combine(ajena, "settings.json"), "no tocar");
        CrearJunction(enlace, ajena);
        Assert.IsFalse(ConfiguracionPropia.Borrar(enlace), "si la carpeta de datos es un enlace, no se toca");
        Assert.IsTrue(File.Exists(Path.Combine(ajena, "settings.json")));
    }

    // ───────── Ayudantes ─────────

    private static Settings ConfiguracionValida(string raiz) => new()
    {
        VideosSource = Directory.CreateDirectory(Path.Combine(raiz, "OneDrive", "Videos")).FullName,
        ImagesSource = Directory.CreateDirectory(Path.Combine(raiz, "OneDrive", "Imagenes")).FullName,
        Destination = Path.Combine(raiz, "Destino"),
        MinFileAgeMinutes = 0,
        KeepSourcesDownloaded = false,
        DeleteEmptyFolders = false,
    };

    private static T ConDatosDePrueba<T>(CarpetaDePrueba carpeta, Func<T> accion)
    {
        var anterior = AppPaths.DataDir;
        AppPaths.UseDataDir(Path.Combine(carpeta.Raiz, "datos-app"));
        try
        {
            return accion();
        }
        finally
        {
            AppPaths.UseDataDir(anterior);
        }
    }

    /// <summary>Un junction se puede crear sin ser administrador (a diferencia del enlace simbólico).</summary>
    private static void CrearJunction(string enlace, string destino)
    {
        using var proceso = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{enlace}\" \"{destino}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
        })!;
        proceso.WaitForExit();
        Assert.AreEqual(0, proceso.ExitCode, "no se pudo crear el junction de prueba");
    }
}
