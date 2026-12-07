using Bunit;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Electron.Components.Grid;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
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

    private static IEnumerable<bool> SelectedFlags(IRenderedComponent<SelectableGrid<string>> cut) =>
        cut.FindAll(".sgrid-tile").Select(t => t.GetAttribute("aria-selected") == "true");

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
}
