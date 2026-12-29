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
            var carpetaDeDatos = Array.FindIndex(args, a => a.Equals(TareaProgramada.ArgumentoDeDatos, StringComparison.OrdinalIgnoreCase));
            if (carpetaDeDatos >= 0 && carpetaDeDatos + 1 < args.Length) AppPaths.UseDataDir(args[carpetaDeDatos + 1]);
            var nombre = Array.FindIndex(args, a => a.Equals(TareaProgramada.ArgumentoDeNombre, StringComparison.OrdinalIgnoreCase));
            return OrdenDeTarea(indice + 1 < args.Length ? args[indice + 1].ToLowerInvariant() : "",
                nombre >= 0 && nombre + 1 < args.Length ? args[nombre + 1] : null);
        }

        return AbrirVentana(args);
    }

    // Aparte y sin inlining: así el JIT no carga WPF cuando el programa corre como tarea.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int AbrirVentana(string[] args)
    {
        // --demo [carpeta]: modo demostración aislado (sin tarea real ni configuración real). Se resuelve acá, antes de crear
        // la aplicación: si se rechaza la carpeta se sale sin construir la ventana (que podría tocar la configuración real).
        var demo = Array.FindIndex(args, a => a.Equals("--demo", StringComparison.OrdinalIgnoreCase));
        if (demo >= 0)
        {
            Log.Source = "app";
            var carpeta = demo + 1 < args.Length && !args[demo + 1].StartsWith("--") ? args[demo + 1] : null;
            if (DemoMode.Start(carpeta) is { } motivo)
            {
                System.Windows.MessageBox.Show(motivo, "Liberador OneDrive · modo demo", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                return 1;
            }
        }

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }

    /// <summary>Para el desinstalador: antes de borrar la lista de permisos pendientes, intenta quitarlos (sin elevar y sin mensajes). 0 si no queda ninguno.</summary>
    private static int QuitarPermisosPendientesEnSilencio()
    {
        try
        {
            if (ServicioAnterior.PermisosPendientesDeQuitar().Count == 0) return 0;
            if (ServicioAnterior.HayServicioActivo()) return 1;
            return ServicioAnterior.QuitarPermisosPendientes().Count == 0 ? 0 : 1;
        }
        catch
        {
            return 1;
        }
    }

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

    /// <summary>
    /// 0 si salió bien (o no había nada), 1 si falló, 2 si la tarea es de otra copia de la app (no se toca), 3 si la
    /// orden no existe y 10 si «detener» frenó una tarea que estaba corriendo (el instalador la vuelve a iniciar).
    /// </summary>
    private static int OrdenDeTarea(string orden, string? nombre)
    {
        if (orden is not ("detener" or "quitar" or "iniciar" or "permisos")) return 3;
        if (orden == "permisos") return QuitarPermisosPendientesEnSilencio();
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
            else if (orden == "detener") TareaProgramada.Detener(nombre);
            else TareaProgramada.Quitar(nombre);
            if (orden != "iniciar") EsperarQueTermineElPrograma();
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
