using System.Runtime.CompilerServices;
using LiberadorOneDrive.Core;

namespace LiberadorOneDrive.App;

/// <summary>
/// Punto de entrada. «--tarea» es lo que corre la tarea programada: sin ventana y sin cargar WPF.
/// «--orden-tarea detener|iniciar|quitar» la usa el instalador (con el usuario, sin permisos de administrador).
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains(TareaProgramada.ArgumentoDeLaTarea, StringComparer.OrdinalIgnoreCase))
        {
            Log.Source = "tarea";
            var datos = Array.FindIndex(args, a => a.Equals(TareaProgramada.ArgumentoDeDatos, StringComparison.OrdinalIgnoreCase));
            if (datos >= 0 && datos + 1 < args.Length) AppPaths.UseDataDir(args[datos + 1]);
            return CicloDeLaTarea.Ejecutar();
        }

        var indice = Array.FindIndex(args, a => a.Equals("--orden-tarea", StringComparison.OrdinalIgnoreCase));
        if (indice >= 0)
        {
            Log.Source = "instalador";
            var nombre = Array.FindIndex(args, a => a.Equals(TareaProgramada.ArgumentoDeNombre, StringComparison.OrdinalIgnoreCase));
            return OrdenDeTarea(indice + 1 < args.Length ? args[indice + 1].ToLowerInvariant() : "",
                nombre >= 0 && nombre + 1 < args.Length ? args[nombre + 1] : null);
        }

        return AbrirVentana();
    }

    // Aparte y sin inlining: así el JIT no carga WPF cuando el programa corre como tarea.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int AbrirVentana()
    {
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }

    /// <summary>
    /// 0 si salió bien (o no había nada), 1 si falló, 2 si la tarea es de otra copia de la app (no se toca), 3 si la
    /// orden no existe y 10 si «detener» frenó una tarea que estaba corriendo (el instalador la vuelve a iniciar).
    /// </summary>
    /// <summary>Espera hasta 15 s a que no quede otro proceso con este mismo .exe (el Programador marca la tarea como detenida un instante antes).</summary>
    private static void EsperarQueTermineElPrograma()
    {
        var ruta = Environment.ProcessPath!;
        for (var i = 0; i < 150; i++)
        {
            var quedan = false;
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(System.IO.Path.GetFileNameWithoutExtension(ruta)))
            {
                try { quedan |= p.Id != Environment.ProcessId && string.Equals(p.MainModule?.FileName, ruta, StringComparison.OrdinalIgnoreCase); }
                catch { /* sin acceso: no es nuestro */ }
                finally { p.Dispose(); }
            }
            if (!quedan) return;
            System.Threading.Thread.Sleep(100);
        }
    }

    private static int OrdenDeTarea(string orden, string? nombre)
    {
        if (orden is not ("detener" or "quitar" or "iniciar")) return 3;
        try
        {
            var (estado, _) = TareaProgramada.Estado(Environment.ProcessPath!, nombre);
            switch (estado)
            {
                case EstadoDeLaTarea.NoInstalada: return 0;
                case EstadoDeLaTarea.OtraCopia: return 2;
                case EstadoDeLaTarea.Desconocido: return 1;
            }
            var corria = estado == EstadoDeLaTarea.Corriendo;
            if (orden == "iniciar") TareaProgramada.Iniciar(nombre);
            else if (orden == "detener") { TareaProgramada.Detener(nombre); EsperarQueTermineElPrograma(); }
            else TareaProgramada.Quitar(nombre);
            Log.Info($"Instalador: orden «{orden}» cumplida.");
            return orden == "detener" && corria ? 10 : 0;
        }
        catch (Exception ex)
        {
            Log.Error($"Instalador: no se pudo {orden} la tarea: {ex.Message}");
            return 1;
        }
    }
}
