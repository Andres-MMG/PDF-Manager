using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PdfManager.Core;

namespace PdfManager.Service;

public sealed class ScanWorker(ScanWorkspace workspace, ILogger<ScanWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            RecoverPublications();
            RefreshCatalog();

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

    private void RecoverPublications()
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

    private void RefreshCatalog()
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
