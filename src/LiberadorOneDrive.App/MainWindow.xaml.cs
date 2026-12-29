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
    private bool _loading = true;
    private bool _dirty;
    private bool _busy;
    private bool _hayAnterior;
    private bool _carpetaAnteriorConfirmada;
    private EstadoDeLaTarea _estado = EstadoDeLaTarea.Desconocido;
    private string _lastLogText = "";

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => UseDarkTitleBar();

        // Instalación de la 1.0.0/1.1.0: se copia (sin borrar nada) la configuración y los totales a la carpeta del
        // usuario, para que la ventana muestre lo que ya tenías.
        var avisoDeCopia = CopiarConfiguracionAnterior(confirmado: false);
        LoadIntoUi(CargarConAviso());
        _loading = false;
        SetDirty(false);
        UpdatePreview();

        if (DemoMode.Enabled)
        {
            Title += " · Modo demo";
            ShowFooter("Modo demostración: archivos de ejemplo y tarea simulada. No se toca nada real.");
        }
        else if (_errorDeLectura is not null)
            ShowFooter(AvisoDeLecturaFallida(), warn: true);
        else if (avisoDeCopia is not null)
            ShowFooter(avisoDeCopia, warn: true);
        else
            ShowFooter("Configuración cargada desde " + AppPaths.SettingsFile);

        _timer.Tick += (_, _) => RefreshStatus();
        _timer.Start();
        RefreshStatus();
        IniciarSiEstabaDetenida();
        _ = ScanAsync(silent: true);
        Loaded += async (_, _) =>
        {
            ConfirmarCarpetaAnterior();
            await Task.Run(ReintentarPermisosDelServicioAnterior);
            await BuscarVersionNuevaAsync();
        };
    }

    /// <summary>
    /// Si la carpeta de la instalación anterior no es de SYSTEM ni de Administradores (la 1.0.0 dejaba que la creara
    /// cualquiera), se muestran las rutas y se pide confirmación antes de leerla.
    /// </summary>
    private void ConfirmarCarpetaAnterior()
    {
        if (DemoMode.Enabled || _carpetaAnteriorConfirmada) return;
        string? carpetas;
        try
        {
            if (MigracionDeDatos.Copiar(AppPaths.CarpetaDatosAnterior, AppPaths.DataDir) != ResultadoDeCopia.RequiereConfirmacion) return;
            carpetas = MigracionDeDatos.ResumenDeCarpetas(AppPaths.CarpetaDatosAnterior);
        }
        catch (Exception ex)
        {
            Log.Warn("No se pudo revisar la carpeta de la instalación anterior: " + ex.Message);
            return;
        }
        if (MessageBox.Show(this,
                $"La carpeta de la instalación anterior no pertenece al sistema ni a los administradores:\n\n{AppPaths.CarpetaDatosAnterior}\n\n" +
                (carpetas is null ? "No se pudo leer su configuración.\n\n" : "Su configuración usa estas carpetas:\n" + carpetas + "\n\n") +
                $"¿Copiar su configuración y sus totales a {AppPaths.DataDir}? Solo se copia la configuración si es válida. " +
                "Si no la reconocés, elegí No.", "Carpeta anterior", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _carpetaAnteriorConfirmada = true;
        ShowFooter(CopiarConfiguracionAnterior(confirmado: true) ?? "Se copió lo de la instalación anterior.", warn: true);
        LoadIntoUi(CargarConAviso());
        SetDirty(false);
    }

    /// <summary>Copia la configuración anterior si hace falta. Devuelve un aviso si hay algo que decirle a la persona.</summary>
    private static string? CopiarConfiguracionAnterior(bool confirmado)
    {
        if (DemoMode.Enabled) return null;
        try
        {
            return MigracionDeDatos.Copiar(AppPaths.CarpetaDatosAnterior, AppPaths.DataDir, confirmado) switch
            {
                ResultadoDeCopia.Copiada => "Se copió la configuración de la versión anterior. Revisá que las carpetas sean las tuyas.",
                ResultadoDeCopia.RequiereConfirmacion => "La carpeta de la instalación anterior no es de confianza: falta tu confirmación para copiarla.",
                ResultadoDeCopia.ConfiguracionInvalida => "La configuración de la versión anterior no es válida y no se copió: elegí las carpetas y guardá.",
                _ => null,
            };
        }
        catch (Exception ex)
        {
            Log.Warn("No se pudo copiar la configuración anterior: " + ex.Message);
            return "No se pudo copiar la configuración de la versión anterior: " + ex.Message;
        }
    }

    /// <summary>Si una migración anterior dejó permisos del servicio sin quitar y el servicio ya no está, los quita (sin elevar).</summary>
    private static void ReintentarPermisosDelServicioAnterior()
    {
        try
        {
            if (DemoMode.Enabled || ServicioAnterior.PermisosPendientesDeQuitar().Count == 0 || ServicioAnterior.HayServicioActivo()) return;
            ServicioAnterior.QuitarPermisosPendientes();
        }
        catch (Exception ex)
        {
            Log.Warn("No se pudieron reintentar los permisos pendientes: " + ex.Message);
        }
    }

    /// <summary>Si la tarea es de esta copia y no está corriendo (por ejemplo, después de actualizar), la inicia.</summary>
    private void IniciarSiEstabaDetenida()
    {
        // Con el servicio anterior activo no se inicia: moverían los dos a la vez.
        if (_estado != EstadoDeLaTarea.Detenida || DemoMode.Enabled || ServicioAnterior.HayServicioActivo()) return;
        _ = Task.Run(() =>
        {
            try { GestorDeLaTarea.Iniciar(); }
            catch (Exception ex) { Log.Warn("No se pudo iniciar la tarea: " + ex.Message); }
        });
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

    /// <summary>Si hay un error de lectura de la configuración existente, la ventana muestra valores por defecto: guardar los sobrescribiría.</summary>
    private string? _errorDeLectura;

    private Settings CargarConAviso()
    {
        var (configuracion, error) = SettingsStore.Leer();
        _errorDeLectura = error;
        return configuracion ?? new Settings();
    }

    private string AvisoDeLecturaFallida() =>
        $"No se pudo leer la configuración guardada ({_errorDeLectura}). Se muestran valores por defecto: si guardas, la configuración guardada se sobrescribe.";

    private bool TrySave(out Settings? saved)
    {
        saved = ReadValidated();
        if (saved is null) return false;
        if (_errorDeLectura is not null)
        {
            if (MessageBox.Show(this, AvisoDeLecturaFallida() + "\n\n¿Sobrescribirla con lo que ves en pantalla?",
                    "Configuración ilegible", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                saved = null;
                return false;
            }
            _errorDeLectura = null;
        }
        try
        {
            SettingsStore.Save(saved);
            Log.Info("Configuración guardada.");
            SetDirty(false);
            RequestDownloads(saved);
            return true;
        }
        catch (Exception ex)
        {
            ShowError("No se pudo guardar la configuración: " + ex.Message);
        }
        saved = null;
        return false;
    }

    /// <summary>
    /// Pide a OneDrive (desde tu sesión) que descargue lo que está "solo en línea" en las carpetas de origen.
    /// La tarea lo repite en cada ciclo para los archivos nuevos.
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
        if (dirty) ShowFooter("Hay cambios sin guardar. La tarea usa la última configuración guardada.", warn: true);
    }

    // ───────────────────────── Acciones ─────────────────────────

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!TrySave(out _)) return;
        ShowFooter(_hayAnterior
            ? "✓ Configuración guardada. El servicio anterior sigue con la vieja hasta que lo migres a la tarea."
            : _estado == EstadoDeLaTarea.Corriendo
                ? "✓ Configuración guardada. La tarea la aplicará en unos segundos."
                : "✓ Configuración guardada.");
    }

    private async void RunNow_Click(object sender, RoutedEventArgs e)
    {
        if (_dirty && !TrySave(out _)) return;

        if (!DemoMode.Enabled)
        {
            if (_estado is EstadoDeLaTarea.NoInstalada or EstadoDeLaTarea.OtraCopia or EstadoDeLaTarea.Desconocido)
            {
                ShowError("Primero instalá la tarea en esta copia de la app: es la que mueve los archivos.");
                return;
            }
            if (ServicioAnterior.HayServicioActivo())
            {
                ShowError("El servicio anterior sigue activo: primero migrá a la tarea (botón «Migrar a la tarea»), para que no muevan los dos a la vez.");
                return;
            }
            // Los archivos los mueve la tarea (así nunca se mueve lo mismo desde dos procesos).
            await RunBusy("Pidiendo un ciclo a la tarea…", async () =>
            {
                if (_estado == EstadoDeLaTarea.Detenida)
                {
                    await Task.Run(GestorDeLaTarea.Iniciar);
                    // La tarea ignora un pedido anterior a su arranque: se espera a que haya arrancado.
                    for (var i = 0; i < 20 && GestorDeLaTarea.Estado() != EstadoDeLaTarea.Corriendo; i++) await Task.Delay(500);
                    await Task.Delay(3000);
                }
                Directory.CreateDirectory(AppPaths.DataDir);
                File.WriteAllText(AppPaths.RunNowFlag, DateTime.Now.ToString("O"));
                ShowFooter("Se pidió a la tarea que ejecute un ciclo ahora. Mirá la actividad a la derecha.");
            });
            return;
        }

        var s = ReadValidated();
        if (s is null) return;
        await RunBusy("Moviendo archivos…", async () =>
        {
            var result = await Task.Run(() => FileMover.Run(s));
            DemoMode.RecordRun(result, s);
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
        if (!DemoMode.Enabled && TareaProgramada.MotivoParaNoInstalar() is { } motivo)
        {
            ShowError(motivo);
            return;
        }
        if (!TrySave(out _)) return;

        var anterior = !DemoMode.Enabled && ServicioAnterior.Hay();
        if (anterior && MessageBox.Show(this,
                "Hay una instalación anterior (servicio de Windows de la 1.0.0 o 1.1.0). Se va a reemplazar por la tarea:\n\n" +
                "• Se conservan tu configuración y tus totales.\n" +
                "• Se detiene y se quita el servicio, la regla de permisos que puso en tus carpetas, su clave del registro y su copia en " +
                "Archivos de programa.\n• No se borra C:\\ProgramData\\LiberadorOneDrive: la podés borrar a mano.\n\nWindows va a pedir permiso de administrador para quitar el servicio. ¿Seguir?",
                "Migrar a la tarea programada", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        await RunBusy("Instalando tarea…", async () =>
        {
            string? aviso = null;
            if (anterior)
            {
                // Primero se quita el servicio y recién después se instala la tarea: no tienen que mover los dos a la vez.
                // Orden: se guarda la lista de permisos, el guion elevado quita servicio, copia y clave, y solo si salió bien los
                // permisos se quitan sin elevar. Si se cancela el aviso de Windows no se cambia ningún permiso.
                var (codigo, permisosSinQuitar) = await Task.Run(() => ServicioAnterior.Limpiar(
                    ServicioAnterior.Quitar, ServicioAnterior.HayServicioActivo, Microsoft.Win32.Registry.LocalMachine, AppPaths.ClaveRegistroAnterior));
                var restos = ServicioAnterior.Restos();
                Log.Info($"Migración: el guion terminó con código {codigo}. Queda: {(restos.Count == 0 ? "nada" : string.Join("; ", restos))}.");
                switch (codigo)
                {
                    case ServicioAnterior.SinPermiso:
                        throw new InvalidOperationException("No se aceptó el permiso de administrador: el servicio anterior sigue como estaba y no se instaló la tarea.");
                    case ServicioAnterior.NoSeQuito:
                        throw new InvalidOperationException("No se pudo detener ni quitar el servicio anterior: sigue como estaba y no se instaló la tarea. " +
                            "Podés quitarlo a mano en «Terminal (Administrador)» con: sc.exe stop LiberadorOneDrive y sc.exe delete LiberadorOneDrive.");
                    case ServicioAnterior.ReiniciadoSinQuitar:
                        throw new InvalidOperationException("No se pudo quitar el servicio anterior; se volvió a iniciar y sigue moviendo archivos. No se instaló la tarea. Mirá la actividad.");
                    case ServicioAnterior.DetenidoSinQuitar:
                        throw new InvalidOperationException("No se pudo quitar el servicio anterior y quedó detenido: no se mueven archivos. No se instaló la tarea. " +
                            "Reiniciá el servicio (sc.exe start LiberadorOneDrive) o quitalo a mano.");
                    case ServicioAnterior.Listo or ServicioAnterior.QuedaAlgo:
                        break;
                    default:
                        throw new InvalidOperationException($"El guion de migración terminó con un código inesperado ({codigo}): no se instaló la tarea.");
                }
                // No se confía solo en el código: el servicio tiene que haber desaparecido (o estar marcado para borrarse).
                if (ServicioAnterior.HayServicioActivo())
                    throw new InvalidOperationException("El servicio anterior sigue activo: no se instaló la tarea para que no muevan los dos a la vez.");
                // Con el servicio ya detenido se vuelven a copiar los totales (sin pisar los de una tarea que ya corrió).
                if (_carpetaAnteriorConfirmada || MigracionDeDatos.DuenoDeConfianza(AppPaths.CarpetaDatosAnterior))
                    MigracionDeDatos.CopiarTotales(AppPaths.CarpetaDatosAnterior, AppPaths.DataDir);
                if (codigo == ServicioAnterior.QuedaAlgo)
                    aviso = "El servicio anterior se quitó, pero quedó algo sin borrar (se puede reintentar con «Migrar a la tarea»): " + string.Join("; ", restos) + ".";
                else if (permisosSinQuitar.Count > 0)
                    aviso = $"El servicio anterior se quitó, pero no se pudo quitar su permiso en {permisosSinQuitar.Count} carpeta(s); se reintenta al abrir la app (sin permisos de administrador). Mirá la actividad.";
            }
            await Task.Run(() =>
            {
                GestorDeLaTarea.Instalar();
                GestorDeLaTarea.Iniciar();
            });
            ShowFooter(aviso is null
                ? "✓ Tarea instalada e iniciada. Arranca sola cuando iniciás sesión."
                : "Tarea instalada e iniciada. " + aviso, warn: aviso is not null);
        });
    }

    private async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "¿Desinstalar la tarea? Los archivos ya movidos y tu configuración no se tocan.",
                "Desinstalar tarea", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await RunBusy("Desinstalando tarea…", async () =>
        {
            await Task.Run(GestorDeLaTarea.Quitar);
            ShowFooter("Tarea desinstalada. No se moverán archivos hasta que la vuelvas a instalar.");
        });
    }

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
        _estado = GestorDeLaTarea.Estado();
        _hayAnterior = !DemoMode.Enabled && ServicioAnterior.Hay();
        var (text, brush) = _estado switch
        {
            EstadoDeLaTarea.Corriendo => ("Tarea en ejecución", (Brush)FindResource("Accent")),
            EstadoDeLaTarea.Detenida => ("Tarea instalada, detenida", (Brush)FindResource("Warn")),
            EstadoDeLaTarea.OtraCopia => ("Tarea de otra copia de la app", (Brush)FindResource("Warn")),
            EstadoDeLaTarea.NoInstalada when _hayAnterior => ("Servicio anterior: falta migrar", (Brush)FindResource("Warn")),
            EstadoDeLaTarea.NoInstalada => ("Tarea no instalada", (Brush)FindResource("Muted")),
            _ => ("Estado desconocido", (Brush)FindResource("Danger")),
        };
        StatusPillText.Text = text;
        StatusDot.Fill = brush;

        AccountText.Text = _estado == EstadoDeLaTarea.NoInstalada ? "—"
            : DemoMode.Enabled ? @"PC-DEMO\usuario" : $"{Environment.UserDomainName}\\{Environment.UserName}";

        var st = StatusStore.Load();
        LastRunText.Text = st.LastRunUtc is { } lr ? Relative(lr.ToLocalTime()) : "—";
        NextRunText.Text = _estado == EstadoDeLaTarea.Corriendo && st.NextRunUtc is { } nr ? Relative(nr.ToLocalTime()) : "—";
        LastResultText.Text = st.LastRunUtc is null ? "—"
            : $"{st.LastMovedCount} archivos · {PathUtil.FormatBytes(st.LastMovedBytes)}" + (st.LastErrorCount > 0 ? $" · {st.LastErrorCount} errores" : "");
        LastResultText.ToolTip = st.LastMessage;
        TotalText.Text = st.TotalMovedCount > 0 ? $"{PathUtil.FormatBytes(st.TotalMovedBytes)} ({st.TotalMovedCount} archivos)" : "—";

        // Los errores de permisos se ven acá, sin abrir el registro.
        AvisoDeErrores.Visibility = st.LastErrorCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        AvisoDeErrores.Text = st.LastMessage?.StartsWith("No se pudo leer la configuración") == true
            ? "⚠ " + st.LastMessage
            : st.UltimosSinPermiso > 0
            ? $"⚠ El último ciclo no pudo mover {st.UltimosSinPermiso} archivo(s) por falta de permisos. Los nombres están en la actividad."
            : $"⚠ El último ciclo tuvo {st.LastErrorCount} error(es). Los detalles están en la actividad.";

        var hayQueInstalar = _estado is EstadoDeLaTarea.NoInstalada or EstadoDeLaTarea.OtraCopia || _hayAnterior;
        InstallPanel.Visibility = hayQueInstalar ? Visibility.Visible : Visibility.Collapsed;
        InstallText.Text = _hayAnterior
            ? "Hay una instalación anterior (servicio de Windows). «Migrar» la reemplaza por la tarea: conserva tu configuración y tus totales, y quita el servicio. Windows pide permiso de administrador una sola vez."
            : _estado == EstadoDeLaTarea.OtraCopia
                ? "La tarea apunta a otra copia de la app (otra carpeta). «Reinstalar aquí» la cambia a esta."
                : "Se instala como tarea programada de Windows: corre con tu usuario, sin contraseña y sin permisos de administrador, y arranca cuando iniciás sesión.";
        InstallButton.Content = _hayAnterior ? "Migrar a la tarea" : _estado == EstadoDeLaTarea.OtraCopia ? "Reinstalar aquí" : "Instalar tarea";
        UpdateButtons();
        RefreshLog();
    }

    private void UpdateButtons()
    {
        InstallButton.IsEnabled = !_busy && (_estado is EstadoDeLaTarea.NoInstalada or EstadoDeLaTarea.OtraCopia || _hayAnterior);
        UninstallButton.IsEnabled = !_busy && _estado != EstadoDeLaTarea.NoInstalada;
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
