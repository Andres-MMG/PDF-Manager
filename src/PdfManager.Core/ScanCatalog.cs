using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.Sqlite;
using UglyToad.PdfPig;

namespace PdfManager.Core;

public sealed partial class ScanCatalog
{
    private readonly ScanWorkspace workspace;
    private readonly string connectionString;
    private const string Columns = "Name, Length, CreatedTicks, ModifiedTicks, Sha256, PageCount";

    public ScanCatalog(ScanWorkspace workspace)
    {
        this.workspace = workspace;
        workspace.EnsureDirectories();
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(workspace.State, "inbox.db"),
            Pooling = false
        }.ToString();
        using var connection = Open();
        connection.Execute("""
            CREATE TABLE IF NOT EXISTS Scans (
                Name TEXT PRIMARY KEY COLLATE NOCASE, Length INTEGER NOT NULL,
                CreatedTicks INTEGER NOT NULL, ModifiedTicks INTEGER NOT NULL,
                Sha256 TEXT NOT NULL, PageCount INTEGER NOT NULL
            )
            """);
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }

    public IReadOnlyList<ScanFile> List() => ReadCatalog().Where(IsCurrentInput).ToList();

    private bool IsCurrentInput(ScanFile scan)
    {
        if (Path.GetFileName(scan.Name) != scan.Name || scan.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            !scan.Name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) return false;
        var file = new FileInfo(Path.Combine(workspace.Inbox, scan.Name));
        return file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint) && file.Length == scan.Length &&
               file.LastWriteTimeUtc.Ticks == scan.ModifiedTicks && file.CreationTimeUtc.Ticks == scan.CreatedTicks;
    }

    private IReadOnlyList<ScanFile> ReadCatalog()
    {
        using var connection = Open();
        return connection.Query<ScanFile>($"SELECT {Columns} FROM Scans ORDER BY CreatedTicks, Name").AsList();
    }

    public void Refresh()
    {
        var previous = ReadCatalog().ToDictionary(scan => scan.Name, StringComparer.OrdinalIgnoreCase);
        var currentNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var changes = new List<ScanFile>();
        var cutoff = DateTime.UtcNow.AddSeconds(-2);
        foreach (var file in new DirectoryInfo(workspace.Inbox).EnumerateFiles("*.pdf", SearchOption.TopDirectoryOnly))
        {
            try
            {
                if (file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.LastWriteTimeUtc > cutoff) continue;
                if (previous.TryGetValue(file.Name, out var known) &&
                    known.Length == file.Length && known.ModifiedTicks == file.LastWriteTimeUtc.Ticks &&
                    known.CreatedTicks == file.CreationTimeUtc.Ticks)
                {
                    currentNames.Add(file.Name);
                    continue;
                }

                var scan = ReadScan(file);
                if (scan == null) continue;
                changes.Add(scan);
                currentNames.Add(scan.Name);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Files held by the scanner or removed by the editor are revisited on the next pass.
            }
        }

        var removed = previous.Keys.Where(name => !currentNames.Contains(name)).ToArray();
        if (removed.Length == 0 && changes.Count == 0) return;
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        foreach (var name in removed)
            connection.Execute("DELETE FROM Scans WHERE Name = @name", new { name }, transaction);
        foreach (var scan in changes)
            connection.Execute($"""
                INSERT OR REPLACE INTO Scans ({Columns})
                VALUES (@Name, @Length, @CreatedTicks, @ModifiedTicks, @Sha256, @PageCount)
                """, scan, transaction);
        transaction.Commit();
    }

    private static ScanFile? ReadScan(FileInfo file)
    {
        using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
        Span<byte> tail = stackalloc byte[(int)Math.Min(stream.Length, 1024)];
        stream.Seek(-tail.Length, SeekOrigin.End);
        stream.ReadExactly(tail);
        if (tail.IndexOf("%%EOF"u8) < 0) return null;
        stream.Position = 0;
        var hash = Convert.ToHexString(SHA256.HashData(stream));
        stream.Position = 0;
        int count;
        try
        {
            using var document = PdfDocument.Open(stream);
            count = document.NumberOfPages;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && ex is not OperationCanceledException)
        {
            // A malformed, encrypted, or unfinished PDF must never become a selectable source.
            return null;
        }
        file.Refresh();
        return count > 0 ? new ScanFile(file.Name, file.Length, file.CreationTimeUtc.Ticks, file.LastWriteTimeUtc.Ticks, hash, count) : null;
    }

    public static IReadOnlyList<ScanPair> SuggestPairs(IEnumerable<ScanFile> scans)
    {
        var inbox = scans as IReadOnlyList<ScanFile> ?? scans.ToList();
        if (inbox is [var first, var second])
        {
            var (front, back) = first.Length > second.Length ? (first, second) : (second, first);
            if (front.Length > back.Length && front.PageCount > back.PageCount &&
                TryReadScannerTime(front, out var frontTime) && TryReadScannerTime(back, out var backTime) &&
                backTime - frontTime == TimeSpan.FromMinutes(1))
            {
                return [new ScanPair(front, back, false)];
            }
        }

        var pairs = new List<ScanPair>();
        foreach (var group in inbox.GroupBy(scan => CopySuffix().Replace(Path.GetFileNameWithoutExtension(scan.Name), ""), StringComparer.OrdinalIgnoreCase))
        {
            var candidates = group.OrderByDescending(scan => scan.Length).ThenBy(scan => scan.CreatedTicks)
                .ThenBy(scan => scan.Name, StringComparer.OrdinalIgnoreCase).ToArray();
            if (candidates.Length != 2) continue;
            var front = candidates[0];
            var back = candidates[1];
            pairs.Add(new ScanPair(front, back, front.Length == back.Length || front.CreatedTicks >= back.CreatedTicks));
        }
        return pairs;
    }

    private static bool TryReadScannerTime(ScanFile scan, out DateTime timestamp) =>
        DateTime.TryParseExact(Path.GetFileNameWithoutExtension(scan.Name), "yyyyMMddHHmm",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out timestamp);

    [GeneratedRegex(@"(?:\s*\([0-9]{1,3}\)|_[0-9]{1,3})$")]
    private static partial Regex CopySuffix();
}
