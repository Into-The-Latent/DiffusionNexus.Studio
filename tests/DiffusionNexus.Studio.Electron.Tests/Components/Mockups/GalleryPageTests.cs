using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Electron.Components.Grid;
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Components.Mockups;
using DiffusionNexus.Studio.Electron.Mockups;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Sections;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Mockups;

/// <summary>The mock Gallery: the second place the shared grid, selection and bar are used.</summary>
public class GalleryPageTests : BunitContext
{
    private readonly FakeContentModeService _mode = new() { Mode = ContentMode.Nsfw };

    public GalleryPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(new MockGalleryStore());
        Services.AddSingleton<IContentModeService>(_mode);
        Services.AddScoped<DiffusionNexus.Studio.Electron.Services.Viewer.DockedViewerHost>();
        Services.AddSingleton(new DiffusionNexus.Studio.Electron.Services.Viewer.ViewerSessions());
        Services.AddSingleton<DiffusionNexus.Studio.Electron.Services.Viewer.IViewerWindowHost>(new DiffusionNexus.Studio.Electron.Services.Viewer.NullViewerWindowHost());
    }

    // As MainLayout does: the header outlet (where the layout switch lives) and the page.
    private IRenderedComponent<IComponent> RenderGallery() =>
        Render(b =>
        {
            b.OpenComponent<SectionOutlet>(0);
            b.AddAttribute(1, nameof(SectionOutlet.SectionName), MainLayout.HeaderSection);
            b.CloseComponent();
            b.OpenComponent<GalleryPage>(2);
            b.CloseComponent();
        });

    private static AngleSharp.Dom.IElement Tile(IRenderedComponent<IComponent> cut, int index) =>
        cut.FindAll(".sgrid-tile")[index];

    private static AngleSharp.Dom.IElement LayoutButton(IRenderedComponent<IComponent> cut, string label) =>
        cut.FindAll(".seg button").Single(b => b.TextContent.Trim() == label);

    private static void Pick(IRenderedComponent<IComponent> cut, string menu, string label)
    {
        cut.FindAll("button.dest-btn").Single(b => b.TextContent.StartsWith(menu)).Click();
        cut.FindAll(".dest-item").Single(i => i.TextContent.Trim() == label).Click();
    }

    [Fact]
    public void Gallery_shows_every_image_in_showcase_by_default()
    {
        var cut = RenderGallery();

        cut.FindAll(".sgrid-tile").Should().HaveCount(60);
        cut.Find(".sgrid").ClassList.Should().Contain("sgrid-showcase");
        LayoutButton(cut, "Showcase").ClassList.Should().Contain("on");
        cut.Find(".mockup-banner").TextContent.Should().Be("Mockup: sample data");
    }

    [Fact]
    public void Switching_to_grid_keeps_the_selection()
    {
        var cut = RenderGallery();
        Tile(cut, 3).Click();
        Tile(cut, 5).Click(new MouseEventArgs { ShiftKey = true });

        LayoutButton(cut, "Grid").Click();

        cut.Find(".sgrid").ClassList.Should().Contain("sgrid-grid");
        cut.FindAll(".sgrid-tile.sel").Should().HaveCount(3);
        cut.Find(".sbar-count").TextContent.Should().Be("3 selected");
    }

    [Fact]
    public void Sfw_hides_nsfw_images_and_says_so()
    {
        _mode.Mode = ContentMode.Sfw;

        var cut = RenderGallery();

        cut.FindAll(".sgrid-tile").Should().HaveCount(55);
        cut.Find("p.hidden-note").TextContent.Should().Be("5 hidden by SFW mode");
    }

    [Fact]
    public async Task Switching_to_sfw_drops_a_selected_nsfw_image()
    {
        var cut = RenderGallery();
        Tile(cut, 5).Click();
        Tile(cut, 6).Click(new MouseEventArgs { CtrlKey = true });
        cut.Find(".sbar-count").TextContent.Should().Be("2 selected");

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() =>
        {
            cut.Find(".sbar-count").TextContent.Should().Be("1 selected");
            cut.Find("button.sbar-all").TextContent.Should().Be("Select all 55");
        });
    }

    [Fact]
    public void Favorite_toggle_marks_the_selection()
    {
        var cut = RenderGallery();
        Tile(cut, 1).Click();
        Tile(cut, 2).Click(new MouseEventArgs { CtrlKey = true });
        cut.Find("button.fav-toggle").TextContent.Should().Be("★ Favorite");

        cut.Find("button.fav-toggle").Click();

        Tile(cut, 1).QuerySelector(".fav-badge").Should().NotBeNull();
        Tile(cut, 2).QuerySelector(".fav-badge").Should().NotBeNull();
        cut.Find("button.fav-toggle").TextContent.Should().Be("★ Unfavorite");
    }

    [Fact]
    public void Add_to_dataset_shows_the_mock_note()
    {
        var cut = RenderGallery();
        Tile(cut, 1).Click();
        Tile(cut, 2).Click(new MouseEventArgs { CtrlKey = true });

        Pick(cut, "Add To", "Dataset");

        cut.WaitForAssertion(() => cut.Find(".mock-note").TextContent.Should().Be("Mockup: this would add 2 images to Dataset"));
    }

    [Fact]
    public void Send_to_image_editor_navigates_with_the_file_name()
    {
        var cut = RenderGallery();
        Tile(cut, 1).Click();

        Pick(cut, "Send To", "Image Editor");

        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("image-editor?from=ComfyUI_00002_.png");
    }

    [Fact]
    public void Send_to_image_editor_marks_an_nsfw_image()
    {
        var cut = RenderGallery();
        Tile(cut, 5).Click();

        Pick(cut, "Send To", "Image Editor");

        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("image-editor?from=ComfyUI_00006_.png&nsfw=1");
    }

    [Fact]
    public void Double_click_opens_the_docked_viewer_with_generation_info()
    {
        var cut = RenderGallery();

        Tile(cut, 0).DoubleClick();

        var session = Docked.Session!;
        session.Current!.Title.Should().Be("ComfyUI_00001_.png");
        session.Current.Should().BeAssignableTo<DiffusionNexus.Studio.Electron.Services.Viewer.IGenerationInfoItem>();
        ((DiffusionNexus.Studio.Electron.Services.Viewer.IGenerationInfoItem)session.Current).Info.Prompt.Should().NotBeNullOrWhiteSpace();
        Tile(cut, 0).ClassList.Should().Contain("sel");
    }

    private DiffusionNexus.Studio.Electron.Services.Viewer.DockedViewerHost Docked =>
        Services.GetRequiredService<DiffusionNexus.Studio.Electron.Services.Viewer.DockedViewerHost>();

    // Slice 5, Review Focus 3: SFW hides the open picture; the viewer moves on and says so.
    [Fact]
    public async Task Sfw_switch_moves_the_open_viewer_off_an_nsfw_picture()
    {
        var cut = RenderGallery();
        Tile(cut, 5).DoubleClick();

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() =>
        {
            var session = Docked.Session!;
            session.Current!.Title.Should().Be("ComfyUI_00007_.png");
            session.HiddenNote.Should().Be("ComfyUI_00006_.png is hidden by SFW mode");
            cut.Find(".sbar-count").TextContent.Should().Be("1 selected");
        });
    }

    [Fact]
    public async Task Send_from_the_viewer_is_handled_by_the_page()
    {
        var cut = RenderGallery();
        Tile(cut, 1).DoubleClick();

        await cut.InvokeAsync(() => Docked.Session!.RequestSend(Destinations.BatchUpscale));

        cut.WaitForAssertion(() => cut.Find(".mock-note").TextContent.Should().Be("Mockup: this would send 1 image to Batch Upscale"));
    }

    [Fact]
    public void Store_seeds_favourites_nsfw_and_mixed_proportions()
    {
        var store = new MockGalleryStore();

        store.All.Should().HaveCount(60);
        store.All.Count(i => i.Nsfw).Should().Be(5);
        store.All.Count(i => i.Favorite).Should().Be(9);
        store.All.Select(i => i.AspectRatio).Distinct().Should().HaveCount(6);
        store.All[0].Name.Should().Be("ComfyUI_00001_.png");
    }

    // Review round 1 of #12: after an SFW switch, a tool acts only on what is left.
    [Fact]
    public async Task After_an_sfw_switch_tools_act_only_on_what_is_left()
    {
        var cut = RenderGallery();
        Tile(cut, 5).Click();
        Tile(cut, 6).Click(new MouseEventArgs { CtrlKey = true });

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));
        Pick(cut, "Add To", "Dataset");

        cut.WaitForAssertion(() => cut.Find(".mock-note").TextContent.Should().Be("Mockup: this would add 1 image to Dataset"));
    }
}
