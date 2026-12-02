using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using PdfManager.Core;

namespace PdfManager.Desktop;

internal sealed class PageTile : UserControl
{
    private readonly PictureBox _preview = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
    private readonly Label _caption = new() { Dock = DockStyle.Bottom, Height = 25, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI Semibold", 8.5F) };
    private readonly Label _side = new() { Dock = DockStyle.Top, Height = 22, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 8F) };
    private Point _dragOrigin;

    public PageTile(PageRef page, int zoom)
    {
        Page = page;
        BackColor = page.IsBack ? Color.FromArgb(248, 242, 255) : Color.FromArgb(240, 247, 255);
        BorderStyle = BorderStyle.FixedSingle;
        Width = Math.Max(120, zoom + 50);
        Height = Math.Max(170, zoom + 105);
        _caption.Text = $"Página {page.Number}";
        _side.Text = page.IsBack ? "REVERSO" : "FRENTE";
        _side.ForeColor = page.IsBack ? Color.FromArgb(105, 65, 162) : Color.FromArgb(31, 87, 154);
        Controls.Add(_preview);
        Controls.Add(_caption);
        Controls.Add(_side);

        WireDrag(this);
        WireDrag(_preview);
        WireDrag(_caption);
        WireDrag(_side);
        WirePreview(this);
        WirePreview(_preview);
        WirePreview(_caption);
        WirePreview(_side);
    }

    public PageRef Page { get; }

    public event EventHandler<PageRef>? DragStarted;

    public event EventHandler<PageRef>? PreviewRequested;

    public void SetPreview(Image? image)
    {
        var previous = _preview.Image;
        _preview.Image = image;
        previous?.Dispose();
    }

    public Bitmap CreateDragImage(out Point cursorOffset)
    {
        // GDI controls paint opaque RGB; apply the opacity once to the finished tile.
        using var snapshot = new Bitmap(Width, Height, PixelFormat.Format24bppRgb);
        DrawToBitmap(snapshot, new Rectangle(Point.Empty, Size));
        int height = Math.Min(Height, Math.Min(240, LogicalToDeviceUnits(160)));
        int width = Math.Max(1, Width * height / Height);
        var pointer = PointToClient(_dragOrigin);
        cursorOffset = new Point(Math.Clamp(pointer.X * width / Width, 0, width - 1),
            Math.Clamp(pointer.Y * height / Height, 0, height - 1));

        using var opacity = new ImageAttributes();
        opacity.SetColorMatrix(new ColorMatrix { Matrix33 = 0.62f });
        var image = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(image);
        graphics.CompositingMode = CompositingMode.SourceCopy;
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.DrawImage(snapshot, new Rectangle(Point.Empty, image.Size), 0, 0, Width, Height, GraphicsUnit.Pixel, opacity);
        return image;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _preview.Image?.Dispose();
        }
        base.Dispose(disposing);
    }

    private void WireDrag(Control control)
    {
        control.MouseDown += (_, eventArgs) => _dragOrigin = control.PointToScreen(eventArgs.Location);
        control.MouseMove += (_, eventArgs) =>
        {
            if (eventArgs.Button != MouseButtons.Left) return;
            var pointer = control.PointToScreen(eventArgs.Location);
            if (Math.Abs(pointer.X - _dragOrigin.X) + Math.Abs(pointer.Y - _dragOrigin.Y) > 5)
            {
                DragStarted?.Invoke(this, Page);
            }
        };
    }

    private void WirePreview(Control control) => control.DoubleClick += (_, _) => PreviewRequested?.Invoke(this, Page);
}
