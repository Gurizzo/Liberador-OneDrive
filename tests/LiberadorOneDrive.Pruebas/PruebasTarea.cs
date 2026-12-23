using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Xml.Linq;
using LiberadorOneDrive.Core;

namespace LiberadorOneDrive.Pruebas;

/// <summary>Definición de la tarea programada (usuario, privilegio limitado, sin límite de tiempo...).</summary>
[TestClass]
public class PruebasTarea
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
    private const string Sid = "S-1-5-21-1111111111-2222222222-3333333333-1001";

    private static XElement Definicion(string exe = @"C:\Apps\Liberador OneDrive\LiberadorOneDrive.exe") =>
        XDocument.Parse(TareaProgramada.Xml(Sid, @"PC-EJEMPLO\usuario", exe)).Root!;

    private static string Valor(XElement raiz, params string[] ruta) =>
        ruta.Aggregate(raiz, (nodo, nombre) => nodo.Element(Ns + nombre) ?? throw new AssertFailedException("falta " + nombre)).Value;

    [TestMethod]
    public void CorreSoloConElUsuarioConTokenInteractivoYPrivilegiosLimitados()
    {
        var principal = Definicion().Element(Ns + "Principals")!.Elements(Ns + "Principal").Single();
        Assert.AreEqual(Sid, Valor(principal, "UserId"));
        Assert.AreEqual("InteractiveToken", Valor(principal, "LogonType"), "sin contraseña: solo con la sesión abierta");
        Assert.AreEqual("LeastPrivilege", Valor(principal, "RunLevel"), "nunca los privilegios más altos");
    }

    [TestMethod]
    public void SeIniciaAlIniciarSesionElUsuario()
    {
        var disparador = Definicion().Element(Ns + "Triggers")!.Elements().Single();
        Assert.AreEqual("LogonTrigger", disparador.Name.LocalName);
        Assert.AreEqual(@"PC-EJEMPLO\usuario", Valor(disparador, "UserId"));
        Assert.AreEqual("true", Valor(disparador, "Enabled"));
    }

    [TestMethod]
    public void SinLimiteDeTiempoConBateriaSinDosInstanciasYSeReinicia()
    {
        var ajustes = Definicion().Element(Ns + "Settings")!;
        Assert.AreEqual("PT0S", Valor(ajustes, "ExecutionTimeLimit"), "el valor por defecto corta a las 72 horas");
        Assert.AreEqual("false", Valor(ajustes, "DisallowStartIfOnBatteries"));
        Assert.AreEqual("false", Valor(ajustes, "StopIfGoingOnBatteries"));
        Assert.AreEqual("IgnoreNew", Valor(ajustes, "MultipleInstancesPolicy"));
        Assert.AreEqual("true", Valor(ajustes, "StartWhenAvailable"));
        Assert.AreEqual("true", Valor(ajustes, "Enabled"));
        Assert.IsTrue(int.Parse(Valor(ajustes, "RestartOnFailure", "Count")) > 0);
    }

    [TestMethod]
    public void EjecutaEstaAppConElArgumentoDeLaTareaYEscapaLaRuta()
    {
        var accion = Definicion(@"C:\Mis & Apps\<x>\LiberadorOneDrive.exe").Element(Ns + "Actions")!.Element(Ns + "Exec")!;
        Assert.AreEqual(@"C:\Mis & Apps\<x>\LiberadorOneDrive.exe", Valor(accion, "Command"));
        Assert.AreEqual("--tarea", Valor(accion, "Arguments"));
    }

    [TestMethod]
    public void NoPideElevacionNiOtraCuenta()
    {
        var texto = TareaProgramada.Xml(Sid, @"PC-EJEMPLO\usuario", @"C:\x.exe");
        Assert.IsFalse(texto.Contains("HighestAvailable"));
        Assert.IsFalse(texto.Contains("S4U") || texto.Contains("Password") || texto.Contains("SYSTEM"));
    }

    // ───────── Prueba real con el Programador de tareas (a mano) ─────────
    // Se corre solo con LIBERADOR_PRUEBA_TAREA=<ruta de LiberadorOneDrive.exe>. Crea una tarea con otro nombre,
    // con datos inventados en una carpeta temporal, y la borra al terminar. En CI se omite.

    [TestMethod]
    public void LaTareaRealCorreSinElevarMueveArchivosNoDuplicaYSeDesinstala()
    {
        var exe = Environment.GetEnvironmentVariable("LIBERADOR_PRUEBA_TAREA");
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) Assert.Inconclusive("Falta LIBERADOR_PRUEBA_TAREA con la ruta del .exe.");

        var nombre = "LiberadorOneDrive-prueba-" + Guid.NewGuid().ToString("N")[..8];
        using var carpeta = new CarpetaDePrueba();
        var datos = Path.Combine(carpeta.Raiz, "datos");
        var s = new Settings
        {
            VideosSource = Path.Combine(carpeta.Raiz, "OneDrive", "Videos"),
            ImagesSource = Path.Combine(carpeta.Raiz, "OneDrive", "Imagenes"),
            Destination = Path.Combine(carpeta.Raiz, "Destino"),
            MinFileAgeMinutes = 0, KeepSourcesDownloaded = false, IntervalValue = 60,
        };
        Directory.CreateDirectory(s.VideosSource);
        Directory.CreateDirectory(datos);
        File.WriteAllText(Path.Combine(datos, "settings.json"), System.Text.Json.JsonSerializer.Serialize(s, SettingsStore.JsonOptions));
        var clip = Path.Combine(s.VideosSource, "Clip de ejemplo.mp4");
        File.WriteAllBytes(clip, new byte[1024]);
        var anterior = AppPaths.DataDir;
        try
        {
            Assert.AreEqual(EstadoDeLaTarea.NoInstalada, TareaProgramada.Estado(exe, nombre).Estado);
            Assert.IsNull(TareaProgramada.MotivoParaNoInstalar(), "esta prueba tiene que correr con el usuario de la sesión");

            TareaProgramada.Instalar(exe, nombre, $"{TareaProgramada.ArgumentoDeLaTarea} {TareaProgramada.ArgumentoDeDatos} \"{datos}\"");
            Assert.AreEqual(EstadoDeLaTarea.Detenida, TareaProgramada.Estado(exe, nombre).Estado);
            Assert.AreEqual(EstadoDeLaTarea.OtraCopia, TareaProgramada.Estado(@"C:\otra\LiberadorOneDrive.exe", nombre).Estado);

            TareaProgramada.Iniciar(nombre);
            var proceso = EsperarProceso(exe, TimeSpan.FromSeconds(15));
            Assert.AreEqual(EstadoDeLaTarea.Corriendo, TareaProgramada.Estado(exe, nombre).Estado);
            Assert.IsFalse(EstaElevado(proceso), "la tarea no tiene que correr elevada");
            Assert.AreEqual(IntPtr.Zero, proceso.MainWindowHandle, "sin ventana");

            // No admite dos instancias: ni iniciándola de nuevo ni abriendo otra a mano.
            TareaProgramada.Iniciar(nombre);
            Thread.Sleep(2000);
            Assert.AreEqual(1, Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)).Count(p => p.Id == proceso.Id));
            using (var otra = Process.Start(new ProcessStartInfo(exe, $"{TareaProgramada.ArgumentoDeLaTarea} {TareaProgramada.ArgumentoDeDatos} \"{datos}\"") { UseShellExecute = false })!)
            {
                Assert.IsTrue(otra.WaitForExit(15000), "la segunda copia tiene que cerrarse sola");
                Assert.AreEqual(3, otra.ExitCode);
            }

            // «Ejecutar ahora»: la fecha de run-now.flag cambia y la tarea hace un ciclo.
            Thread.Sleep(3000);
            File.WriteAllText(Path.Combine(datos, "run-now.flag"), DateTime.Now.ToString("O"));
            var limite = DateTime.UtcNow.AddSeconds(30);
            while (File.Exists(clip) && DateTime.UtcNow < limite) Thread.Sleep(500);
            Assert.IsFalse(File.Exists(clip), "la tarea tendría que haber movido el clip");
            Assert.IsTrue(Directory.EnumerateFiles(s.VideosDestination, "Clip de ejemplo*").Any());

            TareaProgramada.Quitar(nombre);
            Assert.AreEqual(EstadoDeLaTarea.NoInstalada, TareaProgramada.Estado(exe, nombre).Estado);
            Thread.Sleep(1000);
            Assert.IsFalse(Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)).Any(p => p.Id == proceso.Id), "al quitarla se detiene");
        }
        finally
        {
            AppPaths.UseDataDir(anterior);
            try { TareaProgramada.Quitar(nombre); } catch { /* ya no estaba */ }
        }
    }

    private static Process EsperarProceso(string exe, TimeSpan espera)
    {
        var limite = DateTime.UtcNow + espera;
        var nombre = Path.GetFileNameWithoutExtension(exe);
        while (DateTime.UtcNow < limite)
        {
            var p = Process.GetProcessesByName(nombre).FirstOrDefault();
            if (p is not null) return p;
            Thread.Sleep(300);
        }
        throw new AssertFailedException("la tarea no arrancó el proceso");
    }

    private static bool EstaElevado(Process proceso)
    {
        if (!OpenProcessToken(proceso.Handle, 0x8, out var token)) throw new System.ComponentModel.Win32Exception();
        try
        {
            if (!GetTokenInformation(token, 20 /* TokenElevation */, out int elevado, 4, out _)) throw new System.ComponentModel.Win32Exception();
            return elevado != 0;
        }
        finally
        {
            CloseHandle(token);
        }
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr proceso, uint acceso, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr token, int clase, out int info, int largo, out int devuelto);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr h);
}
