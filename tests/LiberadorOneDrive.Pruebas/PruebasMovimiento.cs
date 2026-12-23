using System.Security.AccessControl;
using System.Security.Principal;
using LiberadorOneDrive.Core;

namespace LiberadorOneDrive.Pruebas;

/// <summary>
/// Los clips de Xbox llegan a OneDrive con una lista de permisos protegida (sin herencia, solo SYSTEM,
/// Administradores y el dueño) y la carpeta de OneDrive tiene un «denegar borrar archivos» para Todos.
/// Con el usuario común (el de la tarea) tienen que moverse igual.
/// </summary>
[TestClass]
public class PruebasMovimiento
{
    private static SecurityIdentifier Yo => WindowsIdentity.GetCurrent().User!;

    /// <summary>Carpeta con «Todos: denegar eliminar subcarpetas y archivos» (CI), como la de OneDrive.</summary>
    private static void NegarBorrarArchivosDeLaCarpeta(string carpeta)
    {
        var info = new DirectoryInfo(carpeta);
        var seguridad = info.GetAccessControl();
        seguridad.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null),
            FileSystemRights.DeleteSubdirectoriesAndFiles, InheritanceFlags.ContainerInherit, PropagationFlags.None, AccessControlType.Deny));
        info.SetAccessControl(seguridad);
    }

    private static void PermitirBorrarArchivosDeLaCarpeta(string carpeta)
    {
        var info = new DirectoryInfo(carpeta);
        var seguridad = info.GetAccessControl();
        seguridad.RemoveAccessRuleAll(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null),
            FileSystemRights.DeleteSubdirectoriesAndFiles, AccessControlType.Deny));
        info.SetAccessControl(seguridad);
    }

    /// <summary>La lista de un clip de Xbox: protegida, sin herencia, solo SYSTEM, Administradores y el usuario (dueño).</summary>
    private static void ProtegerComoUnClip(string archivo)
    {
        var seguridad = new FileSecurity();
        seguridad.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var cuenta in new[]
                 {
                     new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                     new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                     Yo,
                 })
            seguridad.AddAccessRule(new FileSystemAccessRule(cuenta, FileSystemRights.FullControl, AccessControlType.Allow));
        seguridad.SetOwner(Yo);
        new FileInfo(archivo).SetAccessControl(seguridad);
    }

    private static Settings Configuracion(string raiz) => new()
    {
        VideosSource = Path.Combine(raiz, "OneDrive", "Videos"),
        ImagesSource = Path.Combine(raiz, "OneDrive", "Imagenes"),
        Destination = Path.Combine(raiz, "Destino"),
        MinFileAgeMinutes = 0,
        KeepSourcesDownloaded = false,
        DeleteEmptyFolders = false,
    };

    [TestMethod]
    public void UnClipConPermisosProtegidosSeMueveConElUsuarioComunAunqueLaCarpetaNieguePorBorrado()
    {
        using var carpeta = new CarpetaDePrueba();
        var s = Configuracion(carpeta.Raiz);
        Directory.CreateDirectory(s.VideosSource);
        var clip = Path.Combine(s.VideosSource, "Juego de ejemplo-2026_01_01-10-00-00.mp4");
        File.WriteAllBytes(clip, new byte[2048]);
        ProtegerComoUnClip(clip);
        NegarBorrarArchivosDeLaCarpeta(s.VideosSource);
        try
        {
            var resultado = PruebasSeguridad.ConDatosDePrueba(carpeta, () => FileMover.Run(s));
            Assert.AreEqual(1, resultado.Moved, resultado.ToString());
            Assert.AreEqual(0, resultado.Errors);
            Assert.AreEqual(0, resultado.SinPermiso);
            Assert.IsFalse(File.Exists(clip));
            Assert.IsTrue(File.Exists(Path.Combine(s.VideosDestination, "Juego de ejemplo-2026_01_01-10-00-00.mp4")));
        }
        finally
        {
            PermitirBorrarArchivosDeLaCarpeta(s.VideosSource);
        }
    }

    [TestMethod]
    public void UnClipQueHeredaLosPermisosDeLaCarpetaTambienSeMueve()
    {
        using var carpeta = new CarpetaDePrueba();
        var s = Configuracion(carpeta.Raiz);
        Directory.CreateDirectory(s.ImagesSource);
        var captura = Path.Combine(s.ImagesSource, "Captura de ejemplo.png");
        File.WriteAllBytes(captura, new byte[512]);
        NegarBorrarArchivosDeLaCarpeta(s.ImagesSource);
        try
        {
            var resultado = PruebasSeguridad.ConDatosDePrueba(carpeta, () => FileMover.Run(s));
            Assert.AreEqual(1, resultado.Moved, resultado.ToString());
            Assert.IsFalse(File.Exists(captura));
        }
        finally
        {
            PermitirBorrarArchivosDeLaCarpeta(s.ImagesSource);
        }
    }

    [TestMethod]
    public void UnArchivoSinPermisoSeCuentaComoErrorDePermisos()
    {
        using var carpeta = new CarpetaDePrueba();
        var s = Configuracion(carpeta.Raiz);
        Directory.CreateDirectory(s.VideosSource);
        var clip = Path.Combine(s.VideosSource, "Sin permiso.mp4");
        File.WriteAllBytes(clip, new byte[128]);
        // Solo lectura y sin borrar para nadie: ni mover ni copiar y borrar pueden salir bien.
        var seguridad = new FileSecurity();
        seguridad.SetAccessRuleProtection(true, false);
        seguridad.AddAccessRule(new FileSystemAccessRule(Yo, FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize | FileSystemRights.ReadPermissions | FileSystemRights.ChangePermissions, AccessControlType.Allow));
        seguridad.AddAccessRule(new FileSystemAccessRule(Yo, FileSystemRights.Delete, AccessControlType.Deny));
        new FileInfo(clip).SetAccessControl(seguridad);
        NegarBorrarArchivosDeLaCarpeta(s.VideosSource);
        try
        {
            var resultado = PruebasSeguridad.ConDatosDePrueba(carpeta, () => FileMover.Run(s));
            Assert.AreEqual(0, resultado.Moved);
            Assert.AreEqual(1, resultado.Errors);
            Assert.AreEqual(1, resultado.SinPermiso, "tiene que verse como falta de permisos");
            StringAssert.Contains(resultado.ToString(), "1 sin permiso");
            Assert.IsTrue(File.Exists(clip), "el original no se pierde");
            Assert.IsFalse(Directory.Exists(s.VideosDestination) && Directory.EnumerateFiles(s.VideosDestination, "*", SearchOption.AllDirectories).Any(),
                "no queda una copia a medias en el destino");
        }
        finally
        {
            PermitirBorrarArchivosDeLaCarpeta(s.VideosSource);
            var abrir = new FileSecurity();
            abrir.SetAccessRuleProtection(true, false);
            abrir.AddAccessRule(new FileSystemAccessRule(Yo, FileSystemRights.FullControl, AccessControlType.Allow));
            try { new FileInfo(clip).SetAccessControl(abrir); } catch { /* si no se puede, lo limpia el sistema */ }
        }
    }
}
