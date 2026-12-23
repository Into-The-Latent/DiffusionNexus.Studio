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
        public GenerationInfo? Info { get; set; } = new("neon alley at night", "blurry", "Qwen-Image 2512", [new("CyberCity v2", "0.80")], 48213, 1328, 885);
        public bool Favorite { get; set; }
    }

    private sealed class Blurrable(string key, ViewerPicture? picture = null) : IViewerItem, IGenerationInfoItem, IFavoriteItem, IBlurredItem
    {
        public string Key { get; } = key;
        public string Title => Key;
        public double AspectRatio => 1.5;
        public ViewerPicture Picture { get; } = picture ?? new(null, 40);
        public GenerationInfo? Info { get; set; } = new("neon alley at night", "blurry", "Qwen-Image 2512", [], 48213, 1328, 885);
        public bool Favorite => false;
        public bool IsBlurred { get; set; } = true;
    }

    private readonly FakeClipboard _clipboard = new();
    private readonly FakeContentModeService _mode = new();
    private readonly ManualClock _clock = new(DateTimeOffset.UnixEpoch);

    public ImageViewerTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IClipboard>(_clipboard);
        Services.AddSingleton<IContentModeService>(_mode);
        Services.AddSingleton<TimeProvider>(_clock);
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
        cut.Find("[data-gen='loras']").TextContent.Should().Contain("CyberCity v2 (0.80)");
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

    // ---------- blurred (#89) ----------

    private static string Why(IRenderedComponent<ImageViewer> cut) => cut.Find(".viewer-cover p").TextContent;

    [Fact]
    public void A_blurred_picture_is_drawn_so_says_why_and_the_button_asks_for_it()
    {
        var item = new Blurrable("a.png");
        var session = Session([item]);
        var asked = new List<IViewerItem>();
        session.UnblurRequested += asked.Add;
        var cut = RenderViewer(session);

        cut.Find(".viewer-pic").ClassList.Should().Contain("viewer-blur");
        Why(cut).Should().Be("Blurred in SFW mode: nobody has checked this picture for NSFW yet.");
        var button = cut.Find(".viewer-show");
        (button.TagName, button.GetAttribute("type"), button.TextContent).Should().Be(("BUTTON", "button", "Show picture"));
        cut.Find(".viewer-title").TextContent.Should().Be("a.png");

        button.Click();
        asked.Should().Equal(item);
        cut.Find(".viewer-pic").ClassList.Should().Contain("viewer-blur", "it only asks: the page decides");

        item.IsBlurred = false;
        session.Refresh();
        cut.WaitForAssertion(() => cut.Find(".viewer-pic").ClassName.Should().Be("viewer-pic"));
        cut.FindAll(".viewer-cover, .viewer-show").Should().BeEmpty();
    }

    [Fact]
    public void A_blurred_picture_is_not_zoomed()
    {
        var item = new Blurrable("a.png");
        var session = Session([item]);
        var cut = RenderViewer(session);

        Key(cut, "+");
        PicStyle(cut).Should().Contain("calc(1 *");
        Key(cut, "=");
        PicStyle(cut).Should().Contain("calc(1 *");
        cut.Find(".viewer-stage").Wheel(new WheelEventArgs { DeltaY = -100, CtrlKey = true });
        PicStyle(cut).Should().Contain("calc(1 *");
        cut.Find(".viewer-pic").DoubleClick();
        PicStyle(cut).Should().Contain("calc(1 *");

        item.IsBlurred = false;
        session.Refresh();
        cut.WaitForAssertion(() => cut.FindAll(".viewer-blur").Should().BeEmpty());
        PicStyle(cut).Should().Contain("calc(1 *", "it starts at Fit");
        Key(cut, "+");
        PicStyle(cut).Should().Contain("calc(1.5 *");

        // SFW mode is switched on while it is zoomed.
        item.IsBlurred = true;
        session.Refresh();
        cut.WaitForAssertion(() => PicStyle(cut).Should().Contain("calc(1 *"));
    }

    [Theory]
    [InlineData("/media/clip.mp4")]
    [InlineData(null)]
    public void A_blurred_video_has_no_video_element(string? url)
    {
        var item = new Blurrable("clip.mp4", new ViewerPicture(url, null, IsVideo: true));
        var session = Session([item]);
        var cut = RenderViewer(session);

        cut.FindAll("video, .viewer-pic, .viewer-empty").Should().BeEmpty();
        Why(cut).Should().Be("Blurred in SFW mode: nobody has checked this video for NSFW yet.");
        cut.Find(".viewer-show").TextContent.Should().Be("Show video");
        cut.Markup.Should().NotContain("/media/");

        item.IsBlurred = false;
        session.Refresh();
        cut.WaitForAssertion(() => cut.FindAll(url is null ? ".viewer-empty" : "video").Should().HaveCount(1));
        cut.FindAll(".viewer-cover").Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void How_a_blurred_picture_was_made_is_not_shown(bool isKnown)
    {
        var item = new Blurrable("a.png");
        var info = item.Info;
        if (!isKnown) item.Info = null;
        var session = Session([item]);
        var cut = RenderViewer(session);

        var panel = cut.FindAll(".viewer-generation").Should().ContainSingle().Subject;
        panel.QuerySelector("h6")!.TextContent.Should().Be("Generation data");
        panel.QuerySelector(".gen-note")!.TextContent.Should().Be("Hidden while the picture is blurred.");
        cut.FindAll("[data-gen]").Should().BeEmpty();
        cut.Markup.Should().NotContain("neon alley").And.NotContain("Qwen-Image").And.NotContain("48213");
        cut.FindAll(".viewer-details").Should().HaveCount(1, "there is a panel to hide");

        (item.Info, item.IsBlurred) = (info, false);
        session.Refresh();
        cut.WaitForAssertion(() => cut.Find("[data-gen='prompt']").TextContent.Should().Contain("neon alley at night"));
        cut.FindAll(".gen-note").Should().BeEmpty();
    }

    /// <summary>
    /// The session publishes the blur first and the new file after it. This item does both in the middle of a render: at the first
    /// question after the one named.
    /// </summary>
    private sealed class SavedOverWhileDrawn(string after) : IViewerItem, IBlurredItem
    {
        private bool _isAsked, _isNew;

        public string Key => "a.png";
        public string Title => Key;
        public double AspectRatio => 1;
        public ViewerPicture Picture => Ask(nameof(Picture), () => new ViewerPicture(_isNew ? "/media/new" : "/media/old", null));
        public bool IsBlurred => Ask(nameof(IsBlurred), () => _isNew);

        private T Ask<T>(string what, Func<T> answer)
        {
            if (_isAsked) _isNew = true;
            var said = answer();
            _isAsked |= what == after;
            return said;
        }
    }

    // Review round 2 of #89: with the blur read first, one render could draw the new picture without it.
    [Theory]
    [InlineData(nameof(IViewerItem.Picture))]
    [InlineData(nameof(IBlurredItem.IsBlurred))]
    public void A_picture_saved_over_in_the_middle_of_a_render_is_never_drawn_without_its_blur(string after)
    {
        var cut = RenderViewer(Session([new SavedOverWhileDrawn(after)]));

        var isNew = PicStyle(cut).Contains("/media/new", StringComparison.Ordinal);
        (isNew && !cut.Find(".viewer-pic").ClassList.Contains("viewer-blur")).Should().BeFalse();
    }

    // ---------- a picture that cannot be loaded (review round 2 of #89) ----------

    private const string NotShown = "This picture cannot be shown right now: its file has changed or is gone.";

    private sealed class Addressed(string key, string? url, bool isVideo = false, bool isBlurred = false) : IViewerItem, IBlurredItem
    {
        public string Key { get; } = key;
        public string Title => Key;
        public double AspectRatio => 1;
        public string? Url { get; set; } = url;
        public ViewerPicture Picture => new(Url, 40, isVideo);
        public bool IsBlurred { get; set; } = isBlurred;
    }

    private static void FailToLoad(IRenderedComponent<ImageViewer> cut) => cut.Find("img.viewer-probe").TriggerEvent("onerror", new Microsoft.AspNetCore.Components.Web.ErrorEventArgs());

    [Fact]
    public void A_picture_that_cannot_be_loaded_says_so_until_another_address_or_picture_comes()
    {
        Addressed a = new("a.png", "/media/a1"), b = new("b.png", "/media/b");
        var session = Session([a, b]);
        var cut = RenderViewer(session);
        var probe = cut.Find("img.viewer-probe");
        (probe.GetAttribute("src"), probe.HasAttribute("hidden"), probe.GetAttribute("alt")).Should().Be(("/media/a1", true, ""));
        cut.FindAll(".viewer-empty").Should().BeEmpty("it may still load");

        FailToLoad(cut);
        cut.Find(".viewer-stage .viewer-empty").TextContent.Should().Be(NotShown);
        session.Refresh();
        cut.Find(".viewer-empty").TextContent.Should().Be(NotShown, "it is the same address still");

        // The next look at the folder.
        a.Url = "/media/a2";
        session.Refresh();
        cut.WaitForAssertion(() => cut.FindAll(".viewer-empty").Should().BeEmpty());
        PicStyle(cut).Should().Contain("/media/a2");
        cut.Find("img.viewer-probe").GetAttribute("src").Should().Be("/media/a2");

        FailToLoad(cut);
        Key(cut, "ArrowRight");
        cut.WaitForAssertion(() => cut.FindAll(".viewer-empty").Should().BeEmpty());
        PicStyle(cut).Should().Contain("/media/b");
        Key(cut, "ArrowLeft");
        cut.WaitForAssertion(() => PicStyle(cut).Should().Contain("/media/a2"));
        cut.FindAll(".viewer-empty").Should().BeEmpty("it is loaded once more, and says so again if it must");
    }

    [Fact]
    public void A_blurred_picture_that_cannot_be_loaded_says_so_under_the_reason_for_the_blur()
    {
        var item = new Addressed("a.png", "/media/a", isBlurred: true);
        var cut = RenderViewer(Session([item]));

        FailToLoad(cut);

        cut.FindAll(".viewer-why p").Select(p => p.TextContent).Should().Equal("Blurred in SFW mode: nobody has checked this picture for NSFW yet.", NotShown);
        cut.FindAll(".viewer-show").Should().HaveCount(1);
        cut.FindAll(".viewer-empty").Should().BeEmpty();
        cut.Find(".viewer-pic").ClassList.Should().Contain("viewer-blur");
    }

    [Theory]
    [InlineData("/media/clip.mp4", true)]
    [InlineData(null, true)]
    [InlineData(null, false)]
    public void Only_a_picture_with_an_address_is_asked_for(string? url, bool isVideo) =>
        RenderViewer(Session([new Addressed("a", url, isVideo)])).FindAll("img").Should().BeEmpty();

    [Fact]
    public void An_item_that_cannot_be_blurred_is_drawn_as_before()
    {
        var cut = RenderViewer(Session([new GalleryLike("g.png")]));

        cut.Find(".viewer-pic").ClassName.Should().Be("viewer-pic");
        cut.FindAll(".viewer-cover, .viewer-show, .viewer-blur").Should().BeEmpty();
        cut.FindAll("[data-gen='prompt']").Should().HaveCount(1);
    }

    [Fact]
    public void The_viewer_takes_the_keyboard_focus_when_its_button_goes()
    {
        var cut = RenderViewer(Session([new Blurrable("a.png")]));
        var before = JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Count;

        cut.Find(".viewer-show").Click();

        cut.WaitForAssertion(() => JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Count.Should().Be(before + 1));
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

    // #80, review round 1: the viewer takes the focus first, and may show another picture by then.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Send_to_asks_about_the_picture_it_was_clicked_on_or_not_at_all(bool moves)
    {
        var items = Datasets(3);
        var session = Session(items, current: 1);
        List<IViewerItem> sent = [];
        session.SendRequested += (_, i) => sent.Add(i);
        var cut = RenderViewer(session);
        var focus = JSInterop.SetupVoid("Blazor._internal.domWrapper.focus", _ => true);
        cut.Find("button.dest-btn").Click();
        cut.FindAll(".dest-item").Single(i => i.TextContent.Trim() == "Image Editor").Click();
        sent.Should().BeEmpty("the viewer waits for the focus");

        if (moves) await cut.InvokeAsync(session.Next);
        focus.SetVoidResult();

        if (moves) await Task.Delay(200);
        else await Wait.Until(() => sent.Count > 0, "the request");
        sent.Should().Equal(moves ? [] : [items[1]]);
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

    // ---------- how the picture was made (#78) ----------

    private static readonly GenerationInfo Nothing = new("", null, null, [], null, null, null);

    private IRenderedComponent<ImageViewer> RenderInfo(GenerationInfo? info) => RenderViewer(Session([new GalleryLike("g") { Info = info }]));

    /// <summary>The rows as they stand: "label: value".</summary>
    private static IEnumerable<string> Rows(IRenderedComponent<ImageViewer> cut) =>
        cut.FindAll("[data-gen]").Select(r => $"{r.QuerySelector("h6")!.TextContent}: {r.QuerySelector(".gen-value")!.TextContent.Trim()}");

    [Fact]
    public void Every_value_has_its_row_in_this_order()
    {
        using var _ = new GermanNumbers();

        var cut = RenderInfo(new("a fox", "blurry", "sdxl.safetensors", [new("ink", "0.80")], 832350830334358, 1328, 885,
            "euler", "karras", 1025, 6.5, 3.5, 0.55));

        Rows(cut).Should().Equal(
            "Prompt: a fox", "Negative prompt: blurry", "Model: sdxl.safetensors", "LoRAs: ink (0.80)", "Sampler: euler", "Scheduler: karras",
            "Steps: 1025", "Seed: 832350830334358", "CFG: 6.5", "Flux guidance: 3.5", "Denoise: 0.55", "Size: 1328 × 885");
        cut.FindAll(".gen-note").Should().BeEmpty();
    }

    /// <summary>This PC's numbers are German: "6,5".</summary>
    private sealed class GermanNumbers : IDisposable
    {
        private readonly System.Globalization.CultureInfo _before = System.Globalization.CultureInfo.CurrentCulture;

        public GermanNumbers() => System.Globalization.CultureInfo.CurrentCulture = new("de-DE");

        public void Dispose() => System.Globalization.CultureInfo.CurrentCulture = _before;
    }

    public static TheoryData<GenerationInfo, string> OneValue => new()
    {
        { Nothing with { Prompt = "a fox" }, "Prompt: a fox" },
        { Nothing with { NegativePrompt = "blurry" }, "Negative prompt: blurry" },
        { Nothing with { Model = "m" }, "Model: m" },
        { Nothing with { Loras = [new("ink", null)] }, "LoRAs: ink" },
        { Nothing with { Sampler = "euler" }, "Sampler: euler" },
        { Nothing with { Scheduler = "karras" }, "Scheduler: karras" },
        { Nothing with { Steps = 0 }, "Steps: 0" },
        { Nothing with { Seed = 0 }, "Seed: 0" },
        { Nothing with { Cfg = 7 }, "CFG: 7" },
        { Nothing with { Guidance = 2 }, "Flux guidance: 2" },
        { Nothing with { Denoise = 0.4 }, "Denoise: 0.4" },
        { Nothing with { Width = 4, Height = 3 }, "Size: 4 × 3" },
    };

    // Never guess: what was not read has no row, and no "unknown" either.
    [Theory]
    [MemberData(nameof(OneValue), DisableDiscoveryEnumeration = true)]
    public void A_value_that_was_not_read_has_no_row(GenerationInfo info, string row) => Rows(RenderInfo(info)).Should().Equal(row);

    [Fact]
    public void Blank_is_nothing_and_a_full_denoise_is_not_worth_a_row()
    {
        Rows(RenderInfo(new("  ", "\n", " ", [], 7, 1328, null, "", " ", Denoise: 1))).Should().Equal("Seed: 7");
    }

    [Theory]
    [InlineData(1.25, "1.25")]
    [InlineData(7.0, "7")]
    [InlineData(3.5, "3.5")]
    [InlineData(0.996, "0.996")]
    public void Decimals_are_shown_as_exactly_as_they_were_set(double value, string text)
    {
        var cut = RenderInfo(Nothing with { Cfg = value, Guidance = value, Denoise = value });

        Rows(cut).Should().Equal(value < 1 ? [$"CFG: {text}", $"Flux guidance: {text}", $"Denoise: {text}"] : [$"CFG: {text}", $"Flux guidance: {text}"]);
    }

    // A file may say "NaN", and JSON may hold 1e999.
    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void What_is_no_number_has_no_row(double value)
    {
        var info = Nothing with { Cfg = value, Guidance = value, Denoise = value };

        info.IsEmpty.Should().BeTrue();
        Rows(RenderInfo(info with { Seed = 7 })).Should().Equal("Seed: 7");
    }

    [Fact]
    public void Each_lora_has_its_line_with_every_weight_that_was_read()
    {
        var cut = RenderInfo(Nothing with { Loras = [new("ink", "0.80"), new("wan", "0.80, 0.50"), new("plain", null)] });

        cut.FindAll(".gen-lora").Select(l => l.TextContent).Should().Equal("ink (0.80)", "wan (0.80, 0.50)", "plain");
    }

    [Fact]
    public void A_note_stands_in_place_of_the_rows()
    {
        var cut = RenderInfo(new("a fox", null, null, [], 7, 4, 3, Note: "No generation data in this file"));

        cut.Find(".gen-note").TextContent.Should().Be("No generation data in this file");
        cut.FindAll("[data-gen], .copy").Should().BeEmpty();
    }

    [Fact]
    public void Until_it_was_read_there_is_no_panel()
    {
        var item = new GalleryLike("g") { Info = null };
        var session = Session([item]);
        var cut = RenderViewer(session);
        cut.FindAll(".viewer-generation, .viewer-details").Should().BeEmpty("without a panel there is nothing to hide");

        item.Info = Nothing;
        session.Refresh();
        cut.WaitForState(() => cut.RenderCount > 1);
        cut.FindAll(".viewer-generation, .viewer-details").Should().BeEmpty("an empty box says nothing");

        item.Info = Nothing with { Prompt = "a fox" };
        session.Refresh();
        cut.WaitForAssertion(() => cut.FindAll(".viewer-generation, .viewer-details").Should().HaveCount(2));
    }

    [Theory]
    [InlineData("prompt", "neon alley at night")]
    [InlineData("negative", "blurry")]
    [InlineData("seed", "48213")]
    public void Copy_puts_the_text_on_the_clipboard_and_says_so_for_a_moment(string row, string text)
    {
        var cut = RenderViewer(Session([new GalleryLike("g")]));
        AngleSharp.Dom.IElement Button() => cut.Find($"[data-gen='{row}'] button.copy");
        cut.FindAll("button.copy").Select(b => b.TextContent).Should().Equal("Copy", "Copy", "Copy");

        Button().Click();

        _clipboard.Copied.Should().Equal(text);
        Button().TextContent.Should().Be("Copied");
        cut.FindAll("button.copy").Count(b => b.TextContent == "Copied").Should().Be(1);

        // Clicked again it stands for the whole time once more.
        _clock.Advance(TimeSpan.FromSeconds(1));
        Button().Click();
        _clock.Advance(TimeSpan.FromSeconds(1));
        Button().TextContent.Should().Be("Copied");
        _clock.Advance(TimeSpan.FromSeconds(0.5));
        cut.WaitForAssertion(() => Button().TextContent.Should().Be("Copy"));
    }

    [Fact]
    public void Copied_is_said_of_the_text_that_was_copied_not_of_the_next_pictures()
    {
        var cut = RenderViewer(Session([new GalleryLike("g"), new GalleryLike("h") { Info = Nothing with { Prompt = "another" } }]));
        cut.Find("[data-gen='prompt'] button.copy").Click();

        Key(cut, "ArrowRight");

        cut.Find("[data-gen='prompt'] .gen-value").TextContent.Should().Be("another");
        cut.Find("[data-gen='prompt'] button.copy").TextContent.Should().Be("Copy");
    }

    // Review round 1: nobody caught it, and the whole window stopped.
    [Fact]
    public void A_clipboard_that_fails_is_said_on_the_button()
    {
        _clipboard.Error = new InvalidOperationException("Cannot access socket bridge.");
        var cut = RenderViewer(Session([new GalleryLike("g")]));
        AngleSharp.Dom.IElement Button() => cut.Find("[data-gen='prompt'] button.copy");

        Button().Click();
        Button().TextContent.Should().Be("Not copied");
        _clock.Advance(TimeSpan.FromSeconds(1.5));
        cut.WaitForAssertion(() => Button().TextContent.Should().Be("Copy"));

        _clipboard.Error = null;
        Button().Click();
        Button().TextContent.Should().Be("Copied");
    }

    /// <summary>A clock whose timers ring also after they were disposed: that ring was on its way.</summary>
    private sealed class LateClock : TimeProvider
    {
        private readonly List<Action> _rings = [];

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _rings.Add(() => callback(state));
            return new Timer();
        }

        public void Ring(int timer) => _rings[timer]();

        private sealed class Timer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task The_end_of_an_earlier_Copied_does_not_end_the_next_one()
    {
        var clock = new LateClock();
        Services.AddSingleton<TimeProvider>(clock);
        var cut = RenderViewer(Session([new GalleryLike("g"), new GalleryLike("h") { Info = Nothing with { Prompt = "another" } }]));
        string Said() => cut.Find("[data-gen='prompt'] button.copy").TextContent;
        cut.Find("[data-gen='prompt'] button.copy").Click();
        cut.Find("[data-gen='prompt'] button.copy").Click();

        await cut.InvokeAsync(() => clock.Ring(0));
        Said().Should().Be("Copied", "the second click has its own time");

        Key(cut, "ArrowRight");
        cut.Find("[data-gen='prompt'] button.copy").Click();
        await cut.InvokeAsync(() => clock.Ring(1));
        Said().Should().Be("Copied", "that was the picture before");
        await cut.InvokeAsync(() => clock.Ring(2));
        Said().Should().Be("Copy");
    }

    [Fact]
    public void The_button_takes_its_timer_with_it()
    {
        var item = new GalleryLike("g");
        var session = Session([item]);
        var cut = RenderViewer(session);
        cut.Find("[data-gen='prompt'] button.copy").Click();
        _clock.Timers.Should().Be(1);

        item.Info = Nothing with { Seed = 7 };
        session.Refresh();

        cut.WaitForAssertion(() => cut.FindAll("[data-gen='prompt']").Should().BeEmpty());
        _clock.Timers.Should().Be(0);
    }

    // ---------- the side panels out of the way (#78) ----------

    private static bool IsSideHidden(IRenderedComponent<ImageViewer> cut) => cut.Find(".viewer").ClassList.Contains("side-hidden");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void M_and_the_button_hide_and_show_the_side_for_every_picture(bool undocked)
    {
        var cut = RenderViewer(Session([new GalleryLike("g"), new DatasetLike("d")]), undocked);
        (IsSideHidden(cut), cut.Find(".viewer-details").TextContent).Should().Be((false, "Hide details"));
        cut.Find(".viewer-details").GetAttribute("title").Should().Contain("(M)");

        Key(cut, "m");
        (IsSideHidden(cut), cut.Find(".viewer-details").TextContent).Should().Be((true, "Show details"));
        Key(cut, "ArrowRight");
        IsSideHidden(cut).Should().BeTrue("it is the viewer's, not the picture's");

        cut.Find(".viewer-details").Click();
        (IsSideHidden(cut), cut.Find(".viewer-details").TextContent).Should().Be((false, "Hide details"));
        cut.Find(".viewer-details").Click();
        Key(cut, "M");
        IsSideHidden(cut).Should().BeFalse();
    }

    // Review round 1: undocking showed the side again.
    [Fact]
    public void The_window_the_viewer_goes_to_hides_the_side_too()
    {
        var session = Session([new GalleryLike("g")]);
        var docked = RenderViewer(session);
        Key(docked, "m");

        var undocked = RenderViewer(session, undocked: true);
        (IsSideHidden(undocked), undocked.Find(".viewer-details").TextContent).Should().Be((true, "Show details"));

        undocked.Find(".viewer-details").Click();
        docked.WaitForAssertion(() => IsSideHidden(docked).Should().BeFalse());
        IsSideHidden(RenderViewer(Session([new GalleryLike("h")]))).Should().BeFalse("nothing of it is kept for the next viewer");
    }

    // A button in the side that had the keyboard focus goes out of sight with it.
    [Fact]
    public void M_keeps_the_keyboard_focus_in_the_viewer()
    {
        var cut = RenderViewer(Session([new GalleryLike("g")]));
        int Focused() => JSInterop.Invocations.Count(i => i.Identifier.Contains("focus", StringComparison.OrdinalIgnoreCase));
        var before = Focused();

        cut.Find("[data-gen='prompt'] button.copy").KeyDown(new KeyboardEventArgs { Key = "m" });

        IsSideHidden(cut).Should().BeTrue();
        Focused().Should().Be(before + 1);
    }

    [Fact]
    public void M_typed_in_the_caption_held_or_with_another_key_hides_nothing()
    {
        var cut = RenderViewer(Session(Datasets(1)));

        // The box stops its keys: nobody hears them.
        var typed = () => cut.Find(".viewer-caption").KeyDown(new KeyboardEventArgs { Key = "m" });
        typed.Should().Throw<MissingEventHandlerException>();
        IsSideHidden(cut).Should().BeFalse("it is a letter of the caption");

        foreach (var keys in new KeyboardEventArgs[] { new() { CtrlKey = true }, new() { AltKey = true }, new() { MetaKey = true }, new() { Repeat = true } })
        {
            keys.Key = "m";
            cut.Find(".viewer").KeyDown(keys);
        }

        IsSideHidden(cut).Should().BeFalse();
    }

    [Fact]
    public void Without_a_side_panel_there_is_no_button_and_M_does_nothing()
    {
        var cut = RenderViewer(Session([new Asked()]));

        cut.FindAll(".viewer-details").Should().BeEmpty();
        Key(cut, "m");
        IsSideHidden(cut).Should().BeFalse();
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
