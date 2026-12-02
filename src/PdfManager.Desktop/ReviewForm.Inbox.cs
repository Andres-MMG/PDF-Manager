using PdfManager.Core;

namespace PdfManager.Desktop;

internal sealed partial class ReviewForm
{
    private static readonly TimeSpan InboxReconciliationInterval = TimeSpan.FromMinutes(1);
    private readonly System.Windows.Forms.Timer _inboxRefreshTimer = new() { Interval = 2_000 };
    private DateTime _observedCatalogWriteUtc;
    private long _observedCatalogLength = -1;
    private DateTime _lastInboxReconciliationUtc;
    private int _inboxPollInProgress;

    private void InitializeInboxRefresh()
    {
        _inboxRefreshTimer.Tick += async (_, _) => await RefreshInboxIfChangedAsync();
        VisibleChanged += (_, _) => UpdateInboxRefreshTimer();
        Disposed += (_, _) => _inboxRefreshTimer.Dispose();
        UpdateInboxRefreshTimer();
    }

    private void UpdateInboxRefreshTimer()
    {
        if (IsDisposed) return;

        if (Visible)
        {
            _lastInboxReconciliationUtc = DateTime.UtcNow;
            RememberCatalogState();
            _inboxRefreshTimer.Start();
        }
        else
        {
            _inboxRefreshTimer.Stop();
        }
    }

    private async Task RefreshInboxIfChangedAsync()
    {
        if (!CanApplyInboxRefresh() || Interlocked.CompareExchange(ref _inboxPollInProgress, 1, 0) != 0)
        {
            return;
        }

        try
        {
            var observedState = ReadCatalogState();
            var catalogChanged = CatalogStateChanged(observedState);
            var reconciliationDue = DateTime.UtcNow - _lastInboxReconciliationUtc >= InboxReconciliationInterval;
            if (!catalogChanged && !reconciliationDue)
            {
                return;
            }

            if (await ReloadAsync(isAutomatic: true))
            {
                RememberCatalogState(observedState);
                _lastInboxReconciliationUtc = DateTime.UtcNow;
            }
        }
        finally
        {
            Volatile.Write(ref _inboxPollInProgress, 0);
        }
    }

    private bool CanApplyInboxRefresh(bool allowCurrentReload = false) => Visible && !IsDisposed && !_publishing && _draggedPage is null &&
        (allowCurrentReload || Volatile.Read(ref _reloadsInProgress) == 0);

    private bool CatalogStateChanged((DateTime LastWriteUtc, long Length) state) =>
        state.LastWriteUtc != _observedCatalogWriteUtc || state.Length != _observedCatalogLength;

    private void RememberCatalogState()
        => RememberCatalogState(ReadCatalogState());

    private void RememberCatalogState((DateTime LastWriteUtc, long Length) state)
    {
        _observedCatalogWriteUtc = state.LastWriteUtc;
        _observedCatalogLength = state.Length;
    }

    private (DateTime LastWriteUtc, long Length) ReadCatalogState()
    {
        try
        {
            var file = new FileInfo(Path.Combine(_workspace.State, "inbox.db"));
            return file.Exists ? (file.LastWriteTimeUtc, file.Length) : (DateTime.MinValue, -1);
        }
        catch (IOException)
        {
            return (_observedCatalogWriteUtc, _observedCatalogLength);
        }
        catch (UnauthorizedAccessException)
        {
            return (_observedCatalogWriteUtc, _observedCatalogLength);
        }
    }
}
