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

        // El modo demo (--demo) lo resuelve Program.Main antes de crear la aplicación.
        base.OnStartup(e);
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Error no controlado en la aplicación: " + e.Exception);
        MessageBox.Show(e.Exception.Message, "Liberador OneDrive", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
