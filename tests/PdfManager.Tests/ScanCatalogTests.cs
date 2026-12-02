using PdfManager.Core;
using UglyToad.PdfPig.Writer;

namespace PdfManager.Tests;

public sealed class ScanCatalogTests
{
    [Fact]
    public void RestartDiscoversExistingCompleteScansAndIgnoresOutputAndUnfinishedFiles()
    {
        using var folder = new TestFolder();
        var workspace = new ScanWorkspace(folder.Path);
        workspace.EnsureDirectories();
        var builder = new PdfDocumentBuilder();
        builder.AddPage(100, 150);
        byte[] pdf = builder.Build();
        Write(workspace.Inbox, "Case.pdf", pdf);
        Write(workspace.Output, "Export.pdf", pdf);
        Write(workspace.Processed, "Back.pdf", pdf);
        Write(workspace.Inbox, "Broken.pdf", "%PDF-1.7 incomplete"u8.ToArray());
        var locked = Write(workspace.Inbox, "Writing.pdf", pdf);
        var catalog = new ScanCatalog(workspace);
        using (File.Open(locked, FileMode.Open, FileAccess.Write, FileShare.Read))
        {
            catalog.Refresh();
            var scan = Assert.Single(new ScanCatalog(workspace).List());
            Assert.Equal("Case.pdf", scan.Name);
            Assert.Equal(1, scan.PageCount);
            Assert.Equal(64, scan.Sha256.Length);
        }
        catalog.Refresh();
        Assert.Equal(2, catalog.List().Count);
        File.Move(locked, Path.Combine(workspace.Processed, "Writing.pdf"));
        Assert.Single(catalog.List());
        catalog.Refresh();
        Assert.Single(catalog.List());
    }

    [Fact]
    public void SuggestionsUseSizeAndFlagTimingConflictsAndAmbiguousNames()
    {
        static ScanFile Scan(string name, long size, long arrival) => new(name, size, arrival, arrival, name, 1);
        var main = Scan("Patient-123.pdf", 2400, 1);
        var back = Scan("Patient-123 (1).pdf", 1000, 2);
        var second = Scan("Patient-987.pdf", 1500, 3);
        Assert.Equal(new ScanPair(main, back, false), Assert.Single(ScanCatalog.SuggestPairs([back, second, main])));
        Assert.True(Assert.Single(ScanCatalog.SuggestPairs([back, main with { CreatedTicks = 3 }])).NeedsConfirmation);
        Assert.True(Assert.Single(ScanCatalog.SuggestPairs([back, main with { Length = 1000 }])).NeedsConfirmation);
        Assert.Empty(ScanCatalog.SuggestPairs([main, back, Scan("Patient-123 (2).pdf", 800, 3)]));
        Assert.Empty(ScanCatalog.SuggestPairs([main, second]));
    }

    private static string Write(string directory, string name, byte[] data)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllBytes(path, data);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-1));
        return path;
    }
}

internal sealed class TestFolder : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("pdfmanager-tests-");
    public string Path => directory.FullName;
    public void Dispose() => directory.Delete(recursive: true);
}
