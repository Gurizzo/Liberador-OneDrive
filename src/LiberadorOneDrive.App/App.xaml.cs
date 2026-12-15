using System.Windows;
using System.Windows.Threading;
using LiberadorOneDrive.Core;

namespace LiberadorOneDrive.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        Log.Source = "app";
        DispatcherUnhandledException += OnUnhandled;

        // --borrar-configuracion: lo usa el desinstalador si la persona elige borrar la configuración (la carpeta
        // de datos es solo para administradores). Sin ventana y sin escribir el registro de actividad.
        if (e.Args.Any(a => a.Equals("--borrar-configuracion", StringComparison.OrdinalIgnoreCase)))
        {
            int codigo;
            try
            {
                codigo = ConfiguracionPropia.Borrar(AppPaths.DataDir) ? 0 : 2;
            }
            catch
            {
                codigo = 1;
            }
            Environment.Exit(codigo);
        }

        // --servicio detener|iniciar|quitar|actualizar: lo usa el instalador. Sin ventana.
        var indiceServicio = Array.FindIndex(e.Args, a => a.Equals("--servicio", StringComparison.OrdinalIgnoreCase));
        if (indiceServicio >= 0)
        {
            Log.Source = "instalador";
            var orden = indiceServicio + 1 < e.Args.Length ? e.Args[indiceServicio + 1].ToLowerInvariant() : "";
            Environment.Exit(ServiceManager.EjecutarOrdenDelInstalador(orden));
        }

        // --demo [carpeta]: modo demostración aislado (sin servicio real ni configuración real).
        var demoIndex = Array.FindIndex(e.Args, a => a.Equals("--demo", StringComparison.OrdinalIgnoreCase));
        if (demoIndex >= 0)
        {
            var folder = demoIndex + 1 < e.Args.Length && !e.Args[demoIndex + 1].StartsWith("--") ? e.Args[demoIndex + 1] : null;
            DemoMode.Start(folder);
        }

        base.OnStartup(e);
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Error no controlado en la aplicación: " + e.Exception);
        MessageBox.Show(e.Exception.Message, "Liberador OneDrive", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
