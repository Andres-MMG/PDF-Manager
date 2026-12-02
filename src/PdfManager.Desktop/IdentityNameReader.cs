using System.Runtime.InteropServices.WindowsRuntime;
using PdfManager.Core;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using Windows.Data.Pdf;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace PdfManager.Desktop;

public static class IdentityNameReader
{
    private const uint PreferredRasterWidth = 1600;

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
        return ChileanIdName.TryExtract(string.Join(Environment.NewLine, result.Lines.Select(static line => line.Text)));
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
