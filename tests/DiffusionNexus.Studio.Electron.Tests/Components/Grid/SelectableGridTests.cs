using Bunit;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Electron.Components.Grid;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Grid;

/// <summary>The one grid every selectable list uses: Explorer clicks, a hover checkbox, keys, layouts.</summary>
public class SelectableGridTests : BunitContext
{
    private static readonly string[] Items = ["a", "b", "c", "d"];
    private readonly SelectionModel<string> _selection = new();
    private readonly List<string> _opened = [];
    private int _copies;

    public SelectableGridTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private static RenderFragment<string> PlainTile => x => b =>
    {
        b.OpenElement(0, "span");
        b.AddAttribute(1, "class", "t");
        b.AddContent(2, x);
        b.CloseElement();
    };

    private int _toolClicks;

    // A real tile tool always has its own click handler; it must run, and the tile's must not.
    private RenderFragment<string> TileWithTool => x => b =>
    {
        b.OpenComponent<TileTool>(0);
        b.AddAttribute(1, nameof(TileTool.ChildContent), (RenderFragment)(c =>
        {
            c.OpenElement(0, "button");
            c.AddAttribute(1, "class", "tool");
            c.AddAttribute(2, "onclick", EventCallback.Factory.Create(this, () => _toolClicks++));
            c.AddContent(3, x);
            c.CloseElement();
        }));
        b.CloseComponent();
    };

    private IRenderedComponent<SelectableGrid<string>> RenderGrid(
        IReadOnlyList<string>? items = null, GridLayout layout = GridLayout.Grid, RenderFragment<string>? tile = null) =>
        Render<SelectableGrid<string>>(p => p
            .Add(g => g.Items, items ?? Items)
            .Add(g => g.Selection, _selection)
            .Add(g => g.Layout, layout)
            .Add(g => g.Tile, tile ?? PlainTile)
            .Add(g => g.Title, x => "Item " + x)
            .Add(g => g.AspectRatio, _ => 1.5)
            .Add(g => g.OnOpen, (string x) => _opened.Add(x))
            .Add(g => g.OnCopy, () => _copies++)
            .Add(g => g.Leading, (RenderFragment)(b => b.AddMarkupContent(0, "<div class=\"lead\">+</div>"))));

    private static IEnumerable<bool> SelectedFlags<T>(IRenderedComponent<T> cut) where T : IComponent =>
        cut.FindAll(".sgrid-tile").Select(t => t.GetAttribute("aria-selected") == "true");

    // A page brings an item into view (a LoRA picked in the search). "Leading" is no tile and does not count.
    [Fact]
    public async Task ScrollTo_CallsTheScript_WithTheItemsIndex()
    {
        var cut = RenderGrid();

        await cut.InvokeAsync(() => cut.Instance.ScrollToAsync(Items[2]).AsTask());

        JSInterop.VerifyInvoke("dnShell.scrollToTile").Arguments[1].Should().Be(2);
    }

    [Fact]
    public async Task ScrollTo_AnUnknownItem_DoesNothing()
    {
        var cut = RenderGrid();

        await cut.InvokeAsync(() => cut.Instance.ScrollToAsync("not here").AsTask());

        JSInterop.VerifyNotInvoke("dnShell.scrollToTile");
    }

    [Fact]
    public void Click_selects_one_and_marks_it()
    {
        var cut = RenderGrid();

        cut.FindAll(".sgrid-tile")[1].Click();

        SelectedFlags(cut).Should().Equal(false, true, false, false);
        cut.FindAll(".sgrid-tile")[1].ClassList.Should().Contain("sel");
        cut.FindAll(".sgrid-tile.sel").Should().HaveCount(1);
    }

    [Fact]
    public void Ctrl_and_shift_clicks_follow_the_model()
    {
        var cut = RenderGrid();

        cut.FindAll(".sgrid-tile")[0].Click();
        cut.FindAll(".sgrid-tile")[2].Click(new MouseEventArgs { ShiftKey = true });
        SelectedFlags(cut).Should().Equal(true, true, true, false);

        cut.FindAll(".sgrid-tile")[1].Click(new MouseEventArgs { CtrlKey = true });
        SelectedFlags(cut).Should().Equal(true, false, true, false);
    }

    [Fact]
    public void Checkbox_toggles_without_clearing_others()
    {
        var cut = RenderGrid();

        cut.FindAll(".sgrid-tile")[0].Click();
        cut.FindAll(".sgrid-tile")[2].QuerySelector(".sgrid-check")!.Click();

        SelectedFlags(cut).Should().Equal(true, false, true, false);
        cut.Find(".sgrid").ClassList.Should().Contain("has-selection");
    }

    [Fact]
    public void A_tile_tool_does_not_select()
    {
        var cut = RenderGrid(tile: TileWithTool);

        cut.FindAll(".tool")[1].Click();

        _toolClicks.Should().Be(1);
        _selection.Count.Should().Be(0);
    }

    [Fact]
    public void Ctrl_A_selects_all_and_Escape_clears()
    {
        var cut = RenderGrid();

        cut.Find(".sgrid").KeyDown(new KeyboardEventArgs { Key = "a", CtrlKey = true });
        _selection.Count.Should().Be(4);

        cut.Find(".sgrid").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        _selection.Count.Should().Be(0);
    }

    [Fact]
    public void Ctrl_C_with_a_selection_raises_OnCopy()
    {
        var cut = RenderGrid();

        cut.Find(".sgrid").KeyDown(new KeyboardEventArgs { Key = "c", CtrlKey = true });
        _copies.Should().Be(0);

        cut.FindAll(".sgrid-tile")[0].Click();
        cut.Find(".sgrid").KeyDown(new KeyboardEventArgs { Key = "c", CtrlKey = true });
        _copies.Should().Be(1);
    }

    // The other modules' grids: a key nobody asked for does nothing, and nothing throws (#79).
    [Fact]
    public void Delete_and_Ctrl_C_do_nothing_for_a_page_that_takes_neither()
    {
        var cut = Render<SelectableGrid<string>>(p => p
            .Add(g => g.Items, Items)
            .Add(g => g.Selection, _selection)
            .Add(g => g.SelectionChanged, () => { })
            .Add(g => g.Tile, item => b => b.AddContent(0, item))
            .Add(g => g.Title, x => x));
        cut.FindAll(".sgrid-tile")[0].Click();
        var before = cut.Markup;

        cut.Find(".sgrid").KeyDown(new KeyboardEventArgs { Key = "Delete" });
        cut.Find(".sgrid").KeyDown(new KeyboardEventArgs { Key = "c", CtrlKey = true });

        cut.Markup.Should().Be(before);
        _selection.SelectedInOrder.Should().Equal(Items[0]);
    }

    [Fact]
    public void Delete_reaches_the_page_only_as_a_plain_key()
    {
        var keys = new List<string>();
        var cut = Render<SelectableGrid<string>>(p => p
            .Add(g => g.Items, Items)
            .Add(g => g.Selection, _selection)
            .Add(g => g.SelectionChanged, () => { })
            .Add(g => g.Tile, item => b => b.AddContent(0, item))
            .Add(g => g.Title, x => x)
            .Add(g => g.OnOtherKey, (KeyboardEventArgs e) => keys.Add(e.Key)));

        cut.Find(".sgrid").KeyDown(new KeyboardEventArgs { Key = "Delete", CtrlKey = true });
        cut.Find(".sgrid").KeyDown(new KeyboardEventArgs { Key = "Delete", AltKey = true });
        keys.Should().BeEmpty();
        cut.Find(".sgrid").KeyDown(new KeyboardEventArgs { Key = "Delete" });

        keys.Should().Equal("Delete");
    }

    [Fact]
    public void Double_click_opens_the_item()
    {
        var cut = RenderGrid();

        cut.FindAll(".sgrid-tile")[2].DoubleClick();

        _opened.Should().Equal("c");
    }

    [Fact]
    public void Leading_tile_is_not_selectable()
    {
        var cut = RenderGrid();

        // Nothing handles a click there (bunit reports that as a missing handler): it selects nothing.
        // The same holds for empty space between tiles: the grid has no click handler of its own.
        var click = () => cut.Find(".sgrid-leading .lead").Click();
        click.Should().Throw<MissingEventHandlerException>();

        _selection.Count.Should().Be(0);
        cut.FindAll(".sgrid-tile").Should().HaveCount(4);
        cut.Find(".sgrid-leading").HasAttribute("role").Should().BeFalse();
    }

    [Fact]
    public void Switching_layout_keeps_the_selection()
    {
        var cut = RenderGrid();
        cut.FindAll(".sgrid-tile")[1].Click();

        cut.Render(p => p.Add(g => g.Layout, GridLayout.Showcase));

        cut.Find(".sgrid").ClassList.Should().Contain("sgrid-showcase");
        SelectedFlags(cut).Should().Equal(false, true, false, false);
    }

    [Fact]
    public void Showcase_sizes_tiles_by_aspect_ratio()
    {
        var cut = RenderGrid(layout: GridLayout.Showcase);

        var style = cut.FindAll(".sgrid-tile")[0].GetAttribute("style");
        style.Should().Contain("width:270px").And.Contain("height:180px");
    }

    [Fact]
    public void New_items_drop_hidden_selection()
    {
        var cut = RenderGrid();
        cut.FindAll(".sgrid-tile")[3].Click();

        cut.Render(p => p.Add(g => g.Items, (IReadOnlyList<string>)["a", "b", "c"]));

        _selection.Count.Should().Be(0);
        cut.FindAll(".sgrid-tile").Should().HaveCount(3);
    }

    [Fact]
    public void Grid_is_a_multi_select_listbox_with_named_options()
    {
        var cut = RenderGrid();

        var grid = cut.Find(".sgrid");
        grid.GetAttribute("role").Should().Be("listbox");
        grid.GetAttribute("aria-multiselectable").Should().Be("true");
        grid.GetAttribute("tabindex").Should().Be("0");
        cut.FindAll(".sgrid-tile")[0].GetAttribute("role").Should().Be("option");
        cut.FindAll(".sgrid-tile")[0].GetAttribute("aria-label").Should().Be("Item a");
    }

    // ---------- final review E3: what a click costs ----------

    private const string FocusIdentifier = "Blazor._internal.domWrapper.focus";

    /// <summary>Per tile: the tile's click and double-click handler IDs, and the checkbox's click handler ID.</summary>
    private static IReadOnlyList<string?> HandlerIds(IRenderedComponent<GridHost> host) =>
        [.. host.FindAll(".sgrid-tile").SelectMany(t => new[]
        {
            t.GetAttribute("blazor:onclick"),
            t.GetAttribute("blazor:ondblclick"),
            t.QuerySelector(".sgrid-check")!.GetAttribute("blazor:onclick"),
        })];

    // As a page does it: a new list instance on every render, and a re-render through SelectionChanged. The focus call
    // after the click is held open like a real JS round trip, so a render after it would show.
    [Fact]
    public async Task A_click_renders_the_grid_once_and_keeps_every_tiles_handlers()
    {
        var focus = JSInterop.SetupVoid(FocusIdentifier, _ => true);
        var host = Render<GridHost>(p => p.Add(h => h.Items, Items).Add(h => h.Selection, _selection));
        var probe = host.FindComponent<GridRenderProbe>().Instance;
        var tiles = host.FindComponents<TileProbe>().Select(t => t.Instance).ToList();
        var ids = HandlerIds(host);
        ids.Should().OnlyContain(id => !string.IsNullOrEmpty(id));

        // A page render with a new list of the same items re-creates nothing and changes no handler.
        host.Render();
        HandlerIds(host).Should().Equal(ids);
        host.FindComponents<TileProbe>().Select(t => t.Instance).Should().Equal(tiles);

        var gridRenders = probe.Renders;
        var hostRenders = host.Instance.Renders;
        host.FindAll(".sgrid-tile")[1].Click();

        // The focus call answers; whatever its end queued on the dispatcher runs before the second, empty work item.
        await host.InvokeAsync(() => focus.SetVoidResult());
        await host.InvokeAsync(() => { });

        SelectedFlags(host).Should().Equal(false, true, false, false);
        probe.Renders.Should().Be(gridRenders + 1, "one render of the grid per selection change");
        host.Instance.Renders.Should().Be(hostRenders + 1, "the page re-renders once, through SelectionChanged");
        tiles.Should().OnlyContain(t => t.Renders == 1, "no tile renders again");
        HandlerIds(host).Should().Equal(ids);
        focus.Invocations.Should().ContainSingle();
    }

    [Fact]
    public void Every_click_kind_still_works_with_the_cached_handlers()
    {
        var host = Render<GridHost>(p => p.Add(h => h.Items, Items).Add(h => h.Selection, _selection));

        host.FindAll(".sgrid-tile")[0].Click();
        host.FindAll(".sgrid-tile")[2].Click(new MouseEventArgs { ShiftKey = true });
        SelectedFlags(host).Should().Equal(true, true, true, false);
        host.FindAll(".sgrid-tile")[1].Click(new MouseEventArgs { CtrlKey = true });
        SelectedFlags(host).Should().Equal(true, false, true, false);
        // Ctrl+Shift adds the range from the anchor (the Ctrl click on b).
        host.FindAll(".sgrid-tile")[3].Click(new MouseEventArgs { CtrlKey = true, ShiftKey = true });
        SelectedFlags(host).Should().Equal(true, true, true, true);
        host.FindAll(".sgrid-tile")[0].QuerySelector(".sgrid-check")!.Click();
        SelectedFlags(host).Should().Equal(false, true, true, true);
        host.Find(".sbar-count").TextContent.Should().Be("3 selected");

        host.FindAll(".sgrid-tile")[3].DoubleClick();
        host.Instance.Opened.Should().Equal("d");
    }

    [Fact]
    public void Handlers_of_items_that_left_are_dropped()
    {
        var host = Render<GridHost>(p => p.Add(h => h.Items, Items).Add(h => h.Selection, _selection));
        var grid = host.FindComponent<SelectableGrid<string>>();
        grid.Instance.CachedHandlerCount.Should().Be(4);

        host.Render(p => p.Add(h => h.Items, (IReadOnlyList<string>)["a", "c"]));

        grid.Instance.CachedHandlerCount.Should().Be(2);
        host.FindAll(".sgrid-tile").Should().HaveCount(2);
    }

    /// <summary>A page around the grid: a new list instance per render, a bar, and a counting tile and leading part.</summary>
    public sealed class GridHost : ComponentBase
    {
        [Parameter] public IReadOnlyList<string> Items { get; set; } = [];

        [Parameter] public SelectionModel<string> Selection { get; set; } = default!;

        public int Renders { get; private set; }

        public List<string> Opened { get; } = [];

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            Renders++;
            builder.OpenComponent<SelectionBar>(0);
            builder.AddAttribute(1, nameof(SelectionBar.Selection), Selection);
            builder.CloseComponent();

            builder.OpenComponent<SelectableGrid<string>>(2);
            builder.AddAttribute(3, nameof(SelectableGrid<string>.Items), (IReadOnlyList<string>)[.. Items]);
            builder.AddAttribute(4, nameof(SelectableGrid<string>.Selection), Selection);
            builder.AddAttribute(5, nameof(SelectableGrid<string>.Tile), (RenderFragment<string>)(item => tile =>
            {
                tile.OpenComponent<TileProbe>(0);
                tile.AddAttribute(1, nameof(TileProbe.Item), item);
                tile.CloseComponent();
            }));
            builder.AddAttribute(6, nameof(SelectableGrid<string>.Title), (Func<string, string>)(item => "Item " + item));
            builder.AddAttribute(7, nameof(SelectableGrid<string>.SelectionChanged), EventCallback.Factory.Create(this, () => { }));
            builder.AddAttribute(8, nameof(SelectableGrid<string>.OnOpen), EventCallback.Factory.Create<string>(this, Opened.Add));

            // Evaluated inside the grid's own render: a new Tick each time, so the probe counts the grid's renders.
            builder.AddAttribute(9, nameof(SelectableGrid<string>.Leading), (RenderFragment)(leading =>
            {
                leading.OpenComponent<GridRenderProbe>(0);
                leading.AddAttribute(1, nameof(GridRenderProbe.Tick), new object());
                leading.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }

    /// <summary>Counts the renders of the grid it sits in: every grid render hands it a new <see cref="Tick"/>.</summary>
    public sealed class GridRenderProbe : ComponentBase
    {
        [Parameter] public object? Tick { get; set; }

        public int Renders { get; private set; }

        public override Task SetParametersAsync(ParameterView parameters)
        {
            Renders++;
            return base.SetParametersAsync(parameters);
        }

        protected override bool ShouldRender() => false;
    }

    /// <summary>A tile that counts its own renders.</summary>
    public sealed class TileProbe : ComponentBase
    {
        [Parameter] public string Item { get; set; } = "";

        public int Renders { get; private set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            Renders++;
            builder.AddContent(0, Item);
        }
    }

    // Review round 1 of #12: the page hears about selection changes through the grid, so its bar
    // can never go stale.
    [Fact]
    public void Grid_reports_selection_changes_to_its_page()
    {
        var changes = 0;
        var cut = Render<SelectableGrid<string>>(p => p
            .Add(g => g.Items, Items)
            .Add(g => g.Selection, _selection)
            .Add(g => g.Tile, PlainTile)
            .Add(g => g.Title, x => x)
            .Add(g => g.SelectionChanged, () => changes++));

        cut.FindAll(".sgrid-tile")[0].Click();
        cut.Find(".sgrid").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        cut.WaitForAssertion(() => changes.Should().Be(2));
    }

    // ---------- headings between the items (#49) ----------

    private static string Markup<T>(IRenderedComponent<T> cut) where T : IComponent =>
        System.Text.RegularExpressions.Regex.Replace(cut.Markup, "blazor:elementReference=\"[^\"]*\"", "blazor:elementReference=\"\"");

    // The markup as the grid rendered it before HeadingBefore existed (captured from that build): a grid without headings
    // renders exactly that, in both layouts.
    private const string GridBefore =
        """
        <div class="sgrid sgrid-grid has-selection" role="listbox" aria-multiselectable="true" tabindex="0" blazor:onkeydown="1" blazor:elementReference=""><div class="sgrid-leading"><div class="lead">+</div></div><div class="sgrid-tile " role="option" aria-selected="false" aria-label="Item a" blazor:onclick="2" blazor:ondblclick="3"><span class="sgrid-check " aria-hidden="true" blazor:onclick="4" blazor:onclick:stopPropagation blazor:ondblclick:stopPropagation></span>
                    <div class="sgrid-body"><span class="t">a</span></div></div><div class="sgrid-tile sel" role="option" aria-selected="true" aria-label="Item b" blazor:onclick="5" blazor:ondblclick="6"><span class="sgrid-check on" aria-hidden="true" blazor:onclick="7" blazor:onclick:stopPropagation blazor:ondblclick:stopPropagation></span>
                    <div class="sgrid-body"><span class="t">b</span></div></div><div class="sgrid-tile " role="option" aria-selected="false" aria-label="Item c" blazor:onclick="8" blazor:ondblclick="9"><span class="sgrid-check " aria-hidden="true" blazor:onclick="10" blazor:onclick:stopPropagation blazor:ondblclick:stopPropagation></span>
                    <div class="sgrid-body"><span class="t">c</span></div></div><div class="sgrid-tile " role="option" aria-selected="false" aria-label="Item d" blazor:onclick="11" blazor:ondblclick="12"><span class="sgrid-check " aria-hidden="true" blazor:onclick="13" blazor:onclick:stopPropagation blazor:ondblclick:stopPropagation></span>
                    <div class="sgrid-body"><span class="t">d</span></div></div></div>
        """;

    private const string ShowcaseBefore =
        """
        <div class="sgrid sgrid-showcase has-selection" role="listbox" aria-multiselectable="true" tabindex="0" blazor:onkeydown="14" blazor:elementReference=""><div class="sgrid-leading"><div class="lead">+</div></div><div class="sgrid-tile " style="width:270px;height:180px" role="option" aria-selected="false" aria-label="Item a" blazor:onclick="15" blazor:ondblclick="16"><span class="sgrid-check " aria-hidden="true" blazor:onclick="17" blazor:onclick:stopPropagation blazor:ondblclick:stopPropagation></span>
                    <div class="sgrid-body"><span class="t">a</span></div></div><div class="sgrid-tile sel" style="width:270px;height:180px" role="option" aria-selected="true" aria-label="Item b" blazor:onclick="18" blazor:ondblclick="19"><span class="sgrid-check on" aria-hidden="true" blazor:onclick="20" blazor:onclick:stopPropagation blazor:ondblclick:stopPropagation></span>
                    <div class="sgrid-body"><span class="t">b</span></div></div><div class="sgrid-tile " style="width:270px;height:180px" role="option" aria-selected="false" aria-label="Item c" blazor:onclick="21" blazor:ondblclick="22"><span class="sgrid-check " aria-hidden="true" blazor:onclick="23" blazor:onclick:stopPropagation blazor:ondblclick:stopPropagation></span>
                    <div class="sgrid-body"><span class="t">c</span></div></div><div class="sgrid-tile " style="width:270px;height:180px" role="option" aria-selected="false" aria-label="Item d" blazor:onclick="24" blazor:ondblclick="25"><span class="sgrid-check " aria-hidden="true" blazor:onclick="26" blazor:onclick:stopPropagation blazor:ondblclick:stopPropagation></span>
                    <div class="sgrid-body"><span class="t">d</span></div></div></div>
        """;

    [Fact]
    public void WithoutHeadings_TheGridIsAsBefore()
    {
        var grid = RenderGrid();
        grid.FindAll(".sgrid-tile")[1].Click();
        var showcase = RenderGrid(layout: GridLayout.Showcase);

        Markup(grid).Should().Be(GridBefore);
        Markup(showcase).Should().Be(ShowcaseBefore);
    }

    // ---------- the tile size (#76) ----------

    [Fact]
    public void ATileSize_IsTheRowHeightInShowcase_AndTheColumnsLeastWidthInGrid()
    {
        var cut = RenderGrid(layout: GridLayout.Showcase);
        cut.Find(".sgrid").HasAttribute("style").Should().BeFalse();

        cut.Render(p => p.Add(g => g.TileSize, 240));
        cut.FindAll(".sgrid-tile")[0].GetAttribute("style").Should().Be("width:360px;height:240px");
        cut.Find(".sgrid").GetAttribute("style").Should().Be("--tile:240px", "shell.js sees by it that the tiles have another size");

        cut.Render(p => p.Add(g => g.Layout, GridLayout.Grid));
        cut.Find(".sgrid").GetAttribute("style").Should().Be("--tile:240px");
        cut.FindAll(".sgrid-tile")[0].HasAttribute("style").Should().BeFalse("the columns say how wide it is");

        // Without the variable the style sheet's rule is what it was.
        Css().Should().Contain("minmax(var(--tile, 110px), 1fr)").And.Contain("minmax(var(--tile, 180px), 1fr)");

        cut.Render(p => p.Add(g => g.TileSize, null));
        cut.Find(".sgrid").HasAttribute("style").Should().BeFalse();
    }

    private IRenderedComponent<SelectableGrid<string>> RenderWithHeadings(GridLayout layout = GridLayout.Grid) =>
        Render<SelectableGrid<string>>(p => p
            .Add(g => g.Items, Items)
            .Add(g => g.Selection, _selection)
            .Add(g => g.Layout, layout)
            .Add(g => g.Tile, PlainTile)
            .Add(g => g.Title, x => "Item " + x)
            .Add(g => g.HeadingBefore, x => x switch { "a" => "Today · 2 recipes", "c" => "October · 2 recipes", _ => null })
            .Add(g => g.SelectionChanged, () => { }));

    /// <summary>What the grid draws in order: "H:" + a heading's text, else a tile's name; a group's content in its place.</summary>
    private static IEnumerable<string?> Drawn(AngleSharp.Dom.IElement parent) =>
        parent.Children.SelectMany(c => c.ClassList.Contains("sgrid-group") ? Drawn(c)
            : [c.ClassList.Contains("sgrid-heading") ? "H:" + c.TextContent : c.GetAttribute("aria-label")]);

    [Fact]
    public void AHeading_IsDrawnBeforeItsItem_AcrossTheRow()
    {
        foreach (var layout in new[] { GridLayout.Grid, GridLayout.Showcase })
        {
            var cut = RenderWithHeadings(layout);

            Drawn(cut.Find(".sgrid")).Should().Equal("H:Today · 2 recipes", "Item a", "Item b", "H:October · 2 recipes", "Item c", "Item d");
        }

        // Across the whole row in every layout: the rule is in the shell's style sheet.
        var css = Css();
        css.Should().Contain(".sgrid-grid .sgrid-heading").And.Contain("grid-column: 1 / -1")
            .And.Contain(".sgrid-showcase .sgrid-heading");
    }

    private static string Css() => WwwRoot("app.css");

    private static string WwwRoot(string name)
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "DiffusionNexus.Studio.slnx"))) root = Path.GetDirectoryName(root)!;
        return File.ReadAllText(Path.Combine(root, "src", "DiffusionNexus.Studio.Electron", "wwwroot", name));
    }

    // Review round 1 of #49: role="heading" inside role="listbox" is invalid ARIA. A heading and its tiles are a group
    // labelled by the heading, and the group takes no part in the layout.
    [Fact]
    public void AHeading_AndItsTiles_AreAGroupLabelledByIt()
    {
        var cut = RenderWithHeadings();

        var groups = cut.FindAll(".sgrid > .sgrid-group");
        groups.Should().HaveCount(2);
        cut.Find(".sgrid").Children.Should().OnlyContain(c => c.ClassList.Contains("sgrid-group"), "every item lies under a heading here");
        foreach (var group in groups)
        {
            group.GetAttribute("role").Should().Be("group");
            var heading = group.Children[0];
            heading.ClassList.Should().Contain("sgrid-heading");
            heading.Id.Should().NotBeNullOrEmpty();
            group.GetAttribute("aria-labelledby").Should().Be(heading.Id);
            heading.HasAttribute("role").Should().BeFalse("not an ARIA heading inside the listbox");
            heading.HasAttribute("aria-level").Should().BeFalse();
            group.Children.Skip(1).Should().OnlyContain(t => t.GetAttribute("role") == "option");
        }
        groups[0].GetAttribute("aria-labelledby").Should().NotBe(groups[1].GetAttribute("aria-labelledby"));

        // The group takes no part in the layout: the grid looks as before.
        System.Text.RegularExpressions.Regex.IsMatch(Css(), @"\.sgrid-group\s*\{\s*display:\s*contents;").Should().BeTrue();
    }

    // Review round 2 of #49: a group's key is the heading's text unless the page gives a stable one; with it, a heading whose
    // text changes (its count) keeps its group, and the tiles in it keep their components.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AHeadingWhoseTextChanges_KeepsItsTiles_WhenTheGroupHasAStableKey(bool stableKey)
    {
        var count = 2;
        var cut = Render<SelectableGrid<string>>(p =>
        {
            p.Add(g => g.Items, Items)
                .Add(g => g.Selection, _selection)
                .Add(g => g.Tile, TileWithTool)
                .Add(g => g.Title, x => "Item " + x)
                .Add(g => g.HeadingBefore, x => x == "a" ? $"Today · {count} recipes" : null)
                .Add(g => g.SelectionChanged, () => { });
            if (stableKey)
                p.Add(g => g.GroupKeyBefore, x => x == "a" ? "Today" : null);
        });
        var before = cut.FindComponents<TileTool>().Select(c => c.Instance).ToList();

        count = 3;
        cut.Render(p => p.Add(g => g.Items, (IReadOnlyList<string>)[.. Items]));

        cut.Find(".sgrid-heading").TextContent.Should().Be("Today · 3 recipes");
        var after = cut.FindComponents<TileTool>().Select(c => c.Instance).ToList();
        after.Zip(before).All(pair => ReferenceEquals(pair.First, pair.Second)).Should().Be(stableKey);
    }

    [Fact]
    public void ItemsBeforeTheFirstHeading_StayDirectlyInTheGrid()
    {
        var cut = Render<SelectableGrid<string>>(p => p
            .Add(g => g.Items, Items)
            .Add(g => g.Selection, _selection)
            .Add(g => g.Tile, PlainTile)
            .Add(g => g.Title, x => "Item " + x)
            .Add(g => g.HeadingBefore, x => x == "c" ? "October · 2 recipes" : null)
            .Add(g => g.SelectionChanged, () => { }));

        cut.FindAll(".sgrid > .sgrid-tile").Select(t => t.GetAttribute("aria-label")).Should().Equal("Item a", "Item b");
        cut.FindAll(".sgrid > .sgrid-group > .sgrid-tile").Select(t => t.GetAttribute("aria-label")).Should().Equal("Item c", "Item d");
        Drawn(cut.Find(".sgrid")).Should().Equal("Item a", "Item b", "H:October · 2 recipes", "Item c", "Item d");
    }

    [Fact]
    public void ScrollingToATile_FindsItInsideAGroup()
    {
        var cut = RenderWithHeadings();

        // shell.js counts the tiles by the item's place in Items, those inside a group too.
        WwwRoot("shell.js").Should().Contain("':scope > .sgrid-tile, :scope > .sgrid-group > .sgrid-tile'");
        cut.FindAll(".sgrid > .sgrid-tile, .sgrid > .sgrid-group > .sgrid-tile").Select(t => t.GetAttribute("aria-label"))
            .Should().Equal("Item a", "Item b", "Item c", "Item d");
    }

    [Fact]
    public void ARangeSelection_SpansAHeading()
    {
        var cut = RenderWithHeadings();

        cut.FindAll(".sgrid-tile")[1].Click();
        cut.FindAll(".sgrid-tile")[2].Click(new MouseEventArgs { ShiftKey = true });
        SelectedFlags(cut).Should().Equal(false, true, true, false);

        cut.Find(".sgrid").KeyDown(new KeyboardEventArgs { Key = "a", CtrlKey = true });
        _selection.Count.Should().Be(4, "the headings are no items");
        _selection.Total.Should().Be(4);
        cut.Find(".sgrid").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        _selection.Count.Should().Be(0);
    }

    [Fact]
    public void AHeading_IsNeverSelectedOrFocused()
    {
        var cut = RenderWithHeadings();

        // No click reaches anything from a heading: neither it nor the grid around it has a click handler.
        var click = () => cut.Find(".sgrid-heading").Click();
        click.Should().Throw<MissingEventHandlerException>();
        _selection.Count.Should().Be(0);

        cut.Find(".sgrid").KeyDown(new KeyboardEventArgs { Key = "a", CtrlKey = true });
        foreach (var heading in cut.FindAll(".sgrid-heading"))
        {
            heading.HasAttribute("tabindex").Should().BeFalse();
            heading.HasAttribute("role").Should().BeFalse();
            heading.HasAttribute("aria-selected").Should().BeFalse();
            heading.ClassList.Should().NotContain("sel");
            heading.QuerySelector(".sgrid-check").Should().BeNull();
        }
        cut.FindAll("[role=option]").Should().HaveCount(4);
    }

    // ---------- dragging a tile out (#81) ----------

    private readonly List<string> _dragged = [];

    private IRenderedComponent<SelectableGrid<string>> RenderDraggable() => Render<SelectableGrid<string>>(p => p
        .Add(g => g.Items, Items)
        .Add(g => g.Selection, _selection)
        .Add(g => g.Tile, PlainTile)
        .Add(g => g.Title, x => "Item " + x)
        .Add(g => g.OnOpen, (string x) => _opened.Add(x))
        .Add(g => g.OnDragOut, (string x) => _dragged.Add(x)));

    [Theory]
    [InlineData(GridLayout.Grid)]
    [InlineData(GridLayout.Showcase)]
    public void WithoutOnDragOut_NothingCanBeDragged(GridLayout layout)
    {
        var cut = RenderGrid(layout: layout, tile: TileWithTool);

        cut.Markup.Should().NotContainEquivalentOf("drag").And.NotContain("onmousedown");
        cut.Find(".sgrid-tile").Invoking(t => t.DragStart()).Should().Throw<MissingEventHandlerException>();
    }

    [Fact]
    public void ADraggedTile_IsHandedOver_AndTheBrowsersOwnDragIsCancelled()
    {
        var cut = RenderDraggable();
        cut.FindAll(".sgrid-tile")[0].Click();

        cut.FindAll(".sgrid-tile")[2].DragStart();

        _dragged.Should().Equal("c");
        cut.FindAll(".sgrid-tile").Should().OnlyContain(t => t.GetAttribute("draggable") == "true" && t.HasAttribute("blazor:ondragstart:preventDefault"));
        SelectedFlags(cut).Should().Equal(true, false, false, false);
        _opened.Should().BeEmpty();
    }

    [Fact]
    public void ADragOnTheCheckbox_IsNone()
    {
        var cut = RenderDraggable();
        var check = cut.Find(".sgrid-check");

        (check.GetAttribute("draggable"), check.HasAttribute("blazor:ondragstart:preventDefault")).Should().Be(("true", true));
        check.Invoking(c => c.DragStart()).Should().Throw<MissingEventHandlerException>();

        _dragged.Should().BeEmpty();
    }

    // The browser starts a drag on the tools' own wrapper then, and that one has to cancel it: its drag would take the page's markup along.
    [Fact]
    public void ADragOnATilesTools_IsNone_AndCancelledToo()
    {
        RenderFragment<string> tile = x => b =>
        {
            b.OpenComponent<TileTool>(0);
            b.AddAttribute(1, nameof(TileTool.InDraggedTile), true);
            b.AddAttribute(2, nameof(TileTool.ChildContent), (RenderFragment)(c => c.AddMarkupContent(0, "<button class=\"tool\">x</button>")));
            b.CloseComponent();
        };
        var cut = Render<SelectableGrid<string>>(p => p
            .Add(g => g.Items, Items).Add(g => g.Selection, _selection).Add(g => g.Tile, tile).Add(g => g.Title, x => x)
            .Add(g => g.OnDragOut, (string x) => _dragged.Add(x)));

        var tools = cut.Find(".tool").Closest("[draggable=true]")!;
        tools.ClassList.Should().Contain("tile-tool");
        tools.HasAttribute("blazor:ondragstart:preventDefault").Should().BeTrue();
        cut.Find(".tool").Invoking(t => t.DragStart()).Should().Throw<MissingEventHandlerException>("the tile does not hear of it");

        _dragged.Should().BeEmpty();
    }

    // Only the click that belongs to the drag: it is the first one, and there is none before the mouse is pressed again.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheClickOfADrag_IsIgnored_AndNoOther(bool browserSendsIt)
    {
        var cut = RenderDraggable();
        cut.Find(".sgrid").MouseDown();
        cut.FindAll(".sgrid-tile")[1].DragStart();
        if (browserSendsIt) cut.FindAll(".sgrid-tile")[1].Click();
        _selection.Count.Should().Be(0);

        cut.Find(".sgrid").MouseDown();
        cut.FindAll(".sgrid-tile")[1].Click();

        SelectedFlags(cut).Should().Equal(false, true, false, false);
    }

    [Fact]
    public void ADrag_DrawsNothing()
    {
        var cut = RenderDraggable();
        var renders = cut.RenderCount;

        cut.Find(".sgrid").MouseDown();
        cut.FindAll(".sgrid-tile")[1].DragStart();

        _dragged.Should().Equal("b");
        cut.RenderCount.Should().Be(renders);
    }
}
