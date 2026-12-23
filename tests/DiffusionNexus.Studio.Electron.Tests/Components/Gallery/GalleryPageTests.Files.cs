using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Electron.Components.Grid;
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Components.Viewer;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Gallery;

/// <summary>What the page does with the files themselves (#79). The Recycle Bin is a stand-in that deletes the temp files of these tests.</summary>
public partial class GalleryPageTests
{
    private static string? Dialog(IRenderedComponent<IComponent> cut) => cut.FindAll(".dlg .dlg-body p").SingleOrDefault()?.TextContent;

    private static string? DialogTitle(IRenderedComponent<IComponent> cut) => cut.FindAll(".dlg h3").SingleOrDefault()?.TextContent;

    private static void PressKey(IRenderedComponent<IComponent> cut, string key, string on = ".sgrid", bool ctrl = false) =>
        cut.InvokeAsync(() => cut.Find(on).KeyDown(new KeyboardEventArgs { Key = key, CtrlKey = ctrl })).GetAwaiter().GetResult();

    /// <summary>These tiles and no others.</summary>
    private void SelectOnly(IRenderedComponent<IComponent> cut, params string[] titles)
    {
        cut.InvokeAsync(() => Session.Selection.Select(titles.Select(Item))).GetAwaiter().GetResult();
        Eventually(cut, () => cut.Find(".sbar-count").TextContent.Should().Be($"{titles.Length} selected"));
    }

    private IEnumerable<string> Selected => Session.Selection.SelectedInOrder.Select(i => i.Title);

    /// <summary>The answer to the question; nobody clicks the button that takes its place in the same moment.</summary>
    private void ConfirmDelete(IRenderedComponent<IComponent> cut)
    {
        Press(cut, ".dlg-go");
        _clock.Advance(TimeSpan.FromMilliseconds(400));
    }

    /// <summary>The elements the page gave the keyboard focus to, if nothing else had it.</summary>
    private IEnumerable<string?> Focused() => JSInterop.Invocations["dnShell.focusIfNone"].Select(i => ((ElementReference)i.Arguments[0]!).Id);

    /// <summary>"Close", once the sentence has been there for a moment.</summary>
    private void CloseDialog(IRenderedComponent<IComponent> cut)
    {
        _clock.Advance(TimeSpan.FromMilliseconds(400));
        Press(cut, ".dlg-cancel");
        cut.FindAll(".dlg").Should().BeEmpty();
    }

    /// <summary>The bin was given the first file, and holds it. Asked again and again: nothing is drawn for it, and "Eventually" only looks when something is.</summary>
    private Task FirstFileAsync() => Wait.Until(() => _bin.Asked.Count == 1, "the first file");

    // ---------- deleting ----------

    [Theory]
    [InlineData(1, 1, "a.png", "1 file could not be moved to the Recycle Bin and is still in your gallery: a.png")]
    [InlineData(3, 3, "a.png", "3 files could not be moved to the Recycle Bin and are still in your gallery: a.png, a.png, a.png")]
    [InlineData(5, 5, "x", "5 files could not be moved to the Recycle Bin and are still in your gallery: x, x, x, x, x")]
    [InlineData(6, 6, "x", "6 files could not be moved to the Recycle Bin and are still in your gallery: x, x, x, x, x and 1 more")]
    [InlineData(1717, 1717, "x", "1,717 files could not be moved to the Recycle Bin and are still in your gallery: x, x, x, x, x and 1,712 more")]
    [InlineData(3, 1, "x", "3 files could not be moved to the Recycle Bin and are still in your gallery: x and 2 more")]
    [InlineData(2, 0, "x", "2 files could not be moved to the Recycle Bin and are still in your gallery.")]
    public void WhatCouldNotBeMoved_NamesFiveAtMost_AndTheNumbersAddUp(int count, int named, string name, string text) =>
        GalleryWords.NotDeletedText(count, [.. Enumerable.Repeat(name, named)]).Should().Be(text);

    [Fact]
    public void WithoutASelection_NothingAsksToDelete()
    {
        var cut = RenderEight();

        cut.Find(".ga-delete").HasAttribute("disabled").Should().BeTrue();
        cut.Find(".ga-delete").TextContent.Should().Be("Delete…");
        PressKey(cut, "Delete");

        cut.FindAll(".dlg").Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void KeyDeleteAndTheButton_AskAboutTheSelection_AndCancelTouchesNothing(bool byKey)
    {
        var cut = RenderEight();
        SelectOnly(cut, "today.png", "old.png", "clip.mp4");

        if (byKey) PressKey(cut, "Delete");
        else Press(cut, ".ga-delete");

        (DialogTitle(cut), Dialog(cut)).Should().Be(("Move to the Recycle Bin?", "2 pictures and 1 video will be moved to the Recycle Bin."));
        cut.FindAll(".dlg-foot button").Select(b => b.TextContent).Should().Equal(["Cancel", "Move to Recycle Bin"], "the safe one is the first, which gets the focus");
        cut.Find(".dlg-go").ClassList.Should().Contain("danger");

        // Enter in the dialog itself is nothing; on the button that has the focus it is that button's click.
        PressKey(cut, "Enter", ".dlg");
        _bin.Asked.Should().BeEmpty();
        Press(cut, ".dlg-cancel");
        cut.FindAll(".dlg").Should().BeEmpty();
        _bin.Asked.Should().BeEmpty();
        Selected.Should().BeEquivalentTo("today.png", "old.png", "clip.mp4");
    }

    [Fact]
    public void OneFile_IsNamedInTheQuestion_AndEscapeCancels()
    {
        var cut = RenderEight();
        SelectTile(cut, 0, 1);
        var name = Selected.Single();
        PressKey(cut, "Delete");

        Dialog(cut).Should().Be($"{name} will be moved to the Recycle Bin.");
        PressKey(cut, "Escape", ".dlg");

        cut.FindAll(".dlg").Should().BeEmpty();
        Selected.Should().Equal(name);
    }

    // The keys that are for the browser, and the grid's own.
    [Theory]
    [InlineData("Backspace")]
    [InlineData("End")]
    [InlineData("d")]
    public void AnotherKey_AsksNothing(string key)
    {
        var cut = RenderEight();
        SelectTile(cut, 0, 1);

        PressKey(cut, key);

        cut.FindAll(".dlg").Should().BeEmpty();
    }

    [Fact]
    public void WhatWasMoved_LeavesTheTilesAndTheSelection_AndTheDialogClosesByItself()
    {
        var cut = RenderEight();
        SelectOnly(cut, "today.png", "old.png", "clip.mp4");
        PressKey(cut, "Delete");

        ConfirmDelete(cut);

        Eventually(cut, () => cut.FindAll(".dlg").Should().BeEmpty());
        Eventually(cut, () => Names(cut).Should().HaveCount(5).And.NotContain(["today.png", "old.png", "clip.mp4"]));
        Eventually(cut, () => Note(cut, ".sbar-count").Should().Be("Nothing selected"));
        Note(cut, ".sbar-all").Should().Be("Select all 5");
        _bin.Taken.Should().HaveCount(3);
        Session.Selection.Count.Should().Be(0);
    }

    [Fact]
    public void WhatCouldNotBeMoved_IsNamed_AndStaysSelected()
    {
        var cut = RenderEight();
        SelectOnly(cut, "today.png", "old.png", "clip.mp4");
        _bin.Refused.UnionWith(["old.png", "clip.mp4"]);
        PressKey(cut, "Delete");

        ConfirmDelete(cut);

        Eventually(cut, () => DialogTitle(cut).Should().Be("Could not be moved"));
        Dialog(cut).Should().Be("2 files could not be moved to the Recycle Bin and are still in your gallery: old.png, clip.mp4");
        cut.Find(".dlg .ga-not-moved").GetAttribute("role").Should().Be("alert");
        cut.FindAll(".dlg-foot button").Select(b => b.TextContent).Should().Equal("Close");
        Eventually(cut, () => Names(cut).Should().HaveCount(7).And.Contain(["old.png", "clip.mp4"]));
        Selected.Should().BeEquivalentTo("old.png", "clip.mp4");

        CloseDialog(cut);
        _bin.Taken.Should().HaveCount(1);
    }

    [Fact]
    public async Task TheWork_SaysHowFarItIs_AndCancelStopsBeforeTheNextFile()
    {
        var cut = RenderEight();
        PressKey(cut, "a", ctrl: true);
        var asked = Session.Selection.SelectedInOrder;
        _bin.Gate = new SemaphoreSlim(0);
        PressKey(cut, "Delete");

        ConfirmDelete(cut);

        Eventually(cut, () => Note(cut, ".dlg-busy").Should().Be("Moving 0 of 8…"));
        cut.FindAll(".dlg-foot button").Select(b => b.TextContent).Should().Equal("Cancel");
        var text = Dialog(cut);
        _bin.Gate.Release(2);
        Eventually(cut, () => Note(cut, ".dlg-busy").Should().Be("Moving 2 of 8…"));
        Dialog(cut).Should().Be(text);
        await Wait.Until(() => _bin.Asked.Count == 3, "the third file");
        Press(cut, ".dlg-cancel");
        cut.FindAll(".dlg").Should().HaveCount(1, "the third file is on its way");
        _bin.Gate.Release(8);

        Eventually(cut, () => cut.FindAll(".dlg").Should().BeEmpty());
        _bin.Taken.Should().Equal(asked.Take(3).Select(i => i.Key));
        Eventually(cut, () => Names(cut).Should().HaveCount(5));
        Selected.Should().Equal(asked.Skip(3).Select(i => i.Title), "nobody deleted them");
    }

    // Review round 1. Seconds may pass until the work ends: a file that is slow to move, or a mark that is still being saved.
    [Fact]
    public async Task AFileThatSfwModeHidesWhileItIsMoved_IsNotNamedAnyMore()
    {
        var cut = RenderEight();
        SelectOnly(cut, "night.png");
        _bin.Gate = new SemaphoreSlim(0);
        PressKey(cut, "Delete");
        ConfirmDelete(cut);
        await FirstFileAsync();
        Dialog(cut).Should().Be("night.png will be moved to the Recycle Bin.");

        await SwitchToSfw(cut);

        (Dialog(cut), Note(cut, ".dlg-busy")).Should().Be(("1 picture will be moved to the Recycle Bin.", "Moving 0 of 1…"));
        cut.Markup.Should().NotContain("night.png");
        _bin.Gate.Release();
        Eventually(cut, () => cut.FindAll(".dlg").Should().BeEmpty());
        _bin.Taken.Should().HaveCount(1, "it was shown when the user said yes");
    }

    [Fact]
    public async Task AFileThatSfwModeHidesWhileAnEarlierMarkIsSaved_IsNotNamedAnyMore()
    {
        var cut = RenderEight();
        SelectOnly(cut, "old.png");
        var gate = new TaskCompletionSource();
        _marks.SaveGate = gate.Task;
        await cut.InvokeAsync(() => { _ = Session.MarkAsync([Item("old.png")], true); });
        PressKey(cut, "Delete");
        ConfirmDelete(cut);

        await SwitchToSfw(cut);

        (Dialog(cut), _bin.Asked.Count).Should().Be(("1 picture will be moved to the Recycle Bin.", 0));
        gate.SetResult();
        Eventually(cut, () => cut.FindAll(".dlg").Should().BeEmpty());
        _bin.Taken.Should().HaveCount(1);
    }

    // Review round 2: "night.png will be moved…", "1 picture will be moved…", and the dialog was gone.
    [Fact]
    public void TheOneFile_IsNamedUntilTheDialogCloses()
    {
        var cut = RenderEight();
        SelectOnly(cut, "night.png");
        PressKey(cut, "Delete");
        List<string?> drawn = [];
        cut.OnMarkupUpdated += (_, _) => { if (drawn.LastOrDefault() != Dialog(cut)) drawn.Add(Dialog(cut)); };

        ConfirmDelete(cut);

        Eventually(cut, () => cut.FindAll(".dlg").Should().BeEmpty());
        drawn.Should().Equal("night.png will be moved to the Recycle Bin.", null);
    }

    // It has left the list, and its mark is still being taken back: the dialog is open.
    [Fact]
    public async Task AMovedFile_KeepsItsName_ButNotInSfwMode()
    {
        _marks.Mark(Path.Combine(_fixture.Root, "night.png"), true);
        var cut = RenderEight();
        SelectOnly(cut, "night.png");
        var gate = new TaskCompletionSource();
        _marks.SaveGate = gate.Task;
        PressKey(cut, "Delete");
        ConfirmDelete(cut);
        await Wait.Until(() => _marks.SavesStarted == 1, "its mark");
        await Refreshed(cut);
        Eventually(cut, () => Names(cut).Should().HaveCount(7));
        Dialog(cut).Should().Be("night.png will be moved to the Recycle Bin.");

        await SwitchToSfw(cut);

        Dialog(cut).Should().Be("1 picture will be moved to the Recycle Bin.");
        cut.Markup.Should().NotContain("night.png");
        await Switch(cut, ContentMode.Nsfw);
        gate.SetResult();
        Eventually(cut, () => cut.FindAll(".dlg").Should().BeEmpty());
    }

    [Fact]
    public async Task AMovedFile_IsNotNamedInSfwMode_WhileTheDialogSaysWhatStayed()
    {
        var cut = RenderEight();
        SelectOnly(cut, "night.png", "old.png");
        _bin.Refused.Add("old.png");
        PressKey(cut, "Delete");
        ConfirmDelete(cut);
        const string said = "1 file could not be moved to the Recycle Bin and is still in your gallery: old.png";
        Eventually(cut, () => Dialog(cut).Should().Be(said));

        await SwitchToSfw(cut);

        Dialog(cut).Should().Be(said);
        cut.Markup.Should().NotContain("night.png");
    }

    [Fact]
    public async Task WhenSfwModeHidesAllOfItWhileItWorks_TheDialogStays_AndSaysWhatStayed_WithoutNames()
    {
        var cut = RenderEight();
        SelectOnly(cut, "night.png", "older.png");
        _bin.Refused.UnionWith(["night.png", "older.png"]);
        _bin.Gate = new SemaphoreSlim(0);
        PressKey(cut, "Delete");
        ConfirmDelete(cut);
        await FirstFileAsync();

        await SwitchToSfw(cut);

        Dialog(cut).Should().Be("2 pictures will be moved to the Recycle Bin.");
        _bin.Gate.Release(2);
        Eventually(cut, () => Dialog(cut).Should().Be("2 files could not be moved to the Recycle Bin and are still in your gallery."));
        cut.Markup.Should().NotContain("night.png").And.NotContain("older.png");
    }

    // Review round 1: "Close" comes to where "Cancel" was.
    [Fact]
    public async Task ADoubleClickOnCancel_DoesNotCloseWhatNobodyHasRead()
    {
        var cut = RenderEight();
        SelectOnly(cut, "today.png", "old.png");
        _bin.Refused.Add("today.png");
        _bin.Gate = new SemaphoreSlim(0);
        PressKey(cut, "Delete");
        ConfirmDelete(cut);
        await FirstFileAsync();
        _clock.Advance(TimeSpan.FromSeconds(3));
        Press(cut, ".dlg-cancel");
        _bin.Gate.Release(5);
        Eventually(cut, () => DialogTitle(cut).Should().Be("Could not be moved"));

        Press(cut, ".dlg-cancel");
        cut.FindAll(".dlg").Should().HaveCount(1, "the sentence came a moment ago");

        CloseDialog(cut);
    }

    // Review round 1: it stood at "Moving 0 of 2…" until the mark was saved.
    [Fact]
    public async Task CancelWhileAnEarlierMarkIsSaved_EndsTheDialog_AndTouchesNothing()
    {
        var cut = RenderEight();
        SelectOnly(cut, "old.png", "today.png");
        var gate = new TaskCompletionSource();
        _marks.SaveGate = gate.Task;
        await cut.InvokeAsync(() => { _ = Session.MarkAsync([Item("old.png")], false); });
        PressKey(cut, "Delete");
        ConfirmDelete(cut);
        Note(cut, ".dlg-busy").Should().Be("Moving 0 of 2…");

        Press(cut, ".dlg-cancel");

        Eventually(cut, () => cut.FindAll(".dlg").Should().BeEmpty());
        gate.SetResult();
        await Wait.Until(() => _marks.Saved.Count == 1, "the mark");
        await cut.InvokeAsync(() => { });
        (_bin.Asked.Count, Selected.Count(), cut.FindAll(".dlg").Count).Should().Be((0, 2, 0));
    }

    // Nobody can stop it any more, and nobody sees how far it is.
    [Fact]
    public async Task WhenThePageIsLeft_TheWorkStopsBeforeTheNextFile()
    {
        var cut = RenderEight();
        SelectOnly(cut, "today.png", "old.png", "first.png");
        _bin.Gate = new SemaphoreSlim(0);
        PressKey(cut, "Delete");
        ConfirmDelete(cut);
        await FirstFileAsync();

        await DisposeComponentsAsync();
        _bin.Gate.Release(5);

        await Wait.Until(() => _list.Current.Files.Count == 7 && !_list.IsReading, "the end of the work");
        _bin.Asked.Should().HaveCount(1);
    }

    // Cancel, and then Close, come to where the button was that was just clicked.
    [Fact]
    public void ADoubleClickOnTheAnswer_NeitherStopsTheWork_NorClosesWhatNobodyHasRead()
    {
        var cut = RenderEight();
        SelectOnly(cut, "today.png", "old.png");
        _bin.Refused.Add("today.png");
        PressKey(cut, "Delete");
        Press(cut, ".dlg-go");
        Press(cut, ".dlg-cancel");

        Eventually(cut, () => DialogTitle(cut).Should().Be("Could not be moved"));
        _bin.Asked.Should().HaveCount(2);
        Press(cut, ".dlg-cancel");
        cut.FindAll(".dlg").Should().HaveCount(1);

        _clock.Advance(TimeSpan.FromMilliseconds(400));
        Press(cut, ".dlg-cancel");
        cut.FindAll(".dlg").Should().BeEmpty();
    }

    // Another window, or Ctrl+Shift+N, switches the mode while the question is open.
    [Fact]
    public async Task ASwitchToSfwMode_TakesWhatItHidesOutOfTheQuestion_AndOutOfTheDeletion()
    {
        var cut = RenderEight();
        SelectOnly(cut, "night.png", "old.png", "today.png");
        PressKey(cut, "Delete");
        Dialog(cut).Should().StartWith("3 pictures ");
        var hidden = Session.Selection.SelectedInOrder.Where(i => i.Verdict.IsNsfw).ToList();
        hidden.Should().NotBeEmpty();

        await SwitchToSfw(cut);

        var left = 3 - hidden.Count;
        Dialog(cut).Should().StartWith(left == 1 ? Selected.Single() : $"{left} pictures ");
        ConfirmDelete(cut);
        Eventually(cut, () => cut.FindAll(".dlg").Should().BeEmpty());
        _bin.Asked.Should().HaveCount(left).And.NotContain(hidden.Select(i => i.Key));
        hidden.Should().OnlyContain(i => File.Exists(i.Key));
    }

    [Fact]
    public async Task WhenSfwModeHidesAllOfIt_TheQuestionGoes()
    {
        var cut = RenderEight();
        SelectOnly(cut, "night.png");
        PressKey(cut, "Delete");
        Dialog(cut).Should().StartWith("night.png");

        await SwitchToSfw(cut);

        Eventually(cut, () => cut.FindAll(".dlg").Should().BeEmpty());
        cut.Markup.Should().NotContain("night.png");
        _bin.Asked.Should().BeEmpty();
    }

    [Fact]
    public async Task WhatCouldNotBeMoved_IsNotNamedInSfwMode_WhenThatHidesIt()
    {
        var cut = RenderEight();
        SelectOnly(cut, "night.png", "old.png");
        _bin.Refused.UnionWith(["night.png", "old.png"]);
        PressKey(cut, "Delete");
        ConfirmDelete(cut);
        Eventually(cut, () => Dialog(cut).Should().Contain("night.png"));

        await SwitchToSfw(cut);

        Dialog(cut).Should().Be("2 files could not be moved to the Recycle Bin and are still in your gallery: old.png and 1 more");
    }

    [Fact]
    public void InSfwMode_ABlurredPicture_CanBeDeleted()
    {
        var cut = RenderFiveInSfwMode();
        SelectOnly(cut, "new.png");
        PressKey(cut, "Delete");
        Dialog(cut).Should().Be("new.png will be moved to the Recycle Bin.");

        ConfirmDelete(cut);

        Eventually(cut, () => Names(cut).Should().Equal("sensitive.png", "clip.mp4"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheViewer_AsksInThePage_MovesOn_AndSaysWhereThePictureIs(bool byKey)
    {
        var cut = RenderEight();
        var viewer = OpenViewer(cut, "today.png");
        var place = Docked.Session!.Index;
        var next = Docked.Session.Items[place + 1].Title;

        Do(viewer, () =>
        {
            if (byKey) viewer.Find(".viewer").KeyDown(new KeyboardEventArgs { Key = "Delete" });
            else viewer.Find(".viewer-delete").Click();
        });

        Eventually(cut, () => Dialog(cut).Should().Be("today.png will be moved to the Recycle Bin."));
        _shell.MainWindowFocused.Should().Be(0, "it is this window");
        ConfirmDelete(cut);
        Eventually(viewer, () => viewer.Find(".viewer-title").TextContent.Should().Be(next));
        Eventually(viewer, () => viewer.Find(".viewer-note").TextContent.Should().Be("today.png is in the Recycle Bin now."));
        Eventually(cut, () => cut.FindAll(".dlg").Should().BeEmpty());
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse("the look after it is done"));
        Docked.Session.HiddenNote.Should().Be("today.png is in the Recycle Bin now.");
        Eventually(cut, () => Selected.Should().Equal(next));
    }

    [Fact]
    public void APictureTheBinRefuses_StaysInTheViewer()
    {
        var cut = RenderEight();
        var viewer = OpenViewer(cut, "today.png");
        _bin.Refused.Add("today.png");
        Do(viewer, () => viewer.Find(".viewer-delete").Click());
        Eventually(cut, () => cut.FindAll(".dlg-go").Should().HaveCount(1));

        ConfirmDelete(cut);

        Eventually(cut, () => Dialog(cut).Should().EndWith("still in your gallery: today.png"));
        (Docked.Session!.Current!.Title, Docked.Session.HiddenNote).Should().Be(("today.png", null));
    }

    // The question is in the main window, which comes to the front. It stays about the picture it was asked for.
    [Fact]
    public async Task AnUndockedViewer_AsksInTheMainWindow_OneQuestionAtATime()
    {
        var cut = RenderEight();
        var viewer = OpenViewer(cut, "today.png");
        Docked.Session!.Placement = ViewerPlacement.Undocked;

        Do(viewer, () => viewer.Find(".viewer-delete").Click());
        Eventually(cut, () => Dialog(cut).Should().StartWith("today.png"));
        _shell.MainWindowFocused.Should().Be(1);
        Do(viewer, () => viewer.Find(".viewer").KeyDown(new KeyboardEventArgs { Key = "ArrowRight" }));
        Do(viewer, () => viewer.Find(".viewer-delete").Click());

        await Wait.Until(() => _shell.MainWindowFocused == 2, "the main window");
        Dialog(cut).Should().StartWith("today.png");
    }

    // The button that asked is off without a selection: Ctrl+A and Esc have to reach the grid.
    [Fact]
    public async Task AfterADeletion_TheGridTakesTheFocus_IfNothingHasIt()
    {
        var cut = RenderEight();
        SelectOnly(cut, "today.png");
        Press(cut, ".ga-delete");
        Focused().Should().BeEmpty();

        ConfirmDelete(cut);

        Eventually(cut, () => cut.FindAll(".dlg").Should().BeEmpty());
        await Wait.Until(() => Focused().Any(), "the focus");
        Focused().Should().Equal(cut.FindComponent<SelectableGrid<GalleryItem>>().Instance.Element.Id);
    }

    [Fact]
    public void WhenTheLastFileIsDeleted_ThePageSaysThatThereIsNothing()
    {
        _fixture.Picture("a.png");
        var cut = RenderWithTiles(1);
        SelectTile(cut, 0, 1);
        PressKey(cut, "Delete");

        ConfirmDelete(cut);

        Eventually(cut, () => Note(cut, ".ga-empty").Should().Be("No pictures or videos in your gallery folders yet."));
        Eventually(cut, () => cut.FindAll(".dlg").Should().BeEmpty());
    }

    // Each key that is held would draw the page and with it every tile near the view.
    [Fact]
    public void AKeyTheGalleryHasNoUseFor_DrawsNothing()
    {
        var cut = RenderEight();
        SelectTile(cut, 0, 1);
        Eventually(cut, () => cut.Find(".ga-refresh").HasAttribute("disabled").Should().BeFalse());
        var grid = cut.FindComponent<SelectableGrid<GalleryItem>>();
        var before = grid.RenderCount;

        PressKey(cut, "PageDown");

        grid.RenderCount.Should().Be(before);
    }

    // ---------- Explorer ----------

    /// <summary>Two files in each of so many folders, the newest folder first.</summary>
    private IRenderedComponent<IComponent> RenderFolders(int folders)
    {
        for (var f = 1; f <= folders; f++)
        {
            _fixture.Picture($@"f{f}\one.png", minutes: 100 - 10 * f + 1);
            _fixture.Picture($@"f{f}\two.png", minutes: 100 - 10 * f);
        }

        return RenderWithTiles(folders * 2);
    }

    private string InRoot(string relative) => Path.Combine(_fixture.Root, relative);

    [Fact]
    public void ShowInExplorer_IsOffWithoutASelection_AndShowsTheOneFile()
    {
        var cut = RenderFolders(1);
        cut.Find(".ga-explorer").HasAttribute("disabled").Should().BeTrue();
        cut.Find(".ga-explorer").TextContent.Should().Be("Show in Explorer");

        SelectTile(cut, 1, 1);
        Press(cut, ".ga-explorer");

        _shell.ShownItems.Should().Equal(InRoot(@"f1\two.png"));
        Selected.Should().Equal("two.png");
    }

    [Fact]
    public void UpToThreeFolders_OpenAtOnce_EachOnce()
    {
        var cut = RenderFolders(3);
        PressKey(cut, "a", ctrl: true);
        Eventually(cut, () => Note(cut, ".sbar-count").Should().Be("6 selected"));

        Press(cut, ".ga-explorer");

        cut.FindAll(".dlg").Should().BeEmpty();
        _shell.ShownItems.Should().Equal(InRoot(@"f1\one.png"), InRoot(@"f2\one.png"), InRoot(@"f3\one.png"));
        _shell.OpenedFolders.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MoreThanThreeFolders_AreOnlyOpenedAfterAQuestion(bool opens)
    {
        var cut = RenderFolders(4);
        PressKey(cut, "a", ctrl: true);
        Eventually(cut, () => Note(cut, ".sbar-count").Should().Be("8 selected"));

        Press(cut, ".ga-explorer");

        _shell.ShownItems.Should().BeEmpty();
        (DialogTitle(cut), Dialog(cut)).Should().Be(
            ("Open 4 Explorer windows?", "8 selected files are in 4 folders, and each folder opens a window of its own."));
        cut.FindAll(".dlg-foot button").Select(b => b.TextContent).Should().Equal("Cancel", "Open");
        Press(cut, opens ? ".dlg-go" : ".dlg-cancel");
        Eventually(cut, () => cut.FindAll(".dlg").Should().BeEmpty());
        _shell.ShownItems.Should().HaveCount(opens ? 4 : 0);
    }

    // The windows are about the files that are still shown.
    [Fact]
    public async Task TheQuestionAboutManyWindows_FollowsTheMode()
    {
        foreach (var f in Enumerable.Range(1, 4)) _marks.Rate(_fixture.Picture($@"f{f}\x.png"), f == 1 ? "general" : "explicit");
        var cut = RenderWithTiles(4);
        Eventually(cut, () => Session.View!.Knowledge.IsKnown.Should().BeTrue());
        PressKey(cut, "a", ctrl: true);
        Eventually(cut, () => Note(cut, ".sbar-count").Should().Be("4 selected"));
        Press(cut, ".ga-explorer");
        DialogTitle(cut).Should().Be("Open 4 Explorer windows?");

        await SwitchToSfw(cut);

        DialogTitle(cut).Should().Be("Open 1 Explorer window?");
        Press(cut, ".dlg-go");
        _shell.ShownItems.Should().Equal(InRoot(@"f1\x.png"));

        _marks.Rate(InRoot(@"f1\x.png"), "explicit");
        await Switch(cut, ContentMode.Nsfw);
        _marks.RaiseChanged();
        Eventually(cut, () => Badged(cut).Should().HaveCount(4));
        PressKey(cut, "a", ctrl: true);
        Eventually(cut, () => Note(cut, ".sbar-count").Should().Be("4 selected"));
        Press(cut, ".ga-explorer");
        cut.FindAll(".dlg").Should().HaveCount(1);
        await SwitchToSfw(cut);
        cut.FindAll(".dlg").Should().BeEmpty();
        await Switch(cut, ContentMode.Nsfw);
        Eventually(cut, () => Names(cut).Should().HaveCount(4));
        cut.FindAll(".dlg").Should().BeEmpty("a question that went does not come back");
    }

    // ---------- copying ----------

    [Fact]
    public void CtrlC_CopiesTheSelectedFiles_InTheirOrder_AndSaysSo()
    {
        var cut = RenderEight();
        SelectOnly(cut, "old.png", "today.png", "clip.mp4");

        PressKey(cut, "c", ctrl: true);

        Eventually(cut, () => Note(cut, ".ga-copied").Should().Be("3 files copied."));
        _clipboard.CopiedFiles.Should().ContainSingle().Which.Should().Equal(InRoot("today.png"), InRoot("old.png"), InRoot(@"portraits\clip.mp4"));
        cut.Find(".ga-copied").GetAttribute("role").Should().Be("status");
        Selected.Should().HaveCount(3);
        _clipboard.Copied.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true, 1, "The file could not be copied.")]
    [InlineData(false, 2, "The files could not be copied.")]
    public void FilesThatCouldNotBeCopied_AreSaid(bool throws, int files, string text)
    {
        if (throws) _clipboard.Error = new InvalidOperationException("The bridge is gone.");
        else _clipboard.IsBusy = true;
        var cut = RenderEight();
        SelectOnly(cut, [.. new[] { "today.png", "old.png" }.Take(files)]);

        PressKey(cut, "c", ctrl: true);

        Eventually(cut, () => Note(cut, ".ga-copied").Should().Be(text));
    }

    [Fact]
    public void TheNoteAboutTheCopy_GoesWithTheNextSelection()
    {
        var cut = RenderEight();
        SelectTile(cut, 0, 1);
        PressKey(cut, "c", ctrl: true);
        Eventually(cut, () => Note(cut, ".ga-copied").Should().Be("1 file copied."));

        SelectTile(cut, 1, 2, ctrl: true);

        Eventually(cut, () => cut.FindAll(".ga-copied").Should().BeEmpty());
    }

    [Fact]
    public async Task TheNoteAboutTheCopy_StaysOverALookThatFindsNothing_AndGoesWithAnotherList()
    {
        var cut = RenderEight();
        SelectTile(cut, 0, 1);
        PressKey(cut, "c", ctrl: true);
        Eventually(cut, () => Note(cut, ".ga-copied").Should().Be("1 file copied."));

        await Refreshed(cut);
        await cut.InvokeAsync(() => { });
        Note(cut, ".ga-copied").Should().Be("1 file copied.");

        _fixture.Created(_fixture.Picture("newest.png"), "2026-12-22 11:00");
        await Refreshed(cut);
        Eventually(cut, () => Names(cut).Should().Contain("newest.png"));
        cut.FindAll(".ga-copied").Should().BeEmpty();
    }

    [Fact]
    public void WithoutASelection_CtrlC_CopiesNothing_AndSaysNothing()
    {
        var cut = RenderEight();

        PressKey(cut, "c", ctrl: true);

        _clipboard.CopiedFiles.Should().BeEmpty();
        cut.FindAll(".ga-copied").Should().BeEmpty();
    }

    // The text box's own Ctrl+C copies its text: the grid does not hear of it, and nobody else listens. The search box is in the header.
    [Fact]
    public void CtrlC_InAControlOutsideTheGrid_CopiesNoFiles()
    {
        var cut = RenderEight();
        SelectTile(cut, 0, 1);

        foreach (var control in new[] { ".ga-tools input", ".ga-tools select", ".ga-delete" })
        {
            var press = () => PressKey(cut, "c", control, ctrl: true);
            press.Should().Throw<MissingEventHandlerException>($"no element from {control} up to the page takes keys");
        }

        cut.Find(".sgrid").QuerySelectorAll("input, textarea").Should().BeEmpty("the grid takes Ctrl+C of everything in it");
        _clipboard.CopiedFiles.Should().BeEmpty();
    }

    // The box takes keys of its own, and stands beside the page, as in the window's header.
    [Fact]
    public void CtrlCAndDelete_InTheSearchBox_AreTheBoxsOwn()
    {
        var cut = RenderEight();
        SelectTile(cut, 0, 1);
        var box = Render<AppSearchBox>();

        box.Find("input").KeyDown(new KeyboardEventArgs { Key = "c", CtrlKey = true });
        box.Find("input").KeyDown(new KeyboardEventArgs { Key = "Delete" });

        _clipboard.CopiedFiles.Should().BeEmpty();
        cut.FindAll(".dlg, .ga-copied").Should().BeEmpty();
    }

    [Fact]
    public void InSfwMode_ABlurredPicture_IsCopiedAndShownLikeAnyOther()
    {
        var cut = RenderFiveInSfwMode();
        SelectOnly(cut, "new.png");

        PressKey(cut, "c", ctrl: true);
        Press(cut, ".ga-explorer");

        _clipboard.CopiedFiles.Should().ContainSingle().Which.Should().Equal(Item("new.png").Key);
        _shell.ShownItems.Should().Equal(Item("new.png").Key);
    }
}
