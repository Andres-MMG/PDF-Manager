using PdfManager.Core;

namespace PdfManager.Desktop;

internal sealed class DesktopApplicationContext : ApplicationContext
{
    private readonly NotifyIcon _trayIcon;
    private readonly ReviewForm _form;
    private bool _exiting;
    private bool _started;

    public DesktopApplicationContext(ScanWorkspace workspace, bool startInTray)
    {
        _form = new ReviewForm(workspace);
        _form.FormClosing += OnFormClosing;
        _form.Resize += OnFormResize;

        var menu = new ContextMenuStrip();
        menu.Items.Add("Open review", null, (_, _) => ShowReview());
        menu.Items.Add("Refresh", null, async (_, _) => await _form.ReloadAsync());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApplication());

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

    private void OnFormClosing(object? sender, FormClosingEventArgs eventArgs)
    {
        if (_exiting || eventArgs.CloseReason == CloseReason.WindowsShutDown)
        {
            return;
        }

        eventArgs.Cancel = true;
        _form.Hide();
        _trayIcon.ShowBalloonTip(1500, "PDF Manager", "Still available in the notification area.", ToolTipIcon.Info);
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
        if (_started) _ = _form.ReloadAsync();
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
            _trayIcon.Dispose();
            _form.Dispose();
        }

        base.Dispose(disposing);
    }
}
