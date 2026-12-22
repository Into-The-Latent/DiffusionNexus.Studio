using Bunit;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Electron.Components.Pages.Settings;
using DiffusionNexus.Studio.Electron.Services;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Settings;

/// <summary>Settings, "Gallery folders" (#73): the list, and the clean-up of the folders that no longer exist.</summary>
public class GalleryFoldersSectionTests : SettingsSectionContext
{
    private const string NoLongerExists = "This folder no longer exists";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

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

    // Its own change raises the signal too; that reads at most once more, never again and again.
    [Fact]
    public void ItsOwnChange_DoesNotReadInALoop()
    {
        Listed(new FolderSetting(Existing, true));
        var cut = RenderSection();
        var loads = Settings.LoadCalls;

        Do(cut, () => cut.Find(".fl-on").Change(false));
        cut.WaitForAssertion(() => Raised.Should().Be(1), Patience);
        Thread.Sleep(200);

        Settings.LoadCalls.Should().BeLessThanOrEqualTo(loads + 1);
    }
}
