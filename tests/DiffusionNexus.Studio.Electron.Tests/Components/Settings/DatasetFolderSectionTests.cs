using Bunit;
using DiffusionNexus.Studio.Electron.Components.Pages.Settings;
using DiffusionNexus.Studio.Electron.Tests.Components.Datasets;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Settings;

/// <summary>Settings, "Datasets": where the datasets are, and changing it.</summary>
public class DatasetFolderSectionTests : DatasetPagesContext
{
    private IRenderedComponent<DatasetFolderSection> RenderSection()
    {
        var cut = Render<DatasetFolderSection>();
        cut.WaitForAssertion(() => cut.FindAll(".li-loading").Should().BeEmpty(), PatientWaits.Guard);
        return cut;
    }

    [Fact]
    public void ShowsTheFolder_AndWhatIsInIt()
    {
        Fixture.Picture(@"a\V1\1.png");
        Fixture.Picture(@"b\V1\1.png");

        var cut = RenderSection();

        cut.Find(".li-path").TextContent.Should().Be(Fixture.Root);
        cut.Find(".df-state").TextContent.Should().Be("2 datasets");
    }

    [Fact]
    public void Change_SavesTheNewFolder()
    {
        var cut = RenderSection();
        Shell.PickedFolder = Fixture.Other;

        Do(cut, () => cut.Find(".df-change").Click());

        cut.WaitForAssertion(() => cut.Find(".li-path").TextContent.Should().Be(Fixture.Other), PatientWaits.Guard);
        Settings.Settings.Imported.DatasetStoragePath.Should().Be(Fixture.Other);
    }

    [Fact]
    public void Change_Cancelled_ChangesNothing()
    {
        var cut = RenderSection();

        Do(cut, () => cut.Find(".df-change").Click());

        cut.Find(".li-path").TextContent.Should().Be(Fixture.Root);
        Settings.Settings.Imported.DatasetStoragePath.Should().Be(Fixture.Root);
    }

    [Fact]
    public void Change_ThatCannotBeSaved_SaysWhy()
    {
        var cut = RenderSection();
        Shell.PickedFolder = Fixture.Other;
        Settings.SaveError = new InvalidDataException("the file is broken");

        Do(cut, () => cut.Find(".df-change").Click());

        cut.WaitForAssertion(() => cut.Find(".li-error").TextContent.Should().Contain("the file is broken"));
        cut.Find(".li-path").TextContent.Should().Be(Fixture.Root);
    }

    [Fact]
    public void WithoutAFolder_OrWithOneThatIsGone_SaysSo()
    {
        Directory.Delete(Fixture.Root, recursive: true);
        RenderSection().Find(".df-state").TextContent.Should().Be("This folder is not there right now.");
    }
}
