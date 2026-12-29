using Bunit;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Electron.Components.Pages.Gallery;
using DiffusionNexus.Studio.Electron.Components.Pages.Settings;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Settings;

/// <summary>Settings, "Gallery folders" (#73): the list, and the clean-up of the folders that no longer exist.</summary>
public class GalleryFoldersSectionTests : SettingsSectionContext
{
    private const string NoLongerExists = "This folder no longer exists";

    private static readonly TimeSpan Patience = PatientWaits.Guard;

    // Raised on the renderer's thread, or on whatever thread a save ends on after the page was left: counted safely.
    private int _raised;

    public GalleryFoldersSectionTests() => GalleryFolderChanges.Changed += () => Interlocked.Increment(ref _raised);

    private int Raised => Volatile.Read(ref _raised);

    private void Listed(params FolderSetting[] folders) =>
        Settings.Settings = new StudioSettings(UpdateChannel.Stable)
        {
            Imported = ImportedSettings.None with { GalleryFolders = folders },
        };

    private IReadOnlyList<FolderSetting>? Saved => Settings.Settings.Imported.GalleryFolders;

    private IRenderedComponent<GalleryFoldersSection> RenderSection()
    {
        var cut = Render<GalleryFoldersSection>();
        cut.WaitForAssertion(() => cut.FindAll(".li-loading").Should().BeEmpty(), Patience);
        return cut;
    }

    // The look at the folders comes after the list: waited for, then the clean-up's question is opened.
    private static void OpenCleanUp(IRenderedComponent<GalleryFoldersSection> cut)
    {
        cut.WaitForAssertion(() => cut.FindAll(".gf-clean").Should().ContainSingle(), Patience);
        Do(cut, () => cut.Find(".gf-clean").Click());
    }

    private static IReadOnlyList<string> Paths(IRenderedComponent<GalleryFoldersSection> cut) =>
        [.. cut.FindAll(".fl-row .li-path").Select(p => p.TextContent)];

    private static AngleSharp.Dom.IElement Row(IRenderedComponent<GalleryFoldersSection> cut, string path) =>
        cut.FindAll(".fl-row").Single(r => r.QuerySelector(".li-path")!.TextContent == path);

    private string Second => Path.Combine(Path.GetDirectoryName(Existing)!, "Second");

    // Beside Missing: not there either.
    private string MissingToo => Path.Combine(Path.GetDirectoryName(Existing)!, "Gone too");

    [Fact]
    public void ShowsTheFolders_InOrder_WithoutADownloadsColumn()
    {
        Directory.CreateDirectory(Second);
        Listed(new(Second, true), new(Existing, false));

        var cut = RenderSection();

        cut.Find("h2").TextContent.Should().Be("Gallery folders");
        Paths(cut).Should().Equal(Second, Existing);
        Row(cut, Second).QuerySelector(".fl-on")!.HasAttribute("checked").Should().BeTrue();
        Row(cut, Existing).QuerySelector(".fl-on")!.HasAttribute("checked").Should().BeFalse();
        cut.FindAll(".fl-use").Should().BeEmpty("gallery folders take no downloads");
        cut.FindAll(".fl-mark").Should().BeEmpty();
        cut.FindAll(".gf-none").Should().BeEmpty();
    }

    // The button in the Gallery's note (#107) leads to this heading.
    [Fact]
    public void TheHeading_HasTheIdTheGalleryLeadsTo() =>
        RenderSection().Find("h2").Id.Should().Be(GalleryPage.GalleryFoldersAddress.Split('#')[1]);

    [Fact]
    public void NoFolders_SaysSo()
    {
        var cut = RenderSection();

        cut.FindAll(".fl-row").Should().BeEmpty();
        cut.Find(".gf-none").TextContent.Should().Be("No folder listed: the Gallery has nothing to show.");
        cut.FindAll(".gf-clean").Should().BeEmpty();
    }

    [Fact]
    public void Add_SavesTheFolder_Enabled_AndRaisesTheChange()
    {
        Listed(new FolderSetting(Existing, true));
        Directory.CreateDirectory(Second);
        var cut = RenderSection();
        Shell.PickedFolder = Second;

        Do(cut, () => cut.Find(".gf-add").Click());

        cut.WaitForAssertion(() => Paths(cut).Should().Equal(Existing, Second), Patience);
        Saved.Should().Equal(new FolderSetting(Existing, true), new FolderSetting(Second, true));
        Settings.SavedKeys.Should().Equal("galleryFolders");
        Raised.Should().Be(1);
    }

    [Fact]
    public void Add_Cancelled_ChangesNothing()
    {
        Listed(new FolderSetting(Existing, true));
        var cut = RenderSection();

        Do(cut, () => cut.Find(".gf-add").Click());

        Shell.FolderPickCalls.Should().Be(1);
        Settings.SavedKeys.Should().BeEmpty();
        Paths(cut).Should().Equal(Existing);
        Raised.Should().Be(0);
    }

    [Fact]
    public void Add_TheSameFolderInAnotherSpelling_IsRefused()
    {
        Listed(new FolderSetting(@"E:\AI\Pictures", true));
        var cut = RenderSection();
        Shell.PickedFolder = "e:/ai/pictures/";

        Do(cut, () => cut.Find(".gf-add").Click());

        cut.WaitForAssertion(() => cut.Find(".li-error").TextContent.Should().Be("This folder is already in the list."), Patience);
        Settings.SavedKeys.Should().BeEmpty();
        Paths(cut).Should().Equal(@"E:\AI\Pictures");
        Raised.Should().Be(0);
    }

    [Fact]
    public void Add_InsideAListedFolder_IsRefused()
    {
        Listed(new FolderSetting(@"E:\AI\Pictures", true));
        var cut = RenderSection();
        Shell.PickedFolder = @"E:\AI\Pictures\Best";

        Do(cut, () => cut.Find(".gf-add").Click());

        cut.WaitForAssertion(() => cut.Find(".li-error").TextContent
            .Should().Be(@"This folder is inside E:\AI\Pictures, which is already in the list."), Patience);
        Settings.SavedKeys.Should().BeEmpty();
    }

    [Fact]
    public void SwitchOff_SavesIt()
    {
        Directory.CreateDirectory(Second);
        Listed(new(Existing, true), new(Second, true));
        var cut = RenderSection();

        Do(cut, () => Row(cut, Existing).QuerySelector(".fl-on")!.Change(false));

        cut.WaitForAssertion(() => Row(cut, Existing).QuerySelector(".fl-on")!.HasAttribute("checked").Should().BeFalse(), Patience);
        Saved.Should().Equal(new FolderSetting(Existing, false), new FolderSetting(Second, true));
        cut.FindAll(".li-error").Should().BeEmpty();
        Raised.Should().Be(1);
    }

    [Fact]
    public void Remove_Asks_ThenRemovesTheEntry()
    {
        Directory.CreateDirectory(Second);
        Listed(new(Existing, true), new(Second, true));
        var cut = RenderSection();

        Do(cut, () => Row(cut, Existing).QuerySelector(".fl-remove")!.Click());

        cut.Find(".dlg h3").TextContent.Should().Be("Remove this folder from the list?");
        cut.Find(".dlg-body").TextContent.Should().Contain("Its pictures no longer show in the Gallery. No file is deleted.");
        cut.Find(".dlg-go").TextContent.Should().Be("Remove");
        Settings.SavedKeys.Should().BeEmpty("nothing happens before the answer");

        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => Paths(cut).Should().Equal(Second), Patience);
        cut.FindAll(".dlg").Should().BeEmpty();
        Saved.Should().Equal(new FolderSetting(Second, true));
        Directory.Exists(Existing).Should().BeTrue("no file is deleted");
        Raised.Should().Be(1);
    }

    [Fact]
    public void Remove_TheLastFolder_LeavesAnEmptyList()
    {
        Listed(new FolderSetting(Existing, true));
        var cut = RenderSection();

        Do(cut, () => cut.Find(".fl-remove").Click());
        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => cut.FindAll(".gf-none").Should().ContainSingle(), Patience);
        Saved.Should().NotBeNull().And.BeEmpty();
    }

    [Fact]
    public void Remove_Cancelled_KeepsIt()
    {
        Listed(new FolderSetting(Existing, true));
        var cut = RenderSection();

        Do(cut, () => cut.Find(".fl-remove").Click());
        Do(cut, () => cut.Find(".dlg-cancel").Click());

        cut.FindAll(".dlg").Should().BeEmpty();
        Paths(cut).Should().Equal(Existing);
        Settings.SavedKeys.Should().BeEmpty();
        Raised.Should().Be(0);
    }

    // ---------- the folders that no longer exist ----------

    [Fact]
    public void AFolderThatNoLongerExists_SaysSo_AndTheButtonCountsIt()
    {
        Listed(new(Missing, true), new(Existing, true), new(MissingToo, false));

        var cut = RenderSection();

        cut.WaitForAssertion(() => cut.Find(".gf-clean").TextContent
            .Should().Be("Remove the folders that no longer exist (2)…"), Patience);
        Row(cut, Missing).QuerySelector(".fl-gone")!.TextContent.Should().Be(NoLongerExists);
        Row(cut, MissingToo).QuerySelector(".fl-gone")!.TextContent.Should().Be(NoLongerExists);
        Row(cut, Existing).QuerySelector(".fl-gone").Should().BeNull();
        Paths(cut).Should().Equal(Missing, Existing, MissingToo);
    }

    [Fact]
    public void NoGoneFolder_NoCleanUpButton()
    {
        Listed(new FolderSetting(Missing, true));
        var cut = RenderSection();
        cut.WaitForAssertion(() => cut.FindAll(".gf-clean").Should().ContainSingle(), Patience);

        Directory.CreateDirectory(Missing);
        Do(cut, () => Services.GetRequiredService<WindowFocus>().RaiseReturned());

        cut.WaitForAssertion(() => cut.FindAll(".gf-clean").Should().BeEmpty(), Patience);
        cut.FindAll(".fl-gone").Should().BeEmpty();
    }

    // A stick that is unplugged: its folders may be there again tomorrow, so nothing offers to drop them.
    [Fact]
    public void AFolderOnADriveThatIsAway_IsNotReachable_NotGone()
    {
        Reachability.Away.Add(@"Q:\Renders");
        Listed(new(@"Q:\Renders", true), new(Existing, true));

        var cut = RenderSection();

        cut.WaitForAssertion(() => Row(cut, @"Q:\Renders").QuerySelector(".fl-gone")!.TextContent
            .Should().Be("Not reachable right now"), Patience);
        cut.FindAll(".gf-clean").Should().BeEmpty();
    }

    [Fact]
    public void CleanUp_Asks_NamesEveryFolder_ThenRemovesThem_AndRaisesTheChangeOnce()
    {
        Listed(new(Missing, true), new(Existing, true), new(MissingToo, false));
        var cut = RenderSection();

        OpenCleanUp(cut);

        cut.Find(".dlg h3").TextContent.Should().Be("Remove 2 folders from the list?");
        cut.FindAll(".dlg-body p").Select(p => p.TextContent).Should().Equal("These folders no longer exist:", "No file is deleted.");
        cut.FindAll(".gf-gone-list li").Select(li => li.TextContent).Should().Equal(Missing, MissingToo);
        cut.Find(".dlg-go").TextContent.Should().Be("Remove");
        Settings.SavedKeys.Should().BeEmpty("nothing happens before the answer");

        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => Paths(cut).Should().Equal(Existing), Patience);
        cut.FindAll(".dlg").Should().BeEmpty();
        cut.FindAll(".gf-clean").Should().BeEmpty();
        Saved.Should().Equal(new FolderSetting(Existing, true));
        Settings.SavedKeys.Should().Equal("galleryFolders");
        Raised.Should().Be(1);
    }

    [Fact]
    public void CleanUp_OfOneFolder_AsksInTheSingular()
    {
        Listed(new(Existing, true), new(Missing, true));
        var cut = RenderSection();

        OpenCleanUp(cut);

        cut.Find(".dlg h3").TextContent.Should().Be("Remove 1 folder from the list?");
        cut.Find(".dlg-body p").TextContent.Should().Be("This folder no longer exists:");
        cut.FindAll(".gf-gone-list li").Select(li => li.TextContent).Should().Equal(Missing);
    }

    [Fact]
    public void CleanUp_Cancelled_KeepsThem()
    {
        Listed(new(Missing, true), new(MissingToo, true));
        var cut = RenderSection();

        OpenCleanUp(cut);
        Do(cut, () => cut.Find(".dlg-cancel").Click());

        cut.FindAll(".dlg").Should().BeEmpty();
        Paths(cut).Should().Equal(Missing, MissingToo);
        Settings.SavedKeys.Should().BeEmpty();
        Raised.Should().Be(0);
    }

    [Fact]
    public void CleanUp_AFolderThatCameBackMeanwhile_Stays()
    {
        Listed(new(Missing, true), new(MissingToo, true));
        var cut = RenderSection();
        OpenCleanUp(cut);

        Directory.CreateDirectory(Missing);
        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => Paths(cut).Should().Equal(Missing), Patience);
        cut.WaitForAssertion(() => cut.FindAll(".fl-gone").Should().BeEmpty("it was looked at again"), Patience);
        Saved.Should().Equal(new FolderSetting(Missing, true));
        cut.FindAll(".li-error").Should().BeEmpty();
        Raised.Should().Be(1);
    }

    [Fact]
    public void CleanUp_WhenEveryFolderCameBack_SavesNothing()
    {
        Listed(new FolderSetting(Missing, true));
        var cut = RenderSection();
        OpenCleanUp(cut);

        Directory.CreateDirectory(Missing);
        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => cut.FindAll(".fl-gone, .gf-clean, .dlg").Should().BeEmpty(), Patience);
        Paths(cut).Should().Equal(Missing);
        Settings.SavedKeys.Should().BeEmpty();
        Raised.Should().Be(0);
    }

    // The question did not name it: it stays, though it is gone too.
    [Fact]
    public void CleanUp_AnEntryAddedMeanwhile_Stays()
    {
        Listed(new(Missing, true), new(Existing, true));
        var cut = RenderSection();
        OpenCleanUp(cut);

        Listed(new(Missing, true), new(Existing, true), new(MissingToo, true));
        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => Paths(cut).Should().Equal(Existing, MissingToo), Patience);
        Saved.Should().Equal(new FolderSetting(Existing, true), new FolderSetting(MissingToo, true));
        cut.WaitForAssertion(() => cut.Find(".gf-clean").TextContent
            .Should().Be("Remove the folders that no longer exist (1)…"), Patience);
    }

    // ---------- review round 1: the clean-up ----------

    private const string Looking = "Looking at the folders…";

    // Opens the question, holds the look and confirms.
    private void ConfirmCleanUpWhileTheLookIsHeld(IRenderedComponent<GalleryFoldersSection> cut)
    {
        OpenCleanUp(cut);
        Reachability.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Do(cut, () => cut.Find(".dlg-go").Click());
        cut.WaitForAssertion(() => cut.Find(".dlg-busy").TextContent.Should().Be(Looking), Patience);
    }

    // The dialog keeps the page behind it from being clicked: a change made there would be queued with an old place.
    [Fact]
    public void CleanUp_KeepsItsDialogOpen_WhileItLooks()
    {
        Listed(new(Missing, true), new(Existing, true));
        var cut = RenderSection();

        ConfirmCleanUpWhileTheLookIsHeld(cut);

        cut.FindAll(".gf-gone-list li").Select(li => li.TextContent).Should().Equal(Missing);
        cut.FindAll(".dlg-go").Should().BeEmpty("it was confirmed once");
        Do(cut, () => Row(cut, Existing).QuerySelector(".fl-remove")!.Click());
        cut.Find(".dlg-busy").TextContent.Should().Be(Looking, "no other question takes its place");
        Settings.SavedKeys.Should().BeEmpty();

        Reachability.Gate!.SetResult();

        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), Patience);
        Paths(cut).Should().Equal(Existing);
        Saved.Should().Equal(new FolderSetting(Existing, true));
        Raised.Should().Be(1);
    }

    [Fact]
    public void CleanUp_CancelledWhileItLooks_RemovesNothing()
    {
        Listed(new(Missing, true), new(Existing, true));
        var cut = RenderSection();
        ConfirmCleanUpWhileTheLookIsHeld(cut);

        Do(cut, () => cut.Find(".dlg-cancel").Click());

        cut.FindAll(".dlg").Should().BeEmpty();

        // The steps behind it do not wait for the look any more.
        Do(cut, () => Row(cut, Existing).QuerySelector(".fl-on")!.Change(false));
        cut.WaitForAssertion(() => Saved.Should().Equal(new FolderSetting(Missing, true), new FolderSetting(Existing, false)), Patience);

        Reachability.Gate!.SetResult();
        Thread.Sleep(200);

        Paths(cut).Should().Equal(Missing, Existing);
        Saved.Should().Equal(new FolderSetting(Missing, true), new FolderSetting(Existing, false));
        Raised.Should().Be(1, "only the switch changed something");
    }

    // The look is done and the save waits for the file, which another process holds. The real store then ends in a cancel or,
    // when it was trying its move again, in the move's own error: neither is a failure to tell.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CleanUp_CancelledDuringItsSave_RemovesNothing_AndSaysNothing(bool theStoreThrowsItsOwnError)
    {
        Listed(new(Missing, true), new(Existing, true));
        var cut = RenderSection();
        Settings.CancelledSaveError = theStoreThrowsItsOwnError ? new IOException("the file is in use") : null;
        Settings.SaveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        OpenCleanUp(cut);
        Do(cut, () => cut.Find(".dlg-go").Click());
        Until(() => Settings.SavesAtTheGate == 1);

        Do(cut, () => cut.Find(".dlg-cancel").Click());
        Settings.SaveGate.SetResult();
        Thread.Sleep(200);

        cut.FindAll(".dlg").Should().BeEmpty();
        cut.FindAll(".li-error").Should().BeEmpty();
        Paths(cut).Should().Equal(Missing, Existing);
        Saved.Should().Equal(new FolderSetting(Missing, true), new FolderSetting(Existing, true));
        Settings.SavedKeys.Should().BeEmpty();
        Raised.Should().Be(0);
    }

    // The page is covered by the dialog. Should a click get through all the same, it is not queued behind the clean-up.
    [Fact]
    public void CleanUp_WhileItLooks_TakesNoOtherChange()
    {
        Directory.CreateDirectory(Second);
        Listed(new(Missing, true), new(Existing, true));
        var cut = RenderSection();
        ConfirmCleanUpWhileTheLookIsHeld(cut);
        var generation = cut.FindComponent<FolderList>().Instance.Generation;
        Shell.PickedFolder = Second;

        Do(cut, () => Row(cut, Existing).QuerySelector(".fl-on")!.Change(false));
        Do(cut, () => cut.Find(".gf-add").Click());

        cut.FindComponent<FolderList>().Instance.Generation.Should().NotBe(generation, "the browser flipped the checkbox");
        Shell.FolderPickCalls.Should().Be(0);

        Reachability.Gate!.SetResult();
        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), Patience);
        Thread.Sleep(200);

        Saved.Should().Equal(new FolderSetting(Existing, true));
        Settings.SavedKeys.Should().Equal("galleryFolders");
    }

    // Another folder went while the question was open, so the button behind it counts two. The dialog goes on naming the one
    // that was confirmed.
    [Fact]
    public void CleanUp_WhileItLooks_IsNotAskedAgain()
    {
        Directory.CreateDirectory(Second);
        Listed(new(Missing, true), new(Second, true));
        var cut = RenderSection();
        OpenCleanUp(cut);
        Directory.Delete(Second);
        Do(cut, () => Services.GetRequiredService<WindowFocus>().RaiseReturned());
        cut.WaitForAssertion(() => cut.Find(".gf-clean").TextContent.Should().EndWith("(2)…"), Patience);
        Reachability.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Do(cut, () => cut.Find(".dlg-go").Click());

        Do(cut, () => cut.Find(".gf-clean").Click());

        cut.Find(".dlg-busy").TextContent.Should().Be(Looking);
        cut.FindAll(".gf-gone-list li").Select(li => li.TextContent).Should().Equal(Missing);
        Reachability.Gate.SetResult();
        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty(), Patience);
        Saved.Should().Equal(new FolderSetting(Second, true));
    }

    // The cancelled clean-up still waits behind a slow save. When its turn comes, it must not close the question that was
    // opened after it.
    [Fact]
    public void CleanUp_CancelledBeforeItsTurn_LeavesTheNextQuestionAlone()
    {
        Listed(new(Missing, true), new(Existing, true));
        var cut = RenderSection();
        Settings.SaveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Do(cut, () => Row(cut, Existing).QuerySelector(".fl-on")!.Change(false));
        OpenCleanUp(cut);
        Do(cut, () => cut.Find(".dlg-go").Click());
        cut.Find(".dlg-busy").TextContent.Should().Be(Looking);

        Do(cut, () => cut.Find(".dlg-cancel").Click());
        OpenCleanUp(cut);
        Settings.SaveGate.SetResult();
        cut.WaitForAssertion(() => Saved.Should().Equal(new FolderSetting(Missing, true), new FolderSetting(Existing, false)), Patience);
        Thread.Sleep(200);

        cut.Find(".dlg h3").TextContent.Should().Be("Remove 1 folder from the list?");
        cut.FindAll(".dlg-busy").Should().BeEmpty();
        Settings.SavedKeys.Should().Equal("galleryFolders");
    }

    [Fact]
    public async Task CleanUp_Confirmed_IsSaved_AlsoWhenThePageIsLeft()
    {
        Listed(new(Missing, true), new(Existing, true));
        var cut = RenderSection();
        ConfirmCleanUpWhileTheLookIsHeld(cut);

        await DisposeComponentsAsync();
        Reachability.Gate!.SetResult();

        Until(() => Raised == 1);
        Saved.Should().Equal(new FolderSetting(Existing, true));
    }

    [Fact]
    public void CleanUp_ASaveThatFails_ClosesTheDialog_AndSaysWhy()
    {
        Listed(new FolderSetting(Missing, true));
        var cut = RenderSection();
        OpenCleanUp(cut);
        Settings.SaveError = new InvalidDataException("the file is broken");

        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => cut.Find(".li-error").TextContent
            .Should().Be("The settings could not be saved: the file is broken"), Patience);
        cut.FindAll(".dlg").Should().BeEmpty();
        Paths(cut).Should().Equal(Missing);
        Raised.Should().Be(0);
    }

    // The question named the gone folder at the first place. That place now holds the other folder, which was never named, and
    // the gone one stands where the question did not name it: both stay, and the button offers the gone one again.
    [Fact]
    public void CleanUp_TheListShiftedMeanwhile_RemovesOnlyTheNamedFolder()
    {
        Listed(new(Missing, true), new(Existing, true));
        var cut = RenderSection();
        OpenCleanUp(cut);

        Listed(new(Existing, true), new(Missing, true));
        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => Paths(cut).Should().Equal(Existing, Missing), Patience);
        cut.WaitForAssertion(() => cut.FindAll(".gf-clean").Should().ContainSingle(), Patience);
        cut.FindAll(".dlg").Should().BeEmpty();
        Settings.SavedKeys.Should().BeEmpty();
        Raised.Should().Be(0);
    }

    [Fact]
    public void CleanUp_TheSameGoneFolderListedTwice_RemovesBoth()
    {
        Listed(new(Missing, true), new(Existing, true), new(Missing, false));
        var cut = RenderSection();

        OpenCleanUp(cut);
        cut.FindAll(".gf-gone-list li").Select(li => li.TextContent).Should().Equal(Missing, Missing);
        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => Paths(cut).Should().Equal(Existing), Patience);
        Saved.Should().Equal(new FolderSetting(Existing, true));
        Raised.Should().Be(1);
    }

    [Fact]
    public void OnlyOneOfTheTwoQuestions_IsOpen()
    {
        Listed(new(Missing, true), new(Existing, true));
        var cut = RenderSection();
        OpenCleanUp(cut);

        Do(cut, () => Row(cut, Existing).QuerySelector(".fl-remove")!.Click());
        cut.Find(".dlg h3").TextContent.Should().Be("Remove this folder from the list?");
        cut.FindAll(".dlg").Should().ContainSingle();

        Do(cut, () => cut.Find(".gf-clean").Click());
        cut.Find(".dlg h3").TextContent.Should().Be("Remove 1 folder from the list?");
        cut.FindAll(".dlg").Should().ContainSingle();
    }

    [Fact]
    public void AnEmptyEntry_IsNeverCountedAsGone_AndCanBeRemoved()
    {
        Listed(new("", true), new(Missing, true));
        var cut = RenderSection();

        cut.WaitForAssertion(() => cut.Find(".gf-clean").TextContent
            .Should().Be("Remove the folders that no longer exist (1)…"), Patience);
        Paths(cut).Should().Equal("(empty entry)", Missing);
        cut.FindAll(".fl-row")[0].QuerySelector(".fl-gone").Should().BeNull();

        Do(cut, () => cut.FindAll(".fl-remove")[0].Click());
        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => Paths(cut).Should().Equal(Missing), Patience);
        Saved.Should().Equal(new FolderSetting(Missing, true));
    }

    // ---------- the file and the page ----------

    [Fact]
    public void ASaveThatFails_SaysWhy_AndShowsTheOldState()
    {
        Listed(new FolderSetting(Existing, true));
        var cut = RenderSection();
        Settings.SaveError = new InvalidDataException("the file is broken");

        Do(cut, () => cut.Find(".fl-on").Change(false));

        cut.WaitForAssertion(() => cut.Find(".li-error").TextContent
            .Should().Be("The settings could not be saved: the file is broken"), Patience);
        cut.Find(".fl-on").HasAttribute("checked").Should().BeTrue();
        cut.FindComponent<FolderList>().Instance.Generation.Should().Be(1, "the checkbox is drawn anew");
        Raised.Should().Be(0);
    }

    // The page opened on a file without folders; the import then wrote two. An add must not write them away.
    [Fact]
    public void AnImportAfterTheSectionOpened_IsNotLostByAnAdd()
    {
        var cut = RenderSection();
        cut.FindAll(".fl-row").Should().BeEmpty();
        Directory.CreateDirectory(Second);
        Listed(new(@"X:\Imported\A", true), new(@"X:\Imported\B", true));
        Shell.PickedFolder = Second;

        Do(cut, () => cut.Find(".gf-add").Click());

        cut.WaitForAssertion(() => Paths(cut).Should().Equal(@"X:\Imported\A", @"X:\Imported\B", Second), Patience);
        Saved.Should().Equal(
            new FolderSetting(@"X:\Imported\A", true), new FolderSetting(@"X:\Imported\B", true), new FolderSetting(Second, true));
    }

    [Fact]
    public void AnImport_ShowsItsFoldersWithoutAReload()
    {
        var cut = RenderSection();

        Listed(new FolderSetting(Existing, true));
        Import.Publish(new ImportProgress(ImportPhase.ImportingLoras, 0, 10, null));

        cut.WaitForAssertion(() => Paths(cut).Should().Equal(Existing), Patience);
    }

    [Fact]
    public void TheWindowReturning_ReadsTheSettingsAgain()
    {
        var cut = RenderSection();

        Listed(new FolderSetting(Existing, true));
        Do(cut, () => Services.GetRequiredService<WindowFocus>().RaiseReturned());

        cut.WaitForAssertion(() => Paths(cut).Should().Equal(Existing), Patience);
    }

    [Fact]
    public void AChangeRaisedElsewhere_ReadsTheSettingsAgain()
    {
        var cut = RenderSection();

        Listed(new FolderSetting(Existing, true));
        GalleryFolderChanges.Raise();

        cut.WaitForAssertion(() => Paths(cut).Should().Equal(Existing), Patience);
    }

    // ---------- review round 1: the queue of changes ----------

    private static void Until(Func<bool> condition) =>
        SpinWait.SpinUntil(condition, Patience).Should().BeTrue("the change must arrive in the settings");

    [Fact]
    public void TwoQuickChanges_AreBothSaved()
    {
        Directory.CreateDirectory(Second);
        Listed(new(Existing, true), new(Second, true));
        var cut = RenderSection();
        Settings.SaveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // The second change comes while the first is still being written.
        Do(cut, () => Row(cut, Existing).QuerySelector(".fl-on")!.Change(false));
        Do(cut, () => Row(cut, Second).QuerySelector(".fl-on")!.Change(false));
        Settings.SaveGate.SetResult();

        cut.WaitForAssertion(() => Saved.Should().Equal(new FolderSetting(Existing, false), new FolderSetting(Second, false)), Patience);
        cut.WaitForAssertion(() => cut.FindAll(".fl-on[checked]").Should().BeEmpty(), Patience);
        Settings.SavedKeys.Should().Equal("galleryFolders", "galleryFolders");
        Raised.Should().Be(2);
    }

    // The look at the folders may hang for seconds on a dead network drive: a change behind it is not held up, and one that
    // waits for the save before it is still saved when the page is left.
    [Fact]
    public async Task AChangeQueuedBehindASlowFolderCheck_IsSaved_AlsoWhenThePageIsLeft()
    {
        Directory.CreateDirectory(Second);
        Listed(new(Existing, true), new(Second, true));
        Reachability.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cut = RenderSection();

        Settings.SaveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Do(cut, () => cut.FindAll(".fl-on")[0].Change(false));
        Do(cut, () => cut.FindAll(".fl-on")[1].Change(false));
        await DisposeComponentsAsync();
        Settings.SaveGate.SetResult();

        Until(() => Saved![1].Enabled == false && Raised == 2);
        Saved.Should().Equal(new FolderSetting(Existing, false), new FolderSetting(Second, false));
        Reachability.Gate.SetResult();
    }

    // As above with the page still open: the look the first change starts does not hold the second one.
    [Fact]
    public void ASave_DoesNotWaitForTheLook()
    {
        Listed(new FolderSetting(Existing, true));
        Reachability.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cut = RenderSection();

        Do(cut, () => cut.Find(".fl-on").Change(false));
        cut.WaitForAssertion(() => Saved.Should().Equal(new FolderSetting(Existing, false)), Patience);
        Do(cut, () => cut.Find(".fl-on").Change(true));

        cut.WaitForAssertion(() => Saved.Should().Equal(new FolderSetting(Existing, true)), Patience);
        Raised.Should().Be(2);
        Reachability.Gate.SetResult();
    }

    // A change made by a section that was left lands after the section was opened again: the new one shows it.
    [Fact]
    public async Task AnEditThatLandsAfterTheSectionWasOpenedAgain_Shows()
    {
        Directory.CreateDirectory(Second);
        Listed(new(Existing, true), new(Second, true));
        var first = RenderSection();
        Settings.SaveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Do(first, () => first.FindAll(".fl-on")[0].Change(false));
        await DisposeComponentsAsync();

        var again = RenderSection();
        again.FindAll(".fl-on")[0].HasAttribute("checked").Should().BeTrue("the change has not landed yet");
        Settings.SaveGate.SetResult();

        again.WaitForAssertion(() => again.FindAll(".fl-on")[0].HasAttribute("checked").Should().BeFalse(), Patience);
    }

    [Fact]
    public void OneFolderListedTwice_OnlyTheClickedRowChanges()
    {
        Listed(new(Existing, true), new(Existing, true));
        var cut = RenderSection();

        Do(cut, () => cut.FindAll(".fl-on")[1].Change(false));

        cut.WaitForAssertion(() => cut.FindAll(".fl-on")[1].HasAttribute("checked").Should().BeFalse(), Patience);
        Saved.Should().Equal(new FolderSetting(Existing, true), new FolderSetting(Existing, false));
        cut.FindAll(".fl-on")[0].HasAttribute("checked").Should().BeTrue();

        Do(cut, () => cut.FindAll(".fl-remove")[0].Click());
        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => cut.FindAll(".fl-row").Should().ContainSingle(), Patience);
        Saved.Should().Equal(new FolderSetting(Existing, false));
    }

    // The clicked place holds another folder in the file by now: neither the switch nor the ✕ touches it, and the page shows
    // the list as it is now.
    [Fact]
    public void ARowThatChangedMeanwhile_IsLeftAlone()
    {
        Directory.CreateDirectory(Second);
        Listed(new(Missing, true), new(Existing, true));
        var cut = RenderSection();

        Listed(new(Missing, true), new(Second, true));
        Do(cut, () => cut.FindAll(".fl-on")[1].Change(false));
        cut.WaitForAssertion(() => Paths(cut).Should().Equal(Missing, Second), Patience);
        Saved.Should().Equal(new FolderSetting(Missing, true), new FolderSetting(Second, true));

        Do(cut, () => cut.FindAll(".fl-remove")[1].Click());
        Listed(new(Missing, true), new(Existing, true));
        Do(cut, () => cut.Find(".dlg-go").Click());
        cut.WaitForAssertion(() => Paths(cut).Should().Equal(Missing, Existing), Patience);
        Saved.Should().Equal(new FolderSetting(Missing, true), new FolderSetting(Existing, true));

        Settings.SavedKeys.Should().BeEmpty();
        Raised.Should().Be(0);
    }

    // The browser flipped the clicked checkbox by itself. Drawn the same as before, it would keep that look: it has to be a
    // new element, which FolderList makes for a new generation (the checkbox's key). bunit parses the markup anew on every
    // render, so an element here cannot tell; the generation can.
    [Fact]
    public void ASwitchThatChangedNothing_DrawsTheCheckboxesAnew()
    {
        Directory.CreateDirectory(Second);
        Listed(new FolderSetting(Existing, true));
        var cut = RenderSection();
        var generation = cut.FindComponent<FolderList>().Instance.Generation;

        Listed(new FolderSetting(Second, true));
        Do(cut, () => cut.FindAll(".fl-on")[0].Change(false));

        cut.WaitForAssertion(() => Paths(cut).Should().Equal(Second), Patience);
        cut.Find(".fl-on").HasAttribute("checked").Should().BeTrue("the file says so");
        cut.FindComponent<FolderList>().Instance.Generation.Should().NotBe(generation);
    }

    // Two looks at once, the first held by a dead drive: it knows nothing of the folder the second one found gone.
    [Fact]
    public void AnOlderLook_NeverOverwritesANewerOne()
    {
        Listed(new FolderSetting(Existing, true));
        var held = Reachability.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cut = RenderSection();

        Reachability.Gate = null;
        Listed(new(Existing, true), new(Missing, true));
        Do(cut, () => Services.GetRequiredService<WindowFocus>().RaiseReturned());
        cut.WaitForAssertion(() => cut.FindAll(".gf-clean").Should().ContainSingle(), Patience);

        held.SetResult();
        Thread.Sleep(200);

        cut.FindAll(".gf-clean").Should().ContainSingle();
        Row(cut, Missing).QuerySelector(".fl-gone")!.TextContent.Should().Be(NoLongerExists);
    }

    // Its own change raises the signal too, and it does not listen to itself: no read at all. The change of another instance
    // is read (AChangeRaisedElsewhere_ReadsTheSettingsAgain).
    [Fact]
    public void ItsOwnChange_DoesNotReadInALoop()
    {
        Listed(new FolderSetting(Existing, true));
        var cut = RenderSection();
        var loads = Settings.LoadCalls;

        Do(cut, () => cut.Find(".fl-on").Change(false));
        cut.WaitForAssertion(() => Raised.Should().Be(1), Patience);
        Thread.Sleep(200);

        Settings.LoadCalls.Should().Be(loads);
    }
}
