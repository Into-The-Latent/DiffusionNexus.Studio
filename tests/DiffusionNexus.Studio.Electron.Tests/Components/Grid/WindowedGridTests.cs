using AngleSharp.Dom;
using Bunit;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Electron.Components.Grid;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Grid;

/// <summary>
/// The shared grid with only the tiles near the view drawn (#74). What is near is measured by shell.js in the browser; here
/// the test says it, as the script does, through <c>NearAsync</c>.
/// </summary>
public class WindowedGridTests : BunitContext
{
    // A rule that broke must fail its test, not hang it.
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    private readonly SelectionModel<string> _selection = new();

    public WindowedGridTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    // The same instances in every list, as a page hands them: the grid and the selection know an item by its reference.
    private static readonly string[] All = [.. Enumerable.Range(0, 1200).Select(i => "i" + i)];

    private static IReadOnlyList<string> Some(int count) => [.. All.Take(count)];

    private static RenderFragment<string> PlainTile => x => b => b.AddContent(0, x);

    private IRenderedComponent<SelectableGrid<string>> RenderGrid(
        IReadOnlyList<string> items, Action<ComponentParameterCollectionBuilder<SelectableGrid<string>>>? more = null, bool windowed = true) =>
        Render<SelectableGrid<string>>(p =>
        {
            p.Add(g => g.Items, items)
                .Add(g => g.Selection, _selection)
                .Add(g => g.Tile, PlainTile)
                .Add(g => g.Title, x => x)
                .Add(g => g.Windowed, windowed)
                .Add(g => g.SelectionChanged, () => { });
            more?.Invoke(p);
        });

    private static Task Near(IRenderedComponent<SelectableGrid<string>> cut, int first, int last, double perItem = 12) =>
        cut.InvokeAsync(() => cut.Instance.NearAsync(cut.Instance.Cut, first, last, perItem));

    /// <summary>The blocks in order: "120" for one with that many tiles, its style for one without.</summary>
    private static IEnumerable<string?> Blocks<T>(IRenderedComponent<T> cut) where T : IComponent => cut.FindAll(".sgrid-block").Select(b =>
        b.ClassList.Contains("near") ? b.Children.Length.ToString() : b.GetAttribute("style"));

    private static IEnumerable<string?> Tiles<T>(IRenderedComponent<T> cut) where T : IComponent =>
        cut.FindAll(".sgrid-tile").Select(t => t.GetAttribute("aria-label"));

    [Fact]
    public void WithoutWindowed_EveryTileIsDrawn_AndThereAreNoBlocks()
    {
        var cut = RenderGrid(Some(500), windowed: false);

        cut.FindAll(".sgrid > .sgrid-tile").Should().HaveCount(500);
        cut.FindAll(".sgrid-block").Should().BeEmpty();
        var tile = cut.Find(".sgrid-tile");
        (tile.HasAttribute("data-i"), tile.HasAttribute("aria-setsize"), tile.HasAttribute("aria-posinset")).Should().Be((false, false, false));
        JSInterop.VerifyNotInvoke("dnShell.windowGrid");

        cut.Find(".sgrid").HasAttribute("data-cut").Should().BeFalse();

        // Read at the first render only.
        cut.Render(p => p.Add(g => g.Windowed, true));
        cut.FindAll(".sgrid-block").Should().BeEmpty();
    }

    [Fact]
    public void AtTheStart_TheFirstTwoBlocksAreDrawn_AndTheOthersAreAsHighAsTheirTiles()
    {
        var cut = RenderGrid(Some(500));

        Blocks(cut).Should().Equal("120", "120", "height:1440px", "height:1440px", "height:240px");
        Tiles(cut).Should().Equal(Some(240));
        cut.FindAll(".sgrid-block").Select(b => b.GetAttribute("data-b")).Should().Equal("0", "1", "2", "3", "4");
        cut.FindAll(".sgrid-block").Should().OnlyContain(b => b.GetAttribute("role") == "presentation");
    }

    [Fact]
    public async Task OnlyTheBlocksNearTheView_HoldTiles()
    {
        var cut = RenderGrid(Some(500));

        await Near(cut, 2, 3, 20);

        Blocks(cut).Should().Equal("height:2400px", "height:2400px", "120", "120", "height:400px");
        Tiles(cut).Should().Equal(Some(480).Skip(240));
    }

    [Theory]
    [InlineData(3, 99, new[] { 3, 4 })]
    [InlineData(-5, 0, new[] { 0 })]
    [InlineData(50, 60, new[] { 4 })]
    [InlineData(2, 1, new[] { 2 })]
    public async Task BlocksThereAreNot_AreNotAskedFor(int first, int last, int[] drawn)
    {
        var cut = RenderGrid(Some(500));

        await Near(cut, first, last);

        cut.FindAll(".sgrid-block.near").Select(b => int.Parse(b.GetAttribute("data-b")!)).Should().Equal(drawn);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(0)]
    [InlineData(-3)]
    public async Task AHeightThatIsNone_KeepsTheOneBefore(double perItem)
    {
        var cut = RenderGrid(Some(500));
        await Near(cut, 0, 1, 20);

        await Near(cut, 0, 2, perItem);

        Blocks(cut).Should().Equal("120", "120", "120", "height:2400px", "height:400px");
    }

    // The tiles around one may not be there to count, so each says where it is.
    [Fact]
    public async Task ATile_SaysItsPlace_AndAFarBlockIsNotReadOut()
    {
        var cut = RenderGrid(Some(500));
        await Near(cut, 1, 1);

        var tile = cut.Find(".sgrid-tile");
        (tile.GetAttribute("data-i"), tile.GetAttribute("aria-setsize"), tile.GetAttribute("aria-posinset")).Should().Be(("120", "500", "121"));
        cut.FindAll(".sgrid-block.far").Should().OnlyContain(b => b.GetAttribute("aria-hidden") == "true" && b.ChildNodes.Length == 0);
        cut.Find(".sgrid-block.near").HasAttribute("aria-hidden").Should().BeFalse();
    }

    // Swapping the block above must not move the tiles in view (seen in the browser check of #74): each drawn block says where its
    // first tile belongs in its row, for app.css to use when the block before it is far.
    [Fact]
    public async Task ADrawnBlock_SaysHowManyTilesItsGroupHasBeforeIt()
    {
        static IEnumerable<string> Places(IRenderedComponent<SelectableGrid<string>> cut) =>
            cut.FindAll(".sgrid-block.near").Select(b => b.GetAttribute("style")!.Split(';')[0]);

        var plain = RenderGrid(Some(500));
        await Near(plain, 2, 3);
        Places(plain).Should().Equal("--place:240", "--place:360");
        plain.Find(".sgrid-block.near").GetAttribute("style").Should().Be("--place:240;--lead:var(--lead-2,0px);--break:var(--break-2,none)");

        var leading = RenderGrid(Some(300), p => p.Add(g => g.Leading, (RenderFragment)(b => b.AddContent(0, "+"))));
        Places(leading).Should().Equal("--place:1", "--place:121");

        // A heading starts a row of its own, so its tiles are counted from it.
        var headed = RenderGrid(Some(390), p => p.Add(g => g.HeadingBefore, x => x switch { "i0" => "One", "i250" => "Two", _ => null }));
        await Near(headed, 2, 4);
        Places(headed).Should().Equal("--place:240", "--place:0", "--place:120");
    }

    // ---------- the selection holds every item ----------

    [Fact]
    public async Task CtrlA_SelectsWhatIsNotDrawnToo()
    {
        var cut = RenderGrid(Some(500));

        cut.Find(".sgrid").KeyDown(new KeyboardEventArgs { Key = "a", CtrlKey = true });

        (_selection.Count, _selection.Total).Should().Be((500, 500));
        cut.FindAll(".sgrid-tile.sel").Should().HaveCount(240);
        await Near(cut, 4, 4);
        cut.FindAll(".sgrid-tile.sel").Should().HaveCount(20);
    }

    [Fact]
    public async Task ARange_SpansTheBlocksBetween_ThatAreNotDrawn()
    {
        var cut = RenderGrid(Some(500));
        cut.FindAll(".sgrid-tile")[5].Click();

        await Near(cut, 4, 4);
        cut.FindAll(".sgrid-tile")[3].Click(new MouseEventArgs { ShiftKey = true });

        _selection.SelectedInOrder.Should().Equal(Some(484).Skip(5));
        // Its first tile was gone and is drawn anew: still selected, and a click on it still works.
        await Near(cut, 0, 0);
        cut.FindAll(".sgrid-tile")[5].ClassList.Should().Contain("sel");
        cut.FindAll(".sgrid-tile")[7].Click();
        _selection.SelectedInOrder.Should().Equal("i7");
    }

    [Fact]
    public async Task TheHandlersOfTilesThatAreGone_AreDropped_ButNotThoseOfSelectedOnes()
    {
        var cut = RenderGrid(Some(1200));
        cut.FindAll(".sgrid-tile")[5].Click();

        for (var b = 1; b < 10; b++)
        {
            await Near(cut, b, b);
            cut.Instance.CachedHandlerCount.Should().BeLessThanOrEqualTo(5 * 120 + 1);
        }

        await Near(cut, 0, 0);
        cut.FindAll(".sgrid-tile")[5].Click(new MouseEventArgs { CtrlKey = true });
        _selection.Count.Should().Be(0);
    }

    // ---------- the list changes ----------

    [Fact]
    public async Task AShorterList_DrawsItsLastBlocks()
    {
        var cut = RenderGrid(Some(1000));
        await Near(cut, 6, 8, 20);

        cut.Render(p => p.Add(g => g.Items, Some(300)));
        Blocks(cut).Should().Equal("height:2400px", "height:2400px", "60");

        cut.Render(p => p.Add(g => g.Items, Some(0)));
        Blocks(cut).Should().BeEmpty();

        cut.Render(p => p.Add(g => g.Items, Some(300)));
        Blocks(cut).First().Should().Be("120");
    }

    // ---------- headings ----------

    [Fact]
    public async Task ABlock_NeverSpansAHeading_AndEveryHeadingIsDrawn()
    {
        // 250, 10 and 130 items under three headings.
        var cut = RenderGrid(Some(390), p => p.Add(g => g.HeadingBefore, x => x switch { "i0" => "One", "i250" => "Two", "i260" => "Three", _ => null }));

        cut.FindAll(".sgrid > .sgrid-group").Select(g => (g.Children[0].TextContent, g.Children.Skip(1).Count(c => c.ClassList.Contains("sgrid-block"))))
            .Should().Equal(("One", 3), ("Two", 1), ("Three", 2));
        Blocks(cut).Should().Equal("120", "120", "height:120px", "height:120px", "height:1440px", "height:120px");

        await Near(cut, 2, 4);

        Blocks(cut).Should().Equal("height:1440px", "height:1440px", "10", "10", "120", "height:120px");
        Tiles(cut).Should().Equal(Some(380).Skip(240));
        cut.FindAll(".sgrid-heading").Select(h => h.TextContent).Should().Equal("One", "Two", "Three");
        cut.FindAll(".sgrid-tile").Select(t => t.GetAttribute("data-i")).Should().Equal(Enumerable.Range(240, 140).Select(i => i.ToString()));
        foreach (var group in cut.FindAll(".sgrid-group")) group.GetAttribute("aria-labelledby").Should().Be(group.Children[0].Id);
    }

    [Fact]
    public void ItemsBeforeTheFirstHeading_LieDirectlyInTheGrid()
    {
        var cut = RenderGrid(Some(130), p => p.Add(g => g.HeadingBefore, x => x == "i125" ? "One" : null));

        cut.FindAll(".sgrid > .sgrid-block").Select(b => b.Children.Length).Should().Equal(120, 5);
        cut.FindAll(".sgrid > .sgrid-group > .sgrid-block").Select(b => b.Children.Length).Should().Equal(0);
    }

    // #76: twenty small groups were drawn as twenty blocks of 120 when the grouping was switched off, and the other way round the
    // view was all but empty until the script had measured.
    [Fact]
    public async Task AnotherGrouping_DrawsTheSamePlacesOfTheList()
    {
        Func<string, string?> byTen = x => x.EndsWith('0') ? "From " + x : null;
        var cut = RenderGrid(Some(1000), p => p.Add(g => g.HeadingBefore, byTen));
        await Near(cut, 20, 49);
        Tiles(cut).Should().Equal(Some(500).Skip(200));

        cut.Render(p => p.Add(g => g.HeadingBefore, null));
        cut.FindAll(".sgrid-block.near").Select(b => b.GetAttribute("data-b")).Should().Equal("1", "2", "3", "4");
        Tiles(cut).Should().Equal(Some(600).Skip(120));

        cut.Render(p => p.Add(g => g.HeadingBefore, byTen));
        Tiles(cut).Should().Equal(Some(600).Skip(120));

        // One more at the start, in a group of its own: the others are what they were.
        cut.Render(p => p.Add(g => g.Items, (IReadOnlyList<string>)["new0", .. Some(1000)]));
        cut.FindAll(".sgrid-tile").Should().HaveCountLessThan(500);

        cut.Render(p => p.Add(g => g.Items, Some(30)));
        Tiles(cut).Should().Equal(Some(30).Skip(20), "the last block there is");
    }

    // Review round 1 of #76: the script's report was on its way when the grouping went off, and the numbers of 41 groups of ten were
    // drawn as 41 blocks of 120.
    [Fact]
    public async Task AReportOfAnOlderCut_IsNotTaken()
    {
        Func<string, string?> byTen = x => x.EndsWith('0') ? "From " + x : null;
        var cut = RenderGrid(Some(1200), p => p.Add(g => g.HeadingBefore, byTen));
        await Near(cut, 0, 40);
        var older = cut.Instance.Cut;
        cut.Find(".sgrid").GetAttribute("data-cut").Should().Be($"{older}", "the script sends it back");

        cut.Render(p => p.Add(g => g.HeadingBefore, null));
        cut.Find(".sgrid").GetAttribute("data-cut").Should().Be($"{older + 1}");
        JSInterop.VerifyInvoke("dnShell.windowGridRendered", 2, "it is told to measure again");
        var drawn = Tiles(cut).ToList();
        drawn.Should().HaveCount(480, "the 410 places that were drawn, in whole blocks");
        await cut.InvokeAsync(() => cut.Instance.NearAsync(older, 10, 50, 300));
        Tiles(cut).Should().Equal(drawn);
        Blocks(cut).Should().Contain("height:1440px", "nor is its height taken");

        await cut.InvokeAsync(() => cut.Instance.NearAsync(older + 1, 5, 6, 12));
        Tiles(cut).Should().Equal(Some(840).Skip(600));

        // The same blocks in another order of the items are no other cut.
        cut.Render(p => p.Add(g => g.Items, (IReadOnlyList<string>)[.. Some(1200).Reverse()]));
        cut.Instance.Cut.Should().Be(older + 1);
    }

    // The same with a report that was taken, and whose tiles were still being prepared.
    [Fact]
    public async Task BlocksThatAreBeingPrepared_WhenTheListIsCutElsewhere_AreTheSamePlaces()
    {
        Func<string, string?> byTen = x => x.EndsWith('0') ? "From " + x : null;
        var preparing = new Preparing { Holds = false, Stops = true };
        var items = Some(1200);
        var cut = RenderGrid(items, p => p.Add(g => g.HeadingBefore, byTen).Add(g => g.Prepare, preparing.Prepare));
        await Near(cut, 0, 35); // 360 places: three whole blocks of the next cut, so none of them asks for anything itself
        preparing.Holds = true;
        var near = Near(cut, 10, 50);
        var held = preparing.Calls[^1];

        cut.Render(p => p.Add(g => g.HeadingBefore, null));

        held.Token.IsCancellationRequested.Should().BeTrue();
        await near.WaitAsync(Soon);
        preparing.Calls[^1].Items.Should().Equal(items.Take(600).Skip(360), "place 100 to 509 is wanted, in blocks of 120");
        await cut.InvokeAsync(() => preparing.Calls[^1].Done.SetResult());
        Tiles(cut).Should().Equal(Some(600));
    }

    // ---------- Prepare ----------

    private sealed class Preparing
    {
        public List<(IReadOnlyList<string> Items, TaskCompletionSource Done, CancellationToken Token)> Calls { get; } = [];

        public bool Holds { get; set; } = true;

        /// <summary>Ends with its token, as the Gallery's does.</summary>
        public bool Stops { get; set; }

        public Task Prepare(IReadOnlyList<string> items, CancellationToken ct)
        {
            var done = new TaskCompletionSource();
            if (Stops) ct.Register(() => done.TrySetCanceled(ct));
            Calls.Add((items, done, ct));
            if (!Holds) done.SetResult();
            return done.Task;
        }
    }

    [Fact]
    public async Task TheItemsOfBlocksThatWereNotDrawn_ArePrepared_ThenDrawn()
    {
        var preparing = new Preparing();
        var cut = RenderGrid(Some(500), p => p.Add(g => g.Prepare, preparing.Prepare));

        preparing.Calls.Should().ContainSingle().Which.Items.Should().Equal(Some(240));
        cut.FindAll(".sgrid-tile").Should().BeEmpty("they are drawn when they are prepared");
        Blocks(cut).Should().HaveCount(5);
        await cut.InvokeAsync(() => preparing.Calls[0].Done.SetResult());
        Tiles(cut).Should().Equal(Some(240));

        var near = Near(cut, 1, 2);
        preparing.Calls.Should().HaveCount(2);
        preparing.Calls[1].Items.Should().Equal(Some(360).Skip(240), "block 1 is drawn already");
        Tiles(cut).Should().Equal(Some(240), "until then what was drawn stays");
        await cut.InvokeAsync(() => preparing.Calls[1].Done.SetResult());
        await near.WaitAsync(Soon);
        Tiles(cut).Should().Equal(Some(360).Skip(120));

        await Near(cut, 0, 1);
        preparing.Calls.Should().HaveCount(2, "block 0 was drawn before");
        Tiles(cut).Should().Equal(Some(240));
    }

    [Fact]
    public async Task ANewerCall_WinsOverOneThatStillPrepares()
    {
        var preparing = new Preparing { Holds = false };
        var cut = RenderGrid(Some(1000), p => p.Add(g => g.Prepare, preparing.Prepare));
        preparing.Holds = true;

        var slow = Near(cut, 3, 3);
        var newer = Near(cut, 6, 6);
        await cut.InvokeAsync(() => preparing.Calls[2].Done.SetResult());
        await newer.WaitAsync(Soon);
        Tiles(cut).Should().Equal(Some(840).Skip(720));

        await cut.InvokeAsync(() => preparing.Calls[1].Done.SetResult());
        await slow.WaitAsync(Soon);
        Tiles(cut).Should().Equal(Some(840).Skip(720), "the older one no longer counts");
    }

    // Review round 1: a fast scroll read the sizes of nearly every picture it passed.
    [Fact]
    public async Task ANewerCall_CancelsTheOneBefore_WhichIsNoError()
    {
        var preparing = new Preparing { Holds = false, Stops = true };
        var cut = RenderGrid(Some(1000), p => p.Add(g => g.Prepare, preparing.Prepare));
        preparing.Holds = true;

        var passed = Near(cut, 3, 3);
        preparing.Calls[1].Token.IsCancellationRequested.Should().BeFalse();
        var wanted = Near(cut, 6, 6);
        preparing.Calls[1].Token.IsCancellationRequested.Should().BeTrue();
        await passed.WaitAsync(Soon);
        Tiles(cut).Should().Equal(Some(240), "what was drawn stays until the wanted ones are ready");

        await cut.InvokeAsync(() => preparing.Calls[2].Done.SetResult());
        await wanted.WaitAsync(Soon);
        Tiles(cut).Should().Equal(Some(840).Skip(720));
        Renderer.UnhandledException.IsCompleted.Should().BeFalse("a cancel is no error");

        var back = Near(cut, 3, 3);
        preparing.Calls[3].Items.Should().Equal(Some(480).Skip(360), "block 3 was never ready");
        await cut.InvokeAsync(() => preparing.Calls[3].Done.SetResult());
        await back.WaitAsync(Soon);
    }

    // Review round 2: it may run to its end although nobody waits any more, and the list is another one by then.
    [Fact]
    public async Task APrepareThatEndsAfterItWasCancelled_MarksNothing()
    {
        var preparing = new Preparing { Holds = false };
        var cut = RenderGrid(Some(600), p => p.Add(g => g.Prepare, preparing.Prepare));
        preparing.Holds = true;
        var passed = Near(cut, 3, 3);
        cut.Render(p => p.Add(g => g.Items, (IReadOnlyList<string>)[.. Some(600)]));
        preparing.Calls.Should().HaveCount(3);

        await cut.InvokeAsync(() => preparing.Calls[1].Done.SetResult());
        await passed.WaitAsync(Soon);
        var again = Near(cut, 3, 3);

        preparing.Calls[3].Items.Should().Equal(Some(480).Skip(360), "what ended late was for the list before");
        await cut.InvokeAsync(() => preparing.Calls[3].Done.SetResult());
        await again.WaitAsync(Soon);
    }

    [Fact]
    public async Task AGridThatGoes_CancelsWhatItPrepares_AndHearsOfNoErrorAnyMore()
    {
        var preparing = new Preparing { Holds = false };
        var cut = RenderGrid(Some(600), p => p.Add(g => g.Prepare, preparing.Prepare));
        preparing.Holds = true;
        var near = Near(cut, 3, 3);

        await DisposeComponentsAsync();
        preparing.Calls[1].Token.IsCancellationRequested.Should().BeTrue();
        await Renderer.Dispatcher.InvokeAsync(() => preparing.Calls[1].Done.SetException(new InvalidOperationException("Too late.")));

        // The script's call ends quietly: nobody is there to be told.
        var end = () => near.WaitAsync(Soon);
        await end.Should().NotThrowAsync();
        Renderer.UnhandledException.IsCompleted.Should().BeFalse();
        preparing.Calls.Should().HaveCount(2);
    }

    [Fact]
    public async Task APrepareThatThrows_ReachesThePage_AndTheTilesAreDrawnAllTheSame()
    {
        var preparing = new Preparing();
        var cut = RenderGrid(Some(300), p => p.Add(g => g.Prepare, preparing.Prepare));

        await cut.InvokeAsync(() => preparing.Calls[0].Done.SetException(new InvalidOperationException("No size.")));

        (await Renderer.UnhandledException.WaitAsync(TimeSpan.FromSeconds(5))).Message.Should().Be("No size.");
        cut.FindAll(".sgrid-tile").Should().HaveCount(240);
    }

    [Fact]
    public async Task ANewList_IsPreparedAgain_AndNothingGoesMeanwhile()
    {
        var preparing = new Preparing { Holds = false };
        var cut = RenderGrid(Some(300), p => p.Add(g => g.Prepare, preparing.Prepare));
        preparing.Holds = true;

        cut.Render(p => p.Add(g => g.Items, (IReadOnlyList<string>)["new", .. Some(300)]));

        preparing.Calls.Should().HaveCount(2);
        preparing.Calls[1].Items.Should().Equal((IEnumerable<string>)["new", .. Some(239)], "an item may have changed too");
        Tiles(cut).Should().Equal((IEnumerable<string>)["new", .. Some(239)]);
        await cut.InvokeAsync(() => preparing.Calls[1].Done.SetResult());

        // The same list again: nothing to do.
        cut.Render();
        preparing.Calls.Should().HaveCount(2);
    }

    // The list changes while blocks are being prepared: the same places are drawn, from the list as it is then.
    [Fact]
    public async Task AListThatChangesWhileItPrepares_IsPreparedInstead_ForTheBlocksThatWereWanted()
    {
        var preparing = new Preparing { Holds = false, Stops = true };
        var cut = RenderGrid(Some(500), p => p.Add(g => g.Prepare, preparing.Prepare));
        preparing.Holds = true;

        var near = Near(cut, 3, 4);
        cut.Render(p => p.Add(g => g.Items, Some(400)));
        await near.WaitAsync(Soon);
        preparing.Calls.Should().HaveCount(3);
        preparing.Calls[2].Items.Should().Equal(Some(400).Skip(360));
        await cut.InvokeAsync(() => preparing.Calls[2].Done.SetResult());

        Tiles(cut).Should().Equal(Some(400).Skip(360));
    }

    // ---------- the script's side ----------

    [Fact]
    public async Task TheScript_IsTold_WhenTheGridStarts_WhenItDrewOtherBlocks_AndWhenItGoes()
    {
        var cut = RenderGrid(Some(500));
        JSInterop.VerifyInvoke("dnShell.windowGrid").Arguments[1].Should().BeOfType<DotNetObjectReference<SelectableGrid<string>>>();
        JSInterop.VerifyNotInvoke("dnShell.windowGridRendered");

        await Near(cut, 1, 2);
        JSInterop.VerifyInvoke("dnShell.windowGridRendered", 1);
        await Near(cut, 1, 2);
        cut.Render();
        JSInterop.VerifyInvoke("dnShell.windowGridRendered", 1, "nothing is different");
        cut.Render(p => p.Add(g => g.Layout, GridLayout.Showcase));
        JSInterop.VerifyInvoke("dnShell.windowGridRendered", 2, "the tiles lie elsewhere");
        cut.Render(p => p.Add(g => g.Items, Some(501)));
        JSInterop.VerifyInvoke("dnShell.windowGridRendered", 3);
        cut.Render(p => p.Add(g => g.TileSize, 240));
        JSInterop.VerifyInvoke("dnShell.windowGridRendered", 4, "other tiles are near the view");
        cut.Render(p => p.Add(g => g.TileSize, 240));
        JSInterop.VerifyInvoke("dnShell.windowGridRendered", 4);

        JSInterop.VerifyNotInvoke("dnShell.unwindowGrid");
        await DisposeComponentsAsync();
        JSInterop.VerifyInvoke("dnShell.unwindowGrid");
    }

    [Fact]
    public async Task ScrollingToAnItemThatIsNotDrawn_DrawsItsBlockFirst()
    {
        var cut = RenderGrid(Some(1000));

        await cut.InvokeAsync(() => cut.Instance.ScrollToAsync(All[700]).AsTask());

        cut.FindAll(".sgrid-block.near").Select(b => b.GetAttribute("data-b")).Should().Equal("4", "5", "6");
        JSInterop.VerifyInvoke("dnShell.scrollToTileAt").Arguments[1].Should().Be(700);
        JSInterop.VerifyNotInvoke("dnShell.scrollToTile");

        // One that is drawn is only scrolled to.
        await cut.InvokeAsync(() => cut.Instance.ScrollToAsync(All[600]).AsTask());
        cut.FindAll(".sgrid-block.near").Select(b => b.GetAttribute("data-b")).Should().Equal("4", "5", "6");
        JSInterop.VerifyInvoke("dnShell.scrollToTileAt", 2);
    }

    [Fact]
    public async Task AWindowThatClosed_IsNoErrorForItsGrid()
    {
        JSInterop.SetupVoid("dnShell.unwindowGrid", _ => true).SetException(new JSDisconnectedException("The circuit is gone."));
        RenderGrid(Some(300));

        var dispose = () => DisposeComponentsAsync();

        await dispose.Should().NotThrowAsync();
        Renderer.UnhandledException.IsCompleted.Should().BeFalse();
        JSInterop.VerifyInvoke("dnShell.unwindowGrid");
    }

    // The style sheet's half: without it a windowed grid is a heap of boxes. What it does was seen in a browser (plan of #74,
    // task 6); that it is there is held here.
    [Theory]
    [InlineData(".sgrid-block.near", "display: contents")]
    [InlineData(".sgrid-grid .sgrid-block.far", "grid-column: 1 / -1")]
    [InlineData(".sgrid-showcase .sgrid-block.far", "flex-basis: 100%")]
    [InlineData(".sgrid-grid .sgrid-block.far + .sgrid-block.near > .sgrid-tile:first-child", "grid-column-start: calc(mod(var(--place), var(--columns, 1)) + 1)")]
    [InlineData(".sgrid-showcase .sgrid-block.far + .sgrid-block.near > .sgrid-tile:first-child", "margin-left: var(--lead)")]
    [InlineData(".sgrid-showcase .sgrid-block.near + .sgrid-block.near::before", "content: var(--break)")]
    public void TheStyleSheet_LaysTheBlocksOut(string selector, string declaration)
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DiffusionNexus.Studio.slnx"))) root = Path.GetDirectoryName(root)!;
        var css = File.ReadAllText(Path.Combine(root, "src", "DiffusionNexus.Studio.Electron", "wwwroot", "app.css"));
        css = System.Text.RegularExpressions.Regex.Replace(css, @"/\*.*?\*/", "", System.Text.RegularExpressions.RegexOptions.Singleline);

        var rule = System.Text.RegularExpressions.Regex.Match(css, @"(?:^|\})\s*" + System.Text.RegularExpressions.Regex.Escape(selector).Replace(@"\ ", @"\s+") + @"\s*\{([^}]*)\}");

        rule.Success.Should().BeTrue($"app.css has a rule for {selector}");
        rule.Groups[1].Value.Should().Contain(declaration + ";");
    }

    // ---------- what a change costs ----------

    [Fact]
    public async Task AClick_ATick_AndANewRange_RenderTheGridOnceEach()
    {
        var host = Render<Host>(p => p.Add(h => h.Items, Some(500)).Add(h => h.Selection, _selection));
        var probe = host.FindComponent<SelectableGridTests.GridRenderProbe>().Instance;
        var grid = host.FindComponent<SelectableGrid<string>>();

        var renders = probe.Renders;
        host.FindAll(".sgrid-tile")[1].Click();
        await host.InvokeAsync(() => { });
        probe.Renders.Should().Be(renders + 1);

        host.FindAll(".sgrid-check")[4].Click();
        await host.InvokeAsync(() => { });
        probe.Renders.Should().Be(renders + 2);

        host.Find(".sgrid").KeyDown(new KeyboardEventArgs { Key = "a", CtrlKey = true });
        await host.InvokeAsync(() => { });
        probe.Renders.Should().Be(renders + 3);

        await Near(grid, 1, 2);
        probe.Renders.Should().Be(renders + 4);
        await Near(grid, 1, 2);
        probe.Renders.Should().Be(renders + 4, "nothing is different");
    }

    /// <summary>A page around a windowed grid, which re-renders it through <c>SelectionChanged</c>.</summary>
    public sealed class Host : ComponentBase
    {
        [Parameter] public IReadOnlyList<string> Items { get; set; } = [];

        [Parameter] public SelectionModel<string> Selection { get; set; } = default!;

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<SelectableGrid<string>>(0);
            builder.AddAttribute(1, nameof(SelectableGrid<string>.Items), Items);
            builder.AddAttribute(2, nameof(SelectableGrid<string>.Selection), Selection);
            builder.AddAttribute(3, nameof(SelectableGrid<string>.Tile), PlainTile);
            builder.AddAttribute(4, nameof(SelectableGrid<string>.Title), (Func<string, string>)(item => item));
            builder.AddAttribute(5, nameof(SelectableGrid<string>.Windowed), true);
            builder.AddAttribute(6, nameof(SelectableGrid<string>.SelectionChanged), EventCallback.Factory.Create(this, () => { }));
            builder.AddAttribute(7, nameof(SelectableGrid<string>.Leading), (RenderFragment)(leading =>
            {
                leading.OpenComponent<SelectableGridTests.GridRenderProbe>(0);
                leading.AddAttribute(1, nameof(SelectableGridTests.GridRenderProbe.Tick), new object());
                leading.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }
}
