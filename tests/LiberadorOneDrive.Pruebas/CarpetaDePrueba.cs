namespace LiberadorOneDrive.Pruebas;

/// <summary>Carpeta temporal para el estado del aviso de versión; se borra al terminar.</summary>
public sealed class CarpetaDePrueba : IDisposable
{
    public string Raiz { get; } = Path.Combine(Path.GetTempPath(), "liberador-pruebas", Guid.NewGuid().ToString("N"));

    public CarpetaDePrueba() => Directory.CreateDirectory(Raiz);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Raiz, recursive: true);
        }
        catch
        {
            // Si algo quedó abierto, lo limpia el sistema con el resto de los temporales.
        }
    }
}
