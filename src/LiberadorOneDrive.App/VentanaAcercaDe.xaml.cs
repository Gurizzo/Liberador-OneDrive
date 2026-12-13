using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Navigation;

namespace LiberadorOneDrive.App;

/// <summary>Acerca de: nombre, versión (tomada del ensamblado), autor, enlaces y créditos de terceros.</summary>
public partial class VentanaAcercaDe : Window
{
    /// <summary>Versión de la app instalada, la que se compiló en el ensamblado (no escrita a mano).</summary>
    public static Version VersionInstalada { get; } = typeof(VentanaAcercaDe).Assembly.GetName().Version ?? new Version(0, 0, 0, 0);

    public VentanaAcercaDe()
    {
        InitializeComponent();
        TextoVersion.Text = $"Versión {VersionInstalada.ToString(3)}" + (DemoMode.Enabled ? " · modo demo" : "");
        SourceInitialized += (_, _) => UsarBarraDeTituloOscura();
    }

    private void Enlace_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        Navegador.AbrirEnlace(e.Uri.AbsoluteUri);
        e.Handled = true;
    }

    private void Cerrar_Click(object sender, RoutedEventArgs e) => Close();

    // Barra de título oscura, igual que la ventana principal.
    private void UsarBarraDeTituloOscura()
    {
        try
        {
            var ventana = new WindowInteropHelper(this).Handle;
            var activado = 1;
            DwmSetWindowAttribute(ventana, 20, ref activado, sizeof(int));
            var colorTitulo = 0x0014100E; // COLORREF (BGR) de #0E1014
            DwmSetWindowAttribute(ventana, 35, ref colorTitulo, sizeof(int));
        }
        catch
        {
            // Versiones antiguas de Windows: se ignora.
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}
