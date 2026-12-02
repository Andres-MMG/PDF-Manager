using System.Security.Cryptography;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Writer;

namespace PdfManager.Core;

public static class Publication
{
    private static readonly JsonSerializerOptions JournalOptions = new() { WriteIndented = false };

    public static string Finish(ScanWorkspace workspace, ScanFile front, ScanFile back, IReadOnlyList<PageRef> pages)
        => Finish(workspace, front, back, pages, null);

    public static string Finish(ScanWorkspace workspace, ScanFile front, ScanFile back, IReadOnlyList<PageRef> pages, string? outputBaseName)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(pages);
        workspace.EnsureDirectories();
        ValidateDefinition(front, "front");
        ValidateDefinition(back, "back");
        if (front.Name.Equals(back.Name, StringComparison.OrdinalIgnoreCase))
            throw new IOException("The front and back scans must be distinct files.");

        string transactionId = GetTransactionId(front, back, pages);
        using var workspaceLock = AcquireWorkspaceLock(workspace);
        string journalPath = GetJournalPath(workspace, transactionId);
        PublicationJournal journal;
        if (File.Exists(journalPath))
        {
            journal = ReadJournal(journalPath, workspace, transactionId);
            EnsureJournalMatches(journal, front, back, pages, transactionId);
        }
        else
        {
            string? safeOutputBaseName = outputBaseName is null ? null : ValidateOutputBaseName(outputBaseName);
            EnsureSourcesAvailable(workspace, front, back);
            ValidateReviewedSources(workspace, front, back, pages);
            string outputName = GetOutputName(workspace, front, back, transactionId, safeOutputBaseName);
            string outputPath = GetOutputPath(workspace, outputName);
            if (File.Exists(outputPath))
                throw new IOException($"Refusing to overwrite existing final PDF: {outputName}");

            journal = new PublicationJournal(transactionId, outputName, null,
                SourceEntry.From(front), SourceEntry.From(back), pages.ToArray(), false, false);
            WriteJournal(workspace, journal);
        }

        CompleteJournal(workspace, journal);
        return GetOutputPath(workspace, journal.OutputName);
    }

    public static void Recover(ScanWorkspace workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        workspace.EnsureDirectories();
        using var workspaceLock = AcquireWorkspaceLock(workspace);

        List<Exception>? failures = null;
        foreach (string path in Directory.EnumerateFiles(workspace.State, "publication-*.json", SearchOption.TopDirectoryOnly))
        {
            string id = Path.GetFileNameWithoutExtension(path)["publication-".Length..];
            try
            {
                var journal = ReadJournal(path, workspace, id);
                CompleteJournal(workspace, journal);
            }
            catch (Exception exception) when (exception is IOException or ArgumentException)
            {
                (failures ??= []).Add(exception);
            }
        }
        if (failures is not null) throw new AggregateException("One or more publications require operator attention.", failures);
    }

    private static void CompleteJournal(ScanWorkspace workspace, PublicationJournal journal)
    {
        if (journal.OutputSha256 is null)
        {
            try
            {
                journal = BuildAndPublish(workspace, journal);
            }
            catch
            {
                DeleteUnpublishedJournal(workspace, journal.TransactionId);
                throw;
            }
        }
        else
            PublishVerifiedTemporaryOutput(workspace, journal);

        using var published = OpenPublishedOutput(workspace, journal);
        journal = Archive(workspace, journal, published, isBack: false);
        journal = Archive(workspace, journal, published, isBack: true);
        File.Delete(GetJournalPath(workspace, journal.TransactionId));
    }

    private static void PublishVerifiedTemporaryOutput(ScanWorkspace workspace, PublicationJournal journal)
    {
        string outputPath = GetOutputPath(workspace, journal.OutputName);
        if (File.Exists(outputPath)) return;

        string temporaryPath = Path.Combine(workspace.State, $"publication-{journal.TransactionId}.pdf.tmp");
        EnsureRegularFile(temporaryPath);
        if (!HashFile(temporaryPath).Equals(journal.OutputSha256, StringComparison.OrdinalIgnoreCase))
            throw new IOException("The staged PDF no longer matches the publication journal.");
        VerifyPdf(temporaryPath, journal.Pages.Length);
        File.Move(temporaryPath, outputPath);
    }

    private static void DeleteUnpublishedJournal(ScanWorkspace workspace, string transactionId)
    {
        string journalPath = GetJournalPath(workspace, transactionId);
        string temporaryPath = Path.Combine(workspace.State, $"publication-{transactionId}.pdf.tmp");
        if (File.Exists(journalPath)) File.Delete(journalPath);
        if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
    }

    private static PublicationJournal BuildAndPublish(ScanWorkspace workspace, PublicationJournal journal)
    {
        string outputPath = GetOutputPath(workspace, journal.OutputName);
        if (File.Exists(outputPath))
            throw new IOException($"Refusing to adopt an unjournaled final PDF: {journal.OutputName}");

        using var front = OpenAndValidate(workspace, journal.Front);
        using var back = OpenAndValidate(workspace, journal.Back);
        ValidatePages(journal.Pages, front.PageCount, back.PageCount);

        string temporaryPath = Path.Combine(workspace.State, $"publication-{journal.TransactionId}.pdf.tmp");
        if (File.Exists(temporaryPath))
            throw new IOException("A staged publication already exists; recover it before publishing another PDF.");

        using (var builder = new PdfDocumentBuilder())
        using (var frontDocument = PdfDocument.Open(front.Stream))
        using (var backDocument = PdfDocument.Open(back.Stream))
        {
            if (frontDocument.NumberOfPages != front.PageCount || backDocument.NumberOfPages != back.PageCount)
                throw new IOException("The source PDF page count changed while it was being published.");

            foreach (var page in journal.Pages)
                builder.AddPage(page.IsBack ? backDocument : frontDocument, page.Number);
            File.WriteAllBytes(temporaryPath, builder.Build());
        }

        string digest = HashFile(temporaryPath);
        VerifyPdf(temporaryPath, journal.Pages.Length);
        journal = journal with { OutputSha256 = digest };
        WriteJournal(workspace, journal);
        File.Move(temporaryPath, outputPath);
        return journal;
    }

    private static PublicationJournal Archive(ScanWorkspace workspace, PublicationJournal journal, PublishedOutputLease published, bool isBack)
    {
        if (isBack ? journal.BackArchived : journal.FrontArchived)
            return journal;

        published.Verify();
        SourceEntry source = isBack ? journal.Back : journal.Front;
        string sourcePath = GetInboxPath(workspace, source.Name);
        string processedPath = GetProcessedPath(workspace, journal.TransactionId, source.Name);

        if (File.Exists(processedPath))
        {
            EnsureArchivedIdentity(processedPath, source);
            journal = isBack ? journal with { BackArchived = true } : journal with { FrontArchived = true };
            WriteJournal(workspace, journal);
            return journal;
        }

        using var lease = OpenAndValidate(workspace, source);
        MoveByVerifiedHandle(lease.Stream.SafeFileHandle, processedPath);
        EnsureArchivedIdentity(lease.Stream, source);
        journal = isBack ? journal with { BackArchived = true } : journal with { FrontArchived = true };
        WriteJournal(workspace, journal);
        return journal;
    }

    private static SourceLease OpenAndValidate(ScanWorkspace workspace, SourceEntry source)
    {
        string path = GetInboxPath(workspace, source.Name);
        EnsureRegularFile(path);
        var stream = OpenReadAndDelete(path);
        try
        {
            var info = new FileInfo(path);
            if (info.Length != source.Length || info.CreationTimeUtc.Ticks != source.CreatedTicks ||
                info.LastWriteTimeUtc.Ticks != source.ModifiedTicks || !HashStream(stream).Equals(source.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new IOException($"The scan no longer matches the reviewed file: {source.Name}");

            stream.Position = 0;
            using var document = PdfDocument.Open(stream);
            if (document.NumberOfPages != source.PageCount)
                throw new IOException($"The scan page count no longer matches the reviewed file: {source.Name}");
            stream.Position = 0;
            return new SourceLease(stream, source.PageCount);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private static void VerifyPublishedOutput(ScanWorkspace workspace, PublicationJournal journal)
    {
        using var output = OpenPublishedOutput(workspace, journal);
        output.Verify();
    }

    private static PublishedOutputLease OpenPublishedOutput(ScanWorkspace workspace, PublicationJournal journal)
    {
        if (string.IsNullOrWhiteSpace(journal.OutputSha256))
            throw new IOException("The publication journal does not contain an output digest.");
        string path = GetOutputPath(workspace, journal.OutputName);
        EnsureRegularFile(path);
        return new PublishedOutputLease(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read), journal.OutputSha256, journal.Pages.Length);
    }

    private static void VerifyPdf(string path, int expectedPages)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var document = PdfDocument.Open(stream);
        if (document.NumberOfPages != expectedPages)
            throw new IOException("The published PDF page count is invalid.");
    }

    private static void EnsureArchivedIdentity(string path, SourceEntry expected)
    {
        EnsureRegularFile(path);
        var info = new FileInfo(path);
        if (info.Length != expected.Length || !HashFile(path).Equals(expected.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new IOException($"The processed PDF does not match the reviewed scan: {expected.Name}");
    }

    private static void EnsureArchivedIdentity(FileStream stream, SourceEntry expected)
    {
        if (stream.Length != expected.Length) throw new IOException($"The processed PDF does not match the reviewed scan: {expected.Name}");
        stream.Position = 0;
        if (!HashStream(stream).Equals(expected.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new IOException($"The processed PDF does not match the reviewed scan: {expected.Name}");
        stream.Position = 0;
    }

    private static void ValidatePages(IReadOnlyList<PageRef> pages, int frontCount, int backCount)
    {
        if (pages.Count != frontCount + backCount)
            throw new ArgumentException("Every page from both scans must be published exactly once.", nameof(pages));
        var seen = new HashSet<PageRef>();
        foreach (var page in pages)
        {
            int count = page.IsBack ? backCount : frontCount;
            if (page.Number < 1 || page.Number > count || !seen.Add(page))
                throw new ArgumentException("Pages must be unique, one-based, and within their source PDF.", nameof(pages));
        }
    }

    private static void ValidateReviewedSources(ScanWorkspace workspace, ScanFile front, ScanFile back, IReadOnlyList<PageRef> pages)
    {
        using var frontLease = OpenAndValidate(workspace, SourceEntry.From(front));
        using var backLease = OpenAndValidate(workspace, SourceEntry.From(back));
        ValidatePages(pages, frontLease.PageCount, backLease.PageCount);
    }

    private static void EnsureSourcesAvailable(ScanWorkspace workspace, ScanFile front, ScanFile back)
    {
        var selected = new HashSet<SourceEntry> { SourceEntry.From(front), SourceEntry.From(back) };
        foreach (string path in Directory.EnumerateFiles(workspace.State, "publication-*.json"))
        {
            string id = Path.GetFileNameWithoutExtension(path)["publication-".Length..];
            var pending = ReadJournal(path, workspace, id);
            if (selected.Contains(pending.Front) || selected.Contains(pending.Back))
                throw new IOException("A previous export already uses these scans. Let the service finish archiving it before trying again.");
        }
    }

    private static void ValidateDefinition(ScanFile scan, string role)
    {
        ArgumentNullException.ThrowIfNull(scan);
        if (!IsSimpleFileName(scan.Name) || scan.Length < 0 || scan.CreatedTicks < 0 || scan.ModifiedTicks < 0 ||
            scan.PageCount < 1 || !IsSha256(scan.Sha256))
            throw new ArgumentException($"The {role} scan identity is invalid.", role);
    }

    private static void EnsureJournalMatches(PublicationJournal journal, ScanFile front, ScanFile back, IReadOnlyList<PageRef> pages, string id)
    {
        if (!journal.TransactionId.Equals(id, StringComparison.Ordinal) || journal.Front != SourceEntry.From(front) ||
            journal.Back != SourceEntry.From(back) || !journal.Pages.SequenceEqual(pages))
            throw new IOException("The existing publication journal does not match this request.");
    }

    private static PublicationJournal ReadJournal(string path, ScanWorkspace workspace, string id)
    {
        EnsureRegularFile(path);
        PublicationJournal? journal;
        try
        {
            journal = JsonSerializer.Deserialize<PublicationJournal>(File.ReadAllText(path), JournalOptions);
        }
        catch (JsonException exception)
        {
            throw new IOException("The publication journal is invalid.", exception);
        }

        if (journal is null || !id.Equals(journal.TransactionId, StringComparison.Ordinal) || !IsSimpleFileName(journal.OutputName) ||
            !IsSha256(journal.TransactionId) || (journal.OutputSha256 is not null && !IsSha256(journal.OutputSha256)))
            throw new IOException("The publication journal is invalid.");
        ValidateDefinition(journal.Front.ToScanFile(), "front");
        ValidateDefinition(journal.Back.ToScanFile(), "back");
        ValidatePages(journal.Pages, journal.Front.PageCount, journal.Back.PageCount);
        return journal;
    }

    private static void WriteJournal(ScanWorkspace workspace, PublicationJournal journal)
    {
        string target = GetJournalPath(workspace, journal.TransactionId);
        string temporary = target + ".writing";
        File.WriteAllText(temporary, JsonSerializer.Serialize(journal, JournalOptions), Encoding.UTF8);
        File.Move(temporary, target, true);
    }

    private static FileStream AcquireWorkspaceLock(ScanWorkspace workspace)
    {
        string path = Path.Combine(workspace.State, "publication.lock");
        try
        {
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException exception)
        {
            throw new IOException("Another PDF publication is already active for this workspace.", exception);
        }
    }

    private static string GetTransactionId(ScanFile front, ScanFile back, IReadOnlyList<PageRef> pages)
    {
        var builder = new StringBuilder();
        AppendIdentity(builder, front);
        AppendIdentity(builder, back);
        foreach (var page in pages) builder.Append(page.IsBack ? 'B' : 'F').Append(':').Append(page.Number).Append(';');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private static void AppendIdentity(StringBuilder builder, ScanFile file) => builder
        .Append(file.Name.Length).Append(':').Append(file.Name).Append('|').Append(file.Length).Append('|')
        .Append(file.CreatedTicks).Append('|').Append(file.ModifiedTicks).Append('|').Append(file.Sha256).Append('|').Append(file.PageCount).Append(';');

    private static string GetOutputName(ScanWorkspace workspace, ScanFile front, ScanFile back, string transactionId, string? outputBaseName)
    {
        if (outputBaseName is null)
        {
            string baseName = $"{Path.GetFileNameWithoutExtension(front.Name)}-{Path.GetFileNameWithoutExtension(back.Name)}";
            string defaultName = baseName + ".pdf";
            return File.Exists(GetOutputPath(workspace, defaultName)) ? $"{baseName}-{transactionId[..12]}.pdf" : defaultName;
        }

        for (int duplicate = 1; duplicate < int.MaxValue; duplicate++)
        {
            string outputName = duplicate == 1 ? outputBaseName + ".pdf" : $"{outputBaseName} ({duplicate}).pdf";
            if (!File.Exists(GetOutputPath(workspace, outputName))) return outputName;
        }

        throw new IOException("Could not allocate a unique final PDF name.");
    }

    private static string GetJournalPath(ScanWorkspace workspace, string id) => Path.Combine(workspace.State, $"publication-{id}.json");
    private static string GetOutputPath(ScanWorkspace workspace, string name) => GetContainedPath(workspace.Output, name, "final PDF");
    private static string GetInboxPath(ScanWorkspace workspace, string name) => GetContainedPath(workspace.Inbox, name, "scan");
    private static string GetProcessedPath(ScanWorkspace workspace, string transactionId, string name)
    {
        if (!IsSha256(transactionId)) throw new IOException("The publication journal has an invalid transaction identifier.");
        string jobDirectory = GetContainedPath(workspace.Processed, transactionId, "processed job");
        Directory.CreateDirectory(jobDirectory);
        if (File.GetAttributes(jobDirectory).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("The processed job directory must be a regular directory.");
        return GetContainedPath(jobDirectory, name, "processed scan");
    }

    private static string GetContainedPath(string directory, string name, string kind)
    {
        if (!IsSimpleFileName(name)) throw new IOException($"The {kind} name is not a simple file name.");
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        string path = Path.GetFullPath(Path.Combine(root, name));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException($"The {kind} path escapes its workspace directory.");
        return path;
    }

    private static void EnsureRegularFile(string path)
    {
        if (!File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Expected a regular file inside the scan workspace.");
    }

    private static bool IsSimpleFileName(string? name) => !string.IsNullOrWhiteSpace(name) && name is not "." and not ".." &&
        !Path.IsPathRooted(name) && Path.GetFileName(name).Equals(name, StringComparison.Ordinal) &&
        name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private static string ValidateOutputBaseName(string outputBaseName)
    {
        if (!outputBaseName.Equals(outputBaseName.Trim(), StringComparison.Ordinal) || !IsWindowsCompatibleFileName(outputBaseName))
            throw new ArgumentException("The final PDF name must be a non-empty file name without path characters, Windows-reserved names, or leading or trailing spaces or periods.", nameof(outputBaseName));
        return outputBaseName;
    }

    private static bool IsWindowsCompatibleFileName(string? name) =>
        name is not null && IsSimpleFileName(name) && name.IndexOfAny(['<', '>', ':', '"', '/', '\\', '|', '?', '*']) < 0 &&
        !name.EndsWith(' ') && !name.EndsWith('.') && !IsWindowsReservedFileName(name);

    private static bool IsWindowsReservedFileName(string name)
    {
        string stem = name.Split('.', 2)[0];
        if (stem.Equals("CON", StringComparison.OrdinalIgnoreCase) || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
            stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase))
            return true;
        return stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) &&
            stem[3] is >= '1' and <= '9';
    }

    private static bool IsSha256(string? value) => value?.Length == 64 && value.All(static c => char.IsAsciiHexDigit(c));
    private static string HashFile(string path) { using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); return HashStream(stream); }
    private static string HashStream(Stream stream) => Convert.ToHexString(SHA256.HashData(stream));

    private static FileStream OpenReadAndDelete(string path)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("PDF publication requires Windows file-handle renames.");
        const uint genericRead = 0x80000000;
        const uint delete = 0x00010000;
        const uint shareRead = 0x00000001;
        const uint openExisting = 3;
        const uint normalFile = 0x00000080;
        SafeFileHandle handle = CreateFile(path, genericRead | delete, shareRead, IntPtr.Zero, openExisting, normalFile, IntPtr.Zero);
        if (handle.IsInvalid) throw new IOException($"Could not exclusively open reviewed scan: {path}", new Win32Exception(Marshal.GetLastWin32Error()));
        return new FileStream(handle, FileAccess.Read, 4096, false);
    }

    private static void MoveByVerifiedHandle(SafeFileHandle source, string destination)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("PDF publication requires Windows file-handle renames.");
        byte[] name = Encoding.Unicode.GetBytes(destination);
        int nameLengthOffset = (IntPtr.Size == 8 ? 8 : 4) + IntPtr.Size;
        int nameOffset = nameLengthOffset + sizeof(uint);
        byte[] information = new byte[nameOffset + name.Length + (IntPtr.Size == 8 ? 6 : 4)];
        Buffer.BlockCopy(BitConverter.GetBytes((uint)name.Length), 0, information, nameLengthOffset, sizeof(uint));
        Buffer.BlockCopy(name, 0, information, nameOffset, name.Length);
        GCHandle pinned = GCHandle.Alloc(information, GCHandleType.Pinned);
        try
        {
            if (!SetFileInformationByHandle(source, 3, pinned.AddrOfPinnedObject(), (uint)information.Length))
                throw new IOException($"Could not archive reviewed scan as {destination}", new Win32Exception(Marshal.GetLastWin32Error()));
        }
        finally
        {
            pinned.Free();
        }
    }


    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int fileInformationClass, IntPtr fileInformation, uint bufferSize);

    private sealed class SourceLease(FileStream stream, int pageCount) : IDisposable
    {
        public FileStream Stream { get; } = stream;
        public int PageCount { get; } = pageCount;
        public void Dispose() => Stream.Dispose();
    }

    private sealed class PublishedOutputLease(FileStream stream, string sha256, int pageCount) : IDisposable
    {
        public void Verify()
        {
            stream.Position = 0;
            if (!HashStream(stream).Equals(sha256, StringComparison.OrdinalIgnoreCase))
                throw new IOException("The published PDF no longer matches the journal.");
            stream.Position = 0;
            using var document = PdfDocument.Open(stream);
            if (document.NumberOfPages != pageCount)
                throw new IOException("The published PDF page count is invalid.");
            stream.Position = 0;
        }

        public void Dispose() => stream.Dispose();
    }

    private sealed record SourceEntry(string Name, long Length, long CreatedTicks, long ModifiedTicks, string Sha256, int PageCount)
    {
        public static SourceEntry From(ScanFile file) => new(file.Name, file.Length, file.CreatedTicks, file.ModifiedTicks, file.Sha256, file.PageCount);
        public ScanFile ToScanFile() => new(Name, Length, CreatedTicks, ModifiedTicks, Sha256, PageCount);
    }

    private sealed record PublicationJournal(string TransactionId, string OutputName, string? OutputSha256, SourceEntry Front, SourceEntry Back,
        PageRef[] Pages, bool FrontArchived, bool BackArchived);
}
