using System.Text.Json;

namespace PdfManager.Core;

public sealed record ScanFile(string Name, long Length, long CreatedTicks, long ModifiedTicks, string Sha256, int PageCount)
{
    // SQLite exposes INTEGER columns as Int64. Dapper converts them when setting properties.
    private ScanFile() : this("", 0, 0, 0, "", 0) { }
}
public sealed record ScanPair(ScanFile Front, ScanFile Back, bool NeedsConfirmation);
public readonly record struct PageRef(bool IsBack, int Number);

public sealed class ScanWorkspace
{
    public string Inbox { get; }
    public string State => Path.Combine(Inbox, ".pdfmanager");
    public string Output => Path.Combine(Inbox, "Finalizados");
    public string Processed => Path.Combine(Inbox, "Procesados");

    public ScanWorkspace(string inbox)
    {
        if (string.IsNullOrWhiteSpace(inbox) || !Path.IsPathFullyQualified(inbox))
            throw new ArgumentException("The scan inbox must be an absolute path.");
        Inbox = Path.TrimEndingDirectorySeparator(Path.GetFullPath(inbox));
        if (Inbox.Equals(Path.GetPathRoot(Inbox), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose a dedicated scan folder instead of a drive root.");
    }

    public static ScanWorkspace FromArguments(string[] args)
    {
        int index = Array.FindIndex(args, arg => arg.Equals("--inbox", StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            if (index + 1 >= args.Length) throw new ArgumentException("Missing folder after --inbox.");
            return new ScanWorkspace(args[index + 1]);
        }

        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "PdfManager", "settings.json");
        if (!File.Exists(path)) throw new IOException("Install PDF Manager or specify --inbox followed by the scanner folder.");
        using var settings = JsonDocument.Parse(File.ReadAllText(path));
        return new ScanWorkspace(settings.RootElement.GetProperty("Inbox").GetString() ?? "");
    }

    public void EnsureDirectories()
    {
        foreach (var path in new[] { Inbox, State, Output, Processed })
        {
            for (DirectoryInfo? item = new(path); item != null; item = item.Parent)
                if (item.Exists && item.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("The scan workspace must use regular directories.");
            Directory.CreateDirectory(path);
        }
    }
}
