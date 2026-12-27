using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Components.Viewer;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Gallery;

/// <summary>"Add to dataset…" on the page and in the viewer (#80). The dialog has tests of its own.</summary>
public partial class GalleryPageTests
{
    /// <summary>Studio's dataset folder with one dataset, "Robot": V1, safe, with old.png in it, and V2, NSFW and empty.</summary>
    private void ADataset()
    {
        var root = _fixture.PathOf("sets");
        Directory.CreateDirectory(Path.Combine(root, "Robot", "V2"));
        Directory.CreateDirectory(Path.Combine(root, "Robot", "V1"));
        Directory.CreateDirectory(Path.Combine(root, "Robot", ".dataset"));
        File.WriteAllBytes(Path.Combine(root, "Robot", "V1", "old.png"), DatasetFixture.Encode(2, 2, SkiaSharp.SKColors.Red, SkiaSharp.SKEncodedImageFormat.Png));
        File.WriteAllText(Path.Combine(root, "Robot", ".dataset", "config.json"), """{ "VersionNsfwFlags": { "2": true } }""");
        _settings.Settings = _settings.Settings with { Imported = _settings.Settings.Imported with { DatasetStoragePath = root } };
    }

    private IEnumerable<string?> InVersion(int number) =>
        Directory.EnumerateFiles(_fixture.PathOf("sets", "Robot", $"V{number}")).Select(p => Path.GetFileName(p)).Where(n => n![0] != '.');

    private bool IsNsfw(int number) => new DatasetReader().Read(_fixture.PathOf("sets"), "Robot")!.Versions.Single(v => v.Number == number).IsNsfw;

    private void Ask(IRenderedComponent<IComponent> cut)
    {
        Press(cut, ".ga-add");
        WhereIsAsked(cut);
    }

    private static void WhereIsAsked(IRenderedComponent<IComponent> cut) => Eventually(cut, () => cut.FindAll(".ad-dataset").Should().HaveCount(1));

    private void AddTo(IRenderedComponent<IComponent> cut, int version, bool move = false)
    {
        Do(cut, () => cut.Find(".ad-version").Change($"{version}"));
        if (move) Do(cut, () => cut.Find("input[value=move]").Change("move"));
        Do(cut, () => cut.Find(".dlg-go").Click());
    }

    private static string? Added(IRenderedComponent<IComponent> cut) => cut.FindAll(".ga-added").SingleOrDefault()?.FirstChild!.TextContent.Trim();

    [Fact]
    public void AddToDataset_IsOffWithoutASelection_AndCancelTouchesNothing()
    {
        ADataset();
        var cut = RenderEight();
        cut.Find(".ga-add").HasAttribute("disabled").Should().BeTrue();
        cut.Find(".ga-add").TextContent.Should().Be("Add to dataset…");

        SelectOnly(cut, "today.png", "clip.mp4");
        Ask(cut);
        cut.Find(".dlg-sum").TextContent.Should().Be("1 picture and 1 video");
        Press(cut, ".dlg-cancel");

        cut.FindAll(".dlg, .ga-added").Should().BeEmpty();
        Selected.Should().BeEquivalentTo("today.png", "clip.mp4");
        InVersion(1).Should().Equal("old.png");
    }

    [Fact]
    public void ACopy_LeavesTheGalleryAsItWas_AndTheNoteOpensTheVersion()
    {
        ADataset();
        var cut = RenderEight();
        SelectOnly(cut, "today.png", "first.png", "clip.mp4");
        var shown = Session.View!.Shown;
        Ask(cut);
        AddTo(cut, 1);

        Eventually(cut, () => Added(cut).Should().Be("3 added"));
        cut.FindAll(".dlg, .ga-add-problem").Should().BeEmpty();
        InVersion(1).Should().BeEquivalentTo("today.png", "first.png", "clip.mp4", "old.png");
        IsNsfw(1).Should().BeFalse();
        Session.View.Shown.Should().BeSameAs(shown);
        Selected.Should().HaveCount(3);
        _bin.Asked.Should().BeEmpty();
        var button = cut.Find(".ga-added button");
        (button.GetAttribute("type"), button.TextContent).Should().Be(("button", "Open dataset"));
        Press(cut, ".ga-open-dataset");
        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("/datasets/Robot?v=1&step=images");
    }

    // A name that is taken: the datasets' own question, over the page.
    [Fact]
    public void AMove_TakesAwayWhatArrived_AndTheNoteCountsAllOfIt()
    {
        ADataset();
        var cut = RenderEight();
        SelectOnly(cut, "today.png", "old.png", "first.png", "clip.mp4");
        _bin.Refused.Add("first.png");
        Ask(cut);
        AddTo(cut, 1, move: true);
        Eventually(cut, () => DialogTitle(cut).Should().Be("Add to Robot, V1"));
        Press(cut, ".clash input[value=Ignore]", b => b.Change("Ignore"));
        Press(cut, ".dlg-go");

        Eventually(cut, () => Added(cut).Should().Be("3 added · 1 ignored · 2 moved to the Recycle Bin"));
        Note(cut, ".ga-add-problem").Should().Be("1 file could not be moved to the Recycle Bin and is still in your gallery: first.png");
        InVersion(1).Should().BeEquivalentTo("today.png", "old.png", "first.png", "clip.mp4");
        _bin.Taken.Select(Path.GetFileName).Should().BeEquivalentTo("today.png", "clip.mp4");
        Eventually(cut, () => Names(cut).Should().HaveCount(6).And.Contain(["old.png", "first.png"]));
        Selected.Should().BeEquivalentTo("old.png", "first.png");

        // The look that follows a move.
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());
        Added(cut).Should().NotBeNull();
    }

    // A picture that ComfyUI saved while the files were moved is no reason to take away what went wrong.
    [Fact]
    public async Task TheNote_OutlastsANewFile_AndGoesWithTheNextSelection()
    {
        ADataset();
        var cut = RenderEight();
        SelectOnly(cut, "today.png");
        Ask(cut);
        AddTo(cut, 1);
        Eventually(cut, () => Added(cut).Should().Be("1 added"));

        _fixture.Created(_fixture.Picture("newest.png"), "2026-12-22 11:00");
        await Refreshed(cut);
        Eventually(cut, () => Names(cut).Should().Contain("newest.png"));
        Added(cut).Should().Be("1 added");

        SelectTile(cut, 0, 1);
        Eventually(cut, () => Added(cut).Should().BeNull());
    }

    [Fact]
    public async Task TheNote_GoesWithTheMode_AndDoesNotComeBack()
    {
        ADataset();
        var cut = RenderEight();
        SelectOnly(cut, "first.png");
        Ask(cut);
        AddTo(cut, 2);
        Eventually(cut, () => Added(cut).Should().Be("1 added"));

        await SwitchToSfw(cut);
        cut.FindAll(".ga-added").Should().BeEmpty();
        await Switch(cut, ContentMode.Nsfw);
        await cut.InvokeAsync(() => { });
        cut.FindAll(".ga-added").Should().BeEmpty();
    }

    [Fact]
    public void TheNote_GoesWithAFilter()
    {
        ADataset();
        var cut = RenderEight();
        SelectOnly(cut, "today.png");
        Ask(cut);
        AddTo(cut, 1);
        Eventually(cut, () => Added(cut).Should().Be("1 added"));

        Choose(cut, "ga-favorites-only", true);

        Eventually(cut, () => cut.FindAll(".ga-no-match").Should().HaveCount(1));
        cut.FindAll(".ga-added").Should().BeEmpty();
    }

    // Between the selection and "Add": another window, or Ctrl+Shift+N.
    [Fact]
    public async Task WhatSfwModeHidesMeanwhile_IsNotAdded()
    {
        ADataset();
        var cut = RenderEight();
        SelectOnly(cut, "today.png", "night.png");
        Ask(cut);
        cut.Find(".dlg-sum").TextContent.Should().Be("2 pictures");

        await SwitchToSfw(cut);

        cut.Find(".dlg-sum").TextContent.Should().Be("1 picture");
        cut.Markup.Should().NotContain("night.png");
        AddTo(cut, 1);
        Eventually(cut, () => Added(cut).Should().Be("1 added"));
        InVersion(1).Should().BeEquivalentTo("today.png", "old.png");
        IsNsfw(1).Should().BeFalse();
    }

    // The search text of another page, or the one the user types: what it hides is no longer meant.
    [Fact]
    public async Task WhatAFilterHidesMeanwhile_IsNotAdded()
    {
        ADataset();
        var cut = RenderEight();
        SelectOnly(cut, "today.png", "clip.mp4");
        Ask(cut);

        await cut.InvokeAsync(() => Session.SearchAsync("today"));

        Eventually(cut, () => cut.Find(".dlg-sum").TextContent.Should().Be("1 picture"));
        AddTo(cut, 1);
        Eventually(cut, () => Added(cut).Should().Be("1 added"));
        InVersion(1).Should().BeEquivalentTo("today.png", "old.png");
    }

    [Fact]
    public void InSfwMode_ABlurredPicture_IsAddedLikeAnyOther()
    {
        ADataset();
        var cut = RenderFiveInSfwMode();
        SelectOnly(cut, "new.png");
        Ask(cut);
        cut.FindAll(".ad-version option").Select(o => o.TextContent).Should().Equal("V1 (1 picture)", "New version (empty)");
        cut.FindAll(".ad-note").Should().BeEmpty();
        AddTo(cut, 1);

        Eventually(cut, () => Added(cut).Should().Be("1 added"));
        InVersion(1).Should().BeEquivalentTo("new.png", "old.png");
    }

    // ---------- in the viewer ----------

    private static void SendToDataset(IRenderedComponent<ImageViewer> viewer)
    {
        Do(viewer, () => viewer.Find(".viewer-bar .dest-btn").Click());
        viewer.FindAll(".viewer-bar .dest-item").Select(i => i.TextContent).Should().Equal("Dataset", "Comparer");
        Do(viewer, () => viewer.Find(".viewer-bar .dest-item").Click());
    }

    [Fact]
    public void FromTheViewer_AMovedPicture_Leaves_AndItSaysWhereItIs()
    {
        ADataset();
        var cut = RenderEight();
        var viewer = OpenViewer(cut, "today.png");
        var next = Docked.Session!.Items[Docked.Session.Index + 1].Title;

        SendToDataset(viewer);
        WhereIsAsked(cut);
        _shell.MainWindowFocused.Should().Be(0);
        cut.Find(".dlg-sum").TextContent.Should().Be("1 picture");
        AddTo(cut, 1, move: true);

        Eventually(viewer, () => viewer.Find(".viewer-title").TextContent.Should().Be(next));
        Eventually(viewer, () => viewer.Find(".viewer-note").TextContent.Should().Be("today.png was moved to Robot, V1."));
        Eventually(cut, () => cut.FindAll(".dlg").Should().BeEmpty());
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());
        Docked.Session.HiddenNote.Should().Be("today.png was moved to Robot, V1.");
    }

    // The dialog gives the focus back to what had it: the menu's entry is gone by then, and the arrow keys went to the grid behind the viewer.
    [Fact]
    public void FromTheViewer_TheViewerHasTheFocus_WhenTheDialogOpens()
    {
        ADataset();
        var cut = RenderEight();
        var viewer = OpenViewer(cut, "today.png");
        Eventually(viewer, () => Item("today.png").Info.Should().NotBeNull("the viewer is drawn with everything it waits for"));
        var before = JSInterop.Invocations.Count;

        SendToDataset(viewer);
        WhereIsAsked(cut);

        JSInterop.Invocations.Skip(before).Select(i => i.Identifier).TakeWhile(i => i != "dnShell.openDialog")
            .Should().Contain(i => i.EndsWith(".focus", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("today.png", false, "today.png was added to the dataset.")]
    [InlineData("today.png", true, "today.png was added to the dataset, and is still in your gallery.")]
    [InlineData("old.png", false, "old.png was not added to the dataset.")]
    public void FromTheViewer_APictureThatStays_IsSpokenOfThere(string title, bool move, string note)
    {
        ADataset();
        _bin.Refused.Add(title);
        var cut = RenderEight();
        var viewer = OpenViewer(cut, title);

        SendToDataset(viewer);
        WhereIsAsked(cut);
        AddTo(cut, 1, move);
        if (title == "old.png")
        {
            Eventually(cut, () => DialogTitle(cut).Should().Be("Add to Robot, V1"));
            Press(cut, ".clash input[value=Override]", b => b.Change("Override"));
            Press(cut, ".dlg-go");
        }

        Eventually(viewer, () => viewer.Find(".viewer-note").TextContent.Should().Be(note));
        viewer.Find(".viewer-title").TextContent.Should().Be(title);
        viewer.Markup.Should().NotContain("Robot");
    }

    // Review round 1: "was not added" was said of a picture that is there.
    [Fact]
    public void FromTheViewer_AMoveToWhereThePictureIs_SaysThatItIsThere()
    {
        ADataset();
        _settings.Settings = GalleryFixture.SettingsWith(_fixture.PathOf("sets", "Robot", "V1"));
        _settings.Settings = _settings.Settings with { Imported = _settings.Settings.Imported with { DatasetStoragePath = _fixture.PathOf("sets") } };
        var cut = RenderWithTiles(1);
        var viewer = OpenViewer(cut, "old.png");

        SendToDataset(viewer);
        WhereIsAsked(cut);
        AddTo(cut, 1, move: true);

        Eventually(viewer, () => viewer.Find(".viewer-note").TextContent.Should().Be("old.png is in that version already."));
        Eventually(cut, () => Added(cut).Should().Be("Nothing to add · 1 in this version already"));
        InVersion(1).Should().Equal("old.png");
        _bin.Asked.Should().BeEmpty();
    }

    // The question is in the main window, which comes to the front. One question at a time, whatever it is about.
    [Fact]
    public async Task AnUndockedViewer_AsksWhereToAddInTheMainWindow_OneQuestionAtATime()
    {
        ADataset();
        var cut = RenderEight();
        var viewer = OpenViewer(cut, "today.png");
        Docked.Session!.Placement = ViewerPlacement.Undocked;

        SendToDataset(viewer);
        WhereIsAsked(cut);
        _shell.MainWindowFocused.Should().Be(1);
        Do(viewer, () => viewer.Find(".viewer-delete").Click());

        await Wait.Until(() => _shell.MainWindowFocused == 2, "the main window");
        cut.FindAll(".dlg").Should().HaveCount(1);
        DialogTitle(cut).Should().Be("Add to dataset");
    }

    // A safe picture may go into an NSFW version. In SFW mode nobody says which.
    [Fact]
    public async Task ThePlaceOfAMovedPicture_IsNotNamedInSfwMode_WhenThatHidesIt()
    {
        ADataset();
        var cut = RenderEight();
        var viewer = OpenViewer(cut, "today.png");
        SendToDataset(viewer);
        WhereIsAsked(cut);
        _bin.Gate = new SemaphoreSlim(0);
        AddToAndGoOn(cut, 2);
        await FirstFileAsync();

        await SwitchToSfw(cut);
        _bin.Gate.Release(5);

        Eventually(viewer, () => viewer.Find(".viewer-note").TextContent.Should().Be("today.png is in the Recycle Bin now."));
        Eventually(cut, () => cut.FindAll(".dlg").Should().BeEmpty());
        (viewer.Markup + cut.Markup).Should().NotContain("Robot");
        cut.FindAll(".ga-open-dataset").Should().BeEmpty();
    }

    // Review round 2: it waited for its turn, and somebody renamed it. The viewer said that it was moved to Robot.
    [Fact]
    public async Task APictureThatLeavesForAnotherReasonDuringAMove_IsNotSaidToBeInTheDataset()
    {
        ADataset();
        var cut = RenderEight();
        SelectOnly(cut, "today.png", "first.png");
        Ask(cut);
        var viewer = OpenViewer(cut, "first.png");
        _bin.Gate = new SemaphoreSlim(0);
        AddToAndGoOn(cut, 1);
        await FirstFileAsync();
        _bin.Asked.Single().Should().EndWith("today.png");

        File.Move(Item("first.png").Key, Item("first.png").Key + ".renamed.png");
        await Refreshed(cut);
        Eventually(viewer, () => viewer.Find(".viewer-note").TextContent.Should().Be("first.png is no longer in your gallery folders"));
        _bin.Gate.Release(5);

        Eventually(cut, () => Added(cut).Should().Be("2 added · 1 moved to the Recycle Bin"));
    }

    // Review round 3: another program wrote a picture under the name of one that had gone, and the item of the first one stands for it.
    [Fact]
    public async Task ANewPictureOfTheSameName_ThatIsDeletedLater_IsNotSaidToBeInTheDataset()
    {
        ADataset();
        var cut = RenderEight();
        SelectOnly(cut, "today.png", "first.png");
        var path = Item("today.png").Key;
        Ask(cut);
        _bin.Gate = new SemaphoreSlim(0);
        AddToAndGoOn(cut, 1);
        await FirstFileAsync();
        _bin.Gate.Release();
        await Wait.Until(() => _bin.Asked.Count == 2, "the second file");
        File.WriteAllText(path, "another picture");
        await Refreshed(cut);
        _bin.Gate.Release(5);
        Eventually(cut, () => Added(cut).Should().Be("2 added · 2 moved to the Recycle Bin"));
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());

        var viewer = OpenViewer(cut, "today.png");
        Do(viewer, () => viewer.Find(".viewer-delete").Click());
        Eventually(cut, () => cut.FindAll(".dlg-go").Should().HaveCount(1));
        ConfirmDelete(cut);

        Eventually(viewer, () => viewer.Find(".viewer-note").TextContent.Should().Be("today.png is in the Recycle Bin now."));
    }

    // Review round 2: one of the files is marked while they go, and the version only when all have gone. Until then the viewer may name it.
    [Fact]
    public async Task APlaceThatBecomesNsfwDuringTheMove_IsNotNamedInSfwMode()
    {
        ADataset();
        var cut = RenderEight(ContentMode.Sfw);
        SelectOnly(cut, "today.png", "first.png", "old video.mp4");
        var first = Item("first.png");
        Ask(cut);
        var viewer = OpenViewer(cut, "first.png");
        _bin.Gate = new SemaphoreSlim(0);
        AddToAndGoOn(cut, 1);
        await FirstFileAsync();
        await cut.InvokeAsync(() => Session.MarkAsync([Item("old video.mp4")], true));
        _bin.Gate.Release(5);

        Eventually(cut, () => cut.FindAll(".ga-added").Should().HaveCount(1));
        IsNsfw(1).Should().BeTrue();
        Eventually(viewer, () => (viewer.Markup + cut.Markup).Should().NotContain("Robot"));
        Session.MovedTo(first)!.IsNsfw.Should().BeTrue();
        cut.FindAll(".ga-open-dataset").Should().BeEmpty();
    }

    // The click's work goes on while the bin holds the file: nobody waits for it.
    private static void AddToAndGoOn(IRenderedComponent<IComponent> cut, int version)
    {
        Do(cut, () => cut.Find(".ad-version").Change($"{version}"));
        Do(cut, () => cut.Find("input[value=move]").Change("move"));
        cut.InvokeAsync(() => { _ = cut.Find(".dlg-go").ClickAsync(new MouseEventArgs()); }).GetAwaiter().GetResult();
    }

    private static void Press(IRenderedComponent<IComponent> cut, string on, Action<AngleSharp.Dom.IElement> act) =>
        cut.InvokeAsync(() => act(cut.Find(on))).GetAwaiter().GetResult();

    [Fact]
    public async Task AfterTheDialog_TheGridTakesTheFocus_IfNothingHasIt()
    {
        ADataset();
        var cut = RenderEight();
        SelectOnly(cut, "today.png");
        Ask(cut);
        Focused().Should().BeEmpty();

        AddTo(cut, 1, move: true);

        await Wait.Until(() => Focused().Any(), "the focus");
    }

    [Fact]
    public void WhenTheLastFileIsMoved_TheNoteIsThereAllTheSame()
    {
        ADataset();
        _fixture.Picture("a.png");
        var cut = RenderWithTiles(1);
        SelectTile(cut, 0, 1);
        Ask(cut);

        AddTo(cut, 1, move: true);

        Eventually(cut, () => Note(cut, ".ga-empty").Should().Be("No pictures or videos in your gallery folders yet."));
        Eventually(cut, () => Added(cut).Should().Be("1 added · 1 moved to the Recycle Bin"));
    }
}
