using Bunit;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Electron.Components.Grid;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Grid;

/// <summary>The selection bar's fixed frame and the reusable tools a module puts in it.</summary>
public class SelectionBarTests : BunitContext
{
    // The bar reads the selection model itself: its numbers can never differ from the grid's.
    private static SelectionModel<string> Model(int total, int selected)
    {
        var model = new SelectionModel<string>();
        var items = Enumerable.Range(1, total).Select(i => "item " + i).ToArray();
        model.SetItems(items);
        for (var i = 0; i < selected; i++) model.CtrlClick(items[i]);
        return model;
    }

    private IRenderedComponent<SelectionBar> RenderBar(int count, int total = 48) =>
        Render<SelectionBar>(p => p.Add(b => b.Selection, Model(total, count)));

    [Fact]
    public void Bar_frame_when_nothing_is_selected()
    {
        var cut = RenderBar(0);

        var count = cut.Find(".sbar-count");
        count.TextContent.Should().Be("Nothing selected");
        count.ClassList.Should().Contain("muted");
        cut.Find("button.sbar-all").TextContent.Should().Be("Select all 48");
        cut.Find("button.sbar-all").HasAttribute("disabled").Should().BeFalse();
        cut.Find("button.sbar-clear").HasAttribute("disabled").Should().BeTrue();
    }

    [Theory]
    [InlineData(1, "1 selected")]
    [InlineData(3, "3 selected")]
    public void Bar_counts_and_enables_clear(int count, string text)
    {
        var cut = RenderBar(count);

        cut.Find(".sbar-count").TextContent.Should().Be(text);
        cut.Find(".sbar-count").ClassList.Should().NotContain("muted");
        cut.Find("button.sbar-clear").HasAttribute("disabled").Should().BeFalse();
    }

    // As the page's header writes its counts (#74), whatever the PC's locale.
    [Fact]
    public void Bar_writes_thousands_with_a_separator()
    {
        var cut = RenderBar(6002, total: 32300);

        cut.Find(".sbar-count").TextContent.Should().Be("6,002 selected");
        cut.Find("button.sbar-all").TextContent.Should().Be("Select all 32,300");
    }

    [Fact]
    public void Select_all_disabled_when_everything_is_selected()
    {
        RenderBar(48).Find("button.sbar-all").HasAttribute("disabled").Should().BeTrue();
        RenderBar(0, total: 0).Find("button.sbar-all").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void Bar_buttons_drive_the_model()
    {
        var model = Model(48, 2);
        var cut = Render<SelectionBar>(p => p
            .Add(b => b.Selection, model)
            .AddChildContent("<span class=\"mine\">tool</span>"));

        cut.Find("button.sbar-all").Click();
        model.Count.Should().Be(48);

        cut.Find("button.sbar-clear").Click();
        model.Count.Should().Be(0);
        cut.Find(".sbar-tools .mine").TextContent.Should().Be("tool");
    }

    // #83: the second click of a double-click on something above the bar that went with the first one.
    [Fact]
    public void Bar_buttons_do_nothing_while_the_page_says_the_click_was_not_meant_for_them()
    {
        var model = Model(48, 2);
        var ignores = true;
        var cut = Render<SelectionBar>(p => p.Add(b => b.Selection, model).Add(b => b.IgnoresClick, () => ignores));

        cut.Find("button.sbar-all").Click();
        cut.Find("button.sbar-clear").Click();
        model.Count.Should().Be(2);
        cut.Find("button.sbar-all").HasAttribute("disabled").Should().BeFalse("it is asked at the click, not when it is drawn");

        ignores = false;
        cut.Find("button.sbar-all").Click();
        model.Count.Should().Be(48);
        cut.Find("button.sbar-clear").Click();
        model.Count.Should().Be(0);
    }

    // Review round 2 of #12: no page can leave the bar stale; it follows the model by itself.
    [Fact]
    public void Bar_follows_the_model_without_the_page()
    {
        var model = Model(10, 0);
        var cut = Render<SelectionBar>(p => p.Add(b => b.Selection, model));

        cut.InvokeAsync(() => model.SelectAll());

        cut.WaitForAssertion(() => cut.Find(".sbar-count").TextContent.Should().Be("10 selected"));
    }

    private Destination? _picked;

    private IRenderedComponent<DestinationMenu> RenderMenu(int count) =>
        Render<DestinationMenu>(p => p
            .Add(m => m.Label, "Send To…")
            .Add(m => m.Destinations, Destinations.SendTo)
            .Add(m => m.Count, count)
            .Add(m => m.OnPick, (Destination d) => _picked = d));

    private static AngleSharp.Dom.IElement Item(IRenderedComponent<DestinationMenu> cut, string label) =>
        cut.FindAll(".dest-item").Single(i => i.TextContent.Trim() == label);

    [Fact]
    public void Destination_menu_disables_what_does_not_fit()
    {
        var one = RenderMenu(1);
        one.Find("button.dest-btn").Click();
        Item(one, "Comparer").HasAttribute("disabled").Should().BeFalse("it looks for the other picture itself (#113)");
        Item(one, "Image Editor").HasAttribute("disabled").Should().BeFalse();

        var two = RenderMenu(2);
        two.Find("button.dest-btn").Click();
        Item(two, "Image Editor").HasAttribute("disabled").Should().BeTrue();
        Item(two, "Image Editor").GetAttribute("title").Should().Be("Works on 1 image at a time");
        Item(two, "Comparer").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void Destination_menu_is_disabled_without_a_selection()
    {
        var cut = RenderMenu(0);

        cut.Find("button.dest-btn").HasAttribute("disabled").Should().BeTrue();
        cut.Find("button.dest-btn").TextContent.Should().Be("Send To… ▾");
    }

    [Fact]
    public void Picking_a_destination_raises_OnPick_and_closes()
    {
        var cut = RenderMenu(3);
        cut.Find("button.dest-btn").Click();

        Item(cut, "Batch Upscale").Click();

        _picked.Should().Be(Destinations.BatchUpscale);
        cut.FindAll(".dest-menu").Should().BeEmpty();
    }

    [Fact]
    public void Rating_buttons_raise_their_rating()
    {
        var rated = new List<ImageRating>();
        var cut = Render<RatingBar>(p => p.Add(r => r.OnRate, (ImageRating x) => rated.Add(x)));

        cut.Find("button.rate-ready").Click();
        cut.Find("button.rate-trash").Click();
        cut.Find("button.rate-clear").Click();

        rated.Should().Equal(ImageRating.Ready, ImageRating.Trash, ImageRating.None);
        cut.Find("button.rate-ready").TextContent.Should().Be("👍 Ready");
        cut.Find("button.rate-trash").TextContent.Should().Be("👎 Trash");
        cut.Find("button.rate-clear").TextContent.Should().Be("Clear rating");
    }

    [Fact]
    public void Rating_buttons_are_disabled_without_a_selection()
    {
        var cut = Render<RatingBar>(p => p.Add(r => r.Disabled, true));

        cut.FindAll("button").Should().OnlyContain(b => b.HasAttribute("disabled"));
    }

    [Fact]
    public void Favorite_toggle_text_and_callback()
    {
        var toggles = 0;
        var cut = Render<FavoriteToggle>(p => p.Add(f => f.AllFavorite, false).Add(f => f.OnToggle, () => toggles++));
        cut.Find("button.fav-toggle").TextContent.Should().Be("★ Favorite");

        cut.Find("button.fav-toggle").Click();
        toggles.Should().Be(1);

        cut.Render(p => p.Add(f => f.AllFavorite, true));
        cut.Find("button.fav-toggle").TextContent.Should().Be("★ Unfavorite");
    }

    [Theory]
    [InlineData(1, 1, 0, false, "Needs exactly 1 image")]
    [InlineData(1, 1, 1, true, null)]
    [InlineData(1, 1, 2, false, "Works on 1 image at a time")]
    [InlineData(2, null, 1, false, "Needs at least 2 images")]
    [InlineData(2, null, 9, true, null)]
    [InlineData(1, 4, 5, false, "Works on up to 4 images")]
    [InlineData(1, null, 0, false, "Needs at least 1 image")]
    public void Destination_Fits_and_WhyNot_table(int min, int? max, int count, bool fits, string? why)
    {
        var d = new Destination("x", "X", min, max);

        d.Fits(count).Should().Be(fits);
        d.WhyNot(count, "image").Should().Be(why);
    }

    [Fact]
    public void Catalogue_offers_the_decided_destinations()
    {
        Destinations.AddTo.Select(d => d.Label).Should().Equal("Dataset", "Training run");
        Destinations.MarkAs.Select(d => d.Label).Should().Equal("NSFW", "Safe", "As the tagger says");
        Destinations.SendTo.Select(d => d.Label).Should().Equal("Image Editor", "Comparer", "Batch Upscale", "Batch Crop", "Captioning");
        Destinations.ImageEditor.Should().Be(new Destination("image-editor", "Image Editor", 1, 1));
        Destinations.Comparer.Should().Be(new Destination("comparer", "Comparer"));
        Destinations.ToComparer.Should().Equal(Destinations.Comparer);
    }

    // Review round 1 of #12: an emptied selection closes the menu; it never reopens by itself.
    [Fact]
    public void Menu_closes_when_the_selection_empties_and_stays_closed()
    {
        var cut = RenderMenu(1);
        cut.Find("button.dest-btn").Click();
        cut.FindAll(".dest-menu").Should().HaveCount(1);

        cut.Render(p => p.Add(m => m.Count, 0));
        cut.Render(p => p.Add(m => m.Count, 1));

        cut.FindAll(".dest-menu").Should().BeEmpty();
    }
}
