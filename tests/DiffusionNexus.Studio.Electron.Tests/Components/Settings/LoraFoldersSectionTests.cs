using Bunit;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Electron.Components.Pages.Settings;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Settings;

/// <summary>Settings, "LoRA folders" (#42): the list, the folder downloads go to, and the subfolder ticks.</summary>
public class LoraFoldersSectionTests : SettingsSectionContext
{
    private static readonly TimeSpan Patience = PatientWaits.Guard;

    // Raised on the renderer's thread, or on whatever thread a save ends on after the page was left: counted safely.
    private int _raised;

    public LoraFoldersSectionTests() => FolderChanges.Changed += () => Interlocked.Increment(ref _raised);

    private int Raised => Volatile.Read(ref _raised);

    private void Listed(string? chosen, params FolderSetting[] folders) =>
        Settings.Settings = new StudioSettings(UpdateChannel.Stable, LoraDownloadFolder: chosen)
        {
            Imported = ImportedSettings.None with { LoraFolders = folders },
        };

    private IRenderedComponent<LoraFoldersSection> RenderSection()
    {
        var cut = Render<LoraFoldersSection>();
        cut.WaitForAssertion(() => cut.FindAll(".li-loading").Should().BeEmpty(), Patience);
        return cut;
    }

    private static IReadOnlyList<string> Paths(IRenderedComponent<LoraFoldersSection> cut) =>
        [.. cut.FindAll(".fl-row .li-path").Select(p => p.TextContent)];

    private static AngleSharp.Dom.IElement Row(IRenderedComponent<LoraFoldersSection> cut, string path) =>
        cut.FindAll(".fl-row").Single(r => r.QuerySelector(".li-path")!.TextContent == path);

    private string Second => Path.Combine(Path.GetDirectoryName(Existing)!, "Second");

    [Fact]
    public void ShowsTheFolders_InOrder_WithTheDownloadMark()
    {
        Directory.CreateDirectory(Second);
        Listed(Second, new(Existing, true), new(Second, true));

        var cut = RenderSection();

        Paths(cut).Should().Equal(Existing, Second);
        Row(cut, Second).QuerySelector(".fl-mark")!.TextContent.Should().Be("Downloads go here");
        Row(cut, Existing).QuerySelector(".fl-use")!.TextContent.Should().Be("Use for downloads");
        Row(cut, Existing).QuerySelector(".fl-mark").Should().BeNull();
        cut.FindAll(".fl-remove").Should().AllSatisfy(b => b.GetAttribute("title").Should().Be("Remove from the list (no file is deleted)"));
        cut.FindAll(".fl-on").Should().AllSatisfy(b => b.HasAttribute("checked").Should().BeTrue());
    }

    [Fact]
    public void NoFolders_SaysSo()
    {
        var cut = RenderSection();

        cut.FindAll(".fl-row").Should().BeEmpty();
        cut.FindAll(".lf-none").Select(p => p.TextContent).Should().Equal(
            "No folder for downloads yet.", "No folder listed: the LoRA Viewer shows every LoRA of the library.");
        cut.FindAll(".lf-example").Should().BeEmpty();
    }

    [Fact]
    public void NoEnabledFolder_SaysNoDownloadFolder()
    {
        Listed(null, new FolderSetting(Existing, false));

        var cut = RenderSection();

        cut.FindAll(".lf-none").Select(p => p.TextContent).Should().Equal("No folder for downloads yet.");
        cut.FindAll(".fl-mark").Should().BeEmpty();
        cut.FindAll(".fl-use").Should().BeEmpty("only an enabled folder can take the downloads");
    }

    [Fact]
    public void Add_SavesTheFolder_Enabled_AndRaisesTheChange()
    {
        Listed(null, new FolderSetting(Existing, true));
        Directory.CreateDirectory(Second);
        var cut = RenderSection();
        Shell.PickedFolder = Second;

        Do(cut, () => cut.Find(".lf-add").Click());

        cut.WaitForAssertion(() => Paths(cut).Should().Equal(Existing, Second), Patience);
        Settings.Settings.Imported.LoraFolders.Should().Equal(new FolderSetting(Existing, true), new FolderSetting(Second, true));
        Raised.Should().Be(1);
    }

    [Fact]
    public void Add_Cancelled_ChangesNothing()
    {
        Listed(null, new FolderSetting(Existing, true));
        var cut = RenderSection();

        Do(cut, () => cut.Find(".lf-add").Click());

        Shell.FolderPickCalls.Should().Be(1);
        Settings.SavedKeys.Should().BeEmpty();
        Paths(cut).Should().Equal(Existing);
        Raised.Should().Be(0);
    }

    [Fact]
    public void Add_TheSameFolderInAnotherSpelling_IsRefused()
    {
        Listed(null, new FolderSetting(@"E:\AI\Loras", true));
        var cut = RenderSection();
        Shell.PickedFolder = "e:/ai/loras/";

        Do(cut, () => cut.Find(".lf-add").Click());

        cut.WaitForAssertion(() => cut.Find(".li-error").TextContent.Should().Be("This folder is already in the list."), Patience);
        Settings.SavedKeys.Should().BeEmpty();
        Paths(cut).Should().Equal(@"E:\AI\Loras");
        Raised.Should().Be(0);
    }

    [Fact]
    public void Add_InsideAListedFolder_IsRefused()
    {
        Listed(null, new FolderSetting(@"E:\AI\Loras", true));
        var cut = RenderSection();
        Shell.PickedFolder = @"E:\AI\Loras\SDXL";

        Do(cut, () => cut.Find(".lf-add").Click());

        cut.WaitForAssertion(() => cut.Find(".li-error").TextContent
            .Should().Be(@"This folder is inside E:\AI\Loras, which is already in the list."), Patience);
        Settings.SavedKeys.Should().BeEmpty();
    }

    [Fact]
    public void SwitchOff_SavesIt_AndTheMarkMoves()
    {
        Directory.CreateDirectory(Second);
        Listed(Existing, new(Existing, true), new(Second, true));
        var cut = RenderSection();

        Do(cut, () => Row(cut, Existing).QuerySelector(".fl-on")!.Change(false));

        cut.WaitForAssertion(() => Row(cut, Second).QuerySelector(".fl-mark").Should().NotBeNull(), Patience);
        Settings.Settings.Imported.LoraFolders.Should().Equal(new FolderSetting(Existing, false), new FolderSetting(Second, true));
        Settings.Settings.LoraDownloadFolder.Should().Be(Existing, "the choice stays; the mark moves by itself");
        Row(cut, Existing).QuerySelector(".fl-on")!.HasAttribute("checked").Should().BeFalse();
        cut.FindAll(".li-error").Should().BeEmpty();
        Raised.Should().Be(1);
    }

    [Fact]
    public void UseForDownloads_SavesTheChoice()
    {
        Directory.CreateDirectory(Second);
        Listed(null, new(Existing, true), new(Second, true));
        var cut = RenderSection();

        Do(cut, () => Row(cut, Second).QuerySelector(".fl-use")!.Click());

        cut.WaitForAssertion(() => Row(cut, Second).QuerySelector(".fl-mark").Should().NotBeNull(), Patience);
        Settings.Settings.LoraDownloadFolder.Should().Be(Second);
        Settings.SavedKeys.Should().Equal("loraDownloadFolder");
        Raised.Should().Be(0, "the list itself did not change");
    }

    [Fact]
    public void Remove_Asks_ThenRemovesTheEntry()
    {
        Directory.CreateDirectory(Second);
        Listed(null, new(Existing, true), new(Second, true));
        var cut = RenderSection();

        Do(cut, () => Row(cut, Existing).QuerySelector(".fl-remove")!.Click());

        cut.Find(".dlg h3").TextContent.Should().Be("Remove this folder from the list?");
        cut.Find(".dlg-body").TextContent.Should().Contain("The LoRAs in it no longer show in the LoRA Viewer. No file is deleted.");
        cut.Find(".dlg-go").TextContent.Should().Be("Remove");
        Settings.SavedKeys.Should().BeEmpty("nothing happens before the answer");

        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => Paths(cut).Should().Equal(Second), Patience);
        cut.FindAll(".dlg").Should().BeEmpty();
        Settings.Settings.Imported.LoraFolders.Should().Equal(new FolderSetting(Second, true));
        Directory.Exists(Existing).Should().BeTrue("no file is deleted");
        Raised.Should().Be(1);
    }

    [Fact]
    public void Remove_TheLastFolder_LeavesAnEmptyList()
    {
        Listed(null, new FolderSetting(Existing, true));
        var cut = RenderSection();

        Do(cut, () => cut.Find(".fl-remove").Click());
        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => cut.FindAll(".fl-row").Should().BeEmpty(), Patience);
        Settings.Settings.Imported.LoraFolders.Should().NotBeNull().And.BeEmpty();
    }

    [Fact]
    public void Remove_Cancelled_KeepsIt()
    {
        Listed(null, new FolderSetting(Existing, true));
        var cut = RenderSection();

        Do(cut, () => cut.Find(".fl-remove").Click());
        Do(cut, () => cut.Find(".dlg-cancel").Click());

        cut.FindAll(".dlg").Should().BeEmpty();
        Paths(cut).Should().Equal(Existing);
        Settings.SavedKeys.Should().BeEmpty();
        Raised.Should().Be(0);
    }

    [Fact]
    public void AFolderThatIsNotThere_SaysNotReachable_AndStays()
    {
        Listed(Missing, new(Missing, true), new(Existing, true));

        var cut = RenderSection();

        cut.WaitForAssertion(() => Row(cut, Missing).QuerySelector(".fl-gone")!.TextContent.Should().Be("Not reachable right now"), Patience);
        Row(cut, Missing).QuerySelector(".fl-mark").Should().NotBeNull("it keeps its mark");
        Row(cut, Existing).QuerySelector(".fl-gone").Should().BeNull();
        Paths(cut).Should().Equal(Missing, Existing);
    }

    [Fact]
    public void AFolderThatComesBack_IsLookedAtAgain_WhenTheWindowReturns()
    {
        Listed(null, new FolderSetting(Missing, true));
        var cut = RenderSection();
        cut.WaitForAssertion(() => cut.FindAll(".fl-gone").Should().ContainSingle(), Patience);

        Directory.CreateDirectory(Missing);
        Do(cut, () => Services.GetRequiredService<WindowFocus>().RaiseReturned());

        cut.WaitForAssertion(() => cut.FindAll(".fl-gone").Should().BeEmpty(), Patience);
    }

    [Fact]
    public void SortTicks_SaveOnChange_AndTheExampleFollows()
    {
        Listed(null, new FolderSetting(Existing, true));
        var cut = RenderSection();

        cut.Find(".lf-example").TextContent.Should().Be($@"Example: {Existing}\Krea 2\Style\example.safetensors");
        cut.Find(".lf-by-base").HasAttribute("checked").Should().BeTrue();
        cut.Find(".lf-by-category").HasAttribute("checked").Should().BeTrue();

        Do(cut, () => cut.Find(".lf-by-category").Change(false));

        cut.WaitForAssertion(() => cut.Find(".lf-example").TextContent
            .Should().Be($@"Example: {Existing}\Krea 2\example.safetensors"), Patience);
        (Settings.Settings.LoraSortByBaseModel, Settings.Settings.LoraSortByCategory).Should().Be((true, false));

        Do(cut, () => cut.Find(".lf-by-base").Change(false));

        cut.WaitForAssertion(() => cut.Find(".lf-example").TextContent
            .Should().Be($@"Example: {Existing}\example.safetensors"), Patience);
        (Settings.Settings.LoraSortByBaseModel, Settings.Settings.LoraSortByCategory).Should().Be((false, false));
        Settings.SavedKeys.Should().Equal("loraSort", "loraSort");
        Raised.Should().Be(0);
    }

    [Fact]
    public void ASaveThatFails_SaysWhy_AndShowsTheOldState()
    {
        Listed(null, new FolderSetting(Existing, true));
        var cut = RenderSection();
        Settings.SaveError = new InvalidDataException("the file is broken");

        Do(cut, () => cut.Find(".fl-on").Change(false));

        cut.WaitForAssertion(() => cut.Find(".li-error").TextContent
            .Should().Be("The settings could not be saved: the file is broken"), Patience);
        cut.Find(".fl-on").HasAttribute("checked").Should().BeTrue();
        cut.Find(".fl-mark").Should().NotBeNull();
        Raised.Should().Be(0);
    }

    [Fact]
    public void TwoQuickChanges_AreBothSaved()
    {
        Directory.CreateDirectory(Second);
        Listed(null, new(Existing, true), new(Second, true));
        var cut = RenderSection();
        Settings.SaveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // The second change comes while the first is still being written.
        Do(cut, () => Row(cut, Existing).QuerySelector(".fl-on")!.Change(false));
        Do(cut, () => Row(cut, Second).QuerySelector(".fl-on")!.Change(false));
        Settings.SaveGate.SetResult();

        cut.WaitForAssertion(() => Settings.Settings.Imported.LoraFolders
            .Should().Equal(new FolderSetting(Existing, false), new FolderSetting(Second, false)), Patience);
        cut.WaitForAssertion(() => cut.FindAll(".fl-on[checked]").Should().BeEmpty(), Patience);
        Settings.SavedKeys.Should().Equal("loraFolders", "loraFolders");
        Raised.Should().Be(2);
    }

    // ---------- review round 1 ----------

    private static void Until(Func<bool> condition) =>
        SpinWait.SpinUntil(condition, Patience).Should().BeTrue("the change must arrive in the settings");

    // The page opened on a file without folders; the import then wrote two. An add must not write them away.
    [Fact]
    public void AnImportAfterTheSectionOpened_IsNotLostByAnAdd()
    {
        var cut = RenderSection();
        cut.FindAll(".fl-row").Should().BeEmpty();
        Directory.CreateDirectory(Second);
        Listed(null, new(@"X:\Imported\A", true), new(@"X:\Imported\B", true));
        Shell.PickedFolder = Second;

        Do(cut, () => cut.Find(".lf-add").Click());

        cut.WaitForAssertion(() => Paths(cut).Should().Equal(@"X:\Imported\A", @"X:\Imported\B", Second), Patience);
        Settings.Settings.Imported.LoraFolders.Should().Equal(
            new FolderSetting(@"X:\Imported\A", true), new FolderSetting(@"X:\Imported\B", true), new FolderSetting(Second, true));
    }

    [Fact]
    public void AnImport_ShowsItsFoldersWithoutAReload()
    {
        var cut = RenderSection();
        cut.FindAll(".fl-row").Should().BeEmpty();

        Listed(null, new FolderSetting(Existing, true));
        Import.Publish(new ImportProgress(ImportPhase.ImportingLoras, 0, 10, null));

        cut.WaitForAssertion(() => Paths(cut).Should().Equal(Existing), Patience);
        cut.Find(".fl-mark").TextContent.Should().Be("Downloads go here");
    }

    [Fact]
    public void TheWindowReturning_ReadsTheSettingsAgain()
    {
        var cut = RenderSection();

        Listed(null, new FolderSetting(Existing, true));
        Do(cut, () => Services.GetRequiredService<WindowFocus>().RaiseReturned());

        cut.WaitForAssertion(() => Paths(cut).Should().Equal(Existing), Patience);
    }

    // The look at the folders may hang for seconds on a dead network drive: a change behind it is not held up, and one that
    // waits for the save before it is still saved when the page is left.
    [Fact]
    public async Task AChangeQueuedBehindASlowFolderCheck_IsSaved_AlsoWhenThePageIsLeft()
    {
        Directory.CreateDirectory(Second);
        Listed(null, new(Existing, true), new(Second, true));
        Reachability.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cut = RenderSection();

        // The first change is being written while the second waits behind it; then the page goes. The look at the folders
        // stays held all the while.
        Settings.SaveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Do(cut, () => cut.FindAll(".fl-on")[0].Change(false));
        Do(cut, () => cut.FindAll(".fl-on")[1].Change(false));
        await DisposeComponentsAsync();
        Settings.SaveGate.SetResult();

        // Review round 2: the count is raised a moment after the save, on another thread: waited for together.
        Until(() => Settings.Settings.Imported.LoraFolders![1].Enabled == false && Raised == 2);
        Settings.Settings.Imported.LoraFolders.Should().Equal(new FolderSetting(Existing, false), new FolderSetting(Second, false));
        Reachability.Gate.SetResult();
    }

    [Fact]
    public void OneFolderListedTwice_OnlyTheClickedRowChanges()
    {
        Listed(null, new(Existing, true), new(Existing, true));
        var cut = RenderSection();

        Do(cut, () => cut.FindAll(".fl-on")[1].Change(false));

        cut.WaitForAssertion(() => cut.FindAll(".fl-on")[1].HasAttribute("checked").Should().BeFalse(), Patience);
        Settings.Settings.Imported.LoraFolders.Should().Equal(new FolderSetting(Existing, true), new FolderSetting(Existing, false));
        cut.FindAll(".fl-on")[0].HasAttribute("checked").Should().BeTrue();

        Do(cut, () => cut.FindAll(".fl-remove")[0].Click());
        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => cut.FindAll(".fl-row").Should().ContainSingle(), Patience);
        Settings.Settings.Imported.LoraFolders.Should().Equal(new FolderSetting(Existing, false));
    }

    // A row whose entry changed in the file meanwhile is not changed: the page shows the list as it is now.
    [Fact]
    public void ARowThatChangedMeanwhile_IsLeftAlone()
    {
        Directory.CreateDirectory(Second);
        Listed(null, new(Existing, true), new(Second, true));
        var cut = RenderSection();
        Listed(null, new FolderSetting(Second, true));

        Do(cut, () => cut.FindAll(".fl-on")[1].Change(false));

        cut.WaitForAssertion(() => Paths(cut).Should().Equal(Second), Patience);
        Settings.Settings.Imported.LoraFolders.Should().Equal(new FolderSetting(Second, true));
        Raised.Should().Be(0);
    }

    [Fact]
    public void AnEmptyEntry_DoesNotBlockOtherChanges_AndCanBeRemoved()
    {
        Listed(null, new("", true), new(Existing, true));
        var cut = RenderSection();

        Paths(cut).Should().Equal("(empty entry)", Existing);
        cut.FindAll(".fl-row")[0].QuerySelector(".fl-gone").Should().BeNull();

        Do(cut, () => cut.FindAll(".fl-on")[1].Change(false));

        cut.WaitForAssertion(() => Settings.Settings.Imported.LoraFolders
            .Should().Equal(new FolderSetting("", true), new FolderSetting(Existing, false)), Patience);
        cut.FindAll(".li-error").Should().BeEmpty();

        Do(cut, () => cut.FindAll(".fl-remove")[0].Click());
        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => Paths(cut).Should().Equal(Existing), Patience);
        Settings.Settings.Imported.LoraFolders.Should().Equal(new FolderSetting(Existing, false));
    }

    // ---------- review round 2 ----------

    // An empty entry is never the download folder, neither chosen nor as the first enabled one.
    [Fact]
    public void AnEmptyEntry_NeverTakesTheDownloads()
    {
        Listed("", new("", true), new(Existing, true));

        var cut = RenderSection();

        cut.FindAll(".fl-row")[0].QuerySelector(".fl-mark").Should().BeNull();
        cut.FindAll(".fl-row")[0].QuerySelector(".fl-use").Should().BeNull();
        cut.FindAll(".fl-row")[1].QuerySelector(".fl-mark")!.TextContent.Should().Be("Downloads go here");
        cut.Find(".lf-example").TextContent.Should().Be($@"Example: {Existing}\Krea 2\Style\example.safetensors");
    }

    [Fact]
    public void OnlyEmptyEntriesEnabled_SaysNoDownloadFolder()
    {
        Listed(null, new("", true), new(Existing, false));

        var cut = RenderSection();

        cut.FindAll(".fl-mark").Should().BeEmpty();
        cut.FindAll(".lf-none").Select(p => p.TextContent).Should().Equal("No folder for downloads yet.");
        cut.FindAll(".lf-example").Should().BeEmpty();
    }

    // A change made by a section that was left lands after the section was opened again: the new one shows it.
    [Fact]
    public async Task AnEditThatLandsAfterTheSectionWasOpenedAgain_Shows()
    {
        Directory.CreateDirectory(Second);
        Listed(null, new(Existing, true), new(Second, true));
        var first = RenderSection();
        Settings.SaveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Do(first, () => first.FindAll(".fl-on")[0].Change(false));
        await DisposeComponentsAsync();

        var again = RenderSection();
        again.FindAll(".fl-on")[0].HasAttribute("checked").Should().BeTrue("the change has not landed yet");
        Settings.SaveGate.SetResult();

        again.WaitForAssertion(() => again.FindAll(".fl-on")[0].HasAttribute("checked").Should().BeFalse(), Patience);
    }

    // Its own change raises the signal too; that reads at most once more, never again and again.
    [Fact]
    public void ItsOwnChange_DoesNotReadInALoop()
    {
        Listed(null, new FolderSetting(Existing, true));
        var cut = RenderSection();
        var loads = Settings.LoadCalls;

        Do(cut, () => cut.Find(".fl-on").Change(false));
        cut.WaitForAssertion(() => Raised.Should().Be(1), Patience);
        Thread.Sleep(200);

        Settings.LoadCalls.Should().BeLessThanOrEqualTo(loads + 1);
    }
}
