using Bunit;
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Components.Mockups;
using DiffusionNexus.Studio.Electron.Mockups;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Sections;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Mockups;

/// <summary>
/// The mockup dataset page: three steps (Images / Captions / Train) and the version menu, which sits in
/// the header row. The page is rendered under a SectionOutlet, as the layout does, so the header
/// content and the page react to each other.
/// </summary>
public class DatasetPageTests : BunitContext
{
    private readonly MockDatasetStore _store = new();

    // The tests written before slice 3 run in NSFW mode, where nothing is hidden; the SFW tests set it.
    private readonly FakeContentModeService _mode = new() { Mode = ContentMode.Nsfw };

    public DatasetPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(_store);
        Services.AddSingleton<IContentModeService>(_mode);
        Services.AddScoped<DiffusionNexus.Studio.Electron.Services.Viewer.DockedViewerHost>();
        Services.AddSingleton(new DiffusionNexus.Studio.Electron.Services.Viewer.ViewerSessions());
        Services.AddSingleton<DiffusionNexus.Studio.Electron.Services.Viewer.IViewerWindowHost>(new DiffusionNexus.Studio.Electron.Services.Viewer.NullViewerWindowHost());
    }

    private IRenderedComponent<IComponent> RenderPage(string id = "anime-girl", string? query = null)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"datasets/{id}{query}");

        // What MainLayout does: the outlet in the header, the page as the body.
        return Render(b =>
        {
            b.OpenComponent<SectionOutlet>(0);
            b.AddAttribute(1, nameof(SectionOutlet.SectionName), MainLayout.HeaderSection);
            b.CloseComponent();
            b.OpenComponent<DatasetPage>(2);
            b.AddAttribute(3, nameof(DatasetPage.Id), id);
            b.CloseComponent();
        });
    }

    private static string Check(IRenderedComponent<IComponent> cut, string row) =>
        cut.Find($"[data-check='{row}'] .n").TextContent;

    [Fact]
    public void Opens_the_highest_version_on_the_images_step()
    {
        var cut = RenderPage();

        cut.Find("button.ver").TextContent.Should().Contain("V3");
        Check(cut, "images").Should().Be("48");
        Check(cut, "blurry").Should().Be("2");
        Check(cut, "duplicates").Should().Be("1");
        Check(cut, "small").Should().Be("0");
        cut.FindAll(".sgrid-tile .thumb").Should().HaveCount(48);
        cut.Find(".sgrid-leading .add").TextContent.Should().Contain("Add images");
    }

    [Fact]
    public void Header_shows_the_crumb_and_the_open_step()
    {
        var cut = RenderPage();

        cut.Find(".crumb").TextContent.Should().Contain("Datasets").And.Contain("Anime Girl");
        cut.FindAll(".seg a").Select(a => a.TextContent.Trim()).Should().Equal("Images", "Captions", "Train");
        cut.Find(".seg a.on").TextContent.Trim().Should().Be("Images");
        cut.Find(".seg a[href='datasets/anime-girl?step=captions']").Should().NotBeNull();
    }

    [Fact]
    public void Version_menu_lists_versions_with_counts_tick_and_nsfw()
    {
        var cut = RenderPage();
        cut.FindAll(".menu").Should().BeEmpty();

        cut.Find("button.ver").Click();

        var rows = cut.FindAll(".menu .mi.version");
        rows.Select(r => r.QuerySelector(".v")!.TextContent).Should().Equal("V3", "V2", "V1");
        rows.Select(r => r.QuerySelector(".cnt")!.TextContent).Should().Equal("48 images", "41 images", "30 images");
        rows[0].QuerySelector(".chk").Should().NotBeNull();
        rows[1].QuerySelector(".chk").Should().BeNull();
        rows[2].QuerySelector(".nsfw")!.TextContent.Should().Be("NSFW");
        rows[0].QuerySelector(".nsfw").Should().BeNull();
        cut.Find(".menu .mi.act.new").TextContent.Should().Be("+ New version from V3");
        cut.Find(".menu .mi.act.nsfw-toggle").TextContent.Should().Be("Mark V3 as NSFW");
    }

    [Fact]
    public void Picking_a_version_switches_the_page_and_closes_the_menu()
    {
        var cut = RenderPage();

        cut.Find("button.ver").Click();
        cut.FindAll(".menu .mi.version")[1].Click();

        cut.FindAll(".menu").Should().BeEmpty();
        cut.Find("button.ver").TextContent.Should().Contain("V2");
        Check(cut, "images").Should().Be("41");
    }

    [Fact]
    public void New_version_is_added_and_opened()
    {
        var cut = RenderPage();

        cut.Find("button.ver").Click();
        cut.Find(".menu .mi.act.new").Click();

        cut.Find("button.ver").TextContent.Should().Contain("V4");
        Check(cut, "images").Should().Be("48");
        cut.Find(".restart-note").TextContent.Should().Be("V4 exists until Studio closes (mockup).");
        _store.Find("anime-girl")!.Versions.Should().HaveCount(4);
    }

    [Fact]
    public void Nsfw_toggle_flips_the_mark()
    {
        var cut = RenderPage();

        cut.Find("button.ver").Click();
        cut.Find(".menu .mi.act.nsfw-toggle").Click();
        cut.Find("button.ver").Click();

        cut.FindAll(".menu .mi.version")[0].QuerySelector(".nsfw").Should().NotBeNull();
        cut.Find(".menu .mi.act.nsfw-toggle").TextContent.Should().Be("Unmark V3 as NSFW");
    }

    // Review round 2 of PR #9: Blazor reuses the header across datasets and steps, so an open menu
    // stayed open on the next page.
    [Fact]
    public void Another_dataset_or_step_closes_the_menu()
    {
        var anime = _store.Find("anime-girl")!;
        var cut = Render<DatasetHeader>(p => p
            .Add(h => h.Dataset, anime)
            .Add(h => h.Version, anime.Versions[^1])
            .Add(h => h.Step, "images"));

        cut.Find("button.ver").Click();
        cut.Render(p => p.Add(h => h.Step, "captions"));
        cut.FindAll(".menu").Should().BeEmpty();

        cut.Find("button.ver").Click();
        var product = _store.Find("product-shots")!;
        cut.Render(p => p.Add(h => h.Dataset, product).Add(h => h.Version, product.Versions[^1]));
        cut.FindAll(".menu").Should().BeEmpty();
    }

    [Fact]
    public void Clicking_outside_closes_the_menu()
    {
        var cut = RenderPage();

        cut.Find("button.ver").Click();
        cut.Find(".menu-backdrop").Click();

        cut.FindAll(".menu").Should().BeEmpty();
    }

    [Theory]
    [InlineData("?step=captions", "captions")]
    [InlineData("?step=CAPTIONS", "captions")]
    [InlineData("?step=train", "train")]
    [InlineData("?step=foo", "images")]
    [InlineData("", "images")]
    public void Step_comes_from_the_query(string query, string expected)
    {
        var cut = RenderPage(query: query);

        cut.Find(".seg a.on").TextContent.Trim().ToLowerInvariant().Should().Be(expected);
        switch (expected)
        {
            case "captions":
                cut.FindAll(".captions textarea").Should().HaveCount(48);
                break;
            case "train":
                cut.Markup.Should().Contain("Export for training");
                cut.Find(".train .tag").TextContent.Should().Be("planned");
                break;
            default:
                cut.FindAll(".sgrid-tile .thumb").Should().HaveCount(48);
                break;
        }
    }

    [Fact]
    public void Captions_are_editable_in_memory()
    {
        var cut = RenderPage(query: "?step=captions");

        cut.FindAll(".captions textarea")[0].Change("a new caption");

        _store.Find("anime-girl")!.Versions.Single(v => v.Number == 3).Images[0].Caption.Should().Be("a new caption");
    }

    [Fact]
    public void Train_step_summarises_the_open_version()
    {
        var anime = _store.Find("anime-girl")!;
        var v3 = anime.Versions.Single(v => v.Number == 3);
        var captioned = v3.Images.Count(i => !string.IsNullOrWhiteSpace(i.Caption));

        var cut = RenderPage(query: "?step=train");

        cut.Find("[data-summary='images'] .n").TextContent.Should().Be("48");
        cut.Find("[data-summary='captions'] .n").TextContent.Should().Be($"{captioned} of 48");
        cut.Find("[data-summary='nsfw'] .n").TextContent.Should().Be("No");
    }

    [Fact]
    public void Unknown_dataset_says_not_found()
    {
        var cut = RenderPage(id: "nope");

        cut.Markup.Should().Contain("Dataset not found");
        cut.Find("a[href='datasets']").TextContent.Should().Be("Back to datasets");
        cut.Find(".crumb").TextContent.Should().Contain("Datasets");
    }

    [Fact]
    public void Send_to_image_editor_with_one_image_navigates()
    {
        var cut = RenderPage();

        Tile(cut, 0).Click();
        PickSendTo(cut, "Image Editor");

        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("image-editor?from=Anime%20Girl%2Fimg_001.png");
    }

    [Fact]
    public void Thumbnails_carry_their_marks()
    {
        var thumbs = RenderPage().FindAll(".sgrid-tile .thumb");

        thumbs[1].ClassList.Should().Contain("warn");
        thumbs[4].ClassList.Should().Contain("dup");
        thumbs[0].ClassList.Should().NotContain("warn").And.NotContain("dup");
    }

    [Fact]
    public void Mock_button_shows_the_note()
    {
        var cut = RenderPage();

        cut.FindAll(".side button").Single(b => b.TextContent == "Upscale small images").Click();

        cut.WaitForAssertion(() => cut.Find(".mock-note").TextContent.Should().Be("Mockup: this would upscale small images"));
    }

    // Slice 3: the page follows the content mode.
    private static IEnumerable<string> MenuVersions(IRenderedComponent<IComponent> cut) =>
        cut.FindAll(".menu .mi.version .v").Select(v => v.TextContent);

    [Fact]
    public void Sfw_menu_lists_only_visible_versions_and_says_so()
    {
        _mode.Mode = ContentMode.Sfw;
        var cut = RenderPage();

        cut.Find("button.ver").Click();

        MenuVersions(cut).Should().Equal("V3", "V2");
        cut.Find(".menu .hidden-note").TextContent.Should().Be("1 version hidden by SFW mode");
    }

    [Fact]
    public async Task Switching_to_sfw_on_a_hidden_version_moves_to_a_visible_one()
    {
        var cut = RenderPage();
        cut.Find("button.ver").Click();
        cut.FindAll(".menu .mi.version")[2].Click();
        cut.Find("button.ver").TextContent.Should().Contain("V1");

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() =>
        {
            cut.Find("button.ver").TextContent.Should().Contain("V3");
            cut.Find("p.hidden-note").TextContent.Should().Be("V1 is hidden by SFW mode");
        });
    }

    [Fact]
    public void Marking_the_open_version_nsfw_in_sfw_moves_away()
    {
        _mode.Mode = ContentMode.Sfw;
        var cut = RenderPage();

        cut.Find("button.ver").Click();
        cut.Find(".menu .mi.act.nsfw-toggle").Click();

        cut.Find("button.ver").TextContent.Should().Contain("V2");
        cut.Find("p.hidden-note").TextContent.Should().Be("V3 is hidden by SFW mode");
    }

    [Fact]
    public async Task Switching_while_the_menu_is_open_refilters_it()
    {
        var cut = RenderPage();
        cut.Find("button.ver").Click();
        MenuVersions(cut).Should().Equal("V3", "V2", "V1");

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => MenuVersions(cut).Should().NotContain("V1"));
    }

    [Fact]
    public void Deep_link_to_a_hidden_dataset_says_so()
    {
        _mode.Mode = ContentMode.Sfw;
        var cut = RenderPage(id: "studio-portraits");

        cut.Find("h1").TextContent.Should().Be("This dataset is hidden by SFW mode");
        // Review round 1 of #10: SFW hides the name everywhere else, so the hidden page must too.
        cut.Markup.Should().NotContain("Studio Portraits");
        cut.Find("a[href='datasets']").TextContent.Should().Be("Back to datasets");
        cut.FindAll("button.ver").Should().BeEmpty();

        cut.Find("button.switch-nsfw").Click();

        _mode.Mode.Should().Be(ContentMode.Nsfw);
        cut.WaitForAssertion(() => cut.Find("button.ver").TextContent.Should().Contain("V1"));
    }

    [Fact]
    public async Task Back_to_nsfw_clears_the_hidden_note()
    {
        _mode.Mode = ContentMode.Sfw;
        var cut = RenderPage();
        cut.Find("button.ver").Click();
        cut.Find(".menu .mi.act.nsfw-toggle").Click();
        cut.FindAll("p.hidden-note").Should().HaveCount(1);

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));

        cut.WaitForAssertion(() => cut.FindAll("p.hidden-note").Should().BeEmpty());
    }

    [Fact]
    public void New_version_from_an_nsfw_version_is_nsfw()
    {
        var cut = RenderPage();
        cut.Find("button.ver").Click();
        cut.FindAll(".menu .mi.version")[2].Click();

        cut.Find("button.ver").Click();
        cut.Find(".menu .mi.act.new").Click();

        cut.Find("button.ver").TextContent.Should().Contain("V4");
        cut.Find("button.ver").Click();
        cut.FindAll(".menu .mi.version")[0].QuerySelector(".nsfw").Should().NotBeNull();
    }

    // Review round 2 of #10: switching back returns to the version the switch moved away from.
    [Fact]
    public async Task Switching_back_returns_to_the_version_the_user_was_on()
    {
        var cut = RenderPage();
        cut.Find("button.ver").Click();
        cut.FindAll(".menu .mi.version")[2].Click();

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));
        cut.WaitForAssertion(() => cut.Find("button.ver").TextContent.Should().Contain("V3"));

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));
        cut.WaitForAssertion(() => cut.Find("button.ver").TextContent.Should().Contain("V1"));
    }

    [Fact]
    public async Task A_version_picked_meanwhile_is_kept_on_switching_back()
    {
        var cut = RenderPage();
        cut.Find("button.ver").Click();
        cut.FindAll(".menu .mi.version")[2].Click();
        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));
        cut.Find("button.ver").Click();
        cut.FindAll(".menu .mi.version")[1].Click();

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));

        cut.WaitForAssertion(() => cut.Find("button.ver").TextContent.Should().Contain("V2"));
    }

    // Review round 2 of #10: an image sent on from an NSFW version is NSFW (the hand-off says so).
    [Fact]
    public void Send_to_image_editor_from_an_nsfw_version_marks_it()
    {
        var cut = RenderPage(id: "studio-portraits");

        Tile(cut, 0).Click();
        PickSendTo(cut, "Image Editor");

        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("image-editor?from=Studio%20Portraits%2Fimg_001.png&nsfw=1");
    }

    // Slice 4: the Images step on the shared grid, bar and rating.
    private static AngleSharp.Dom.IElement Tile(IRenderedComponent<IComponent> cut, int index) =>
        cut.FindAll(".sgrid-tile")[index];

    private static void PickSendTo(IRenderedComponent<IComponent> cut, string label)
    {
        cut.FindAll("button.dest-btn").Single(b => b.TextContent.StartsWith("Send To")).Click();
        cut.FindAll(".dest-item").Single(i => i.TextContent.Trim() == label).Click();
    }

    private static string Summary(IRenderedComponent<IComponent> cut, string row) =>
        cut.Find($"[data-sel='{row}']").TextContent.Trim();

    [Fact]
    public void Rating_the_selection_marks_the_tiles()
    {
        var cut = RenderPage();

        Tile(cut, 6).Click();
        Tile(cut, 8).Click(new MouseEventArgs { ShiftKey = true });
        cut.Find("button.rate-trash").Click();

        for (var i = 6; i <= 8; i++) Tile(cut, i).QuerySelector(".rating-badge.trash").Should().NotBeNull();
        cut.FindAll(".sgrid-tile .rating-badge.trash").Should().HaveCount(4);
        Summary(cut, "trash").Should().Be("3");
    }

    [Fact]
    public void Image_editor_is_disabled_for_two_images()
    {
        var cut = RenderPage();
        Tile(cut, 0).Click();
        Tile(cut, 1).Click(new MouseEventArgs { CtrlKey = true });

        cut.FindAll("button.dest-btn").Single(b => b.TextContent.StartsWith("Send To")).Click();

        cut.FindAll(".dest-item").Single(i => i.TextContent.Trim() == "Image Editor").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void Side_panel_summarises_the_selection()
    {
        var cut = RenderPage();
        Summary(cut, "summary").Should().Be("Nothing selected");

        Tile(cut, 0).Click();
        Summary(cut, "summary").Should().Be("img_001.png");

        Tile(cut, 2).Click(new MouseEventArgs { ShiftKey = true });
        Summary(cut, "summary").Should().Be("3 images");
        Summary(cut, "ready").Should().Be("2");
        Summary(cut, "trash").Should().Be("0");
    }

    [Fact]
    public void Switching_version_empties_the_selection()
    {
        var cut = RenderPage();
        Tile(cut, 0).Click();
        cut.Find(".sbar-count").TextContent.Should().Be("1 selected");

        cut.Find("button.ver").Click();
        cut.FindAll(".menu .mi.version")[1].Click();

        cut.Find(".sbar-count").TextContent.Should().Be("Nothing selected");
    }

    [Fact]
    public void New_version_copies_the_ratings()
    {
        var cut = RenderPage();

        cut.Find("button.ver").Click();
        cut.Find(".menu .mi.act.new").Click();

        cut.FindAll(".sgrid-tile .rating-badge.ready").Should().HaveCount(3);
        cut.FindAll(".sgrid-tile .rating-badge.trash").Should().HaveCount(1);
    }

    [Fact]
    public void Bar_tools_show_the_mock_note()
    {
        var cut = RenderPage();
        Tile(cut, 0).Click();
        Tile(cut, 1).Click(new MouseEventArgs { CtrlKey = true });

        PickSendTo(cut, "Batch Upscale");

        cut.WaitForAssertion(() => cut.Find(".mock-note").TextContent.Should().Be("Mockup: this would send 2 images to Batch Upscale"));
    }

    // Slice 5: the dataset grid opens the viewer; edits show on the tiles; another version closes it.
    private DiffusionNexus.Studio.Electron.Services.Viewer.DockedViewerHost Docked =>
        Services.GetRequiredService<DiffusionNexus.Studio.Electron.Services.Viewer.DockedViewerHost>();

    [Fact]
    public async Task Rating_in_the_viewer_marks_the_tile()
    {
        var cut = RenderPage();
        Tile(cut, 10).DoubleClick();
        var session = Docked.Session!;

        await cut.InvokeAsync(() =>
        {
            ((DiffusionNexus.Studio.Electron.Services.Viewer.IRateableItem)session.Current!).Rating = DiffusionNexus.Studio.Core.Selection.ImageRating.Trash;
            session.NotifyEdited(session.Current!);
        });

        cut.WaitForAssertion(() => Tile(cut, 10).QuerySelector(".rating-badge.trash").Should().NotBeNull());
    }

    [Fact]
    public void Another_version_closes_the_viewer()
    {
        var cut = RenderPage();
        Tile(cut, 0).DoubleClick();
        var session = Docked.Session!;

        cut.Find("button.ver").Click();
        cut.FindAll(".menu .mi.version")[1].Click();

        session.IsClosed.Should().BeTrue();
        Docked.Session.Should().BeNull();
    }

    [Fact]
    public void Viewer_opens_on_the_dataset_picture_with_its_caption()
    {
        var cut = RenderPage();

        Tile(cut, 3).DoubleClick();

        Docked.Session!.Current!.Title.Should().Be("img_004.png");
        Docked.Session.Current.Should().BeAssignableTo<DiffusionNexus.Studio.Electron.Services.Viewer.ICaptionedItem>();
    }
}
