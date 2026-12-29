using System.Diagnostics;
using System.Text;
using System.Text.Json;
using LiberadorOneDrive.Core;

namespace LiberadorOneDrive.Pruebas;

/// <summary>Migración desde la 1.0.0/1.1.0: la configuración y los totales se copian; el guion de limpieza quita lo viejo.</summary>
[TestClass]
public class PruebasMigracion
{
    private string _datosAnteriores = "";

    // Los registros y el estado que escribe el código van a una carpeta de prueba, nunca a la configuración real.
    [TestInitialize]
    public void AislarDatos()
    {
        _datosAnteriores = AppPaths.DataDir;
        AppPaths.UseDataDir(Path.Combine(Path.GetTempPath(), "liberador-pruebas", "datos-" + Guid.NewGuid().ToString("N")));
    }

    [TestCleanup]
    public void RestaurarDatos()
    {
        var usada = AppPaths.DataDir;
        AppPaths.UseDataDir(_datosAnteriores);
        try { Directory.Delete(usada, recursive: true); } catch { /* ignorado */ }
    }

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

        // El dueño es el usuario común (no SYSTEM ni Administradores), también si la prueba corre elevada (CI).
        var info = new DirectoryInfo(anterior);
        var seguridad = info.GetAccessControl();
        seguridad.SetOwner(System.Security.Principal.WindowsIdentity.GetCurrent().User!);
        info.SetAccessControl(seguridad);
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
    public void UnStatusDeLaTareaQueNoSePuedeLeerAhoraNoSePisaConLosTotalesViejos()
    {
        using var c = new CarpetaDePrueba();
        var anterior = Path.Combine(c.Raiz, "anterior");
        var nueva = Path.Combine(c.Raiz, "nueva");
        Directory.CreateDirectory(nueva);
        Guardar(anterior, Valida(c.Raiz), new ServiceStatus { TotalMovedCount = 99 });
        var destino = Path.Combine(nueva, "status.json");
        File.WriteAllText(destino, JsonSerializer.Serialize(new ServiceStatus { TotalMovedCount = 20, HeartbeatUtc = DateTime.UtcNow }, SettingsStore.JsonOptions));
        // Abierto para escribir y sin permitir leer: se puede pisar pero no leer (como una escritura de la tarea en curso).
        using (new FileStream(destino, FileMode.Open, FileAccess.Write, FileShare.Write))
        {
            Assert.IsTrue(MigracionDeDatos.CopiarTotales(anterior, nueva));
        }
        Assert.AreEqual(20, Totales(nueva), "no se pisa un archivo de la tarea que no se pudo leer");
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

    // ───────── Raíz de sincronización de la nube (OneDrive la marca como punto de reanálisis, pero no es un enlace) ─────────

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct CfRegistro
    {
        public uint Tam; public string Proveedor; public string Version;
        public IntPtr Identidad; public uint LongIdentidad; public IntPtr IdArchivo; public uint LongIdArchivo; public Guid IdProveedor;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct CfPoliticas
    {
        public uint Tam; public ushort HidratacionPrimaria, HidratacionModificador, PoblacionPrimaria, PoblacionModificador;
        public uint EnSincronia, EnlacesDuros, GestionDeMarcadores;
    }

    [System.Runtime.InteropServices.DllImport("cldapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int CfRegisterSyncRoot(string ruta, ref CfRegistro registro, ref CfPoliticas politicas, uint banderas);

    [System.Runtime.InteropServices.DllImport("cldapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int CfUnregisterSyncRoot(string ruta);

    [System.Runtime.InteropServices.DllImport("cldapi.dll")]
    private static extern int CfConvertToPlaceholder(Microsoft.Win32.SafeHandles.SafeFileHandle archivo, byte[] identidad, uint largo, uint banderas, IntPtr usn, IntPtr superpuesto);

    /// <summary>Convierte la carpeta en marcador de posición de la nube: lo que hace OneDrive con su raíz (punto de reanálisis que no es un enlace).</summary>
    [System.Runtime.InteropServices.DllImport("cldapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int CfConnectSyncRoot(string ruta, long[] callbacks, IntPtr contexto, uint banderas, out long llave);

    [System.Runtime.InteropServices.DllImport("cldapi.dll")]
    private static extern int CfDisconnectSyncRoot(long llave);

    private static int ConvertirEnMarcador(string carpeta)
    {
        using var h = File.OpenHandle(carpeta, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete, (FileOptions)0x02000000 /* FILE_FLAG_BACKUP_SEMANTICS */);
        return CfConvertToPlaceholder(h, new byte[] { 1 }, 1, 1 /* MARK_IN_SYNC */, IntPtr.Zero, IntPtr.Zero);
    }

    private static string[] CarpetasPendientes() => ServicioAnterior.PermisosPendientesDeQuitar().ToArray();

    [TestMethod]
    public void ElGuionSoloQuitaElServicioSuCopiaYSuClaveYNoTocaPermisosNiDatos()
    {
        using var c = new CarpetaDePrueba();
        var clave = @"Software\LiberadorPrueba-" + Guid.NewGuid().ToString("N");
        var conPermiso = Directory.CreateDirectory(Path.Combine(c.Raiz, "OneDrive")).FullName;
        var programas = Path.Combine(c.Raiz, "ArchivosDePrograma", "Liberador OneDrive");
        Directory.CreateDirectory(Path.Combine(programas, "servicio"));
        File.WriteAllText(Path.Combine(programas, "servicio", "x.exe"), "x");
        var datos = Directory.CreateDirectory(Path.Combine(c.Raiz, "ProgramData", "LiberadorOneDrive")).FullName;
        File.WriteAllText(Path.Combine(datos, "settings.json"), "{}");
        DarPermiso(conPermiso, System.Security.AccessControl.FileSystemRights.Modify);
        using (ClaveDePrueba(clave, conPermiso)) { }
        try
        {
            var (codigo, salida) = CorrerGuion(ServicioAnterior.Guion("LiberadorServicioQueNoExiste", "HKCU:", clave, programas));

            Assert.AreEqual(0, codigo, salida);
            Assert.IsFalse(Directory.Exists(programas), "la copia se quita y la carpeta vacía también");
            Assert.IsNull(Microsoft.Win32.Registry.CurrentUser.OpenSubKey(clave));
            Assert.IsTrue(AclTexto(conPermiso).Contains(SidDelServicio), "el guion elevado no cambia permisos");
            Assert.IsTrue(File.Exists(Path.Combine(datos, "settings.json")), "la carpeta de datos anterior se conserva");
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(clave, throwOnMissingSubKey: false);
        }
    }

    [TestMethod]
    public void ElGuionNoSigueUnEnlaceEnLugarDeLaCopiaDelServicio()
    {
        using var c = new CarpetaDePrueba();
        var clave = @"Software\LiberadorPrueba-" + Guid.NewGuid().ToString("N");
        var programas = Path.Combine(c.Raiz, "ArchivosDePrograma", "Liberador OneDrive");
        var ajena = Directory.CreateDirectory(Path.Combine(c.Raiz, "ajena")).FullName;
        File.WriteAllText(Path.Combine(ajena, "importante.txt"), "no se toca");
        Directory.CreateDirectory(programas);
        PruebasSeguridad.CrearJunction(Path.Combine(programas, "servicio"), ajena);

        var (codigo, salida) = CorrerGuion(ServicioAnterior.Guion("LiberadorServicioQueNoExiste", "HKCU:", clave, programas));

        Assert.AreEqual(0, codigo, salida);
        Assert.IsFalse(Directory.Exists(Path.Combine(programas, "servicio")), "se quita el enlace");
        Assert.IsTrue(File.Exists(Path.Combine(ajena, "importante.txt")), "lo que había detrás no se toca");
    }

    [TestMethod]
    public void ElGuionNoContieneNadaQueCambiePermisosNiCompileCodigo()
    {
        var guion = ServicioAnterior.Guion("LiberadorOneDrive", "HKLM:", AppPaths.ClaveRegistroAnterior, AppPaths.CarpetaProgramasAnterior);
        foreach (var prohibido in new[] { "Add-Type", "SetAccessControl", "GetAccessControl", "RemoveAccessRule", "icacls", "CreateFile" })
            Assert.IsFalse(guion.Contains(prohibido), prohibido);
    }

    [TestMethod]
    public void SiSeCancelaElAvisoDeWindowsNoSeCambiaNingunPermisoYLaListaQuedaParaReintentar()
    {
        using var c = new CarpetaDePrueba();
        var clave = @"Software\LiberadorPrueba-" + Guid.NewGuid().ToString("N");
        var carpeta = Directory.CreateDirectory(Path.Combine(c.Raiz, "OneDrive")).FullName;
        DarPermiso(carpeta, System.Security.AccessControl.FileSystemRights.Modify);
        using (ClaveDePrueba(clave, carpeta)) { }
        try
        {
            var (codigo, sinQuitar) = ServicioAnterior.Limpiar(() => ServicioAnterior.SinPermiso, () => true, Microsoft.Win32.Registry.CurrentUser, clave);

            Assert.AreEqual(ServicioAnterior.SinPermiso, codigo);
            Assert.IsTrue(AclTexto(carpeta).Contains(SidDelServicio), "cancelar el aviso no cambia permisos");
            CollectionAssert.AreEqual(new[] { carpeta }, CarpetasPendientes(), "la lista queda guardada");
            Assert.AreEqual(1, sinQuitar.Count);

            // Reintento: servicio ausente y el guion salió bien → se quita sin elevar.
            var (codigo2, sinQuitar2) = ServicioAnterior.Limpiar(() => ServicioAnterior.Listo, () => false, Microsoft.Win32.Registry.CurrentUser, clave, soloSiNoEsAdmin: false);
            Assert.AreEqual(ServicioAnterior.Listo, codigo2);
            Assert.AreEqual(0, sinQuitar2.Count);
            Assert.IsFalse(AclTexto(carpeta).Contains(SidDelServicio), "la regla exacta se quita sin elevar");
            Assert.AreEqual(0, CarpetasPendientes().Length, "sin pendientes la lista se borra");
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(clave, throwOnMissingSubKey: false);
        }
    }

    [TestMethod]
    public void SiElServicioSigueActivoOElGuionFallaNoSeQuitaNingunPermiso()
    {
        using var c = new CarpetaDePrueba();
        var clave = @"Software\LiberadorPrueba-" + Guid.NewGuid().ToString("N");
        var carpeta = Directory.CreateDirectory(Path.Combine(c.Raiz, "OneDrive")).FullName;
        DarPermiso(carpeta, System.Security.AccessControl.FileSystemRights.Modify);
        using (ClaveDePrueba(clave, carpeta)) { }
        try
        {
            ServicioAnterior.Limpiar(() => ServicioAnterior.Listo, () => true, Microsoft.Win32.Registry.CurrentUser, clave);
            ServicioAnterior.Limpiar(() => ServicioAnterior.NoSeQuito, () => false, Microsoft.Win32.Registry.CurrentUser, clave);
            ServicioAnterior.Limpiar(() => ServicioAnterior.ReiniciadoSinQuitar, () => false, Microsoft.Win32.Registry.CurrentUser, clave);

            Assert.IsTrue(AclTexto(carpeta).Contains(SidDelServicio));
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(clave, throwOnMissingSubKey: false);
        }
    }

    [TestMethod]
    public void LosPermisosSeQuitanSoloConLaReglaExactaYNoSeSiguenEnlaces()
    {
        using var c = new CarpetaDePrueba();
        var clave = @"Software\LiberadorPrueba-" + Guid.NewGuid().ToString("N");
        var propia = Directory.CreateDirectory(Path.Combine(c.Raiz, "propia")).FullName;
        var otra = Directory.CreateDirectory(Path.Combine(c.Raiz, "otra")).FullName;
        var real = Directory.CreateDirectory(Path.Combine(c.Raiz, "real", "Xbox")).FullName;
        var enlace = Path.Combine(c.Raiz, "enlace");
        PruebasSeguridad.CrearJunction(enlace, Path.Combine(c.Raiz, "real"));
        DarPermiso(propia, System.Security.AccessControl.FileSystemRights.Modify);
        DarPermiso(otra, System.Security.AccessControl.FileSystemRights.ReadAndExecute);
        DarPermiso(real, System.Security.AccessControl.FileSystemRights.Modify);
        using (ClaveDePrueba(clave, propia, otra, Path.Combine(enlace, "Xbox"))) { }
        try
        {
            ServicioAnterior.GuardarListaDePermisos(Microsoft.Win32.Registry.CurrentUser, clave);
            var sinQuitar = ServicioAnterior.QuitarPermisosPendientes(soloSiNoEsAdmin: false);

            Assert.IsFalse(AclTexto(propia).Contains(SidDelServicio));
            Assert.IsTrue(AclTexto(otra).Contains(SidDelServicio), "otra regla de la misma cuenta no se toca");
            Assert.IsTrue(AclTexto(real).Contains(SidDelServicio), "detrás de un junction no se cambia nada");
            CollectionAssert.AreEqual(new[] { Path.Combine(enlace, "Xbox") }, sinQuitar, "la carpeta con enlace se informa para reintentar");
            CollectionAssert.AreEqual(new[] { Path.Combine(enlace, "Xbox") }, CarpetasPendientes(), "y queda en la lista");
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(clave, throwOnMissingSubKey: false);
        }
    }

    [TestMethod]
    public void UnaListaGuardadaAdulteradaNoSeUsa()
    {
        using var c = new CarpetaDePrueba();
        var victima = Directory.CreateDirectory(Path.Combine(c.Raiz, "victima")).FullName;
        DarPermiso(victima, System.Security.AccessControl.FileSystemRights.Modify);
        Directory.CreateDirectory(AppPaths.DataDir);
        var archivo = Path.Combine(AppPaths.DataDir, "permisos-pendientes.json");

        // Cuenta que no es una cuenta de servicio ni de usuario local: se descarta toda la lista.
        File.WriteAllText(archivo, JsonSerializer.Serialize(new { Cuenta = "S-1-1-0", Carpetas = new[] { victima } }));
        Assert.AreEqual(0, ServicioAnterior.QuitarPermisosPendientes(soloSiNoEsAdmin: false).Count);
        // Rutas con forma inválida o protegidas: se descartan.
        File.WriteAllText(archivo, JsonSerializer.Serialize(new { Cuenta = SidDelServicio, Carpetas = new[] { @"\\servidor\recurso", @"C:\Windows", "relativa" } }));
        Assert.AreEqual(0, CarpetasPendientes().Length);
        // Campos nulos o ausentes, SID mal formado o de un tipo no aceptado: se descarta sin lanzar excepciones.
        foreach (var json in new[]
        {
            "{\"Carpetas\":[\"C:\\\\x\"]}",
            "{\"Cuenta\":null,\"Carpetas\":[\"C:\\\\x\"]}",
            "{\"Cuenta\":\"" + SidDelServicio + "\"}",
            "{\"Cuenta\":\"" + SidDelServicio + "\",\"Carpetas\":null}",
            "{\"Cuenta\":\"S-1-5-21--\",\"Carpetas\":[\"C:\\\\x\"]}",
            "{\"Cuenta\":\"S-1-5-21-1\",\"Carpetas\":[\"C:\\\\x\"]}",
            "{\"Cuenta\":\"S-1-12-1-2-3-4\",\"Carpetas\":[\"C:\\\\x\"]}",
            "null",
            "[]",
        })
        {
            File.WriteAllText(archivo, json);
            Assert.AreEqual(0, CarpetasPendientes().Length, json);
            Assert.AreEqual(0, ServicioAnterior.QuitarPermisosPendientes(soloSiNoEsAdmin: false).Count, json);
        }
        // JSON roto: no se usa.
        File.WriteAllText(archivo, "{ roto");
        Assert.AreEqual(0, CarpetasPendientes().Length);
        Assert.IsTrue(AclTexto(victima).Contains(SidDelServicio));
    }

    [TestMethod]
    public void UnaUnidadDesconectadaDejaLaCarpetaPendienteYUnaCarpetaBorradaSeDaPorResuelta()
    {
        using var c = new CarpetaDePrueba();
        var clave = @"Software\LiberadorPrueba-" + Guid.NewGuid().ToString("N");
        var libres = "QRSTUVWXYZ".Where(l => !DriveInfo.GetDrives().Any(d => d.Name[0] == l)).ToArray();
        if (libres.Length == 0) Assert.Inconclusive("No hay letra de unidad libre.");
        var sinUnidad = libres[0] + @":\Xbox";
        var borrada = Path.Combine(c.Raiz, "ya-no-existe");
        using (ClaveDePrueba(clave, sinUnidad, borrada)) { }
        try
        {
            ServicioAnterior.GuardarListaDePermisos(Microsoft.Win32.Registry.CurrentUser, clave);
            var sinQuitar = ServicioAnterior.QuitarPermisosPendientes(soloSiNoEsAdmin: false);

            CollectionAssert.AreEqual(new[] { sinUnidad }, sinQuitar, "la unidad desconectada queda pendiente");
            CollectionAssert.AreEqual(new[] { sinUnidad }, CarpetasPendientes(), "y se conserva en la lista");
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(clave, throwOnMissingSubKey: false);
        }
    }

    [TestMethod]
    public void UnaCuentaDeUnTipoNoAceptadoNoGuardaListaNiTocaPermisos()
    {
        using var c = new CarpetaDePrueba();
        var clave = @"Software\LiberadorPrueba-" + Guid.NewGuid().ToString("N");
        var carpeta = Directory.CreateDirectory(Path.Combine(c.Raiz, "OneDrive")).FullName;
        using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(clave))
        {
            k.SetValue("CarpetasConPermiso", new[] { carpeta }, Microsoft.Win32.RegistryValueKind.MultiString);
            k.SetValue("CuentaConPermiso", "S-1-12-1-2-3-4");
        }
        try
        {
            ServicioAnterior.GuardarListaDePermisos(Microsoft.Win32.Registry.CurrentUser, clave);

            Assert.IsFalse(File.Exists(Path.Combine(AppPaths.DataDir, "permisos-pendientes.json")));
            Assert.AreEqual(0, ServicioAnterior.QuitarPermisosPendientes(soloSiNoEsAdmin: false).Count);
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(clave, throwOnMissingSubKey: false);
        }
    }

    [TestMethod]
    public void UnaCarpetaDentroDeUnaCarpetaDeLaNubeNoSeTomaPorEnlace()
    {
        using var c = new CarpetaDePrueba();
        var raiz = Directory.CreateDirectory(Path.Combine(c.Raiz, "NubePrueba")).FullName;
        var origen = Directory.CreateDirectory(Path.Combine(raiz, "Videos", "Xbox")).FullName; // antes de registrar: sin proveedor conectado no se pueden crear carpetas
        DarPermiso(origen, System.Security.AccessControl.FileSystemRights.Modify);
        var registro = new CfRegistro { Tam = (uint)System.Runtime.InteropServices.Marshal.SizeOf<CfRegistro>(), Proveedor = "PruebaLiberador", Version = "1.0", IdProveedor = Guid.NewGuid() };
        var politicas = new CfPoliticas { Tam = (uint)System.Runtime.InteropServices.Marshal.SizeOf<CfPoliticas>(), HidratacionPrimaria = 2, PoblacionPrimaria = 2 };
        var hr = CfRegisterSyncRoot(raiz, ref registro, ref politicas, 0);
        if (hr != 0) Assert.Inconclusive($"Este Windows no dejó registrar una raíz de sincronización (HRESULT 0x{hr:X8}).");
        var clave = @"Software\LiberadorPrueba-" + Guid.NewGuid().ToString("N");
        long? conectado = null;
        try
        {
            var hrConexion = CfConnectSyncRoot(raiz, new long[] { 0xFFFFFFFFL, 0 }, IntPtr.Zero, 0, out var llave);
            if (hrConexion != 0) Assert.Inconclusive($"No se pudo conectar la raíz de prueba (HRESULT 0x{hrConexion:X8}).");
            conectado = llave;
            var marcador = Path.Combine(raiz, "Videos"); // carpeta intermedia, entre la raíz y la de origen
            var conv = ConvertirEnMarcador(marcador);
            if (conv != 0) Assert.Inconclusive($"No se pudo convertir la carpeta en marcador de la nube (HRESULT 0x{conv:X8}).");
            Assert.IsTrue((File.GetAttributes(marcador) & FileAttributes.ReparsePoint) != 0, "la carpeta de la nube tiene que ser un punto de reanálisis, como la de OneDrive");
            using (ClaveDePrueba(clave, origen)) { }
            ServicioAnterior.GuardarListaDePermisos(Microsoft.Win32.Registry.CurrentUser, clave);

            var sinQuitar = ServicioAnterior.QuitarPermisosPendientes(soloSiNoEsAdmin: false);

            Assert.AreEqual(0, sinQuitar.Count);
            Assert.IsFalse(AclTexto(origen).Contains(SidDelServicio), "la regla se quita dentro de una carpeta de la nube");
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(clave, throwOnMissingSubKey: false);
            if (conectado is not null) CfDisconnectSyncRoot(conectado.Value);
            CfUnregisterSyncRoot(raiz);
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
