namespace DiffusionNexus.Studio.Electron.Components.Grid;

/// <summary>The columns of one masonry wall: how many, how wide each is, and the gap between two tiles, in px.</summary>
public readonly record struct MasonryColumns(int Count, double Width, double Gap)
{
    /// <summary>The width of a tile that covers this many columns, with the gaps between them.</summary>
    public double WidthOf(int span) => span * Width + (span - 1) * Gap;

    /// <summary>
    /// A tile's box as it is written into the page, in whole px. The only place that rounds a tile: its edges and not its size, so the gap
    /// between two tiles stays the gap.
    /// </summary>
    public (int Left, int Top, int Width, int Height) BoxOf(MasonryTile tile)
    {
        ArgumentNullException.ThrowIfNull(tile);

        var left = tile.Column * (Width + Gap);
        var (x, y) = (Whole(left), Whole(tile.Top));
        return (x, y, Whole(left + WidthOf(tile.Span)) - x, Whole(tile.Top + tile.Height) - y);
    }

    // Always up from the half, also when the sum's last digit is a little below it: Math.Round goes to the even one, and two edges with the
    // same fraction would go apart.
    private static int Whole(double px) => (int)Math.Floor(px + .5 + MasonryLayout.Same);
}

/// <summary>One tile's place: its first column, how many it covers, and its top and height in px, from its block's own top.</summary>
public sealed record MasonryTile(int Column, int Span, double Top, double Height);

/// <summary>One block of a wall, laid out.</summary>
/// <param name="Tiles">In the order of its items.</param>
/// <param name="Skyline">
/// Where the next tile of each column would start, from this block's top: what a block after it goes on from.
/// </param>
/// <param name="Roof">
/// Where a tile above it would end in each column, from this block's top: what a block before it stands on. Where it started from itself, also
/// in a column it has no tile in: that column belongs to what follows.
/// </param>
/// <param name="Height">The block's box in whole px: every tile of it lies inside.</param>
/// <param name="Rise">How far the box reaches up into the one before it, in whole px: its first tiles fill the notches there.</param>
/// <param name="Sink">How far the box reaches down into the one after it, in whole px, when it was laid out backward on that one.</param>
public sealed record MasonryBlock(
    IReadOnlyList<MasonryTile> Tiles, IReadOnlyList<double> Skyline, IReadOnlyList<double> Roof, int Height, int Rise, int Sink);

/// <summary>
/// The masonry layout (#84): columns of one width, each picture in its own proportions, a landscape one two columns wide. Worked out
/// here and not by the browser, because a windowed grid has to know how high a block is that it does not draw: only then does nothing
/// in view move when blocks are swapped.
/// </summary>
public static class MasonryLayout
{
    /// <summary>The gap between two tiles in px. The same as <c>.sgrid</c>'s in app.css: change both.</summary>
    public const int Gap = 8;

    // From these proportions (width / height) on a picture covers two columns.
    private const double Landscape = 1.25;

    // But only where no column of the wall ends higher up than this part of a column's width above its place. The other one of its two would stay
    // empty down to there: a hole. And any other one would wait for ever in a gallery of landscape pictures, which only ask for pairs.
    private const double HighestHole = 0.25;

    // A very high picture is at most 2.5 columns high, a panorama no flatter than a quarter of its width: the tile crops the rest.
    private const double Narrowest = 0.4;
    private const double Flattest = 4;

    // In px. Two columns that end at the same place by other sums differ in the last digit of a double. They count as equal, or the
    // leftmost would not always win, and a wall cut into blocks would differ from the same wall in one piece.
    internal const double Same = 0.001;

    /// <summary>As many columns of at least the tile size as fit, and as wide as it takes to fill the width.</summary>
    /// <param name="width">The width there is for tiles, in px.</param>
    public static MasonryColumns ColumnsFor(double width, int tileSize, double gap = Gap)
    {
        var count = Math.Max(1, (int)Math.Floor((width + gap) / (tileSize + gap)));
        return new MasonryColumns(count, (width - (count - 1) * gap) / count, gap);
    }

    /// <summary>
    /// Lays out one block, item by item: each tile where the wall is lowest, a wide one on the two neighbouring columns where that is
    /// lowest for both. Where some column of the wall ends much higher up than that, it gets one column like any other, and no other pair is
    /// looked for.
    /// </summary>
    /// <param name="proportions">Width / height of each item, in the list's order. A number that is none counts as a square.</param>
    /// <param name="before">The block before it, whose tiles it goes on from. Null: it starts flat, with all columns at its top.</param>
    public static MasonryBlock LayOut(MasonryColumns columns, IReadOnlyList<double> proportions, MasonryBlock? before = null)
    {
        ArgumentNullException.ThrowIfNull(proportions);

        // The box starts at the lowest notch of the block before it. A whole number of px above it, so the tiles of both blocks are
        // rounded alike, and nothing is rounded inside the sums.
        var start = before is null ? 0 : Math.Floor(before.Skyline.Min() + Same);
        var tops = new double[columns.Count];
        for (var c = 0; c < tops.Length; c++) tops[c] = before is null ? 0 : before.Skyline[c] - start;

        double[] roof = [.. tops.Select(t => t - columns.Gap)];
        var tiles = new MasonryTile[proportions.Count];
        Place(columns, tops, tiles, i => i, proportions);
        return new MasonryBlock(tiles, tops, roof,
            (int)Math.Ceiling(tops.Max() - Same), before is null ? 0 : before.Height - (int)start, 0);
    }

    /// <summary>
    /// Lays out one block upward, from its last item to its first, on the upper edge of the block after it: the same placement upside down.
    /// Its lower edge fits that block, which stays as it is, and its own upper edge is the ragged one.
    /// </summary>
    public static MasonryBlock LayOutBackward(MasonryColumns columns, IReadOnlyList<double> proportions, MasonryBlock after)
    {
        ArgumentNullException.ThrowIfNull(proportions);
        ArgumentNullException.ThrowIfNull(after);

        // Upside down everything is counted upwards from the lowest notch of the block after it.
        var ground = after.Roof.Max();
        var tops = after.Roof.Select(r => ground - r).ToArray();
        var mirrored = new MasonryTile[proportions.Count];
        Place(columns, tops, mirrored, i => mirrored.Length - 1 - i, proportions);

        // The box starts at the highest tile, a whole number of px from the block after it, so the tiles of both are rounded alike. Its skyline is
        // the edge it stands on: a block that takes the place of that one later starts there.
        var highest = mirrored.Length == 0 ? 0 : Math.Floor(ground - mirrored.Max(t => t.Top + t.Height) + Same);
        double[] skyline = [.. after.Roof.Select(r => r + columns.Gap - highest)];
        var height = (int)Math.Ceiling(skyline.Max() - Same);
        return new MasonryBlock(
            [.. mirrored.Select(t => t with { Top = ground - t.Top - t.Height - highest })],
            skyline, [.. tops.Select(t => ground - t - highest)], height, 0, height + (int)highest);
    }

    /// <summary>Places the items one after the other on the columns' ends, which grow by it.</summary>
    /// <param name="itemAt">Which item is the first, the second and so on. Its tile gets the item's own place in <paramref name="tiles"/>.</param>
    private static void Place(MasonryColumns columns, double[] tops, MasonryTile[] tiles, Func<int, int> itemAt, IReadOnlyList<double> proportions)
    {
        for (var n = 0; n < tiles.Length; n++)
        {
            var i = itemAt(n);
            var ratio = double.IsFinite(proportions[i]) && proportions[i] > 0 ? proportions[i] : 1;
            var span = ratio >= Landscape && columns.Count >= 2 ? 2 : 1;
            var (column, top) = Lowest(tops, span);
            if (span == 2 && top - tops.Min() > columns.Width * HighestHole + Same) (span, (column, top)) = (1, Lowest(tops, 1));
            var height = columns.WidthOf(span) / Math.Clamp(ratio, Narrowest, Flattest);
            tiles[i] = new MasonryTile(column, span, top, height);
            for (var c = column; c < column + span; c++) tops[c] = top + height + columns.Gap;
        }
    }

    /// <summary>The place that is lowest on the wall for a tile of this many columns, the leftmost of equals, and the top it gets there.</summary>
    private static (int Column, double Top) Lowest(double[] tops, int span)
    {
        var (column, top) = (0, double.PositiveInfinity);
        for (var c = 0; c + span <= tops.Length; c++)
        {
            var here = span == 1 ? tops[c] : Math.Max(tops[c], tops[c + 1]);
            if (here < top - Same) (column, top) = (c, here);
        }

        return (column, top);
    }
}
