using DiffusionNexus.Studio.Electron.Components.Grid;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Grid;

/// <summary>The geometry of the masonry layout (#84).</summary>
public class MasonryLayoutTests
{
    // Columns of 100 px with a gap of 10: every number below can be worked out in the head.
    private static MasonryColumns Columns(int count) => new(count, 100, 10);

    private static MasonryBlock LayOut(int columns, params double[] proportions) => MasonryLayout.LayOut(Columns(columns), proportions);

    private static IEnumerable<(int Column, int Span, double Top, double Height)> Places(MasonryBlock block) =>
        block.Tiles.Select(t => (t.Column, t.Span, t.Top, t.Height));

    // ---------- the columns ----------

    [Theory]
    [InlineData(556, 3)] // 3 × 180 + 2 × 8
    [InlineData(555, 2)]
    [InlineData(557, 3)]
    [InlineData(180, 1)]
    [InlineData(367, 1)]
    [InlineData(368, 2)]
    [InlineData(40, 1)] // narrower than one tile: one column all the same
    public void AsManyColumnsAsFit_FillTheWidth(double width, int count)
    {
        var columns = MasonryLayout.ColumnsFor(width, 180);

        columns.Count.Should().Be(count);
        columns.Gap.Should().Be(8, "the grid's own gap");
        columns.WidthOf(count).Should().BeApproximately(width, 1e-9);
    }

    // ---------- where a tile goes ----------

    [Fact]
    public void ATile_GoesIntoTheLowestColumn_AndTheLeftmostOfEquals()
    {
        // Squares fill the row from the left; then the lowest column is the second (0.8 is higher than a square, 1.2 lower).
        Places(LayOut(3, 1, 1, 1, 1)).Should().Equal((0, 1, 0, 100), (1, 1, 0, 100), (2, 1, 0, 100), (0, 1, 110, 100));
        LayOut(3, 0.8, 1.2, 1, 1, 1).Tiles.Select(t => t.Column).Should().Equal(0, 1, 2, 1, 2);
    }

    // Two sums of the same heights in another order differ in the last digit: the leftmost must win all the same.
    [Fact]
    public void ColumnsThatEndAtTheSamePlaceByOtherSums_AreEquals()
    {
        var block = LayOut(2, 0.75, 0.82, 0.75, 0.82, 1);

        block.Tiles.Select(t => t.Column).Should().Equal(0, 1, 1, 0, 0);
        block.Tiles[4].Top.Should().BeApproximately(100 / 0.75 + 100 / 0.82 + 20, 1e-9);
    }

    [Fact]
    public void APictureFromFiveByFour_IsTwoColumnsWide()
    {
        Places(LayOut(3, 1.25)).Should().Equal((0, 2, 0, 168));
        Places(LayOut(3, 1.24)).Select(t => t.Span).Should().Equal(1);
    }

    [Fact]
    public void AWideTile_GoesOnThePairThatIsLowestForBoth_AndStartsAtItsHigherTop()
    {
        // The columns end at 210, 110, 135 and 110: the pairs at 210, 135 and 135. The leftmost of equals.
        var block = LayOut(4, 0.5, 1, 0.8, 1, 2.1);
        Places(block).Last().Should().Be((1, 2, 135, 100));

        // The next one goes where the wall is lowest: the last column. The two under the wide tile end at one place.
        block.Skyline.Should().Equal(210, 245, 245, 110);
    }

    // The columns are 100 px wide: a hole of 25 px is allowed (the test above has one), a higher one is not.
    [Fact]
    public void APictureThatWouldLeaveAHighHole_GetsOneColumn_AndNoOtherPairIsTried()
    {
        // The columns end at 110 and 135.0001, then at 110 and 136.
        Places(LayOut(2, 1, 1 / 1.250001, 2)).Last().Span.Should().Be(2, "a lost last digit is no hole");
        Places(LayOut(2, 1, 1 / 1.26, 2)).Last().Should().Be((0, 1, 110, 50));

        // Not the pair's first column either, but the lowest one.
        Places(LayOut(2, 1 / 1.26, 1, 2)).Last().Should().Be((1, 1, 110, 50));

        // The columns end at 110, 160, 172 and 172: the first pair is the lowest and leaves 50 px. The last would leave none, but is not asked.
        Places(LayOut(4, 1, 1 / 1.5, 1 / 1.62, 1 / 1.62, 2)).Last().Should().Be((0, 1, 110, 50));
    }

    // Landscape pictures ask for pairs, and the third of three columns has no neighbour left.
    [Fact]
    public void ALandscapePicture_GetsTheColumnThatIsFarBehind()
    {
        // The pair ends at 115, the last column at 0, then at 60, then at 120.
        Places(LayOut(3, 2, 2, 2, 2)).Should().Equal((0, 2, 0, 105), (2, 1, 0, 50), (2, 1, 60, 50), (0, 2, 115, 105));

        // It may be 25 px behind the pair's place, not 26: the columns end at 110, 110 and 85, then at 110, 110 and 84.
        Places(LayOut(3, 1, 1, 1 / 0.75, 2)).Last().Should().Be((0, 2, 110, 105));
        Places(LayOut(3, 1, 1, 1 / 0.74, 2)).Last().Should().Be((2, 1, 84, 50));
    }

    // Two columns' widths: about the highest tile of such a list, 1.8 of them, which is how far a column can get ahead of the others.
    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(9)]
    public void ANearlyAllLandscapeGallery_FillsEveryColumn(int count)
    {
        double[][] kinds = [[1.5], [16 / 9.0], [4 / 3.0], [1.5, 16 / 9.0], [1.25, 1.5, 1.9, 2.4]];
        for (var seed = 0; seed < 200; seed++)
        {
            var random = new Random(seed);
            var columns = new MasonryColumns(count, random.Next(120, 390), 8);
            var (kind, others) = (kinds[random.Next(kinds.Length)], random.Next(3) * 0.025);
            double[] shapes = [.. Enumerable.Range(0, random.Next(60, 300))
                .Select(_ => random.NextDouble() < others ? 9 / 16.0 : kind[random.Next(kind.Length)])];

            var down = MasonryLayout.LayOut(columns, shapes);
            var up = MasonryLayout.LayOutBackward(columns, shapes, down);

            foreach (var (block, ends) in new[] { (down, down.Skyline.ToArray()), (up, up.Roof.Select(r => -r).ToArray()) })
            {
                Enumerable.Range(0, count).Should().OnlyContain(c => block.Tiles.Any(t => t.Column <= c && c < t.Column + t.Span), $"seed {seed}");
                block.Tiles.Should().Contain(t => t.Span == 2, $"seed {seed}");
                var lowestPair = Enumerable.Range(0, count - 1).Min(c => Math.Max(ends[c], ends[c + 1]));
                (lowestPair - ends.Min()).Should().BeLessThan(2 * columns.Width, $"seed {seed}");
                (ends.Max() - ends.Min()).Should().BeLessThan(2 * columns.Width, $"seed {seed}");
            }
        }
    }

    [Fact]
    public void WithOneColumn_NothingIsWide()
    {
        Places(LayOut(1, 2, 1)).Should().Equal((0, 1, 0, 50), (0, 1, 60, 100));
    }

    [Theory]
    [InlineData(0.1, 250)]
    [InlineData(0.4, 250)]
    [InlineData(0.5, 200)]
    [InlineData(4, 52.5)] // two columns: 210 wide
    [InlineData(20, 52.5)]
    [InlineData(0, 100)]
    [InlineData(-1, 100)]
    [InlineData(double.NaN, 100)]
    [InlineData(double.PositiveInfinity, 100)]
    public void TheProportions_AreHeldInBounds_AndASquareWhenUnknown(double proportions, double height)
    {
        LayOut(2, proportions).Tiles[0].Height.Should().BeApproximately(height, 1e-9);
    }

    // ---------- the box of a block ----------

    [Fact]
    public void AFlatStart_HasNoRise_AndTheBoxEndsUnderTheLastTile()
    {
        var block = LayOut(2, 0.9, 1);

        block.Rise.Should().Be(0);
        block.Tiles.Should().OnlyContain(t => t.Top == 0);
        block.Height.Should().Be(122, "111.1 px and the gap, up to a whole px");
    }

    [Fact]
    public void ABlock_RisesIntoTheNotchesOfTheOneBefore()
    {
        var before = LayOut(3, 0.5, 1, 1); // the columns end at 210, 110 and 110

        var block = MasonryLayout.LayOut(Columns(3), [1, 1, 1], before);

        (block.Rise, block.Height).Should().Be((100, 210));
        Places(block).Should().Equal((1, 1, 0, 100), (2, 1, 0, 100), (0, 1, 100, 100));

        // One that does not reach the lowest end of the one before is as high as that all the same.
        MasonryLayout.LayOut(Columns(3), [4], before).Height.Should().Be(100);
        MasonryLayout.LayOut(Columns(3), [], before).Height.Should().Be(100);
    }

    [Fact]
    public void TheEdges_AreRounded_SoTheGapStaysTheGap()
    {
        var columns = MasonryLayout.ColumnsFor(1000, 180); // 5 columns of 193.6
        var block = MasonryLayout.LayOut(columns, [1, 1, 1, 1, 1, 0.75]);

        var boxes = block.Tiles.Select(columns.BoxOf).ToList();

        boxes.Take(5).Select(b => (b.Left, b.Left + b.Width)).Should().Equal((0, 194), (202, 395), (403, 597), (605, 798), (806, 1000));
        (boxes[5].Top - boxes[0].Height).Should().Be(8);
    }

    // ---------- rules for any wall ----------

    private static readonly double[] Common = [1, 1, 0.75, 2 / 3.0, 1.5, 16 / 9.0, 9 / 16.0, 0.2, 7, 1.25, 1.2];

    /// <summary>
    /// Random walls: 1 to 12 columns, up to 300 tiles. Half of the shapes are the common ones, so that columns end at the same place. In every
    /// fifth wall all are landscape: then a column may stay without a tile.
    /// </summary>
    private static IEnumerable<(int Seed, MasonryColumns Columns, double[] Shapes, Random Random)> Walls()
    {
        for (var seed = 0; seed < 300; seed++)
        {
            var random = new Random(seed);
            var tile = random.Next(6, 19) * 20;
            var columns = MasonryLayout.ColumnsFor(random.Next(100, 12 * tile), tile);
            var shapes = Enumerable.Range(0, random.Next(1, 300))
                .Select(_ => random.Next(2) == 0 ? Common[random.Next(Common.Length)] : 0.3 + random.NextDouble() * 2.5)
                .Select(shape => seed % 5 == 4 ? 1.25 + shape % 0.6 : shape).ToArray();
            yield return (seed, columns, shapes, random);
        }
    }

    [Fact]
    public void NoTwoTilesOverlap_AndNoneLeavesItsBlocksBox()
    {
        foreach (var (seed, columns, shapes, random) in Walls())
        {
            var cut = random.Next(shapes.Length + 1);
            var first = MasonryLayout.LayOut(columns, shapes[..cut]);
            var second = MasonryLayout.LayOut(columns, shapes[cut..], first);
            var top = first.Height - second.Rise;

            // As the page draws them, the second block's in the place its margin gives it.
            var boxes = first.Tiles.Select(columns.BoxOf).Concat(second.Tiles.Select(columns.BoxOf).Select(b => b with { Top = b.Top + top })).ToList();

            var width = (int)Math.Round(columns.WidthOf(columns.Count));
            boxes.Should().OnlyContain(b => b.Left >= 0 && b.Left + b.Width <= width && b.Width > 0 && b.Height > 0, $"seed {seed}");
            first.Tiles.Select(columns.BoxOf).All(b => b.Top >= 0 && b.Top + b.Height <= first.Height).Should().BeTrue($"seed {seed}");
            second.Tiles.Select(columns.BoxOf).All(b => b.Top >= 0 && b.Top + b.Height <= second.Height).Should().BeTrue($"seed {seed}");
            second.Rise.Should().BeInRange(0, first.Height, $"seed {seed}");
            (top + second.Height).Should().BeGreaterThanOrEqualTo(first.Height, $"seed {seed}");
            for (var a = 0; a < boxes.Count; a++)
            {
                for (var b = a + 1; b < boxes.Count; b++)
                {
                    if (boxes[a].Left < boxes[b].Left + boxes[b].Width + 8 && boxes[b].Left < boxes[a].Left + boxes[a].Width + 8
                        && boxes[a].Top < boxes[b].Top + boxes[b].Height + 8 && boxes[b].Top < boxes[a].Top + boxes[a].Height + 8)
                    {
                        Assert.Fail($"Seed {seed}: tiles {a} {boxes[a]} and {b} {boxes[b]} are closer than the gap.");
                    }
                }
            }
        }
    }

    // ---------- upward from the block after it ----------

    [Fact]
    public void ABlockLaidOutBackward_FitsTheOneAfterIt_FromItsLastItemOn()
    {
        var after = LayOut(3, 1, 1, 0.8, 2);
        after.Roof.Should().Equal(-10, -10, -10);

        var block = MasonryLayout.LayOutBackward(Columns(3), [1, 0.5, 1, 2], after);

        // From below: the wide one over the first two columns, 105 px high, and the square beside it. That column is the lowest then, so the high
        // one goes there, and the last over the leftmost of the other two.
        Places(block).Should().Equal((0, 1, 95, 100), (2, 1, 0, 200), (2, 1, 210, 100), (0, 2, 205, 105));
        (block.Height, block.Rise, block.Sink).Should().Be((320, 0, 0));
        block.Roof.Should().Equal(85, 195, -10);
    }

    [Fact]
    public void ABlockLaidOutBackward_SinksIntoTheNotchesOfTheOneAfterIt()
    {
        var after = MasonryLayout.LayOutBackward(Columns(2), [1, 1 / 1.5], LayOut(2, 1, 1)); // the columns start at 50 and 0
        after.Roof.Should().Equal(-10, 40);

        var block = MasonryLayout.LayOutBackward(Columns(2), [1, 1], after);

        Places(block).Should().Equal((0, 1, 0, 100), (1, 1, 50, 100));
        (block.Height, block.Sink).Should().Be((160, 50));
    }

    // One landscape picture leaves the last of three columns without a tile. What follows fills it, so what comes before must not.
    [Fact]
    public void AColumnWithoutATile_BelongsToTheBlockThatFollows()
    {
        var landscape = LayOut(3, 2);

        MasonryLayout.LayOutBackward(Columns(3), [1, 1, 1, 1], landscape).Sink.Should().Be(0);
        Places(MasonryLayout.LayOut(Columns(3), [1], landscape)).Should().Equal((2, 1, 0, 100));
    }

    // Laid out upward from a straight line it is the reversed list upside down.
    [Fact]
    public void Backward_IsForwardUpsideDown()
    {
        foreach (var (seed, columns, shapes, _) in Walls())
        {
            var line = MasonryLayout.LayOut(columns, [.. Enumerable.Repeat(1.0, columns.Count)]);
            var forward = MasonryLayout.LayOut(columns, [.. shapes.Reverse()]);

            var backward = MasonryLayout.LayOutBackward(columns, shapes, line);

            backward.Tiles.Reverse().Select(t => (t.Column, t.Span, t.Height)).Should().Equal(forward.Tiles.Select(t => (t.Column, t.Span, t.Height)), $"seed {seed}");
            (backward.Height, backward.Sink).Should().Be((forward.Height, 0), $"seed {seed}");
            for (var i = 0; i < shapes.Length; i++)
                (backward.Tiles[i].Top + backward.Tiles[i].Height + columns.Gap).Should().BeApproximately(backward.Height - forward.Tiles[^(i + 1)].Top, 1e-6, $"seed {seed}");
        }
    }

    // Two blocks upward from one, and one downward from it: the wall a user sees who landed in the third and scrolled both ways.
    [Fact]
    public void AWallThatGrewInBothDirections_HasNoOverlap_AndNoSeam()
    {
        foreach (var (seed, columns, shapes, random) in Walls())
        {
            int[] cuts = [.. Enumerable.Range(0, 3).Select(_ => random.Next(shapes.Length + 1)).Order()];
            var third = MasonryLayout.LayOut(columns, shapes[cuts[1]..cuts[2]]);
            var second = MasonryLayout.LayOutBackward(columns, shapes[cuts[0]..cuts[1]], third);
            var first = MasonryLayout.LayOutBackward(columns, shapes[..cuts[0]], second);
            var fourth = MasonryLayout.LayOut(columns, shapes[cuts[2]..], third);

            var tops = new List<int> { 0, first.Height - first.Sink };
            tops.Add(tops[1] + second.Height - second.Sink);
            tops.Add(tops[2] + third.Height - fourth.Rise);
            IReadOnlyList<MasonryBlock> blocks = [first, second, third, fourth];
            InTheirBoxes(columns, blocks, seed);
            NothingTouches([.. blocks.Zip(tops).SelectMany(b => Boxes(columns, b.First, b.Second))], seed);
            FitsTheOneAfterIt(columns, second, third, seed);
            FitsTheOneAfterIt(columns, first, second, seed);

            // The third leaves the list, and what comes after it goes on from the second, which stays.
            var other = MasonryLayout.LayOut(columns, shapes[cuts[2]..], second);
            other.Rise.Should().BeGreaterThanOrEqualTo(second.Sink, $"seed {seed}: the browser takes the greater of the two margins");
            NothingTouches([.. Boxes(columns, first, 0), .. Boxes(columns, second, tops[1]), .. Boxes(columns, other, tops[1] + second.Height - other.Rise)], seed);
        }
    }

    private static IEnumerable<(int Left, int Top, int Width, int Height)> Boxes(MasonryColumns columns, MasonryBlock block, int top) =>
        block.Tiles.Select(columns.BoxOf).Select(b => b with { Top = b.Top + top });

    private static void InTheirBoxes(MasonryColumns columns, IEnumerable<MasonryBlock> blocks, int seed)
    {
        var width = (int)Math.Round(columns.WidthOf(columns.Count));
        foreach (var block in blocks)
        {
            block.Tiles.Select(columns.BoxOf).All(b => b.Top >= 0 && b.Top + b.Height <= block.Height && b.Left >= 0 && b.Left + b.Width <= width)
                .Should().BeTrue($"seed {seed}");
        }
    }

    private static void NothingTouches(IReadOnlyList<(int Left, int Top, int Width, int Height)> boxes, int seed)
    {
        for (var a = 0; a < boxes.Count; a++)
        {
            for (var b = a + 1; b < boxes.Count; b++)
            {
                if (boxes[a].Left < boxes[b].Left + boxes[b].Width + 8 && boxes[b].Left < boxes[a].Left + boxes[a].Width + 8
                    && boxes[a].Top < boxes[b].Top + boxes[b].Height + 8 && boxes[b].Top < boxes[a].Top + boxes[a].Height + 8)
                {
                    Assert.Fail($"Seed {seed}: tiles {a} {boxes[a]} and {b} {boxes[b]} are closer than the gap.");
                }
            }
        }
    }

    /// <summary>In every column that both have a tile in, the gap between them is the gap, or a hole the rule allows beside a wide tile.</summary>
    private static void FitsTheOneAfterIt(MasonryColumns columns, MasonryBlock block, MasonryBlock after, int seed)
    {
        for (var c = 0; c < columns.Count; c++)
        {
            bool Covers(MasonryTile t) => t.Column <= c && c < t.Column + t.Span;
            if (block.Tiles.Where(Covers).MaxBy(t => t.Top) is not { } above || after.Tiles.Where(Covers).MinBy(t => t.Top) is not { } below) continue;

            var hole = block.Height - block.Sink + below.Top - (above.Top + above.Height) - columns.Gap;
            hole.Should().BeInRange(-1e-6, above.Span == 1 ? 1e-6 : columns.Width / 4 + 0.002, $"seed {seed}, column {c}");
        }
    }

    // ---------- between two edges that stay (#97) ----------

    // The columns of the block below start at 50 and 0.
    private static MasonryBlock Uneven() => MasonryLayout.LayOutBackward(Columns(2), [1, 1 / 1.5], LayOut(2, 1, 1));

    [Fact]
    public void ABlockBetweenTwoEdges_EndsInEveryColumnWhereTheBlockAfterItStarts()
    {
        // The second column has to end 50 px lower: the picture of 50 px goes there, in one column though it is a wide one. Nothing has to give.
        var block = MasonryLayout.LayOutBetween(Columns(2), [1, 1, 2.5], null, Uneven());

        Places(block).Should().Equal((0, 1, 0, 100), (1, 1, 0, 100), (1, 1, 110, 40));
        (block.Height, block.Rise, block.Sink).Should().Be((160, 0, 50));
        block.Roof.Should().Equal(-10, -10);
        block.Skyline.Should().Equal(110, 160);
    }

    [Fact]
    public void WhatDoesNotComeOutRight_IsSharedByThePictures_SoThatNoneGivesMoreThanItMust()
    {
        // 10 px too low in the second column: 150 px of pictures there get 4 % lower, the 100 px beside them 4 % higher.
        var block = MasonryLayout.LayOutBetween(Columns(2), [1, 1, 2], null, Uneven());

        block.Tiles.Select(t => (t.Column, t.Span, Math.Round(t.Top, 6), Math.Round(t.Height, 6))).Should().Equal((0, 1, 0, 104), (1, 1, 0, 96), (1, 1, 106, 48));
        (block.Height, block.Sink).Should().Be((164, 50));
    }

    // One picture for two columns: it gives an eighth and no more, and the rest stays free. No block of the grid is so small.
    [Fact]
    public void APicture_NeverGivesMoreThanAnEighth()
    {
        var block = MasonryLayout.LayOutBetween(Columns(2), [1, 1, 1], null, Uneven());

        block.Tiles.Select(t => (t.Column, t.Top, t.Height)).Should().Equal((0, 0, 112.5), (1, 0, 87.5), (1, 97.5, 87.5));
        (block.Height, block.Sink).Should().Be((195, 50));
        MasonryLayout.LayOutBetween(Columns(2), [], null, Uneven()).Tiles.Should().BeEmpty();
        MasonryLayout.LayOutBetween(Columns(2), [1], null, Uneven()).Tiles.Should().ContainSingle();
    }

    /// <summary>
    /// Blocks of 120, as the grid's, in walls of 1 to 40 columns. In every third wall all pictures are alike, in every third two shapes are mixed.
    /// </summary>
    private static IEnumerable<(int Seed, MasonryColumns Columns, Func<int, double[]> Shapes, Random Random)> WallsOfBlocks(int most)
    {
        for (var seed = 0; seed < 240; seed++)
        {
            var random = new Random(seed);
            var tile = random.Next(6, 19) * 20;
            var columns = MasonryLayout.ColumnsFor(random.Next(tile, most * (tile + 8)), tile);
            double Any() => random.Next(2) == 0 ? Common[random.Next(Common.Length)] : 0.3 + random.NextDouble() * 2.5;
            double[]? kinds = (seed % 3) switch { 0 => null, 1 => [Any()], _ => [Any(), Any()] };
            yield return (seed, columns, count => [.. Enumerable.Range(0, count).Select(_ => kinds is null ? Any() : kinds[random.Next(kinds.Length)])], random);
        }
    }

    // Under the top of a list, and under a wall from above; over one that grew upward, and over the flat one it grew from.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABlockBetweenTwoWalls_LeavesNoHole_AndTouchesNothing(bool isFirst)
    {
        foreach (var (seed, columns, shapes, random) in WallsOfBlocks(12))
        {
            MasonryBlock? before = null;
            for (var i = random.Next(1, 4); i > 0 && !isFirst; i--) before = MasonryLayout.LayOut(columns, shapes(120), before);
            var after = MasonryLayout.LayOut(columns, shapes(random.Next(1, 121)));
            for (var i = random.Next(0, 4); i > 0; i--) after = MasonryLayout.LayOutBackward(columns, shapes(120), after);
            var own = shapes(120);

            var block = MasonryLayout.LayOutBetween(columns, own, before, after);

            InTheirBoxes(columns, [block], seed);
            block.Rise.Should().Be(before is null ? 0 : before.Height - (int)Math.Floor(before.Skyline.Min() + 0.001), $"seed {seed}: as if it went on from it alone");
            var start = (before?.Height ?? 0) - block.Rise;
            var boxes = (List<(int Left, int Top, int Width, int Height)>)
                [.. before is null ? [] : Boxes(columns, before, 0), .. Boxes(columns, block, start), .. Boxes(columns, after, start + block.Height - block.Sink)];
            NothingTouches(boxes, seed);

            for (var c = 0; c < columns.Count; c++)
            {
                var x = (c + .5) * (columns.Width + columns.Gap);
                var column = boxes.Where(t => t.Left < x && x < t.Left + t.Width).OrderBy(t => t.Top).ToList();
                if (before is null) column[0].Top.Should().BeLessThanOrEqualTo((int)(columns.Width / 4) + 1, $"seed {seed}: the top is a straight line");
                column.Zip(column.Skip(1)).Should().OnlyContain(t => t.Second.Top - t.First.Top - t.First.Height <= 8 + columns.Width / 4 + 1, $"seed {seed}, column {c}");
            }

            // No other width, and the proportions but for an eighth.
            block.Tiles.Zip(own).Should().OnlyContain(t =>
                Math.Abs(t.First.Height * Math.Clamp(t.Second, 0.4, 4) / columns.WidthOf(t.First.Span) - 1) <= 0.125 + 1e-9, $"seed {seed}");
        }
    }

    // What the eye would see: mixed pictures in up to ten columns give some 2 %, and 6 at most.
    [Fact]
    public void MixedPictures_HardlyGive()
    {
        foreach (var (seed, columns, shapes, _) in WallsOfBlocks(10).Where(w => w.Seed % 3 == 0))
        {
            var own = shapes(120);
            var after = MasonryLayout.LayOutBackward(columns, shapes(120), MasonryLayout.LayOut(columns, shapes(50)));

            var block = MasonryLayout.LayOutBetween(columns, own, MasonryLayout.LayOut(columns, shapes(120)), after);

            block.Tiles.Zip(own).Max(t => Math.Abs(t.First.Height * Math.Clamp(t.Second, 0.4, 4) / columns.WidthOf(t.First.Span) - 1))
                .Should().BeLessThan(0.06, $"seed {seed}");
        }
    }

    // A picture that takes part in the fit gets one column. Fitting to the last percent made all of them narrow (review round 1): such a block
    // stood out in the wall more than what it was to avoid. 17 columns are a maximized window on a screen of 3440 px, where a row is a seventh of the block.
    [Theory]
    [InlineData(7, 60)]
    [InlineData(10, 50)]
    [InlineData(17, 40)]
    public void ManyWidePicturesOfSuchABlock_StayWide(int count, int percent)
    {
        var columns = new MasonryColumns(count, 180, 8);
        var (wide, usual) = (0, 0);
        for (var seed = 0; seed < 40; seed++)
        {
            var random = new Random(seed);
            double[] Shapes() => [.. Enumerable.Range(0, 120).Select(_ => random.Next(2) == 0 ? 2 / 3.0 : 1.5)];
            var (before, own) = (MasonryLayout.LayOut(columns, Shapes()), Shapes());
            var after = MasonryLayout.LayOutBackward(columns, Shapes(), MasonryLayout.LayOut(columns, Shapes()));

            wide += MasonryLayout.LayOutBetween(columns, own, before, after).Tiles.Count(t => t.Span == 2);
            usual += MasonryLayout.LayOut(columns, own, before).Tiles.Count(t => t.Span == 2);
        }

        wide.Should().BeGreaterThan(usual * percent / 100);
    }

    // So many columns that three pictures stand in each: nothing overlaps, and what stays free is less than a picture.
    [Fact]
    public void AVeryWideWindow_LeavesLessThanAPicture()
    {
        foreach (var (seed, columns, shapes, _) in WallsOfBlocks(40).Where(w => w.Columns.Count > 12))
        {
            var own = shapes(120);
            var after = MasonryLayout.LayOutBackward(columns, shapes(120), MasonryLayout.LayOut(columns, shapes(50)));

            var block = MasonryLayout.LayOutBetween(columns, own, null, after);

            NothingTouches([.. Boxes(columns, block, 0), .. Boxes(columns, after, block.Height - block.Sink)], seed);
            var free = Enumerable.Range(0, columns.Count).Max(c =>
                block.Height - block.Sink + after.Roof[c] - block.Tiles.Where(t => t.Column <= c && c < t.Column + t.Span).Max(t => t.Top + t.Height));
            free.Should().BeLessThan(own.Max(shape => columns.Width / Math.Clamp(shape, 0.4, 4)), $"seed {seed}");
        }
    }

    // The block it stands on leaves the list: what comes next goes on where that one began, and rises at least as far as this one sinks.
    [Fact]
    public void WhatFollowsABlockBetweenTwoWalls_GoesOnFromIt()
    {
        foreach (var (seed, columns, shapes, _) in WallsOfBlocks(12))
        {
            var after = MasonryLayout.LayOutBackward(columns, shapes(120), MasonryLayout.LayOut(columns, shapes(70)));
            var block = MasonryLayout.LayOutBetween(columns, shapes(120), MasonryLayout.LayOut(columns, shapes(120)), after);

            var other = MasonryLayout.LayOut(columns, shapes(120), block);

            other.Rise.Should().BeGreaterThanOrEqualTo(block.Sink, $"seed {seed}");
            NothingTouches([.. Boxes(columns, block, 0), .. Boxes(columns, other, block.Height - other.Rise)], seed);
        }
    }

    // One wall across blocks: whoever scrolls down sees no block end.
    [Fact]
    public void TwoBlocks_AreTheSameWallAsOneOfBoth()
    {
        foreach (var (seed, columns, shapes, random) in Walls())
        {
            var whole = MasonryLayout.LayOut(columns, shapes);
            var cut = random.Next(shapes.Length + 1);
            var first = MasonryLayout.LayOut(columns, shapes[..cut]);
            var second = MasonryLayout.LayOut(columns, shapes[cut..], first);
            var top = first.Height - second.Rise;

            var parts = first.Tiles.Concat(second.Tiles.Select(t => t with { Top = t.Top + top })).ToList();
            for (var i = 0; i < shapes.Length; i++)
            {
                (parts[i].Column, parts[i].Span).Should().Be((whole.Tiles[i].Column, whole.Tiles[i].Span), $"seed {seed}, tile {i}");
                parts[i].Top.Should().BeApproximately(whole.Tiles[i].Top, 1e-6, $"seed {seed}, tile {i}");
                parts[i].Height.Should().Be(whole.Tiles[i].Height);
                columns.BoxOf(parts[i]).Should().Be(columns.BoxOf(whole.Tiles[i]), $"seed {seed}, tile {i}: rounded alike too");
            }

            (top + second.Height).Should().Be(whole.Height, $"seed {seed}");
        }
    }
}
