using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads.Civitai.Browse;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.Civitai.Browse;

/// <summary>The saved filter as the settings file holds it (words), and back.</summary>
public sealed class BrowseFilterSettingsTests
{
    [Fact]
    public void Save_ThenLoad_RoundTrips()
    {
        var filter = new BrowseFilter(BrowseTypes.DoRA, ["Pony", "Gone 1.0"], BrowseSort.HighestRated, CivitaiPeriod.Week, false, true, false);

        var setting = BrowseFilterSettings.ToSetting(filter);

        setting.Should().BeEquivalentTo(new BrowseFilterSetting("DoRA", ["Pony", "Gone 1.0"], "HighestRated", "Week", false, true, false));
        BrowseFilterSettings.FromSetting(setting).Should().Be(filter);
        BrowseFilterSettings.FromSetting(setting)!.BaseModels.Should().Equal("Pony", "Gone 1.0");
    }

    [Fact]
    public void Missing_IsNoFilter() => BrowseFilterSettings.FromSetting(null).Should().BeNull();

    [Theory]
    [InlineData("TextualInversion", "Newest", "AllTime")]
    [InlineData("allmodels", "Newest", "AllTime")]
    [InlineData("AllLoras", "Relevance", "AllTime")]
    [InlineData("AllLoras", "Newest", "Decade")]
    [InlineData("alloras", "Newest", "AllTime")]
    [InlineData("AllLoras", "newest", "AllTime")]
    [InlineData("1", "Newest", "AllTime")]
    [InlineData("AllLoras", "Newest, HighestRated", "AllTime")]
    public void AnUnknownWord_IsNoFilter(string types, string sort, string period)
    {
        var setting = new BrowseFilterSetting(types, ["Pony"], sort, period, true, true, true);

        BrowseFilterSettings.FromSetting(setting).Should().BeNull("a half-read filter would search for something nobody saved");
    }

    // ---- #46: the model types ----

    [Fact]
    public void ModelTypes_AskForCheckpointAndVae()
    {
        (BrowseFilter.Default with { Types = BrowseTypes.AllModels }).CivitaiTypes.Should().Equal(CivitaiModelType.Checkpoint, CivitaiModelType.VAE);
        (BrowseFilter.Default with { Types = BrowseTypes.Checkpoint }).CivitaiTypes.Should().Equal(CivitaiModelType.Checkpoint);
        (BrowseFilter.Default with { Types = BrowseTypes.Vae }).CivitaiTypes.Should().Equal(CivitaiModelType.VAE);
        BrowseFilter.Default.CivitaiTypes.Should().Equal(CivitaiModelType.LORA, CivitaiModelType.LoCon, CivitaiModelType.DoRA);

        (BrowseFilter.Default with { Types = BrowseTypes.Vae }).IsModels.Should().BeTrue();
        (BrowseFilter.Default with { Types = BrowseTypes.DoRA }).IsModels.Should().BeFalse();
        BrowseFilter.AllOf(models: true).Should().Be(BrowseTypes.AllModels);
        BrowseFilter.AllOf(models: false).Should().Be(BrowseTypes.AllLoras);
    }

    [Fact]
    public void ASavedFilterOfBefore_StillLoads()
    {
        // The words #44 wrote: every LoRA type word still reads, in LoRAs mode.
        foreach (var (word, types) in new[] { ("AllLoras", BrowseTypes.AllLoras), ("Lora", BrowseTypes.Lora), ("LoCon", BrowseTypes.LoCon), ("DoRA", BrowseTypes.DoRA) })
        {
            var filter = BrowseFilterSettings.FromSetting(new BrowseFilterSetting(word, ["Pony"], "MostDownloaded", "Month", true, false, true));

            filter.Should().Be(new BrowseFilter(types, ["Pony"], BrowseSort.MostDownloaded, CivitaiPeriod.Month, true, false, true));
            filter!.IsModels.Should().BeFalse();
        }
    }

    [Fact]
    public void AFilterSavedInModelsMode_ComesBackInModelsMode()
    {
        foreach (var types in new[] { BrowseTypes.AllModels, BrowseTypes.Checkpoint, BrowseTypes.Vae })
        {
            var filter = BrowseFilter.Default with { Types = types, BaseModels = ["Flux.1 D"] };

            var setting = BrowseFilterSettings.ToSetting(filter);
            var loaded = BrowseFilterSettings.FromSetting(setting);

            setting.Types.Should().Be(types.ToString());
            loaded.Should().Be(filter);
            loaded!.IsModels.Should().BeTrue();
        }
    }
}
