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

        // --demo [carpeta]: modo demostración aislado (sin tarea real ni configuración real).
        var demoIndex = Array.FindIndex(e.Args, a => a.Equals("--demo", StringComparison.OrdinalIgnoreCase));
        if (demoIndex >= 0)
        {
            var folder = demoIndex + 1 < e.Args.Length && !e.Args[demoIndex + 1].StartsWith("--") ? e.Args[demoIndex + 1] : null;
            if (DemoMode.Start(folder) is { } motivo)
            {
                MessageBox.Show(motivo, "Liberador OneDrive · modo demo", MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown(1);
                return;
            }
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
