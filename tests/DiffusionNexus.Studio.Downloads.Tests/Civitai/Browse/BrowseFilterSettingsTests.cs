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
    [InlineData("Checkpoint", "Newest", "AllTime")]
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
}
