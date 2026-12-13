using System.Diagnostics;
using System.IO;

namespace LiberadorOneDrive.App;

/// <summary>Abre enlaces fijos de la app (portfolio, repo, Release) en el navegador predeterminado.</summary>
public static class Navegador
{
    /// <summary>
    /// La app corre como administrador: si abriera el navegador directamente, también quedaría con permisos
    /// de administrador. Pasando por explorer.exe, el navegador se abre en la sesión normal de la persona.
    /// Devuelve false si no se pudo abrir.
    /// </summary>
    public static bool AbrirEnlace(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var direccion) || direccion.Scheme != Uri.UriSchemeHttps) return false;
        try
        {
            // Ruta completa: la app corre elevada y no debe tomar un explorer.exe de otra carpeta.
            var explorador = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            using var proceso = Process.Start(new ProcessStartInfo(explorador, $"\"{direccion.AbsoluteUri}\"") { UseShellExecute = true });
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
