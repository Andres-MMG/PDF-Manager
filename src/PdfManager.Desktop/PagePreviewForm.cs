using System.Drawing.Drawing2D;

namespace PdfManager.Desktop;

internal sealed class PagePreviewForm : Form
{
    private const double ZoomStep = 1.25;
    private readonly Image _image;
    private readonly PreviewViewport _view;
    private readonly PageCanvas _canvas = new();
    private readonly ToolStripButton _zoomOut = new("Alejar");
    private readonly ToolStripButton _zoomIn = new("Acercar");
    private readonly ToolStripDropDownButton _percentage = new()
    {
        AccessibleName = "Nivel de zoom", DisplayStyle = ToolStripItemDisplayStyle.Text,
        ToolTipText = "Seleccionar un porcentaje de zoom"
    };
    private Point? _dragPoint;

    public PagePreviewForm(Image image, string title)
    {
        _image = image;
        _view = new PreviewViewport(image.Size);
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(540, 400);
        Size = new Size(980, 760);

        var toolbar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Dock = DockStyle.Top, AccessibleName = "Controles del visor" };
        var fit = new ToolStripButton("Ajustar a la ventana");
        var actual = new ToolStripButton("Tamaño real") { ToolTipText = "Mostrar al 100 %" };
        CommandIcons.Style(toolbar, _zoomOut, CommandIcons.ZoomOut);
        CommandIcons.Style(toolbar, _zoomIn, CommandIcons.ZoomIn);
        CommandIcons.Style(toolbar, fit, CommandIcons.Fit);
        CommandIcons.Style(toolbar, actual, CommandIcons.ActualSize);
        foreach (int percent in new[] { 25, 50, 75, 100, 150, 200, 400 })
        {
            var item = new ToolStripMenuItem($"{percent} %") { Tag = percent };
            item.Click += (_, _) => ZoomTo(percent / 100d, CanvasCenter);
            _percentage.DropDownItems.Add(item);
        }
        _zoomOut.Click += (_, _) => ZoomTo(_view.Zoom / ZoomStep, CanvasCenter);
        _zoomIn.Click += (_, _) => ZoomTo(_view.Zoom * ZoomStep, CanvasCenter);
        fit.Click += (_, _) => { _view.Fit(); UpdateView(); };
        actual.Click += (_, _) => ZoomTo(1, CanvasCenter);
        toolbar.Items.AddRange([_zoomOut, _percentage, _zoomIn, new ToolStripSeparator(), fit, actual,
            new ToolStripSeparator(), new ToolStripLabel("Arrastre la hoja ampliada para moverla.")]);

        _canvas.Resize += (_, _) => { _view.Resize(_canvas.ClientSize); UpdateView(); };
        _canvas.Paint += (_, e) =>
        {
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
            e.Graphics.DrawImage(_image, _view.PageBounds, new RectangleF(0, 0, _image.Width, _image.Height), GraphicsUnit.Pixel);
        };
        _canvas.MouseWheel += (_, e) => ZoomTo(_view.Zoom * Math.Pow(ZoomStep, (double)e.Delta / SystemInformation.MouseWheelScrollDelta), e.Location);
        _canvas.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            _canvas.Focus();
            if (!_view.CanPan) return;
            _dragPoint = e.Location;
            _canvas.Capture = true;
            _canvas.Cursor = Cursors.SizeAll;
        };
        _canvas.MouseMove += (_, e) =>
        {
            if (_dragPoint is not { } previous) return;
            _view.PanBy(e.X - previous.X, e.Y - previous.Y);
            _dragPoint = e.Location;
            _canvas.Invalidate();
        };
        _canvas.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) _canvas.Capture = false; };
        _canvas.MouseCaptureChanged += (_, _) =>
        {
            if (_canvas.Capture) return;
            _dragPoint = null;
            UpdateView();
        };
        Controls.Add(_canvas);
        Controls.Add(toolbar);
        Shown += (_, _) => { _view.Resize(_canvas.ClientSize); UpdateView(); _canvas.Focus(); };
    }

    private Point CanvasCenter => new(_canvas.ClientSize.Width / 2, _canvas.ClientSize.Height / 2);

    private void ZoomTo(double zoom, Point anchor)
    {
        _view.ZoomTo(zoom, anchor);
        UpdateView();
    }

    private void UpdateView()
    {
        _zoomOut.Enabled = _view.Zoom > PreviewViewport.MinimumZoom;
        _zoomIn.Enabled = _view.Zoom < PreviewViewport.MaximumZoom;
        _percentage.Text = $"{_view.Zoom * 100:0} %";
        foreach (ToolStripMenuItem item in _percentage.DropDownItems)
            item.Checked = Math.Abs(_view.Zoom * 100 - (int)item.Tag!) < 0.01;
        if (_dragPoint is null) _canvas.Cursor = _view.CanPan ? Cursors.Hand : Cursors.Default;
        _canvas.Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _image.Dispose();
        base.Dispose(disposing);
    }

    private sealed class PageCanvas : Control
    {
        public PageCanvas()
        {
            Dock = DockStyle.Fill;
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.FromArgb(42, 45, 52);
            AccessibleName = "Vista de la página";
            AccessibleRole = AccessibleRole.Graphic;
            TabStop = true;
        }
    }
}
