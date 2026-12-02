namespace PdfManager.Desktop;

internal sealed class PagePreviewForm : Form
{
    private readonly Image _image;
    private readonly Panel _viewport = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Color.FromArgb(42, 45, 52) };
    private readonly PictureBox _picture = new() { SizeMode = PictureBoxSizeMode.Normal };

    public PagePreviewForm(Image image, string title)
    {
        _image = image;
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(720, 560);
        Size = new Size(980, 760);
        _picture.Image = image;
        _viewport.Controls.Add(_picture);

        var toolbar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };
        var fit = new ToolStripButton("Fit to window");
        var actual = new ToolStripButton("Actual size");
        fit.Click += (_, _) => FitImage();
        actual.Click += (_, _) => ShowActualSize();
        toolbar.Items.Add(fit);
        toolbar.Items.Add(actual);
        toolbar.Items.Add(new ToolStripLabel("Double-click a thumbnail to inspect the original page."));

        Controls.Add(_viewport);
        Controls.Add(toolbar);
        toolbar.Dock = DockStyle.Top;
        Shown += (_, _) => FitImage();
        _viewport.Resize += (_, _) => FitImage();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _image.Dispose();
        base.Dispose(disposing);
    }

    private void FitImage()
    {
        if (_viewport.ClientSize.Width <= 0 || _viewport.ClientSize.Height <= 0) return;
        var ratio = Math.Min((double)_viewport.ClientSize.Width / _image.Width, (double)_viewport.ClientSize.Height / _image.Height);
        ratio = Math.Min(1, ratio);
        _picture.Size = new Size(Math.Max(1, (int)(_image.Width * ratio)), Math.Max(1, (int)(_image.Height * ratio)));
        _picture.Location = new Point(Math.Max(0, (_viewport.ClientSize.Width - _picture.Width) / 2), Math.Max(0, (_viewport.ClientSize.Height - _picture.Height) / 2));
    }

    private void ShowActualSize()
    {
        _picture.Size = _image.Size;
        _picture.Location = Point.Empty;
    }
}
