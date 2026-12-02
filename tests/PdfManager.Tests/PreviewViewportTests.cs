using System.Drawing;
using PdfManager.Desktop;

namespace PdfManager.Tests;

public sealed class PreviewViewportTests
{
    [Fact]
    public void FitShowsTheEntirePageAndManualZoomCanGoBelowFit()
    {
        var view = new PreviewViewport(new Size(1000, 2000));
        view.Resize(new Size(800, 800));
        Assert.Equal(new RectangleF(200, 0, 400, 800), view.PageBounds);

        view.ZoomTo(0.2, new Point(400, 400));
        view.PanBy(500, -500);
        Assert.Equal(new RectangleF(300, 200, 200, 400), view.PageBounds);

        view.Resize(new Size(600, 600));
        Assert.Equal(new RectangleF(200, 100, 200, 400), view.PageBounds);
        view.Fit();
        Assert.Equal(new RectangleF(150, 0, 300, 600), view.PageBounds);
    }

    [Fact]
    public void ZoomKeepsThePointerOnTheSamePartOfThePageAndDraggingReachesEveryEdge()
    {
        var view = new PreviewViewport(new Size(1200, 800));
        view.Resize(new Size(600, 400));
        view.ZoomTo(1.0, new Point(200, 100));
        Assert.Equal(new RectangleF(-200, -100, 1200, 800), view.PageBounds);

        view.PanBy(40, -80);
        Assert.Equal(new RectangleF(-160, -180, 1200, 800), view.PageBounds);
        view.PanBy(-2000, -2000);
        Assert.Equal(new RectangleF(-600, -400, 1200, 800), view.PageBounds);
        view.PanBy(2000, 2000);
        Assert.Equal(new RectangleF(0, 0, 1200, 800), view.PageBounds);
    }
}
