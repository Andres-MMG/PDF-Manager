using PdfManager.Core;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace PdfManager.Desktop;

internal sealed class RenderedPreviews : IDisposable
{
    public List<Image?> Images { get; } = [];

    public void Dispose()
    {
        foreach (var image in Images)
        {
            image?.Dispose();
        }
        Images.Clear();
    }
}

internal static class PdfThumbnailRenderer
{
    public static async Task<RenderedPreviews> RenderAsync(
        string frontPath,
        string backPath,
        IReadOnlyList<PageRef> pageOrder,
        CancellationToken cancellationToken)
    {
        // Windows.Data.Pdf objects are WinRT projections rather than IDisposable instances.
        // They stay in-process only for this short render operation.
        var front = await LoadAsync(frontPath, cancellationToken);
        var back = await LoadAsync(backPath, cancellationToken);
        var previews = new RenderedPreviews();
        try
        {
            foreach (var page in pageOrder)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var document = page.IsBack ? back : front;
                previews.Images.Add(await RenderPageAsync(document, page.Number - 1, 280, 360, cancellationToken));
            }
            return previews;
        }
        catch
        {
            previews.Dispose();
            throw;
        }
    }

    public static async Task<Image> RenderFullPageAsync(string path, int pageNumber, CancellationToken cancellationToken)
    {
        var document = await LoadAsync(path, cancellationToken);
        return await RenderPageAsync(document, pageNumber - 1, 2000, 2600, cancellationToken);
    }

    private static async Task<PdfDocument> LoadAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var file = await StorageFile.GetFileFromPathAsync(path).AsTask(cancellationToken);
        return await PdfDocument.LoadFromFileAsync(file).AsTask(cancellationToken);
    }

    private static async Task<Image> RenderPageAsync(PdfDocument document, int pageIndex, int width, int height, CancellationToken cancellationToken)
    {
        if (pageIndex < 0 || (uint)pageIndex >= document.PageCount)
        {
            throw new InvalidDataException("El número de página está fuera de los límites del escaneo seleccionado.");
        }
        using var page = document.GetPage((uint)pageIndex);
        using var stream = new InMemoryRandomAccessStream();
        var options = new PdfPageRenderOptions
        {
            DestinationWidth = (uint)width,
            DestinationHeight = (uint)height,
        };
        await page.RenderToStreamAsync(stream, options).AsTask(cancellationToken);
        stream.Seek(0);
        using var managedStream = stream.AsStreamForRead();
        using var decoded = Image.FromStream(managedStream);
        return new Bitmap(decoded);
    }
}
