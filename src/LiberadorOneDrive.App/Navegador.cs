using System.Diagnostics;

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
            using var proceso = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{direccion.AbsoluteUri}\"") { UseShellExecute = true });
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
