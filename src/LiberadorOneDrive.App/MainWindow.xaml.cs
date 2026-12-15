using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using LiberadorOneDrive.Core;
using Microsoft.Win32;

namespace LiberadorOneDrive.App;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly bool _isAdmin = ServiceManager.IsAdministrator();
    private bool _loading = true;
    private bool _dirty;
    private bool _busy;
    private bool _necesitaReinstalar;
    private ServiceState _state = ServiceState.Desconocido;
    private string _lastLogText = "";

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => UseDarkTitleBar();

        // Antes de leer la configuración se asegura su carpeta (la v1.0.0 dejaba que cualquier usuario la modificara).
        ResultadoDeProteger? proteccion = null;
        string? errorDeDatos = null;
        if (_isAdmin && !DemoMode.Enabled)
        {
            try
            {
                proteccion = ServiceManager.AsegurarCarpetaDeDatos(ServiceManager.SidDelServicioInstalado());
            }
            catch (Exception ex)
            {
                errorDeDatos = ex.Message;
                Log.Warn(ex.Message);
            }
        }
        // Si no se pudo, no se muestra lo que haya en una carpeta que otros pueden cambiar.
        LoadIntoUi(errorDeDatos is null ? SettingsStore.Load() : new Settings());
        AccountBox.Text = @".\" + Environment.UserName;
        _loading = false;
        SetDirty(false);
        UpdatePreview();

        if (DemoMode.Enabled)
        {
            Title += " · Modo demo";
            ShowFooter("Modo demostración: archivos de ejemplo y servicio simulado. No se toca nada real.");
        }
        else if (errorDeDatos is not null)
            ShowFooter($"Seguridad: no se pudo asegurar la carpeta de datos {AppPaths.DataDir}. No se va a guardar ni " +
                       "instalar nada hasta resolverlo (mira la actividad).", warn: true);
        else if (!_isAdmin)
            ShowFooter("Ejecuta la aplicación como administrador para guardar la configuración y controlar el servicio.", warn: true);
        else if (ServiceManager.NecesitaReinstalar())
            ShowFooter("Seguridad: el servicio es de una versión anterior (corre como cuenta del sistema o desde una carpeta " +
                       "que se puede modificar). Toca «Reinstalar servicio»: queda con su propia cuenta y desde Archivos de programa.", warn: true);
        else
            ShowFooter("Configuración cargada desde " + AppPaths.SettingsFile);

        if (proteccion?.Apartada is { } apartada)
            Loaded += (_, _) => MessageBox.Show(this,
                "La carpeta de datos la podían modificar otros usuarios de esta PC (así la dejaba la versión 1.0.0), " +
                "así que se creó una nueva con permisos cerrados. La anterior quedó en:\n\n" + apartada +
                "\n\n(puedes borrarla cuando quieras).\n\n" +
                (proteccion.ConfiguracionCopiada
                    ? "Se copió la configuración. Revisa que las carpetas de origen y destino sean las tuyas antes de " +
                      "guardar, instalar o reinstalar el servicio."
                    : "La configuración no se copió (no era válida): vuelve a elegir las carpetas y guarda."),
                "Carpeta de datos", MessageBoxButton.OK, MessageBoxImage.Warning);

        _timer.Tick += (_, _) => RefreshStatus();
        _timer.Start();
        RefreshStatus();
        _ = ScanAsync(silent: true);
        Loaded += async (_, _) => await BuscarVersionNuevaAsync();
    }

    // ───────────────────────── Versión nueva y Acerca de ─────────────────────────

    private AvisoDeVersion? _versionNueva;

    /// <summary>Consulta en segundo plano, como mucho una vez por día. Si no hay nada nuevo o falla, no muestra nada.</summary>
    private async Task BuscarVersionNuevaAsync()
    {
        var instalada = VentanaAcercaDe.VersionInstalada;
        _versionNueva = await Task.Run(() => Actualizaciones.BuscarAsync(instalada, DateOnly.FromDateTime(DateTime.Now),
            AppPaths.ArchivoActualizaciones, () => Actualizaciones.ConsultarAsync()));
        if (_versionNueva is null) return;
        TituloVersion.Text = $"Hay una versión nueva: {_versionNueva.Etiqueta}";
        DetalleVersion.Text = $"Tenés la v{instalada.ToString(3)}. La descarga se abre en el navegador; nada se instala solo.";
        AvisoVersion.Visibility = Visibility.Visible;
    }

    private void DescargarVersion_Click(object sender, RoutedEventArgs e)
    {
        if (_versionNueva is null) return;
        // La app instalada baja el instalador y la portable el zip (lo decide el marcador del instalador).
        var descarga = _versionNueva.Descarga(Actualizaciones.EsInstalada(AppContext.BaseDirectory));
        if (Navegador.AbrirEnlace(descarga))
            AvisoVersion.Visibility = Visibility.Collapsed;
        else
            ShowFooter("No se pudo abrir el navegador. La versión nueva está en " + descarga, warn: true);
    }

    private void AhoraNo_Click(object sender, RoutedEventArgs e)
    {
        if (_versionNueva is not null) Actualizaciones.Descartar(_versionNueva, AppPaths.ArchivoActualizaciones);
        AvisoVersion.Visibility = Visibility.Collapsed;
    }

    private void AcercaDe_Click(object sender, RoutedEventArgs e) => new VentanaAcercaDe { Owner = this }.ShowDialog();

    // ───────────────────────── Configuración ↔ UI ─────────────────────────

    private void LoadIntoUi(Settings s)
    {
        VideosSourceBox.Text = s.VideosSource;
        ImagesSourceBox.Text = s.ImagesSource;
        DestinationBox.Text = s.Destination;
        VideosFolderBox.Text = s.VideosFolderName;
        ImagesFolderBox.Text = s.ImagesFolderName;
        MoveVideosCheck.IsChecked = s.MoveVideos;
        MoveImagesCheck.IsChecked = s.MoveImages;
        IntervalBox.Text = s.IntervalValue.ToString();
        (s.IntervalUnit switch
        {
            IntervalUnit.Horas => UnitHours,
            IntervalUnit.Dias => UnitDays,
            _ => UnitMinutes,
        }).IsChecked = true;
        MinAgeBox.Text = s.MinFileAgeMinutes.ToString();
        (s.Conflict switch
        {
            ConflictPolicy.Sobrescribir => ConflictOverwrite,
            ConflictPolicy.Omitir => ConflictSkip,
            _ => ConflictRename,
        }).IsChecked = true;
        SubfoldersCheck.IsChecked = s.IncludeSubfolders;
        ByMonthCheck.IsChecked = s.OrganizeByMonth;
        DeleteEmptyCheck.IsChecked = s.DeleteEmptyFolders;
        KeepDownloadedCheck.IsChecked = s.KeepSourcesDownloaded;
    }

    private Settings ReadFromUi() => new()
    {
        VideosSource = VideosSourceBox.Text.Trim(),
        ImagesSource = ImagesSourceBox.Text.Trim(),
        Destination = DestinationBox.Text.Trim(),
        VideosFolderName = VideosFolderBox.Text.Trim(),
        ImagesFolderName = ImagesFolderBox.Text.Trim(),
        MoveVideos = MoveVideosCheck.IsChecked == true,
        MoveImages = MoveImagesCheck.IsChecked == true,
        IntervalValue = int.TryParse(IntervalBox.Text, out var iv) ? iv : 0,
        IntervalUnit = UnitHours.IsChecked == true ? IntervalUnit.Horas
                     : UnitDays.IsChecked == true ? IntervalUnit.Dias
                     : IntervalUnit.Minutos,
        MinFileAgeMinutes = int.TryParse(MinAgeBox.Text, out var age) ? age : -1,
        Conflict = ConflictOverwrite.IsChecked == true ? ConflictPolicy.Sobrescribir
                 : ConflictSkip.IsChecked == true ? ConflictPolicy.Omitir
                 : ConflictPolicy.Renombrar,
        IncludeSubfolders = SubfoldersCheck.IsChecked == true,
        OrganizeByMonth = ByMonthCheck.IsChecked == true,
        DeleteEmptyFolders = DeleteEmptyCheck.IsChecked == true,
        KeepSourcesDownloaded = KeepDownloadedCheck.IsChecked == true,
    };

    private Settings? ReadValidated()
    {
        var s = ReadFromUi();
        var errors = s.Validate();
        if (errors.Count == 0) return s;
        MessageBox.Show(this, "Revisa la configuración:\n\n• " + string.Join("\n• ", errors),
            "Configuración no válida", MessageBoxButton.OK, MessageBoxImage.Warning);
        return null;
    }

    private bool TrySave(out Settings? saved)
    {
        saved = ReadValidated();
        if (saved is null) return false;
        try
        {
            // Si la carpeta de datos no se puede asegurar (un enlace, permisos ajenos), no se guarda nada.
            if (_isAdmin) ServiceManager.AsegurarCarpetaDeDatos(ServiceManager.SidDelServicioInstalado());
            SettingsStore.Save(saved);
            Log.Info("Configuración guardada.");
            SetDirty(false);
            RequestDownloads(saved);
            if (_isAdmin && _state != ServiceState.NoInstalado) _ = AplicarPermisosAsync(saved);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            ShowError("No hay permisos para guardar en " + AppPaths.DataDir + ". Abre la aplicación como administrador.");
        }
        catch (Exception ex)
        {
            ShowError("No se pudo guardar la configuración: " + ex.Message);
        }
        saved = null;
        return false;
    }

    /// <summary>Da al servicio permiso en las carpetas nuevas y se lo quita en las que ya no se usan.</summary>
    private async Task AplicarPermisosAsync(Settings s)
    {
        try
        {
            var resultado = await Task.Run(() => ServiceManager.AplicarPermisosDeCarpetas(s, ServiceManager.SidDelServicioInstalado()));
            MostrarResultado(resultado, null);
        }
        catch (Exception ex)
        {
            ShowError("No se pudieron ajustar los permisos del servicio en las carpetas: " + ex.Message);
        }
    }

    /// <summary>Muestra los avisos y, si otros usuarios pueden escribir en el destino, ofrece cerrarlo.</summary>
    private void MostrarResultado(ResultadoDePermisos resultado, string? textoBien)
    {
        if (resultado.Avisos.Count > 0) ShowFooter((textoBien is null ? "" : textoBien + " Con avisos: ") + resultado.Avisos[0], warn: true);
        else if (textoBien is not null) ShowFooter("✓ " + textoBien);
        if (resultado.DestinoAbierto is not { } destino) return;
        if (MessageBox.Show(this, $"Otros usuarios de esta PC pueden escribir en la carpeta de destino:\n\n{destino}\n\n" +
                "(por ejemplo, si la creó la v1.0.0 en la raíz del disco). ¿Dejarla solo para ti, el sistema, los " +
                "administradores y el servicio? Los archivos no se tocan; solo sus permisos.",
                "Carpeta de destino", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.Yes) != MessageBoxResult.Yes)
        {
            Log.Warn($"La carpeta de destino {destino} quedó con los permisos que tenía (lo eligió la persona).");
            return;
        }
        try
        {
            ServiceManager.CerrarDestino(destino);
            ShowFooter("✓ La carpeta de destino quedó solo para ti, el sistema, los administradores y el servicio.");
        }
        catch (Exception ex)
        {
            ShowError("No se pudieron cerrar los permisos de la carpeta de destino: " + ex.Message);
        }
    }

    /// <summary>
    /// Pide a OneDrive (desde tu sesión) que descargue lo que está "solo en línea" en las carpetas de origen.
    /// El servicio lo repite en cada ciclo para los archivos nuevos.
    /// </summary>
    private void RequestDownloads(Settings s)
    {
        if (!s.KeepSourcesDownloaded) return;
        _ = Task.Run(() =>
        {
            foreach (var (_, source, _) in FileMover.Jobs(s))
                FileMover.KeepDownloaded(source, s.IncludeSubfolders);
        });
    }

    // ───────────────────────── Eventos de configuración ─────────────────────────

    private void AnyChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        SetDirty(true);
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        if (VideosPreview is null) return;
        var dest = DestinationBox.Text.Trim();
        string Combine(string sub)
        {
            try { return Path.Combine(dest, sub.Trim()); }
            catch { return "(ruta no válida)"; }
        }
        var month = ByMonthCheck.IsChecked == true ? @"\AAAA-MM" : "";
        VideosPreview.Text = MoveVideosCheck.IsChecked == true ? Combine(VideosFolderBox.Text) + month : "(desactivado)";
        ImagesPreview.Text = MoveImagesCheck.IsChecked == true ? Combine(ImagesFolderBox.Text) + month : "(desactivado)";
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { CommandParameter: string boxName } || FindName(boxName) is not TextBox box) return;
        var dialog = new OpenFolderDialog { Title = "Selecciona una carpeta" };
        if (Directory.Exists(box.Text)) dialog.InitialDirectory = box.Text;
        if (dialog.ShowDialog(this) == true) box.Text = dialog.FolderName;
    }

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Content: string text }) return;
        var m = Regex.Match(text, @"(\d+)\s*(\w+)");
        if (!m.Success) return;
        IntervalBox.Text = m.Groups[1].Value;
        var unit = m.Groups[2].Value.ToLowerInvariant();
        (unit.StartsWith("h") ? UnitHours : unit.StartsWith("d") ? UnitDays : UnitMinutes).IsChecked = true;
    }

    private void Digits_PreviewTextInput(object sender, TextCompositionEventArgs e) =>
        e.Handled = !e.Text.All(char.IsDigit);

    private void SetDirty(bool dirty)
    {
        _dirty = dirty;
        DirtyDot.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
        if (dirty) ShowFooter("Hay cambios sin guardar. El servicio usa la última configuración guardada.", warn: true);
    }

    // ───────────────────────── Acciones ─────────────────────────

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!TrySave(out _)) return;
        ShowFooter(_state == ServiceState.EnEjecucion
            ? "✓ Configuración guardada. El servicio la aplicará en unos segundos."
            : "✓ Configuración guardada.");
    }

    private async void RunNow_Click(object sender, RoutedEventArgs e)
    {
        if (_dirty && !TrySave(out _)) return;

        // Fuera del modo demo, los archivos los mueve siempre el servicio, con su cuenta: la app corre como
        // administrador y no mueve nada (así una carrera con enlaces nunca tiene permisos de administrador).
        if (!DemoMode.Enabled && _state != ServiceState.EnEjecucion)
        {
            if (_state == ServiceState.NoInstalado)
            {
                ShowError("Primero instala el servicio: es el que mueve los archivos.");
                return;
            }
            if (MessageBox.Show(this, "El servicio está detenido. ¿Iniciarlo y ejecutar un ciclo ahora?", "Ejecutar ahora",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            await RunBusy("Iniciando servicio…", async () => await Task.Run(ServiceManager.Start));
            if (_state != ServiceState.EnEjecucion) return;
        }

        if (!DemoMode.Enabled)
        {
            try
            {
                ServiceManager.AsegurarCarpetaDeDatos(ServiceManager.SidDelServicioInstalado());
                File.WriteAllText(AppPaths.RunNowFlag, DateTime.Now.ToString("O"));
                ShowFooter("Se pidió al servicio que ejecute un ciclo ahora. Mira la actividad a la derecha.");
            }
            catch (Exception ex)
            {
                ShowError("No se pudo avisar al servicio: " + ex.Message);
            }
            return;
        }

        var s = ReadValidated();
        if (s is null) return;
        await RunBusy("Moviendo archivos…", async () =>
        {
            var result = await Task.Run(() => FileMover.Run(s));
            if (DemoMode.Enabled) DemoMode.RecordRun(result, s);
            ShowFooter("Ejecución manual terminada: " + result, warn: result.Errors > 0);
        });
        _ = ScanAsync(silent: true);
    }

    private void Scan_Click(object sender, RoutedEventArgs e) => _ = ScanAsync(silent: false);

    private async Task ScanAsync(bool silent)
    {
        var s = ReadFromUi();
        if (!silent) { ScanButton.IsEnabled = false; ScanButton.Content = "Analizando…"; }
        try
        {
            var scans = await Task.Run(() => FileMover.Scan(s));
            VideosInfo.Text = "";
            ImagesInfo.Text = "";
            foreach (var scan in scans)
            {
                var text = !scan.Exists ? "⚠ la carpeta no existe"
                    : scan.Files == 0 ? "vacía"
                    : $"{scan.Files} archivos · {PathUtil.FormatBytes(scan.Bytes)}" +
                      (scan.CloudOnly > 0 ? $" · {scan.CloudOnly} aún solo en la nube" : " · todo descargado");
                if (scan.Label == "vídeos") VideosInfo.Text = text; else ImagesInfo.Text = text;
            }
        }
        catch (Exception ex)
        {
            if (!silent) ShowError("No se pudieron analizar las carpetas: " + ex.Message);
        }
        finally
        {
            ScanButton.IsEnabled = true;
            ScanButton.Content = "Analizar carpetas";
        }
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (!TrySave(out _)) return;

        string? account = null, password = null;
        if (UseAccountCheck.IsChecked == true)
        {
            account = AccountBox.Text.Trim();
            password = PasswordBox.Password;
            if (account.Length == 0 || password.Length == 0)
            {
                ShowError("Escribe el usuario y la contraseña, o desactiva «Usar otra cuenta con contraseña» para instalar con la cuenta propia del servicio.");
                return;
            }
        }

        await RunBusy("Instalando servicio…", async () =>
        {
            var resultado = await Task.Run(() =>
            {
                var r = ServiceManager.Install(account, password);
                ServiceManager.Start();
                return r;
            });
            PasswordBox.Clear();
            MostrarResultado(resultado, "Servicio instalado e iniciado. Se ejecutará automáticamente al arrancar Windows.");
        });
    }

    private async void Reinstall_Click(object sender, RoutedEventArgs e)
    {
        if (!TrySave(out _)) return;
        string? account = null, password = null;
        if (UseAccountCheck.IsChecked == true)
        {
            account = AccountBox.Text.Trim();
            password = PasswordBox.Password;
            if (account.Length == 0 || password.Length == 0)
            {
                ShowError("Escribe el usuario y la contraseña, o desactiva «Usar otra cuenta con contraseña» para usar la cuenta propia del servicio.");
                return;
            }
        }
        if (MessageBox.Show(this, "Se quita el servicio instalado y se vuelve a instalar con su propia cuenta " +
                "(NT SERVICE\\LiberadorOneDrive), que solo puede escribir en tus carpetas de origen y destino. " +
                "La configuración y los archivos ya movidos no se tocan. ¿Seguir?",
                "Reinstalar servicio", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        await RunBusy("Reinstalando servicio…", async () =>
        {
            var resultado = await Task.Run(() => ServiceManager.Reinstalar(account, password));
            PasswordBox.Clear();
            MostrarResultado(resultado, "Servicio reinstalado con su propia cuenta e iniciado.");
        });
    }

    private async void TestCredentials_Click(object sender, RoutedEventArgs e)
    {
        var account = AccountBox.Text.Trim();
        var password = PasswordBox.Password;
        if (account.Length == 0 || password.Length == 0)
        {
            SetCredentialsResult("Escribe usuario y contraseña.", ok: false);
            return;
        }

        TestCredentialsButton.IsEnabled = false;
        SetCredentialsResult("Comprobando…", ok: null);
        try
        {
            await Task.Run(() => ServiceManager.TestCredentials(account, password));
            SetCredentialsResult("✓ Contraseña correcta", ok: true);
        }
        catch (Exception ex)
        {
            SetCredentialsResult("✗ Contraseña no válida", ok: false);
            ShowError(ex.Message);
        }
        finally
        {
            TestCredentialsButton.IsEnabled = _isAdmin;
        }
    }

    private void Password_Changed(object sender, RoutedEventArgs e) => SetCredentialsResult("", ok: null);

    private void SetCredentialsResult(string text, bool? ok)
    {
        CredentialsResult.Text = text;
        CredentialsResult.Foreground = (Brush)FindResource(ok switch { true => "Accent", false => "Danger", _ => "Muted" });
        CredentialsResult.ToolTip = string.IsNullOrEmpty(text) ? null : text;
    }

    private async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "¿Desinstalar el servicio? Los archivos ya movidos no se tocan.",
                "Desinstalar servicio", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await RunBusy("Desinstalando servicio…", async () =>
        {
            await Task.Run(ServiceManager.Uninstall);
            ShowFooter("Servicio desinstalado.");
        });
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_dirty && !TrySave(out _)) return;
        await RunBusy("Iniciando servicio…", async () =>
        {
            await Task.Run(ServiceManager.Start);
            ShowFooter("✓ Servicio iniciado.");
        });
    }

    private async void Stop_Click(object sender, RoutedEventArgs e) =>
        await RunBusy("Deteniendo servicio…", async () =>
        {
            await Task.Run(ServiceManager.Stop);
            ShowFooter("Servicio detenido. No se moverán archivos hasta que lo vuelvas a iniciar.");
        });

    private void OpenLogs_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppPaths.LogDir);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.LogDir}\"") { UseShellExecute = true });
    }

    private async Task RunBusy(string message, Func<Task> action)
    {
        _busy = true;
        ShowFooter(message);
        UpdateButtons();
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            Log.Error(message.TrimEnd('…') + ": " + ex.Message);
            ShowError(ex.Message);
        }
        finally
        {
            _busy = false;
            RefreshStatus();
        }
    }

    // ───────────────────────── Estado ─────────────────────────

    private void RefreshStatus()
    {
        _state = ServiceManager.GetState();
        var (text, brush) = _state switch
        {
            ServiceState.EnEjecucion => ("Servicio en ejecución", (Brush)FindResource("Accent")),
            ServiceState.Detenido => ("Servicio detenido", (Brush)FindResource("Warn")),
            ServiceState.Iniciando => ("Iniciando…", (Brush)FindResource("Warn")),
            ServiceState.Deteniendo => ("Deteniendo…", (Brush)FindResource("Warn")),
            ServiceState.NoInstalado => ("Servicio no instalado", (Brush)FindResource("Muted")),
            _ => ("Estado desconocido", (Brush)FindResource("Danger")),
        };
        StatusPillText.Text = text;
        StatusDot.Fill = brush;

        var account = ServiceManager.GetAccount();
        AccountText.Text = _state == ServiceState.NoInstalado ? "—" : account ?? "—";

        var st = StatusStore.Load();
        LastRunText.Text = st.LastRunUtc is { } lr ? Relative(lr.ToLocalTime()) : "—";
        NextRunText.Text = _state == ServiceState.EnEjecucion && st.NextRunUtc is { } nr ? Relative(nr.ToLocalTime()) : "—";
        LastResultText.Text = st.LastRunUtc is null ? "—"
            : $"{st.LastMovedCount} archivos · {PathUtil.FormatBytes(st.LastMovedBytes)}" + (st.LastErrorCount > 0 ? $" · {st.LastErrorCount} errores" : "");
        LastResultText.ToolTip = st.LastMessage;
        TotalText.Text = st.TotalMovedCount > 0 ? $"{PathUtil.FormatBytes(st.TotalMovedBytes)} ({st.TotalMovedCount} archivos)" : "—";

        _necesitaReinstalar = _state != ServiceState.NoInstalado && ServiceManager.NecesitaReinstalar();
        InstallPanel.Visibility = _state == ServiceState.NoInstalado || _necesitaReinstalar ? Visibility.Visible : Visibility.Collapsed;
        ReinstallButton.Visibility = _necesitaReinstalar ? Visibility.Visible : Visibility.Collapsed;
        UpdateButtons();
        RefreshLog();
    }

    private void UpdateButtons()
    {
        var canControl = _isAdmin && !_busy;
        InstallButton.IsEnabled = canControl && _state == ServiceState.NoInstalado;
        ReinstallButton.IsEnabled = canControl && _necesitaReinstalar;
        TestCredentialsButton.IsEnabled = canControl;
        UninstallButton.IsEnabled = canControl && _state != ServiceState.NoInstalado;
        StartButton.IsEnabled = canControl && _state == ServiceState.Detenido;
        StopButton.IsEnabled = canControl && _state == ServiceState.EnEjecucion;
        SaveButton.IsEnabled = !_busy;
        RunNowButton.IsEnabled = !_busy;
    }

    private void RefreshLog()
    {
        var text = string.Join(Environment.NewLine, Log.Tail(300));
        if (text == _lastLogText) return;
        _lastLogText = text;
        LogBox.Text = text;
        LogBox.ScrollToEnd();
    }

    private static string Relative(DateTime local)
    {
        var diff = local - DateTime.Now;
        var abs = diff.Duration();
        string span = abs.TotalSeconds < 60 ? "unos segundos"
            : abs.TotalMinutes < 60 ? $"{(int)abs.TotalMinutes} min"
            : abs.TotalHours < 48 ? $"{(int)abs.TotalHours} h {abs.Minutes} min"
            : $"{(int)abs.TotalDays} días";
        var rel = diff.TotalSeconds >= 0 ? $"en {span}" : $"hace {span}";
        return $"{local:dd/MM HH:mm} ({rel})";
    }

    private void ShowFooter(string message, bool warn = false)
    {
        FooterText.Text = message;
        FooterText.Foreground = (Brush)FindResource(warn ? "Warn" : "Muted");
    }

    private void ShowError(string message)
    {
        ShowFooter(message, warn: true);
        MessageBox.Show(this, message, "Liberador OneDrive", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_dirty && MessageBox.Show(this, "Hay cambios sin guardar. ¿Salir de todas formas?", "Liberador OneDrive",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            return;
        }
        _timer.Stop();
        base.OnClosing(e);
    }

    // Barra de título oscura (Windows 10 20H1+ / Windows 11).
    private void UseDarkTitleBar()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var on = 1;
            DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int));
            var caption = 0x0014100E; // COLORREF (BGR) de #0E1014
            DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int));
        }
        catch
        {
            // Versiones antiguas de Windows: se ignora.
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
