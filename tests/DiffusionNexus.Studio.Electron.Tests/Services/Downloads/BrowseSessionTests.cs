using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads.Civitai.Browse;
using DiffusionNexus.Studio.Electron.Services.Downloads;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Downloads;

/// <summary>Browse Civitai's state in one window (review round 1 of #44): searches replace each other, loads never fault.</summary>
public sealed class BrowseSessionTests
{
    private readonly Mock<ICivitaiClient> _civitai = new();
    private readonly Mock<ICivitaiBaseModelCatalog> _catalog = new();
    private readonly FakeLoraLibrary _library = new();
    private readonly FakeStudioSettingsStore _settings = new();
    private readonly FakeContentModeService _mode = new() { Mode = ContentMode.Nsfw };
    private readonly FakeStudioDatabase _database = new();
    private readonly List<(CivitaiModelsQuery Query, CancellationToken Token)> _asked = [];
    private Func<CivitaiModelsQuery, Task<CivitaiPagedResponse<CivitaiModel>>> _answer = _ => Task.FromResult(Page(1, 2));

    public BrowseSessionTests()
    {
        _civitai.Setup(c => c.GetModelsAsync(It.IsAny<CivitaiModelsQuery?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns((CivitaiModelsQuery? q, string? _, CancellationToken ct) =>
            {
                lock (_asked) _asked.Add((q!, ct));
                return _answer(q!);
            });
        _catalog.Setup(c => c.GetBaseModelsAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync(["Pony", "SDXL 1.0"]);
    }

    private BrowseSession Session() => new(_civitai.Object, new Mock<IApiKeys>().Object, _catalog.Object, _settings, _library, _database, _mode);

    internal static CivitaiModel Model(int id) => new()
    {
        Id = id,
        Name = $"Model {id}",
        Type = CivitaiModelType.LORA,
        ModelVersions =
        [
            new CivitaiModelVersion
            {
                Id = id * 10, ModelId = id, Name = "v1", BaseModel = "SDXL 1.0", PublishedAt = DateTimeOffset.Parse("2026-11-01T00:00:00Z"),
                Files = [new CivitaiModelFile { Id = id * 100, Name = $"m{id}.safetensors", SizeKB = 1024, Primary = true, DownloadUrl = "https://x/y" }],
            },
        ],
    };

    private static CivitaiPagedResponse<CivitaiModel> Page(params int[] ids) => new() { Items = [.. ids.Select(Model)] };

    private int Asked
    {
        get { lock (_asked) return _asked.Count; }
    }

    [Fact]
    public async Task ANewSearch_ReplacesTheOld_AndUnsubscribesIt()
    {
        var held = new TaskCompletionSource<CivitaiPagedResponse<CivitaiModel>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _answer = q => q.Query == "cat" ? held.Task : Task.FromResult(Page(7));
        var session = Session();
        await session.StartAsync("cat");
        var cat = session.Search!;
        await Wait.Until(() => Asked == 1, "the first search to ask");

        session.Begin(session.Filter, "dog");
        await Wait.Until(() => session.Search!.HasLoaded, "the second search");
        var raised = 0;
        session.Changed += () => Interlocked.Increment(ref raised);

        held.SetResult(Page(8, 9));
        await Wait.Until(() => !cat.IsLoading, "the first search to end");

        session.Search.Should().NotBeSameAs(cat);
        session.Search!.Models.Select(m => m.Id).Should().Equal(7);
        cat.Models.Should().BeEmpty("a cancelled batch adds nothing");
        raised.Should().Be(0, "the old search is no longer listened to");
    }

    [Fact]
    public async Task LoadMoreTwice_IsOneBatch()
    {
        _answer = _ => Task.FromResult(new CivitaiPagedResponse<CivitaiModel> { Items = [.. Enumerable.Range(1, 60).Select(Model)], Metadata = new() { NextCursor = "c2" } });
        var session = Session();
        await session.StartAsync("");
        await Wait.Until(() => session.Search!.HasLoaded, "the first batch");

        var heldAgain = new TaskCompletionSource<CivitaiPagedResponse<CivitaiModel>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _answer = _ => heldAgain.Task;
        var asked = Asked;
        var one = session.LoadMoreAsync();
        var two = session.LoadMoreAsync();
        heldAgain.SetResult(Page(3));
        await Task.WhenAll(one, two);

        Asked.Should().Be(asked + 1, "the second call gets the running batch");
    }

    [Fact]
    public async Task AFailingLoad_IsAProblem_NotAFault()
    {
        _answer = _ => Task.FromException<CivitaiPagedResponse<CivitaiModel>>(new InvalidOperationException("nobody expected this"));
        var session = Session();

        var start = session.StartAsync("");
        await start;
        await Wait.Until(() => session.Search!.HasLoaded, "the batch");

        start.IsCompletedSuccessfully.Should().BeTrue();
        session.Search!.Problem.Should().Be("Civitai's answer could not be read.");
        var more = session.LoadMoreAsync();
        await more;
        more.IsCompletedSuccessfully.Should().BeTrue("\"Try again\" never faults either");
    }

    [Fact]
    public async Task RefreshInstalled_ReadsTheLibrary_WithoutAskingCivitai()
    {
        var session = Session();
        await session.StartAsync("");
        await Wait.Until(() => session.Search!.HasLoaded, "the batch");
        var asked = Asked;
        var raised = 0;
        session.Changed += () => Interlocked.Increment(ref raised);

        _library.Installed = new InstalledLoras(new HashSet<int> { 10 }, new HashSet<string>(StringComparer.Ordinal));
        await session.RefreshInstalledAsync();

        session.Installed.CivitaiVersionIds.Should().Contain(10);
        raised.Should().BeGreaterThan(0);
        Asked.Should().Be(asked);
    }

    // ---- Review Focus 1, pinned (review round 1, Fix 12): a second search while a batch is loading ----

    public static TheoryData<string> Replacements => new() { "text", "filter", "link" };

    [Theory]
    [MemberData(nameof(Replacements))]
    public async Task ASecondSearch_CancelsTheRunningBatch_DropsItsAnswer_AndIsTheBusyOne(string how)
    {
        var first = new TaskCompletionSource<CivitaiPagedResponse<CivitaiModel>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<CivitaiPagedResponse<CivitaiModel>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var link = new TaskCompletionSource<CivitaiModel?>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken linkToken = default;
        _civitai.Setup(c => c.GetModelAsync(5, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns((int _, string? _, CancellationToken ct) => { linkToken = ct; return link.Task; });
        _answer = _ => Asked == 1 ? first.Task : second.Task;
        var session = Session();
        await session.StartAsync("cat");
        await Wait.Until(() => Asked == 1, "the first batch to ask");
        var running = session.Search!;
        var runningToken = _asked[0].Token;

        switch (how)
        {
            case "text":
                session.Begin(session.Filter, "dog");
                break;
            case "filter":
                session.Begin(session.Filter with { Sort = BrowseSort.HighestRated }, "cat");
                break;
            default:
                session.Begin(session.Filter, "https://civitai.com/models/5");
                break;
        }

        runningToken.IsCancellationRequested.Should().BeTrue("the running batch is cancelled");
        var replacement = session.Search!;
        replacement.Should().NotBeSameAs(running);
        await Wait.Until(() => how == "link" ? linkToken != default : Asked == 2, "the new search to ask");
        replacement.IsLoading.Should().BeTrue("busy is the new search's");

        // The old answer arrives late: nothing of it shows, and busy is still the new search's.
        first.SetResult(Page(8, 9));
        await Wait.Until(() => !running.IsLoading, "the old batch to drop its answer");
        running.Models.Should().BeEmpty();
        session.Search.Should().BeSameAs(replacement);
        replacement.IsLoading.Should().BeTrue();

        if (how == "link") link.SetResult(Model(5)); else second.SetResult(Page(7));
        await Wait.Until(() => !replacement.IsLoading, "the new search");
        replacement.Models.Select(m => m.Id).Should().Equal(how == "link" ? 5 : 7);
    }

    [Fact]
    public async Task WhatIsInstalled_HasThreeAnswers()
    {
        var session = Session();
        _database.Status = DiffusionNexus.Studio.Data.Store.DatabaseStatus.Opening;
        _library.InstalledError = new InvalidOperationException("Studio's library is still opening.");
        await session.StartAsync("");
        session.InstalledIs.Should().Be(InstalledKnowledge.NotYet);

        _library.InstalledError = null;
        _database.SetStatus(DiffusionNexus.Studio.Data.Store.DatabaseStatus.Ready);
        await Wait.Until(() => session.InstalledIs == InstalledKnowledge.Known, "the read once the library is ready");

        _library.InstalledError = new InvalidOperationException("Studio's library could not be opened: the disk is gone");
        _database.SetStatus(DiffusionNexus.Studio.Data.Store.DatabaseStatus.Unavailable, "the disk is gone");
        await Wait.Until(() => session.InstalledIs == InstalledKnowledge.Unavailable, "the library failing");
        session.LibraryProblem.Should().Be("Studio's library could not be opened: the disk is gone");
    }

    [Fact]
    public async Task ATextHandedOverDuringTheStart_IsTheOneSearched()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _library.InstalledGate = gate.Task;
        var session = Session();

        var start = session.StartAsync("");
        var again = session.StartAsync("dog");
        gate.SetResult();
        await Task.WhenAll(start, again);

        session.Search!.Text.Should().Be("dog");
    }
}
