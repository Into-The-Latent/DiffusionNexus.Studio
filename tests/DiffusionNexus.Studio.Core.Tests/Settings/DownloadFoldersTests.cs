using DiffusionNexus.Studio.Core.Settings;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Settings;

/// <summary>Which folder downloads go to (#42), from the lists and the choice in the settings.</summary>
public class DownloadFoldersTests
{
    private static StudioSettings Loras(string? chosen, params FolderSetting[] folders) =>
        new(UpdateChannel.Stable, LoraDownloadFolder: chosen)
        {
            Imported = ImportedSettings.None with { LoraFolders = folders },
        };

    private static StudioSettings Models(params BaseModelFolderSetting[] folders) =>
        new(UpdateChannel.Stable) { Imported = ImportedSettings.None with { BaseModelFolders = folders } };

    [Fact]
    public void ForLoras_TheChosenFolder_WhenListedAndEnabled() =>
        DownloadFolders.ForLoras(Loras(@"E:\B", new(@"E:\A", true), new(@"E:\B", true))).Should().Be(@"E:\B");

    [Fact]
    public void ForLoras_TheChosenFolder_InAnotherSpelling_GivesTheListedPath() =>
        DownloadFolders.ForLoras(Loras("e:/b/", new(@"E:\A", true), new(@"E:\B", true))).Should().Be(@"E:\B");

    [Fact]
    public void ForLoras_ChosenButDisabled_FallsToTheFirstEnabled() =>
        DownloadFolders.ForLoras(Loras(@"E:\B", new(@"E:\A", false), new(@"E:\B", false), new(@"E:\C", true))).Should().Be(@"E:\C");

    [Fact]
    public void ForLoras_ChosenButNotListed_FallsToTheFirstEnabled() =>
        DownloadFolders.ForLoras(Loras(@"E:\Gone", new(@"E:\A", false), new(@"E:\B", true))).Should().Be(@"E:\B");

    [Fact]
    public void ForLoras_NothingChosen_IsTheFirstEnabled() =>
        DownloadFolders.ForLoras(Loras(null, new(@"E:\A", true), new(@"E:\B", true))).Should().Be(@"E:\A");

    [Fact]
    public void ForLoras_NoEnabledFolder_IsNull() =>
        DownloadFolders.ForLoras(Loras(@"E:\A", new FolderSetting(@"E:\A", false))).Should().BeNull();

    [Fact]
    public void ForLoras_NoList_IsNull()
    {
        DownloadFolders.ForLoras(new StudioSettings(UpdateChannel.Stable, LoraDownloadFolder: @"E:\A")).Should().BeNull();
        DownloadFolders.ForLoras(Loras(@"E:\A")).Should().BeNull();
    }

    [Fact]
    public void ForModels_TheDefault() =>
        DownloadFolders.ForModels(Models(new(@"E:\A", true, false), new(@"E:\B", true, true))).Should().Be(@"E:\B");

    [Fact]
    public void ForModels_DefaultDisabled_FallsToTheFirstEnabled() =>
        DownloadFolders.ForModels(Models(new(@"E:\A", false, false), new(@"E:\B", false, true), new(@"E:\C", true, false)))
            .Should().Be(@"E:\C");

    [Fact]
    public void ForModels_None_IsNull()
    {
        DownloadFolders.ForModels(new StudioSettings(UpdateChannel.Stable)).Should().BeNull();
        DownloadFolders.ForModels(Models()).Should().BeNull();
        DownloadFolders.ForModels(Models(new BaseModelFolderSetting(@"E:\A", false, true))).Should().BeNull();
    }
}
