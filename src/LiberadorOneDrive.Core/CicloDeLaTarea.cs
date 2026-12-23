namespace LiberadorOneDrive.Core;

/// <summary>
/// Lo que corre la tarea programada («LiberadorOneDrive.exe --tarea»): cada pocos segundos revisa si cambió la
/// configuración, si la ventana pidió «Ejecutar ahora» o si ya toca el siguiente ciclo. No hay ventana ni consola.
/// </summary>
public static class CicloDeLaTarea
{
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PrimeraEspera = TimeSpan.FromSeconds(30);

    /// <summary>Corre hasta que se cancela (la tarea la termina Windows). 0 si salió bien, 3 si ya había otra.</summary>
    public static int Ejecutar(CancellationToken ct = default, string nombreDelCandado = @"Local\LiberadorOneDrive.Tarea")
    {
        // Una sola a la vez por sesión, aunque alguien la abra a mano además de la tarea.
        using var candado = new Mutex(true, nombreDelCandado, out var esLaUnica);
        if (!esLaUnica)
        {
            Log.Info("Ya hay otra copia de la tarea corriendo: esta se cierra.");
            return 3;
        }

        Log.Info($"Tarea iniciada (usuario: {Environment.UserDomainName}\\{Environment.UserName}).");
        var (settings, errorDeLectura) = SettingsStore.Leer();
        var settingsStamp = SettingsStore.LastWriteUtc();
        var status = StatusStore.Load();
        var pedidoVisto = FechaDelPedido(); // un pedido anterior al arranque no cuenta
        var nextRun = DateTime.UtcNow + PrimeraEspera;
        if (settings is null) AvisarConfiguracionIlegible(status, errorDeLectura);
        else Log.Info($"Intervalo configurado: {Describe(settings)}.");

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var stamp = SettingsStore.LastWriteUtc();
                if (stamp != settingsStamp || settings is null)
                {
                    var cambio = stamp != settingsStamp;
                    var teniaConfiguracion = settings is not null;
                    settingsStamp = stamp;
                    (settings, errorDeLectura) = SettingsStore.Leer();
                    if (settings is null)
                    {
                        if (cambio || teniaConfiguracion) AvisarConfiguracionIlegible(status, errorDeLectura);
                    }
                    else if (cambio || !teniaConfiguracion)
                    {
                        var basis = status.LastRunUtc ?? DateTime.UtcNow;
                        nextRun = basis + settings.Interval;
                        if (nextRun < DateTime.UtcNow) nextRun = DateTime.UtcNow;
                        Log.Info($"Configuración recargada. Intervalo: {Describe(settings)}.");
                    }
                }

                var pedido = FechaDelPedido();
                var runNow = pedido != pedidoVisto && pedido != DateTime.MinValue;
                pedidoVisto = pedido;
                if (settings is not null && (runNow || DateTime.UtcNow >= nextRun))
                {
                    if (runNow) Log.Info("Ejecución manual solicitada desde la ventana.");
                    var result = FileMover.Run(settings, ct);

                    status.LastRunUtc = DateTime.UtcNow;
                    status.LastMovedCount = result.Moved;
                    status.LastMovedBytes = result.Bytes;
                    status.LastErrorCount = result.Errors;
                    status.UltimosSinPermiso = result.SinPermiso;
                    status.TotalMovedCount += result.Moved;
                    status.TotalMovedBytes += result.Bytes;
                    status.LastMessage = result.ToString();
                    nextRun = DateTime.UtcNow + settings.Interval;
                }

                status.NextRunUtc = nextRun;
                status.HeartbeatUtc = DateTime.UtcNow;
                StatusStore.Save(status);

                if (ct.WaitHandle.WaitOne(Tick)) break;
            }
        }
        catch (OperationCanceledException)
        {
            // Parada normal.
        }
        catch (Exception ex)
        {
            Log.Error("Error inesperado en la tarea: " + ex);
            throw; // Windows la reinicia (RestartOnFailure)
        }
        finally
        {
            status.NextRunUtc = null;
            StatusStore.Save(status);
            Log.Info("Tarea detenida.");
        }
        return 0;
    }

    /// <summary>Si la configuración existe pero no se puede leer, no se mueve nada (nunca se usan las carpetas por defecto) y se ve en la ventana.</summary>
    private static void AvisarConfiguracionIlegible(ServiceStatus status, string? error)
    {
        var mensaje = "No se pudo leer la configuración; no se mueve nada hasta que se pueda: " + error;
        Log.Error(mensaje);
        status.LastMessage = mensaje;
        status.LastErrorCount = 1;
        status.UltimosSinPermiso = 0;
    }

    /// <summary>Fecha de run-now.flag, que la ventana reescribe en cada «Ejecutar ahora»: se ejecuta cuando cambia.</summary>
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
