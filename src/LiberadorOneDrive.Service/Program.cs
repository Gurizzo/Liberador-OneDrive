using System.Diagnostics;
using LiberadorOneDrive.Core;
using LiberadorOneDrive.Service;
using Microsoft.Extensions.Hosting.WindowsServices;

Log.Source = "servicio";
Log.EsElServicio = true;

// "LiberadorOneDrive.Service.exe --once" ejecuta un solo ciclo y termina (útil para pruebas).
if (args.Contains("--once", StringComparer.OrdinalIgnoreCase))
{
    var result = FileMover.Run(SettingsStore.Load());
    return result.Errors == 0 ? 0 : 1;
}

// Si alguien abre este .exe con doble clic (no lo arranca Windows como servicio),
// se abre la aplicación de configuración en su lugar. "--console" fuerza el modo servicio para depurar.
if (!WindowsServiceHelpers.IsWindowsService() && !args.Contains("--console", StringComparer.OrdinalIgnoreCase))
{
    OpenDesktopApp();
    return 0;
}

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(o => o.ServiceName = AppPaths.ServiceName);
builder.Services.AddHostedService<MoverWorker>();
builder.Build().Run();
return 0;

static void OpenDesktopApp()
{
    var candidates = new[]
    {
        Path.Combine(AppContext.BaseDirectory, "..", AppPaths.AppExeName),
        Path.Combine(AppContext.BaseDirectory, AppPaths.AppExeName),
    };
    var app = candidates.Select(Path.GetFullPath).FirstOrDefault(File.Exists);
    if (app is null) return;
    try
    {
        Process.Start(new ProcessStartInfo(app) { UseShellExecute = true });
    }
    catch
    {
        // El usuario canceló el aviso de UAC u otro error: no hay nada más que hacer.
    }
}
