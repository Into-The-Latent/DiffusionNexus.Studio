using Bunit;
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Components.Mockups;
using DiffusionNexus.Studio.Electron.Mockups;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Sections;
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

    public DatasetPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(_store);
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
        cut.FindAll(".grid .thumb").Should().HaveCount(48);
        cut.Find(".grid .add").TextContent.Should().Contain("Add images");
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
                cut.FindAll(".grid .thumb").Should().HaveCount(48);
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
    public void Edit_in_Image_Editor_needs_a_selection_and_links_with_the_image()
    {
        var cut = RenderPage();
        cut.FindAll("a.btn.primary").Should().BeEmpty();
        cut.Find(".btn.primary.disabled").TextContent.Should().Be("Edit in Image Editor");

        cut.FindAll(".grid .thumb")[0].Click();

        cut.FindAll(".grid .thumb")[0].ClassList.Should().Contain("sel");
        cut.Find("a.btn.primary").GetAttribute("href").Should().Be("image-editor?from=Anime%20Girl%2Fimg_001.png");
    }

    [Fact]
    public void Thumbnails_carry_their_marks()
    {
        var thumbs = RenderPage().FindAll(".grid .thumb");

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
}
