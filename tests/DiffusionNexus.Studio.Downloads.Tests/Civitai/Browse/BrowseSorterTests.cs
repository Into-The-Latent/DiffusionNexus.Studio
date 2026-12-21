using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Downloads.Civitai.Browse;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.Civitai.Browse;

/// <summary>
/// The Civitai REST API silently ignores sort= whenever query= is present (results arrive in Meilisearch relevance order),
/// so a text search is sorted here. The old app's <c>CivitaiSearchResultSorterTests</c>; its cases for an unknown sort
/// word, a null model and the in-place reorder of a bound collection have nothing to test here (the sort is an enum, a
/// search holds no null models and the page gets a new list).
/// </summary>
public sealed class BrowseSorterTests
{
    private static CivitaiModel Model(int id, int downloads = 0, int thumbsUp = 0, params string?[] versionPublishedAt) => new()
    {
        Id = id,
        Name = $"model-{id}",
        Stats = new CivitaiModelStats { DownloadCount = downloads, ThumbsUpCount = thumbsUp },
        ModelVersions = [.. versionPublishedAt.Select(d => new CivitaiModelVersion { PublishedAt = d is null ? null : DateTimeOffset.Parse(d) })],
    };

    private static int[] Ids(IEnumerable<CivitaiModel> models) => [.. models.Select(m => m.Id)];

    [Fact]
    public void Newest_OrdersByLatestVersionPublishedAtDescending()
    {
        var models = new[]
        {
            Model(1, versionPublishedAt: "2023-05-01T00:00:00Z"),
            Model(2, versionPublishedAt: "2026-07-16T00:00:00Z"),
            Model(3, versionPublishedAt: "2024-01-01T00:00:00Z"),
        };

        Ids(BrowseSorter.Sort(models, BrowseSort.Newest)).Should().Equal(2, 3, 1);
    }

    [Fact]
    public void Newest_UsesMaxPublishedAtAcrossAllVersions_NotJustTheFirst()
    {
        // Model 1's FIRST listed version is old, but a later entry is the newest of the whole set.
        var models = new[]
        {
            Model(1, versionPublishedAt: ["2023-01-01T00:00:00Z", "2026-07-16T00:00:00Z"]),
            Model(2, versionPublishedAt: "2025-01-01T00:00:00Z"),
        };

        Ids(BrowseSorter.Sort(models, BrowseSort.Newest)).Should().Equal(1, 2);
    }

    [Fact]
    public void Newest_ModelsWithoutAnyPublishedDate_SortLast()
    {
        var models = new[]
        {
            Model(1, versionPublishedAt: (string?)null),
            Model(2, versionPublishedAt: "2024-01-01T00:00:00Z"),
            Model(3),
        };

        var sorted = BrowseSorter.Sort(models, BrowseSort.Newest);

        sorted[0].Id.Should().Be(2);
        Ids(sorted).Skip(1).Should().BeEquivalentTo([1, 3]);
    }

    [Fact]
    public void MostDownloaded_OrdersByDownloadCountDescending()
    {
        var models = new[] { Model(1, downloads: 10), Model(2, downloads: 5000), Model(3, downloads: 200) };

        Ids(BrowseSorter.Sort(models, BrowseSort.MostDownloaded)).Should().Equal(2, 3, 1);
    }

    [Fact]
    public void HighestRated_OrdersByThumbsUpCountDescending()
    {
        var models = new[] { Model(1, thumbsUp: 3), Model(2, thumbsUp: 900), Model(3, thumbsUp: 42) };

        Ids(BrowseSorter.Sort(models, BrowseSort.HighestRated)).Should().Equal(2, 3, 1);
    }

    [Fact]
    public void EqualKeys_PreserveIncomingRelevanceOrder()
    {
        // Stable sort: items the key can't distinguish keep Meilisearch's relevance order instead of being shuffled.
        var models = new[] { Model(1, downloads: 100), Model(2, downloads: 100), Model(3, downloads: 100) };

        Ids(BrowseSorter.Sort(models, BrowseSort.MostDownloaded)).Should().Equal(1, 2, 3);
    }
}
