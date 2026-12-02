using PdfManager.Core;

namespace PdfManager.Desktop;

internal sealed partial class ReviewForm : Form
{
    private readonly ScanWorkspace _workspace;
    private readonly object _catalogLock = new();
    private ScanCatalog? _catalog;
    private readonly ComboBox _frontPicker = new() { DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = nameof(ScanFile.Name) };
    private readonly ComboBox _backPicker = new() { DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = nameof(ScanFile.Name) };
    private readonly ComboBox _suggestedPairPicker = new() { DropDownStyle = ComboBoxStyle.DropDownList, Visible = false, DisplayMember = nameof(SuggestedPairItem.DisplayName) };
    private readonly Label _suggestionLabel = new() { AutoSize = true };
    private readonly Label _statusLabel = new() { AutoSize = true };
    private readonly TextBox _outputName = new()
    {
        Dock = DockStyle.Fill, Enabled = false, AccessibleName = "Final PDF filename",
        PlaceholderText = "Select the two scans to name the final PDF."
    };
    private CancellationTokenSource? _nameRead;
    private ScanFile? _nameFront;
    private bool _nameEdited;
    private readonly FlowLayoutPanel _pages = new()
    {
        AutoScroll = true,
        Dock = DockStyle.Fill,
        FlowDirection = FlowDirection.LeftToRight,
        WrapContents = true,
        Padding = new Padding(12),
        BackColor = Color.FromArgb(246, 248, 251),
    };
    private readonly TrackBar _zoom = new() { Minimum = 70, Maximum = 180, Value = 100, TickFrequency = 10, Width = 150 };
    private readonly Button _reloadButton = new() { Text = "Refresh", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
    private readonly Button _swapButton = new() { Text = "Swap", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
    private readonly Button _undoButton = new() { Text = "Undo order", Enabled = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
    private readonly Button _publishButton = new() { Text = "Publish final PDF", Enabled = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
    private readonly List<List<PageRef>> _undoHistory = [];
    private readonly List<PageRef> _pageOrder = [];
    private readonly Dictionary<PageRef, Image> _previewCache = [];
    private IReadOnlyList<ScanFile> _scans = [];
    private CancellationTokenSource? _loadCancellation;
    private CancellationTokenSource? _previewCancellation;
    private int _reloadsInProgress;
    private int _loadVersion;
    private int _previewVersion;
    private bool _settingSourcePickers;
    private bool _publishing;
    private PageRef? _draggedPage;
    private Rectangle _insertionMarker;

    public ReviewForm(ScanWorkspace workspace)
    {
        _workspace = workspace;
        _outputName.TextChanged += (_, _) =>
        {
            _nameEdited = true;
            UpdatePublishButton();
        };
        Disposed += (_, _) => _nameRead?.Cancel();
        Text = "PDF Manager — Scan review";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(920, 640);
        Size = new Size(1180, 780);
        Font = new Font("Segoe UI", 9F);
        BackColor = Color.White;

        var title = new Label
        {
            Text = "Scan review",
            Font = new Font("Segoe UI Semibold", 18F),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 2),
        };
        var subtitle = new Label
        {
            Text = "Confirm the two source scans, then place every page in its final reading order.",
            ForeColor = Color.FromArgb(86, 96, 108),
            AutoSize = true,
        };
        var header = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(18, 16, 18, 8) };
        header.Controls.Add(title);
        header.Controls.Add(subtitle);

        var sources = BuildSourcesPanel();
        var tools = BuildToolsPanel();
        var content = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18, 0, 18, 8) };
        content.Controls.Add(_pages);
        content.Controls.Add(tools);
        content.Controls.Add(sources);
        Controls.Add(content);
        Controls.Add(header);

        _frontPicker.SelectedIndexChanged += async (_, _) =>
        {
            if (!_settingSourcePickers) await SourceSelectionChangedAsync();
        };
        _backPicker.SelectedIndexChanged += async (_, _) =>
        {
            if (!_settingSourcePickers) await SourceSelectionChangedAsync();
        };
        _swapButton.Click += (_, _) => SwapSources();
        _reloadButton.Click += async (_, _) => await ReloadAsync();
        _undoButton.Click += (_, _) => UndoOrder();
        _publishButton.Click += async (_, _) => await PublishAsync();
        _zoom.ValueChanged += (_, _) => RebuildTiles();
        _suggestedPairPicker.SelectedIndexChanged += (_, _) => ApplySelectedSuggestion();
        EnablePageDrop(_pages);
        _pages.Paint += (_, e) => e.Graphics.FillRectangle(Brushes.RoyalBlue, _insertionMarker);
        InitializeInboxRefresh();
    }

    private Control BuildSourcesPanel()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = false,
            Height = 136,
            ColumnCount = 4,
            Padding = new Padding(0, 0, 0, 8),
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        panel.Controls.Add(new Label { Text = "Front scan", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) }, 0, 0);
        _frontPicker.Dock = DockStyle.Fill;
        _frontPicker.MinimumSize = new Size(240, 0);
        _backPicker.Dock = DockStyle.Fill;
        _backPicker.MinimumSize = new Size(240, 0);
        _suggestedPairPicker.Dock = DockStyle.Fill;
        _suggestedPairPicker.MinimumSize = new Size(460, 0);
        _frontPicker.DropDownWidth = 460;
        _backPicker.DropDownWidth = 460;
        _suggestedPairPicker.DropDownWidth = 620;
        panel.Controls.Add(_frontPicker, 1, 0);
        panel.Controls.Add(new Label { Text = "Reverse scan", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(14, 6, 8, 6) }, 2, 0);
        panel.Controls.Add(_backPicker, 3, 0);
        panel.Controls.Add(_suggestionLabel, 0, 1);
        panel.SetColumnSpan(_suggestionLabel, 4);
        panel.Controls.Add(new Label { Text = "Suggested pair", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) }, 0, 2);
        panel.Controls.Add(_suggestedPairPicker, 1, 2);
        panel.SetColumnSpan(_suggestedPairPicker, 3);
        panel.Controls.Add(_statusLabel, 0, 3);
        panel.SetColumnSpan(_statusLabel, 4);
        _statusLabel.ForeColor = Color.FromArgb(86, 96, 108);
        panel.Controls.Add(new Label { Text = "Final filename (.pdf)", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 4);
        panel.Controls.Add(_outputName, 1, 4);
        panel.SetColumnSpan(_outputName, 3);
        return panel;
    }

    private Control BuildToolsPanel()
    {
        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = false,
            Height = 40,
            Padding = new Padding(0, 0, 0, 8),
            WrapContents = false,
        };
        panel.Controls.Add(_reloadButton);
        panel.Controls.Add(_swapButton);
        panel.Controls.Add(_undoButton);
        panel.Controls.Add(new Label { Text = "Thumbnail size", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(18, 7, 4, 0) });
        panel.Controls.Add(_zoom);
        panel.Controls.Add(_publishButton);
        return panel;
    }

    public async Task ReloadAsync() => await ReloadAsync(isAutomatic: false);

    private async Task<bool> ReloadAsync(bool isAutomatic)
    {
        Interlocked.Increment(ref _reloadsInProgress);
        var version = Interlocked.Increment(ref _loadVersion);
        _loadCancellation?.Cancel();
        _loadCancellation?.Dispose();
        _loadCancellation = new CancellationTokenSource();
        var cancellation = _loadCancellation.Token;
        if (!isAutomatic) SetBusy(true, "Refreshing inbox…");

        try
        {
            var scans = await Task.Run(ListScans, cancellation);
            if (cancellation.IsCancellationRequested || version != _loadVersion || IsDisposed)
            {
                return false;
            }

            if (isAutomatic && !CanApplyInboxRefresh(allowCurrentReload: true))
            {
                return false;
            }

            if (isAutomatic && SameCatalog(scans, _scans))
            {
                return true;
            }

            var previousScans = _scans;
            var previousFront = SelectedScan(_frontPicker);
            var previousBack = SelectedScan(_backPicker);
            _scans = scans;
            PopulatePickers();
            var retainedDraft = SameIdentity(SelectedScan(_frontPicker), previousFront) &&
                SameIdentity(SelectedScan(_backPicker), previousBack) && _pageOrder.Count > 0;
            if (!retainedDraft) await SourceSelectionChangedAsync();
            if (isAutomatic && retainedDraft)
            {
                var added = scans.Count(scan => !previousScans.Any(previous => SameIdentity(scan, previous)));
                SetStatus(added > 0
                    ? $"{added} new scan{(added == 1 ? string.Empty : "s")} ready for review. Your current draft was retained."
                    : "Inbox updated. Your current draft was retained.");
            }
            else
            {
                SetStatus(scans.Count == 0 ? "No PDF scans are waiting in the inbox." : $"{scans.Count} scan{(scans.Count == 1 ? string.Empty : "s")} ready for review.");
            }
            return true;
        }
        catch (OperationCanceledException)
        {
            // A newer refresh owns the screen state.
            return false;
        }
        catch (Exception exception)
        {
            if (isAutomatic)
            {
                SetStatus("Inbox update is temporarily unavailable. It will be retried automatically.", isError: true);
            }
            else
            {
                ShowError("The inbox could not be refreshed.", exception);
            }
            return false;
        }
        finally
        {
            if (!isAutomatic && version == _loadVersion && !IsDisposed)
            {
                SetBusy(false, null);
            }
            Interlocked.Decrement(ref _reloadsInProgress);
        }
    }

    private void PopulatePickers()
    {
        var previousFront = SelectedScan(_frontPicker);
        var previousBack = SelectedScan(_backPicker);
        _settingSourcePickers = true;
        _frontPicker.BeginUpdate();
        _backPicker.BeginUpdate();
        try
        {
            _frontPicker.Items.Clear();
            _backPicker.Items.Clear();
            foreach (var scan in _scans)
            {
                _frontPicker.Items.Add(scan);
                _backPicker.Items.Add(scan);
            }
            SelectScan(_frontPicker, previousFront);
            SelectScan(_backPicker, previousBack);
        }
        finally
        {
            _frontPicker.EndUpdate();
            _backPicker.EndUpdate();
            _settingSourcePickers = false;
        }

        ApplySuggestion();
    }

    private void ApplySuggestion()
    {
        var suggestions = ScanCatalog.SuggestPairs(_scans);
        _settingSourcePickers = true;
        _suggestedPairPicker.BeginUpdate();
        try
        {
            _suggestedPairPicker.Items.Clear();
            foreach (var suggestion in suggestions)
            {
                _suggestedPairPicker.Items.Add(new SuggestedPairItem(suggestion));
            }
            _suggestedPairPicker.Visible = suggestions.Count > 0;
        }
        finally
        {
            _suggestedPairPicker.EndUpdate();
            _settingSourcePickers = false;
        }

        var selectedFront = SelectedScan(_frontPicker);
        var selectedBack = SelectedScan(_backPicker);
        if (selectedFront is not null && selectedBack is not null && !SameScan(selectedFront, selectedBack))
        {
            _suggestionLabel.Text = "Current source selection retained. Suggested pairs are available below.";
            _suggestionLabel.ForeColor = Color.FromArgb(86, 96, 108);
        }
        else if (selectedFront is null && selectedBack is null && suggestions.Count == 1 && !suggestions[0].NeedsConfirmation)
        {
            var pair = suggestions[0];
            SelectScan(_frontPicker, pair.Front);
            SelectScan(_backPicker, pair.Back);
            _suggestedPairPicker.SelectedIndex = 0;
            _suggestionLabel.Text = "Suggested pair selected. Verify it before publishing.";
            _suggestionLabel.ForeColor = Color.FromArgb(23, 113, 74);
        }
        else if (suggestions.Count > 0)
        {
            _suggestionLabel.Text = "More than one possible pair was found. Select both source scans explicitly.";
            _suggestionLabel.ForeColor = Color.FromArgb(142, 86, 0);
        }
        else
        {
            _suggestionLabel.Text = "Select the matching front and reverse scans. The same scan cannot be used twice.";
            _suggestionLabel.ForeColor = Color.FromArgb(86, 96, 108);
        }
    }

    private async Task SourceSelectionChangedAsync()
    {
        CancelPreviewLoad();
        var front = SelectedScan(_frontPicker);
        var back = SelectedScan(_backPicker);
        SetNameSource(front is not null && back is not null && !SameScan(front, back) ? front : null);
        if (front is not null && back is not null && SameScan(front, back))
        {
            ClearPageOrder(clearPreviews: true);
            SetStatus("Choose two different source scans.", isError: true);
            _publishButton.Enabled = false;
            return;
        }

        ClearPageOrder(clearPreviews: true);

        if (front is null || back is null)
        {
            _publishButton.Enabled = false;
            return;
        }

        foreach (var pageNumber in Enumerable.Range(1, front.PageCount))
        {
            _pageOrder.Add(new PageRef(false, pageNumber));
        }
        foreach (var pageNumber in Enumerable.Range(1, back.PageCount))
        {
            _pageOrder.Add(new PageRef(true, pageNumber));
        }

        UpdatePublishButton();
        SetStatus("Drag thumbnails into the required final reading order.");
        RebuildTiles();
        await StartPreviewLoadAsync(front, back);
    }

    private async Task StartPreviewLoadAsync(ScanFile front, ScanFile back)
    {
        var previewVersion = Interlocked.Increment(ref _previewVersion);
        _previewCancellation?.Cancel();
        _previewCancellation?.Dispose();
        _previewCancellation = new CancellationTokenSource();
        var orderSnapshot = _pageOrder.ToArray();
        await LoadPreviewsAsync(front, back, orderSnapshot, previewVersion, _previewCancellation.Token);
    }

    private async Task LoadPreviewsAsync(ScanFile front, ScanFile back, IReadOnlyList<PageRef> orderSnapshot, int previewVersion, CancellationToken cancellationToken)
    {
        try
        {
            var previews = await PdfThumbnailRenderer.RenderAsync(
                Path.Combine(_workspace.Inbox, front.Name),
                Path.Combine(_workspace.Inbox, back.Name),
                orderSnapshot,
                cancellationToken);
            if (IsDisposed || previewVersion != _previewVersion || cancellationToken.IsCancellationRequested)
            {
                previews.Dispose();
                return;
            }

            for (var index = 0; index < orderSnapshot.Count && index < previews.Images.Count; index++)
            {
                if (previews.Images[index] is { } image)
                {
                    if (_previewCache.Remove(orderSnapshot[index], out var prior)) prior.Dispose();
                    _previewCache.Add(orderSnapshot[index], image);
                    previews.Images[index] = null;
                }
            }
            foreach (PageTile tile in _pages.Controls)
                if (_previewCache.TryGetValue(tile.Page, out var image)) tile.SetPreview(new Bitmap(image));
        }
        catch (OperationCanceledException)
        {
            // A different source selection superseded this render.
        }
        catch (Exception)
        {
            SetStatus("Previews are unavailable, but page order can still be reviewed and published.");
        }
    }

    private void RebuildTiles()
    {
        _pages.SuspendLayout();
        try
        {
            DisposeTiles();
            foreach (var page in _pageOrder)
            {
                var tile = new PageTile(page, _zoom.Value)
                {
                    Margin = new Padding(8),
                };
                tile.DragStarted += OnTileDragStarted;
                EnablePageDrop(tile);
                foreach (Control child in tile.Controls) EnablePageDrop(child);
                tile.PreviewRequested += async (_, selectedPage) => await ShowFullPageAsync(selectedPage);
                if (_previewCache.TryGetValue(page, out var image)) tile.SetPreview(new Bitmap(image));
                _pages.Controls.Add(tile);
            }
        }
        finally
        {
            _pages.ResumeLayout();
        }
    }

    private void OnTileDragStarted(object? sender, PageRef page)
    {
        if (sender is PageTile tile)
        {
            _draggedPage = page;
            try
            {
                using var preview = tile.CreateDragImage(out var cursorOffset);
                tile.DoDragDrop(new DataObject(DataFormats.UnicodeText, "PDF Manager page"), DragDropEffects.Move,
                    preview, cursorOffset, useDefaultDragImage: false);
            }
            finally
            {
                _draggedPage = null;
                ShowInsertionMarker(Rectangle.Empty);
            }
        }
    }

    private void EnablePageDrop(Control control)
    {
        control.AllowDrop = true;
        control.DragEnter += OnPageDragOver;
        control.DragOver += OnPageDragOver;
        control.DragLeave += (_, _) => ShowInsertionMarker(Rectangle.Empty);
        control.DragDrop += OnPageDrop;
    }

    private PageInsertion LocateInsertion(DragEventArgs e) =>
        PageInsertion.At(_pages.Controls.Cast<Control>().Select(tile => tile.Bounds).ToArray(),
            _pages.PointToClient(new Point(e.X, e.Y)));

    private void OnPageDragOver(object? sender, DragEventArgs e)
    {
        e.Effect = _draggedPage.HasValue ? e.AllowedEffect & DragDropEffects.Move : DragDropEffects.None;
        if (e.Effect == DragDropEffects.Move) e.DropImageType = DropImageType.Move;
        ShowInsertionMarker(e.Effect == DragDropEffects.Move ? LocateInsertion(e).Marker : Rectangle.Empty);
    }

    private void ShowInsertionMarker(Rectangle marker)
    {
        if (marker == _insertionMarker) return;
        var previous = _insertionMarker;
        _insertionMarker = marker;
        if (!previous.IsEmpty) _pages.Invalidate(previous);
        if (!marker.IsEmpty) _pages.Invalidate(marker);
    }

    private void OnPageDrop(object? sender, DragEventArgs e)
    {
        if (_draggedPage is not { } dragged) return;
        var source = _pageOrder.IndexOf(dragged);
        if (source < 0) return;
        var destination = LocateInsertion(e).DestinationAfterRemoving(source);
        e.Effect = DragDropEffects.Move;
        ShowInsertionMarker(Rectangle.Empty);
        if (destination == source) return;

        SaveUndoState();
        _pageOrder.RemoveAt(source);
        _pageOrder.Insert(destination, dragged);
        _pages.Controls.SetChildIndex(_pages.Controls[source], destination);
    }

    private void SaveUndoState()
    {
        _undoHistory.Add([.. _pageOrder]);
        _undoButton.Enabled = true;
    }

    private void UndoOrder()
    {
        if (_undoHistory.Count == 0)
        {
            return;
        }
        _pageOrder.Clear();
        _pageOrder.AddRange(_undoHistory[^1]);
        _undoHistory.RemoveAt(_undoHistory.Count - 1);
        _undoButton.Enabled = _undoHistory.Count > 0;
        RebuildTiles();
    }

    private void SwapSources()
    {
        (_frontPicker.SelectedItem, _backPicker.SelectedItem) = (_backPicker.SelectedItem, _frontPicker.SelectedItem);
    }

    private async Task PublishAsync()
    {
        if (_publishing)
        {
            return;
        }
        var front = SelectedScan(_frontPicker);
        var back = SelectedScan(_backPicker);
        if (front is null || back is null || SameScan(front, back))
        {
            SetStatus("Select two different source scans before publishing.", isError: true);
            return;
        }

        var outputName = _outputName.Text.Trim();
        if (outputName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            outputName = outputName[..^4].TrimEnd();
        if (outputName.Length == 0)
        {
            SetStatus("Enter the final filename before publishing.", isError: true);
            _outputName.Focus();
            return;
        }
        _publishing = true;
        SetBusy(true, "Publishing final PDF…");
        try
        {
            var pages = _pageOrder.ToArray();
            var output = await Task.Run(() => Publication.Finish(_workspace, front, back, pages, outputName));
            await ReloadAsync();
            SetStatus($"Published {Path.GetFileName(output)}. Both scans were moved to Procesados.");
        }
        catch (ArgumentException exception) when (exception.ParamName == "outputBaseName")
        {
            SetStatus("Choose a valid Windows filename without slashes or reserved characters.", isError: true);
        }
        catch (Exception exception)
        {
            ShowError("Publication did not complete. Review the inbox and Procesados folders before trying again.", exception);
        }
        finally
        {
            _publishing = false;
            SetBusy(false, null);
        }
    }

    private void SetBusy(bool busy, string? message)
    {
        UseWaitCursor = busy;
        _reloadButton.Enabled = !busy;
        _frontPicker.Enabled = !busy;
        _backPicker.Enabled = !busy;
        _swapButton.Enabled = !busy;
        _undoButton.Enabled = !busy && _undoHistory.Count > 0;
        _outputName.Enabled = !_publishing && _nameFront is not null;
        UpdatePublishButton();
        if (message is not null)
        {
            SetStatus(message);
        }
    }

    private void UpdatePublishButton() =>
        _publishButton.Enabled = _reloadButton.Enabled && !_publishing && _pageOrder.Count > 0 &&
            _nameFront is not null && !string.IsNullOrWhiteSpace(_outputName.Text);

    private void SetNameSource(ScanFile? front)
    {
        if (SameIdentity(_nameFront, front)) return;
        _nameFront = front;
        _nameRead?.Cancel();
        _nameRead = null;
        _outputName.Clear();
        _nameEdited = false;
        _outputName.Enabled = front is not null && !_publishing;
        _outputName.PlaceholderText = front is null
            ? "Select the two scans to name the final PDF."
            : "Reading the name on page 1… You can also type it here.";
        if (front is not null)
        {
            _nameRead = new CancellationTokenSource();
            _ = SuggestOutputNameAsync(front, _nameRead);
        }
    }

    private async Task SuggestOutputNameAsync(ScanFile front, CancellationTokenSource read)
    {
        using (read)
        {
            string? suggestion = null;
            try
            {
                var path = Path.Combine(_workspace.Inbox, front.Name);
                suggestion = await Task.Run(() => IdentityNameReader.ReadAsync(path, read.Token), read.Token);
            }
            catch (OperationCanceledException) when (read.IsCancellationRequested) { }
            catch (Exception) { /* An unreadable cover can still be named manually. */ }
            finally
            {
                if (_nameRead == read) _nameRead = null;
            }
            if (read.IsCancellationRequested || IsDisposed || Disposing || !SameIdentity(_nameFront, front)) return;
            _outputName.PlaceholderText = "Enter the name shown on page 1.";
            if (!_nameEdited && !string.IsNullOrWhiteSpace(suggestion))
                _outputName.Text = suggestion;
        }
    }

    private void SetStatus(string message, bool isError = false)
    {
        _statusLabel.Text = message;
        _statusLabel.ForeColor = isError ? Color.FromArgb(176, 37, 30) : Color.FromArgb(86, 96, 108);
    }

    private void ShowError(string message, Exception exception)
    {
        SetStatus(message, isError: true);
        MessageBox.Show(this, $"{message}\n\n{exception.Message}", "PDF Manager", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private static ScanFile? SelectedScan(ComboBox picker) => picker.SelectedItem as ScanFile;

    private static bool SameScan(ScanFile left, ScanFile right) => SameIdentity(left, right);

    private static bool SameIdentity(ScanFile? left, ScanFile? right) => left is not null && right is not null &&
        string.Equals(left.Name, right.Name, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(left.Sha256, right.Sha256, StringComparison.OrdinalIgnoreCase);

    private static bool SameCatalog(IReadOnlyList<ScanFile> left, IReadOnlyList<ScanFile> right) =>
        left.Count == right.Count && left.Zip(right).All(pair => SameIdentity(pair.First, pair.Second));

    private IReadOnlyList<ScanFile> ListScans()
    {
        ScanCatalog catalog;
        lock (_catalogLock)
        {
            catalog = _catalog ??= new ScanCatalog(_workspace);
        }
        return catalog.List();
    }

    private static void SelectScan(ComboBox picker, ScanFile? expected)
    {
        picker.SelectedIndex = -1;
        if (expected is null)
        {
            return;
        }
        for (var index = 0; index < picker.Items.Count; index++)
        {
            if (picker.Items[index] is ScanFile scan &&
                string.Equals(scan.Name, expected.Name, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(scan.Sha256, expected.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                picker.SelectedIndex = index;
                return;
            }
        }
    }

    private void ClearPageOrder(bool clearPreviews)
    {
        _undoHistory.Clear();
        _pageOrder.Clear();
        _undoButton.Enabled = false;
        DisposeTiles();
        if (clearPreviews)
        {
            foreach (var image in _previewCache.Values) image.Dispose();
            _previewCache.Clear();
        }
    }

    private void ApplySelectedSuggestion()
    {
        if (_settingSourcePickers || _suggestedPairPicker.SelectedItem is not SuggestedPairItem { Pair: var pair }) return;
        _settingSourcePickers = true;
        try
        {
            SelectScan(_frontPicker, pair.Front);
            SelectScan(_backPicker, pair.Back);
        }
        finally
        {
            _settingSourcePickers = false;
        }
        _ = SourceSelectionChangedAsync();
    }

    private void DisposeTiles()
    {
        while (_pages.Controls.Count > 0) _pages.Controls[^1].Dispose();
    }

    private void CancelPreviewLoad()
    {
        Interlocked.Increment(ref _previewVersion);
        _previewCancellation?.Cancel();
        _previewCancellation?.Dispose();
        _previewCancellation = null;
    }

    private async Task ShowFullPageAsync(PageRef page)
    {
        var source = page.IsBack ? SelectedScan(_backPicker) : SelectedScan(_frontPicker);
        if (source is null) return;
        try
        {
            UseWaitCursor = true;
            var image = await PdfThumbnailRenderer.RenderFullPageAsync(Path.Combine(_workspace.Inbox, source.Name), page.Number, CancellationToken.None);
            var currentSource = page.IsBack ? SelectedScan(_backPicker) : SelectedScan(_frontPicker);
            if (IsDisposed || !SameIdentity(source, currentSource))
            {
                image.Dispose();
                return;
            }
            using var preview = new PagePreviewForm(image, $"{(page.IsBack ? "Reverse" : "Front")} — page {page.Number}");
            preview.ShowDialog(this);
        }
        catch (Exception exception)
        {
            ShowError("This page could not be rendered for inspection.", exception);
        }
        finally
        {
            if (!IsDisposed) UseWaitCursor = false;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            CancelPreviewLoad();
            foreach (var image in _previewCache.Values) image.Dispose();
            _previewCache.Clear();
        }
        base.Dispose(disposing);
    }

    private sealed record SuggestedPairItem(ScanPair Pair)
    {
        public string DisplayName => $"{Pair.Front.Name}  +  {Pair.Back.Name}";
    }
}
