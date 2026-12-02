using System.Drawing;
using PdfManager.Desktop;

namespace PdfManager.Tests;

public sealed class PageInsertionTests
{
    private static readonly Rectangle[] Tiles =
    [
        new(10, 10, 100, 120), new(126, 10, 100, 120), new(242, 10, 100, 120),
        new(10, 146, 100, 120), new(126, 146, 100, 120)
    ];

    [Theory]
    [InlineData(232, 45, 2)] // Gap after the second front
    [InlineData(220, 45, 2)] // Right edge of that same front
    [InlineData(245, 45, 2)] // Left edge of the following page
    [InlineData(90, 2, 0)]   // Before the first row
    [InlineData(30, 140, 3)] // Between wrapped rows
    [InlineData(350, 65, 3)] // Trailing space within the first row
    [InlineData(20, 310, 5)] // Below the last row
    public void CursorSelectsTheVisibleInsertionSlot(int x, int y, int expected)
    {
        var slot = PageInsertion.At(Tiles, new Point(x, y));
        Assert.Equal(expected, slot.Index);
        Assert.True(slot.Marker.Width > 0);
        Assert.DoesNotContain(Tiles, tile => tile.IntersectsWith(slot.Marker));
    }

    [Theory]
    [InlineData(0, 3, 2)] // Moving forward removes a preceding tile
    [InlineData(3, 1, 1)] // Moving backward preserves the chosen index
    [InlineData(2, 3, 2)] // Dropping beside itself is a no-op
    public void DestinationAccountsForRemovingTheDraggedPage(int from, int slot, int expected) =>
        Assert.Equal(expected, new PageInsertion(slot, Rectangle.Empty).DestinationAfterRemoving(from));
}
