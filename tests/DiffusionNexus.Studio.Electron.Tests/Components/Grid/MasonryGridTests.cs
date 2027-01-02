using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Electron.Components.Grid;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Grid;

/// <summary>
/// The shared grid's masonry layout (#84): what is written into the page. Where the tiles go is <see cref="MasonryLayoutTests"/>'; how
/// wide the grid is and what is near the view is measured by shell.js, and said here by the test.
/// </summary>
public class MasonryGridTests : BunitContext
{
    // Five columns of 193.6 px.
    private const double Width = 1000;

    private static readonly string[] All = [.. Enumerable.Range(0, 1200).Select(i => "i" + i)];

    private readonly SelectionModel<string> _selection = new();

    // The pictures' shapes; a test may change one, as a file that changed does.
    private readonly Dictionary<string, double> _shapes = All.Select((item, i) => (item, i)).ToDictionary(x => x.item, x => (x.i * 7 % 11) switch
    {
        0 or 1 => 1.0, 2 or 3 => 1.5, 4 or 5 => 2 / 3.0, 6 => 16 / 9.0, 7 => 9 / 16.0, 8 => 0.2, 9 => 6, _ => 1.2
    });

    public MasonryGridTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private static IReadOnlyList<string> Some(int count) => [.. All.Take(count)];

    private IRenderedComponent<SelectableGrid<string>> RenderGrid(
        IReadOnlyList<string> items, Action<ComponentParameterCollectionBuilder<SelectableGrid<string>>>? more = null, bool windowed = true,
        GridLayout layout = GridLayout.Masonry) =>
        Render<SelectableGrid<string>>(p =>
        {
            p.Add(g => g.Items, items)
                .Add(g => g.Selection, _selection)
                .Add(g => g.Layout, layout)
                .Add(g => g.Tile, x => b => b.AddContent(0, x))
                .Add(g => g.Title, x => x)
                .Add(g => g.AspectRatio, x => _shapes[x])
                .Add(g => g.Windowed, windowed)
                .Add(g => g.SelectionChanged, () => { });
            more?.Invoke(p);
        });

    private static Task Near(IRenderedComponent<SelectableGrid<string>> cut, int first, int last, double width = Width) =>
        cut.InvokeAsync(() => cut.Instance.NearAsync(cut.Instance.Cut, first, last, 0, width));

    /// <summary>A px value of an element's style; null when it is not there.</summary>
    private static int? Px(IElement element, string name) =>
        Regex.Match(element.GetAttribute("style") ?? "", $@"(?:^|;){name}:(-?[\d.]+)px") is { Success: true } m
            ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)
            : null;

    private static IReadOnlyList<int> Drawn(IRenderedComponent<IComponent> cut) =>
        [.. cut.FindAll(".sgrid-block.near").Select(b => int.Parse(b.GetAttribute("data-b")!))];

    /// <summary>A block as the page has it: its own box and those of its tiles.</summary>
    private static (string? Style, IReadOnlyList<string?> Tiles) Block(IRenderedComponent<IComponent> cut, int index)
    {
        var block = cut.Find($".sgrid-block[data-b=\"{index}\"]");
        return (block.GetAttribute("style"), [.. block.Children.Select(t => t.GetAttribute("style"))]);
    }

    private static int SinkOf(IRenderedComponent<IComponent> cut, int index) => -(Px(cut.Find($".sgrid-block[data-b=\"{index}\"]"), "margin-bottom") ?? 0);

    private static int RiseOf(IRenderedComponent<IComponent> cut, int index) => -Px(cut.Find($".sgrid-block[data-b=\"{index}\"]"), "margin-top")!.Value;

    /// <summary>
    /// Every tile's box on the page, below the blocks before its own, by its item. Of two negative margins that meet the browser takes the greater.
    /// </summary>
    private static Dictionary<string, (int Left, int Top, int Width, int Height)> Boxes(IRenderedComponent<IComponent> cut)
    {
        var boxes = new Dictionary<string, (int, int, int, int)>();
        var (end, sink) = (0, 0);
        foreach (var block in cut.FindAll(".sgrid-block"))
        {
            var top = end + Math.Min(sink, Px(block, "margin-top") ?? 0);
            foreach (var tile in block.Children)
                boxes.Add(tile.GetAttribute("aria-label")!, (Px(tile, "left")!.Value, top + Px(tile, "top")!.Value, Px(tile, "width")!.Value, Px(tile, "height")!.Value));

            (end, sink) = (top + Px(block, "height")!.Value, Px(block, "margin-bottom") ?? 0);
        }

        return boxes;
    }

    private static void AreOneWall(Dictionary<string, (int Left, int Top, int Width, int Height)> boxes)
    {
        var all = boxes.ToList();
        for (var a = 0; a < all.Count; a++)
        {
            for (var b = a + 1; b < all.Count; b++)
            {
                var (one, two) = (all[a].Value, all[b].Value);
                (one.Left < two.Left + two.Width + 8 && two.Left < one.Left + one.Width + 8 && one.Top < two.Top + two.Height + 8 && two.Top < one.Top + one.Height + 8)
                    .Should().BeFalse($"{all[a]} and {all[b]} do not touch");
            }
        }
    }

    // ---------- the width comes from the script ----------

    [Fact]
    public async Task NothingIsDrawn_BeforeTheWidthIsKnown()
    {
        var cut = RenderGrid(Some(300));

        cut.Find(".sgrid").ClassList.Should().Contain("sgrid-masonry").And.NotContain("sgrid-grid");
        cut.FindAll(".sgrid-tile").Should().BeEmpty();
        cut.FindAll(".sgrid-block").Select(b => b.GetAttribute("style")).Should().Equal("height:21600px", "height:21600px", "height:10800px");

        foreach (var none in new[] { 0, -5, double.NaN, double.PositiveInfinity })
        {
            await Near(cut, 0, 1, none);
            cut.FindAll(".sgrid-tile").Should().BeEmpty();
        }

        await Near(cut, 0, 1);
        cut.FindAll(".sgrid-tile").Should().HaveCount(240);

        // Without one, the one before counts.
        await Near(cut, 0, 0, 0);
        cut.FindAll(".sgrid-tile").Should().HaveCount(120);
        JSInterop.VerifyInvoke("dnShell.windowGridRendered", 2, "the script looks again at what lies elsewhere now");
    }

    [Fact]
    public async Task EveryDrawnTile_HasItsPlaceOnTheWall_AndNoTwoOverlap()
    {
        var cut = RenderGrid(Some(500));
        await Near(cut, 0, 4);

        var boxes = Boxes(cut);

        boxes.Should().HaveCount(500);
        AreOneWall(boxes);
        boxes.Values.Min(b => b.Left).Should().Be(0);
        boxes.Values.Max(b => b.Left + b.Width).Should().Be(1000, "the columns fill the width");
        boxes["i0"].Should().Be((0, 0, 194, 194));
        boxes["i2"].Width.Should().Be(395, "a landscape picture covers two columns");

        // The tiles of one layout of all of them: nobody sees where a block ends.
        var columns = MasonryLayout.ColumnsFor(Width, 180);
        var whole = MasonryLayout.LayOut(columns, [.. Some(500).Select(i => _shapes[i])]);
        boxes.Values.Should().Equal(whole.Tiles.Select(columns.BoxOf));
    }

    // The width is true whatever the list was cut into: a report whose blocks nobody takes any more is the only one that tells it.
    [Fact]
    public async Task TheWidth_IsTakenFromAReportOfAnOlderCutToo()
    {
        var cut = RenderGrid(Some(300));

        await cut.InvokeAsync(() => cut.Instance.NearAsync(cut.Instance.Cut - 1, 2, 2, 0, Width));

        Drawn(cut).Should().Equal(0, 1);
    }

    [Fact]
    public async Task AnotherLayoutAndBack_NeedsNoNewWidth()
    {
        var cut = RenderGrid(Some(300), layout: GridLayout.Showcase);
        await Near(cut, 0, 1);
        cut.FindAll(".sgrid-tile")[0].GetAttribute("style").Should().Be("width:180px;height:180px");

        cut.Render(p => p.Add(g => g.Layout, GridLayout.Masonry));
        cut.FindAll(".sgrid-tile")[0].GetAttribute("style").Should().Be("left:0px;top:0px;width:194px;height:194px");

        cut.Render(p => p.Add(g => g.Layout, GridLayout.Grid));
        cut.FindAll(".sgrid-tile")[0].HasAttribute("style").Should().BeFalse();
        cut.Find(".sgrid-block.near").GetAttribute("style").Should().StartWith("--place:0;");
    }

    // ---------- the blocks' boxes ----------

    [Fact]
    public async Task ABlocksBox_IsTheSame_WhetherItIsDrawnOrNot()
    {
        var cut = RenderGrid(Some(700));
        await Near(cut, 0, 3);
        var near = cut.FindAll(".sgrid-block").Take(4).Select(b => b.GetAttribute("style")).ToList();
        RiseOf(cut, 2).Should().BePositive("it goes on from the block before");

        await Near(cut, 4, 5);

        Drawn(cut).Should().Equal(4, 5);
        cut.FindAll(".sgrid-block").Take(4).Select(b => b.GetAttribute("style")).Should().Equal(near);
        var last = Block(cut, 4);

        // And drawn again they are what they were, the block after them too.
        await Near(cut, 0, 4);
        cut.FindAll(".sgrid-block").Take(4).Select(b => b.GetAttribute("style")).Should().Equal(near);
        Block(cut, 4).Should().BeEquivalentTo(last);
    }

    [Fact]
    public async Task ABlockThatWasNeverDrawn_IsAsHighAsTheOthersAreOnAverage()
    {
        var cut = RenderGrid(Some(500));
        await Near(cut, 0, 1);

        var wall = Px(cut.FindAll(".sgrid-block")[0], "height")!.Value + Px(cut.FindAll(".sgrid-block")[1], "height")!.Value - RiseOf(cut, 1);

        cut.FindAll(".sgrid-block.far").Select(b => b.GetAttribute("style"))
            .Should().Equal($"height:{Math.Ceiling(120 * wall / 240.0)}px", $"height:{Math.Ceiling(120 * wall / 240.0)}px", $"height:{Math.Ceiling(20 * wall / 240.0)}px");
    }

    [Fact]
    public async Task AJumpIntoTheMiddle_StartsFlat_AndABlockKnownLaterMovesNothing()
    {
        var cut = RenderGrid(Some(1200));
        await Near(cut, 5, 6);
        RiseOf(cut, 5).Should().Be(0, "nobody knows where the block before it ends");
        RiseOf(cut, 6).Should().BePositive();
        var (five, six) = (Block(cut, 5), Block(cut, 6));

        await Near(cut, 4, 6);

        Drawn(cut).Should().Equal(4, 5, 6);
        Block(cut, 5).Should().BeEquivalentTo(five);
        Block(cut, 6).Should().BeEquivalentTo(six);
        AreOneWall(Boxes(cut));
    }

    // A seam at every block on the way up was the first build's limit: dragging the scroll bar is how a big gallery is used.
    [Fact]
    public async Task OnTheWayUp_EachBlockStandsOnTheOneAfterIt_AndItsBoxStays()
    {
        var cut = RenderGrid(Some(1200));
        await Near(cut, 6, 7);
        await Near(cut, 5, 6);
        var five = Block(cut, 5);

        // Two at once: from below too.
        await Near(cut, 3, 6);

        Block(cut, 5).Should().BeEquivalentTo(five, "a drawn block keeps its box and its tiles when the one before it is laid out on it");
        Enumerable.Range(3, 3).Select(b => SinkOf(cut, b)).Should().OnlyContain(s => s >= 0).And.Contain(s => s > 0);
        AreOneWall(Boxes(cut));
        var columns = MasonryLayout.ColumnsFor(Width, 180);
        double[] Shapes(int block) => [.. All.Skip(block * 120).Take(120).Select(i => _shapes[i])];
        var laid = MasonryLayout.LayOut(columns, Shapes(6));
        for (var b = 5; b >= 3; b--)
        {
            laid = MasonryLayout.LayOutBackward(columns, Shapes(b), laid);
            cut.FindAll($".sgrid-block[data-b=\"{b}\"] > .sgrid-tile").Select(t => (Px(t, "left"), Px(t, "top"), Px(t, "width"), Px(t, "height")))
                .Should().Equal(laid.Tiles.Select(columns.BoxOf).Select(x => ((int?)x.Left, (int?)x.Top, (int?)x.Width, (int?)x.Height)));
            SinkOf(cut, b).Should().Be(laid.Sink);
        }

        // One that was never drawn takes as much room as these on average, without what they share with their neighbours.
        int[] known = [0, 1, 3, 4, 5, 6, 7];
        var room = known.Sum(b => Px(cut.Find($".sgrid-block[data-b=\"{b}\"]"), "height")!.Value - RiseOf(cut, b) - SinkOf(cut, b));
        cut.Find(".sgrid-block[data-b=\"2\"]").GetAttribute("style").Should().Be($"height:{Math.Ceiling(120 * (room / 840.0))}px");

        // Far, they take the same room.
        var near = cut.FindAll(".sgrid-block").Skip(3).Take(3).Select(b => b.GetAttribute("style")).ToList();
        await Near(cut, 8, 9);
        cut.FindAll(".sgrid-block").Skip(3).Take(3).Select(b => b.GetAttribute("style")).Should().Equal(near);
    }

    // The top of a list is a straight line, and so is a group's; its first block fits the wall below it all the same (#97).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AGroupsFirstBlock_IsFlat_AlsoWhenTheOneAfterItIsKnown(bool atOnce)
    {
        var cut = RenderGrid(Some(1200), p => p.Add(g => g.HeadingBefore, x => x switch { "i0" => "One", "i240" => "Two", _ => null }));
        await Near(cut, 4, 5);
        if (!atOnce) await Near(cut, 3, 5);
        await Near(cut, 2, 5);

        // Blocks 2 to 9 are the second group's.
        cut.FindAll(".sgrid-block")[2].Children.Count(t => Px(t, "top") == 0).Should().BeInRange(3, 5, "five columns, and a wide picture takes two");
        RiseOf(cut, 2).Should().Be(0);
        var columns = MasonryLayout.ColumnsFor(Width, 180);
        double[] Shapes(int block) => [.. All.Skip(block * 120).Take(120).Select(i => _shapes[i])];
        var third = MasonryLayout.LayOutBackward(columns, Shapes(3), MasonryLayout.LayOut(columns, Shapes(4)));
        SinkOf(cut, 3).Should().Be(third.Sink);
        Px(cut.FindAll(".sgrid-block")[3].Children[0], "top").Should().Be(columns.BoxOf(third.Tiles[0]).Top);
        FreeBetween(cut, 2).Should().BeLessThanOrEqualTo(49);
        MostFreeInside(cut, 2, 5).Should().BeLessThanOrEqualTo(49);
        AreOneWall(Boxes(cut));
    }

    [Fact]
    public async Task ABlockLaidOutBackward_StaysOnTheOneAfterIt_WhenItsShapesChange()
    {
        var cut = RenderGrid(Some(1200));
        await Near(cut, 6, 7);
        await Near(cut, 5, 7);
        var (before, six) = (Block(cut, 5), Block(cut, 6));

        _shapes["i610"] = 0.45; // in block 5
        cut.Render();

        Block(cut, 5).Tiles.Should().NotEqual(before.Tiles);
        Block(cut, 5).Tiles.TakeLast(100).Select(WithoutTop).Should().Equal(before.Tiles.TakeLast(100).Select(WithoutTop), "it is laid out from below");
        Block(cut, 6).Should().BeEquivalentTo(six);
        AreOneWall(Boxes(cut));

        // Its box grew upward, and the tops are counted from there.
        static string WithoutTop(string? style) => Regex.Replace(style!, "top:[^;]*;", "");
    }

    /// <summary>
    /// What is free between two blocks beyond the gap, in the column where it is most: at a seam more than a hole beside a wide picture, a
    /// quarter of a column (48 px).
    /// </summary>
    private static int FreeBetween(IRenderedComponent<IComponent> cut, int above, int columns = 5, double width = Width)
    {
        var boxes = Boxes(cut);
        IEnumerable<(int Left, int Top, int Width, int Height)> Of(int block) =>
            cut.FindAll($".sgrid-block[data-b=\"{block}\"] > .sgrid-tile").Select(t => boxes[t.GetAttribute("aria-label")!]);
        var (upper, lower) = (Of(above).ToList(), Of(above + 1).ToList());
        return Enumerable.Range(0, columns).Select(c => (int)((c + .5) * width / columns)).Max(x =>
            lower.Where(t => t.Left < x && x < t.Left + t.Width).Min(t => t.Top) - upper.Where(t => t.Left < x && x < t.Left + t.Width).Max(t => t.Top + t.Height) - 8);
    }

    /// <summary>What is free in any column between two tiles of these blocks, which are drawn and of one group, beyond the gap: where it is most.</summary>
    private static int MostFreeInside(IRenderedComponent<IComponent> cut, int first, int last, int columns = 5, double width = Width)
    {
        var boxes = Boxes(cut);
        var tiles = Enumerable.Range(first, last - first + 1).SelectMany(b => cut.FindAll($".sgrid-block[data-b=\"{b}\"] > .sgrid-tile"))
            .Select(t => boxes[t.GetAttribute("aria-label")!]).OrderBy(t => t.Top).ToList();
        return Enumerable.Range(0, columns).Select(c => (c + .5) * width / columns).Max(x =>
        {
            var column = tiles.Where(t => t.Left < x && x < t.Left + t.Width).ToList();
            return column.Zip(column.Skip(1)).Max(t => t.Second.Top - t.First.Top - t.First.Height - 8);
        });
    }

    // #97: End, and all the way up. The blocks at the top are known since the page was opened, or not any more; the wall from below meets them, or
    // the straight line at the top.
    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 3)]
    [InlineData(false, 1)]
    [InlineData(false, 3)]
    public async Task FromBelowToTheTop_NoSeam_AndNothingOnThePageMoves(bool knowsTheTop, int step)
    {
        var cut = RenderGrid(Some(1200), p => p.Add(g => g.TileSize, 180));
        await Near(cut, 0, 1);
        await Near(cut, 8, 9);
        if (!knowsTheTop) cut.Render(p => p.Add(g => g.TileSize, 260));
        var columns = knowsTheTop ? 5 : 3;
        for (var first = 8; first > 0;)
        {
            var before = Drawn(cut).ToDictionary(b => b, b => Block(cut, b));
            first = Math.Max(0, first - step);

            await Near(cut, first, first + step + 1);

            foreach (var b in Drawn(cut).Where(before.ContainsKey)) Block(cut, b).Should().BeEquivalentTo(before[b], o => o.WithStrictOrdering());
            MostFreeInside(cut, first, Drawn(cut)[^1], columns).Should().BeLessThanOrEqualTo(columns == 5 ? 49 : 83, $"from block {first}: a quarter column");
            AreOneWall(Boxes(cut));
        }

        cut.FindAll(".sgrid-block")[0].Children.Where(t => Px(t, "top") == 0).Sum(t => Px(t, "width") + 8).Should().BeInRange(1005, 1011, "the top is a straight line");

        // And down again it is the same wall.
        await Near(cut, 0, 9);
        MostFreeInside(cut, 0, 9, columns).Should().BeLessThanOrEqualTo(columns == 5 ? 49 : 83);
        AreOneWall(Boxes(cut));
    }

    // Pictures of one shape: no swap between two columns changes anything, and a row with holes would be left.
    [Theory]
    [InlineData(1.0)]
    [InlineData(2 / 3.0)]
    [InlineData(16 / 9.0)]
    public async Task FromBelowToTheTop_NoSeam_WhenAllPicturesAreAlike(double shape)
    {
        foreach (var item in All) _shapes[item] = shape;
        var cut = RenderGrid(Some(1180), p => p.Add(g => g.TileSize, 125)); // seven columns of 136 px
        await Near(cut, 9, 9);

        for (var first = 7; first >= 0; first--)
        {
            await Near(cut, first, first + 2);
            MostFreeInside(cut, first, first + 2, 7).Should().BeLessThanOrEqualTo(35);
        }
    }

    // Its picture is drawn anew between two blocks that are on the page and stay.
    [Fact]
    public async Task ABlockBetweenTwoWalls_FitsThemStill_WhenItsShapesChange()
    {
        var cut = RenderGrid(Some(1200));
        await Near(cut, 0, 1);
        await Near(cut, 3, 4);
        await Near(cut, 1, 4);
        var (one, two, three) = (Block(cut, 1), Block(cut, 2), Block(cut, 3));
        (RiseOf(cut, 2), SinkOf(cut, 2)).Should().Match<(int Rise, int Sink)>(x => x.Rise > 0 && x.Sink == 0, "it stands on a flat one");

        foreach (var item in new[] { "i300", "i310" }) // in block 2
        {
            _shapes[item] = 0.45;
            cut.Render();

            Block(cut, 2).Tiles.Should().NotEqual(two.Tiles);
            Block(cut, 1).Should().BeEquivalentTo(one);
            Block(cut, 3).Should().BeEquivalentTo(three);
            MostFreeInside(cut, 1, 4).Should().BeLessThanOrEqualTo(49);
            AreOneWall(Boxes(cut));
            two = Block(cut, 2);
        }

        // Now what it stands on: that one goes on from it, and the next one stays.
        var four = Block(cut, 4);
        _shapes["i400"] = 0.45; // in block 3
        cut.Render();
        Block(cut, 2).Should().BeEquivalentTo(two);
        MostFreeInside(cut, 1, 4).Should().BeLessThanOrEqualTo(49);
        Block(cut, 4).Tiles.Should().NotEqual(four.Tiles, "it went on from block 3");
    }

    // Review round 1: the grid lays out what it drew before the change at once, the page then goes to its top, and the wall that came down from
    // there met that older one. The page of the first case shows blocks 4 to 6 when "Masonry" is clicked.
    [Theory]
    [InlineData("another layout")]
    [InlineData("another order")]
    public async Task FromTheTopDown_NoSeam_WhereTheUserWasBefore(string change)
    {
        var cut = RenderGrid(Some(1200), layout: change == "another layout" ? GridLayout.Showcase : GridLayout.Masonry);
        await Near(cut, 4, 6);
        if (change == "another layout") cut.Render(p => p.Add(g => g.Layout, GridLayout.Masonry));
        else cut.Render(p => p.Add(g => g.Items, (IReadOnlyList<string>)[.. Some(1200).Reverse()]));
        RiseOf(cut, 4).Should().Be(0, "it was laid out at once, before the page went to its top");

        await Near(cut, 0, 1);
        Px(cut.Find(".sgrid-block[data-b=\"4\"]"), "margin-top").Should().NotBeNull("nothing has reached it yet");
        await Near(cut, 1, 3);

        // It is forgotten when the wall reaches it, with the two that went on from it: as high as the others on average.
        var far = cut.FindAll(".sgrid-block").Skip(4).Take(3).Select(b => b.GetAttribute("style")).ToList();
        var room = Enumerable.Range(0, 4).Sum(b => Px(cut.FindAll(".sgrid-block")[b], "height")!.Value - RiseOf(cut, b));
        far.Should().Equal(Enumerable.Repeat($"height:{Math.Ceiling(120 * (room / 480.0))}px", 3));

        await Near(cut, 2, 7);
        Enumerable.Range(2, 5).Select(b => FreeBetween(cut, b)).Should().OnlyContain(free => free <= 49);
        Enumerable.Range(3, 5).Select(b => RiseOf(cut, b)).Should().OnlyContain(rise => rise > 0);
        AreOneWall(Boxes(cut));
    }

    // ---------- a list that starts anew ----------

    // Ten columns of 126 px, as in the page: a block is so low that the second one is within reach of the top.
    private const double TenColumns = 1336;

    // Another sort about 260 pictures down, with ten columns: block 1 was drawn there, and stays drawn when the page is at its top. 169 px were free
    // between it and block 0.
    [Theory]
    [InlineData("another order")]
    [InlineData("another layout")]
    public async Task AListThatStartsAnew_IsDrawnFromItsFirstBlock(string change)
    {
        var cut = RenderGrid(Some(1200), p => p.Add(g => g.TileSize, 120).Add(g => g.StartsAnew, "one"),
            layout: change == "another layout" ? GridLayout.Showcase : GridLayout.Masonry);
        await Near(cut, 1, 3, TenColumns);
        var older = cut.Instance.Cut;

        cut.Render(p =>
        {
            p.Add(g => g.StartsAnew, "two");
            if (change == "another layout") p.Add(g => g.Layout, GridLayout.Masonry);
            else p.Add(g => g.Items, (IReadOnlyList<string>)[.. Some(1200).Reverse()]);
        });

        Drawn(cut).Should().Equal(0, 1);
        cut.FindAll(".sgrid-block").Skip(2).Should().OnlyContain(b => !b.GetAttribute("style")!.Contains("margin"), "nothing of the old place is kept");
        cut.Find(".sgrid").GetAttribute("data-anew").Should().Be("1", "the script goes to the top for it, before it measures");
        JSInterop.Invocations["dnShell.windowGridRendered"].Should().NotBeEmpty();
        FreeBetween(cut, 0, 10, TenColumns).Should().BeLessThanOrEqualTo(32);

        // The script had measured the old place before it heard of the change.
        await cut.InvokeAsync(() => cut.Instance.NearAsync(older, 1, 3, 0, TenColumns));
        Drawn(cut).Should().Equal(0, 1);

        await Near(cut, 1, 4, TenColumns);
        Enumerable.Range(1, 3).Select(b => FreeBetween(cut, b, 10, TenColumns)).Should().OnlyContain(free => free <= 32);
    }

    // A filter that hides nothing, or a sort that gives the same order: the very same list, and yet the page goes to its top.
    [Fact]
    public async Task TheSamePicturesUnderAnotherFilter_KeepNothingOfTheOldPlace()
    {
        var cut = RenderGrid(Some(1200), p => p.Add(g => g.StartsAnew, "one"));
        await Near(cut, 4, 6);

        cut.Render(p => p.Add(g => g.StartsAnew, "two"));

        Drawn(cut).Should().Equal(0, 1);
        cut.FindAll(".sgrid-block").Skip(2).Should().OnlyContain(b => !b.GetAttribute("style")!.Contains("margin"));
    }

    // Review round 2: grouped by day two blocks are two days, however small, and ten pictures were drawn where 75 had been.
    [Theory]
    [InlineData(5, 1200, 240)]
    [InlineData(7, 1200, 245)] // the group the 240th picture is in, to its end
    [InlineData(0, 1200, 240)]
    [InlineData(5, 100, 100)]
    [InlineData(0, 100, 100)]
    public async Task AListThatStartsAnew_IsDrawnWithTwoBlocksWorthOfPictures(int perGroup, int count, int drawn)
    {
        var cut = RenderGrid(Some(count), p => p.Add(g => g.StartsAnew, "one")
            .Add(g => g.HeadingBefore, perGroup == 0 ? null : x => int.Parse(x[1..], CultureInfo.InvariantCulture) % perGroup == 0 ? "From " + x : null));
        await Near(cut, 0, 14);

        cut.Render(p => p.Add(g => g.StartsAnew, "two"));

        cut.FindAll(".sgrid-tile").Select(t => t.GetAttribute("aria-label")).Should().Equal(Some(drawn));
    }

    // The old place was asked for, and its pictures' sizes were still being read.
    [Fact]
    public async Task WhatWasBeingPreparedAtTheOldPlace_IsNotDrawn_WhenTheListStartsAnew()
    {
        var held = new List<(TaskCompletionSource Done, CancellationToken Token)>();
        var holds = false;
        var cut = RenderGrid(Some(1200), p => p.Add(g => g.StartsAnew, "one").Add(g => g.Prepare, (_, ct) =>
        {
            if (!holds) return Task.CompletedTask;
            held.Add((new TaskCompletionSource(), ct));
            return held[^1].Done.Task;
        }));
        await Near(cut, 0, 1);
        holds = true;
        var near = Near(cut, 5, 6);

        // The same list in the same blocks: nothing else would ask for anything.
        cut.Render(p => p.Add(g => g.StartsAnew, "two"));
        held.Should().ContainSingle().Which.Token.IsCancellationRequested.Should().BeTrue();
        await cut.InvokeAsync(() => held[0].Done.SetResult());
        await near.WaitAsync(TimeSpan.FromSeconds(10));

        Drawn(cut).Should().Equal(0, 1);
    }

    [Fact]
    public async Task TheSameList_TheFirstRender_AndNone_StartNothingAnew()
    {
        var cut = RenderGrid(Some(1200), p => p.Add(g => g.StartsAnew, "one"));
        cut.Find(".sgrid").HasAttribute("data-anew").Should().BeFalse("the first render is no change");
        await Near(cut, 4, 5);
        var before = (cut.Instance.Cut, Block(cut, 4).Style);

        cut.Render(p => p.Add(g => g.StartsAnew, "one"));
        cut.Render(p => p.Add(g => g.StartsAnew, null));
        cut.Render(p => p.Add(g => g.StartsAnew, "two"));

        (cut.Instance.Cut, Block(cut, 4).Style).Should().Be(before);
        Drawn(cut).Should().Equal(4, 5);
        cut.Find(".sgrid").HasAttribute("data-anew").Should().BeFalse();
    }

    [Theory]
    [InlineData(GridLayout.Grid)]
    [InlineData(GridLayout.Showcase)]
    public async Task InTheOtherLayouts_StartsAnewChangesNothing(GridLayout layout)
    {
        static string Markup(IRenderedComponent<IComponent> cut) =>
            Regex.Replace(Regex.Replace(cut.Markup, "blazor:elementReference=\"[^\"]*\"", ""), "(blazor:on\\w+)=\"\\d+\"", "$1");

        var with = RenderGrid(Some(1200), p => p.Add(g => g.StartsAnew, "one"), layout: layout);
        var without = RenderGrid(Some(1200), layout: layout);
        Markup(with).Should().Be(Markup(without));
        await Near(with, 4, 6);
        await Near(without, 4, 6);

        IReadOnlyList<string> other = [.. Some(1200).Reverse()];
        with.Render(p => p.Add(g => g.StartsAnew, "two").Add(g => g.Items, other));
        without.Render(p => p.Add(g => g.Items, other));

        Drawn(with).Should().Equal(4, 5, 6);
        Markup(with).Should().Be(Markup(without));
        with.Instance.Cut.Should().Be(without.Instance.Cut);

        // Another layout than Masonry is none either.
        with.Render(p => p.Add(g => g.StartsAnew, "three").Add(g => g.Layout, layout == GridLayout.Grid ? GridLayout.Showcase : GridLayout.Grid));
        Drawn(with).Should().Equal(4, 5, 6);
    }

    // The same when it is reached, and drawn, in one step: a fast scroll. Its tiles were not on the page, so none of them moves.
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    public async Task AnOlderWallThatComesNearWithTheNewOne_GivesWayToo(int first, int last)
    {
        var cut = RenderGrid(Some(1200), layout: GridLayout.Showcase);
        await Near(cut, 3, 5);
        cut.Render(p => p.Add(g => g.Layout, GridLayout.Masonry));
        await Near(cut, 9, 9); // another place, so that nothing of it is on the page
        if (first > 0) await Near(cut, 0, first - 1);

        await Near(cut, first, last + 3);

        Enumerable.Range(first, last + 3 - first).Select(b => FreeBetween(cut, b)).Should().OnlyContain(free => free <= 49);
        AreOneWall(Boxes(cut));
    }

    // Two older walls one after the other: only the one that is reached goes, until the other is reached too.
    [Fact]
    public async Task OnlyTheWallThatIsReached_IsForgotten()
    {
        var cut = RenderGrid(Some(1200));
        await Near(cut, 3, 4);
        await Near(cut, 7, 8);

        await Near(cut, 1, 2);
        IsLaidOut().Should().Equal(true, true, true, false, false, false, false, true, true, false);

        await Near(cut, 3, 6);
        IsLaidOut().Should().Equal(true, true, true, true, true, true, true, false, false, false);

        IEnumerable<bool> IsLaidOut() => cut.FindAll(".sgrid-block").Select(b => b.GetAttribute("style")!.Contains("margin"));
    }

    // #97: a block that fits both has made one wall of the two, so none of it may stay without the rest.
    [Fact]
    public async Task TwoWallsThatHaveMet_AreForgottenTogether()
    {
        var cut = RenderGrid(Some(1200));
        await Near(cut, 3, 4);
        await Near(cut, 7, 8);
        await Near(cut, 5, 8); // 5 goes on from 4, and 6 fits 5 and 7

        await Near(cut, 1, 2);
        cut.FindAll(".sgrid-block").Select(b => b.GetAttribute("style")!.Contains("margin"))
            .Should().Equal(true, true, true, false, false, false, false, false, false, false);

        await Near(cut, 2, 9);
        MostFreeInside(cut, 2, 9).Should().BeLessThanOrEqualTo(49);
    }

    // It was on the page a moment ago, but the page has gone elsewhere.
    [Fact]
    public async Task AWallThatHasLeftThePageInTheSameStep_GivesWay()
    {
        var cut = RenderGrid(Some(1200));
        await Near(cut, 4, 6);

        await Near(cut, 2, 3);
        await Near(cut, 3, 5);

        Enumerable.Range(3, 2).Select(b => FreeBetween(cut, b)).Should().OnlyContain(free => free <= 49);
    }

    // What is on the page stays, also when only the end of that wall is there; the block above it fits both (#97).
    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public async Task AWallThatIsOnThePage_NeverGivesWay(int first)
    {
        var cut = RenderGrid(Some(1200));
        await Near(cut, 4, 6);
        await Near(cut, first, 6);
        var before = Enumerable.Range(first, 7 - first).Select(b => Block(cut, b)).ToList();

        await Near(cut, 2, 6);

        Enumerable.Range(first, 7 - first).Select(b => Block(cut, b)).Should().BeEquivalentTo(before, o => o.WithStrictOrdering());
        RiseOf(cut, 4).Should().Be(0);
        RiseOf(cut, 2).Should().BePositive("blocks 0 and 1 were known, so it came from above");
        RiseOf(cut, 3).Should().BePositive();
        MostFreeInside(cut, 2, 6).Should().BeLessThanOrEqualTo(49);
        AreOneWall(Boxes(cut));
    }

    // What lies above the view and is not drawn must not be laid out anew: what goes on from it is in the view, and would move.
    [Fact]
    public async Task AnotherShapeInABlockThatIsNotDrawn_WaitsUntilItIsDrawnAgain()
    {
        var cut = RenderGrid(Some(1200));
        await Near(cut, 0, 3);
        await Near(cut, 2, 3);
        var before = Enumerable.Range(0, 4).Select(b => Block(cut, b)).ToList();

        _shapes["i130"] = 0.45; // in block 1
        cut.Render();

        Enumerable.Range(0, 4).Select(b => Block(cut, b)).Should().BeEquivalentTo(before, o => o.WithStrictOrdering());

        await Near(cut, 1, 3);
        cut.FindAll(".sgrid-block")[1].GetAttribute("style").Should().NotBe(before[1].Style);
        Block(cut, 2).Tiles.Should().NotEqual(before[2].Tiles, "it goes on from it");
        AreOneWall(Boxes(cut));
    }

    [Fact]
    public async Task WhatABlockStoodOn_GivesWay_WhenItGoesOnFromTheOneAboveInstead()
    {
        var cut = RenderGrid(Some(1200));
        await Near(cut, 6, 7);
        await Near(cut, 4, 7);
        await Near(cut, 4, 5);
        var four = Block(cut, 4);

        _shapes["i605"] = 0.45; // in block 5, which stood on 6
        cut.Render();

        Block(cut, 4).Should().BeEquivalentTo(four);
        await Near(cut, 4, 7);
        Enumerable.Range(4, 3).Select(b => FreeBetween(cut, b)).Should().OnlyContain(free => free <= 49);
        AreOneWall(Boxes(cut));
    }

    // Any way through the list: no tile that is on the page moves in its block, none comes closer to another than the gap, and no group has a seam (#97).
    [Fact]
    public async Task HoweverTheUserMoves_NoTileOnThePageMoves()
    {
        for (var seed = 0; seed < 12; seed++)
        {
            var random = new Random(seed);
            var cut = RenderGrid(Some(1200), p => p.Add(g => g.HeadingBefore, seed % 3 == 0 ? x => x is "i0" or "i500" ? "From " + x : null : null));
            await Near(cut, 0, 1);
            var first = 0;
            for (var step = 0; step < 20; step++)
            {
                var before = Drawn(cut).ToDictionary(b => b, b => Block(cut, b));
                first = Math.Clamp(random.Next(4) == 0 ? random.Next(10) : first + random.Next(-2, 3), 0, 9);
                await Near(cut, first, first + random.Next(1, 4));

                foreach (var b in Drawn(cut).Where(before.ContainsKey))
                    (Block(cut, b).Style == before[b].Style && Block(cut, b).Tiles.SequenceEqual(before[b].Tiles)).Should().BeTrue($"seed {seed}, step {step}, block {b}");

                var boxes = Boxes(cut).Values.OrderBy(t => t.Top).ToList();
                foreach (var x in Enumerable.Range(0, 5).Select(c => (c + .5) * Width / 5))
                {
                    var column = boxes.Where(t => t.Left < x && x < t.Left + t.Width).ToList();
                    column.Zip(column.Skip(1)).All(t => t.Second.Top - t.First.Top - t.First.Height >= 8).Should().BeTrue($"seed {seed}, step {step}");
                }

                // Blocks 0 to 4 are the first group's: 500 pictures.
                var drawn = Drawn(cut);
                foreach (var group in drawn.GroupBy(b => seed % 3 == 0 && b > 4))
                    MostFreeInside(cut, group.First(), group.Last()).Should().BeLessThanOrEqualTo(49, $"seed {seed}, step {step}");
            }
        }
    }

    // Where two walls meet, the one from above goes on, the other stays, and the last block between them fits both.
    [Fact]
    public async Task ABlockBetweenTwoThatAreKnown_GoesOnFromTheOneBefore()
    {
        var cut = RenderGrid(Some(1200));
        await Near(cut, 0, 1);
        await Near(cut, 4, 5);
        var four = Block(cut, 4);

        await Near(cut, 2, 4);

        RiseOf(cut, 2).Should().BePositive();
        RiseOf(cut, 3).Should().BePositive();
        (SinkOf(cut, 2), SinkOf(cut, 3)).Should().Be((0, 0), "and the fourth started flat");
        Block(cut, 4).Should().BeEquivalentTo(four);
        MostFreeInside(cut, 2, 4).Should().BeLessThanOrEqualTo(49);
        AreOneWall(Boxes(cut));
    }

    [Theory]
    [InlineData("another shape")]
    [InlineData("a picture leaves")]
    public async Task WhenTheBlockItStandsOnChanges_ABlockStays_AndThatOneGoesOnFromIt(string change)
    {
        var items = Some(1200);
        var cut = RenderGrid(items);
        await Near(cut, 7, 8);
        await Near(cut, 4, 8);
        var (four, five, six) = (Block(cut, 4), Block(cut, 5), Block(cut, 6));
        (SinkOf(cut, 5), RiseOf(cut, 6)).Should().Match<(int Sink, int Rise)>(x => x.Sink > 0 && x.Rise == 0);

        if (change == "another shape")
        {
            _shapes["i725"] = 0.45; // in block 6
            cut.Render();
        }
        else
        {
            cut.Render(p => p.Add(g => g.Items, (IReadOnlyList<string>)[.. items.Where(i => i != "i725")]));
        }

        Block(cut, 4).Should().BeEquivalentTo(four);
        Block(cut, 5).Should().BeEquivalentTo(five);
        Block(cut, 6).Tiles.Should().NotEqual(six.Tiles);
        RiseOf(cut, 6).Should().BeGreaterThanOrEqualTo(SinkOf(cut, 5));
        AreOneWall(Boxes(cut));

        // Nothing is left after it: it must not reach into what follows the group.
        cut.Render(p => p.Add(g => g.Items, Some(720)));
        Block(cut, 5).Tiles.Should().Equal(five.Tiles);
        SinkOf(cut, 5).Should().Be(0);
    }

    [Fact]
    public async Task AGroupsFirstBlock_StartsFlat_AndTheOthersGoOnFromIt()
    {
        var cut = RenderGrid(Some(390), p => p.Add(g => g.HeadingBefore, x => x switch { "i0" => "One", "i150" => "Two", _ => null }));

        await Near(cut, 0, 4);

        // 150 and 240 pictures: two blocks each.
        Drawn(cut).Should().Equal(0, 1, 2, 3);
        Enumerable.Range(0, 4).Select(b => RiseOf(cut, b) > 0).Should().Equal(false, true, false, true);
        cut.FindAll(".sgrid-block")[2].Children.Take(2).Select(t => Px(t, "top")).Should().Equal(0, 0);
    }

    // ---------- what is kept, and for how long ----------

    public static TheoryData<string> Changes => ["width", "tile size", "order", "groups"];

    [Theory]
    [MemberData(nameof(Changes))]
    public async Task AnotherWidth_TileSize_OrList_LaysTheWallOutAnew(string change)
    {
        var cut = RenderGrid(Some(1200), p => p.Add(g => g.TileSize, 180));
        await Near(cut, 0, 5);
        await Near(cut, 4, 5);
        var before = Block(cut, 4);
        RiseOf(cut, 4).Should().BePositive();

        if (change == "width") await Near(cut, 4, 5, 900);
        if (change == "tile size") cut.Render(p => p.Add(g => g.TileSize, 260));
        if (change == "order") cut.Render(p => p.Add(g => g.Items, (IReadOnlyList<string>)[.. Some(1200).Reverse()]));
        if (change == "groups") cut.Render(p => p.Add(g => g.HeadingBefore, x => x == "i0" ? "One" : x == "i7" ? "Two" : null));

        // Nobody knows the blocks above any more, but the one that is drawn first is known at once.
        var first = Drawn(cut)[0];
        first.Should().BeGreaterThan(2);
        RiseOf(cut, first).Should().Be(0);
        Block(cut, first).Tiles.Should().NotEqual(before.Tiles);
        cut.FindAll(".sgrid-block").Take(first).Skip(1).Where(b => b.Children.Length == 0).Should().OnlyContain(b => Px(b, "margin-top") == null);
        AreOneWall(Boxes(cut));
    }

    [Fact]
    public async Task TheSameWidth_TileSize_AndList_KeepIt()
    {
        var cut = RenderGrid(Some(1200), p => p.Add(g => g.TileSize, 180));
        await Near(cut, 0, 4);
        await Near(cut, 4, 5);
        var before = (Block(cut, 4), Block(cut, 5));

        await Near(cut, 4, 5);
        cut.Render(p => p.Add(g => g.TileSize, 180));
        cut.Render(p => p.Add(g => g.Items, Some(1200))); // another list instance that holds the same
        cut.FindAll(".sgrid-tile")[0].Click();

        (Block(cut, 4), Block(cut, 5)).Should().BeEquivalentTo(before);
        RiseOf(cut, 4).Should().BePositive();
    }

    // 1,000 px hold five columns from 161 to 193 px.
    [Fact]
    public async Task ATileSizeThatChangesNoColumn_MovesNothing()
    {
        var cut = RenderGrid(Some(1200), p => p.Add(g => g.TileSize, 180));
        await Near(cut, 0, 4);
        await Near(cut, 4, 5);
        var before = cut.FindAll(".sgrid-block").Take(6).Select((_, b) => Block(cut, b)).ToList();

        cut.Render(p => p.Add(g => g.TileSize, 170));
        cut.FindAll(".sgrid-block").Take(6).Select((_, b) => Block(cut, b)).Should().BeEquivalentTo(before, o => o.WithStrictOrdering());

        cut.Render(p => p.Add(g => g.TileSize, 200));
        Block(cut, 4).Tiles.Should().NotEqual(before[4].Tiles, "four columns");
    }

    // Deleting a picture, or marking it, must not throw the pictures above it about.
    [Fact]
    public async Task APictureThatLeaves_MovesNothingAboveItsBlock()
    {
        var items = Some(1200);
        var cut = RenderGrid(items);
        await Near(cut, 0, 5);
        await Near(cut, 3, 5);
        var above = Enumerable.Range(0, 4).Select(b => Block(cut, b)).ToList();
        var tiles = Block(cut, 4).Tiles;

        cut.Render(p => p.Add(g => g.Items, (IReadOnlyList<string>)[.. items.Where(i => i != "i500")]));

        Enumerable.Range(0, 4).Select(b => Block(cut, b)).Should().BeEquivalentTo(above, o => o.WithStrictOrdering());
        Block(cut, 4).Tiles.Take(20).Should().Equal(tiles.Take(20), "the ones before it in its own block neither");
        Block(cut, 4).Tiles.Should().NotEqual(tiles);
        RiseOf(cut, 5).Should().BePositive("the wall goes on");
        AreOneWall(Boxes(cut));
    }

    // A new picture is drawn before its size is read, and a changed file changes no list: the block follows its shape.
    [Fact]
    public async Task APictureWithAnotherShape_LaysItsBlockOutAnew_AndThoseThatGoOnFromIt()
    {
        var cut = RenderGrid(Some(1200));
        await Near(cut, 0, 4);
        await Near(cut, 1, 3);
        var before = Enumerable.Range(0, 5).Select(b => Block(cut, b)).ToList();

        _shapes["i250"] = 0.45; // in block 2
        cut.Render();

        Block(cut, 0).Style.Should().Be(before[0].Style);
        Block(cut, 1).Should().BeEquivalentTo(before[1]);
        Block(cut, 2).Tiles.Take(10).Should().Equal(before[2].Tiles.Take(10));
        Block(cut, 2).Tiles.Should().NotEqual(before[2].Tiles);
        Block(cut, 3).Tiles.Should().NotEqual(before[3].Tiles);
        Block(cut, 4).Style.Should().NotContain("margin-top", "it went on from a block that is another one now");
        AreOneWall(Boxes(cut));

        // One that started flat still does: it had its place.
        await Near(cut, 8, 9);
        _shapes["i1000"] = _shapes["i1000"] == 1 ? 2 : 1;
        await Near(cut, 7, 9);
        RiseOf(cut, 8).Should().Be(0);
    }

    // ---------- only a windowed grid draws it, and nobody else notices ----------

    [Fact]
    public void WithoutWindowed_ItIsDrawnAsGrid()
    {
        static string Markup(IRenderedComponent<IComponent> cut) =>
            Regex.Replace(Regex.Replace(cut.Markup, "blazor:elementReference=\"[^\"]*\"", ""), "(blazor:on\\w+)=\"\\d+\"", "$1");

        var masonry = RenderGrid(Some(30), windowed: false);
        var grid = RenderGrid(Some(30), windowed: false, layout: GridLayout.Grid);

        masonry.Find(".sgrid").ClassList.Should().Contain("sgrid-grid");
        Markup(masonry).Should().Be(Markup(grid));
    }

    [Fact]
    public async Task ItsTiles_AreSelectedLikeAnyOther_AndTheLeadingTileIsNoPartOfTheWall()
    {
        var cut = RenderGrid(Some(500), p => p.Add(g => g.Leading, (RenderFragment)(b => b.AddContent(0, "+"))));
        await Near(cut, 0, 0);

        cut.Find(".sgrid").FirstElementChild!.ClassList.Should().Contain("sgrid-leading");
        cut.FindAll(".sgrid-tile")[0].GetAttribute("style").Should().StartWith("left:0px;top:0px;");
        cut.FindAll(".sgrid-tile")[3].Click();
        await Near(cut, 3, 4);
        cut.FindAll(".sgrid-tile")[2].Click(new MouseEventArgs { ShiftKey = true });
        _selection.SelectedInOrder.Should().Equal(Some(363).Skip(3));
        cut.Find(".sgrid").KeyDown(new KeyboardEventArgs { Key = "a", CtrlKey = true });
        _selection.Count.Should().Be(500);
    }

    // A flat picture in one column is 30 px high at the smallest size: the parts of a tile that lie one above the other have no room there.
    [Fact]
    public void TheStyleSheet_MakesRoomInALowTile()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DiffusionNexus.Studio.slnx"))) root = Path.GetDirectoryName(root)!;
        var css = Regex.Replace(File.ReadAllText(Path.Combine(root, "src", "DiffusionNexus.Studio.Electron", "wwwroot", "app.css")), @"\s+", " ");

        css.Should().Contain(".sgrid-masonry .ga-tile { container-type: size; }")
            .And.Contain("@container (max-height: 40px) { .sgrid-masonry .ga-name { display: none; } }")
            .And.Contain("@container (max-height: 52px) { .sgrid-masonry .ga-tile .chip.nsfw { right: 34px; } }")
            .And.Contain("@container (max-height: 52px) { .sgrid-masonry .ga-not-checked { display: none; } }")
            .And.Contain("@container (max-height: 82px) and (max-width: 200px) { .sgrid-masonry .ga-tile:has(.ds-video-mark) .ga-not-checked { display: none; } }")
            .And.Contain("@container (max-height: 125px) { .sgrid-masonry .ga-blur .ds-film, .sgrid-masonry .ga-blur .ds-thumb .ds-nopic { visibility: hidden; } }");
    }

    // The style sheet's half. What it does was seen in a browser (plan of #84, task 5).
    [Theory]
    [InlineData(".sgrid", "gap: 8px")]
    [InlineData(".sgrid-masonry", "scrollbar-gutter: stable")]
    [InlineData(".sgrid-masonry .sgrid-block", "position: relative")]
    [InlineData(".sgrid-masonry .sgrid-block", "display: block")]
    [InlineData(".sgrid-masonry .sgrid-block", "pointer-events: none")]
    [InlineData(".sgrid-masonry .sgrid-block > .sgrid-tile", "position: absolute")]
    [InlineData(".sgrid-masonry .sgrid-block > .sgrid-tile", "pointer-events: auto")]
    [InlineData(".sgrid-masonry .ga-blur .ds-thumb .ds-nopic", "padding-top: 18cqh")]
    public void TheStyleSheet_PlacesTheBlocksAndTheirTiles(string selector, string declaration)
    {
        MasonryLayout.Gap.Should().Be(8, "the first line of these is the same number");
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DiffusionNexus.Studio.slnx"))) root = Path.GetDirectoryName(root)!;
        var css = File.ReadAllText(Path.Combine(root, "src", "DiffusionNexus.Studio.Electron", "wwwroot", "app.css"));
        css = Regex.Replace(css, @"/\*.*?\*/", "", RegexOptions.Singleline);

        var rule = Regex.Match(css, @"(?:^|\}|,)\s*" + Regex.Escape(selector).Replace(@"\ ", @"\s+") + @"\s*\{([^}]*)\}");

        rule.Success.Should().BeTrue($"app.css has a rule for {selector}");
        rule.Groups[1].Value.Should().Contain(declaration + ";");

        // After the rule that takes a near block's box away: both are as specific.
        css.IndexOf(".sgrid-masonry .sgrid-block {", StringComparison.Ordinal).Should().BeGreaterThan(css.IndexOf(".sgrid-block.near {", StringComparison.Ordinal));
    }
}
