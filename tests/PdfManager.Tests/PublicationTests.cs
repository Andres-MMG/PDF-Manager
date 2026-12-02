using System.Security.Cryptography;
using PdfManager.Core;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace PdfManager.Tests;

public sealed class PublicationTests
{
    [Fact]
    public void DifferentOrderCannotPublishAgainWhileTheSameSourcesAwaitArchival()
    {
        var workspace = NewWorkspace();
        var front = Snapshot(WritePdf(workspace.Inbox, "front.pdf", "front"));
        var back = Snapshot(WritePdf(workspace.Inbox, "back.pdf", "back"));
        PageRef[] order = [new(false, 1), new(true, 1)];
        var job = Directory.CreateDirectory(Path.Combine(workspace.Processed, TransactionId(front, back, order)));
        var conflict = Path.Combine(job.FullName, front.Name);
        File.WriteAllText(conflict, "Occupied by a different file.");
        Assert.Throws<IOException>(() => Publication.Finish(workspace, front, back, order));
        Assert.Single(Directory.GetFiles(workspace.Output, "*.pdf"));
        Assert.Throws<IOException>(() => Publication.Finish(workspace, front, back, [.. order.Reverse()]));
        Assert.Single(Directory.GetFiles(workspace.Output, "*.pdf"));
        File.Delete(conflict);
        Publication.Recover(workspace);
        Assert.Empty(Directory.GetFiles(workspace.Inbox, "*.pdf"));
    }

    [Fact]
    public void Finish_ValidPageOrder_PublishesPdfAndArchivesExactInputs()
    {
        var workspace = NewWorkspace();
        var frontPath = WritePdf(workspace.Inbox, "front.pdf", "front one", "front two");
        var backPath = WritePdf(workspace.Inbox, "back.pdf", "back one");
        var front = Snapshot(frontPath);
        var back = Snapshot(backPath);

        string output = Publication.Finish(workspace, front, back,
        [new PageRef(false, 2), new PageRef(true, 1), new PageRef(false, 1)]);

        Assert.True(File.Exists(output));
        Assert.False(File.Exists(frontPath));
        Assert.False(File.Exists(backPath));
        Assert.Equal(["front two", "back one", "front one"], ReadPages(output));
        Assert.Equal(front.Sha256, Hash(Directory.EnumerateFiles(workspace.Processed, front.Name, SearchOption.AllDirectories).Single()));
        Assert.Equal(back.Sha256, Hash(Directory.EnumerateFiles(workspace.Processed, back.Name, SearchOption.AllDirectories).Single()));
    }

    [Fact]
    public void Finish_ReplacedSource_RejectsBeforePublicationAndLeavesInboxUntouched()
    {
        var workspace = NewWorkspace();
        var frontPath = WritePdf(workspace.Inbox, "front.pdf", "original");
        var backPath = WritePdf(workspace.Inbox, "back.pdf", "back");
        var front = Snapshot(frontPath);
        var back = Snapshot(backPath);
        WritePdf(workspace.Inbox, "front.pdf", "replacement");

        Assert.Throws<IOException>(() => Publication.Finish(workspace, front, back,
            [new PageRef(false, 1), new PageRef(true, 1)]));

        Assert.True(File.Exists(frontPath));
        Assert.True(File.Exists(backPath));
        Assert.Empty(Directory.EnumerateFiles(workspace.Output));
    }

    [Fact]
    public void Finish_ForeignOutput_UsesUniqueNameWithoutClobberingOrArchiving()
    {
        var workspace = NewWorkspace();
        var frontPath = WritePdf(workspace.Inbox, "front.pdf", "front");
        var backPath = WritePdf(workspace.Inbox, "back.pdf", "back");
        var front = Snapshot(frontPath);
        var back = Snapshot(backPath);
        PageRef[] pages = [new PageRef(false, 1), new PageRef(true, 1)];
        const string expectedOutput = "front-back.pdf";
        File.WriteAllText(Path.Combine(workspace.Output, expectedOutput), "foreign");

        string output = Publication.Finish(workspace, front, back, pages);

        Assert.Equal("foreign", File.ReadAllText(Path.Combine(workspace.Output, expectedOutput)));
        Assert.Equal(Path.Combine(workspace.Output, $"front-back-{TransactionId(front, back, pages)[..12]}.pdf"), output);
        Assert.True(File.Exists(output));
        Assert.False(File.Exists(frontPath));
        Assert.False(File.Exists(backPath));
    }

    [Fact]
    public void Finish_LegacyFallbackCollision_RefusesToOverwrite()
    {
        var workspace = NewWorkspace();
        var frontPath = WritePdf(workspace.Inbox, "front.pdf", "front");
        var backPath = WritePdf(workspace.Inbox, "back.pdf", "back");
        var front = Snapshot(frontPath);
        var back = Snapshot(backPath);
        PageRef[] pages = [new PageRef(false, 1), new PageRef(true, 1)];
        File.WriteAllText(Path.Combine(workspace.Output, "front-back.pdf"), "foreign default");
        File.WriteAllText(Path.Combine(workspace.Output, $"front-back-{TransactionId(front, back, pages)[..12]}.pdf"), "foreign fallback");

        Assert.Throws<IOException>(() => Publication.Finish(workspace, front, back, pages));

        Assert.True(File.Exists(frontPath));
        Assert.True(File.Exists(backPath));
        Assert.Empty(Directory.EnumerateFiles(workspace.State, "publication-*.json"));
    }

    [Fact]
    public void Finish_AcceptedOutputBaseName_PublishesThatName()
    {
        var workspace = NewWorkspace();
        var front = Snapshot(WritePdf(workspace.Inbox, "front.pdf", "front"));
        var back = Snapshot(WritePdf(workspace.Inbox, "back.pdf", "back"));

        string output = Publication.Finish(workspace, front, back,
            [new PageRef(false, 1), new PageRef(true, 1)], "Ada Lovelace");

        Assert.Equal(Path.Combine(workspace.Output, "Ada Lovelace.pdf"), output);
        Assert.True(File.Exists(output));
    }

    [Fact]
    public void Finish_DuplicateOutputBaseName_UsesPredictableSuffix()
    {
        var workspace = NewWorkspace();
        var firstFront = Snapshot(WritePdf(workspace.Inbox, "front.pdf", "first front"));
        var firstBack = Snapshot(WritePdf(workspace.Inbox, "back.pdf", "first back"));
        string firstOutput = Publication.Finish(workspace, firstFront, firstBack,
            [new PageRef(false, 1), new PageRef(true, 1)], "Ada Lovelace");
        var secondFront = Snapshot(WritePdf(workspace.Inbox, "front.pdf", "second front"));
        var secondBack = Snapshot(WritePdf(workspace.Inbox, "back.pdf", "second back"));
        string secondOutput = Publication.Finish(workspace, secondFront, secondBack,
            [new PageRef(false, 1), new PageRef(true, 1)], "Ada Lovelace");

        Assert.Equal("Ada Lovelace.pdf", Path.GetFileName(firstOutput));
        Assert.Equal("Ada Lovelace (2).pdf", Path.GetFileName(secondOutput));
    }

    [Theory]
    [InlineData("..\\Ada Lovelace")]
    [InlineData("Ada: Lovelace")]
    [InlineData("CON")]
    [InlineData("Ada Lovelace ")]
    public void Finish_InvalidOutputBaseName_RejectsWithoutPublishing(string outputBaseName)
    {
        var workspace = NewWorkspace();
        var frontPath = WritePdf(workspace.Inbox, "front.pdf", "front");
        var backPath = WritePdf(workspace.Inbox, "back.pdf", "back");
        var front = Snapshot(frontPath);
        var back = Snapshot(backPath);

        Assert.Throws<ArgumentException>(() => Publication.Finish(workspace, front, back,
            [new PageRef(false, 1), new PageRef(true, 1)], outputBaseName));

        Assert.True(File.Exists(frontPath));
        Assert.True(File.Exists(backPath));
        Assert.Empty(Directory.EnumerateFiles(workspace.Output));
    }

    [Fact]
    public void Recover_PreservesChosenOutputNameFromJournal()
    {
        var workspace = NewWorkspace();
        var front = Snapshot(WritePdf(workspace.Inbox, "front.pdf", "front"));
        var backPath = WritePdf(workspace.Inbox, "back.pdf", "back");
        var back = Snapshot(backPath);
        PageRef[] pages = [new(false, 1), new(true, 1)];
        string conflict = Path.Combine(workspace.Processed, TransactionId(front, back, pages), back.Name);
        Directory.CreateDirectory(Path.GetDirectoryName(conflict)!);
        File.WriteAllText(conflict, "foreign");

        Assert.Throws<IOException>(() => Publication.Finish(workspace, front, back, pages, "Ada Lovelace"));
        File.Delete(conflict);

        Publication.Recover(workspace);

        Assert.True(File.Exists(Path.Combine(workspace.Output, "Ada Lovelace.pdf")));
    }

    [Fact]
    public void Recover_PartialArchive_CompletesOnlyAfterForeignConflictIsResolved()
    {
        var workspace = NewWorkspace();
        var frontPath = WritePdf(workspace.Inbox, "front.pdf", "front");
        var backPath = WritePdf(workspace.Inbox, "back.pdf", "back");
        var front = Snapshot(frontPath);
        var back = Snapshot(backPath);
        string foreignPath = Path.Combine(workspace.Processed, TransactionId(front, back, [new PageRef(false, 1), new PageRef(true, 1)]), back.Name);
        Directory.CreateDirectory(Path.GetDirectoryName(foreignPath)!);
        File.WriteAllText(foreignPath, "foreign");

        Assert.Throws<IOException>(() => Publication.Finish(workspace, front, back,
            [new PageRef(false, 1), new PageRef(true, 1)]));

        Assert.Single(Directory.EnumerateFiles(workspace.Processed, front.Name, SearchOption.AllDirectories));
        Assert.True(File.Exists(backPath));
        File.Delete(foreignPath);

        Publication.Recover(workspace);

        Assert.False(File.Exists(backPath));
        Assert.Equal(front.Sha256, Hash(Directory.EnumerateFiles(workspace.Processed, front.Name, SearchOption.AllDirectories).Single()));
        Assert.Equal(back.Sha256, Hash(Directory.EnumerateFiles(workspace.Processed, back.Name, SearchOption.AllDirectories).Single()));
        Assert.Single(Directory.EnumerateFiles(workspace.Output, "*.pdf"));
    }

    [Fact]
    public void Finish_MissingOrDuplicatePages_RejectsWithoutPublishing()
    {
        var workspace = NewWorkspace();
        var frontPath = WritePdf(workspace.Inbox, "front.pdf", "front one", "front two");
        var backPath = WritePdf(workspace.Inbox, "back.pdf", "back one");
        var front = Snapshot(frontPath);
        var back = Snapshot(backPath);

        Assert.Throws<ArgumentException>(() => Publication.Finish(workspace, front, back,
            [new PageRef(false, 1), new PageRef(true, 1)]));
        Assert.Throws<ArgumentException>(() => Publication.Finish(workspace, front, back,
            [new PageRef(false, 1), new PageRef(false, 1), new PageRef(true, 1)]));

        Assert.True(File.Exists(frontPath));
        Assert.True(File.Exists(backPath));
        Assert.Empty(Directory.EnumerateFiles(workspace.Output));
    }

    [Fact]
    public void Finish_PathTraversalName_RejectsWithoutReadingOutsideInbox()
    {
        var workspace = NewWorkspace();
        var backPath = WritePdf(workspace.Inbox, "back.pdf", "back");
        var back = Snapshot(backPath);
        var escaped = new ScanFile("..\\outside.pdf", 1, 1, 1, new string('A', 64), 1);

        Assert.Throws<ArgumentException>(() => Publication.Finish(workspace, escaped, back,
            [new PageRef(false, 1), new PageRef(true, 1)]));

        Assert.True(File.Exists(backPath));
        Assert.Empty(Directory.EnumerateFiles(workspace.Output));
    }

    [Fact]
    public void Finish_ReusedScannerNames_UsesDistinctOutputsAndJobArchives()
    {
        var workspace = NewWorkspace();
        var firstFront = Snapshot(WritePdf(workspace.Inbox, "front.pdf", "first front"));
        var firstBack = Snapshot(WritePdf(workspace.Inbox, "back.pdf", "first back"));
        string firstOutput = Publication.Finish(workspace, firstFront, firstBack,
            [new PageRef(false, 1), new PageRef(true, 1)]);
        var secondFront = Snapshot(WritePdf(workspace.Inbox, "front.pdf", "second front"));
        var secondBack = Snapshot(WritePdf(workspace.Inbox, "back.pdf", "second back"));
        string secondOutput = Publication.Finish(workspace, secondFront, secondBack,
            [new PageRef(false, 1), new PageRef(true, 1)]);

        Assert.NotEqual(firstOutput, secondOutput);
        Assert.Equal(["first front", "first back"], ReadPages(firstOutput));
        Assert.Equal(["second front", "second back"], ReadPages(secondOutput));
        Assert.Equal(2, Directory.EnumerateDirectories(workspace.Processed).Count());
        Assert.Equal(2, Directory.EnumerateFiles(workspace.Processed, "front.pdf", SearchOption.AllDirectories).Count());
        Assert.Equal(2, Directory.EnumerateFiles(workspace.Processed, "back.pdf", SearchOption.AllDirectories).Count());
    }

    [Fact]
    public void Recover_ArchivedSourceAndNewSameName_LeavesNewInputUntouched()
    {
        var workspace = NewWorkspace();
        var frontPath = WritePdf(workspace.Inbox, "front.pdf", "original front");
        var backPath = WritePdf(workspace.Inbox, "back.pdf", "back");
        var front = Snapshot(frontPath);
        var back = Snapshot(backPath);
        string transaction = TransactionId(front, back, [new PageRef(false, 1), new PageRef(true, 1)]);
        string foreignBack = Path.Combine(workspace.Processed, transaction, back.Name);
        Directory.CreateDirectory(Path.GetDirectoryName(foreignBack)!);
        File.WriteAllText(foreignBack, "foreign");

        Assert.Throws<IOException>(() => Publication.Finish(workspace, front, back,
            [new PageRef(false, 1), new PageRef(true, 1)]));

        string journal = Directory.EnumerateFiles(workspace.State, "publication-*.json").Single();
        File.WriteAllText(journal, File.ReadAllText(journal).Replace("\"FrontArchived\":true", "\"FrontArchived\":false", StringComparison.Ordinal));
        WritePdf(workspace.Inbox, "front.pdf", "new front");
        string newFrontHash = Hash(frontPath);
        File.Delete(foreignBack);

        Publication.Recover(workspace);

        Assert.Equal(newFrontHash, Hash(frontPath));
        Assert.Equal(front.Sha256, Hash(Directory.EnumerateFiles(workspace.Processed, front.Name, SearchOption.AllDirectories).Single()));
        Assert.Equal(back.Sha256, Hash(Directory.EnumerateFiles(workspace.Processed, back.Name, SearchOption.AllDirectories).Single()));
    }

    private static ScanWorkspace NewWorkspace()
    {
        string path = Path.Combine(Path.GetTempPath(), "PdfManager.PublicationTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        var workspace = new ScanWorkspace(path);
        workspace.EnsureDirectories();
        return workspace;
    }

    private static string WritePdf(string directory, string name, params string[] pages)
    {
        string path = Path.Combine(directory, name);
        using var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        foreach (string text in pages)
            builder.AddPage(612, 792).AddText(text, 14, new PdfPoint(72, 720), font);
        File.WriteAllBytes(path, builder.Build());
        return path;
    }

    private static ScanFile Snapshot(string path)
    {
        var info = new FileInfo(path);
        using var pdf = PdfDocument.Open(path);
        return new ScanFile(info.Name, info.Length, info.CreationTimeUtc.Ticks, info.LastWriteTimeUtc.Ticks,
            Hash(path), pdf.NumberOfPages);
    }

    private static string[] ReadPages(string path)
    {
        using var pdf = PdfDocument.Open(path);
        return pdf.GetPages().Select(page => page.Text.Trim()).ToArray();
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static string TransactionId(ScanFile front, ScanFile back, IReadOnlyList<PageRef> pages)
    {
        string value = $"{front.Name.Length}:{front.Name}|{front.Length}|{front.CreatedTicks}|{front.ModifiedTicks}|{front.Sha256}|{front.PageCount};" +
            $"{back.Name.Length}:{back.Name}|{back.Length}|{back.CreatedTicks}|{back.ModifiedTicks}|{back.Sha256}|{back.PageCount};" +
            string.Concat(pages.Select(page => $"{(page.IsBack ? 'B' : 'F')}:{page.Number};"));
        return Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));
    }
}
