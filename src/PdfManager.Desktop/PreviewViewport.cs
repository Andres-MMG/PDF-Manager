using System.Drawing;

namespace PdfManager.Desktop;

internal sealed class PreviewViewport(Size imageSize)
{
    public const double MinimumZoom = 0.05;
    public const double MaximumZoom = 4;
    private Size _viewport;
    private PointF _origin;
    private bool _fit = true;

    public double Zoom { get; private set; } = 1;
    public RectangleF PageBounds => new(_origin.X, _origin.Y, (float)(imageSize.Width * Zoom), (float)(imageSize.Height * Zoom));
    public bool CanPan => PageBounds.Width > _viewport.Width || PageBounds.Height > _viewport.Height;

    public void Resize(Size size)
    {
        if (size.Width <= 0 || size.Height <= 0) return;
        var oldSize = _viewport;
        _viewport = size;
        if (_fit) Fit();
        else PanBy((size.Width - oldSize.Width) / 2f, (size.Height - oldSize.Height) / 2f);
    }

    public void Fit()
    {
        _fit = true;
        if (_viewport.IsEmpty) return;
        Zoom = Math.Min(1d, Math.Min((double)_viewport.Width / imageSize.Width, (double)_viewport.Height / imageSize.Height));
        Position(0, 0);
    }

    public void ZoomTo(double zoom, Point anchor)
    {
        _fit = false;
        double previous = Zoom;
        Zoom = Math.Clamp(zoom, MinimumZoom, MaximumZoom);
        double ratio = Zoom / previous;
        Position((float)(anchor.X - (anchor.X - _origin.X) * ratio),
                 (float)(anchor.Y - (anchor.Y - _origin.Y) * ratio));
    }

    public void PanBy(float dx, float dy) => Position(_origin.X + dx, _origin.Y + dy);

    private void Position(float x, float y)
    {
        var page = PageBounds.Size;
        _origin = new PointF(Constrain(x, _viewport.Width - page.Width), Constrain(y, _viewport.Height - page.Height));
    }

    private static float Constrain(float position, float freeSpace) =>
        freeSpace >= 0 ? freeSpace / 2 : Math.Clamp(position, freeSpace, 0);
}
