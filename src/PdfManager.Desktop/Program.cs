using PdfManager.Core;

namespace PdfManager.Desktop;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        try
        {
            var workspace = ScanWorkspace.FromArguments(args);
            var startInTray = args.Any(argument => string.Equals(argument, "--tray", StringComparison.OrdinalIgnoreCase));
            Application.Run(new DesktopApplicationContext(workspace, startInTray));
        }
        catch (Exception exception)
        {
            MessageBox.Show(exception.Message, "PDF Manager", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
