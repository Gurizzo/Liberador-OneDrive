using System.Diagnostics;
using LiberadorOneDrive.Core;

namespace LiberadorOneDrive.Pruebas;

/// <summary>
/// Defensas de lo que mueve archivos: carpetas del sistema y enlaces, y que se muevan bien los archivos con
/// permisos protegidos (como los clips de Xbox) con el usuario común.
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

    // ───────── Ayudantes ─────────

    internal static Settings ConfiguracionValida(string raiz) => new()
    {
        VideosSource = Directory.CreateDirectory(Path.Combine(raiz, "OneDrive", "Videos")).FullName,
        ImagesSource = Directory.CreateDirectory(Path.Combine(raiz, "OneDrive", "Imagenes")).FullName,
        Destination = Path.Combine(raiz, "Destino"),
        MinFileAgeMinutes = 0,
        KeepSourcesDownloaded = false,
        DeleteEmptyFolders = false,
    };

    internal static T ConDatosDePrueba<T>(CarpetaDePrueba carpeta, Func<T> accion)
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
    internal static void CrearJunction(string enlace, string destino)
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
