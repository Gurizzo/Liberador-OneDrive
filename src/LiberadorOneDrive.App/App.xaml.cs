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
