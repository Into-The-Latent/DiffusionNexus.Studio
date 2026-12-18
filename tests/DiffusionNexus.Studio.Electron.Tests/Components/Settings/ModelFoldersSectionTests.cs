using Bunit;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Electron.Components.Pages.Settings;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Settings;

/// <summary>Settings, "Model folders" (#42): the same rows as the LoRA folders, the default folder takes the downloads.</summary>
public class ModelFoldersSectionTests : SettingsSectionContext
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private int _raised;

    public ModelFoldersSectionTests() => FolderChanges.Changed += () => _raised++;

    private string Second => Path.Combine(Path.GetDirectoryName(Existing)!, "Models");

    private void Listed(params BaseModelFolderSetting[] folders) =>
        Settings.Settings = new StudioSettings(UpdateChannel.Stable) { Imported = ImportedSettings.None with { BaseModelFolders = folders } };

    private IRenderedComponent<ModelFoldersSection> RenderSection()
    {
        var cut = Render<ModelFoldersSection>();
        cut.WaitForAssertion(() => cut.FindAll(".li-loading").Should().BeEmpty(), Patience);
        return cut;
    }

    private static AngleSharp.Dom.IElement Row(IRenderedComponent<ModelFoldersSection> cut, string path) =>
        cut.FindAll(".fl-row").Single(r => r.QuerySelector(".li-path")!.TextContent == path);

    [Fact]
    public void ShowsTheDefaultAsDownloadFolder()
    {
        Directory.CreateDirectory(Second);
        Listed(new(Existing, true, false), new(Second, true, true));

        var cut = RenderSection();

        cut.Find(".li-heading").TextContent.Should().Be("Model folders");
        cut.Markup.Should().Contain("Checkpoints, VAEs and text encoders. Each kind goes into its own subfolder.");
        Row(cut, Second).QuerySelector(".fl-mark")!.TextContent.Should().Be("Downloads go here");
        Row(cut, Existing).QuerySelector(".fl-use").Should().NotBeNull();
        cut.FindAll(".lf-by-base").Should().BeEmpty("the subfolder ticks are the LoRAs' only");
    }

    [Fact]
    public void NoFolders_SaysSo() =>
        RenderSection().Find(".bm-none").TextContent.Should().Be("No folder for downloads yet.");

    [Fact]
    public void UseForDownloads_MovesIsDefault_InOneSave()
    {
        Directory.CreateDirectory(Second);
        Listed(new(Existing, true, true), new(Second, true, false));
        var cut = RenderSection();

        Do(cut, () => Row(cut, Second).QuerySelector(".fl-use")!.Click());

        cut.WaitForAssertion(() => Row(cut, Second).QuerySelector(".fl-mark").Should().NotBeNull(), Patience);
        Settings.Settings.Imported.BaseModelFolders.Should().Equal(
            new BaseModelFolderSetting(Existing, true, false), new BaseModelFolderSetting(Second, true, true));
        Settings.SavedKeys.Should().Equal("baseModelFolders");
    }

    [Fact]
    public void Add_And_Remove()
    {
        Listed(new BaseModelFolderSetting(Existing, true, true));
        Directory.CreateDirectory(Second);
        var cut = RenderSection();
        Shell.PickedFolder = Second;

        Do(cut, () => cut.Find(".bm-add").Click());

        cut.WaitForAssertion(() => cut.FindAll(".fl-row").Should().HaveCount(2), Patience);
        Settings.Settings.Imported.BaseModelFolders.Should().Equal(
            new BaseModelFolderSetting(Existing, true, true), new BaseModelFolderSetting(Second, true, false));

        Do(cut, () => Row(cut, Existing).QuerySelector(".fl-remove")!.Click());
        cut.Find(".dlg h3").TextContent.Should().Be("Remove this folder from the list?");
        cut.Find(".dlg-body").TextContent.Trim().Should().Be("No file is deleted.");
        Do(cut, () => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => cut.FindAll(".fl-row").Should().ContainSingle(), Patience);
        Settings.Settings.Imported.BaseModelFolders.Should().Equal(new BaseModelFolderSetting(Second, true, false));
        Row(cut, Second).QuerySelector(".fl-mark").Should().NotBeNull("the first enabled folder takes the downloads");
        _raised.Should().Be(0, "the model folders do not change the LoRA cards");
    }

    [Fact]
    public void Add_InAnotherSpelling_IsRefused()
    {
        Listed(new BaseModelFolderSetting(@"E:\AI\Models", true, true));
        var cut = RenderSection();
        Shell.PickedFolder = "e:/ai/models";

        Do(cut, () => cut.Find(".bm-add").Click());

        cut.WaitForAssertion(() => cut.Find(".li-error").TextContent.Should().Be("This folder is already in the list."), Patience);
        Settings.SavedKeys.Should().BeEmpty();
    }

    // Review round 1: the page opened before the import wrote its folders.
    [Fact]
    public void AnImportAfterTheSectionOpened_IsNotLostByAnAdd()
    {
        var cut = RenderSection();
        Directory.CreateDirectory(Second);
        Listed(new(@"X:\Imported\A", true, true), new(@"X:\Imported\B", true, false));
        Shell.PickedFolder = Second;

        Do(cut, () => cut.Find(".bm-add").Click());

        cut.WaitForAssertion(() => cut.FindAll(".fl-row").Should().HaveCount(3), Patience);
        Settings.Settings.Imported.BaseModelFolders.Should().Equal(
            new BaseModelFolderSetting(@"X:\Imported\A", true, true), new BaseModelFolderSetting(@"X:\Imported\B", true, false),
            new BaseModelFolderSetting(Second, true, false));
    }

    [Fact]
    public void OneFolderListedTwice_UseForDownloads_MarksOnlyTheClickedRow()
    {
        Listed(new(Existing, true, true), new(Existing, true, false));
        var cut = RenderSection();
        cut.FindAll(".fl-row")[0].QuerySelector(".fl-mark").Should().NotBeNull();

        Do(cut, () => cut.FindAll(".fl-row")[1].QuerySelector(".fl-use")!.Click());

        cut.WaitForAssertion(() => Settings.Settings.Imported.BaseModelFolders.Should().Equal(
            new BaseModelFolderSetting(Existing, true, false), new BaseModelFolderSetting(Existing, true, true)), Patience);
        cut.WaitForAssertion(() => cut.FindAll(".fl-row")[1].QuerySelector(".fl-mark").Should().NotBeNull(), Patience);
        cut.FindAll(".fl-row")[0].QuerySelector(".fl-mark").Should().BeNull();
    }
}
