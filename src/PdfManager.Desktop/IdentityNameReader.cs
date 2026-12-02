using System.Runtime.InteropServices.WindowsRuntime;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using PdfManager.Core;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using Windows.Data.Pdf;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;
using Tesseract;

namespace PdfManager.Desktop;

public static class IdentityNameReader
{
    private const uint PreferredRasterWidth = 1656;

    public static async Task<string?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();

        string? textLayerName = TryReadTextLayer(path);
        if (textLayerName is not null) return textLayerName;

        try
        {
            return await ReadFromOcrAsync(path, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException and not StackOverflowException)
        {
            return null;
        }
    }

    private static string? TryReadTextLayer(string path)
    {
        try
        {
            using var document = UglyToad.PdfPig.PdfDocument.Open(path);
            if (document.NumberOfPages < 1) return null;
            return ChileanIdName.TryExtract(ContentOrderTextExtractor.GetText(document.GetPage(1)));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException)
        {
            return null;
        }
    }

    private static async Task<string?> ReadFromOcrAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StorageFile file = await StorageFile.GetFileFromPathAsync(path).AsTask(cancellationToken);
        var document = await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file).AsTask(cancellationToken);
        if (document.PageCount == 0) return null;

        OcrEngine? engine = CreateInstalledEngine();
        if (engine is null) return null;

        using var page = document.GetPage(0);
        using var stream = new InMemoryRandomAccessStream();
        double maximumDimension = OcrEngine.MaxImageDimension;
        double scale = Math.Min(PreferredRasterWidth / page.Size.Width, maximumDimension / Math.Max(page.Size.Width, page.Size.Height));
        var options = new PdfPageRenderOptions
        {
            DestinationWidth = Math.Max(1, (uint)Math.Round(page.Size.Width * scale)),
            DestinationHeight = Math.Max(1, (uint)Math.Round(page.Size.Height * scale))
        };
        await page.RenderToStreamAsync(stream, options).AsTask(cancellationToken);
        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(cancellationToken);
        using var bitmap = await decoder.GetSoftwareBitmapAsync().AsTask(cancellationToken);
        OcrResult result = await engine.RecognizeAsync(bitmap).AsTask(cancellationToken);
        string? labeled = ChileanIdName.TryExtract(string.Join(Environment.NewLine, result.Lines.Select(static line => line.Text)));
        if (labeled is not null) return labeled;

        var left = result.Lines.FirstOrDefault(line => line.Text.StartsWith("CEDULA DE", StringComparison.OrdinalIgnoreCase) ||
            line.Text.StartsWith("CÉDULA DE", StringComparison.OrdinalIgnoreCase));
        var right = result.Lines.FirstOrDefault(line => line.Text.StartsWith("REPUBLICA DE", StringComparison.OrdinalIgnoreCase) ||
            line.Text.StartsWith("REPÚBLICA DE", StringComparison.OrdinalIgnoreCase));
        if (left is null || right is null || !result.Lines.Any(l => l.Text.Contains("IDENTIDAD", StringComparison.OrdinalIgnoreCase))) return null;
        var title = right.Words[0].BoundingRect;
        double span = title.X - left.Words[0].BoundingRect.X;
        if (span < 65 || Math.Abs(title.Y - left.Words[0].BoundingRect.Y) > span * 0.15) return null;

        stream.Seek(0);
        using var rendered = new Bitmap(stream.AsStreamForRead());
        using var original = TryReadScanPixels(path, rendered.Size);
        var raster = original ?? rendered;
        float angle = (float)-(result.TextAngle ?? 0);
        using var aligned = new Bitmap(raster.Width, raster.Height, PixelFormat.Format24bppRgb);
        using (var graphics = Graphics.FromImage(aligned))
        {
            graphics.Clear(Color.White);
            graphics.TranslateTransform(raster.Width / 2f, raster.Height / 2f);
            graphics.RotateTransform(angle);
            graphics.TranslateTransform(-raster.Width / 2f, -raster.Height / 2f);
            graphics.DrawImageUnscaled(raster, 0, 0);
        }
        return ReadPrintedFields(aligned, raster, angle, title.X, title.Y, span, cancellationToken);
    }

    private static string? ReadPrintedFields(Bitmap sheet, Bitmap original, float angle, double x, double y, double span, CancellationToken cancellation)
    {
        using var reader = new TesseractEngine(Path.Combine(AppContext.BaseDirectory, "OcrModels"), "spa", EngineMode.LstmOnly);
        var machineLines = new HashSet<string>(StringComparer.Ordinal);
        foreach (var region in FindMachineNameRows(sheet, span))
        {
            foreach (int thinning in new[] { 0, 1, 2 })
            {
                cancellation.ThrowIfCancellationRequested();
                AddMachineLines(ReadLine(reader, original, angle, region, 420 / span, thinning), machineLines);
            }
        }
        if (machineLines.Count == 0) return null;
        // On this Chilean card design the two titles establish the scale and origin of the printed fields.
        Rectangle Field(double dx, double dy, double width, double height) => Rectangle.Round(
            new RectangleF((float)(x + dx * span), (float)(y + dy * span), (float)(width * span), (float)(height * span)));
        var first = new HashSet<string>();
        var second = new HashSet<string>();
        var names = new List<string>();
        foreach (int thinning in new[] { 0, 1, 2 })
        {
            cancellation.ThrowIfCancellationRequested();
            first.Add(ReadField(Field(-0.012, 0.30, 0.75, 0.104), thinning));
            second.Add(ReadField(Field(-0.012, 0.395, 0.72, 0.105), thinning));
            names.Add(ReadField(Field(-0.012, 0.591, 1.35, 0.13), thinning));
        }
        var repeatedNames = names.GroupBy(v => v).Where(readings => readings.Count() >= 2);
        var suggestions = (from line in machineLines from a in first from b in second
                           from n in repeatedNames
                           select ChileanIdName.ConfirmPrintedName(line, a, b, n.Key))
                          .OfType<string>().Distinct().Take(2).ToArray();
        return suggestions.Length == 1 ? suggestions[0] : null;

        string ReadField(Rectangle region, int thinning)
        {
            string text = ReadLine(reader, original, angle, region, 420 / span, thinning);
            // Photocopies can include stray punctuation at the edge of a printed field. Keep every letter and digit.
            return Regex.Replace(text, @"^[^\p{L}\p{Nd}]+|[^\p{L}\p{Nd}]+$", "");
        }
    }

    private static Bitmap? TryReadScanPixels(string path, Size target)
    {
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(path);
        var page = pdf.GetPage(1);
        if (page.NumberOfImages != 1 || page.Rotation.Value != 0) return null;
        var image = page.GetImages().Single();
        if (image.WidthInSamples != target.Width || Math.Abs(image.HeightInSamples - target.Height) > 5 ||
            Math.Abs(image.BoundingBox.Width - page.Width) > 2 || Math.Abs(image.BoundingBox.Height - page.Height) > 2 ||
            !image.TryGetPng(out var png)) return null;
        using var buffer = new MemoryStream(png);
        using var decoded = new Bitmap(buffer);
        return new Bitmap(decoded);
    }

    private static List<Rectangle> FindMachineNameRows(Bitmap sheet, double span)
    {
        // TD1 prints three equally spaced, equally tall lines; the name occupies the third line.
        var result = new List<Rectangle>();
        var rows = new List<(int Top, int Height)>();
        int width = sheet.Width, pageHeight = sheet.Height;
        var data = sheet.LockBits(new Rectangle(0, 0, width, pageHeight), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            var row = new byte[data.Stride];
            int start = -1;
            for (int y = 0; y < pageHeight; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                int dark = 0;
                for (int x = 0; x < width; x++)
                    if (row[x * 3] < 128) dark++;
                if (dark >= span * 0.45)
                {
                    if (start < 0) start = y;
                    continue;
                }
                if (start < 0) continue;
                int height = y - start;
                if (height >= span * 0.05 && height <= span * 0.16) rows.Add((start, height));
                start = -1;
            }
        }
        finally { sheet.UnlockBits(data); }

        for (int i = 2; i < rows.Count && result.Count < 4; i++)
        {
            var (top, height) = rows[i];
            int gap = top - rows[i - 1].Top, priorGap = rows[i - 1].Top - rows[i - 2].Top;
            if (gap < span * 0.12 || gap > span * 0.22 || Math.Abs(gap - priorGap) > span * 0.03 ||
                Math.Abs(height - rows[i - 1].Height) > height / 3 || Math.Abs(height - rows[i - 2].Height) > height / 3) continue;
            int padding = Math.Max(3, height / 3);
            result.Add(new Rectangle(0, top - padding, sheet.Width, height + 2 * padding));
        }
        return result;
    }

    private static void AddMachineLines(string text, HashSet<string> candidates)
    {
        foreach (Match match in Regex.Matches(text.ToUpperInvariant(), "[A-Z<]{30,}"))
        {
            if (match.Length > 36 || !match.Value.Contains("<<", StringComparison.Ordinal)) continue;
            for (int offset = 0; offset <= match.Length - 30; offset++)
                candidates.Add(match.Value.Substring(offset, 30));
        }
    }

    private static string ReadLine(TesseractEngine reader, Bitmap source, float angle, Rectangle region, double scale, int thinning)
    {
        if (region.Width <= 0 || region.Height <= 0 || !new Rectangle(0, 0, source.Width, source.Height).Contains(region)) return "";
        int width = (int)Math.Round(region.Width * scale), height = (int)Math.Round(region.Height * scale);
        if (width is < 1 or > 3600 || height is < 1 or > 250) return "";
        using var strip = new Bitmap(width + 40, height + 30, PixelFormat.Format24bppRgb);
        using (var graphics = Graphics.FromImage(strip))
        {
            graphics.Clear(Color.White);
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.SetClip(new Rectangle(20, 15, width, height));
            graphics.TranslateTransform((float)(20 - region.X * scale), (float)(15 - region.Y * scale));
            graphics.ScaleTransform((float)scale, (float)scale);
            graphics.TranslateTransform(source.Width / 2f, source.Height / 2f);
            graphics.RotateTransform(angle);
            graphics.TranslateTransform(-source.Width / 2f, -source.Height / 2f);
            var bounds = new Rectangle(0, 0, source.Width, source.Height);
            graphics.DrawImage(source, bounds, bounds, GraphicsUnit.Pixel);
        }
        if (thinning > 0) ThinInk(strip, thinning);
        using var pixels = ToPix(strip);
        using var page = reader.Process(pixels, PageSegMode.SingleLine);
        return page.GetText().Trim().ToUpperInvariant();
    }

    private static Pix ToPix(Bitmap image)
    {
        using var encoded = new MemoryStream();
        image.Save(encoded, System.Drawing.Imaging.ImageFormat.Png);
        return Pix.LoadFromMemory(encoded.ToArray());
    }

    private static void ThinInk(Bitmap image, int radius)
    {
        int width = image.Width, height = image.Height;
        var data = image.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadWrite, PixelFormat.Format24bppRgb);
        try
        {
            byte[] input = new byte[data.Stride * height];
            Marshal.Copy(data.Scan0, input, 0, input.Length);
            byte[] output = (byte[])input.Clone();
            for (int y = radius; y < height - radius; y++)
            for (int x = radius; x < width - radius; x++)
            {
                int index = y * data.Stride + x * 3;
                byte lightest = input[index];
                for (int dy = -radius; dy <= radius; dy++)
                for (int dx = -radius; dx <= radius; dx++)
                    if (dx * dx + dy * dy <= radius * radius)
                        lightest = Math.Max(lightest, input[index + dy * data.Stride + dx * 3]);
                output[index] = output[index + 1] = output[index + 2] = lightest;
            }
            Marshal.Copy(output, 0, data.Scan0, output.Length);
        }
        finally { image.UnlockBits(data); }
    }

    private static OcrEngine? CreateInstalledEngine()
    {
        OcrEngine? spanish = OcrEngine.TryCreateFromLanguage(new Language("es"));
        if (spanish is not null) return spanish;

        foreach (Language language in OcrEngine.AvailableRecognizerLanguages)
        {
            var fallback = OcrEngine.TryCreateFromLanguage(language);
            if (fallback is not null) return fallback;
        }
        return null;
    }
}
