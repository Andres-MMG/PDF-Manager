using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PdfManager.Core;

namespace PdfManager.Service;

public sealed class ScanWorker(ScannerFolderSettings settings, ILogger<ScanWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var workspace = settings.Read(forMonitoring: true);
                RecoverPublications(workspace);
                RefreshCatalog(workspace);
            }
            catch (Exception) { logger.LogError("No se pudo leer la configuración del escáner. Se volverá a intentar."); }

            try
            {
                await Task.Delay(PollInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    private void RecoverPublications(ScanWorkspace workspace)
    {
        try
        {
            workspace.EnsureDirectories();
            Publication.Recover(workspace);
        }
        catch (Exception) // Do not log exceptions: they can contain document names.
        {
            logger.LogError("PDF publication recovery failed; it will be retried.");
        }
    }

    private void RefreshCatalog(ScanWorkspace workspace)
    {
        try
        {
            workspace.EnsureDirectories();
            new ScanCatalog(workspace).Refresh();
        }
        catch (Exception) // Do not log exceptions: they can contain document names.
        {
            logger.LogError("PDF scan discovery failed; it will be retried.");
        }
    }
}
