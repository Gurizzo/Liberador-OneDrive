using LiberadorOneDrive.Core;

namespace LiberadorOneDrive.Service;

/// <summary>
/// Bucle del servicio: cada pocos segundos revisa si cambió la configuración,
/// si la app pidió "ejecutar ahora" o si ya toca el siguiente ciclo programado.
/// </summary>
public sealed class MoverWorker : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan FirstRunDelay = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        Log.Info($"Servicio iniciado (cuenta: {Environment.UserDomainName}\\{Environment.UserName}).");
        CerrarPermisosDeDatos();

        var settings = SettingsStore.Load();
        var settingsStamp = SettingsStore.LastWriteUtc();
        var status = StatusStore.Load();
        var pedidoVisto = FechaDelPedido(); // un pedido anterior al arranque no cuenta
        var nextRun = DateTime.UtcNow + FirstRunDelay;
        Log.Info($"Intervalo configurado: {Describe(settings)}.");

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var stamp = SettingsStore.LastWriteUtc();
                if (stamp != settingsStamp)
                {
                    settingsStamp = stamp;
                    settings = SettingsStore.Load();
                    var basis = status.LastRunUtc ?? DateTime.UtcNow;
                    nextRun = basis + settings.Interval;
                    if (nextRun < DateTime.UtcNow) nextRun = DateTime.UtcNow;
                    Log.Info($"Configuración recargada. Intervalo: {Describe(settings)}.");
                }

                var pedido = FechaDelPedido();
                var runNow = pedido != pedidoVisto && pedido != DateTime.MinValue;
                pedidoVisto = pedido;
                if (runNow || DateTime.UtcNow >= nextRun)
                {
                    if (runNow) Log.Info("Ejecución manual solicitada desde la aplicación.");
                    var result = await Task.Run(() => FileMover.Run(settings, ct), ct);

                    status.LastRunUtc = DateTime.UtcNow;
                    status.LastMovedCount = result.Moved;
                    status.LastMovedBytes = result.Bytes;
                    status.LastErrorCount = result.Errors;
                    status.TotalMovedCount += result.Moved;
                    status.TotalMovedBytes += result.Bytes;
                    status.LastMessage = result.ToString();
                    nextRun = DateTime.UtcNow + settings.Interval;
                }

                status.NextRunUtc = nextRun;
                status.HeartbeatUtc = DateTime.UtcNow;
                StatusStore.Save(status);

                await Task.Delay(Tick, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Parada normal del servicio.
        }
        catch (Exception ex)
        {
            Log.Error("Error inesperado en el servicio: " + ex);
            throw;
        }
        finally
        {
            status.NextRunUtc = null;
            StatusStore.Save(status);
            Log.Info("Servicio detenido.");
        }
    }

    /// <summary>
    /// Si corre como SYSTEM (instalaciones viejas), deja la carpeta de datos con permisos cerrados (solo
    /// administradores escriben). Con la cuenta virtual u otra cuenta no puede: lo hace la app.
    /// </summary>
    private static void CerrarPermisosDeDatos()
    {
        try
        {
            using var identidad = System.Security.Principal.WindowsIdentity.GetCurrent();
            if (identidad.IsSystem) PermisosDeDatos.Proteger(AppPaths.DataDir, null);
        }
        catch (Exception ex)
        {
            Log.Warn("No se pudieron cerrar los permisos de la carpeta de datos: " + ex.Message);
        }
    }

    /// <summary>
    /// Fecha de run-now.flag, que la app reescribe en cada «Ejecutar ahora». El servicio no lo borra (su cuenta no
    /// puede escribir en la carpeta principal): ejecuta cuando la fecha cambia.
    /// </summary>
    private static DateTime FechaDelPedido()
    {
        try
        {
            return File.Exists(AppPaths.RunNowFlag) ? File.GetLastWriteTimeUtc(AppPaths.RunNowFlag) : DateTime.MinValue;
        }
        catch
        {
            return DateTime.MinValue;
        }
    }

    private static string Describe(Settings s) => s.IntervalUnit switch
    {
        IntervalUnit.Horas => $"cada {s.IntervalValue} hora(s)",
        IntervalUnit.Dias => $"cada {s.IntervalValue} día(s)",
        _ => $"cada {s.IntervalValue} minuto(s)",
    };
}
