using LiberadorOneDrive.Core;

namespace LiberadorOneDrive.App;

/// <summary>La tarea programada de esta copia de la app; en el modo demo la simula.</summary>
public static class GestorDeLaTarea
{
    private static string Ejecutable => Environment.ProcessPath!;

    public static EstadoDeLaTarea Estado() =>
        DemoMode.Enabled ? DemoMode.Estado : TareaProgramada.Estado(Ejecutable).Estado;

    public static void Instalar()
    {
        if (DemoMode.Enabled) { DemoMode.Estado = EstadoDeLaTarea.Corriendo; Log.Info("Tarea instalada e iniciada (simulado)."); return; }
        TareaProgramada.Instalar(Ejecutable);
        Log.Info("Tarea programada instalada.");
    }

    public static void Iniciar()
    {
        if (DemoMode.Enabled) { DemoMode.Estado = EstadoDeLaTarea.Corriendo; return; }
        TareaProgramada.Iniciar();
    }

    public static void Quitar()
    {
        if (DemoMode.Enabled) { DemoMode.Estado = EstadoDeLaTarea.NoInstalada; Log.Info("Tarea quitada (simulado)."); return; }
        TareaProgramada.Quitar();
        Log.Info("Tarea programada quitada.");
    }
}
