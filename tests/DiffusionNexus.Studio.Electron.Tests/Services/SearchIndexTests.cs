using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Electron.Services;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services;

/// <summary>What the search box finds (#29): one group per kind, in a fixed order, with the number of all its matches.</summary>
public class SearchIndexTests
{
    private sealed class FakeSource(SearchKind kind, params SearchEntry[] entries) : ISearchSource
    {
        public SearchKind Kind => kind;

        public string? HomeHref => kind == SearchKind.Pages ? null : "home";

        public bool HasPictures => true;

        public string? Message { get; init; }

        public int Prepared { get; private set; }

        public event Action? Changed;

        public SearchAnswer Find(string text, ContentMode mode) => Message is not null
            ? new SearchAnswer([], Message)
            : new SearchAnswer([.. entries.Where(e => e.Title.Contains(text, StringComparison.OrdinalIgnoreCase))]);

        public void Prepare() => Prepared++;

        public void RaiseChanged() => Changed?.Invoke();
    }

    private static SearchEntry Dataset(string name, bool nsfw = false) => new(name, $"datasets/{name}", nsfw);

    private static SearchEntry[] Sets(int count, string name = "Set", bool nsfw = false) =>
        [.. Enumerable.Range(1, count).Select(i => Dataset($"{name} {i}", nsfw))];

    private static SearchIndex Index(params SearchEntry[] datasets) =>
        new([new PageSearchSource(), new FakeSource(SearchKind.Datasets, datasets)]);

    private static IReadOnlyList<string> Titles(SearchResults results) => [.. results.Groups.SelectMany(g => g.Shown).Select(e => e.Title)];

    [Fact]
    public void Search_is_case_insensitive_contains()
    {
        Titles(Index().Find("lora", ContentMode.Nsfw)).Should().Equal("LoRA Viewer");
        Titles(Index().Find("IMAGE", ContentMode.Nsfw)).Should().Equal("Image Comparer", "Image Editor");
    }

    [Fact]
    public void Surrounding_spaces_are_ignored() =>
        Titles(Index().Find("  gallery ", ContentMode.Nsfw)).Should().Equal("Gallery");

    [Fact]
    public void BrowseCivitai_IsFoundByTheSearch()
    {
        var found = Index().Find("civitai", ContentMode.Nsfw).Groups.SelectMany(g => g.Shown).ToList();

        found.Select(e => (e.Title, e.Href)).Should().Equal(("Browse Civitai", "browse-civitai"));
    }

    // ---------- Civitai (#44) ----------

    private static SearchIndex WithCivitai() =>
        new([new PageSearchSource(), new FakeSource(SearchKind.Loras, new SearchEntry("Pixel Hero", "lora-viewer")), new DiffusionNexus.Studio.Electron.Services.Downloads.CivitaiSearchSource()]);

    [Fact]
    public void AText_OffersToSearchCivitai_AsTheLastGroup()
    {
        var groups = WithCivitai().Find("pixel", ContentMode.Nsfw).Groups;

        groups.Select(g => g.Kind).Should().Equal(SearchKind.Loras, SearchKind.Civitai);
        var row = groups[^1].Shown.Should().ContainSingle().Subject;
        (row.Title, row.Href, row.HandOver).Should().Be(("Search Civitai for \"pixel\"", "browse-civitai", "pixel"));
        SearchKinds.Heading(SearchKind.Civitai).Should().Be("Civitai");
    }

    [Fact]
    public void OnBrowse_TheRowIsLeftOut()
    {
        var groups = WithCivitai().Find("pixel", ContentMode.Nsfw, page: "browse-civitai").Groups;

        groups.Select(g => g.Kind).Should().Equal(SearchKind.Loras);
    }

    [Fact]
    public void OnBrowse_ItsSidebarEntryIsStillFound()
    {
        // Only a row that hands its text to the page in front is left out: the page's own entry is a page like any other.
        WithCivitai().Find("browse", ContentMode.Nsfw, page: "browse-civitai").Groups.SelectMany(g => g.Shown).Select(e => e.Title)
            .Should().Contain("Browse Civitai");
    }

    [Fact]
    public void ALink_AlsoOffersBrowse()
    {
        const string link = "https://civitai.com/models/2833924/mihaila-krea";

        var row = WithCivitai().Find(link, ContentMode.Nsfw).Groups.Single(g => g.Kind == SearchKind.Civitai).Shown.Should().ContainSingle().Subject;

        (row.Title, row.Href, row.HandOver).Should().Be(("Show it in Browse Civitai", "browse-civitai", link));
        WithCivitai().Find(link, ContentMode.Nsfw, page: "browse-civitai").Groups.Should().NotContain(g => g.Kind == SearchKind.Civitai);
    }

    [Fact]
    public void Search_never_lists_Training() =>
        Index().Find("train", ContentMode.Nsfw).Groups.Should().BeEmpty();

    [Fact]
    public void Search_finds_the_licences_page() =>
        Index().Find("licen", ContentMode.Nsfw).Groups.Single().Shown.Should().Equal(new SearchEntry("Third-party licences", "licenses"));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Blank_query_finds_nothing_and_hides_nothing(string? query)
    {
        var results = Index(Dataset("Night Set", nsfw: true)).Find(query, ContentMode.Sfw);

        results.Groups.Should().BeEmpty();
        results.HiddenCount.Should().Be(0);
    }

    [Fact]
    public void Groups_come_in_one_order_whatever_the_sources_order()
    {
        var index = new SearchIndex(
        [
            new FakeSource(SearchKind.Loras, new SearchEntry("Gallery Style", "lora-viewer")),
            new FakeSource(SearchKind.Datasets, Dataset("Gallery Set")),
            new PageSearchSource(),
        ]);

        var groups = index.Find("gallery", ContentMode.Nsfw).Groups;

        groups.Select(g => g.Kind).Should().Equal(SearchKind.Pages, SearchKind.Datasets, SearchKind.Loras);
        groups.Select(g => g.HomeHref).Should().Equal(null, "home", "home");
    }

    [Fact]
    public void A_group_without_matches_is_left_out() =>
        Index(Dataset("Gallery Set")).Find("settings", ContentMode.Nsfw).Groups.Select(g => g.Kind).Should().Equal(SearchKind.Pages);

    [Theory]
    [InlineData(3, 3, false)]
    [InlineData(4, 3, true)]
    [InlineData(20, 3, true)]
    public void A_group_shows_three_and_counts_all(int matches, int shown, bool more)
    {
        var group = Index(Sets(matches)).Find("set ", ContentMode.Nsfw).Groups.Single(g => g.Kind == SearchKind.Datasets);

        group.Shown.Should().HaveCount(shown);
        group.Count.Should().Be(matches);
        group.HasMore.Should().Be(more);
    }

    // There is no page that could show "all pages", so nothing is held back.
    [Fact]
    public void Pages_are_all_listed()
    {
        var group = Index().Find("e", ContentMode.Nsfw).Groups.Single();

        group.Count.Should().BeGreaterThan(SearchIndex.PerGroup);
        group.Shown.Should().HaveCount(group.Count);
        group.HasMore.Should().BeFalse();
    }

    // Slice 3: the search follows the content mode and counts what it hid, before the count and the cap.
    [Fact]
    public void Sfw_hides_nsfw_matches_before_the_count_and_the_cap()
    {
        var index = new SearchIndex(
        [
            new FakeSource(SearchKind.Datasets, [.. Sets(8, "Shoot", nsfw: true), Dataset("Shoot A"), Dataset("Shoot B")]),
            new FakeSource(SearchKind.Loras, new SearchEntry("Shoot Style", "lora-viewer", IsNsfw: true)),
        ]);

        var sfw = index.Find("shoot", ContentMode.Sfw);
        var group = sfw.Groups.Single();
        group.Shown.Select(e => e.Title).Should().Equal("Shoot A", "Shoot B");
        group.Count.Should().Be(2);
        sfw.HiddenCount.Should().Be(9);

        var nsfw = index.Find("shoot", ContentMode.Nsfw);
        nsfw.Groups.Select(g => g.Count).Should().Equal(10, 1);
        nsfw.HiddenCount.Should().Be(0);
    }

    [Fact]
    public void A_source_that_cannot_answer_keeps_its_group_with_the_reason()
    {
        var index = new SearchIndex([new PageSearchSource(), new FakeSource(SearchKind.Loras) { Message = "Loading LoRAs…" }]);

        var group = index.Find("zzz", ContentMode.Nsfw).Groups.Single();

        group.Should().BeEquivalentTo(new SearchGroup(SearchKind.Loras, "home", true, 0, [], "Loading LoRAs…"));
    }

    [Fact]
    public void Prepare_and_Changed_pass_between_the_box_and_the_sources()
    {
        var source = new FakeSource(SearchKind.Loras);
        var index = new SearchIndex([new PageSearchSource(), source]);
        var changes = 0;
        index.Changed += () => changes++;

        index.Prepare();
        source.RaiseChanged();

        source.Prepared.Should().Be(1);
        changes.Should().Be(1);
    }

    [Theory]
    [InlineData(SearchKind.Pages, "Pages", "pages")]
    [InlineData(SearchKind.Datasets, "Datasets", "datasets")]
    [InlineData(SearchKind.Loras, "LoRAs", "LoRAs")]
    [InlineData(SearchKind.Recipes, "Recipes", "recipes")]
    [InlineData(SearchKind.Gallery, "Gallery", "files")]
    [InlineData(SearchKind.Comparer, "Pairs", "pairs")]
    public void Every_kind_has_its_words(SearchKind kind, string heading, string noun)
    {
        SearchKinds.Heading(kind).Should().Be(heading);
        SearchKinds.Noun(kind).Should().Be(noun);
    }
}
