using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PdfManager.Core;
using PdfManager.Service;
using System.Runtime.Versioning;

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
builder.Services.AddSingleton(_ => ScanWorkspace.FromArguments(args));
builder.Services.AddHostedService<ScanWorker>();

await builder.Build().RunAsync();
return 0;

static Task<int> ScanOnceAsync(string[] args)
{
    try
    {
        var workspace = ScanWorkspace.FromArguments(args);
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
