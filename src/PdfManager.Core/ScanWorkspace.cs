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
            throw new ArgumentException("Indique la ruta completa de la carpeta de escaneo.");
        Inbox = Path.TrimEndingDirectorySeparator(Path.GetFullPath(inbox));
        if (Inbox.Equals(Path.GetPathRoot(Inbox), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Elija una carpeta dedicada al escáner, no la raíz de una unidad.");
    }

    public static ScanWorkspace FromArguments(string[] args) => ScannerFolderSettings.FromArguments(args).Read();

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
