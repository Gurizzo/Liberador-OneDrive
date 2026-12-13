using System.Net;
using LiberadorOneDrive.Core;

namespace LiberadorOneDrive.Pruebas;

[TestClass]
public class PruebasActualizaciones
{
    private const string Pagina = "https://github.com/Gurizzo/Liberador-OneDrive/releases/tag/";
    private static readonly Version Instalada = new(1, 0, 0, 0); // como la da el ensamblado
    private static readonly DateOnly Hoy = new(2026, 12, 13);

    private static string Respuesta(string etiqueta, string pagina = Pagina + "x",
        string borrador = "false", string previa = "false") =>
        $$"""{"html_url":"{{pagina}}","id":1,"tag_name":"{{etiqueta}}","draft":{{borrador}},"prerelease":{{previa}},"body":"Notas"}""";

    private static Func<Task<string?>> Contesta(string? texto) => () => Task.FromResult(texto);

    [TestMethod]
    [DataRow("1.10", "1.9", 1)]
    [DataRow("v1.10.0", "1.9.9", 1)]
    [DataRow("2.0.0", "1.99.99", 1)]
    [DataRow("1.0.1", "1.0", 1)]
    [DataRow("1.9", "1.10", -1)]
    [DataRow("V1.0", "1.0.0.0", 0)]
    public void ComparaPorNumero(string a, string b, int esperado) =>
        Assert.AreEqual(esperado, Math.Sign(Actualizaciones.LeerVersion(a)!.CompareTo(Actualizaciones.LeerVersion(b))));

    [TestMethod]
    [DataRow("demo")]
    [DataRow("v1.1.0-beta")]
    [DataRow("v1.1.0-rc.1")]
    [DataRow("v")]
    [DataRow("2026")]
    [DataRow("1.1.0\n")]
    [DataRow(" 1.1.0")]
    [DataRow("1.1.0/../../otro")]
    [DataRow("1..1")]
    [DataRow("1.2.3.4.5")]
    [DataRow("99999999999.0")]
    [DataRow("١.٢")]
    [DataRow("")]
    [DataRow(null)]
    public void IgnoraEtiquetasQueNoSonDeUnaVersionFinal(string? etiqueta) =>
        Assert.IsNull(Actualizaciones.LeerVersion(etiqueta));

    [TestMethod]
    public void AvisaSoloDeVersionesMayoresNoDescartadas()
    {
        Assert.IsTrue(Actualizaciones.HayQueAvisar("v1.1.0", Instalada, null));
        Assert.IsTrue(Actualizaciones.HayQueAvisar("v1.10.0", new Version(1, 9), null));
        Assert.IsFalse(Actualizaciones.HayQueAvisar("v1.0.0", Instalada, null));
        Assert.IsFalse(Actualizaciones.HayQueAvisar("v1.0.0", new Version(1, 0), null));
        Assert.IsFalse(Actualizaciones.HayQueAvisar("0.9.0", Instalada, null));
        Assert.IsFalse(Actualizaciones.HayQueAvisar("demo", Instalada, null));
        Assert.IsFalse(Actualizaciones.HayQueAvisar("v1.1.0", Instalada, "1.1"));
        Assert.IsTrue(Actualizaciones.HayQueAvisar("v1.2.0", Instalada, "v1.1.0"));
    }

    [TestMethod]
    public void LeeElReleaseEIgnoraBorradoresYVersionesPrevias()
    {
        var aviso = Actualizaciones.LeerRespuesta(Respuesta("v1.1.0"));
        Assert.AreEqual(new AvisoDeVersion("v1.1.0", Pagina + "v1.1.0"), aviso);
        Assert.IsNull(Actualizaciones.LeerRespuesta(Respuesta("v1.1.0", borrador: "true")));
        Assert.IsNull(Actualizaciones.LeerRespuesta(Respuesta("v1.1.0", previa: "true")));
        Assert.IsNull(Actualizaciones.LeerRespuesta(Respuesta("demo")));
    }

    [TestMethod]
    [DataRow("https://github.com/OtroUsuario/Liberador-OneDrive/releases/tag/v1.1.0")]
    [DataRow("https://github.com.ejemplo.com/Gurizzo/Liberador-OneDrive/releases/tag/v1.1.0")]
    [DataRow("https://github.com/Gurizzo/Liberador-OneDrive/releases/../../../otro")]
    [DataRow("file:///C:/Windows/System32/calc.exe")]
    public void UnEnlaceAjenoNuncaSeUsa(string pagina) =>
        Assert.AreEqual(Pagina + "v1.1.0", Actualizaciones.LeerRespuesta(Respuesta("v1.1.0", pagina))!.Pagina);

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("<html>portal del wifi</html>")]
    [DataRow("[]")]
    [DataRow("null")]
    [DataRow("""{"message":"Not Found"}""")]
    [DataRow("""{"tag_name":"v1.1.0"}""")]
    [DataRow("""{"tag_name":110,"draft":false,"prerelease":false}""")]
    [DataRow("""{"tag_name":"v1.1.0","draft":"false","prerelease":false}""")]
    [DataRow("""{"tag_name":"\ud800","draft":false,"prerelease":false}""")]
    [DataRow("""{"tag_name":"v1.1.0","draft":false""")]
    public void UnaRespuestaInvalidaNoAvisa(string? json) => Assert.IsNull(Actualizaciones.LeerRespuesta(json));

    [TestMethod]
    public async Task ConsultaUnaSolaVezPorDiaAunqueFalle()
    {
        using var carpeta = new CarpetaDePrueba();
        var archivo = Path.Combine(carpeta.Raiz, "nueva", "actualizaciones.json");
        var consultas = 0;
        Task<AvisoDeVersion?> Buscar(DateOnly dia, string? texto) => Actualizaciones.BuscarAsync(Instalada, dia, archivo,
            () => { consultas++; return Task.FromResult(texto); });

        Assert.IsNull(await Buscar(Hoy, null)); // sin conexión
        Assert.IsNull(await Buscar(Hoy, Respuesta("v1.1.0")));
        Assert.AreEqual(1, consultas);

        Assert.AreEqual("v1.1.0", (await Buscar(Hoy.AddDays(1), Respuesta("v1.1.0")))?.Etiqueta);
        Assert.AreEqual(2, consultas);
        // Si el reloj estaba adelantado y se corrigió, se vuelve a consultar.
        await Buscar(Hoy.AddDays(-3), null);
        Assert.AreEqual(3, consultas);
    }

    [TestMethod]
    public async Task LaMismaVersionNoAvisa()
    {
        using var carpeta = new CarpetaDePrueba();
        var archivo = Path.Combine(carpeta.Raiz, "actualizaciones.json");
        Assert.IsNull(await Actualizaciones.BuscarAsync(Instalada, Hoy, archivo, Contesta(Respuesta("v1.0.0"))));
    }

    [TestMethod]
    public async Task AhoraNoCallaEsaVersionPeroNoLaSiguiente()
    {
        using var carpeta = new CarpetaDePrueba();
        var archivo = Path.Combine(carpeta.Raiz, "actualizaciones.json");
        var aviso = await Actualizaciones.BuscarAsync(Instalada, Hoy, archivo, Contesta(Respuesta("v1.1.0")));
        Actualizaciones.Descartar(aviso!, archivo);

        Assert.IsNull(await Actualizaciones.BuscarAsync(Instalada, Hoy.AddDays(1), archivo, Contesta(Respuesta("v1.1.0"))));
        Assert.IsNotNull(await Actualizaciones.BuscarAsync(Instalada, Hoy.AddDays(2), archivo, Contesta(Respuesta("v1.2.0"))));
    }

    [TestMethod]
    public async Task UnEstadoDaniadoOImposibleDeGuardarNoRompeNada()
    {
        using var carpeta = new CarpetaDePrueba();
        var archivo = Path.Combine(carpeta.Raiz, "actualizaciones.json");
        File.WriteAllText(archivo, "{ esto no es json");
        Assert.IsNotNull(await Actualizaciones.BuscarAsync(Instalada, Hoy, archivo, Contesta(Respuesta("v1.1.0"))));

        // Si no se puede anotar la fecha, no se consulta (si no, consultaría en cada apertura).
        var consulto = false;
        var imposible = Path.Combine(archivo, "actualizaciones.json"); // la «carpeta» es un archivo
        Assert.IsNull(await Actualizaciones.BuscarAsync(Instalada, Hoy, imposible,
            () => { consulto = true; return Task.FromResult<string?>(Respuesta("v1.1.0")); }));
        Assert.IsFalse(consulto);
        Actualizaciones.Descartar(new AvisoDeVersion("v1.1.0", ""), imposible);

        Assert.IsNull(await Actualizaciones.BuscarAsync(Instalada, Hoy.AddDays(1), archivo, () => throw new InvalidOperationException()));
    }

    [TestMethod]
    public async Task NoEscribeAtravesDeUnJunction()
    {
        using var carpeta = new CarpetaDePrueba();
        var destino = Directory.CreateDirectory(Path.Combine(carpeta.Raiz, "destino")).FullName;
        var enlace = Path.Combine(carpeta.Raiz, "enlace");
        CrearJunction(enlace, destino);
        var archivo = Path.Combine(enlace, "actualizaciones.json");

        var consulto = false;
        Assert.IsNull(await Actualizaciones.BuscarAsync(Instalada, Hoy, archivo,
            () => { consulto = true; return Task.FromResult<string?>(Respuesta("v1.1.0")); }));
        Assert.IsFalse(consulto);
        Actualizaciones.Descartar(new AvisoDeVersion("v1.1.0", ""), archivo);
        Assert.IsEmpty(Directory.GetFileSystemEntries(destino));
        Directory.Delete(enlace); // borra solo el junction
    }

    private static void CrearJunction(string enlace, string destino)
    {
        // Un junction no necesita permisos de administrador (un enlace simbólico sí).
        using var proceso = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            "cmd.exe", $"/c mklink /J \"{enlace}\" \"{destino}\"") { CreateNoWindow = true, UseShellExecute = false })!;
        proceso.WaitForExit();
        Assert.IsTrue(File.GetAttributes(enlace).HasFlag(FileAttributes.ReparsePoint), "no se pudo crear el junction");
    }

    [TestMethod]
    public async Task ConsultaLaDireccionFijaSinMandarDatos()
    {
        HttpRequestMessage? pedido = null;
        var texto = await Actualizaciones.ConsultarAsync(new ManejadorFalso((p, _) =>
        {
            pedido = p;
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent("{}") });
        }));
        Assert.AreEqual("{}", texto);
        Assert.AreEqual(HttpMethod.Get, pedido!.Method);
        Assert.AreEqual(Actualizaciones.UrlUltimaVersion, pedido.RequestUri!.ToString());
        Assert.IsNull(pedido.Content);
        CollectionAssert.AreEquivalent(new[] { "Accept", "User-Agent" }, pedido.Headers.Select(h => h.Key).ToArray());
        Assert.AreEqual("LiberadorOneDrive", pedido.Headers.UserAgent.ToString());
    }

    [TestMethod]
    public async Task UnaRespuestaEnormeSeDescartaSinLeerlaEntera()
    {
        var infinita = new FlujoInfinito();
        Assert.IsNull(await Actualizaciones.ConsultarAsync(new ManejadorFalso((_, _) =>
            Task.FromResult(new HttpResponseMessage { Content = new StreamContent(infinita) }))));
        Assert.IsLessThan(4 * Actualizaciones.TamanioMaximoBytes, infinita.Entregados);
    }

    [TestMethod]
    public async Task SinConexionConErrorOLentaDevuelveNull()
    {
        Assert.IsNull(await Actualizaciones.ConsultarAsync(new ManejadorFalso((_, _) => throw new HttpRequestException("sin red"))));
        Assert.IsNull(await Actualizaciones.ConsultarAsync(new ManejadorFalso((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("{}") }))));
        Assert.IsNull(await Actualizaciones.ConsultarAsync(new ManejadorFalso(async (_, cancelar) =>
        {
            await Task.Delay(Timeout.Infinite, cancelar);
            return new HttpResponseMessage();
        }), TimeSpan.FromMilliseconds(100)));
    }

    [TestMethod]
    public void ElModoDemoGuardaElEstadoEnSuPropiaCarpeta()
    {
        using var carpeta = new CarpetaDePrueba();
        var anterior = AppPaths.DataDir;
        try
        {
            AppPaths.UseDataDir(carpeta.Raiz);
            Assert.AreEqual(Path.Combine(carpeta.Raiz, "actualizaciones.json"), AppPaths.ArchivoActualizaciones);
        }
        finally
        {
            AppPaths.UseDataDir(anterior);
        }
    }

    private sealed class ManejadorFalso(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> contestar) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken cancelar) =>
            contestar(pedido, cancelar);
    }

    private sealed class FlujoInfinito : Stream
    {
        public long Entregados { get; private set; }
        public override int Read(byte[] buffer, int offset, int count)
        {
            Array.Fill(buffer, (byte)'a', offset, count);
            Entregados += count;
            return count;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
