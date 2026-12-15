using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.RegularExpressions;
using LiberadorOneDrive.Core;

namespace LiberadorOneDrive.Pruebas;

/// <summary>
/// Servicio con cuenta virtual (NT SERVICE\LiberadorOneDrive): forma de las rutas, ruta real, permisos por handle
/// en la carpeta de datos y en las carpetas de origen y destino, huella del servicio y registros separados.
/// </summary>
[TestClass]
public class PruebasCuentaVirtual
{
    // Cuenta de prueba: un SID de servicio que no existe (sirve igual en una lista de permisos).
    private static readonly SecurityIdentifier Servicio = CuentaVirtual.Sid("LiberadorPruebaInexistente");

    // ───────── Forma de las rutas ─────────

    [TestMethod]
    [DataRow(@"C:\x")]
    [DataRow(@"e:\xbox multimedia\")]
    [DataRow(@"E:\One drive\OneDrive\Vídeos\Xbox Game DVR")]
    public void AceptaRutasLocales(string ruta) => Assert.IsTrue(RutasProtegidas.FormaValida(ruta));

    [TestMethod]
    [DataRow(@"\\servidor\recurso\clips")]
    [DataRow(@"\\?\C:\Windows")]
    [DataRow(@"\\.\C:\Windows")]
    [DataRow(@"\??\C:\Windows")]
    [DataRow(@"C:\carpeta::$INDEX_ALLOCATION")]
    [DataRow(@"C:\carpeta:flujo")]
    [DataRow(@"C:carpeta")]
    [DataRow(@"C:/carpeta")]
    [DataRow(@"carpeta")]
    [DataRow(@"C:\carpeta?")]
    [DataRow("")]
    public void RechazaRutasRaras(string ruta)
    {
        Assert.IsFalse(RutasProtegidas.FormaValida(ruta));
        Assert.IsTrue(Enlaces.TieneEnlace(ruta), "una ruta rara se trata como enlace: no se usa");
    }

    [TestMethod]
    public void LaConfiguracionRechazaRutasRaras()
    {
        using var carpeta = new CarpetaDePrueba();
        var s = PruebasSeguridad.ConfiguracionValida(carpeta.Raiz);
        s.Destination = @"\\?\" + s.Destination;
        Assert.IsTrue(s.Validate().Any(e => e.Contains("destino") && e.Contains(@"X:\carpeta")), string.Join(" | ", s.Validate()));

        s = PruebasSeguridad.ConfiguracionValida(carpeta.Raiz);
        s.VideosSource += "::$INDEX_ALLOCATION";
        Assert.IsTrue(s.Validate().Any(e => e.Contains("vídeos") && e.Contains(@"X:\carpeta")), string.Join(" | ", s.Validate()));

        s = PruebasSeguridad.ConfiguracionValida(carpeta.Raiz);
        s.ImagesSource = @"\\servidor\recurso\capturas";
        Assert.IsTrue(s.Validate().Any(e => e.Contains("imágenes")), string.Join(" | ", s.Validate()));
    }

    [TestMethod]
    public void UnaUnidadDeSubstNoEsLaRutaReal()
    {
        using var carpeta = new CarpetaDePrueba();
        var letra = Enumerable.Range('M', 14).Select(c => (char)c)
            .FirstOrDefault(c => !Directory.Exists(c + @":\"));
        if (letra == default) Assert.Inconclusive("no hay letras de unidad libres");
        Assert.AreEqual(0, Ejecutar("subst.exe", $"{letra}: \"{carpeta.Raiz}\""), "no se pudo crear la unidad de prueba");
        try
        {
            Assert.IsTrue(Enlaces.TieneEnlace(letra + @":\"), "la ruta real es otra carpeta");
            Assert.IsTrue(Enlaces.TieneEnlace(letra + @":\no-existe\todavia"));
        }
        finally
        {
            Ejecutar("subst.exe", $"{letra}: /d");
        }
        Assert.IsFalse(Enlaces.TieneEnlace(carpeta.Raiz), "la carpeta en sí es normal");
    }

    // ───────── Cuenta virtual ─────────

    [TestMethod]
    public void ElSidDeLaCuentaVirtualEsElDeWindows()
    {
        // «sc showsid» calcula el SID aunque el servicio no exista; no cambia nada.
        var salida = Salida("sc.exe", "showsid " + AppPaths.ServiceName);
        var sid = Regex.Match(salida, @"S-1-5-80(-\d+){5}").Value;
        Assert.AreEqual(sid, CuentaVirtual.Sid(AppPaths.ServiceName).Value);
        Assert.IsTrue(CuentaVirtual.Es(@"nt service\liberadoronedrive", AppPaths.ServiceName));
        Assert.IsFalse(CuentaVirtual.Es("LocalSystem", AppPaths.ServiceName));
    }

    // ───────── Carpeta de datos ─────────

    [TestMethod]
    public void LaCarpetaDeDatosSoloDejaEscribirAlServicioEnEstadoYRegistros()
    {
        using var carpeta = new CarpetaDePrueba();
        var datos = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "datos")).FullName;
        File.WriteAllText(Path.Combine(datos, "settings.json"), "{}");
        File.WriteAllText(Path.Combine(datos, "status.json.tmp"), "viejo");
        var logs = Directory.CreateDirectory(Path.Combine(datos, "logs")).FullName;
        File.WriteAllText(Path.Combine(logs, "servicio.log"), "linea");
        var ajena = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "ajena")).FullName;
        File.WriteAllText(Path.Combine(ajena, "importante.txt"), "no tocar");
        PruebasSeguridad.CrearJunction(Path.Combine(datos, "atajo"), ajena);
        var original = Path.Combine(carpeta.Raiz, "original.txt");
        File.WriteAllText(original, "no tocar");
        Assert.AreEqual(0, Ejecutar("cmd.exe", $"/c mklink /H \"{Path.Combine(logs, "actividad.log")}\" \"{original}\""));

        try
        {
            PermisosDeDatos.Proteger(datos, Servicio, cambiarDueno: false);

            Assert.IsFalse(Directory.Exists(Path.Combine(datos, "atajo")), "el junction se quita");
            Assert.IsTrue(File.Exists(Path.Combine(ajena, "importante.txt")), "lo de detrás del junction queda");
            Assert.IsFalse(File.Exists(Path.Combine(logs, "actividad.log")), "el enlace duro se quita");
            Assert.AreEqual("no tocar", File.ReadAllText(original), "el archivo enlazado queda");
            Assert.IsFalse(File.Exists(Path.Combine(datos, "status.json.tmp")), "el temporal viejo se quita");
            Assert.IsTrue(File.Exists(Path.Combine(datos, "status.json")), "status.json queda creado para el servicio");

            var raiz = new DirectoryInfo(datos).GetAccessControl();
            Assert.IsTrue(raiz.AreAccessRulesProtected, "no hereda permisos de la carpeta de arriba");
            Assert.IsFalse(PermisosDeDatos.PuedeEscribir(raiz, Servicio), "el servicio no crea nada en la carpeta principal");
            Assert.IsFalse(PermisosDeDatos.OtrosPuedenEscribir(raiz, Servicio));
            Assert.IsFalse(raiz.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                .Any(r => ((SecurityIdentifier)r.IdentityReference).IsWellKnown(WellKnownSidType.AuthenticatedUserSid)));

            var settings = new FileInfo(Path.Combine(datos, "settings.json")).GetAccessControl();
            Assert.IsFalse(PermisosDeDatos.PuedeEscribir(settings, Servicio), "la configuración es de solo lectura para el servicio");
            Assert.IsTrue(settings.GetAccessRules(false, true, typeof(SecurityIdentifier)).Count > 0, "hereda los permisos de la carpeta");
            Assert.IsFalse(PermisosDeDatos.OtrosPuedenEscribir(settings, Servicio));

            Assert.IsTrue(PermisosDeDatos.PuedeEscribir(new FileInfo(Path.Combine(datos, "status.json")).GetAccessControl(), Servicio));
            Assert.IsTrue(PermisosDeDatos.PuedeEscribir(new DirectoryInfo(logs).GetAccessControl(), Servicio));
            Assert.IsTrue(PermisosDeDatos.PuedeEscribir(new FileInfo(Path.Combine(logs, "servicio.log")).GetAccessControl(), Servicio),
                "lo de adentro de logs hereda el permiso");
        }
        finally
        {
            DevolverPermisos(datos);
        }
    }

    [TestMethod]
    public void SiLaCarpetaDeDatosEsUnJunctionSeRecreaYNoSeUsaElDestino()
    {
        using var carpeta = new CarpetaDePrueba();
        var ajena = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "ajena")).FullName;
        File.WriteAllText(Path.Combine(ajena, "settings.json"), "{\"Destination\": \"C:\\\\elegida-por-otro\"}");
        var datos = Path.Combine(carpeta.Raiz, "datos");
        PruebasSeguridad.CrearJunction(datos, ajena);

        // Mientras es un enlace, la configuración ni se lee ni se guarda.
        var anterior = AppPaths.DataDir;
        AppPaths.UseDataDir(datos);
        try
        {
            Assert.AreNotEqual(@"C:\elegida-por-otro", SettingsStore.Load().Destination);
            Assert.ThrowsExactly<IOException>(() => SettingsStore.Save(new Settings()));
        }
        finally
        {
            AppPaths.UseDataDir(anterior);
        }

        try
        {
            PermisosDeDatos.Proteger(datos, Servicio, cambiarDueno: false);
            Assert.IsFalse(Enlaces.EsEnlace(datos), "el junction se quitó y quedó una carpeta de verdad");
            Assert.IsTrue(new DirectoryInfo(datos).GetAccessControl().AreAccessRulesProtected);
            Assert.IsTrue(File.Exists(Path.Combine(ajena, "settings.json")), "lo de detrás del enlace no se toca");
            Assert.IsFalse(new DirectoryInfo(ajena).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>().Any(r => r.IdentityReference.Equals(Servicio)), "ni sus permisos");
        }
        finally
        {
            DevolverPermisos(datos);
        }
    }

    [TestMethod]
    public void UnaCarpetaDeDatosAbiertaSeApartaYUnHandleViejoNoLlegaALaNueva()
    {
        using var carpeta = new CarpetaDePrueba();
        var datos = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "datos")).FullName;
        AbrirATodos(datos); // como la dejaba la v1.0.0 (o como la deja otro usuario que la creó antes)
        var config = PruebasSeguridad.ConfiguracionValida(carpeta.Raiz);
        File.WriteAllText(Path.Combine(datos, "settings.json"), JsonSerializer.Serialize(config, SettingsStore.JsonOptions));

        // El dueño de la carpeta deja abierto un handle con permiso para cambiar la seguridad (WRITE_DAC).
        using var handleViejo = ManejoSeguro.AbrirSinSeguir(datos, ManejoSeguro.LeerPermisos | ManejoSeguro.CambiarPermisos)!;
        try
        {
            var resultado = PermisosDeDatos.Proteger(datos, Servicio, cambiarDueno: false);
            Assert.IsNotNull(resultado.Apartada);
            Assert.IsTrue(resultado.ConfiguracionCopiada);
            Assert.AreEqual(ManejoSeguro.RutaLarga(resultado.Apartada), ManejoSeguro.RutaFinal(handleViejo), ignoreCase: true,
                "el handle viejo quedó apuntando a la carpeta apartada");

            // Con ese handle se abre la carpeta a todos: la nueva no cambia.
            ManejoSeguro.AplicarSeguridad(handleViejo, ManejoSeguro.CrearAcl(
                (new SecurityIdentifier(WellKnownSidType.WorldSid, null), FileSystemRights.FullControl, true)), protegida: false);
            var nueva = new DirectoryInfo(datos).GetAccessControl();
            Assert.IsTrue(nueva.AreAccessRulesProtected);
            Assert.IsFalse(PermisosDeDatos.OtrosPuedenEscribir(nueva, Servicio));

            var copiada = JsonSerializer.Deserialize<Settings>(File.ReadAllText(Path.Combine(datos, "settings.json")), SettingsStore.JsonOptions)!;
            Assert.AreEqual(config.Destination, copiada.Destination);
            Assert.AreEqual(config.VideosSource, copiada.VideosSource);

            // Ya cerrada, la próxima vez no se aparta nada.
            Assert.IsNull(PermisosDeDatos.Proteger(datos, Servicio, cambiarDueno: false).Apartada);
        }
        finally
        {
            DevolverPermisos(datos);
        }
    }

    [TestMethod]
    public void DeUnaCarpetaApartadaNoSeCopiaUnaConfiguracionNoValida()
    {
        using var carpeta = new CarpetaDePrueba();
        var datos = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "datos")).FullName;
        AbrirATodos(datos);
        var config = PruebasSeguridad.ConfiguracionValida(carpeta.Raiz);
        config.Destination = @"C:\Windows\Liberador";
        File.WriteAllText(Path.Combine(datos, "settings.json"), JsonSerializer.Serialize(config, SettingsStore.JsonOptions));
        try
        {
            var resultado = PermisosDeDatos.Proteger(datos, Servicio, cambiarDueno: false);
            Assert.IsNotNull(resultado.Apartada);
            Assert.IsFalse(resultado.ConfiguracionCopiada);
            Assert.IsFalse(File.Exists(Path.Combine(datos, "settings.json")));
        }
        finally
        {
            DevolverPermisos(datos);
        }
    }

    [TestMethod]
    public void SiLaCarpetaAbiertaNoSePuedeApartarNoSeUsa()
    {
        using var carpeta = new CarpetaDePrueba();
        var datos = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "datos")).FullName;
        AbrirATodos(datos);
        using (new FileStream(Path.Combine(datos, "abierto.txt"), FileMode.Create, FileAccess.Write, FileShare.None))
            Assert.ThrowsExactly<IOException>(() => PermisosDeDatos.Proteger(datos, Servicio, cambiarDueno: false));
        Assert.IsTrue(File.Exists(Path.Combine(datos, "abierto.txt")), "quedó como estaba");
        Assert.IsTrue(PermisosDeDatos.OtrosPuedenEscribir(new DirectoryInfo(datos).GetAccessControl(), Servicio),
            "no se cerró en el lugar");
    }

    [TestMethod]
    public void SiElPadreDeLaCarpetaDeDatosEsUnEnlaceNoSeTocaNada()
    {
        using var carpeta = new CarpetaDePrueba();
        var ajena = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "ajena")).FullName;
        var padre = Path.Combine(carpeta.Raiz, "ProgramData-falso");
        PruebasSeguridad.CrearJunction(padre, ajena);
        Assert.ThrowsExactly<IOException>(() => PermisosDeDatos.Proteger(Path.Combine(padre, "LiberadorOneDrive"), Servicio, cambiarDueno: false));
        Assert.AreEqual(0, Directory.EnumerateFileSystemEntries(ajena).Count());
    }

    // ───────── Carpetas de origen y destino ─────────

    [TestMethod]
    public void DaYQuitaElPermisoDelServicioEnUnaCarpeta()
    {
        using var carpeta = new CarpetaDePrueba();
        var clips = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "Clips")).FullName;
        File.WriteAllText(Path.Combine(clips, "clip.mp4"), "clip");
        // Una regla que ya tenía la cuenta (puesta por otro) no se toca al quitar la nuestra.
        var seguridad = new DirectoryInfo(clips).GetAccessControl();
        seguridad.AddAccessRule(new FileSystemAccessRule(Servicio, FileSystemRights.ReadAndExecute, AccessControlType.Allow));
        new DirectoryInfo(clips).SetAccessControl(seguridad);

        Assert.IsTrue(PermisosDeCarpetas.Conceder(clips, Servicio));
        Assert.IsFalse(PermisosDeCarpetas.Conceder(clips, Servicio), "la segunda vez no cambia nada");
        Assert.IsTrue(PermisosDeDatos.PuedeEscribir(new DirectoryInfo(clips).GetAccessControl(), Servicio));
        var delArchivo = new FileInfo(Path.Combine(clips, "clip.mp4")).GetAccessControl()
            .GetAccessRules(false, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>();
        Assert.IsTrue(delArchivo.Any(r => r.IdentityReference.Equals(Servicio)), "los archivos que ya estaban lo heredan");

        Assert.IsTrue(PermisosDeCarpetas.Quitar(clips, Servicio));
        Assert.IsFalse(PermisosDeCarpetas.Quitar(clips, Servicio));
        var reglas = new DirectoryInfo(clips).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>().Where(r => r.IdentityReference.Equals(Servicio)).ToList();
        Assert.AreEqual(1, reglas.Count, "queda solo la regla que no era nuestra");
        Assert.AreEqual(FileSystemRights.ReadAndExecute, reglas[0].FileSystemRights & ~FileSystemRights.Synchronize);
        Assert.IsFalse(PermisosDeCarpetas.Quitar(Path.Combine(carpeta.Raiz, "no-existe"), Servicio));
    }

    [TestMethod]
    public void NoDaPermisoEnEnlacesNiCarpetasDelSistema()
    {
        using var carpeta = new CarpetaDePrueba();
        var ajena = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "ajena")).FullName;
        var enlace = Path.Combine(carpeta.Raiz, "enlace");
        PruebasSeguridad.CrearJunction(enlace, ajena);

        Assert.ThrowsExactly<IOException>(() => PermisosDeCarpetas.Conceder(enlace, Servicio));
        Assert.ThrowsExactly<IOException>(() => PermisosDeCarpetas.Conceder(Path.Combine(enlace, "x"), Servicio));
        Assert.ThrowsExactly<IOException>(() => PermisosDeCarpetas.Conceder(Environment.GetFolderPath(Environment.SpecialFolder.Windows), Servicio));
        Assert.ThrowsExactly<IOException>(() => PermisosDeCarpetas.Conceder(@"\\?\" + ajena, Servicio));
        Assert.IsFalse(new DirectoryInfo(ajena).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>().Any(r => r.IdentityReference.Equals(Servicio)));
    }

    [TestMethod]
    public void ElDestinoNuevoSeCreaConPermisosPropios()
    {
        using var carpeta = new CarpetaDePrueba();
        using var yo = WindowsIdentity.GetCurrent();
        var destino = Path.Combine(carpeta.Raiz, "Xbox multimedia");

        Assert.IsTrue(PermisosDeCarpetas.CrearDestino(destino, Servicio, yo.User!));
        Assert.IsFalse(PermisosDeCarpetas.CrearDestino(destino, Servicio, yo.User!), "si ya existe no se toca");

        var seguridad = new DirectoryInfo(destino).GetAccessControl();
        Assert.IsTrue(seguridad.AreAccessRulesProtected, "no hereda «Modificar» para usuarios autenticados de la raíz");
        Assert.IsTrue(PermisosDeDatos.PuedeEscribir(seguridad, Servicio));
        Assert.IsTrue(PermisosDeDatos.PuedeEscribir(seguridad, yo.User!));
        var cuentas = seguridad.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .Select(r => (SecurityIdentifier)r.IdentityReference).ToList();
        Assert.AreEqual(4, cuentas.Distinct().Count(), "SYSTEM, Administradores, la persona y el servicio");
    }

    [TestMethod]
    public void UnDestinoQueOtrosPuedenModificarSeDetectaYSeCierra()
    {
        using var carpeta = new CarpetaDePrueba();
        using var yo = WindowsIdentity.GetCurrent();
        var destino = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "Xbox multimedia")).FullName;
        File.WriteAllText(Path.Combine(destino, "clip.mp4"), "clip");
        Assert.IsTrue(PermisosDeCarpetas.EstaCerrada(destino, Servicio, yo.User!), "la carpeta temporal es solo mía");

        // Lo que pasa con una carpeta creada en la raíz de C:\ (hereda «Modificar» para usuarios autenticados).
        var seguridad = new DirectoryInfo(destino).GetAccessControl();
        seguridad.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            FileSystemRights.Modify, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None,
            AccessControlType.Allow));
        new DirectoryInfo(destino).SetAccessControl(seguridad);
        Assert.IsFalse(PermisosDeCarpetas.EstaCerrada(destino, Servicio, yo.User!));

        PermisosDeCarpetas.Cerrar(destino, Servicio, yo.User!, cambiarDueno: false);
        Assert.IsTrue(PermisosDeCarpetas.EstaCerrada(destino, Servicio, yo.User!));
        Assert.IsTrue(PermisosDeDatos.PuedeEscribir(new DirectoryInfo(destino).GetAccessControl(), Servicio));
        Assert.AreEqual("clip", File.ReadAllText(Path.Combine(destino, "clip.mp4")), "los archivos no se tocan");
        Assert.IsTrue(PermisosDeCarpetas.Quitar(destino, Servicio), "el permiso del servicio se puede quitar igual que el que da Conceder");
    }

    [TestMethod]
    public void CerrarElDestinoCierraTambienLasSubcarpetasYQuitaLosEnlaces()
    {
        using var carpeta = new CarpetaDePrueba();
        using var yo = WindowsIdentity.GetCurrent();
        var destino = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "Destino")).FullName;
        var videos = Directory.CreateDirectory(Path.Combine(destino, "Videos", "2026")).FullName;
        File.WriteAllText(Path.Combine(videos, "clip.mp4"), "clip");
        var ajena = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "ajena")).FullName;
        File.WriteAllText(Path.Combine(ajena, "importante.txt"), "no tocar");
        Assert.IsTrue(PermisosDeCarpetas.EstaCerrada(destino, Servicio, yo.User!));

        // Una subcarpeta con una regla propia para todos (como si la hubiera creado otro usuario).
        AbrirATodos(Path.Combine(destino, "Videos"));
        Assert.IsFalse(PermisosDeCarpetas.EstaCerrada(destino, Servicio, yo.User!), "se revisan las subcarpetas");
        PruebasSeguridad.CrearJunction(Path.Combine(videos, "atajo"), ajena);

        PermisosDeCarpetas.Cerrar(destino, Servicio, yo.User!, cambiarDueno: false);
        Assert.IsTrue(PermisosDeCarpetas.EstaCerrada(destino, Servicio, yo.User!));
        Assert.IsFalse(Directory.Exists(Path.Combine(videos, "atajo")), "el junction se quitó");
        Assert.AreEqual("no tocar", File.ReadAllText(Path.Combine(ajena, "importante.txt")), "lo de detrás del junction no se toca");
        Assert.AreEqual("clip", File.ReadAllText(Path.Combine(videos, "clip.mp4")));
        var reglasDeVideos = new DirectoryInfo(Path.Combine(destino, "Videos")).GetAccessControl()
            .GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier));
        Assert.AreEqual(0, reglasDeVideos.Count, "las subcarpetas quedan sin reglas propias");
    }

    [TestMethod]
    public void CreadorPropietarioNoCuentaComoOtro()
    {
        var seguridad = new DirectorySecurity();
        seguridad.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.CreatorOwnerSid, null),
            FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.InheritOnly, AccessControlType.Allow));
        Assert.IsFalse(PermisosDeDatos.OtrosPuedenEscribir(seguridad, null));
    }

    // ───────── Huella del servicio ─────────

    [TestMethod]
    public void LaHuellaEsLaMismaQueCalculaPublish()
    {
        using var carpeta = new CarpetaDePrueba();
        var origen = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "servicio")).FullName;
        File.WriteAllText(Path.Combine(origen, AppPaths.ServiceExeName), "binario");
        Directory.CreateDirectory(Path.Combine(origen, "sub"));
        File.WriteAllText(Path.Combine(origen, "sub", "A.dll"), "dll");
        // Mismo valor que Get-HuellaDeCarpeta de publish.ps1 para estos dos archivos.
        Assert.AreEqual("1141609d91b0ee6db6197d843ff0b2f89766068d44de4427c3aa3351d23e7a63", CopiaDelServicio.Huella(origen));
    }

    [TestMethod]
    public void NoCopiaUnServicioCambiadoYBorraLoViejo()
    {
        using var carpeta = new CarpetaDePrueba();
        var origen = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "servicio")).FullName;
        File.WriteAllText(Path.Combine(origen, AppPaths.ServiceExeName), "binario");
        var huella = CopiaDelServicio.Huella(origen);
        var destino = Path.Combine(carpeta.Raiz, "protegida");

        File.WriteAllText(Path.Combine(origen, AppPaths.ServiceExeName), "binario cambiado por otro");
        Assert.ThrowsExactly<IOException>(() => CopiaDelServicio.Copiar(origen, destino, huella));
        Assert.IsFalse(File.Exists(Path.Combine(destino, AppPaths.ServiceExeName)), "no se copió nada");

        Directory.CreateDirectory(destino);
        File.WriteAllText(Path.Combine(destino, "vieja.dll"), "de otra versión");
        File.WriteAllText(Path.Combine(origen, AppPaths.ServiceExeName), "binario");
        Assert.AreEqual(1, CopiaDelServicio.Copiar(origen, destino, huella));
        Assert.IsFalse(File.Exists(Path.Combine(destino, "vieja.dll")), "lo que ya no viene con el servicio se borra");
        Assert.AreEqual(huella, CopiaDelServicio.Huella(destino));
        Assert.IsFalse(Directory.Exists(destino + ".nuevo") || Directory.Exists(destino + ".viejo"), "no quedan temporales");

        File.WriteAllText(Path.Combine(origen, AppPaths.ServiceExeName), "otra cosa");
        Assert.ThrowsExactly<IOException>(() => CopiaDelServicio.Copiar(origen, destino, huella));
        Assert.AreEqual("binario", File.ReadAllText(Path.Combine(destino, AppPaths.ServiceExeName)), "la copia buena queda");
        Assert.IsFalse(Directory.Exists(destino + ".nuevo"));
    }

    // ───────── Registros y estado ─────────

    [TestMethod]
    public void LaAppYElServicioEscribenRegistrosSeparadosYSeVenJuntos()
    {
        using var carpeta = new CarpetaDePrueba();
        PruebasSeguridad.ConDatosDePrueba(carpeta, () =>
        {
            Directory.CreateDirectory(AppPaths.LogDir);
            File.WriteAllLines(AppPaths.LogFile, ["2026-12-01 10:00:00 [INFO ] (servicio) de la v1.0.0"]);
            File.WriteAllLines(AppPaths.LogDelServicio,
                ["2026-12-14 10:00:02 [ERROR] (servicio) falló", "   en alguna parte (segunda línea)"]);
            Log.Info("desde la app");
            Log.EsElServicio = true;
            try
            {
                Log.Info("desde el servicio");
            }
            finally
            {
                Log.EsElServicio = false;
            }
            File.AppendAllLines(AppPaths.LogDeLaApp, ["2026-12-14 10:00:01 [INFO ] (app) guardado"]);

            Assert.IsTrue(File.ReadAllText(AppPaths.LogDeLaApp).Contains("desde la app"));
            Assert.IsFalse(File.ReadAllText(AppPaths.LogDelServicio).Contains("desde la app"), "la app no escribe en logs");
            Assert.IsTrue(File.ReadAllText(AppPaths.LogDelServicio).Contains("desde el servicio"));

            var lineas = Log.Tail(100);
            CollectionAssert.IsSubsetOf(new[]
            {
                "2026-12-01 10:00:00 [INFO ] (servicio) de la v1.0.0",
                "2026-12-14 10:00:01 [INFO ] (app) guardado",
                "2026-12-14 10:00:02 [ERROR] (servicio) falló",
                "   en alguna parte (segunda línea)",
            }, lineas);
            var i = Array.IndexOf(lineas, "2026-12-14 10:00:01 [INFO ] (app) guardado");
            Assert.AreEqual("2026-12-14 10:00:02 [ERROR] (servicio) falló", lineas[i + 1], "ordenadas por fecha");
            Assert.AreEqual("   en alguna parte (segunda línea)", lineas[i + 2], "la segunda línea sigue a la suya");
            Assert.AreEqual(0, Array.IndexOf(lineas, "2026-12-01 10:00:00 [INFO ] (servicio) de la v1.0.0"));
            return 0;
        });
    }

    [TestMethod]
    public void ElEstadoSeEscribeEnElMismoArchivo()
    {
        using var carpeta = new CarpetaDePrueba();
        PruebasSeguridad.ConDatosDePrueba(carpeta, () =>
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            StatusStore.Save(new ServiceStatus { LastMessage = new string('x', 500), TotalMovedCount = 7 });
            var archivo = new FileInfo(AppPaths.StatusFile);
            var creado = archivo.CreationTimeUtc;
            StatusStore.Save(new ServiceStatus { LastMessage = "corto", TotalMovedCount = 8 });
            var leido = StatusStore.Load();
            Assert.AreEqual(8, leido.TotalMovedCount, "el archivo quedó con un JSON válido aunque sea más corto");
            Assert.AreEqual("corto", leido.LastMessage);
            Assert.IsFalse(File.Exists(AppPaths.StatusFile + ".tmp"), "sin archivo temporal");
            Assert.AreEqual(creado, new FileInfo(AppPaths.StatusFile).CreationTimeUtc, "es el mismo archivo");
            return 0;
        });
    }

    // ───────── Ayudantes ─────────

    /// <summary>Da «Modificar» a todos los usuarios autenticados, como la v1.0.0 en la carpeta de datos.</summary>
    private static void AbrirATodos(string carpeta)
    {
        var seguridad = new DirectoryInfo(carpeta).GetAccessControl();
        seguridad.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            FileSystemRights.Modify, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None,
            AccessControlType.Allow));
        new DirectoryInfo(carpeta).SetAccessControl(seguridad);
    }

    /// <summary>Vuelve a dar control total a quien corre la prueba (es el dueño) para poder borrar la carpeta.</summary>
    private static void DevolverPermisos(string carpeta)
    {
        using var yo = WindowsIdentity.GetCurrent();
        var total = new DirectorySecurity();
        total.AddAccessRule(new FileSystemAccessRule(yo.User!, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        total.SetAccessRuleProtection(false, true);
        new DirectoryInfo(carpeta).SetAccessControl(total);
        foreach (var hijo in Directory.EnumerateFileSystemEntries(carpeta, "*", SearchOption.AllDirectories))
        {
            try
            {
                if (Directory.Exists(hijo)) new DirectoryInfo(hijo).SetAccessControl(total);
                else
                {
                    var f = new FileSecurity();
                    f.AddAccessRule(new FileSystemAccessRule(yo.User!, FileSystemRights.FullControl, AccessControlType.Allow));
                    new FileInfo(hijo).SetAccessControl(f);
                }
            }
            catch
            {
                // lo que quede lo limpia el sistema con los temporales
            }
        }
    }

    private static int Ejecutar(string programa, string argumentos)
    {
        using var p = Process.Start(new ProcessStartInfo(programa, argumentos)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return p.ExitCode;
    }

    private static string Salida(string programa, string argumentos)
    {
        using var p = Process.Start(new ProcessStartInfo(programa, argumentos)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
        })!;
        var texto = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return texto;
    }
}
