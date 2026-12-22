using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Electron.Components.Grid;
using DiffusionNexus.Studio.Electron.Components.Viewer;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Viewer;

/// <summary>The one image viewer: picture, counter, zoom, keys, and panels by what a picture can do.</summary>
public class ImageViewerTests : BunitContext
{
    private sealed class DatasetLike(string key) : IViewerItem, ICaptionedItem, IRateableItem
    {
        public string Key { get; } = key;
        public string Title => Key;
        public double AspectRatio => 1.0;
        public ViewerPicture Picture { get; } = new(null, 200);
        public CaptionHistory Caption { get; } = new("a caption");
        public CaptionNote? CaptionNote => null;
        public ImageRating Rating { get; set; }
    }

    private sealed class GalleryLike(string key) : IViewerItem, IGenerationInfoItem, IFavoriteItem
    {
        public string Key { get; } = key;
        public string Title => Key;
        public double AspectRatio => 1.5;
        public ViewerPicture Picture { get; } = new(null, 40);
        public GenerationInfo Info { get; } = new("neon alley at night", "blurry", "Qwen-Image 2512", ["CyberCity v2 (0.8)"], 48213, 1328, 885);
        public bool Favorite { get; set; }
    }

    private sealed class FakeClipboard : IClipboard
    {
        public List<string> Copied { get; } = [];

        public Task SetTextAsync(string text)
        {
            Copied.Add(text);
            return Task.CompletedTask;
        }
    }

    private readonly FakeClipboard _clipboard = new();
    private readonly FakeContentModeService _mode = new();

    public ImageViewerTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IClipboard>(_clipboard);
        Services.AddSingleton<IContentModeService>(_mode);
    }

    private static ViewerSession Session(IReadOnlyList<IViewerItem> items, int current = 0) =>
        new(items, items[current], Destinations.SendTo);

    private static List<IViewerItem> Datasets(int count) =>
        Enumerable.Range(1, count).Select(i => (IViewerItem)new DatasetLike($"img_{i:000}.png")).ToList();

    private IRenderedComponent<ImageViewer> RenderViewer(ViewerSession session, bool undocked = false, bool canUndock = true) =>
        Render<ImageViewer>(p => p.Add(v => v.Session, session).Add(v => v.Undocked, undocked).Add(v => v.CanUndock, canUndock));

    private static void Key(IRenderedComponent<ImageViewer> cut, string key, bool ctrl = false) =>
        cut.Find(".viewer").KeyDown(new KeyboardEventArgs { Key = key, CtrlKey = ctrl });

    private static string PicStyle(IRenderedComponent<ImageViewer> cut) => cut.Find(".viewer-pic").GetAttribute("style")!;

    [Fact]
    public void Captioned_item_shows_caption_and_rating_not_generation()
    {
        var cut = RenderViewer(Session(Datasets(3)));

        cut.Find(".viewer-caption").GetAttribute("value").Should().Be("a caption");
        cut.FindAll(".rate-ready").Should().HaveCount(1);
        cut.FindAll("[data-gen]").Should().BeEmpty();
        cut.FindAll(".fav-toggle").Should().BeEmpty();
    }

    [Fact]
    public void Generation_item_shows_info_and_favourite_not_caption()
    {
        var cut = RenderViewer(Session([new GalleryLike("ComfyUI_00001_.png")]));

        cut.Find("[data-gen='prompt']").TextContent.Should().Contain("neon alley at night");
        cut.Find("[data-gen='model']").TextContent.Should().Contain("Qwen-Image 2512");
        cut.Find("[data-gen='loras']").TextContent.Should().Contain("CyberCity v2 (0.8)");
        cut.Find("[data-gen='seed']").TextContent.Should().Contain("48213");
        cut.Find("[data-gen='size']").TextContent.Should().Contain("1328 × 885");
        cut.FindAll(".fav-toggle").Should().HaveCount(1);
        cut.FindAll(".viewer-caption").Should().BeEmpty();
        cut.FindAll(".rate-ready").Should().BeEmpty();
    }

    [Fact]
    public void Counter_and_arrows()
    {
        var cut = RenderViewer(Session(Datasets(5), current: 2));
        cut.Find(".viewer-count").TextContent.Should().Be("3 / 5");

        Key(cut, "ArrowRight");
        cut.Find(".viewer-count").TextContent.Should().Be("4 / 5");

        Key(cut, "End");
        cut.Find(".viewer-count").TextContent.Should().Be("5 / 5");

        Key(cut, "ArrowRight");
        cut.Find(".viewer-count").TextContent.Should().Be("5 / 5");

        Key(cut, "Home");
        cut.Find(".viewer-count").TextContent.Should().Be("1 / 5");
    }

    [Fact]
    public void Rating_keys_only_for_rateable_items()
    {
        var items = Datasets(2);
        var session = Session(items);
        IViewerItem? edited = null;
        session.ItemEdited += i => edited = i;
        var cut = RenderViewer(session);

        Key(cut, "1");
        ((DatasetLike)items[0]).Rating.Should().Be(ImageRating.Ready);
        edited.Should().BeSameAs(items[0]);
        Key(cut, "2");
        ((DatasetLike)items[0]).Rating.Should().Be(ImageRating.Trash);
        Key(cut, "3");
        ((DatasetLike)items[0]).Rating.Should().Be(ImageRating.None);

        var gallery = new GalleryLike("g");
        var other = RenderViewer(Session([gallery]));
        var act = () => Key(other, "1");
        act.Should().NotThrow();
    }

    // Only the page that opened the viewer knows whether a star could be saved (#77).
    [Fact]
    public void S_and_the_button_ask_for_a_star_and_set_none()
    {
        var item = new GalleryLike("g");
        var session = Session([item]);
        var asked = new List<(IViewerItem, bool)>();
        var edits = 0;
        session.FavoriteRequested += (i, favorite) => asked.Add((i, favorite));
        session.ItemEdited += _ => edits++;
        var cut = RenderViewer(session);

        Key(cut, "s");
        cut.Find(".fav-toggle").Click();
        asked.Should().Equal((item, true), (item, true));
        cut.Find(".fav-toggle").TextContent.Should().Be("★ Favorite");
        (item.Favorite, edits).Should().Be((false, 0));

        item.Favorite = true;
        session.Refresh();
        cut.WaitForAssertion(() => cut.Find(".fav-toggle").TextContent.Should().Be("★ Unfavorite"));
        Key(cut, "S");
        cut.Find(".fav-toggle").Click();
        asked.Skip(2).Should().Equal((item, false), (item, false));
    }

    // Review round 1: with "Favorites only" on, S held for a second took the stars of four pictures.
    [Fact]
    public void S_held_asks_once()
    {
        var session = Session([new GalleryLike("g")]);
        var asked = 0;
        session.FavoriteRequested += (_, _) => asked++;
        var cut = RenderViewer(session);

        Key(cut, "s");
        for (var i = 0; i < 5; i++) cut.Find(".viewer").KeyDown(new KeyboardEventArgs { Key = "s", Repeat = true });

        asked.Should().Be(1);
    }

    [Fact]
    public void S_does_nothing_for_an_item_that_cannot_be_a_favorite()
    {
        var session = Session(Datasets(1));
        var asked = 0;
        session.FavoriteRequested += (_, _) => asked++;

        Key(RenderViewer(session), "s");

        asked.Should().Be(0);
    }

    [Fact]
    public void Escape_closes_when_docked_and_docks_when_undocked()
    {
        var docked = Session(Datasets(2));
        Key(RenderViewer(docked), "Escape");
        docked.IsClosed.Should().BeTrue();

        var undocked = Session(Datasets(2));
        var docks = 0;
        undocked.DockRequested += () => docks++;
        Key(RenderViewer(undocked, undocked: true), "Escape");
        docks.Should().Be(1);
        undocked.IsClosed.Should().BeFalse();
    }

    [Fact]
    public void Zoom_steps_and_resets_on_a_new_picture()
    {
        var cut = RenderViewer(Session(Datasets(3)));
        PicStyle(cut).Should().Contain("calc(1 *");

        Key(cut, "+");
        PicStyle(cut).Should().Contain("calc(1.5 *");
        Key(cut, "0");
        PicStyle(cut).Should().Contain("calc(1 *");

        Key(cut, "+");
        Key(cut, "ArrowRight");
        PicStyle(cut).Should().Contain("calc(1 *");
    }

    [Fact]
    public void Ctrl_wheel_zooms_plain_wheel_does_not()
    {
        var cut = RenderViewer(Session(Datasets(1)));

        cut.Find(".viewer-stage").Wheel(new WheelEventArgs { DeltaY = -100 });
        PicStyle(cut).Should().Contain("calc(1 *");

        cut.Find(".viewer-stage").Wheel(new WheelEventArgs { DeltaY = -100, CtrlKey = true });
        PicStyle(cut).Should().Contain("calc(1.5 *");

        cut.Find(".viewer-stage").Wheel(new WheelEventArgs { DeltaY = 100, CtrlKey = true });
        PicStyle(cut).Should().Contain("calc(1 *");
    }

    [Fact]
    public void Double_click_toggles_fit_and_2x()
    {
        var cut = RenderViewer(Session(Datasets(1)));

        cut.Find(".viewer-pic").DoubleClick();
        PicStyle(cut).Should().Contain("calc(2 *");

        cut.Find(".viewer-pic").DoubleClick();
        PicStyle(cut).Should().Contain("calc(1 *");
    }

    [Fact]
    public void Undock_button_only_when_available()
    {
        RenderViewer(Session(Datasets(1)), canUndock: true).FindAll(".viewer-undock").Should().HaveCount(1);
        RenderViewer(Session(Datasets(1)), canUndock: false).FindAll(".viewer-undock").Should().BeEmpty();

        var undocked = RenderViewer(Session(Datasets(1)), undocked: true);
        undocked.FindAll(".viewer-undock").Should().BeEmpty();
        undocked.Find(".viewer-dock").TextContent.Should().Be("⧉ Dock");
    }

    private sealed class Asked : IViewerItem
    {
        public int Asks { get; private set; }
        public string Key => "a";
        public string Title => "a";
        public double AspectRatio { get { Asks++; return 1.5; } }
        public ViewerPicture Picture { get; } = new(null, 40);
    }

    // Review round 3 of #74: an item may read its file for the answer.
    [Fact]
    public void A_render_asks_for_the_proportions_once()
    {
        var item = new Asked();

        var cut = RenderViewer(Session([item]));

        item.Asks.Should().Be(1);
        PicStyle(cut).Should().Contain("aspect-ratio:1.5;");
    }

    // Review round 1 of #74: in NSFW mode nothing is hidden, so the pictures are gone.
    [Theory]
    [InlineData(ContentMode.Sfw, "Nothing to show in SFW mode")]
    [InlineData(ContentMode.Nsfw, "There is nothing to show any more.")]
    public void Empty_session_says_nothing_to_show(ContentMode mode, string text)
    {
        _mode.Mode = mode;
        var session = Session(Datasets(2));
        var cut = RenderViewer(session);

        cut.InvokeAsync(() => session.SetItems([]));

        cut.WaitForAssertion(() => cut.Find(".viewer-empty").TextContent.Should().Be(text));
        cut.FindAll(".viewer-pic").Should().BeEmpty();
    }

    [Fact]
    public void Note_is_shown()
    {
        var items = Datasets(3);
        var session = Session(items, current: 1);
        var cut = RenderViewer(session);

        cut.InvokeAsync(() => session.SetItems([items[0], items[2]]));

        cut.WaitForAssertion(() => cut.Find(".viewer-note").TextContent.Should().Be("img_002.png is hidden by SFW mode"));
    }

    [Fact]
    public void Send_to_raises_the_request_with_the_current_item()
    {
        var items = Datasets(2);
        var session = Session(items, current: 1);
        (Destination, IViewerItem)? sent = null;
        session.SendRequested += (d, i) => sent = (d, i);
        var cut = RenderViewer(session);

        cut.Find("button.dest-btn").Click();
        cut.FindAll(".dest-item").Single(i => i.TextContent.Trim() == "Image Editor").Click();

        sent.Should().Be((Destinations.ImageEditor, items[1]));
    }

    [Fact]
    public void Caption_edit_saves_and_reports_it()
    {
        var items = Datasets(1);
        var session = Session(items);
        var edits = 0;
        session.ItemEdited += _ => edits++;
        var cut = RenderViewer(session);

        cut.Find(".viewer-caption").Change("a new caption");

        ((DatasetLike)items[0]).Caption.Text.Should().Be("a new caption");
        edits.Should().Be(1);
    }

    [Fact]
    public void Copy_puts_the_prompt_on_the_clipboard()
    {
        var cut = RenderViewer(Session([new GalleryLike("g")]));

        cut.Find("[data-gen='prompt'] button.copy").Click();

        _clipboard.Copied.Should().Equal("neon alley at night");
    }

    // Review round 1 of #14: keys with Ctrl / Alt / Meta belong to the window, not the viewer.
    [Fact]
    public void Modified_keys_are_left_to_the_window()
    {
        var item = new GalleryLike("g");
        var session = Session([item, new GalleryLike("h")]);
        var asked = 0;
        session.FavoriteRequested += (_, _) => asked++;
        var cut = RenderViewer(session);

        cut.Find(".viewer").KeyDown(new KeyboardEventArgs { Key = "-", CtrlKey = true });
        cut.Find(".viewer").KeyDown(new KeyboardEventArgs { Key = "=", CtrlKey = true });
        cut.Find(".viewer").KeyDown(new KeyboardEventArgs { Key = "s", CtrlKey = true });
        cut.Find(".viewer").KeyDown(new KeyboardEventArgs { Key = "ArrowRight", AltKey = true });

        PicStyle(cut).Should().Contain("calc(1 *");
        asked.Should().Be(0);
        cut.Find(".viewer-count").TextContent.Should().Be("1 / 2");
    }
}
