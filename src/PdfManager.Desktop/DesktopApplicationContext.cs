using PdfManager.Core;

namespace PdfManager.Desktop;

internal sealed class DesktopApplicationContext : ApplicationContext
{
    private readonly NotifyIcon _trayIcon;
    private readonly ScannerFolderSettings _settings;
    private ScanWorkspace _workspace;
    private int _thumbnailSize;
    private ReviewForm _form;
    private readonly System.Windows.Forms.Timer _folderTimer = new() { Interval = 5000 };
    private bool _configuring;
    private bool _exiting;
    private bool _started;

    public DesktopApplicationContext(ScannerFolderSettings settings, bool startInTray)
    {
        _settings = settings;
        _workspace = settings.Read();
        _thumbnailSize = ThumbnailPreferences.Read();
        _form = CreateReviewForm();
        _folderTimer.Tick += (_, _) => FollowConfiguredFolder();
        _folderTimer.Start();

        var menu = new ContextMenuStrip();
        menu.Items.Add("Abrir ficha", null, (_, _) => ShowReview());
        menu.Items.Add("Actualizar", null, async (_, _) => await _form.ReloadAsync());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Salir", null, (_, _) => ExitApplication());

        _trayIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "PDF Manager",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _trayIcon.DoubleClick += (_, _) => ShowReview();

        if (startInTray)
        {
            EventHandler? startOnIdle = null;
            startOnIdle = async (_, _) =>
            {
                Application.Idle -= startOnIdle;
                _started = true;
                await _form.ReloadAsync();
            };
            Application.Idle += startOnIdle;
        }
        else
        {
            _form.Show();
            _started = true;
            _ = _form.ReloadAsync();
        }
    }

    private ReviewForm CreateReviewForm()
    {
        var form = new ReviewForm(_workspace, _thumbnailSize);
        form.FormClosing += OnFormClosing;
        form.Resize += OnFormResize;
        form.SettingsRequested += OpenSettings;
        return form;
    }

    private void OpenSettings(object? sender, EventArgs args)
    {
        if (_configuring) return;
        _configuring = true;
        try { EditSettings(); }
        finally { _configuring = false; }
    }

    private void EditSettings()
    {
        ScanWorkspace effective;
        try { effective = _settings.Read(); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            MessageBox.Show(_form, "No se pudo leer la configuración de la carpeta vigilada.", "Configuración",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        ScanWorkspace next = _workspace;
        using var dialog = new SettingsForm(effective.Inbox, _thumbnailSize, _settings.IsMachineWide, ApplyAsync);
        if (dialog.ShowDialog(_form) != DialogResult.OK) return;
        if (!SameFolder(next, _workspace)) SwitchWorkspace(next);

        async Task<bool> ApplyAsync(IWin32Window owner, string path, int size)
        {
            if (!Path.IsPathFullyQualified(path))
                throw new InvalidOperationException("Escriba la ruta completa de una carpeta local o selecciónela con Examinar.");

            var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            bool changeFolder = !string.Equals(_workspace.Inbox, normalized, StringComparison.OrdinalIgnoreCase);
            if (changeFolder && !Directory.Exists(normalized))
                throw new InvalidOperationException("Seleccione una carpeta existente. Puede crearla desde Examinar.");
            if (changeFolder && _form.HasDraftEdits && MessageBox.Show(owner,
                "Hay cambios sin guardar en esta ficha. Si cambia de carpeta, se perderán el orden o el nombre que editó. Los PDF seguirán en la carpeta anterior. ¿Desea cambiar de carpeta?",
                "Cambiar carpeta vigilada", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;

            next = await _settings.ChangeAsync(normalized);
            if (size != _thumbnailSize)
            {
                try { ThumbnailPreferences.Save(size); }
                catch (Exception error) when (changeFolder && (error is IOException or UnauthorizedAccessException))
                {
                    MessageBox.Show(owner, "Se cambió la carpeta vigilada. El tamaño de las miniaturas se aplicará solo durante esta sesión porque no se pudo guardar la preferencia.",
                        "Configuración", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                _thumbnailSize = size;
                if (!changeFolder) _form.SetThumbnailSize(size);
            }
            return true;
        }
    }

    private static bool SameFolder(ScanWorkspace first, ScanWorkspace second) =>
        string.Equals(first.Inbox, second.Inbox, StringComparison.OrdinalIgnoreCase);

    private bool FollowConfiguredFolder()
    {
        if (_exiting || _configuring || !_form.Visible || !_form.CanFollowFolderChange) return false;
        ScanWorkspace current;
        try { current = _settings.Read(); }
        catch (Exception error) when (error is not OutOfMemoryException) { return false; }
        if (SameFolder(_workspace, current)) return false;
        if (_form.HasDraftEdits)
        {
            _form.NotifyFolderChanged();
            return false;
        }
        if (Application.OpenForms.Cast<Form>().Any(f => f.Modal && f.Visible)) return false;
        SwitchWorkspace(current);
        return true;
    }

    private void SwitchWorkspace(ScanWorkspace next)
    {
        var previous = _form;
        _workspace = next;
        _form = CreateReviewForm();
        _form.StartPosition = FormStartPosition.Manual;
        _form.Bounds = previous.WindowState == FormWindowState.Normal ? previous.Bounds : previous.RestoreBounds;
        _form.WindowState = previous.WindowState;
        previous.FormClosing -= OnFormClosing;
        previous.Close();
        previous.Dispose();
        _form.Show();
        _ = _form.ReloadAsync();
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs eventArgs)
    {
        if (_exiting || eventArgs.CloseReason == CloseReason.WindowsShutDown)
        {
            return;
        }

        eventArgs.Cancel = true;
        _form.Hide();
        _trayIcon.ShowBalloonTip(1500, "PDF Manager", "Puede volver a abrir la ficha desde este icono.", ToolTipIcon.Info);
    }

    private void OnFormResize(object? sender, EventArgs eventArgs)
    {
        if (_form.WindowState == FormWindowState.Minimized)
        {
            _form.Hide();
        }
    }

    private void ShowReview()
    {
        _form.Show();
        _form.WindowState = FormWindowState.Normal;
        _form.Activate();
        if (_started && !FollowConfiguredFolder()) _ = _form.ReloadAsync();
    }

    private void ExitApplication()
    {
        _exiting = true;
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _form.Close();
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _folderTimer.Dispose();
            _trayIcon.Dispose();
            _form.Dispose();
        }

        base.Dispose(disposing);
    }
}
