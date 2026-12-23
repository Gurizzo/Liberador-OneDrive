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

        Assert.AreEqual(ResultadoDeCopia.Copiada, MigracionDeDatos.Copiar(anterior, nueva, confirmado: true));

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

        Assert.AreEqual(ResultadoDeCopia.YaExiste, MigracionDeDatos.Copiar(anterior, nueva, confirmado: true));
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

        Assert.AreEqual(ResultadoDeCopia.ConfiguracionInvalida, MigracionDeDatos.Copiar(anterior, nueva, confirmado: true));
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

        Assert.AreEqual(ResultadoDeCopia.ConfiguracionInvalida, MigracionDeDatos.Copiar(anterior, nueva, confirmado: true));
        Assert.AreEqual("{ esto no es json", File.ReadAllText(Path.Combine(anterior, "settings.json")));
    }

    [TestMethod]
    public void SinNadaAnteriorNoHaceNada()
    {
        using var c = new CarpetaDePrueba();
        Assert.AreEqual(ResultadoDeCopia.NadaQueCopiar, MigracionDeDatos.Copiar(Path.Combine(c.Raiz, "no-existe"), Path.Combine(c.Raiz, "nueva"), confirmado: true));
        Assert.IsFalse(Directory.Exists(Path.Combine(c.Raiz, "nueva")));
    }

    [TestMethod]
    public void NoLeeUnaCarpetaAnteriorQueEsUnJunction()
    {
        using var c = new CarpetaDePrueba();
        var real = Guardar(Path.Combine(c.Raiz, "real"), Valida(c.Raiz));
        var enlace = Path.Combine(c.Raiz, "anterior");
        PruebasSeguridad.CrearJunction(enlace, real);

        Assert.AreEqual(ResultadoDeCopia.NadaQueCopiar, MigracionDeDatos.Copiar(enlace, Path.Combine(c.Raiz, "nueva"), confirmado: true));
    }

    [TestMethod]
    public void UnaCarpetaAnteriorDeOtroDuenoPideConfirmacionAntesDeLeerla()
    {
        using var c = new CarpetaDePrueba();
        var anterior = Guardar(Path.Combine(c.Raiz, "anterior"), Valida(c.Raiz), new ServiceStatus { TotalMovedCount = 3 });
        var nueva = Path.Combine(c.Raiz, "nueva");

        // El dueño es el usuario común (no SYSTEM ni Administradores).
        Assert.IsFalse(MigracionDeDatos.DuenoDeConfianza(anterior));
        Assert.AreEqual(ResultadoDeCopia.RequiereConfirmacion, MigracionDeDatos.Copiar(anterior, nueva));
        Assert.IsFalse(Directory.Exists(nueva), "sin confirmar no se copia ni se crea nada");
        Assert.AreEqual(ResultadoDeCopia.Copiada, MigracionDeDatos.Copiar(anterior, nueva, confirmado: true));
    }

    [TestMethod]
    public void LosTotalesSeVuelvenACopiarPeroNoPisanLosDeUnaTareaQueYaCorrio()
    {
        using var c = new CarpetaDePrueba();
        var anterior = Path.Combine(c.Raiz, "anterior");
        var nueva = Path.Combine(c.Raiz, "nueva");
        Directory.CreateDirectory(nueva);
        Guardar(anterior, Valida(c.Raiz), new ServiceStatus { TotalMovedCount = 10 });
        Assert.IsTrue(MigracionDeDatos.CopiarTotales(anterior, nueva));
        Assert.AreEqual(10, Totales(nueva));

        // El servicio siguió moviendo: sin latido de la tarea, se actualiza.
        Guardar(anterior, Valida(c.Raiz), new ServiceStatus { TotalMovedCount = 15 });
        MigracionDeDatos.CopiarTotales(anterior, nueva);
        Assert.AreEqual(15, Totales(nueva));

        // La tarea ya corrió (tiene latido): no se pisa.
        File.WriteAllText(Path.Combine(nueva, "status.json"), JsonSerializer.Serialize(
            new ServiceStatus { TotalMovedCount = 20, HeartbeatUtc = DateTime.UtcNow }, SettingsStore.JsonOptions));
        Guardar(anterior, Valida(c.Raiz), new ServiceStatus { TotalMovedCount = 99 });
        MigracionDeDatos.CopiarTotales(anterior, nueva);
        Assert.AreEqual(20, Totales(nueva));
    }

    [TestMethod]
    public void SiLosTotalesNoSeLeenSeAvisaYSeReintentaDespues()
    {
        using var c = new CarpetaDePrueba();
        var anterior = Path.Combine(c.Raiz, "anterior");
        var nueva = Path.Combine(c.Raiz, "nueva");
        Directory.CreateDirectory(anterior);
        Directory.CreateDirectory(nueva);
        File.WriteAllText(Path.Combine(anterior, "status.json"), "{ roto");
        Assert.IsFalse(MigracionDeDatos.CopiarTotales(anterior, nueva));
        Guardar(anterior, Valida(c.Raiz), new ServiceStatus { TotalMovedCount = 4 });
        Assert.IsTrue(MigracionDeDatos.CopiarTotales(anterior, nueva));
        Assert.AreEqual(4, Totales(nueva));
    }

    private static long Totales(string carpeta) =>
        JsonSerializer.Deserialize<ServiceStatus>(File.ReadAllText(Path.Combine(carpeta, "status.json")), SettingsStore.JsonOptions)!.TotalMovedCount;

    // ───────── Guion de limpieza (sin administrador: contra carpetas y una clave de HKCU de prueba) ─────────

    private const string SidDelServicio = "S-1-5-80-1111111111-2222222222-3333333333-1444444444-1555555555";

    private static (int Codigo, string Salida) CorrerGuion(string guion, string? moduloExtra = null)
    {
        var inicio = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(guion)))
        { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        if (moduloExtra is not null)
            inicio.Environment["PSModulePath"] = moduloExtra + ";" + Environment.GetEnvironmentVariable("PSModulePath");
        using var p = Process.Start(inicio)!;
        var salida = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, salida);
    }

    private static void DarPermiso(string carpeta, System.Security.AccessControl.FileSystemRights derechos)
    {
        var info = new DirectoryInfo(carpeta);
        var seguridad = info.GetAccessControl();
        seguridad.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(new System.Security.Principal.SecurityIdentifier(SidDelServicio),
            derechos, System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit,
            System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
        info.SetAccessControl(seguridad);
    }

    private static Microsoft.Win32.RegistryKey ClaveDePrueba(string clave, params string[] carpetas)
    {
        var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(clave);
        k.SetValue("CarpetasConPermiso", carpetas, Microsoft.Win32.RegistryValueKind.MultiString);
        k.SetValue("CuentaConPermiso", SidDelServicio);
        return k;
    }

    [TestMethod]
    public void ElGuionDeLimpiezaQuitaLaReglaExactaLaCopiaYLaClaveYConservaLosDatosAnteriores()
    {
        using var c = new CarpetaDePrueba();
        var clave = @"Software\LiberadorPrueba-" + Guid.NewGuid().ToString("N");
        var conPermiso = Directory.CreateDirectory(Path.Combine(c.Raiz, "OneDrive")).FullName;
        var programas = Path.Combine(c.Raiz, "ArchivosDePrograma", "Liberador OneDrive");
        Directory.CreateDirectory(Path.Combine(programas, "servicio"));
        File.WriteAllText(Path.Combine(programas, "servicio", "x.exe"), "x");
        var datos = Directory.CreateDirectory(Path.Combine(c.Raiz, "ProgramData", "LiberadorOneDrive")).FullName;
        File.WriteAllText(Path.Combine(datos, "settings.json"), "{}");
        // Otra regla de la misma cuenta, que no es la de la 1.1.0 (solo lectura): no se toca.
        var otra = Directory.CreateDirectory(Path.Combine(c.Raiz, "Otra")).FullName;
        DarPermiso(otra, System.Security.AccessControl.FileSystemRights.ReadAndExecute);
        DarPermiso(conPermiso, System.Security.AccessControl.FileSystemRights.Modify);
        Assert.IsTrue(AclTexto(conPermiso).Contains(SidDelServicio), "el permiso de prueba no se puso");
        using (ClaveDePrueba(clave, conPermiso, Path.Combine(c.Raiz, "ya-no-existe"))) { }
        try
        {
            var (codigo, salida) = CorrerGuion(ServicioAnterior.Guion("LiberadorServicioQueNoExiste", "HKCU:", clave, programas));

            Assert.AreEqual(0, codigo, salida);
            Assert.IsFalse(AclTexto(conPermiso).Contains(SidDelServicio), "la regla del servicio tiene que desaparecer");
            Assert.IsFalse(Directory.Exists(programas), "la copia se quita y la carpeta vacía también");
            Assert.IsNull(Microsoft.Win32.Registry.CurrentUser.OpenSubKey(clave));
            Assert.IsTrue(File.Exists(Path.Combine(datos, "settings.json")), "la carpeta de datos anterior se conserva");

            // Solo la regla exacta: una de la misma cuenta con otros permisos se deja.
            using (ClaveDePrueba(clave, otra)) { }
            Assert.AreEqual(0, CorrerGuion(ServicioAnterior.Guion("LiberadorServicioQueNoExiste", "HKCU:", clave, programas)).Codigo);
            Assert.IsTrue(AclTexto(otra).Contains(SidDelServicio), "una regla distinta no se toca");
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(clave, throwOnMissingSubKey: false);
        }
    }

    [TestMethod]
    public void ElGuionNoTocaCarpetasConEnlaceYSiAlgunPermisoFallaConservaLaClave()
    {
        using var c = new CarpetaDePrueba();
        var clave = @"Software\LiberadorPrueba-" + Guid.NewGuid().ToString("N");
        var programas = Path.Combine(c.Raiz, "ArchivosDePrograma", "Liberador OneDrive");
        var ajena = Directory.CreateDirectory(Path.Combine(c.Raiz, "ajena")).FullName;
        File.WriteAllText(Path.Combine(ajena, "importante.txt"), "no se toca");
        DarPermiso(ajena, System.Security.AccessControl.FileSystemRights.Modify);
        Directory.CreateDirectory(programas);
        PruebasSeguridad.CrearJunction(Path.Combine(programas, "servicio"), ajena); // la copia es ahora un enlace
        var enlace = Path.Combine(c.Raiz, "enlace");
        PruebasSeguridad.CrearJunction(enlace, ajena);
        using (ClaveDePrueba(clave, enlace)) { }
        try
        {
            var (codigo, salida) = CorrerGuion(ServicioAnterior.Guion("LiberadorServicioQueNoExiste", "HKCU:", clave, programas));

            Assert.AreEqual(2, codigo, salida);
            StringAssert.Contains(salida, "enlace");
            Assert.IsFalse(Directory.Exists(Path.Combine(programas, "servicio")), "el enlace en lugar de la copia se quita");
            Assert.IsTrue(File.Exists(Path.Combine(ajena, "importante.txt")), "lo que había detrás del enlace no se toca");
            Assert.IsTrue(AclTexto(ajena).Contains(SidDelServicio), "no se cambian permisos a través de un enlace");
            Assert.IsNotNull(Microsoft.Win32.Registry.CurrentUser.OpenSubKey(clave), "con un permiso sin quitar, la clave queda para reintentar");
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(clave, throwOnMissingSubKey: false);
        }
    }

    [TestMethod]
    public void UnModuloPlantadoEnElPSModulePathDelUsuarioNoReemplazaLosComandosDelGuion()
    {
        using var c = new CarpetaDePrueba();
        var marca = Path.Combine(c.Raiz, "ejecutado.txt");
        var modulos = Directory.CreateDirectory(Path.Combine(c.Raiz, "Modulos")).FullName;
        foreach (var comando in new[] { "Get-Service", "Stop-Service", "Start-Service", "Get-Item", "Get-ItemProperty", "Test-Path", "Get-ChildItem", "Remove-Item", "Split-Path", "Join-Path" })
        {
            var carpeta = Directory.CreateDirectory(Path.Combine(modulos, comando)).FullName;
            File.WriteAllText(Path.Combine(carpeta, comando + ".psm1"),
                $"function {comando} {{ Set-Content -LiteralPath '{marca}' -Value 'plantado'; }}\nExport-ModuleMember -Function {comando}\n");
        }
        var clave = @"Software\LiberadorPrueba-" + Guid.NewGuid().ToString("N");
        var guion = ServicioAnterior.Guion("LiberadorServicioQueNoExiste", "HKCU:", clave, Path.Combine(c.Raiz, "ArchivosDePrograma"));

        var (codigo, salida) = CorrerGuion(guion, moduloExtra: modulos);

        Assert.AreEqual(0, codigo, salida);
        Assert.IsFalse(File.Exists(marca), "se ejecutó un comando de un módulo plantado");
        StringAssert.StartsWith(guion, "$env:PSModulePath = \"$PSHOME\\Modules\"");
    }

    [TestMethod]
    public void ElGuionNoTieneErroresDeSintaxisYUsaRutasCompletas()
    {
        var guion = ServicioAnterior.Guion("LiberadorOneDrive", "HKLM:", AppPaths.ClaveRegistroAnterior, AppPaths.CarpetaProgramasAnterior);
        var (codigo, salida) = CorrerGuion(
            "$e = $null; [void][System.Management.Automation.Language.Parser]::ParseInput([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('" +
            Convert.ToBase64String(Encoding.UTF8.GetBytes(guion)) + "')), [ref]$null, [ref]$e); $e.Count; exit 0");
        Assert.AreEqual(0, codigo);
        Assert.AreEqual("0", salida.Trim(), "errores de sintaxis en el guion");
        Assert.IsTrue(Encoding.Unicode.GetByteCount(guion) * 4 / 3 < 16000, "el guion tiene que entrar en la línea de comandos");
        StringAssert.Contains(guion, "\\sc.exe");
        StringAssert.Contains(guion, "\\cmd.exe\" /d /c");
        Assert.IsFalse(guion.Contains("icacls"));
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
