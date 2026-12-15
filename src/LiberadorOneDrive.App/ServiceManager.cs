using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using LiberadorOneDrive.Core;

namespace LiberadorOneDrive.App;

public enum ServiceState { NoInstalado, Detenido, Iniciando, EnEjecucion, Deteniendo, Desconocido }

/// <summary>Instala, controla y desinstala el servicio de Windows (requiere administrador).</summary>
public static class ServiceManager
{
    /// <summary>Servicio que viene junto a la app (origen de la copia; Windows nunca lo ejecuta desde acá).</summary>
    public static string ServiceExePath => Path.Combine(AppContext.BaseDirectory, AppPaths.ServiceSubfolder, AppPaths.ServiceExeName);

    private static string CarpetaDeEstaApp => Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);

    public static bool IsAdministrator()
    {
        if (DemoMode.Enabled) return true;
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static ServiceState GetState()
    {
        if (DemoMode.Enabled) return DemoMode.State;
        try
        {
            using var sc = Find();
            if (sc is null) return ServiceState.NoInstalado;
            return sc.Status switch
            {
                ServiceControllerStatus.Running => ServiceState.EnEjecucion,
                ServiceControllerStatus.Stopped => ServiceState.Detenido,
                ServiceControllerStatus.StartPending or ServiceControllerStatus.ContinuePending => ServiceState.Iniciando,
                ServiceControllerStatus.StopPending or ServiceControllerStatus.PausePending => ServiceState.Deteniendo,
                _ => ServiceState.Desconocido,
            };
        }
        catch
        {
            return ServiceState.Desconocido;
        }
    }

    public static string? GetAccount()
    {
        if (DemoMode.Enabled) return CuentaVirtual.Nombre(AppPaths.ServiceName) + " (simulado)";
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{AppPaths.ServiceName}");
            return key?.GetValue("ObjectName") as string;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Instala el servicio. Si <paramref name="account"/> es null usa la cuenta virtual «NT SERVICE\LiberadorOneDrive»
    /// (sin contraseña, solo escribe donde se le da permiso). Devuelve avisos para mostrar (carpetas sin permiso).
    /// </summary>
    public static ResultadoDePermisos Install(string? account, string? password)
    {
        if (DemoMode.Enabled)
        {
            Thread.Sleep(900);
            DemoMode.State = ServiceState.Detenido;
            Log.Info($"Servicio instalado (simulado, cuenta: {CuentaVirtual.Nombre(AppPaths.ServiceName)}).");
            return new ResultadoDePermisos([], null);
        }

        if (!File.Exists(ServiceExePath))
            throw new FileNotFoundException($"No se encontró {AppPaths.ServiceExeName} junto a la aplicación.", ServiceExePath);
        // Antes de copiar nada ni tocar el registro: si ya hay un servicio con este nombre, no se pisa.
        if (RutaRegistrada() is not null || Find() is not null)
            throw new InvalidOperationException("El servicio ya está instalado.");

        SecurityIdentifier sidDelServicio;
        if (!string.IsNullOrWhiteSpace(account))
        {
            account = NormalizeAccount(account);
            GrantServiceLogonRight(account);
            // Se comprueba la contraseña ANTES de crear el servicio, con el mismo tipo de
            // inicio de sesión que usará Windows para arrancarlo.
            ValidateCredentials(account, password ?? "");
            sidDelServicio = SidDeCuenta(account) ?? throw new InvalidOperationException(
                "Esa cuenta es la del sistema: deja la casilla sin marcar para usar la cuenta propia del servicio.");
        }
        else
        {
            account = CuentaVirtual.Nombre(AppPaths.ServiceName);
            password = null;
            sidDelServicio = CuentaVirtual.Sid(AppPaths.ServiceName);
        }

        // Si la carpeta de datos no se puede asegurar (por ejemplo, alguien dejó un enlace), no se instala nada.
        AsegurarCarpetaDeDatos(sidDelServicio);

        // Windows ejecuta una copia en Archivos de programa, donde solo escriben los administradores:
        // la carpeta de la app (por usuario o portable) la puede cambiar cualquiera que use la cuenta.
        var copiados = CopiarServicio();
        AnotarCarpetaDeOrigen();
        Log.Info($"Servicio copiado a {AppPaths.CarpetaServicioProtegida} ({copiados} archivo(s), SHA-256 verificado).");

        var scm = Native.OpenSCManager(null, null, Native.SC_MANAGER_ALL_ACCESS);
        if (scm == IntPtr.Zero) throw new Win32Exception();
        try
        {
            var svc = Native.CreateService(scm, AppPaths.ServiceName, AppPaths.ServiceDisplayName,
                Native.SERVICE_ALL_ACCESS, Native.SERVICE_WIN32_OWN_PROCESS, Native.SERVICE_AUTO_START,
                Native.SERVICE_ERROR_NORMAL, $"\"{AppPaths.EjecutableServicioProtegido}\"", null, IntPtr.Zero, null, account, password);
            if (svc == IntPtr.Zero)
            {
                var err = Marshal.GetLastWin32Error();
                throw err == Native.ERROR_SERVICE_EXISTS
                    ? new InvalidOperationException("El servicio ya está instalado.")
                    : new Win32Exception(err);
            }
            try
            {
                var desc = new Native.SERVICE_DESCRIPTION { lpDescription = AppPaths.ServiceDescription };
                Native.ChangeServiceConfig2(svc, Native.SERVICE_CONFIG_DESCRIPTION, ref desc);
                // SID propio del servicio (lo necesita la cuenta virtual para los permisos).
                var sidInfo = new Native.SERVICE_SID_INFO { dwServiceSidType = Native.SERVICE_SID_TYPE_UNRESTRICTED };
                Native.ChangeServiceConfig2(svc, Native.SERVICE_CONFIG_SERVICE_SID_INFO, ref sidInfo);
            }
            finally
            {
                Native.CloseServiceHandle(svc);
            }
        }
        finally
        {
            Native.CloseServiceHandle(scm);
        }

        // Reiniciar automáticamente si el servicio falla.
        RunSc($"failure {AppPaths.ServiceName} reset= 86400 actions= restart/60000/restart/60000/restart/300000");
        Log.Info($"Servicio instalado (cuenta: {account}).");

        // Permisos: lectura de la configuración, escritura solo en status.json, logs y las carpetas elegidas.
        AsegurarCarpetaDeDatos(sidDelServicio);
        return AplicarPermisosDeCarpetas(SettingsStore.Load(), sidDelServicio);
    }

    /// <summary>
    /// Quita el servicio que haya (por ejemplo el de la v1.0.0, que corría como LocalSystem desde la carpeta de la
    /// app) y lo vuelve a instalar con la cuenta virtual (o la cuenta indicada) desde la copia protegida.
    /// </summary>
    public static ResultadoDePermisos Reinstalar(string? account, string? password)
    {
        // Con otra cuenta, la contraseña se comprueba antes de quitar el servicio que funciona; y la carpeta de
        // datos se asegura antes también, para no quedar sin servicio si no se puede.
        if (!string.IsNullOrWhiteSpace(account)) TestCredentials(account, password ?? "");
        AsegurarCarpetaDeDatos(string.IsNullOrWhiteSpace(account) ? CuentaVirtual.Sid(AppPaths.ServiceName) : SidDeCuenta(account));
        Uninstall();
        // «sc delete» deja el servicio marcado para borrar hasta que se cierran sus handles.
        for (var i = 0; i < 60 && RutaRegistrada() is not null; i++) Thread.Sleep(250);
        if (RutaRegistrada() is not null)
            throw new InvalidOperationException("Windows todavía no terminó de quitar el servicio anterior. " +
                "Cierra «Servicios» (services.msc) si está abierto y vuelve a intentarlo.");
        var avisos = Install(account, password);
        Start();
        return avisos;
    }

    /// <summary>
    /// True si el servicio instalado es de una versión anterior: corre desde una carpeta que no es la protegida
    /// o como LocalSystem. Hay que reinstalarlo («Reinstalar servicio»).
    /// </summary>
    public static bool NecesitaReinstalar()
    {
        if (DemoMode.Enabled) return false;
        if (EsServicioSinProteger()) return true;
        var cuenta = GetAccount();
        return cuenta is not null && EsCuentaDelSistema(cuenta);
    }

    private static bool EsCuentaDelSistema(string cuenta) =>
        cuenta.Trim() is var c && (c.Equals("LocalSystem", StringComparison.OrdinalIgnoreCase) ||
                                   c.Equals(@".\LocalSystem", StringComparison.OrdinalIgnoreCase) ||
                                   c.Equals(@"NT AUTHORITY\SYSTEM", StringComparison.OrdinalIgnoreCase));

    /// <summary>SID de la cuenta del servicio, o null si es LocalSystem (no necesita permisos extra).</summary>
    private static SecurityIdentifier? SidDeCuenta(string? cuenta)
    {
        if (string.IsNullOrWhiteSpace(cuenta) || EsCuentaDelSistema(cuenta)) return null;
        if (CuentaVirtual.Es(cuenta, AppPaths.ServiceName)) return CuentaVirtual.Sid(AppPaths.ServiceName);
        var nombre = NormalizeAccount(cuenta);
        if (nombre.StartsWith(@".", StringComparison.Ordinal)) nombre = Environment.MachineName + nombre[1..];
        var sid = (SecurityIdentifier)new NTAccount(nombre).Translate(typeof(SecurityIdentifier));
        return PermisosDeDatos.EsDelSistema(sid) ? null : sid;
    }

    /// <summary>SID de la cuenta con la que está instalado el servicio (null si no está o es LocalSystem).</summary>
    public static SecurityIdentifier? SidDelServicioInstalado()
    {
        try
        {
            return SidDeCuenta(GetAccount());
        }
        catch (Exception ex)
        {
            Log.Warn("No se pudo leer la cuenta del servicio: " + ex.Message);
            return null;
        }
    }

    /// <summary>Huella SHA-256 de los archivos del servicio, grabada en la app al compilar (publish.ps1).</summary>
    private static string? HuellaEsperada() =>
        typeof(ServiceManager).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "HuellaDelServicio")?.Value is { Length: > 0 } huella ? huella : null;

    private static int CopiarServicio()
    {
        var huella = HuellaEsperada();
        if (huella is null)
            Log.Warn("Esta compilación no trae la huella del servicio (no se armó con publish.ps1): solo se verifica la copia.");
        return CopiaDelServicio.Copiar(Path.GetDirectoryName(ServiceExePath)!, AppPaths.CarpetaServicioProtegida, huella);
    }

    /// <summary>
    /// Da a la cuenta del servicio permiso «Modificar» en las carpetas de origen y destino de la configuración y se
    /// lo quita a las que ya no se usan. Las anota en HKLM\SOFTWARE\LiberadorOneDrive ANTES de dar el permiso, para
    /// poder quitarlo aunque la app se cierre a mitad de camino. Si el destino no existe, lo crea con permisos
    /// propios; si existe y otros usuarios pueden escribir en él, lo devuelve en <see cref="ResultadoDePermisos.DestinoAbierto"/>
    /// para ofrecer cerrarlo. Con LocalSystem no hace nada.
    /// </summary>
    public static ResultadoDePermisos AplicarPermisosDeCarpetas(Settings settings, SecurityIdentifier? sid)
    {
        var avisos = new List<string>();
        if (DemoMode.Enabled || sid is null) return new ResultadoDePermisos(avisos, null);

        var carpetas = new List<string>();
        void Sumar(bool activa, string ruta)
        {
            if (!activa || !RutasProtegidas.FormaValida(ruta?.Trim())) return;
            var normal = PathUtil.Normalize(ruta!);
            if (!carpetas.Contains(normal, StringComparer.OrdinalIgnoreCase)) carpetas.Add(normal);
        }
        Sumar(settings.MoveVideos, settings.VideosSource);
        Sumar(settings.MoveImages, settings.ImagesSource);
        Sumar(true, settings.Destination);
        var destino = RutasProtegidas.FormaValida(settings.Destination?.Trim()) ? PathUtil.Normalize(settings.Destination!) : null;

        using var yo = WindowsIdentity.GetCurrent();
        if (destino is not null && !Directory.Exists(destino))
        {
            try
            {
                if (PermisosDeCarpetas.CrearDestino(destino, sid, yo.User!))
                    Log.Info($"Carpeta de destino creada con permisos propios: {destino}");
            }
            catch (Exception ex)
            {
                avisos.Add($"No se pudo crear la carpeta de destino {destino}: {ex.Message}");
            }
        }

        // Si cambió la cuenta del servicio, primero se le quita el permiso a la anterior.
        var (anteriores, sidAnterior) = LeerCarpetasConPermiso();
        var mismaCuenta = sidAnterior is not null && sidAnterior.Equals(sid);
        if (!mismaCuenta && sidAnterior is not null)
        {
            foreach (var anterior in anteriores) QuitarPermiso(anterior, sidAnterior);
            anteriores = [];
        }

        var existentes = carpetas.Where(Directory.Exists).ToList();
        AnotarCarpetasConPermiso(anteriores.Union(existentes, StringComparer.OrdinalIgnoreCase).ToList(), sid);

        var concedidas = new List<string>();
        foreach (var carpeta in carpetas)
        {
            try
            {
                if (!Directory.Exists(carpeta))
                {
                    avisos.Add($"La carpeta {carpeta} no existe: el servicio tendrá permiso cuando exista y guardes la configuración.");
                    continue;
                }
                if (PermisosDeCarpetas.Conceder(carpeta, sid)) Log.Info($"Permiso «Modificar» para el servicio en {carpeta}.");
                concedidas.Add(carpeta);
            }
            catch (Exception ex)
            {
                avisos.Add($"No se pudo dar permiso al servicio en {carpeta}: {ex.Message}");
            }
        }

        var quedan = new List<string>(concedidas);
        foreach (var anterior in anteriores)
        {
            if (concedidas.Contains(anterior, StringComparer.OrdinalIgnoreCase)) continue;
            if (!QuitarPermiso(anterior, sid)) quedan.Add(anterior); // se vuelve a intentar la próxima vez
        }
        // Una carpeta que falló al conceder pudo quedar con el permiso: sigue anotada.
        quedan.AddRange(existentes.Where(c => !quedan.Contains(c, StringComparer.OrdinalIgnoreCase)));
        AnotarCarpetasConPermiso(quedan, sid);

        string? abierto = null;
        if (destino is not null && Directory.Exists(destino))
        {
            try
            {
                if (!PermisosDeCarpetas.EstaCerrada(destino, sid, yo.User!)) abierto = destino;
            }
            catch (Exception ex)
            {
                avisos.Add($"No se pudieron revisar los permisos de {destino}: {ex.Message}");
            }
        }
        if (abierto is not null)
            Log.Warn($"Otros usuarios pueden escribir en la carpeta de destino {abierto} (o no es tuya ni de Administradores).");
        foreach (var aviso in avisos) Log.Warn(aviso);
        return new ResultadoDePermisos(avisos, abierto);
    }

    /// <summary>Deja la carpeta de destino solo para ti, el sistema, Administradores y el servicio (lo pide la persona).</summary>
    public static void CerrarDestino(string carpeta)
    {
        if (DemoMode.Enabled) return;
        using var yo = WindowsIdentity.GetCurrent();
        PermisosDeCarpetas.Cerrar(carpeta, SidDelServicioInstalado(), yo.User!);
        Log.Info($"Permisos de la carpeta de destino cerrados: {carpeta}");
    }

    private static bool QuitarPermiso(string carpeta, SecurityIdentifier sid)
    {
        try
        {
            if (PermisosDeCarpetas.Quitar(carpeta, sid)) Log.Info($"Se quitó el permiso del servicio en {carpeta} (ya no se usa).");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"No se pudo quitar el permiso del servicio en {carpeta}: {ex.Message}");
            return false;
        }
    }

    /// <summary>Quita el permiso del servicio en todas las carpetas donde la app lo puso (al desinstalar).</summary>
    private static void QuitarPermisosDeCarpetas()
    {
        var (anteriores, sid) = LeerCarpetasConPermiso();
        if (sid is null) return;
        foreach (var carpeta in anteriores)
        {
            try
            {
                if (PermisosDeCarpetas.Quitar(carpeta, sid)) Log.Info($"Se quitó el permiso del servicio en {carpeta}.");
            }
            catch (Exception ex)
            {
                Log.Warn($"No se pudo quitar el permiso del servicio en {carpeta}: {ex.Message}");
            }
        }
    }

    private static (List<string> Carpetas, SecurityIdentifier? Sid) LeerCarpetasConPermiso()
    {
        using var clave = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(AppPaths.ClaveRegistro);
        var carpetas = (clave?.GetValue(AppPaths.ValorCarpetasConPermiso) as string[])?.ToList() ?? [];
        SecurityIdentifier? sid = null;
        try
        {
            if (clave?.GetValue(AppPaths.ValorCuentaConPermiso) is string texto) sid = new SecurityIdentifier(texto);
        }
        catch
        {
            // valor dañado: no se quita nada
        }
        return (carpetas, sid);
    }

    private static void AnotarCarpetasConPermiso(List<string> carpetas, SecurityIdentifier sid)
    {
        using var clave = Microsoft.Win32.Registry.LocalMachine.CreateSubKey(AppPaths.ClaveRegistro);
        clave.SetValue(AppPaths.ValorCarpetasConPermiso, carpetas.ToArray(), Microsoft.Win32.RegistryValueKind.MultiString);
        clave.SetValue(AppPaths.ValorCuentaConPermiso, sid.Value);
    }

    public static void Start()
    {
        if (DemoMode.Enabled)
        {
            Thread.Sleep(500);
            DemoMode.State = ServiceState.EnEjecucion;
            Log.Info("Servicio iniciado (simulado).");
            return;
        }
        using var sc = Find() ?? throw new InvalidOperationException("El servicio no está instalado.");
        if (sc.Status != ServiceControllerStatus.Running)
        {
            sc.Start();
            sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));
        }
    }

    public static void Stop()
    {
        if (DemoMode.Enabled)
        {
            if (DemoMode.State == ServiceState.EnEjecucion) Log.Info("Servicio detenido (simulado).");
            DemoMode.State = DemoMode.State == ServiceState.NoInstalado ? ServiceState.NoInstalado : ServiceState.Detenido;
            return;
        }
        using var sc = Find();
        if (sc is null || sc.Status == ServiceControllerStatus.Stopped) return;
        sc.Stop();
        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
    }

    public static void Uninstall()
    {
        if (DemoMode.Enabled)
        {
            DemoMode.State = ServiceState.NoInstalado;
            Log.Info("Servicio desinstalado (simulado).");
            return;
        }
        try
        {
            Stop();
        }
        catch (Exception ex)
        {
            Log.Warn("No se pudo detener el servicio; se quita igual: " + ex.Message);
        }
        // Si Windows no lo quita, el servicio sigue usando su copia y sus permisos: no se toca nada más.
        RunSc($"delete {AppPaths.ServiceName}");
        Log.Info("Servicio desinstalado.");
        // Desde acá, cada paso por separado: que falle uno no deja sin hacer los demás.
        try
        {
            QuitarPermisosDeCarpetas();
        }
        catch (Exception ex)
        {
            Log.Warn("No se pudieron quitar los permisos del servicio en las carpetas: " + ex.Message);
        }
        try
        {
            CopiaDelServicio.Borrar(AppPaths.CarpetaServicioProtegida);
        }
        catch (Exception ex)
        {
            Log.Warn($"No se pudo borrar la copia del servicio en {AppPaths.CarpetaServicioProtegida}: {ex.Message}");
        }
        try
        {
            Microsoft.Win32.Registry.LocalMachine.DeleteSubKeyTree(AppPaths.ClaveRegistro, throwOnMissingSubKey: false);
        }
        catch (Exception ex)
        {
            Log.Warn($"No se pudo borrar la clave HKLM\\{AppPaths.ClaveRegistro}: {ex.Message}");
        }
    }

    /// <summary>Detiene el servicio, copia los binarios nuevos desde la carpeta de la app (verificados) y lo vuelve a iniciar si estaba en marcha.</summary>
    public static void Actualizar()
    {
        var sid = SidDelServicioInstalado();
        AsegurarCarpetaDeDatos(sid); // si no se puede, no se actualiza nada
        var estabaEnMarcha = GetState() == ServiceState.EnEjecucion;
        Stop();
        var copiados = CopiarServicio();
        AplicarPermisosDeCarpetas(SettingsStore.Load(), sid);
        Log.Info($"Servicio actualizado en {AppPaths.CarpetaServicioProtegida} ({copiados} archivo(s), SHA-256 verificado).");
        if (estabaEnMarcha) Start();
    }

    /// <summary>Ruta con la que Windows tiene registrado el servicio (ImagePath), o null si no está instalado.</summary>
    public static string? RutaRegistrada()
    {
        using var clave = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{AppPaths.ServiceName}");
        return clave?.GetValue("ImagePath") as string;
    }

    private static string? CarpetaDeOrigenRegistrada()
    {
        using var clave = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(AppPaths.ClaveRegistro);
        return clave?.GetValue(AppPaths.ValorCarpetaDeOrigen) as string;
    }

    private static void AnotarCarpetaDeOrigen()
    {
        using var clave = Microsoft.Win32.Registry.LocalMachine.CreateSubKey(AppPaths.ClaveRegistro);
        clave.SetValue(AppPaths.ValorCarpetaDeOrigen, CarpetaDeEstaApp);
    }

    /// <summary>
    /// True si el servicio instalado corre desde una carpeta que no es la protegida (instalaciones de la v1.0.0):
    /// hay que desinstalarlo y volver a instalarlo.
    /// </summary>
    public static bool EsServicioSinProteger()
    {
        if (DemoMode.Enabled) return false;
        try
        {
            var ruta = RutaRegistrada();
            return ruta is not null && !ServicioRegistrado.EsElMismoEjecutable(ruta, AppPaths.EjecutableServicioProtegido);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Órdenes que manda el instalador («LiberadorOneDrive.exe --servicio detener|iniciar|quitar|actualizar»).
    /// Windows pide permiso de administrador por el manifiesto de la app. Solo se toca el servicio si corre
    /// la copia protegida y en el registro figura que se instaló desde esta carpeta; el de otra copia no se toca.
    /// Devuelve 0 si salió bien (o no había nada que hacer), 1 si falló, 2 si el servicio es de otra
    /// carpeta y 3 si la orden no existe.
    /// </summary>
    public static int EjecutarOrdenDelInstalador(string orden)
    {
        if (orden is not ("detener" or "iniciar" or "quitar" or "actualizar")) return 3;
        try
        {
            var registrada = RutaRegistrada();
            if (registrada is null) return 0; // no está instalado
            var origen = CarpetaDeOrigenRegistrada();
            if (!ServicioRegistrado.EsDeEstaCopia(registrada, origen, AppPaths.EjecutableServicioProtegido, CarpetaDeEstaApp))
            {
                Log.Warn($"Instalador: el servicio es de otra copia ({registrada}, origen {origen ?? "sin anotar"}); no se toca.");
                return 2;
            }
            switch (orden)
            {
                case "detener": Stop(); Log.Info("Instalador: servicio detenido."); break;
                case "iniciar": Start(); Log.Info("Instalador: servicio iniciado."); break;
                case "actualizar": Actualizar(); break;
                default: Uninstall(); break;
            }
            return 0;
        }
        catch (Exception ex)
        {
            Log.Error($"Instalador: no se pudo {orden} el servicio: {ex.Message}");
            return 1;
        }
    }

    /// <summary>
    /// Deja C:\ProgramData\LiberadorOneDrive con permisos cerrados (<see cref="PermisosDeDatos"/>): SYSTEM y
    /// Administradores con control total, el resto y la cuenta del servicio solo lectura, y el servicio con
    /// «Modificar» solo en status.json y logs. Quita el permiso de modificación para todos los usuarios que ponía
    /// la v1.0.0.
    /// </summary>
    /// <returns>False si no se pudo (queda anotado en el registro).</returns>
    public static bool EnsureDataDirAccess()
    {
        try
        {
            AsegurarCarpetaDeDatos(SidDelServicioInstalado());
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn(ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Como <see cref="EnsureDataDirAccess()"/>, pero lanza si no se puede: antes de guardar, instalar o actualizar,
    /// así nunca se escribe ni se lee la configuración a través de un enlace o de una carpeta ajena.
    /// </summary>
    public static void AsegurarCarpetaDeDatos(SecurityIdentifier? sid)
    {
        if (DemoMode.Enabled) return;
        try
        {
            PermisosDeDatos.Proteger(AppPaths.DataDir, sid);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"No se pudo asegurar la carpeta de datos {AppPaths.DataDir} ({ex.Message}). No se guarda, instala ni " +
                "actualiza nada hasta resolverlo: si es un enlace o tiene permisos raros, bórrala como administrador.", ex);
        }
    }

    private static ServiceController? Find() =>
        ServiceController.GetServices().FirstOrDefault(s =>
            string.Equals(s.ServiceName, AppPaths.ServiceName, StringComparison.OrdinalIgnoreCase));

    private static string NormalizeAccount(string account)
    {
        account = account.Trim();
        if (account.Contains('@') || account.Contains('\\')) return account;
        return @".\" + account;
    }

    private static void RunSc(string arguments)
    {
        var psi = new ProcessStartInfo("sc.exe", arguments)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var p = Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0)
            throw new InvalidOperationException($"sc.exe {arguments.Split(' ')[0]} falló ({p.ExitCode}): {output.Trim()}");
    }

    /// <summary>Concede el permiso de servicio a la cuenta y comprueba la contraseña, sin instalar nada.</summary>
    public static void TestCredentials(string account, string password)
    {
        if (DemoMode.Enabled) return;
        account = NormalizeAccount(account);
        GrantServiceLogonRight(account); // sin este permiso, LogonUser (tipo servicio) falla aunque la contraseña sea correcta
        ValidateCredentials(account, password);
    }

    private const string CuentaAdministradora =
        "Esa cuenta es de administrador: el servicio tendría los mismos permisos que un administrador. Usa la cuenta " +
        "propia del servicio (deja la casilla sin marcar) o una cuenta estándar, sin permisos de administrador.";

    /// <summary>
    /// Verifica usuario y contraseña con LogonUser (tipo "servicio"). Lanza una excepción
    /// con un mensaje claro si Windows rechaza las credenciales.
    /// </summary>
    public static void ValidateCredentials(string account, string password)
    {
        account = NormalizeAccount(account);
        string user;
        string? domain;
        if (account.Contains('@'))
        {
            user = account;
            domain = null;
        }
        else
        {
            var idx = account.IndexOf('\\');
            domain = account[..idx];
            user = account[(idx + 1)..];
        }

        if (Native.LogonUser(user, domain, password, Native.LOGON32_LOGON_SERVICE, Native.LOGON32_PROVIDER_DEFAULT, out var token))
        {
            try
            {
                // Una cuenta de administrador no sirve para el servicio: con ella, cualquier carrera con enlaces
                // al mover archivos tendría permisos de administrador.
                using var identidad = new WindowsIdentity(token);
                if (new WindowsPrincipal(identidad).IsInRole(WindowsBuiltInRole.Administrator))
                    throw new InvalidOperationException(CuentaAdministradora);
            }
            finally
            {
                Native.CloseHandle(token);
            }
            return;
        }

        var err = Marshal.GetLastWin32Error();
        var message = err switch
        {
            1326 => "El usuario o la contraseña no son correctos. Recuerda que el PIN no sirve: usa la contraseña de tu cuenta " +
                    "(si entras con una cuenta Microsoft, la contraseña de esa cuenta). Si la cambiaste hace poco y solo has " +
                    "entrado con PIN, bloquea el equipo (Win + L), entra una vez con la contraseña y vuelve a intentarlo.",
            1327 => "Windows no permite iniciar sesión con esta cuenta (restricción de cuenta; por ejemplo, contraseña en blanco).",
            1330 => "La contraseña de esta cuenta ha caducado. Cámbiala y vuelve a intentarlo.",
            1331 => "La cuenta está deshabilitada.",
            1909 => "La cuenta está bloqueada por demasiados intentos fallidos. Espera unos minutos y vuelve a intentarlo.",
            1385 => "La cuenta no tiene permiso para iniciar sesión como servicio (puede estar bloqueado por una directiva del equipo).",
            _ => $"Windows rechazó las credenciales: {new Win32Exception(err).Message} (código {err}).",
        };
        throw new InvalidOperationException(message);
    }

    /// <summary>Concede "Iniciar sesión como servicio" (SeServiceLogonRight) a la cuenta.</summary>
    private static void GrantServiceLogonRight(string account)
    {
        var lookup = account.StartsWith(@".\", StringComparison.Ordinal)
            ? Environment.MachineName + account[1..]
            : account;
        SecurityIdentifier sid;
        try
        {
            sid = (SecurityIdentifier)new NTAccount(lookup).Translate(typeof(SecurityIdentifier));
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"No se encontró la cuenta '{account}': {ex.Message}");
        }

        var sidBytes = new byte[sid.BinaryLength];
        sid.GetBinaryForm(sidBytes, 0);

        var attrs = new Native.LSA_OBJECT_ATTRIBUTES();
        var status = Native.LsaOpenPolicy(IntPtr.Zero, ref attrs, Native.POLICY_CREATE_ACCOUNT | Native.POLICY_LOOKUP_NAMES, out var policy);
        if (status != 0) throw new Win32Exception(Native.LsaNtStatusToWinError(status));
        var sidHandle = GCHandle.Alloc(sidBytes, GCHandleType.Pinned);
        try
        {
            const string right = "SeServiceLogonRight";
            var rights = new[]
            {
                new Native.LSA_UNICODE_STRING
                {
                    Buffer = right,
                    Length = (ushort)(right.Length * 2),
                    MaximumLength = (ushort)((right.Length + 1) * 2),
                },
            };
            status = Native.LsaAddAccountRights(policy, sidHandle.AddrOfPinnedObject(), rights, 1);
            if (status != 0) throw new Win32Exception(Native.LsaNtStatusToWinError(status));
        }
        finally
        {
            sidHandle.Free();
            Native.LsaClose(policy);
        }
    }

    private static class Native
    {
        public const uint SC_MANAGER_ALL_ACCESS = 0xF003F;
        public const uint SERVICE_ALL_ACCESS = 0xF01FF;
        public const uint SERVICE_WIN32_OWN_PROCESS = 0x10;
        public const uint SERVICE_AUTO_START = 0x2;
        public const uint SERVICE_ERROR_NORMAL = 0x1;
        public const uint SERVICE_CONFIG_DESCRIPTION = 1;
        public const uint SERVICE_CONFIG_SERVICE_SID_INFO = 5;
        public const uint SERVICE_SID_TYPE_UNRESTRICTED = 1;
        public const int ERROR_SERVICE_EXISTS = 1073;
        public const uint POLICY_CREATE_ACCOUNT = 0x10;
        public const uint POLICY_LOOKUP_NAMES = 0x800;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct SERVICE_DESCRIPTION
        {
            public string lpDescription;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SERVICE_SID_INFO
        {
            public uint dwServiceSidType;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct LSA_OBJECT_ATTRIBUTES
        {
            public int Length;
            public IntPtr RootDirectory;
            public IntPtr ObjectName;
            public uint Attributes;
            public IntPtr SecurityDescriptor;
            public IntPtr SecurityQualityOfService;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct LSA_UNICODE_STRING
        {
            public ushort Length;
            public ushort MaximumLength;
            public string Buffer;
        }

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr OpenSCManager(string? machine, string? database, uint access);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr CreateService(IntPtr scm, string name, string displayName, uint access,
            uint serviceType, uint startType, uint errorControl, string binaryPath, string? loadOrderGroup,
            IntPtr tagId, string? dependencies, string? account, string? password);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool ChangeServiceConfig2(IntPtr service, uint infoLevel, ref SERVICE_DESCRIPTION info);

        [DllImport("advapi32.dll", SetLastError = true, EntryPoint = "ChangeServiceConfig2W")]
        public static extern bool ChangeServiceConfig2(IntPtr service, uint infoLevel, ref SERVICE_SID_INFO info);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool CloseServiceHandle(IntPtr handle);

        [DllImport("advapi32.dll")]
        public static extern uint LsaOpenPolicy(IntPtr systemName, ref LSA_OBJECT_ATTRIBUTES attrs, uint access, out IntPtr policy);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        public static extern uint LsaAddAccountRights(IntPtr policy, IntPtr sid, LSA_UNICODE_STRING[] rights, uint count);

        [DllImport("advapi32.dll")]
        public static extern uint LsaClose(IntPtr policy);

        [DllImport("advapi32.dll")]
        public static extern int LsaNtStatusToWinError(uint status);

        public const int LOGON32_LOGON_SERVICE = 5;
        public const int LOGON32_PROVIDER_DEFAULT = 0;

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool LogonUser(string user, string? domain, string password, int logonType, int provider, out IntPtr token);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr handle);
    }
}

/// <summary>Resultado de dar permisos al servicio: avisos para mostrar y, si hace falta, el destino que conviene cerrar.</summary>
public sealed record ResultadoDePermisos(IReadOnlyList<string> Avisos, string? DestinoAbierto);
