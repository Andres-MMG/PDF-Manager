using System.Drawing;

namespace PdfManager.Desktop;

internal readonly record struct PageInsertion(int Index, Rectangle Marker)
{
    public static PageInsertion At(IReadOnlyList<Rectangle> tiles, Point cursor)
    {
        if (tiles.Count == 0) return new(0, Rectangle.Empty);
        for (int i = 0; i < tiles.Count; i++)
        {
            var tile = tiles[i];
            if (cursor.Y < tile.Top) return Before(i, tile);
            if (cursor.Y >= tile.Bottom) continue;
            if (cursor.X <= tile.Left + tile.Width / 2) return Before(i, tile);

            bool rowEnds = i + 1 == tiles.Count || tiles[i + 1].Top != tile.Top;
            if (rowEnds) return After(i, tile);
        }
        return After(tiles.Count - 1, tiles[^1]);
    }

    public int DestinationAfterRemoving(int source) => Index > source ? Index - 1 : Index;

    private static PageInsertion Before(int i, Rectangle tile) =>
        new(i, new Rectangle(tile.Left - 6, tile.Top, 4, tile.Height));

    private static PageInsertion After(int i, Rectangle tile) =>
        new(i + 1, new Rectangle(tile.Right + 2, tile.Top, 4, tile.Height));
}
