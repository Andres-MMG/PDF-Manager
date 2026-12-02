using System.Globalization;
using PdfManager.Core;

namespace PdfManager.Desktop;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("es-CL");
        ApplicationConfiguration.Initialize();

        try
        {
            var settings = ScannerFolderSettings.FromArguments(args);
            var startInTray = args.Any(argument => string.Equals(argument, "--tray", StringComparison.OrdinalIgnoreCase));
            Application.Run(new DesktopApplicationContext(settings, startInTray));
        }
        catch (Exception exception)
        {
            MessageBox.Show($"No se pudo iniciar PDF Manager. Compruebe que la carpeta de escaneos esté configurada y que tenga permiso para abrirla.\n\nCódigo de error: 0x{exception.HResult:X8}.",
                "PDF Manager", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
