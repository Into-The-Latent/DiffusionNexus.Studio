using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Core.Content;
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
        Index().Find("lora", ContentMode.Nsfw).Entries.Select(e => e.Title).Should().Equal("LoRA Viewer");
        Index().Find("IMAGE", ContentMode.Nsfw).Entries.Select(e => e.Title).Should().Equal("Image Comparer", "Image Editor");
    }

    [Fact]
    public void Search_never_lists_Training()
    {
        Index().Find("train", ContentMode.Nsfw).Entries.Should().BeEmpty();
    }

    [Fact]
    public void Search_finds_the_licences_page()
    {
        Index().Find("licen", ContentMode.Nsfw).Entries.Should().Equal(new SearchEntry("Third-party licences", "licenses", "Page"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Blank_query_lists_pages_only(string? query)
    {
        var results = Index(new SearchEntry("Anime Girl", "datasets/anime-girl", "Dataset")).Find(query, ContentMode.Nsfw).Entries;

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

        index.Find("gallery", ContentMode.Nsfw).Entries.Select(e => e.Title).Should().Equal("Gallery", "Gallery Set");
    }

    [Fact]
    public void Results_are_capped_at_8()
    {
        var many = Enumerable.Range(1, 20).Select(i => new SearchEntry($"Set {i}", $"datasets/s{i}", "Dataset")).ToArray();

        Index(many).Find("set", ContentMode.Nsfw).Entries.Should().HaveCount(SearchIndex.MaxResults);
        SearchIndex.MaxResults.Should().Be(8);
    }

    [Fact]
    public void Surrounding_spaces_are_ignored()
    {
        Index().Find("  gallery ", ContentMode.Nsfw).Entries.Select(e => e.Title).Should().Equal("Gallery");
    }

    // Slice 3: the search follows the content mode and counts what it hid.
    [Fact]
    public void Sfw_hides_nsfw_matches_and_counts_them()
    {
        var index = Index(new SearchEntry("Night Set", "datasets/n", "Dataset", IsNsfw: true), new SearchEntry("Night Walk", "datasets/w", "Dataset"));

        var sfw = index.Find("night", ContentMode.Sfw);
        sfw.Entries.Select(e => e.Title).Should().Equal("Night Walk");
        sfw.HiddenCount.Should().Be(1);

        var nsfw = index.Find("night", ContentMode.Nsfw);
        nsfw.Entries.Select(e => e.Title).Should().Equal("Night Set", "Night Walk");
        nsfw.HiddenCount.Should().Be(0);
    }

    [Fact]
    public void Hidden_matches_do_not_take_a_result_slot()
    {
        var entries = Enumerable.Range(1, 8).Select(i => new SearchEntry($"Shoot {i}", $"datasets/n{i}", "Dataset", IsNsfw: true))
            .Append(new SearchEntry("Shoot A", "datasets/a", "Dataset"))
            .Append(new SearchEntry("Shoot B", "datasets/b", "Dataset"))
            .ToArray();

        var result = Index(entries).Find("shoot", ContentMode.Sfw);

        result.Entries.Select(e => e.Title).Should().Equal("Shoot A", "Shoot B");
        result.HiddenCount.Should().Be(8);
    }

    [Fact]
    public void Blank_query_hides_nothing()
    {
        Index(new SearchEntry("Night Set", "datasets/n", "Dataset", IsNsfw: true)).Find("", ContentMode.Sfw).HiddenCount.Should().Be(0);
    }
}
