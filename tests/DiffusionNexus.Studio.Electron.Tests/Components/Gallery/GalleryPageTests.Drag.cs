using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Electron.Components.Grid;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Gallery;

/// <summary>Dragging files out of the grid (#81), up to the call that asks for the drag. <b>No test starts one.</b></summary>
public partial class GalleryPageTests
{
    private readonly DiffusionNexus.Studio.Tests.Support.TestLog _pageLog = new();

    private static AngleSharp.Dom.IElement Tile(IRenderedComponent<IComponent> cut, string title) =>
        cut.FindAll(".sgrid-tile").Single(t => t.GetAttribute("aria-label") == title);

    /// <summary>Drags the tile, and waits until Electron would have been asked.</summary>
    private async Task Drag(IRenderedComponent<IComponent> cut, string title)
    {
        var before = _drag.Started.Count;
        await cut.InvokeAsync(() => Tile(cut, title).DragStart());
        await Wait.Until(() => _drag.Started.Count > before, "the drag");
    }

    /// <summary>The page has given the drag up. Until then it takes no other one.</summary>
    private async Task GivenUp(IRenderedComponent<IComponent> cut)
    {
        await Wait.Until(() => _pageLog.Messages.Any(m => m.StartsWith("Files were not dragged out", StringComparison.Ordinal)), "the end of the drag");
        await cut.InvokeAsync(() => { });
    }

    private IEnumerable<string> Dragged => _drag.Started[^1].Paths.Select(p => Path.GetFileName(p));

    /// <summary>The sign that stands for a file whose picture is not shown.</summary>
    private Task<byte[]> Sign(string title, int files) =>
        new DragPicture(_ => throw new InvalidOperationException("nobody asks for it"), _clock).MakeAsync(Item(title).File.Media, isBlurred: true, files);

    /// <summary>The fixture's pictures are teal, and nothing else in a drag picture is.</summary>
    private static bool ShowsTheFixturesPicture(byte[] png)
    {
        using var bitmap = SKBitmap.Decode(png);
        return bitmap.Pixels.Count(p => p.Red < 20 && Math.Abs(p.Green - 128) < 12 && Math.Abs(p.Blue - 128) < 12) > 1000;
    }

    [Fact]
    public async Task ADragOnASelectedTile_TakesTheSelection_WithThatFileFirst()
    {
        var cut = RenderEight();
        SelectOnly(cut, "today.png", "old.png", "clip.mp4", "first.png");
        var inOrder = Selected.ToList();
        inOrder[0].Should().NotBe("old.png");

        await Drag(cut, "old.png");

        Dragged.Should().Equal(["old.png", .. inOrder.Where(n => n != "old.png")]);
        _drag.Started.Should().ContainSingle().Which.Paths.Should().OnlyContain(p => Path.IsPathFullyQualified(p) && File.Exists(p));
        Selected.Should().Equal(inOrder);
    }

    [Fact]
    public async Task ADragOnATileThatIsNotSelected_TakesThatFileAlone_AndTheSelectionStays()
    {
        var cut = RenderEight();
        SelectOnly(cut, "today.png", "clip.mp4");

        await Drag(cut, "old.png");

        Dragged.Should().Equal("old.png");
        Selected.Should().BeEquivalentTo("today.png", "clip.mp4");
        ShowsTheFixturesPicture(_drag.Started[0].Picture).Should().BeTrue();
    }

    [Fact]
    public async Task AFileSfwModeHides_IsNeverHandedOver()
    {
        FiveFiles();
        var cut = RenderWithTiles(5);
        SelectOnly(cut, "explicit.png", "sensitive.png", "new.png");

        await Switch(cut, ContentMode.Sfw);
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(3));
        await Drag(cut, "sensitive.png");

        Dragged.Should().Equal("sensitive.png", "new.png");
    }

    // The mode is another one, and the grid has not been given the new list yet: the selection still holds the file, and its tile is still there.
    [Fact]
    public async Task AFileSfwModeHidesSinceAMoment_IsNotHandedOverEither()
    {
        FiveFiles();
        SelectableGrid<GalleryItem>? grid = null;
        var (wasSelected, drags) = (false, Task.CompletedTask);
        _mode.Changed += () =>
        {
            // Before the page hears of it.
            wasSelected = Session.Selection.IsSelected(Item("explicit.png"));
            drags = Drags();
        };
        async Task Drags()
        {
            var shown = Item("sensitive.png");
            await grid!.OnDragOut.InvokeAsync(Item("explicit.png"));
            await grid.OnDragOut.InvokeAsync(shown);
        }

        var cut = RenderWithTiles(5);
        grid = cut.FindComponent<SelectableGrid<GalleryItem>>().Instance;
        SelectOnly(cut, "explicit.png", "sensitive.png");

        await Switch(cut, ContentMode.Sfw);
        await drags;

        wasSelected.Should().BeTrue();
        _drag.Started.Should().ContainSingle();
        Dragged.Should().Equal("sensitive.png");
    }

    [Fact]
    public async Task AFileAFilterHides_IsNeverHandedOver()
    {
        var cut = RenderEight();
        var grid = cut.FindComponent<SelectableGrid<GalleryItem>>().Instance;
        SelectOnly(cut, "today.png", "clip.mp4");
        var video = Item("clip.mp4");

        await cut.InvokeAsync(() => Session.ChooseAsync(Session.Choices with { Kinds = Core.Gallery.GalleryKinds.Pictures }));
        Eventually(cut, () => Names(cut).Should().NotContain("clip.mp4"));
        await cut.InvokeAsync(() => grid.OnDragOut.InvokeAsync(video));
        _drag.Started.Should().BeEmpty();
        await Drag(cut, "today.png");

        Dragged.Should().Equal("today.png");
    }

    [Fact]
    public async Task AFileThatIsNotListedAnyMore_IsNotHandedOver()
    {
        var cut = RenderEight();
        var grid = cut.FindComponent<SelectableGrid<GalleryItem>>().Instance;
        var gone = Item("old.png");
        File.Delete(gone.Key);
        await Refreshed(cut);
        Eventually(cut, () => Names(cut).Should().NotContain("old.png"));

        await cut.InvokeAsync(() => grid.OnDragOut.InvokeAsync(gone));

        _drag.Started.Should().BeEmpty();
    }

    // It is shown and it is the user's file: only its picture must not appear.
    [Fact]
    public async Task ABlurredFile_IsHandedOver_WithThePlainSign()
    {
        var cut = RenderFiveInSfwMode();
        BlurredTiles(cut).Should().Contain("new.png");

        await Drag(cut, "new.png");
        Dragged.Should().Equal("new.png");
        _drag.Started[0].Picture.Should().Equal(await Sign("new.png", 1));

        SelectOnly(cut, "new.png", "sensitive.png");
        await Drag(cut, "new.png");
        Dragged.Should().Equal("new.png", "sensitive.png");
        _drag.Started[1].Picture.Should().Equal(await Sign("new.png", 2));

        // Once he chose to see it, its picture is there, and so is that of a file somebody has checked.
        ClickShow(cut, "new.png");
        Eventually(cut, () => BlurredTiles(cut).Should().NotContain("new.png"));
        await Drag(cut, "new.png");
        ShowsTheFixturesPicture(_drag.Started[2].Picture).Should().BeTrue();
        await Drag(cut, "sensitive.png");
        ShowsTheFixturesPicture(_drag.Started[3].Picture).Should().BeTrue();
    }

    [Fact]
    public async Task ADrag_ChangesNothing_AndSaysNothing()
    {
        var cut = RenderEight();
        await cut.InvokeAsync(() => Session.FavoriteAsync([Item("old.png")], true));
        Eventually(cut, () => Starred(cut).Should().Equal("old.png"));
        SelectOnly(cut, "today.png", "old.png");
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());
        var grid = cut.FindComponent<SelectableGrid<GalleryItem>>();
        var (markup, renders, shown, looks) = (cut.Markup, grid.RenderCount, Session.View!.Shown, _settings.LoadCalls);
        _drag.Answer = FileDragResult.NotPossible;

        await Drag(cut, "old.png");
        await Drag(cut, "first.png");
        await cut.InvokeAsync(() => { });

        cut.Markup.Should().Be(markup);
        (grid.RenderCount, _settings.LoadCalls).Should().Be((renders, looks));
        Session.View!.Shown.Should().BeSameAs(shown);
        shown.Should().OnlyContain(i => File.Exists(i.Key));
        Selected.Should().BeEquivalentTo("today.png", "old.png");
        Docked.Session.Should().BeNull();
    }

    // Review round 1: "Select all" and a drag in a big gallery did nothing and said nothing.
    [Fact]
    public async Task ADragOfTooManyFiles_SaysSo_UntilTheSelectionChanges()
    {
        var cut = RenderEight();
        PressKey(cut, "a", ctrl: true);
        _drag.Answer = FileDragResult.TooMany;

        await Drag(cut, "old.png");

        Eventually(cut, () => Note(cut, ".ga-too-many").Should().Be("Too many files for one drag. Select fewer: 5,000 at most, fewer when their paths are long."));
        cut.Find(".ga-notes .ga-too-many").GetAttribute("role").Should().Be("status");
        Selected.Should().HaveCount(8);
        await Refreshed(cut);
        await cut.InvokeAsync(() => { });
        cut.FindAll(".ga-too-many").Should().ContainSingle("a look that finds nothing new leaves it");

        Do(cut, () => cut.Find(".sgrid").MouseDown());
        SelectTile(cut, 0, 1);
        Eventually(cut, () => cut.FindAll(".ga-too-many").Should().BeEmpty());
    }

    [Fact]
    public async Task TheNoteAboutTooMany_GoesWithADragThatStarts_AndWithAnotherList()
    {
        var cut = RenderEight();
        SelectOnly(cut, "today.png", "clip.mp4");
        _drag.Answer = FileDragResult.TooMany;
        await Drag(cut, "today.png");
        Eventually(cut, () => cut.FindAll(".ga-too-many").Should().ContainSingle());

        _drag.Answer = FileDragResult.Started;
        await Drag(cut, "old.png");
        Eventually(cut, () => cut.FindAll(".ga-too-many").Should().BeEmpty());

        _drag.Answer = FileDragResult.TooMany;
        await Drag(cut, "today.png");
        Eventually(cut, () => cut.FindAll(".ga-too-many").Should().ContainSingle());
        _fixture.Created(_fixture.Picture("newest.png"), "2026-12-22 11:00");
        await Refreshed(cut);
        Eventually(cut, () => Names(cut).Should().Contain("newest.png"));
        cut.FindAll(".ga-too-many").Should().BeEmpty();
    }

    // The button is let go of over the tile: the browser sends a click for it.
    [Fact]
    public async Task TheClickAtTheEndOfADrag_SelectsNothing_AndTheNextOneDoes()
    {
        var cut = RenderEight();
        SelectOnly(cut, "today.png", "clip.mp4");

        Do(cut, () => cut.Find(".sgrid").MouseDown());
        await Drag(cut, "today.png");
        Do(cut, () => Tile(cut, "today.png").Click());
        Selected.Should().BeEquivalentTo("today.png", "clip.mp4");

        Do(cut, () => cut.Find(".sgrid").MouseDown());
        Do(cut, () => Tile(cut, "today.png").Click());
        Selected.Should().Equal("today.png");
    }

    [Fact]
    public async Task ASecondDrag_WhileOneIsOnItsWay_IsIgnored()
    {
        var preview = _dragPreview = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cut = RenderEight();
        await cut.InvokeAsync(() => Tile(cut, "today.png").DragStart());

        await cut.InvokeAsync(() => Tile(cut, "old.png").DragStart());
        _drag.Started.Should().BeEmpty("the picture is being made");
        preview.SetResult(null);
        await Wait.Until(() => _drag.Started.Count > 0, "the drag");
        await Task.Delay(50);

        _drag.Started.Should().ContainSingle();
        Dragged.Should().Equal("today.png");
        await Drag(cut, "old.png");
        Dragged.Should().Equal("old.png");
    }

    // The picture may take 150 ms. Ctrl+Shift+N in that time hides the file, or blurs what the picture shows.
    [Theory]
    [InlineData("explicit.png")]
    [InlineData("new.png")]
    public async Task ASwitchToSfwMode_WhileThePictureIsMade_StopsTheDrag(string title)
    {
        var preview = _dragPreview = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        FiveFiles();
        var cut = RenderWithTiles(5);
        Eventually(cut, () => Session.View!.Knowledge.IsKnown.Should().BeTrue());
        await cut.InvokeAsync(() => Tile(cut, title).DragStart());

        await Switch(cut, ContentMode.Sfw);
        Eventually(cut, () => cut.FindAll(".sgrid-tile").Should().HaveCount(3));
        preview.SetResult(await Services.GetRequiredService<DatasetPreviews>().GetAsync(Item("sensitive.png").File.Media));
        await GivenUp(cut);

        _drag.Started.Should().BeEmpty();
        await Drag(cut, "sensitive.png");
    }

    // Review round 1: another window switched the mode, and this one has not heard of it yet. The blur is only brought up to date by whoever asks
    // for the view, and the page read it before: the sharp picture was beside the mouse in SFW mode.
    [Fact]
    public async Task ASwitchThisWindowHasNotHeardOf_StopsTheDragOfAFileNobodyHasChecked()
    {
        var preview = _dragPreview = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        FiveFiles();
        var cut = RenderWithTiles(5);
        Eventually(cut, () => Session.View!.Knowledge.IsKnown.Should().BeTrue());
        var (item, sharp) = (Item("new.png"), await Services.GetRequiredService<DatasetPreviews>().GetAsync(Item("new.png").File.Media));
        await cut.InvokeAsync(() => Tile(cut, "new.png").DragStart());

        // Without the event.
        _mode.Mode = ContentMode.Sfw;
        item.IsBlurred.Should().BeFalse("nobody has asked for the view since");
        preview.SetResult(sharp);
        await GivenUp(cut);

        _drag.Started.Should().BeEmpty();
        item.IsBlurred.Should().BeTrue();
    }

    [Theory]
    [InlineData(".ga-star")]
    [InlineData(".ga-show")]
    [InlineData(".sgrid-check")]
    public async Task ADragThatStartsOnATool_StartsNothing(string tool)
    {
        var cut = RenderFiveInSfwMode();
        var element = Tile(cut, "new.png").QuerySelector(tool)!;

        // The browser asks the next draggable element around the mouse, and that one lets nothing through.
        element.Closest("[draggable=true]")!.ClassList.Should().NotContain("sgrid-tile");
        await cut.InvokeAsync(() => element.Invoking(e => e.DragStart()).Should().Throw<MissingEventHandlerException>("nobody hears of it"));

        await Task.Delay(50);
        _drag.Started.Should().BeEmpty();
        Session.Selection.Count.Should().Be(0);
    }

    [Theory]
    [InlineData("Grid")]
    [InlineData("Showcase")]
    public async Task EveryTileOfBothLayouts_CanBeDragged(string layout)
    {
        var cut = RenderEight();
        ChooseLayout(cut, layout);

        cut.FindAll(".sgrid-tile").Should().HaveCount(8).And.OnlyContain(t => t.GetAttribute("draggable") == "true");
        await Drag(cut, "old.png");

        Dragged.Should().Equal("old.png");
        cut.FindAll(".sgrid img").Should().OnlyContain(i => i.GetAttribute("draggable") == "false", "the browser would take the small preview along");
        cut.FindAll("[draggable=true]").Should().OnlyContain(e => e.Closest(".sgrid-tile") != null);
    }
}
