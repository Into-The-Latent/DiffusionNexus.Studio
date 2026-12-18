using System.Net;
using System.Text;
using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Downloads.Civitai.Browse;
using DiffusionNexus.Studio.Downloads.Tests.Support;
using FluentAssertions;
using Moq;
using Xunit;
using static DiffusionNexus.Studio.Downloads.Tests.Civitai.Browse.BrowseModels;

namespace DiffusionNexus.Studio.Downloads.Tests.Civitai.Browse;

/// <summary>
/// Review round 1 of #44: what Civitai sends that the first build did not survive, through the real client over answers the
/// test writes, and the search's own rules around failures. The review's repro tests, turned around.
/// </summary>
public sealed class BrowseRoundOneTests
{
    private const string Good = """{"id":1,"name":"A","type":"LORA","modelVersions":[{"id":10,"modelId":1,"name":"v1","publishedAt":"2026-01-01T00:00:00Z","files":[{"id":100,"name":"f.safetensors","primary":true,"downloadUrl":"https://x/y"}]}]}""";

    private sealed class Handler(Func<HttpRequestMessage, string> body) : HttpMessageHandler
    {
        public List<string> Urls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Add(Uri.UnescapeDataString(request.RequestUri!.ToString()));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body(request), Encoding.UTF8, "application/json"),
            });
        }
    }

    private static CivitaiClient Client(Handler handler) =>
        new(new HttpClient(handler), disposeHttpClient: true);

    private static string Item(int id, int downloads = 0) =>
        $$"""{"id":{{id}},"name":"M{{id}}","type":"LORA","stats":{"downloadCount":{{downloads}}},"modelVersions":[{"id":{{id * 10}},"modelId":{{id}},"name":"v1","publishedAt":"2026-01-01T00:00:00Z","files":[{"id":{{id * 100}},"name":"f.safetensors","primary":true,"downloadUrl":"https://civitai.com/api/download/models/{{id * 10}}"}]}]}""";

    // As BrowseSession.IsVisible does it.
    private static readonly Func<CivitaiModel, bool> AsTheSession = m =>
        BrowseVisibility.IsShown(BrowseVisibility.Judge(m, InstalledLoras.None, isLinked: false), BrowseFilter.Default, ContentMode.Sfw);

    // ---- Fix 1: a model with a null list ----

    [Theory]
    [InlineData("""{"id":2,"name":"B","type":"LORA","modelVersions":null}""")]
    [InlineData("""{"id":2,"name":"B","type":"LORA","modelVersions":[{"id":20,"modelId":2,"name":"v1","files":null}]}""")]
    [InlineData("""{"id":2,"name":"B","type":"LORA","modelVersions":[{"id":20,"modelId":2,"name":"v1","images":null,"files":[]}]}""")]
    [InlineData("""null""")]
    public async Task ANullListInAModel_LoadsTheRest_AndTheViewHolds(string odd)
    {
        var handler = new Handler(r => r.RequestUri!.Query.Contains("cursor=")
            ? "{\"items\":[" + Item(3) + "]}"
            : "{\"items\":[" + Good + "," + odd + "],\"metadata\":{\"nextCursor\":\"c2\"}}");
        using var client = Client(handler);
        var search = new BrowseSearch(client, new FakeKeys(), BrowseFilter.Default, null);

        await search.LoadNextAsync(AsTheSession);

        search.Problem.Should().BeNull();
        search.Models.Select(m => m.Id).Should().Contain([1, 3], "the page goes on to its end");
        var view = () => BrowseVisibility.View(search.Models, BrowseFilter.Default, ContentMode.Sfw, InstalledLoras.None, search.HasMore, false, search.Unreadable, search.Problem);
        view.Should().NotThrow();
    }

    [Fact]
    public async Task ANullEntryInItems_IsCounted()
    {
        using var client = Client(new Handler(_ => "{\"items\":[" + Good + ",null]}"));
        var search = new BrowseSearch(client, new FakeKeys(), BrowseFilter.Default, null);

        await search.LoadNextAsync(_ => true);

        search.Models.Select(m => m.Id).Should().Equal(1);
        search.Unreadable.Should().Be(1);
    }

    [Fact]
    public async Task ItemsNull_IsAnEmptyPage_NotAFailure()
    {
        using var client = Client(new Handler(r => r.RequestUri!.Query.Contains("cursor=") ? "{\"items\":[" + Item(3) + "]}" : """{"items":null,"metadata":{"nextCursor":"5"}}"""));
        var search = new BrowseSearch(client, new FakeKeys(), BrowseFilter.Default, null);

        await search.LoadNextAsync(_ => true);

        search.Problem.Should().BeNull();
        search.Models.Select(m => m.Id).Should().Equal(3);
    }

    [Fact]
    public async Task ABatchThatWouldThrow_IsAProblem_AndTryAgainAsksAgain()
    {
        var civitai = new Mock<ICivitaiClient>();
        var calls = 0;
        civitai.Setup(c => c.GetModelsAsync(It.IsAny<CivitaiModelsQuery?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns(() => ++calls == 1
                ? Task.FromException<CivitaiPagedResponse<CivitaiModel>>(new InvalidOperationException("something nobody expected"))
                : Task.FromResult(Page(ModelList(1))));
        var search = new BrowseSearch(civitai.Object, new FakeKeys(), BrowseFilter.Default, null);

        var first = () => search.LoadNextAsync(_ => true);
        await first.Should().NotThrowAsync();

        search.Problem.Should().Be("Civitai's answer could not be read.");
        search.IsLoading.Should().BeFalse();
        await search.LoadNextAsync(_ => true);
        calls.Should().Be(2, "\"Try again\" asks again");
        search.Models.Select(m => m.Id).Should().Equal(1);
        search.Problem.Should().BeNull();
    }

    [Fact]
    public async Task AModelThatCannotBeJudged_IsCounted_NotACrash()
    {
        // Past the client (a fake one): a version whose images list is null.
        var broken = Model(2) with { ModelVersions = [Model(2).ModelVersions[0] with { Images = null! }] };
        var civitai = new Mock<ICivitaiClient>();
        civitai.Setup(c => c.GetModelsAsync(It.IsAny<CivitaiModelsQuery?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Page([Model(1), broken, Model(3)]));
        var search = new BrowseSearch(civitai.Object, new FakeKeys(), BrowseFilter.Default, null);

        await search.LoadNextAsync(AsTheSession);

        search.Problem.Should().BeNull();
        search.Models.Select(m => m.Id).Should().Equal(1, 3);
        search.Unreadable.Should().Be(1);

        // And a model that reached the list some other way (a link) is not shown, and counted, never a crash.
        var view = BrowseVisibility.View([Model(1), broken], BrowseFilter.Default, ContentMode.Sfw, InstalledLoras.None, false, false, unreadable: 0, problem: null);
        view.Visible.Select(r => r.Model.Id).Should().Equal(1);
        view.Counts.Unreadable.Should().Be(1);
        BrowseVisibility.IsShown(BrowseVisibility.Judge(broken, InstalledLoras.None, false), BrowseFilter.Default, ContentMode.Nsfw).Should().BeFalse();
    }

    // ---- Fix 2: metadata that cannot be read ----

    [Fact]
    public async Task UnreadableMetadata_KeepsTheCursor()
    {
        var handler = new Handler(r => r.RequestUri!.Query.Contains("cursor=")
            ? "{\"items\":[" + Item(3) + "],\"metadata\":{\"nextCursor\":null}}"
            : "{\"items\":[" + Item(1) + "," + Item(2) + "],\"metadata\":{\"nextCursor\":\"2|99\",\"totalItems\":\"many\"}}");
        using var client = Client(handler);
        var search = new BrowseSearch(client, new FakeKeys(), BrowseFilter.Default, null);

        await search.LoadNextAsync(_ => true);

        search.Models.Select(m => m.Id).Should().Equal(1, 2, 3);
        search.Problem.Should().BeNull();
        handler.Urls.Count(u => u.Contains("cursor=2|99")).Should().Be(1, "page 2 is asked");
    }

    [Fact]
    public async Task ACursorThatCannotBeRead_IsAProblem_NotTheEnd()
    {
        using var client = Client(new Handler(_ => "{\"items\":[" + Item(1) + "],\"metadata\":{\"nextCursor\":{\"a\":1}}}"));
        var search = new BrowseSearch(client, new FakeKeys(), BrowseFilter.Default, null);

        await search.LoadNextAsync(_ => true);

        search.Problem.Should().Be("Civitai's answer could not be read.");
    }

    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public async Task ABooleanCursor_IsAProblem_NotASilentEnd(string cursor)
    {
        // Review round 2 of #44: the cursor's converter read any token it did not know as "no more pages".
        using var client = Client(new Handler(_ => "{\"items\":[" + Item(1) + "],\"metadata\":{\"nextCursor\":" + cursor + "}}"));
        var search = new BrowseSearch(client, new FakeKeys(), BrowseFilter.Default, null);

        await search.LoadNextAsync(_ => true);

        search.Problem.Should().Be("Civitai's answer could not be read.");
        search.Models.Should().BeEmpty("a page that cannot say whether it is the last is not shown as the whole result");
    }

    // ---- Fix 3: a text search that fails half-way ----

    [Fact]
    public async Task TextSearch_FailingMidBatch_IsSorted_AndTheTagQueryIsAskedOnTheRetry()
    {
        var civitai = new Mock<ICivitaiClient>();
        var queries = new List<CivitaiModelsQuery>();
        var fail = true;
        civitai.Setup(c => c.GetModelsAsync(It.IsAny<CivitaiModelsQuery?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns((CivitaiModelsQuery? q, string? _, CancellationToken _) =>
            {
                queries.Add(q!);
                if (q!.Tag is not null) return Task.FromResult(Page([Model(900, downloads: 9999)]));
                if (q.Cursor is null) return Task.FromResult(Page([Model(1, downloads: 10), Model(2, downloads: 500), Model(3, downloads: 50)], next: "c2"));
                if (fail) return Task.FromException<CivitaiPagedResponse<CivitaiModel>>(new HttpRequestException("down"));
                return Task.FromResult(Page([Model(4, downloads: 100)]));
            });
        var search = new BrowseSearch(civitai.Object, new FakeKeys(), BrowseFilter.Default with { Sort = BrowseSort.MostDownloaded }, "pixel art");

        await search.LoadNextAsync(_ => true);

        search.Problem.Should().Be(BrowseSearch.FailedText);
        search.Models.Select(m => m.Id).Should().Equal([2, 3, 1], "what loaded is shown in the chosen order");
        queries.Count(q => q.Tag is not null).Should().Be(0, "the first batch has not finished");

        fail = false;
        await search.LoadNextAsync(_ => true);

        queries.Count(q => q.Tag is not null).Should().Be(1, "the first batch finished on the retry");
        search.Models.Select(m => m.Id).Should().Equal(900, 2, 4, 3, 1);

        await search.LoadNextAsync(_ => true);
        queries.Count(q => q.Tag is not null).Should().Be(1, "once per search");
    }

    // ---- Fix 4: the same unreadable model in two answers ----

    [Fact]
    public async Task UnreadableItem_InPageAndTagQuery_IsCountedOnce()
    {
        const string bad = """{"id":"nope","name":"bad"}""";
        var handler = new Handler(_ => "{\"items\":[" + Item(1) + "," + bad + "],\"metadata\":{}}");
        using var client = Client(handler);
        var search = new BrowseSearch(client, new FakeKeys(), BrowseFilter.Default, "pixel art");

        await search.LoadNextAsync(_ => true);

        handler.Urls.Should().HaveCount(2, "the text page and its tag query");
        search.Models.Select(m => m.Id).Should().Equal(1);
        search.Unreadable.Should().Be(1);
    }

    [Fact]
    public async Task AnUnreadableItemWithoutAnId_IsCountedEachTime()
    {
        const string bad = """{"name":"bad","modelVersions":"x"}""";
        using var client = Client(new Handler(_ => "{\"items\":[" + Item(1) + "," + bad + "],\"metadata\":{}}"));
        var search = new BrowseSearch(client, new FakeKeys(), BrowseFilter.Default, "pixel art");

        await search.LoadNextAsync(_ => true);

        search.Unreadable.Should().Be(2);
    }

    // ---- Fix 5: what the text note says ----

    [Fact]
    public void TheTextNote_SaysWhatCivitaiDoes()
    {
        var plain = BrowseVisibility.View([Model(1)], BrowseFilter.Default, ContentMode.Nsfw, InstalledLoras.None, false, false, 0, null, "pixel art");
        var withBaseModels = BrowseVisibility.View([Model(1)], BrowseFilter.Default with { BaseModels = ["Pony"] }, ContentMode.Nsfw, InstalledLoras.None, false, false, 0, null, "pixel art");

        plain.Note.Should().Be("With a search text Civitai orders by relevance. The sort order you chose is applied here, to what has loaded.");
        withBaseModels.Note.Should().Be("With a search text Civitai orders by relevance. The sort order you chose is applied here, to what has loaded. Base models are filtered page by page, so a page can bring few results.");
    }
}
