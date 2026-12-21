using System.Text.Json;
using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Downloads.Civitai.Browse;
using DiffusionNexus.Studio.Downloads.Tests.Support;
using FluentAssertions;
using Moq;
using Xunit;
using static DiffusionNexus.Studio.Downloads.Tests.Civitai.Browse.BrowseModels;

namespace DiffusionNexus.Studio.Downloads.Tests.Civitai.Browse;

/// <summary>One search on Civitai, against a fake client that answers pages. Nothing here calls Civitai.</summary>
public sealed class BrowseSearchTests
{
    private readonly Mock<ICivitaiClient> _civitai = new();
    private readonly FakeKeys _keys = new();
    private readonly List<CivitaiModelsQuery> _queries = [];
    private Func<CivitaiModelsQuery, CivitaiPagedResponse<CivitaiModel>> _answer = _ => Page([]);

    public BrowseSearchTests()
    {
        _civitai.Setup(c => c.GetModelsAsync(It.IsAny<CivitaiModelsQuery?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns((CivitaiModelsQuery? q, string? _, CancellationToken _) =>
            {
                lock (_queries) _queries.Add(q!);
                return Task.FromResult(_answer(q!));
            });
    }

    private BrowseSearch Search(string? text = null, BrowseFilter? filter = null, IReadOnlyCollection<string>? known = null) =>
        new(_civitai.Object, _keys, filter ?? BrowseFilter.Default, text, known);

    private static readonly Func<CivitaiModel, bool> All = _ => true;

    private static int[] Ids(BrowseSearch search) => [.. search.Models.Select(m => m.Id)];

    // ---- The query ----

    [Fact]
    public async Task FirstBatch_AsksWithTheFilter_AndNsfwIncluded()
    {
        _keys.Civitai = "key";
        var filter = BrowseFilter.Default with { Sort = BrowseSort.MostDownloaded, Period = CivitaiPeriod.Month, Types = BrowseTypes.LoCon };

        await Search(filter: filter).LoadNextAsync(All);

        var query = _queries.Should().ContainSingle().Subject;
        query.Types.Should().Equal(CivitaiModelType.LoCon);
        query.Sort.Should().Be("Most Downloaded");
        query.Period.Should().Be(CivitaiPeriod.Month);
        query.Nsfw.Should().Be("true", "hiding is done here, so the content mode can switch without asking again");
        query.Limit.Should().Be(BrowseSearch.PageSize);
        query.Cursor.Should().BeNull();
        query.Query.Should().BeNull();
        query.BaseModels.Should().BeNull();
        _civitai.Verify(c => c.GetModelsAsync(It.IsAny<CivitaiModelsQuery?>(), "key", It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task AllLoraTypes_AreAskedAsRepeatedTypes()
    {
        await Search().LoadNextAsync(All);

        _queries[0].Types.Should().Equal(CivitaiModelType.LORA, CivitaiModelType.LoCon, CivitaiModelType.DoRA);
    }

    [Fact]
    public async Task ASecondBatch_UsesTheCursor()
    {
        _answer = q => q.Cursor is null ? Page(Enumerable.Range(1, 60).Select(i => Model(i)), next: "c2") : Page(ModelList(100));
        var search = Search();

        await search.LoadNextAsync(All);
        search.HasMore.Should().BeTrue();
        await search.LoadNextAsync(All);

        _queries.Select(q => q.Cursor).Should().Equal(null, "c2");
        search.HasMore.Should().BeFalse("the last page named no next one");
        search.Models.Should().HaveCount(61);
    }

    [Fact]
    public async Task ANewSearch_NeverUsesAnOlderCursor()
    {
        _answer = q => Page(Enumerable.Range(1, 60).Select(i => Model(i)), next: "c2");
        await Search().LoadNextAsync(All);

        await Search(filter: BrowseFilter.Default with { Sort = BrowseSort.HighestRated }).LoadNextAsync(All);

        _queries.Select(q => q.Cursor).Should().Equal(null, null);
    }

    [Fact]
    public async Task WithoutMore_LoadNextAsksNothing()
    {
        _answer = _ => Page(ModelList(1));
        var search = Search();
        await search.LoadNextAsync(All);

        await search.LoadNextAsync(All);

        _queries.Should().ContainSingle();
    }

    [Fact]
    public async Task ArchivedAndVersionlessModels_AreSkipped()
    {
        _answer = _ => Page([Model(1), Model(2, mode: CivitaiModelMode.Archived), Model(3, mode: CivitaiModelMode.TakenDown), Model(4, withoutVersions: true), Model(5)]);

        var search = Search();
        await search.LoadNextAsync(All);

        Ids(search).Should().Equal(1, 5);
    }

    [Fact]
    public async Task AModelIsShownOnce()
    {
        _answer = q => q.Cursor is null ? Page(ModelList(1, 2), next: "c2") : Page(ModelList(2, 3));

        var search = Search();
        await search.LoadNextAsync(All);

        Ids(search).Should().Equal(1, 2, 3);
        _queries.Should().HaveCount(2, "two cards are not enough, so the batch pages on");
    }

    [Fact]
    public async Task ABatch_StopsWhenEnoughAreVisible()
    {
        _answer = _ => Page(Enumerable.Range(1, BrowseSearch.TargetVisibleCount).Select(i => Model(i)), next: "more");

        await Search().LoadNextAsync(All);

        _queries.Should().ContainSingle();
    }

    [Fact]
    public async Task ABatch_StopsAtTheCap_WhenTheFilterHidesEverything()
    {
        var next = 0;
        _answer = _ => Page(ModelList(++next), next: $"c{next}");
        var search = Search();

        await search.LoadNextAsync(_ => false);

        _queries.Should().HaveCount(BrowseSearch.MaxAutoPaginateIterations);
        search.HasMore.Should().BeTrue("Load more can still ask for the next page");

        await search.LoadNextAsync(_ => false);
        _queries.Should().HaveCount(2 * BrowseSearch.MaxAutoPaginateIterations, "a second batch stops at the cap too");
    }

    [Fact]
    public async Task ABatch_CountsOnlyItsOwnNewCards()
    {
        _answer = q => q.Cursor switch
        {
            null => Page(Enumerable.Range(1, 60).Select(i => Model(i)), next: "c2"),
            "c2" => Page(ModelList(200), next: "c3"),
            _ => Page(Enumerable.Range(300, 60).Select(i => Model(i)), next: "c4"),
        };
        var search = Search();
        await search.LoadNextAsync(All);

        await search.LoadNextAsync(All);

        _queries.Select(q => q.Cursor).Should().Equal(null, "c2", "c3");
    }

    // ---- A search text ----

    [Fact]
    public async Task AText_IsSentAsTheQuery()
    {
        await Search("pixel art").LoadNextAsync(All);

        _queries[0].Query.Should().Be("pixel art");
    }

    [Fact]
    public async Task AText_MergesTheTagQuery_Once()
    {
        _answer = q => q.Tag is not null ? Page(ModelList(2, 5)) : q.Cursor is null ? Page(ModelList(1, 2), next: "c2") : Page(ModelList(3));
        var filter = BrowseFilter.Default with { Sort = BrowseSort.HighestRated, BaseModels = ["Pony"] };
        var search = Search("pixel art", filter, known: ["Pony", "SDXL 1.0"]);

        // The first batch pages to its end (two cards), then asks by tag.
        await search.LoadNextAsync(All);

        _queries.Should().HaveCount(3);
        var tag = _queries[2];
        tag.Tag.Should().Be("pixel art");
        tag.Query.Should().BeNull();
        tag.Cursor.Should().BeNull();
        tag.Limit.Should().Be(BrowseSearch.TagFallbackLimit);
        tag.Sort.Should().Be("Highest Rated");
        tag.BaseModels.Should().Equal("Pony");
        tag.Nsfw.Should().Be("true");
        search.Models.Select(m => m.Id).Should().BeEquivalentTo([1, 2, 3, 5]);
    }

    [Fact]
    public async Task TheTagQuery_IsNotAskedForALaterBatch()
    {
        _answer = q => q.Tag is not null ? Page(ModelList(900)) : Page(ModelList(_queries.Count), next: $"c{_queries.Count}");
        var search = Search("pixel art");

        await search.LoadNextAsync(All);
        await search.LoadNextAsync(All);

        _queries.Count(q => q.Tag is not null).Should().Be(1);
    }

    [Fact]
    public async Task TheTagQuery_IsNotAsked_WhenTheFirstBatchIsFull()
    {
        _answer = _ => Page(Enumerable.Range(1, BrowseSearch.TargetVisibleCount).Select(i => Model(i)), next: "c2");

        await Search("pixel art").LoadNextAsync(All);

        _queries.Should().ContainSingle();
    }

    [Fact]
    public async Task AFailingTagQuery_KeepsTheResults()
    {
        _civitai.Setup(c => c.GetModelsAsync(It.Is<CivitaiModelsQuery?>(q => q!.Tag != null), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("down"));
        _answer = _ => Page(ModelList(1));
        var search = Search("pixel art");

        await search.LoadNextAsync(All);

        Ids(search).Should().Equal(1);
        search.Problem.Should().BeNull("the tag query only adds; the search itself worked");
    }

    [Fact]
    public async Task AText_SortsLocally()
    {
        // Civitai ignores sort= as soon as query= is set: the pages come in relevance order.
        _answer = q => q.Tag is not null ? Page(ModelList()) : Page([Model(1, downloads: 10), Model(2, downloads: 500), Model(3, downloads: 50)]);

        var search = Search("pixel art", BrowseFilter.Default with { Sort = BrowseSort.MostDownloaded });
        await search.LoadNextAsync(All);

        Ids(search).Should().Equal(2, 3, 1);
    }

    [Fact]
    public async Task WithoutAText_CivitaisOrderStays()
    {
        _answer = _ => Page([Model(1, downloads: 10), Model(2, downloads: 500), Model(3, downloads: 50)]);

        var search = Search(filter: BrowseFilter.Default with { Sort = BrowseSort.MostDownloaded });
        await search.LoadNextAsync(All);

        Ids(search).Should().Equal(1, 2, 3);
    }

    // ---- Base models ----

    [Fact]
    public async Task AllBaseModelsChosen_IsNoFilter()
    {
        await Search(filter: BrowseFilter.Default with { BaseModels = ["Pony", "SDXL 1.0"] }, known: ["Pony", "SDXL 1.0"]).LoadNextAsync(All);
        await Search(filter: BrowseFilter.Default with { BaseModels = ["Pony"] }, known: ["Pony", "SDXL 1.0"]).LoadNextAsync(All);

        _queries[0].BaseModels.Should().BeNull("every base model is the same as none");
        _queries[1].BaseModels.Should().Equal("Pony");
    }

    [Fact]
    public async Task ASavedBaseModelCivitaiNoLongerLists_IsKept()
    {
        var search = Search(filter: BrowseFilter.Default with { BaseModels = ["Gone 1.0", "Pony"] }, known: ["Pony", "SDXL 1.0"]);

        await search.LoadNextAsync(All);

        _queries[0].BaseModels.Should().Equal("Gone 1.0", "Pony");
        search.Filter.BaseModels.Should().Equal("Gone 1.0", "Pony");
    }

    // ---- What goes wrong ----

    [Fact]
    public async Task AnUnreadableModel_IsCounted_AndTheRestStays()
    {
        _answer = q => q.Cursor is null
            ? Page(ModelList(1, 2), next: "c2", unreadable: 3)
            : throw new JsonException("not JSON at all");
        var search = Search();

        await search.LoadNextAsync(All);

        Ids(search).Should().Equal(1, 2);
        search.Unreadable.Should().Be(3);
        search.Problem.Should().Be(BrowseSearch.UnreadableAnswerText);
        search.HasMore.Should().BeTrue("the page that could not be read can be asked for again");

        _answer = _ => Page(ModelList(3));
        await search.LoadNextAsync(All);

        _queries.Select(q => q.Cursor).Should().Equal(null, "c2", "c2");
        Ids(search).Should().Equal(1, 2, 3);
        search.Problem.Should().BeNull();
    }

    [Fact]
    public async Task TooManyRequests_TriesAgainOnce()
    {
        var calls = 0;
        _answer = _ => ++calls == 1 ? throw new CivitaiRateLimitedException("429", TimeSpan.FromMilliseconds(1)) : Page(ModelList(1));
        var search = Search();

        await search.LoadNextAsync(All);

        calls.Should().Be(2);
        Ids(search).Should().Equal(1);
        search.Problem.Should().BeNull();
    }

    [Fact]
    public async Task TooManyRequests_Twice_SaysSo_AndKeepsWhatLoaded()
    {
        var calls = 0;
        _answer = q => q.Cursor is null ? Page(ModelList(1), next: "c2") : ++calls > 0 ? throw new CivitaiRateLimitedException("429", null) : Page([]);
        var search = Search();

        await search.LoadNextAsync(All);

        calls.Should().Be(2, "one try and one more");
        search.Problem.Should().Be("Civitai asks to wait a moment.");
        Ids(search).Should().Equal(1);
        search.HasMore.Should().BeTrue();
    }

    [Fact]
    public async Task TheWait_IsSaid_WhileItLasts()
    {
        var calls = 0;
        _answer = _ => ++calls == 1 ? throw new CivitaiRateLimitedException("429", TimeSpan.FromMilliseconds(200)) : Page(ModelList(1));
        var search = Search();
        var seen = new List<string?>();
        search.Changed += () => { lock (seen) seen.Add(search.Problem); };

        await search.LoadNextAsync(All);

        seen.Should().Contain("Civitai asks to wait a moment.");
        search.Problem.Should().BeNull();
    }

    [Fact]
    public async Task AFailure_KeepsWhatLoaded_AndSaysSo()
    {
        _answer = q => q.Cursor is null ? Page(ModelList(1, 2), next: "c2") : throw new HttpRequestException("down");
        var search = Search();

        await search.LoadNextAsync(All);

        Ids(search).Should().Equal(1, 2);
        search.Problem.Should().Be("Civitai could not be reached.");
        search.HasMore.Should().BeTrue();
        search.IsLoading.Should().BeFalse();
    }

    [Fact]
    public async Task ACancelledBatch_AddsNothing_AndSaysNothing()
    {
        using var cts = new CancellationTokenSource();
        _answer = _ =>
        {
            cts.Cancel();
            return Page(ModelList(1));
        };
        var search = Search();

        await search.LoadNextAsync(All, cts.Token);

        search.Models.Should().BeEmpty();
        search.Problem.Should().BeNull();
        search.IsLoading.Should().BeFalse();
    }

    [Fact]
    public async Task IsLoading_WhileABatchRuns()
    {
        var gate = new TaskCompletionSource<CivitaiPagedResponse<CivitaiModel>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _civitai.Setup(c => c.GetModelsAsync(It.IsAny<CivitaiModelsQuery?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).Returns(gate.Task);
        var search = Search();

        var batch = search.LoadNextAsync(All);
        search.IsLoading.Should().BeTrue();
        gate.SetResult(Page(ModelList(1)));
        await batch;

        search.IsLoading.Should().BeFalse();
        search.HasLoaded.Should().BeTrue();
    }

    // ---- A link ----

    [Fact]
    public async Task ALink_ReplacesTheSearch_AndMarksItsModels()
    {
        _civitai.Setup(c => c.GetModelAsync(10, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Model(10));
        var search = Search("https://civitai.com/models/10?modelVersionId=100", BrowseFilter.Default with { ShowInstalled = false });

        await search.LoadNextAsync(_ => false);

        search.IsLinkLookup.Should().BeTrue();
        Ids(search).Should().Equal(10);
        search.LinkedVersionOf(10).Should().Be(100);
        search.HasMore.Should().BeFalse();
        _queries.Should().BeEmpty("a link asks for its model, not for a page");
    }

    [Fact]
    public async Task ABareNumber_GivesBothModels()
    {
        _civitai.Setup(c => c.GetModelAsync(500, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Model(500));
        _civitai.Setup(c => c.GetModelVersionAsync(500, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CivitaiModelVersion { Id = 500, ModelId = 7 });
        var seven = Model(7) with { ModelVersions = [Model(7).ModelVersions[0] with { Id = 500 }] };
        _civitai.Setup(c => c.GetModelAsync(7, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(seven);
        var search = Search("500");

        await search.LoadNextAsync(All);

        Ids(search).Should().Equal(500, 7);
        search.LinkedVersionOf(500).Should().BeNull();
        search.LinkedVersionOf(7).Should().Be(500);
    }

    [Fact]
    public async Task ALinkWithoutAModel_SaysWhy()
    {
        var search = Search("https://civitai.com/models/10");

        await search.LoadNextAsync(All);

        search.Models.Should().BeEmpty();
        search.Message.Should().Be("Civitai has no model with ID 10.");
        search.Problem.Should().BeNull("nothing failed; there is nothing to try again");
    }

    [Fact]
    public async Task ALink_TooManyRequests_TriesAgainOnce()
    {
        var calls = 0;
        _civitai.Setup(c => c.GetModelAsync(10, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns(() => ++calls == 1 ? Task.FromException<CivitaiModel?>(new CivitaiRateLimitedException("429", null)) : Task.FromResult<CivitaiModel?>(Model(10)));
        var search = Search("https://civitai.com/models/10");

        await search.LoadNextAsync(All);

        Ids(search).Should().Equal(10);
        search.Problem.Should().BeNull();
    }

    [Fact]
    public async Task ALinkThatFails_SaysSo()
    {
        _civitai.Setup(c => c.GetModelAsync(10, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("down"));
        var search = Search("https://civitai.com/models/10");

        await search.LoadNextAsync(All);

        search.Problem.Should().Be("Civitai could not be reached.");
    }
}
