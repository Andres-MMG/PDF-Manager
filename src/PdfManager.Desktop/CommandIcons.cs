using System.Drawing.Text;

namespace PdfManager.Desktop;

internal static class CommandIcons
{
    internal const char Refresh = '\uE72C', Swap = '\uE8AB', Undo = '\uE7A7', Save = '\uE74E';
    internal const char Settings = '\uE713', Folder = '\uED25', ZoomOut = '\uE71F', ZoomIn = '\uE8A3';
    internal const char Fit = '\uE73F', ActualSize = '\uE740';

    internal static void Style(Button button, char glyph, bool primary = false)
    {
        button.TextImageRelation = TextImageRelation.ImageBeforeText;
        button.Padding = new Padding(8, 4, 8, 4);
        button.FlatStyle = FlatStyle.Flat;
        var accent = Color.FromArgb(18, 87, 105);
        void UpdateAppearance()
        {
            bool highlight = primary && button.Enabled && !SystemInformation.HighContrast;
            button.BackColor = highlight ? accent : SystemColors.Window;
            button.ForeColor = highlight ? Color.White : SystemColors.WindowText;
            button.FlatAppearance.BorderColor = highlight ? accent : SystemColors.ControlDark;
            button.FlatAppearance.MouseOverBackColor = highlight ? Color.FromArgb(14, 74, 91) : SystemColors.ControlLight;
            button.FlatAppearance.MouseDownBackColor = highlight ? Color.FromArgb(10, 63, 77) : SystemColors.Control;
            var previous = button.Image;
            button.Image = Render(glyph, button.ForeColor, button.DeviceDpi);
            previous?.Dispose();
        }
        UpdateAppearance();
        button.DpiChangedAfterParent += (_, _) => UpdateAppearance();
        if (primary) button.EnabledChanged += (_, _) => UpdateAppearance();
        button.Disposed += (_, _) => button.Image?.Dispose();
    }

    internal static void Style(ToolStrip strip, ToolStripButton button, char glyph)
    {
        button.DisplayStyle = ToolStripItemDisplayStyle.ImageAndText;
        button.ImageScaling = ToolStripItemImageScaling.None;
        button.Padding = new Padding(3, 2, 3, 2);
        void UpdateImage()
        {
            var previous = button.Image;
            button.Image = Render(glyph, SystemColors.ControlText, strip.DeviceDpi);
            previous?.Dispose();
        }
        UpdateImage();
        strip.DpiChangedAfterParent += (_, _) => UpdateImage();
        button.Disposed += (_, _) => button.Image?.Dispose();
    }

    private static Bitmap Render(char glyph, Color color, int dpi)
    {
        int size = (int)Math.Round(18 * dpi / 96d);
        var image = new Bitmap(size, size);
        using var graphics = Graphics.FromImage(image);
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var font = new Font("Segoe MDL2 Assets", size - 2, FontStyle.Regular, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(color);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        graphics.DrawString(glyph.ToString(), font, brush, new RectangleF(0, 0, size, size), format);
        return image;
    }
}
