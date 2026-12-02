using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PdfManager.Core;
using PdfManager.Service;
using System.Runtime.Versioning;

if (args.Length > 0 && args[0].Equals("--set-machine-inbox", StringComparison.OrdinalIgnoreCase))
{
    if (args.Length != 3 || !OperatingSystem.IsWindows()) return 1;
    try
    {
        ScannerFolderSettings.SetMachineInbox(args[1], args[2]);
        return 0;
    }
    catch { return 1; }
}

if (args.Any(argument => argument.Equals("--once", StringComparison.OrdinalIgnoreCase)))
{
    return await ScanOnceAsync(args);
}

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders();

if (Environment.UserInteractive)
{
    builder.Logging.AddSimpleConsole(options => options.SingleLine = true);
}
else if (OperatingSystem.IsWindows())
{
    AddWindowsEventLog(builder.Logging);
}

builder.Services.AddWindowsService(options => options.ServiceName = "PdfManager");
builder.Services.AddSingleton(_ => ScannerFolderSettings.FromArguments(args, windowsService:
    OperatingSystem.IsWindows() && Microsoft.Extensions.Hosting.WindowsServices.WindowsServiceHelpers.IsWindowsService()));
builder.Services.AddHostedService<ScanWorker>();

await builder.Build().RunAsync();
return 0;

static Task<int> ScanOnceAsync(string[] args)
{
    try
    {
        var workspace = ScannerFolderSettings.FromArguments(args).Read(forMonitoring: true);
        workspace.EnsureDirectories();

        var failed = false;
        try
        {
            Publication.Recover(workspace);
        }
        catch
        {
            failed = true;
        }

        try
        {
            new ScanCatalog(workspace).Refresh();
        }
        catch
        {
            failed = true;
        }

        return Task.FromResult(failed ? 1 : 0);
    }
    catch
    {
        // Console output deliberately omits inbox and document names.
        Console.Error.WriteLine("PDF Manager scan run failed.");
        return Task.FromResult(1);
    }
}

[SupportedOSPlatform("windows")]
#pragma warning disable CA1416 // The caller guards this method with OperatingSystem.IsWindows().
static void AddWindowsEventLog(ILoggingBuilder logging) =>
    logging.AddEventLog(options => options.SourceName = "PdfManager Service");
#pragma warning restore CA1416
