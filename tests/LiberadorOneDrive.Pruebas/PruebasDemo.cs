using LiberadorOneDrive.Core;

namespace LiberadorOneDrive.Pruebas;

[TestClass]
public class PruebasDemo
{
    [TestMethod]
    public void UnaCarpetaAjenaConArchivosQuedaIntactaYSeAvisa()
    {
        using var c = new CarpetaDePrueba();
        var ajena = Directory.CreateDirectory(Path.Combine(c.Raiz, "mis-cosas")).FullName;
        Directory.CreateDirectory(Path.Combine(ajena, "OneDrive"));
        File.WriteAllText(Path.Combine(ajena, "OneDrive", "importante.txt"), "mío");
        File.WriteAllText(Path.Combine(ajena, "notas.txt"), "mío también");

        var motivo = CarpetaDeDemo.Preparar(ajena);

        Assert.IsNotNull(motivo);
        StringAssert.Contains(motivo, "no se usa ni se borra nada");
        Assert.AreEqual("mío", File.ReadAllText(Path.Combine(ajena, "OneDrive", "importante.txt")));
        Assert.AreEqual("mío también", File.ReadAllText(Path.Combine(ajena, "notas.txt")));
        Assert.IsFalse(File.Exists(Path.Combine(ajena, CarpetaDeDemo.Marcador)), "no escribe nada en una carpeta ajena");
    }

    [TestMethod]
    public void UnaCarpetaVaciaOInexistenteSeUsaYQuedaMarcada()
    {
        using var c = new CarpetaDePrueba();
        var vacia = Directory.CreateDirectory(Path.Combine(c.Raiz, "vacia")).FullName;
        var nueva = Path.Combine(c.Raiz, "nueva");

        Assert.IsNull(CarpetaDeDemo.Preparar(vacia));
        Assert.IsNull(CarpetaDeDemo.Preparar(nueva));

        Assert.IsTrue(File.Exists(Path.Combine(vacia, CarpetaDeDemo.Marcador)));
        Assert.IsTrue(File.Exists(Path.Combine(nueva, CarpetaDeDemo.Marcador)));
    }

    [TestMethod]
    public void EnLaSegundaCorridaSeLimpiaSoloLoPropioYSeConservaLoAjeno()
    {
        using var c = new CarpetaDePrueba();
        var raiz = Path.Combine(c.Raiz, "demo");
        Assert.IsNull(CarpetaDeDemo.Preparar(raiz));
        foreach (var propia in CarpetaDeDemo.SubcarpetasPropias)
        {
            Directory.CreateDirectory(Path.Combine(raiz, propia, "sub"));
            File.WriteAllText(Path.Combine(raiz, propia, "sub", "x.mp4"), "demo");
        }
        File.SetAttributes(Path.Combine(raiz, "OneDrive", "sub", "x.mp4"), FileAttributes.ReadOnly);
        // Lo que la persona guardó después, en la carpeta de la demo y dentro de una carpeta de la demo.
        File.WriteAllText(Path.Combine(raiz, "mi-nota.txt"), "ajeno");
        Directory.CreateDirectory(Path.Combine(raiz, "otra-carpeta"));
        File.WriteAllText(Path.Combine(raiz, "otra-carpeta", "y.txt"), "ajeno");

        Assert.IsNull(CarpetaDeDemo.Preparar(raiz));

        foreach (var propia in CarpetaDeDemo.SubcarpetasPropias) Assert.IsFalse(Directory.Exists(Path.Combine(raiz, propia)), propia);
        Assert.AreEqual("ajeno", File.ReadAllText(Path.Combine(raiz, "mi-nota.txt")));
        Assert.AreEqual("ajeno", File.ReadAllText(Path.Combine(raiz, "otra-carpeta", "y.txt")));
        Assert.IsTrue(File.Exists(Path.Combine(raiz, CarpetaDeDemo.Marcador)));
    }

    [TestMethod]
    public void UnJunctionDentroDeLaCarpetaNoSeSigueSoloSeQuitaElEnlace()
    {
        using var c = new CarpetaDePrueba();
        var raiz = Path.Combine(c.Raiz, "demo");
        Assert.IsNull(CarpetaDeDemo.Preparar(raiz));
        var ajena = Directory.CreateDirectory(Path.Combine(c.Raiz, "ajena")).FullName;
        File.WriteAllText(Path.Combine(ajena, "no-tocar.txt"), "mío");
        Directory.CreateDirectory(Path.Combine(raiz, "OneDrive"));
        PruebasSeguridad.CrearJunction(Path.Combine(raiz, "OneDrive", "enlace"), ajena);
        PruebasSeguridad.CrearJunction(Path.Combine(raiz, "datos"), ajena); // la propia subcarpeta es un junction

        Assert.IsNull(CarpetaDeDemo.Preparar(raiz));

        Assert.AreEqual("mío", File.ReadAllText(Path.Combine(ajena, "no-tocar.txt")), "lo de detrás del junction no se toca");
        Assert.IsFalse(Directory.Exists(Path.Combine(raiz, "OneDrive")));
        Assert.IsFalse(Directory.Exists(Path.Combine(raiz, "datos")));
    }

    [TestMethod]
    public void UnJunctionComoCarpetaDeLaDemoSeRechaza()
    {
        using var c = new CarpetaDePrueba();
        var real = Directory.CreateDirectory(Path.Combine(c.Raiz, "real")).FullName;
        var enlace = Path.Combine(c.Raiz, "enlace");
        PruebasSeguridad.CrearJunction(enlace, real);

        Assert.IsNotNull(CarpetaDeDemo.Preparar(enlace));
        Assert.IsFalse(File.Exists(Path.Combine(real, CarpetaDeDemo.Marcador)));
    }

    [TestMethod]
    public void LaCarpetaPorDefectoDeUnaVersionAnteriorSinMarcadorNoSeBorraYSeUsaOtroNombre()
    {
        using var c = new CarpetaDePrueba();
        var vieja = Directory.CreateDirectory(Path.Combine(c.Raiz, "LiberadorOneDrive-demo")).FullName;
        Directory.CreateDirectory(Path.Combine(vieja, "OneDrive"));
        File.WriteAllText(Path.Combine(vieja, "OneDrive", "vieja.txt"), "de la versión anterior");

        var elegida = CarpetaDeDemo.ElegirPorDefecto(c.Raiz, out var error);

        Assert.IsNull(error);
        Assert.AreEqual(Path.Combine(c.Raiz, "LiberadorOneDrive-demo-2"), elegida);
        Assert.IsTrue(File.Exists(Path.Combine(vieja, "OneDrive", "vieja.txt")), "la carpeta vieja queda como estaba");
        Assert.IsTrue(File.Exists(Path.Combine(elegida!, CarpetaDeDemo.Marcador)));
        // Con marcador, la de siempre se reutiliza.
        Assert.AreEqual(elegida, CarpetaDeDemo.ElegirPorDefecto(c.Raiz, out _));
    }
}
