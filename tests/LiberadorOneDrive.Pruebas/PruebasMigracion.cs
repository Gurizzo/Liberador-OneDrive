using System.Diagnostics;
using System.Text;
using System.Text.Json;
using LiberadorOneDrive.Core;

namespace LiberadorOneDrive.Pruebas;

/// <summary>Migración desde la 1.0.0/1.1.0: la configuración y los totales se copian; el guion de limpieza quita lo viejo.</summary>
[TestClass]
public class PruebasMigracion
{
    private static string Guardar(string carpeta, Settings s, ServiceStatus? estado = null)
    {
        Directory.CreateDirectory(carpeta);
        File.WriteAllText(Path.Combine(carpeta, "settings.json"), JsonSerializer.Serialize(s, SettingsStore.JsonOptions));
        if (estado is not null)
            File.WriteAllText(Path.Combine(carpeta, "status.json"), JsonSerializer.Serialize(estado, SettingsStore.JsonOptions));
        return carpeta;
    }

    private static Settings Valida(string raiz) => new()
    {
        VideosSource = Path.Combine(raiz, "OneDrive", "Videos"),
        ImagesSource = Path.Combine(raiz, "OneDrive", "Imagenes"),
        Destination = Path.Combine(raiz, "Destino"),
        IntervalValue = 45,
    };

    [TestMethod]
    public void CopiaLaConfiguracionYLosTotalesSinTocarLoAnterior()
    {
        using var c = new CarpetaDePrueba();
        var anterior = Guardar(Path.Combine(c.Raiz, "anterior"), Valida(c.Raiz),
            new ServiceStatus { TotalMovedCount = 12, TotalMovedBytes = 3456, HeartbeatUtc = DateTime.UtcNow, NextRunUtc = DateTime.UtcNow });
        var nueva = Path.Combine(c.Raiz, "nueva");

        Assert.AreEqual(ResultadoDeCopia.Copiada, MigracionDeDatos.Copiar(anterior, nueva));

        var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(Path.Combine(nueva, "settings.json")), SettingsStore.JsonOptions)!;
        Assert.AreEqual(45, s.IntervalValue);
        Assert.AreEqual(Valida(c.Raiz).Destination, s.Destination);
        var e = JsonSerializer.Deserialize<ServiceStatus>(File.ReadAllText(Path.Combine(nueva, "status.json")), SettingsStore.JsonOptions)!;
        Assert.AreEqual(12, e.TotalMovedCount);
        Assert.AreEqual(3456, e.TotalMovedBytes);
        Assert.IsNull(e.NextRunUtc, "el próximo ciclo era del servicio viejo");
        Assert.IsTrue(File.Exists(Path.Combine(anterior, "settings.json")), "lo anterior no se borra");
        Assert.IsFalse(File.Exists(Path.Combine(nueva, "settings.json.tmp")));
    }

    [TestMethod]
    public void NoPisaLaConfiguracionQueYaHayEnLaCarpetaNueva()
    {
        using var c = new CarpetaDePrueba();
        var anterior = Guardar(Path.Combine(c.Raiz, "anterior"), Valida(c.Raiz));
        var propia = Valida(c.Raiz);
        propia.IntervalValue = 5;
        var nueva = Guardar(Path.Combine(c.Raiz, "nueva"), propia);

        Assert.AreEqual(ResultadoDeCopia.YaExiste, MigracionDeDatos.Copiar(anterior, nueva));
        Assert.AreEqual(5, JsonSerializer.Deserialize<Settings>(File.ReadAllText(Path.Combine(nueva, "settings.json")), SettingsStore.JsonOptions)!.IntervalValue);
    }

    [TestMethod]
    public void UnaConfiguracionQueApuntaAlSistemaNoSeCopiaPeroLosTotalesSi()
    {
        using var c = new CarpetaDePrueba();
        var mala = Valida(c.Raiz);
        mala.VideosSource = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var anterior = Guardar(Path.Combine(c.Raiz, "anterior"), mala, new ServiceStatus { TotalMovedCount = 7 });
        var nueva = Path.Combine(c.Raiz, "nueva");

        Assert.AreEqual(ResultadoDeCopia.ConfiguracionInvalida, MigracionDeDatos.Copiar(anterior, nueva));
        Assert.IsFalse(File.Exists(Path.Combine(nueva, "settings.json")));
        Assert.IsTrue(File.Exists(Path.Combine(nueva, "status.json")));
    }

    [TestMethod]
    public void UnArchivoRotoNoPierdeNada()
    {
        using var c = new CarpetaDePrueba();
        var anterior = Path.Combine(c.Raiz, "anterior");
        Directory.CreateDirectory(anterior);
        File.WriteAllText(Path.Combine(anterior, "settings.json"), "{ esto no es json");
        var nueva = Path.Combine(c.Raiz, "nueva");

        Assert.AreEqual(ResultadoDeCopia.ConfiguracionInvalida, MigracionDeDatos.Copiar(anterior, nueva));
        Assert.AreEqual("{ esto no es json", File.ReadAllText(Path.Combine(anterior, "settings.json")));
    }

    [TestMethod]
    public void SinNadaAnteriorNoHaceNada()
    {
        using var c = new CarpetaDePrueba();
        Assert.AreEqual(ResultadoDeCopia.NadaQueCopiar, MigracionDeDatos.Copiar(Path.Combine(c.Raiz, "no-existe"), Path.Combine(c.Raiz, "nueva")));
        Assert.IsFalse(Directory.Exists(Path.Combine(c.Raiz, "nueva")));
    }

    [TestMethod]
    public void NoLeeUnaCarpetaAnteriorQueEsUnJunction()
    {
        using var c = new CarpetaDePrueba();
        var real = Guardar(Path.Combine(c.Raiz, "real"), Valida(c.Raiz));
        var enlace = Path.Combine(c.Raiz, "anterior");
        PruebasSeguridad.CrearJunction(enlace, real);

        Assert.AreEqual(ResultadoDeCopia.NadaQueCopiar, MigracionDeDatos.Copiar(enlace, Path.Combine(c.Raiz, "nueva")));
    }

    // ───────── Guion de limpieza (sin administrador: contra carpetas y una clave de HKCU de prueba) ─────────

    private static (int Codigo, string Salida) CorrerGuion(string guion)
    {
        var inicio = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(guion)))
        { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        using var p = Process.Start(inicio)!;
        var salida = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, salida);
    }

    [TestMethod]
    public void ElGuionDeLimpiezaQuitaLosPermisosLaCopiaLaClaveYLosDatosAnteriores()
    {
        using var c = new CarpetaDePrueba();
        const string sidDelServicio = "S-1-5-80-1111111111-2222222222-3333333333-1444444444-1555555555";
        var clave = @"Software\LiberadorPrueba-" + Guid.NewGuid().ToString("N");
        var carpetaConPermiso = Directory.CreateDirectory(Path.Combine(c.Raiz, "OneDrive")).FullName;
        var programas = Path.Combine(c.Raiz, "ArchivosDePrograma", "Liberador OneDrive");
        Directory.CreateDirectory(Path.Combine(programas, "servicio"));
        File.WriteAllText(Path.Combine(programas, "servicio", "x.exe"), "x");
        var datos = Directory.CreateDirectory(Path.Combine(c.Raiz, "ProgramData", "LiberadorOneDrive")).FullName;
        File.WriteAllText(Path.Combine(datos, "settings.json"), "{}");
        var destino = Directory.CreateDirectory(Path.Combine(c.Raiz, "Destino")).FullName;

        var info = new DirectoryInfo(carpetaConPermiso);
        var seguridad = info.GetAccessControl();
        seguridad.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(new System.Security.Principal.SecurityIdentifier(sidDelServicio),
            System.Security.AccessControl.FileSystemRights.Modify, System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit,
            System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
        info.SetAccessControl(seguridad);
        Assert.IsTrue(AclTexto(carpetaConPermiso).Contains(sidDelServicio), "el permiso de prueba no se puso");
        using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(clave))
        {
            k.SetValue("CarpetasConPermiso", new[] { carpetaConPermiso, Path.Combine(c.Raiz, "ya-no-existe") }, Microsoft.Win32.RegistryValueKind.MultiString);
            k.SetValue("CuentaConPermiso", sidDelServicio);
        }
        try
        {
            var guion = ServicioAnterior.Guion("LiberadorServicioQueNoExiste", "HKCU:", clave, programas, datos, borrarDatos: true);
            var (codigo, salida) = CorrerGuion(guion);

            // La carpeta que ya no existe se saltea sin fallar; todo lo demás se quita.
            Assert.AreEqual(0, codigo, salida);
            Assert.IsFalse(AclTexto(carpetaConPermiso).Contains(sidDelServicio), "el permiso del servicio tiene que desaparecer");
            Assert.IsFalse(Directory.Exists(Path.Combine(programas, "servicio")));
            Assert.IsFalse(Directory.Exists(programas), "la carpeta de Liberador OneDrive queda vacía y se quita");
            Assert.IsFalse(Directory.Exists(datos));
            Assert.IsNull(Microsoft.Win32.Registry.CurrentUser.OpenSubKey(clave));
            Assert.IsTrue(Directory.Exists(destino));
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(clave, throwOnMissingSubKey: false);
        }
    }

    [TestMethod]
    public void ElGuionConservaLosDatosSiNoSePideBorrarlosYNoSigueUnJunction()
    {
        using var c = new CarpetaDePrueba();
        var clave = @"Software\LiberadorPrueba-" + Guid.NewGuid().ToString("N");
        var programas = Path.Combine(c.Raiz, "ArchivosDePrograma", "Liberador OneDrive");
        var ajena = Directory.CreateDirectory(Path.Combine(c.Raiz, "ajena")).FullName;
        File.WriteAllText(Path.Combine(ajena, "importante.txt"), "no se toca");
        Directory.CreateDirectory(programas);
        PruebasSeguridad.CrearJunction(Path.Combine(programas, "servicio"), ajena); // alguien cambió la carpeta por un enlace
        var datos = Directory.CreateDirectory(Path.Combine(c.Raiz, "ProgramData", "LiberadorOneDrive")).FullName;
        File.WriteAllText(Path.Combine(datos, "settings.json"), "{}");

        var (codigo, salida) = CorrerGuion(ServicioAnterior.Guion("LiberadorServicioQueNoExiste", "HKCU:", clave, programas, datos, borrarDatos: false));

        Assert.AreEqual(0, codigo, salida);
        Assert.IsFalse(Directory.Exists(Path.Combine(programas, "servicio")), "el enlace se quita");
        Assert.IsTrue(File.Exists(Path.Combine(ajena, "importante.txt")), "lo que había detrás del enlace no se toca");
        Assert.IsTrue(File.Exists(Path.Combine(datos, "settings.json")), "sin borrarDatos, la carpeta anterior se conserva");
    }

    [TestMethod]
    public void ElGuionNoTieneErroresDeSintaxis()
    {
        var guion = ServicioAnterior.Guion("LiberadorOneDrive", "HKLM:", AppPaths.ClaveRegistroAnterior,
            AppPaths.CarpetaProgramasAnterior, AppPaths.CarpetaDatosAnterior, borrarDatos: true);
        var (codigo, salida) = CorrerGuion(
            "$e = $null; [void][System.Management.Automation.Language.Parser]::ParseInput([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('" +
            Convert.ToBase64String(Encoding.UTF8.GetBytes(guion)) + "')), [ref]$null, [ref]$e); $e.Count; exit 0");
        Assert.AreEqual(0, codigo);
        Assert.AreEqual("0", salida.Trim(), "errores de sintaxis en el guion");
        Assert.IsTrue(Encoding.Unicode.GetByteCount(guion) * 4 / 3 < 16000, "el guion tiene que entrar en la línea de comandos");
    }

    private static string AclTexto(string carpeta)
    {
        var inicio = new ProcessStartInfo("icacls.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        inicio.ArgumentList.Add(carpeta);
        using var p = Process.Start(inicio)!;
        var texto = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return texto;
    }
}
