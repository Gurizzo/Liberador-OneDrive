using System.ComponentModel;
using System.Diagnostics;
using System.IO;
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
    public static string ServiceExePath => Path.Combine(AppContext.BaseDirectory, AppPaths.ServiceSubfolder, AppPaths.ServiceExeName);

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
        if (DemoMode.Enabled) return "LocalSystem (simulado)";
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

    /// <summary>Instala el servicio. Si <paramref name="account"/> es null se usa LocalSystem.</summary>
    public static void Install(string? account, string? password)
    {
        if (DemoMode.Enabled)
        {
            Thread.Sleep(900);
            DemoMode.State = ServiceState.Detenido;
            Log.Info("Servicio instalado (simulado, cuenta: LocalSystem).");
            return;
        }

        if (!File.Exists(ServiceExePath))
            throw new FileNotFoundException($"No se encontró {AppPaths.ServiceExeName} junto a la aplicación.", ServiceExePath);

        EnsureDataDirAccess();

        if (!string.IsNullOrWhiteSpace(account))
        {
            account = NormalizeAccount(account);
            GrantServiceLogonRight(account);
            // Se comprueba la contraseña ANTES de crear el servicio, con el mismo tipo de
            // inicio de sesión que usará Windows para arrancarlo.
            ValidateCredentials(account, password ?? "");
        }
        else
        {
            account = null;
            password = null;
        }

        var scm = Native.OpenSCManager(null, null, Native.SC_MANAGER_ALL_ACCESS);
        if (scm == IntPtr.Zero) throw new Win32Exception();
        try
        {
            var svc = Native.CreateService(scm, AppPaths.ServiceName, AppPaths.ServiceDisplayName,
                Native.SERVICE_ALL_ACCESS, Native.SERVICE_WIN32_OWN_PROCESS, Native.SERVICE_AUTO_START,
                Native.SERVICE_ERROR_NORMAL, $"\"{ServiceExePath}\"", null, IntPtr.Zero, null, account, password);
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
        Log.Info($"Servicio instalado (cuenta: {account ?? "LocalSystem"}).");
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
        Stop();
        RunSc($"delete {AppPaths.ServiceName}");
        Log.Info("Servicio desinstalado.");
    }

    /// <summary>
    /// Órdenes que manda el instalador («LiberadorOneDrive.exe --servicio detener|iniciar|quitar»).
    /// Windows pide permiso de administrador por el manifiesto de la app. Solo se toca el servicio si
    /// está registrado con el ejecutable de esta misma carpeta; el de otra copia de la app no se toca.
    /// Devuelve 0 si salió bien (o no había nada que hacer), 1 si falló, 2 si el servicio es de otra
    /// carpeta y 3 si la orden no existe.
    /// </summary>
    public static int EjecutarOrdenDelInstalador(string orden)
    {
        if (orden is not ("detener" or "iniciar" or "quitar")) return 3;
        try
        {
            string? registrada;
            using (var clave = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{AppPaths.ServiceName}"))
                registrada = clave?.GetValue("ImagePath") as string;
            if (registrada is null) return 0; // no está instalado
            if (!ServicioRegistrado.EsElMismoEjecutable(registrada, ServiceExePath))
            {
                Log.Warn($"Instalador: el servicio es de otra carpeta ({registrada}); no se toca.");
                return 2;
            }
            switch (orden)
            {
                case "detener": Stop(); Log.Info("Instalador: servicio detenido."); break;
                case "iniciar": Start(); Log.Info("Instalador: servicio iniciado."); break;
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
    /// Crea C:\ProgramData\LiberadorOneDrive y da permiso de modificación a los usuarios
    /// autenticados, para que el servicio pueda escribir aunque se ejecute con otra cuenta.
    /// </summary>
    public static void EnsureDataDirAccess()
    {
        if (DemoMode.Enabled) return;
        var dir = Directory.CreateDirectory(AppPaths.DataDir);
        try
        {
            var security = dir.GetAccessControl();
            var users = new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null);
            security.AddAccessRule(new FileSystemAccessRule(users, FileSystemRights.Modify,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
            dir.SetAccessControl(security);
        }
        catch (Exception ex)
        {
            Log.Warn("No se pudieron ajustar los permisos de la carpeta de datos: " + ex.Message);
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
            Native.CloseHandle(token);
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
        public const int ERROR_SERVICE_EXISTS = 1073;
        public const uint POLICY_CREATE_ACCOUNT = 0x10;
        public const uint POLICY_LOOKUP_NAMES = 0x800;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct SERVICE_DESCRIPTION
        {
            public string lpDescription;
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
