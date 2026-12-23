using LiberadorOneDrive.Core;

namespace LiberadorOneDrive.Pruebas;

/// <summary>Instalador o portable: qué archivo se ofrece en el aviso de versión nueva.</summary>
[TestClass]
public class PruebasFormaDeInstalacion
{
    private const string Descargas = "https://github.com/Gurizzo/Liberador-OneDrive/releases/download/";

    [TestMethod]
    public void LaInstaladaBajaElInstalador() =>
        Assert.AreEqual(Descargas + "v1.2.0/LiberadorOneDrive-v1.2.0-setup.exe",
            Actualizaciones.EnlaceDeDescarga("v1.2.0", instalada: true));

    [TestMethod]
    public void LaPortableBajaElZip() =>
        Assert.AreEqual(Descargas + "v1.2.0/LiberadorOneDrive-v1.2.0-win-x64.zip",
            Actualizaciones.EnlaceDeDescarga("v1.2.0", instalada: false));

    [TestMethod]
    public void ElAvisoArmaLaDescargaConSuEtiqueta()
    {
        var aviso = new AvisoDeVersion("v1.10.0", "https://github.com/Gurizzo/Liberador-OneDrive/releases/tag/v1.10.0");
        Assert.AreEqual(Descargas + "v1.10.0/LiberadorOneDrive-v1.10.0-setup.exe", aviso.Descarga(true));
        Assert.AreEqual(Descargas + "v1.10.0/LiberadorOneDrive-v1.10.0-win-x64.zip", aviso.Descarga(false));
    }

    [TestMethod]
    [DataRow("1.2.0")]
    [DataRow("V1.2.0")]
    [DataRow("v1.2")]
    [DataRow("v1.2.0.1")]
    public void UnaEtiquetaQueNoEsVxyzVaALaPagina(string etiqueta) =>
        Assert.AreEqual("https://github.com/Gurizzo/Liberador-OneDrive/releases/tag/" + etiqueta,
            Actualizaciones.EnlaceDeDescarga(etiqueta, true));

    [TestMethod]
    [DataRow("v1.2.0-beta")]
    [DataRow("../../evil")]
    [DataRow("v1.2.0/../../x")]
    [DataRow("")]
    public void UnaEtiquetaInvalidaNoArmaEnlace(string etiqueta) =>
        Assert.ThrowsExactly<ArgumentException>(() => Actualizaciones.EnlaceDeDescarga(etiqueta, true));

    [TestMethod]
    public void ElMarcadorDelInstaladorDecideLaForma()
    {
        using var carpeta = new CarpetaDePrueba();
        Assert.IsFalse(Actualizaciones.EsInstalada(carpeta.Raiz), "sin marcador es la portable");
        File.WriteAllText(Path.Combine(carpeta.Raiz, Actualizaciones.MarcadorDeInstalacion), "instalador");
        Assert.IsTrue(Actualizaciones.EsInstalada(carpeta.Raiz));
    }

    [TestMethod]
    public void UnaCarpetaConElNombreDelMarcadorNoCuenta()
    {
        using var carpeta = new CarpetaDePrueba();
        Directory.CreateDirectory(Path.Combine(carpeta.Raiz, Actualizaciones.MarcadorDeInstalacion));
        Assert.IsFalse(Actualizaciones.EsInstalada(carpeta.Raiz));
    }
}
