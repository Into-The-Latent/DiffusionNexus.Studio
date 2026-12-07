using DiffusionNexus.Studio.Electron.Services;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services;

/// <summary>What the Ctrl K palette finds: pages first, then datasets, case-insensitive "contains".</summary>
public class SearchIndexTests
{
    private sealed class FakeSource(params SearchEntry[] entries) : ISearchSource
    {
        public IEnumerable<SearchEntry> Entries => entries;
    }

    private static SearchIndex Index(params SearchEntry[] datasets) =>
        new([new PageSearchSource(), new FakeSource(datasets)]);

    [Fact]
    public void Search_is_case_insensitive_contains()
    {
        Index().Find("lora").Select(e => e.Title).Should().Equal("LoRA Viewer");
        Index().Find("IMAGE").Select(e => e.Title).Should().Equal("Image Comparer", "Image Editor");
    }

    [Fact]
    public void Search_never_lists_Training()
    {
        Index().Find("train").Should().BeEmpty();
    }

    [Fact]
    public void Search_finds_the_licences_page()
    {
        Index().Find("licen").Should().Equal(new SearchEntry("Third-party licences", "licenses", "Page"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Blank_query_lists_pages_only(string? query)
    {
        var results = Index(new SearchEntry("Anime Girl", "datasets/anime-girl", "Dataset")).Find(query);

        results.Should().OnlyContain(e => e.Kind == "Page");
        results[0].Title.Should().Be("Datasets");

        // Review round 2 of PR #9: every page, not the first eight (Settings and Licences were cut).
        results.Should().HaveCount(10);
        results.Select(e => e.Title).Should().Contain(["Settings", "Third-party licences"]);
    }

    [Fact]
    public void Pages_come_before_datasets()
    {
        // The dataset source is listed first on purpose: the order is by kind, not by source.
        var index = new SearchIndex([new FakeSource(new SearchEntry("Gallery Set", "datasets/x", "Dataset")), new PageSearchSource()]);

        index.Find("gallery").Select(e => e.Title).Should().Equal("Gallery", "Gallery Set");
    }

    [Fact]
    public void Results_are_capped_at_8()
    {
        var many = Enumerable.Range(1, 20).Select(i => new SearchEntry($"Set {i}", $"datasets/s{i}", "Dataset")).ToArray();

        Index(many).Find("set").Should().HaveCount(SearchIndex.MaxResults);
        SearchIndex.MaxResults.Should().Be(8);
    }

    [Fact]
    public void Surrounding_spaces_are_ignored()
    {
        Index().Find("  gallery ").Select(e => e.Title).Should().Equal("Gallery");
    }
}
