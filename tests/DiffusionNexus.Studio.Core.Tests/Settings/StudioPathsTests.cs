using DiffusionNexus.Studio.Core.Settings;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Settings;

/// <summary>Where Studio keeps its files, and that a test run can have a place of its own.</summary>
public class StudioPathsTests
{
    private static readonly string Own =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiffusionNexus.Studio");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("relative")]
    [InlineData(@"C:relative")]
    public void WithoutAUsableTestFolder_ItIsTheUsersOwn(string? testFolder) =>
        StudioPaths.FolderFor(testFolder).Should().Be(Own);

    [Fact]
    public void ATestFolder_TakesItsPlace() => StudioPaths.FolderFor(@"X:\studio-test").Should().Be(@"X:\studio-test");

    [Fact]
    public void TheFilesAreInIt()
    {
        StudioPaths.SettingsFile.Should().Be(Path.Combine(Own, "settings.json"));
        StudioPaths.DatasetPreviewFolder.Should().Be(Path.Combine(Own, "cache", "datasets"));
        // Beside the settings: the list of downloads (#43).
        StudioPaths.DownloadsFile.Should().Be(Path.Combine(Own, "downloads.json"));
        // The tagger's model (#82): not below "cache", which may be deleted at any time.
        StudioPaths.ToolModelsFolder.Should().Be(Path.Combine(Own, "models"));
        // The Unified Console's files (#99).
        StudioPaths.LogsFolder.Should().Be(Path.Combine(Own, "logs"));
        StudioPaths.PendingInstallsFolder.Should().Be(Path.Combine(Own, "installing"));
    }
}
