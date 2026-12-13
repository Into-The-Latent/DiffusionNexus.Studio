using DiffusionNexus.Studio.Core.Library;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Library;

/// <summary>The LoRA Viewer's search, base-model filter and sort, on the cards the page already filtered for SFW.</summary>
public class LoraCardFilterTests
{
    private static readonly IReadOnlySet<string> AllBaseModels = new HashSet<string>();

    private static LoraCard Card(
        string name,
        string[]? baseModels = null,
        string[]? triggerWords = null,
        string? fileName = null,
        DateTimeOffset? addedAt = null,
        DateTimeOffset? publishedAt = null) => new()
        {
            Key = $"model:{name}|x:\\fixture\\loras",
            ModelIds = [1],
            Name = name,
            BaseModels = baseModels ?? ["SDXL 1.0"],
            TriggerWords = triggerWords ?? [],
            FileName = fileName ?? name.Replace(' ', '_'),
            FilePath = $"X:\\Fixture\\Loras\\{fileName ?? name}.safetensors",
            FolderPath = "X:\\Fixture\\Loras",
            AddedAt = addedAt ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            PublishedAt = publishedAt,
            VersionCount = 1,
            Verdict = new NsfwVerdict(NsfwHideReason.None),
        };

    private static IReadOnlyList<string> Names(IReadOnlyList<LoraCard> cards) => [.. cards.Select(c => c.Name)];

    // #29: the search box's list counts with the same rule the page filters by.
    [Theory]
    [InlineData("neon", true, true)]
    [InlineData("  NEON ", true, true)]
    [InlineData("glow", true, false)]
    [InlineData("styleone", true, false)]
    [InlineData("desert", false, false)]
    [InlineData("", true, true)]
    [InlineData("  ", true, true)]
    [InlineData(null, true, true)]
    public void Matches_IsTheRuleApplyFiltersBy(string? text, bool matches, bool byName)
    {
        var card = Card("Neon Alley", triggerWords: ["glowing eyes"], fileName: "styleOne_v2");

        LoraCardFilter.Matches(card, text).Should().Be(matches);
        LoraCardFilter.MatchesName(card, text).Should().Be(byName);
        LoraCardFilter.Apply([card], text, AllBaseModels, LoraSort.NameAsc).Should().HaveCount(matches ? 1 : 0);
    }

    // ---------- what the page's note says (#29) ----------

    private static readonly LoraCard[] Neons =
    [
        Card("Neon A", baseModels: ["Flux.1 D"]),
        Card("Neon B"),
        Card("Moss", triggerWords: ["neon"]),
        Card("Desert", baseModels: ["Flux.1 D"]),
        Card("Forest"),
    ];

    [Theory]
    [InlineData("neon", "", 3, 0)]
    [InlineData("neon", "Flux.1 D", 3, 2)]
    [InlineData("neon", "Pony", 3, 3)]
    [InlineData("", "Flux.1 D", 5, 3)]
    [InlineData("xyz", "Flux.1 D", 0, 0)]
    public void TheGrid_AndTheSummary_Agree(string text, string baseModel, int matches, int hidden)
    {
        var baseModels = baseModel.Length == 0 ? AllBaseModels : new HashSet<string> { baseModel };

        var summary = LoraCardFilter.Summarize(Neons, text, baseModels);

        summary.Should().Be(new LoraSearchSummary(5, matches, hidden, AlwaysShownIsFiltered: false));
        LoraCardFilter.Apply(Neons, text, baseModels, LoraSort.NameAsc).Should().HaveCount(matches - hidden);
    }

    // A LoRA picked in the search is shown whatever the filter says, at its place in the order, and counts as shown.
    [Fact]
    public void AnAlwaysShownCard_IsShown_AndNotCountedAsHidden()
    {
        var flux = new HashSet<string> { "Flux.1 D" };
        var picked = Neons[1].Key;

        Names(LoraCardFilter.Apply(Neons, "neon", flux, LoraSort.NameAsc, picked)).Should().Equal("Neon A", "Neon B");
        LoraCardFilter.Summarize(Neons, "neon", flux, picked).Should().Be(new LoraSearchSummary(5, 3, 1, AlwaysShownIsFiltered: true));

        // One the filter shows anyway is nothing special, and neither is one that is not there.
        LoraCardFilter.Summarize(Neons, "neon", flux, Neons[0].Key).Should().Be(new LoraSearchSummary(5, 3, 2, AlwaysShownIsFiltered: false));
        LoraCardFilter.Summarize(Neons, "neon", flux, "gone").Should().Be(new LoraSearchSummary(5, 3, 2, AlwaysShownIsFiltered: false));
    }

    [Fact]
    public void Search_MatchesTheName_IgnoringCase()
    {
        var cards = new[] { Card("Neon Alley"), Card("Forest Spirit") };

        Names(LoraCardFilter.Apply(cards, "nEoN", AllBaseModels, LoraSort.NameAsc)).Should().Equal("Neon Alley");
    }

    [Fact]
    public void Search_MatchesAnyTriggerWord_IgnoringCase()
    {
        var cards = new[] { Card("A", triggerWords: ["glowing eyes", "cyberpunk"]), Card("B", triggerWords: ["watercolor"]) };

        Names(LoraCardFilter.Apply(cards, "CYBER", AllBaseModels, LoraSort.NameAsc)).Should().Equal("A");
    }

    [Fact]
    public void Search_MatchesTheFileName_IgnoringCase()
    {
        var cards = new[] { Card("Style One", fileName: "styleOne_v2"), Card("Style Two", fileName: "other_file") };

        Names(LoraCardFilter.Apply(cards, "STYLEONE_V", AllBaseModels, LoraSort.NameAsc)).Should().Equal("Style One");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Search_Blank_KeepsEveryCard(string? query)
    {
        var cards = new[] { Card("B"), Card("A") };

        Names(LoraCardFilter.Apply(cards, query, AllBaseModels, LoraSort.NameAsc)).Should().Equal("A", "B");
    }

    [Fact]
    public void Search_IgnoresSurroundingSpaces()
    {
        var cards = new[] { Card("Neon Alley"), Card("Forest") };

        Names(LoraCardFilter.Apply(cards, "  neon ", AllBaseModels, LoraSort.NameAsc)).Should().Equal("Neon Alley");
    }

    [Fact]
    public void BaseModels_SeveralSelected_MatchAny()
    {
        var cards = new[]
        {
            Card("Flux only", baseModels: ["Flux.1 D"]),
            Card("Sdxl only", baseModels: ["SDXL 1.0"]),
            Card("Both", baseModels: ["Flux.1 D", "Pony"]),
            Card("Pony only", baseModels: ["Pony"]),
        };

        var picked = new HashSet<string> { "Flux.1 D", "SDXL 1.0" };

        Names(LoraCardFilter.Apply(cards, null, picked, LoraSort.NameAsc)).Should().Equal("Both", "Flux only", "Sdxl only");
    }

    [Fact]
    public void BaseModels_EmptySet_MeansAll()
    {
        var cards = new[] { Card("A", baseModels: ["Flux.1 D"]), Card("B", baseModels: ["Unknown"]) };

        LoraCardFilter.Apply(cards, null, AllBaseModels, LoraSort.NameAsc).Should().HaveCount(2);
    }

    [Fact]
    public void BaseModels_UnknownIsABaseModelName()
    {
        var cards = new[] { Card("Known", baseModels: ["Flux.1 D"]), Card("Unnamed", baseModels: [LoraCardFilter.UnknownBaseModel]) };

        Names(LoraCardFilter.Apply(cards, null, new HashSet<string> { "Unknown" }, LoraSort.NameAsc)).Should().Equal("Unnamed");
    }

    [Fact]
    public void Search_AndBaseModels_BothApply()
    {
        var cards = new[]
        {
            Card("Neon Flux", baseModels: ["Flux.1 D"]),
            Card("Neon Sdxl", baseModels: ["SDXL 1.0"]),
            Card("Forest Flux", baseModels: ["Flux.1 D"]),
        };

        Names(LoraCardFilter.Apply(cards, "neon", new HashSet<string> { "Flux.1 D" }, LoraSort.NameAsc)).Should().Equal("Neon Flux");
    }

    [Fact]
    public void Sort_NameAsc_IgnoresCase()
    {
        var cards = new[] { Card("beta"), Card("Alpha"), Card("Gamma"), Card("alpha two") };

        Names(LoraCardFilter.Apply(cards, null, AllBaseModels, LoraSort.NameAsc)).Should().Equal("Alpha", "alpha two", "beta", "Gamma");
    }

    [Fact]
    public void Sort_RecentlyAdded_NewestFirst()
    {
        var cards = new[]
        {
            Card("Old", addedAt: new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero)),
            Card("New", addedAt: new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)),
            Card("Mid", addedAt: new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)),
        };

        Names(LoraCardFilter.Apply(cards, null, AllBaseModels, LoraSort.RecentlyAdded)).Should().Equal("New", "Mid", "Old");
    }

    [Fact]
    public void Sort_RecentlyPublished_NewestFirst_UnpublishedLast()
    {
        var cards = new[]
        {
            Card("Never", publishedAt: null),
            Card("Old", publishedAt: new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero)),
            Card("New", publishedAt: new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero)),
        };

        Names(LoraCardFilter.Apply(cards, null, AllBaseModels, LoraSort.RecentlyPublished)).Should().Equal("New", "Old", "Never");
    }

    [Fact]
    public void Sort_EqualDates_FallBackToTheName()
    {
        var same = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var cards = new[] { Card("b", addedAt: same), Card("A", addedAt: same) };

        Names(LoraCardFilter.Apply(cards, null, AllBaseModels, LoraSort.RecentlyAdded)).Should().Equal("A", "b");
    }

    [Fact]
    public void BaseModelsOf_IsDistinctSorted_WithUnknownLast()
    {
        var cards = new[]
        {
            Card("A", baseModels: ["SDXL 1.0", "Unknown"]),
            Card("B", baseModels: ["flux.1 D"]),
            Card("C", baseModels: ["Pony", "SDXL 1.0"]),
            Card("D", baseModels: ["Illustrious"]),
        };

        LoraCardFilter.BaseModelsOf(cards).Should().Equal("flux.1 D", "Illustrious", "Pony", "SDXL 1.0", "Unknown");
    }

    [Fact]
    public void BaseModelsOf_NoCards_IsEmpty()
    {
        LoraCardFilter.BaseModelsOf([]).Should().BeEmpty();
    }
}
