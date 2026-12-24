using Bunit;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Electron.Components.Pages.Gallery;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Gallery;

/// <summary>The Gallery's toolbar (#76): it shows the choices it is given, and only reports what is picked.</summary>
public class GalleryToolbarTests : BunitContext
{
    private static readonly GalleryViewSetting Default = GalleryViewSetting.Default;

    private readonly List<GalleryViewSetting> _changes = [];
    private readonly List<int> _sizes = [];
    private int _chosen;

    private IRenderedComponent<GalleryToolbar> RenderToolbar(GalleryViewSetting? choices = null) => Render<GalleryToolbar>(p => p
        .Add(t => t.Choices, choices ?? Default)
        .Add(t => t.OnChange, (GalleryViewSetting c) => _changes.Add(c))
        .Add(t => t.OnTileSize, (int s) => _sizes.Add(s))
        .Add(t => t.OnTileSizeChosen, () => { _chosen++; }));

    private static IEnumerable<string> Options(IRenderedComponent<GalleryToolbar> cut, string select) => cut.FindAll($".{select} option").Select(o => o.TextContent);

    [Fact]
    public void EveryControl_HasALabel_AndItsChoices()
    {
        var cut = RenderToolbar();

        cut.FindAll("label.ga-tool").Select(l => l.ChildNodes[0].TextContent.Trim()).Where(t => t.Length > 0)
            .Should().Equal("Sort", "Date", "Group by", "Show", "Tile size");
        cut.FindAll("label.ga-tool")[4].TextContent.Trim().Should().Be("Include sub-folders");
        cut.FindAll("label.ga-tool")[5].TextContent.Trim().Should().Be("Favorites only");
        (cut.Find(".ga-sub-folders").HasAttribute("checked"), cut.Find(".ga-favorites-only").HasAttribute("checked")).Should().Be((true, false));
        Options(cut, "ga-sort").Should().Equal("Newest first", "Oldest first", "Name A–Z", "Name Z–A");
        Options(cut, "ga-date").Should().Equal("All time", "Last 10 days", "Last 30 days", "Last 3 months", "Last 6 months", "This year");
        Options(cut, "ga-group").Should().Equal("None", "Day", "Week", "Month", "Year", "Folder");
        Options(cut, "ga-kinds").Should().Equal("All", "Pictures", "Videos");
        var slider = cut.Find("input[type=range]");
        (slider.GetAttribute("min"), slider.GetAttribute("max"), slider.GetAttribute("step"), slider.GetAttribute("value")).Should().Be(("120", "360", "20", "180"));
        cut.Find(".ga-size-text").TextContent.Should().Be("180 px");
        cut.Markup.Should().NotContain("NSFW").And.NotContain("type=\"text\"", "one switch and one search box for the whole app");
    }

    [Fact]
    public void EachControl_ReportsItsOwnChange()
    {
        var cut = RenderToolbar();

        cut.Find(".ga-sort").Change("NameAToZ");
        cut.Find(".ga-date").Change("Last3Months");
        cut.Find(".ga-group").Change("Week");
        cut.Find(".ga-kinds").Change("Videos");
        cut.Find(".ga-sub-folders").Change(false);
        cut.Find(".ga-favorites-only").Change(true);

        // The page did not take any of them, so each is about the choices as they were.
        _changes.Should().Equal(
            Default with { Sort = GallerySort.NameAToZ }, Default with { Date = GalleryDateRange.Last3Months }, Default with { Group = GalleryGrouping.Week },
            Default with { Kinds = GalleryKinds.Videos }, Default with { IncludeSubFolders = false }, Default with { FavoritesOnly = true });
    }

    [Fact]
    public void TheSlider_ReportsEachStep_AndItsEnd()
    {
        var cut = RenderToolbar();

        cut.Find(".ga-size").Input("200");
        cut.Find(".ga-size").Input("220");
        (_sizes.Count, _chosen).Should().Be((2, 0));
        cut.Find(".ga-size").Change("220");

        _sizes.Should().Equal(200, 220);
        _chosen.Should().Be(1);
        _changes.Should().BeEmpty();
    }

    // #83. It is no choice of the view: nothing is saved for it.
    [Theory]
    [InlineData(false, 0, "false", "Tags", false)]
    [InlineData(true, 0, "true", "Tags", false)]
    [InlineData(true, 2, "true", "Tags · 2", true)]
    [InlineData(false, 1200, "false", "Tags · 1,200", true)]
    public void TheTagsButton_SaysWhetherThePanelIsOpen_AndHowManyTagsAreTicked(bool isOpen, int ticked, string pressed, string text, bool isOn)
    {
        var clicks = 0;
        var cut = RenderToolbar();
        cut.Render(p => p.Add(t => t.IsTagsOpen, isOpen).Add(t => t.TickedTags, ticked).Add(t => t.OnTags, () => { clicks++; }));

        var button = cut.Find(".ga-tools").LastElementChild!;
        (button.TagName, button.GetAttribute("type"), button.GetAttribute("aria-pressed"), button.TextContent).Should().Be(("BUTTON", "button", pressed, text));
        button.ClassList.Contains("on").Should().Be(isOn);
        button.Click();
        (clicks, _changes.Count).Should().Be((1, 0));
    }

    // CLAUDE.md, "Downloads go to": the browser keeps what was picked in a control, so one that is to say something else is a new
    // element. bunit's markup cannot show that; the key can.
    [Fact]
    public void AValueFromElsewhere_IsANewElement_AndTheControlsOwnChangeIsNot()
    {
        object?[] Keys(IRenderedComponent<GalleryToolbar> cut) =>
            [.. RenderedKeys.Of(Renderer, cut.ComponentId, "select"), .. RenderedKeys.Of(Renderer, cut.ComponentId, "input")];
        var cut = RenderToolbar();
        var keys = Keys(cut);
        keys.Should().HaveCount(7).And.NotContainNulls();

        cut.Find(".ga-date").Change("ThisYear");
        cut.Render(p => p.Add(t => t.Choices, _changes[^1]));
        cut.Find(".ga-size").Input("300");
        cut.Render(p => p.Add(t => t.Choices, _changes[^1] with { TileSize = 300 }));
        Keys(cut).Should().Equal(keys, "a new element would lose the keyboard focus, or the thumb in the middle of a drag");

        // "Show all".
        cut.Render(p => p.Add(t => t.Choices, Default with { TileSize = 300 }));
        Keys(cut).Should().NotIntersectWith(keys);
        cut.Find(".ga-date").GetAttribute("value").Should().Be("AllTime");
    }
}
