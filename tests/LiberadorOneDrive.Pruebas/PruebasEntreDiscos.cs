using System.Diagnostics;
using LiberadorOneDrive.Core;

namespace LiberadorOneDrive.Pruebas;

[TestClass]
public class PruebasEntreDiscos
{
    private string _datosAnteriores = "";

    [TestInitialize]
    public void AislarDatos()
    {
        _datosAnteriores = AppPaths.DataDir;
        AppPaths.UseDataDir(Path.Combine(Path.GetTempPath(), "liberador-pruebas", "datos-" + Guid.NewGuid().ToString("N")));
    }

    [TestCleanup]
    public void RestaurarDatos()
    {
        FileMover.AntesDeBorrarElOriginal = null;
        var usada = AppPaths.DataDir;
        AppPaths.UseDataDir(_datosAnteriores);
        try { Directory.Delete(usada, recursive: true); } catch { /* ignorado */ }
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public void SiElOriginalDesapareceAntesDeBorrarloLaCopiaSeConserva(bool soloLectura, bool desapareceLaCarpeta)
    {
        using var c = new CarpetaDePrueba();
        var origen = Directory.CreateDirectory(Path.Combine(c.Raiz, "origen")).FullName;
        var destinoReal = Directory.CreateDirectory(Path.Combine(c.Raiz, "destino")).FullName;
        var libres = "QRSTUVWXYZ".Where(l => !DriveInfo.GetDrives().Any(d => d.Name[0] == l)).ToArray();
        if (libres.Length == 0) Assert.Inconclusive("No hay letra de unidad libre.");
        var unidad = libres[0] + ":";
        var archivo = Path.Combine(origen, "clip.mp4");
        File.WriteAllText(archivo, "unica copia");
        if (soloLectura) File.SetAttributes(archivo, FileAttributes.ReadOnly);
        Subst(unidad, destinoReal);
        try
        {
            FileMover.AntesDeBorrarElOriginal = ruta =>
            {
                File.SetAttributes(ruta, FileAttributes.Normal);
                if (desapareceLaCarpeta) Directory.Delete(origen, recursive: true); else File.Delete(ruta);
            };

            try { FileMover.MoveOne(new FileInfo(archivo), unidad + @"\clip.mp4", overwrite: false); } catch (IOException) { /* también es aceptable informar el error */ }

            Assert.AreEqual("unica copia", File.ReadAllText(Path.Combine(destinoReal, "clip.mp4")), "la única copia que queda no se borra");
        }
        finally
        {
            FileMover.AntesDeBorrarElOriginal = null;
            Subst(unidad, "/d");
        }
    }

    [TestMethod]
    public void MismoVolumenComparaLaUnidad()
    {
        Assert.IsTrue(FileMover.MismoVolumen(@"C:\a\x.mp4", @"c:\b\y.mp4"));
        Assert.IsFalse(FileMover.MismoVolumen(@"C:\a\x.mp4", @"D:\b\y.mp4"));
    }

    private static void Subst(params string[] argumentos)
    {
        var inicio = new ProcessStartInfo("subst.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in argumentos) inicio.ArgumentList.Add(a);
        using var p = Process.Start(inicio)!;
        p.WaitForExit();
        Assert.AreEqual(0, p.ExitCode, "subst " + string.Join(' ', argumentos));
    }

    // Una unidad hecha con subst cuenta como otro volumen para MismoVolumen: sirve para recorrer la copia por .partial sin un segundo disco.
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void EntreDiscosUnArchivoSeMueveSinDuplicarseNiPerderseAunqueSeaDeSoloLectura(bool soloLectura)
    {
        using var c = new CarpetaDePrueba();
        var origen = Directory.CreateDirectory(Path.Combine(c.Raiz, "origen")).FullName;
        var destinoReal = Directory.CreateDirectory(Path.Combine(c.Raiz, "destino")).FullName;
        var libres = "QRSTUVWXYZ".Where(l => !DriveInfo.GetDrives().Any(d => d.Name[0] == l)).ToArray();
        if (libres.Length == 0) Assert.Inconclusive("No hay letra de unidad libre.");
        var unidad = libres[0] + ":";
        var archivo = Path.Combine(origen, "clip.mp4");
        File.WriteAllText(archivo, "contenido de prueba");
        if (soloLectura) File.SetAttributes(archivo, FileAttributes.ReadOnly);

        Subst(unidad, destinoReal);
        try
        {
            var destino = unidad + @"\clip.mp4";
            Assert.IsFalse(FileMover.MismoVolumen(archivo, destino));

            FileMover.MoveOne(new FileInfo(archivo), destino, overwrite: false);

            Assert.IsFalse(File.Exists(archivo), "el original se mueve");
            Assert.AreEqual("contenido de prueba", File.ReadAllText(Path.Combine(destinoReal, "clip.mp4")));
            CollectionAssert.AreEqual(new[] { "clip.mp4" }, Directory.GetFiles(destinoReal).Select(Path.GetFileName).ToArray(), "no queda ni copia con otro nombre ni .partial");
        }
        finally
        {
            Subst(unidad, "/d");
            foreach (var f in Directory.GetFiles(destinoReal)) File.SetAttributes(f, FileAttributes.Normal);
        }
    }

    [TestMethod]
    public void SiElOriginalNoSePuedeBorrarSeDeshaceLaCopiaYElOriginalQueda()
    {
        using var c = new CarpetaDePrueba();
        var origen = Directory.CreateDirectory(Path.Combine(c.Raiz, "origen")).FullName;
        var destinoReal = Directory.CreateDirectory(Path.Combine(c.Raiz, "destino")).FullName;
        var libres = "QRSTUVWXYZ".Where(l => !DriveInfo.GetDrives().Any(d => d.Name[0] == l)).ToArray();
        if (libres.Length == 0) Assert.Inconclusive("No hay letra de unidad libre.");
        var unidad = libres[0] + ":";
        var archivo = Path.Combine(origen, "clip.mp4");
        File.WriteAllText(archivo, "contenido de prueba");
        Subst(unidad, destinoReal);
        try
        {
            // Con el original abierto sin FileShare.Delete no se puede borrar.
            using (new FileStream(archivo, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.Throws<IOException>(() => FileMover.MoveOne(new FileInfo(archivo), unidad + @"\clip.mp4", overwrite: false));
            }
            Assert.IsTrue(File.Exists(archivo), "el original no se pierde");
            Assert.AreEqual(0, Directory.GetFiles(destinoReal).Length, "no queda copia");
        }
        finally
        {
            Subst(unidad, "/d");
        }
    }
}
