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
/// <param name="Sink">How far the box reaches down into the one after it, in whole px: 0, unless it stands on that one's upper edge.</param>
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

        var (start, tops) = StartOn(columns, before);
        double[] roof = [.. tops.Select(t => t - columns.Gap)];
        var tiles = new MasonryTile[proportions.Count];
        Place(columns, tops, tiles, i => i, proportions);
        return new MasonryBlock(tiles, tops, roof,
            (int)Math.Ceiling(tops.Max() - Same), before is null ? 0 : before.Height - start, 0);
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

    // #97: by how much a picture between two edges may be higher or lower than its proportions say, which its tile crops. And what nobody sees:
    // less than that is no better.
    private const double MostGive = 0.125;
    private const double HardlyGives = 0.02;

    // By how much less the pictures have to give for one more of them to lose its second column. Without it a gallery of portraits and landscapes lost all its
    // wide ones in ten columns, for 2 to 3 % where it is 5 to 6 now.
    private const double WorthAWideOne = 0.003;

    /// <summary>
    /// Lays out one block between two that stay as they are (#97): downward from the one before it, and its lower edge fits the one after it, so
    /// where two parts of a wall meet, or a part meets the top of its list, no band stays free.
    /// </summary>
    /// <remarks>
    /// How high the block is, is open, so only the differences between the columns have to come out right. The pictures in its middle see to that: each has one
    /// column, chosen for the edge below, and at last those of a column get a little higher or lower together. Their number grows row by row, and has to be worth
    /// it (<see cref="WorthAWideOne"/>), because a landscape picture among them is not wide.
    /// </remarks>
    /// <param name="before">Null: the block's upper edge is a straight line, as a group's first one has.</param>
    /// <param name="after">A block that goes on from no other one: its box begins where this one's ends, less what this one sinks.</param>
    public static MasonryBlock LayOutBetween(MasonryColumns columns, IReadOnlyList<double> proportions, MasonryBlock? before, MasonryBlock after)
    {
        ArgumentNullException.ThrowIfNull(proportions);
        ArgumentNullException.ThrowIfNull(after);

        for (var (rows, best, least) = (1, (MasonryBlock?)null, double.PositiveInfinity); ; rows++)
        {
            var middle = Math.Min(rows * columns.Count, proportions.Count);
            var tail = (proportions.Count - middle) / 2;
            var (block, give) = Fit(columns, proportions, before, after, middle, tail);
            var narrowed = WorthAWideOne * proportions.Skip(proportions.Count - tail - middle).Take(middle).Count(p => Shape(p) >= Landscape);

            // One that would have to give more than it may leaves a hole: only where there is no other.
            var price = narrowed + Math.Max(give, HardlyGives) + (give > MostGive ? 1 : 0);
            if (best is null || price < least) (best, least) = (block, price);

            // The next middle holds this one, so it costs at least as much.
            if (least <= narrowed + HardlyGives || middle == proportions.Count) return best;
        }
    }

    /// <summary>One try of <see cref="LayOutBetween"/>, with this many pictures in the middle and after it, and what the one that gives most would have to give.</summary>
    private static (MasonryBlock Block, double Give) Fit(
        MasonryColumns columns, IReadOnlyList<double> proportions, MasonryBlock? before, MasonryBlock after, int middle, int tail)
    {
        var (start, tops) = StartOn(columns, before);
        double[] roof = [.. tops.Select(t => t - columns.Gap)];

        // The first ones downward and the last ones upward, as in any block. Upside down everything is counted from the lowest notch of the block after it.
        var tiles = new MasonryTile[proportions.Count];
        var head = tiles.Length - middle - tail;
        var upper = new MasonryTile[head];
        Place(columns, tops, upper, i => i, proportions);
        var lowest = after.Roof.Max();
        var ups = after.Roof.Select(r => lowest - r).ToArray();
        var lower = new MasonryTile[tail];
        Place(columns, ups, lower, i => tail - 1 - i, [.. proportions.Skip(head + middle)]);

        // Where that lowest notch would be by each column's pictures: at one place for all of them, if everything fitted.
        double[] heights = [.. Enumerable.Range(head, middle).Select(i => columns.Width / Shape(proportions[i]))];
        double[] ends = [.. tops.Zip(ups, (top, up) => top + up - columns.Gap)];
        var columnOf = ShareOut(heights, columns.Gap, tops, ends);
        var natural = new double[columns.Count];
        for (var i = 0; i < middle; i++) natural[columnOf[i]] += heights[i];

        // So it goes where the pictures give least: between the two columns that are hardest to bring together. And nowhere where some would
        // have to get lower than they may; what is left then stays free.
        var (give, ground, isOpen) = (0.0, ends.Min(), false);
        for (var a = 0; a < ends.Length; a++)
        {
            for (var b = 0; b < ends.Length; b++)
            {
                if (ends[b] <= ends[a] + Same) continue;
                if (natural[a] + natural[b] <= 0)
                {
                    isOpen = true;
                    continue;
                }

                var share = (ends[b] - ends[a]) / (natural[a] + natural[b]);
                if (share > give) (give, ground) = (share, ends[a] + share * natural[a]);
            }
        }

        for (var c = 0; c < ends.Length; c++) ground = Math.Max(ground, ends[c] - MostGive * natural[c]);

        // The block after it starts a whole number of px below this one's top, so the tiles of both are rounded alike.
        var down = (int)Math.Ceiling(ground - lowest - Same);
        ground = down + lowest;

        upper.CopyTo(tiles, 0);
        for (var i = 0; i < middle; i++)
        {
            var c = columnOf[i];
            var height = heights[i] * Math.Min(1 + (ground - ends[c]) / natural[c], 1 + MostGive);
            tiles[head + i] = new MasonryTile(c, 1, tops[c], height);
            tops[c] += height + columns.Gap;
        }

        for (var i = 0; i < tail; i++) tiles[head + middle + i] = lower[i] with { Top = ground - lower[i].Top - lower[i].Height };

        // As of one laid out backward: a block that takes the place of the one after it later starts at the edge this one fits.
        double[] skyline = [.. after.Roof.Select(r => down + r + columns.Gap)];
        var box = (int)Math.Ceiling(skyline.Max() - Same);
        return (new MasonryBlock(tiles, skyline, roof, box, before is null ? 0 : before.Height - start, box - down), isOpen ? double.PositiveInfinity : give);
    }

    /// <summary>
    /// A column for each picture, in the list's order: where the wall is highest up, of the columns that have room for it. Then pictures change places,
    /// or a column, for as long as that brings the columns' ends closer together.
    /// </summary>
    /// <param name="tops">Where the first picture of each column would start.</param>
    /// <param name="ends">Where each column ends without these pictures, and after this with them.</param>
    private static int[] ShareOut(double[] heights, double gap, double[] tops, double[] ends)
    {
        var mean = (ends.Sum() + heights.Sum(h => h + gap)) / ends.Length;
        var columnOf = new int[heights.Length];
        double[] at = [.. tops];
        for (var i = 0; i < heights.Length; i++)
        {
            var room = heights[i] + gap;
            var column = -1;
            for (var c = 0; c < ends.Length; c++)
            {
                if (ends[c] + room / 2 <= mean && (column < 0 || at[c] < at[column] - Same)) column = c;
            }

            if (column < 0) column = Lowest(ends, 1).Column;
            columnOf[i] = column;
            at[column] += room;
            ends[column] += room;
        }

        // Each change makes the sum of the squares smaller, so it ends by itself; the limit only holds against a last digit that goes round in circles.
        for (var round = 0; round < 10 * heights.Length; round++)
        {
            var best = (Gain: Same * Same, Picture: -1, Other: -1, To: -1, By: 0.0);
            void Ask(int picture, int other, int to, double by)
            {
                var (from, into) = (ends[columnOf[picture]] - mean, ends[to] - mean);
                var gain = from * from + into * into - (from - by) * (from - by) - (into + by) * (into + by);
                if (gain > best.Gain) best = (gain, picture, other, to, by);
            }

            for (var i = 0; i < heights.Length; i++)
            {
                for (var c = 0; c < ends.Length; c++)
                {
                    if (c != columnOf[i]) Ask(i, -1, c, heights[i] + gap);
                }

                // Only with those near it in the list, about a row: the pictures are to stay in their order.
                for (var j = i + 1; j < heights.Length && j <= i + ends.Length; j++)
                {
                    if (columnOf[i] != columnOf[j]) Ask(i, j, columnOf[j], heights[i] - heights[j]);
                }
            }

            if (best.Picture < 0) break;
            var left = columnOf[best.Picture];
            ends[left] -= best.By;
            ends[best.To] += best.By;
            columnOf[best.Picture] = best.To;
            if (best.Other >= 0) columnOf[best.Other] = left;
        }

        return columnOf;
    }

    /// <summary>Where a block after this one begins, from that one's top, and where its columns start from there. None: flat, at the top.</summary>
    private static (int Start, double[] Tops) StartOn(MasonryColumns columns, MasonryBlock? before)
    {
        if (before is null) return (0, new double[columns.Count]);

        // The box starts at the lowest notch of the block before it. A whole number of px above it, so the tiles of both blocks are
        // rounded alike, and nothing is rounded inside the sums.
        var start = (int)Math.Floor(before.Skyline.Min() + Same);
        return (start, [.. before.Skyline.Select(s => s - start)]);
    }

    /// <summary>The proportions a tile gets: a square when they are not known, and never beyond the bounds.</summary>
    private static double Shape(double proportions) =>
        Math.Clamp(double.IsFinite(proportions) && proportions > 0 ? proportions : 1, Narrowest, Flattest);

    /// <summary>Places the items one after the other on the columns' ends, which grow by it.</summary>
    /// <param name="itemAt">Which item is the first, the second and so on. Its tile gets the item's own place in <paramref name="tiles"/>.</param>
    private static void Place(MasonryColumns columns, double[] tops, MasonryTile[] tiles, Func<int, int> itemAt, IReadOnlyList<double> proportions)
    {
        for (var n = 0; n < tiles.Length; n++)
        {
            var i = itemAt(n);
            var ratio = Shape(proportions[i]);
            var span = ratio >= Landscape && columns.Count >= 2 ? 2 : 1;
            var (column, top) = Lowest(tops, span);
            if (span == 2 && top - tops.Min() > columns.Width * HighestHole + Same) (span, (column, top)) = (1, Lowest(tops, 1));
            var height = columns.WidthOf(span) / ratio;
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
