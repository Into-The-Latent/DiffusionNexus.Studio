using Bunit;
using DiffusionNexus.Studio.Civitai;
using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Downloads;
using DiffusionNexus.Studio.Downloads.Civitai;
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Components.Pages.BrowseCivitai;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Downloads;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Sections;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.BrowseCivitai;

/// <summary>
/// Browse Civitai: the page over the real session, search and offers, with a fake Civitai client, queue and library.
/// Nothing here calls Civitai; no wait is real time (the page's wait after a text is replaced).
/// </summary>
public sealed class BrowseCivitaiPageTests : BunitContext
{
    private const string Root = @"X:\Fixture\Loras";

    // Under load (a whole solution's run) bunit's default second is not enough: as the Settings sections' tests (#63 review round 1).
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private readonly Mock<ICivitaiClient> _civitai = new();
    private readonly Mock<ICivitaiBaseModelCatalog> _catalog = new();
    private readonly FakeLoraLibrary _library = new();
    private readonly FakeStudioDatabase _database = new();
    private readonly FakeDownloads _downloads = new();
    private readonly FakeWaitlist _waitlist = new();
    private readonly FakeContentModeService _mode = new() { Mode = ContentMode.Nsfw };
    private readonly FakeStudioSettingsStore _settings = new();
    private readonly FakeDesktopShell _shell = new();
    private readonly List<CivitaiModelsQuery> _queries = [];
    private Func<CivitaiModelsQuery, Task<CivitaiPagedResponse<CivitaiModel>>> _answer;

    public BrowseCivitaiPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        BrowseCivitaiPage.Delay = _ => Task.CompletedTask;

        _answer = _ => Task.FromResult(Page(Model(1), Model(2), Model(3)));
        _civitai.Setup(c => c.GetModelsAsync(It.IsAny<CivitaiModelsQuery?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns((CivitaiModelsQuery? q, string? _, CancellationToken _) =>
            {
                _queries.Add(q!);
                return _answer(q!);
            });
        _catalog.Setup(c => c.GetBaseModelsAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(["Pony", "SDXL 1.0", "Flux.1 D"]);
        _settings.Settings = new StudioSettings(UpdateChannel.Stable,
            Imported: ImportedSettings.None with { LoraFolders = [new(Root, true)] }, LoraSortByCategory: false);

        var keys = new Mock<IApiKeys>();
        var offers = new CivitaiOffers(_civitai.Object, _library, _downloads, _settings, keys.Object);

        Services.AddSingleton(_civitai.Object);
        Services.AddSingleton(_catalog.Object);
        Services.AddSingleton(keys.Object);
        Services.AddSingleton<ILoraLibrary>(_library);
        Services.AddSingleton<IStudioDatabase>(_database);
        Services.AddSingleton<IDownloads>(_downloads);
        Services.AddSingleton<DiffusionNexus.Studio.Downloads.Waitlist.IWaitlist>(_waitlist);
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<IContentModeService>(_mode);
        Services.AddSingleton<IStudioSettingsStore>(_settings);
        Services.AddSingleton<IDesktopShell>(_shell);
        Services.AddSingleton<ICivitaiOffers>(offers);
        Services.AddScoped<BrowseSession>();
        Services.AddScoped<PageSearch>();
        Services.AddScoped<DownloadPrompt>();
        Services.AddScoped<DownloadsPanelState>();
        Services.AddSingleton<LoraFolderChanges>();
        Services.AddSingleton<ModelFolderChanges>();
        Services.AddSingleton<DiffusionNexus.Studio.Data.Legacy.ILegacyImportService>(new FakeLegacyImportService());
        Services.AddScoped<WindowFocus>();
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    protected override void Dispose(bool disposing)
    {
        BrowseCivitaiPage.Delay = BrowseCivitaiPage.DefaultDelay;
        base.Dispose(disposing);
    }

    // ---------- helpers ----------

    private static readonly DateTimeOffset Future = DateTimeOffset.UtcNow.AddDays(7);

    /// <summary>A LoRA with one free version, id × 10, unless a state is asked for.</summary>
    private static CivitaiModel Model(int id, bool nsfw = false, bool earlyAccess = false, bool paid = false, int downloads = 1200, int likes = 45) =>
        new()
        {
            Id = id,
            Name = $"Model {id}",
            Type = CivitaiModelType.LORA,
            Nsfw = nsfw,
            Tags = ["style"],
            Creator = new CivitaiCreator { Username = "maker" },
            Stats = new CivitaiModelStats { DownloadCount = downloads, ThumbsUpCount = likes },
            ModelVersions =
            [
                new CivitaiModelVersion
                {
                    Id = id * 10,
                    ModelId = id,
                    Name = "v1",
                    BaseModel = "SDXL 1.0",
                    PublishedAt = DateTimeOffset.Parse("2026-11-01T00:00:00Z"),
                    EarlyAccessDeadline = earlyAccess ? Future : null,
                    PaidAccess = paid ? new CivitaiPaidAccess { Permanent = true } : null,
                    Files =
                    [
                        new CivitaiModelFile
                        {
                            Id = id * 100, Name = $"model-{id}.safetensors", SizeKB = 2048, Primary = true,
                            DownloadUrl = $"https://civitai.com/api/download/models/{id * 10}",
                        },
                    ],
                    Images = [new CivitaiModelImage { Id = id, Url = $"https://image.civitai.com/x/{id}.jpeg", NsfwLevel = nsfw ? 8 : 1, Width = 512, Height = 512 }],
                },
            ],
        };

    private static CivitaiPagedResponse<CivitaiModel> Page(params CivitaiModel[] models) => PageWith(null, models);

    private static CivitaiPagedResponse<CivitaiModel> PageWith(string? next, params CivitaiModel[] models) =>
        new() { Items = models, Metadata = new CivitaiPaginationMetadata { NextCursor = next } };

    private IRenderedComponent<IComponent> RenderPage() =>
        Render(b =>
        {
            b.OpenComponent<SectionOutlet>(0);
            b.AddAttribute(1, nameof(SectionOutlet.SectionName), MainLayout.HeaderSection);
            b.CloseComponent();
            b.OpenComponent<BrowseCivitaiPage>(2);
            b.CloseComponent();
        });

    private IRenderedComponent<IComponent> RenderWithCards(int count = 3)
    {
        var cut = RenderPage();
        cut.WaitForAssertion(() => cut.FindAll(".bc-card").Should().HaveCount(count), Patience);
        return cut;
    }

    private PageSearch Search => Services.GetRequiredService<PageSearch>();

    private DownloadPrompt Prompt => Services.GetRequiredService<DownloadPrompt>();

    private static AngleSharp.Dom.IElement CardOf(IRenderedComponent<IComponent> cut, string name) =>
        cut.FindAll(".sgrid-tile").Single(t => t.GetAttribute("aria-label") == name);

    private static IReadOnlyList<string> CardNames(IRenderedComponent<IComponent> cut) =>
        [.. cut.FindAll(".sgrid-tile").Select(t => t.GetAttribute("aria-label")!)];

    private static string Notes(IRenderedComponent<IComponent> cut) => cut.Find(".bc-notes").TextContent;

    private static InstalledLoras Installed(params int[] versionIds) => new(versionIds.ToHashSet(), new HashSet<string>(StringComparer.Ordinal));

    // ---------- first visit, coming back, the prerender ----------

    [Fact]
    public void FirstVisit_AsksOnce_AndShowsCards()
    {
        var cut = RenderWithCards();

        _queries.Should().ContainSingle();
        CardNames(cut).Should().Equal("Model 1", "Model 2", "Model 3");
        cut.Find(".bc-count").TextContent.Should().Be("3 results");
        cut.Find(".crumb").TextContent.Should().Be("Browse Civitai");
        var card = CardOf(cut, "Model 1");
        card.QuerySelector(".bc-nm")!.TextContent.Should().Be("Model 1");
        card.QuerySelector(".bc-by")!.TextContent.Should().Be("maker · Style");
        card.QuerySelector(".bc-low")!.TextContent.Should().Contain("SDXL 1.0").And.Contain("↓ 1.2k").And.Contain("♥ 45");
    }

    [Fact]
    public async Task ComingBack_AsksNothing()
    {
        RenderWithCards();
        await DisposeComponentsAsync();

        var again = RenderPage();

        again.WaitForAssertion(() => CardNames(again).Should().Equal("Model 1", "Model 2", "Model 3"));
        _queries.Should().ContainSingle("the window's session keeps the results");
    }

    [Fact]
    public async Task ComingBack_WithAText_PutsItBackInTheBox_AndAsksNothing()
    {
        var cut = RenderWithCards();
        await cut.InvokeAsync(() => Search.SetText("cat"));
        cut.WaitForAssertion(() => _queries.Select(q => q.Query).Should().Contain("cat"));
        var asked = _queries.Count;
        await DisposeComponentsAsync();

        // Another page: the box starts empty there.
        Search.Clear();
        var again = RenderPage();

        again.WaitForAssertion(() => again.FindAll(".bc-card").Should().NotBeEmpty());
        Search.Text.Should().Be("cat", "the box says what the results are for");
        _queries.Should().HaveCount(asked);
    }

    [Fact]
    public void NoRequest_InThePrerender()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));

        var cut = RenderPage();

        cut.Find(".crumb").TextContent.Should().Be("Browse Civitai");
        cut.FindAll(".bc-card").Should().BeEmpty();
        _queries.Should().BeEmpty();
        _civitai.Invocations.Should().BeEmpty();
        _catalog.Invocations.Should().BeEmpty();
        _settings.LoadCalls.Should().Be(0);
    }

    // ---------- a card ----------

    public static TheoryData<string, string, string?, bool> States => new()
    {
        // state, button, badge, enabled
        { "free", "Download v1 · 2.0 MB", null, true },
        { "installed", "Installed", "Installed", false },
        { "queued", "Downloading…", null, true },
        { "early", "Wait 7 days", "Early access", true },
        { "paid", "Buy on Civitai", "Paid", true },
    };

    [Theory]
    [MemberData(nameof(States))]
    public void ACard_ShowsStateBadgesAndButton(string state, string button, string? badge, bool enabled)
    {
        var model = Model(1, earlyAccess: state == "early", paid: state == "paid");
        _answer = _ => Task.FromResult(Page(model));
        if (state == "installed") _library.Installed = Installed(10);
        if (state == "queued")
        {
            _downloads.Current = new DownloadsSnapshot(
                [FakeDownloads.Job(FakeDownloads.Request(key: "civitai:file:100") with { CivitaiModelId = 1 }, DownloadState.Running, done: 1, total: 4)], false);
        }

        var cut = RenderWithCards(1);

        var go = cut.Find(".bc-go");
        go.TextContent.Trim().Should().Be(button);
        go.HasAttribute("disabled").Should().Be(!enabled);
        var badges = cut.FindAll(".bc-badges .chip").Select(c => c.TextContent.Trim()).ToList();
        if (badge is null) badges.Should().BeEmpty();
        else badges.Should().Equal(badge);
        cut.FindAll(".bc-bar").Should().HaveCount(state == "queued" ? 1 : 0, "the bar shows while one of its versions downloads");
    }

    [Fact]
    public void AnotherVersionInstalled_IsCounted()
    {
        // #63: the other version is often for another base model, not an older one: the badge counts.
        var model = Model(1);
        var newer = model.ModelVersions[0] with { Id = 11, Name = "v2", PublishedAt = DateTimeOffset.Parse("2026-12-01T00:00:00Z") };
        _answer = _ => Task.FromResult(Page(model with { ModelVersions = [newer, model.ModelVersions[0]] }));
        _library.Installed = Installed(10);

        var cut = RenderWithCards(1);

        cut.FindAll(".bc-badges .chip").Select(c => c.TextContent.Trim()).Should().Equal("1 version installed");
        cut.Find(".bc-go").TextContent.Trim().Should().StartWith("Download v2");
        cut.Find(".bc-more").TextContent.Trim().Should().Be("2 ▾");
    }

    [Fact]
    public void TheNewestAndAnotherInstalled_IsOneBadge_ThatAgreesWithTheDialog()
    {
        var model = Model(1);
        var newer = model.ModelVersions[0] with { Id = 11, Name = "v2", PublishedAt = DateTimeOffset.Parse("2026-12-01T00:00:00Z") };
        var newest = model.ModelVersions[0] with { Id = 12, Name = "v3", PublishedAt = DateTimeOffset.Parse("2026-12-10T00:00:00Z") };
        _answer = _ => Task.FromResult(Page(model with { ModelVersions = [newest, newer, model.ModelVersions[0]] }));
        _library.Installed = Installed(12, 10);

        var cut = RenderWithCards(1);

        cut.FindAll(".bc-badges .chip").Select(c => c.TextContent.Trim()).Should().Equal("2 versions installed");
        cut.Find(".bc-go").TextContent.Trim().Should().Be("Installed");

        // The dialog's rows say "Installed" for exactly the versions the badge counts (Review Focus 4).
        cut.Find(".bc-more").Click();
        Prompt.Current!.Offer!.Versions.Count(v => v.State == OfferState.Installed).Should().Be(2);
    }

    [Fact]
    public void AnEarlyAccessCard_OffersToWait_AndToasts()
    {
        _answer = _ => Task.FromResult(Page(Model(1, earlyAccess: true)));
        var cut = RenderWithCards(1);

        var wait = cut.Find(".bc-go");
        wait.TextContent.Trim().Should().Be("Wait 7 days");
        wait.GetAttribute("title").Should().Be("Put it on the waitlist. Studio says when it is free.");
        wait.Click();

        _waitlist.Adds.Should().ContainSingle().Which.VersionId.Should().Be(10);
        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("Model 1 v1 is on the waitlist: free in 7 days"));
        cut.WaitForAssertion(() => cut.Find(".bc-go").TextContent.Trim().Should().Be("On the waitlist"));
        cut.Find(".bc-badges .chip").TextContent.Trim().Should().Be("Early access", "the badge stays");
        cut.FindAll(".sgrid-tile.sel").Should().BeEmpty("a button never selects its card");
        _downloads.Added.Should().BeEmpty();

        cut.Find(".toast .text-button").Click();
        Services.GetRequiredService<DownloadsPanelState>().Tab.Should().Be(DownloadsPanelState.Waitlist);
        Services.GetRequiredService<DownloadsPanelState>().IsOpen.Should().BeTrue();
    }

    [Fact]
    public void AnEarlyAccessCard_WithoutADate_ToastsWithoutOne()
    {
        var model = Model(1, earlyAccess: true);
        var version = model.ModelVersions[0] with { EarlyAccessDeadline = null, PaidAccess = new CivitaiPaidAccess { Permanent = false } };
        _answer = _ => Task.FromResult(Page(model with { ModelVersions = [version] }));
        var cut = RenderWithCards(1);

        cut.Find(".bc-go").TextContent.Trim().Should().Be("Wait");
        cut.Find(".bc-go").Click();

        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("Model 1 v1 is on the waitlist").And.NotContain("free in"));
    }

    [Fact]
    public void APaidCard_DoesNot()
    {
        _answer = _ => Task.FromResult(Page(Model(1, paid: true)));
        var cut = RenderWithCards(1);

        cut.Find(".bc-go").TextContent.Trim().Should().Be("Buy on Civitai");
        cut.Markup.Should().NotContain("Wait").And.NotContain("waitlist");
        _waitlist.Adds.Should().BeEmpty();
    }

    [Fact]
    public void PaidButton_OpensThePage()
    {
        _answer = _ => Task.FromResult(Page(Model(1, paid: true)));
        var cut = RenderWithCards(1);

        cut.Find(".bc-go").Click();

        _shell.OpenedUrls.Should().Equal("https://civitai.com/models/1?modelVersionId=10");
        cut.Find(".sgrid-tile").ClassList.Should().NotContain("sel", "a button never selects its card");
    }

    // ---------- downloading ----------

    [Fact]
    public async Task TheRowDownloadsGoTo_DecidesWhereTheOneClickGoes()
    {
        // #63: the folder and the ticks are picked on the page; the one click reads the settings when it runs.
        const string second = @"Y:\Second";
        _settings.Settings = _settings.Settings with { Imported = ImportedSettings.None with { LoraFolders = [new(Root, true), new(second, true)] } };
        var cut = RenderWithCards();
        cut.WaitForAssertion(() => cut.Find(".bc-target select").GetAttribute("value").Should().Be("0"), Patience);
        cut.Find(".bc-tools").NextElementSibling!.ClassList.Should().Contain("bc-target", "the row sits between the toolbar and the notes");

        await cut.InvokeAsync(() => cut.Find(".bc-target select").Change("1"));
        cut.WaitForAssertion(() => _settings.Settings.LoraDownloadFolder.Should().Be(second), Patience);
        CardOf(cut, "Model 2").QuerySelector(".bc-go")!.Click();

        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle(), Patience);
        _downloads.Added[0].Single().TargetDirectory.Should().Be(@"Y:\Second\SDXL 1.0");

        await cut.InvokeAsync(() => cut.Find(".bc-by-base").Change(false));
        cut.WaitForAssertion(() => _settings.Settings.LoraSortByBaseModel.Should().BeFalse(), Patience);
        CardOf(cut, "Model 3").QuerySelector(".bc-go")!.Click();

        cut.WaitForAssertion(() => _downloads.Added.Should().HaveCount(2), Patience);
        _downloads.Added[1].Single().TargetDirectory.Should().Be(second, "no base-model part");
    }

    [Fact]
    public void TheRowDownloadsGoTo_FollowsTheSide()
    {
        _settings.Settings = _settings.Settings with
        {
            Imported = _settings.Settings.Imported with { BaseModelFolders = [new(@"X:\Fixture\Models", true, true)] },
        };
        var cut = RenderWithCards();
        cut.WaitForAssertion(() => cut.FindAll(".bc-target option").Select(o => o.TextContent).Should().Equal(Root), Patience);
        cut.FindAll(".bc-by-base").Should().ContainSingle();

        cut.FindAll(".bc-side button").Single(b => b.TextContent == "Models").Click();

        cut.WaitForAssertion(() => cut.FindAll(".bc-target option").Select(o => o.TextContent).Should().Equal(@"X:\Fixture\Models"), Patience);
        cut.FindAll(".bc-by-base").Should().BeEmpty();
    }

    [Fact]
    public void OneClick_AddsTheNewestFreeVersion_AndToasts()
    {
        var cut = RenderWithCards();

        CardOf(cut, "Model 2").QuerySelector(".bc-go")!.Click();

        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle());
        var request = _downloads.Added[0].Should().ContainSingle().Subject;
        request.Key.Should().Be("civitai:file:200");
        request.AskedBy.Should().Be("Browse");
        request.TargetDirectory.Should().Be(@"X:\Fixture\Loras\SDXL 1.0");
        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain(@"Model 2 v1 is downloading to Loras\SDXL 1.0"));
        Prompt.Current.Should().BeNull();
        cut.FindAll(".sgrid-tile.sel").Should().BeEmpty();

        cut.Find(".toast .text-button").Click();
        Services.GetRequiredService<DownloadsPanelState>().IsOpen.Should().BeTrue();
    }

    [Fact]
    public void OneClick_WithoutALoraFolder_OpensTheDialog()
    {
        _settings.Settings = new StudioSettings(UpdateChannel.Stable);
        var cut = RenderWithCards();

        CardOf(cut, "Model 2").QuerySelector(".bc-go")!.Click();

        cut.WaitForAssertion(() => Prompt.Current.Should().NotBeNull());
        Prompt.Current!.Offer!.ModelId.Should().Be(2);
        Prompt.Current.AskedBy.Should().Be("Browse");
        _downloads.Added.Should().BeEmpty();
    }

    [Fact]
    public void TheArrow_OpensTheDialog()
    {
        var cut = RenderWithCards();

        CardOf(cut, "Model 3").QuerySelector(".bc-more")!.Click();

        Prompt.Current!.Offer!.ModelId.Should().Be(3);
        Prompt.Current.Offer.Versions.Should().ContainSingle().Which.State.Should().Be(OfferState.Free);
        cut.FindAll(".sgrid-tile.sel").Should().BeEmpty();
    }

    [Fact]
    public void DoubleClick_OpensTheDialog()
    {
        var cut = RenderWithCards();

        CardOf(cut, "Model 1").DoubleClick();

        Prompt.Current!.Offer!.ModelId.Should().Be(1);
        Prompt.Current.AskedBy.Should().Be("Browse");
    }

    [Fact]
    public void Selecting_ThenDownloadN_OpensTheDialogForSeveral()
    {
        _answer = _ => Task.FromResult(Page(Model(1), Model(2), Model(3, paid: true)));
        var cut = RenderWithCards();

        CardOf(cut, "Model 1").Click();
        CardOf(cut, "Model 2").Click(new MouseEventArgs { CtrlKey = true });
        CardOf(cut, "Model 3").Click(new MouseEventArgs { CtrlKey = true });

        cut.Find(".sbar-count").TextContent.Should().Be("3 selected");
        cut.Find(".bc-download-n").TextContent.Trim().Should().Be("Download 2");
        cut.Find(".bc-cannot").TextContent.Trim().Should().Be("1 of them cannot be downloaded now");

        cut.Find(".bc-download-n").Click();

        Prompt.Current!.Several!.Select(o => o.ModelId).Should().Equal(1, 2);
        Prompt.Current.AskedBy.Should().Be("Browse");
    }

    [Fact]
    public void AfterTheDialogAdded_TheSelectionIsCleared()
    {
        var cut = RenderWithCards();
        CardOf(cut, "Model 1").Click();
        CardOf(cut, "Model 2").Click(new MouseEventArgs { CtrlKey = true });
        cut.Find(".bc-download-n").Click();

        cut.InvokeAsync(() => Prompt.ReportAdded(Prompt.Current!, new DownloadsAdded(2, [])));

        cut.WaitForAssertion(() => cut.FindAll(".sgrid-tile.sel").Should().BeEmpty());
    }

    [Fact]
    public void Selecting_OneFreeCard_OpensTheDialogOfSeveral()
    {
        // "Download {n}" is always the selection's dialog, also for one: its additions clear the selection.
        var cut = RenderWithCards();

        CardOf(cut, "Model 2").Click();
        cut.Find(".bc-download-n").Click();

        Prompt.Current!.Several!.Select(o => o.ModelId).Should().Equal(2);
    }

    [Fact]
    public void NothingSelectedThatIsFree_DownloadNIsOff()
    {
        _answer = _ => Task.FromResult(Page(Model(1, paid: true)));
        var cut = RenderWithCards(1);

        cut.Find(".sgrid-tile").Click();

        cut.Find(".bc-download-n").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void ADownloadThatFinishes_TurnsItsCardToInstalled_AndRendersOnlyThatCard()
    {
        var job = FakeDownloads.Job(FakeDownloads.Request(key: "civitai:file:200") with { CivitaiModelId = 2 }, DownloadState.Running, done: 1, total: 4);
        _downloads.Current = new DownloadsSnapshot([job], false);
        var cut = RenderWithCards();
        CardOf(cut, "Model 1").Click();
        var renders = cut.FindComponents<CivitaiCard>().ToDictionary(c => c.Instance.Card.ModelId, c => c.Instance.Renders);
        CardOf(cut, "Model 2").QuerySelector(".bc-go")!.TextContent.Trim().Should().Be("Downloading…");

        // The file arrives: the queue says so, the library has the version.
        _library.Installed = Installed(20);
        _downloads.Current = new DownloadsSnapshot([job with { State = DownloadState.Done }], false);
        cut.InvokeAsync(_downloads.RaiseChanged);
        cut.InvokeAsync(_library.RaiseCardsChanged);

        cut.WaitForAssertion(() => CardOf(cut, "Model 2").QuerySelector(".bc-go")!.TextContent.Trim().Should().Be("Installed"));
        _queries.Should().ContainSingle("what is installed is read again from the library, Civitai is asked nothing");
        foreach (var card in cut.FindComponents<CivitaiCard>().Where(c => c.Instance.Card.ModelId != 2))
            card.Instance.Renders.Should().Be(renders[card.Instance.Card.ModelId], $"card {card.Instance.Card.ModelId} did not change");
        CardOf(cut, "Model 1").ClassList.Should().Contain("sel", "the selection stays");
    }

    [Fact]
    public void Progress_MovesOnlyTheBar()
    {
        var job = FakeDownloads.Job(FakeDownloads.Request(key: "civitai:file:200") with { CivitaiModelId = 2 }, DownloadState.Running, done: 1, total: 4);
        _downloads.Current = new DownloadsSnapshot([job], false);
        var cut = RenderWithCards();
        var cards = cut.FindComponents<CivitaiCard>().Select(c => c.Instance).ToList();
        var renders = cards.Select(c => c.Renders).ToList();
        cut.Find(".bc-bar i").GetAttribute("style").Should().Contain("width:25%");

        _downloads.Current = new DownloadsSnapshot([job with { BytesDone = 3 }], false);
        cut.InvokeAsync(_downloads.RaiseProgressed);

        cut.WaitForAssertion(() => cut.Find(".bc-bar i").GetAttribute("style").Should().Contain("width:75%"));
        cards.Select(c => c.Renders).Should().Equal(renders);
    }

    // ---------- searching ----------

    [Fact]
    public async Task Typing_SearchesAfterThePause_AndDropsTheOlderAnswer()
    {
        var waits = new List<TaskCompletionSource>();
        BrowseCivitaiPage.Delay = ct =>
        {
            var wait = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ct.Register(() => wait.TrySetCanceled(ct));
            lock (waits) waits.Add(wait);
            return wait.Task;
        };
        var catAnswer = new TaskCompletionSource<CivitaiPagedResponse<CivitaiModel>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _answer = q => (q.Query ?? q.Tag) switch
        {
            "cat" => catAnswer.Task,
            "dog" => Task.FromResult(Page(Model(7))),
            _ => Task.FromResult(Page(Model(1), Model(2), Model(3))),
        };
        var cut = RenderWithCards();

        // "ca" is typed and replaced before its wait ends: never asked.
        await cut.InvokeAsync(() => Search.SetText("ca"));
        await cut.InvokeAsync(() => Search.SetText("cat"));
        waits.Should().HaveCount(2);
        waits[0].Task.IsCanceled.Should().BeTrue();
        waits[1].SetResult();
        cut.WaitForAssertion(() => _queries.Select(q => q.Query).Should().Equal(null, "cat"));
        cut.WaitForAssertion(() => cut.FindAll(".bc-asking").Should().NotBeEmpty());

        // "dog" replaces the search while "cat" still waits for Civitai.
        var cat = Services.GetRequiredService<BrowseSession>().Search!;
        cat.Text.Should().Be("cat");
        await cut.InvokeAsync(() => Search.SetText("dog"));
        waits[2].SetResult();
        cut.WaitForAssertion(() => CardNames(cut).Should().Equal("Model 7"));

        // The late answer: wait until the "cat" search has finished with it, then nothing of it may show.
        catAnswer.SetResult(Page(Model(8), Model(9)));
        await Wait.Until(() => !cat.IsLoading, "the cat search to drop its answer");
        cat.Models.Should().BeEmpty();
        cut.Render();
        CardNames(cut).Should().Equal("Model 7");
        cut.FindAll(".bc-asking").Should().BeEmpty("busy is the newest search's");
        cut.Find(".bc-textnote").TextContent.Should().Be("With a search text Civitai orders by relevance. The sort order you chose is applied here, to what has loaded.");
    }

    [Fact]
    public void AFilterChange_StartsANewSearch()
    {
        var cut = RenderWithCards();

        cut.Find("select.bc-sort").Change("MostDownloaded");

        cut.WaitForAssertion(() => _queries.Should().HaveCount(2));
        _queries[1].Sort.Should().Be("Most Downloaded");

        cut.Find("select.bc-type").Change("DoRA");
        cut.WaitForAssertion(() => _queries.Should().HaveCount(3));
        _queries[2].Types.Should().Equal(CivitaiModelType.DoRA);
        _queries[2].Sort.Should().Be("Most Downloaded");

        cut.Find("select.bc-period").Change("Week");
        cut.WaitForAssertion(() => _queries.Should().HaveCount(4));
        _queries[3].Period.Should().Be(CivitaiPeriod.Week);
    }

    [Fact]
    public void ABaseModel_FromThePanel_StartsANewSearch()
    {
        var cut = RenderWithCards();

        cut.Find(".bc-tools .bmf-btn").Click();
        cut.FindAll(".bmf-item").Select(i => i.TextContent.Trim()).Should().Equal("Pony", "SDXL 1.0", "Flux.1 D");
        cut.FindAll(".bmf-item").Single(i => i.TextContent.Trim() == "Pony").QuerySelector("input")!.Change(true);

        cut.WaitForAssertion(() => _queries.Should().HaveCount(2));
        _queries[1].BaseModels.Should().Equal("Pony");
        cut.FindAll(".bmf-save").Should().BeEmpty("the page's own Save filter saves the whole filter");
    }

    [Fact]
    public void ShowTicks_HideAndCount_AndShowThemBringsThemBack()
    {
        _library.Installed = Installed(20);
        var cut = RenderWithCards();

        cut.Find(".bc-show-btn").Click();
        cut.FindAll(".bc-show-panel label").Select(l => l.TextContent.Trim()).Should().Equal("Installed", "Early access", "Paid");
        cut.FindAll(".bc-show-panel input")[0].Change(false);

        cut.WaitForAssertion(() => CardNames(cut).Should().Equal("Model 1", "Model 3"));
        cut.Find(".bc-count").TextContent.Should().Be("2 results");
        cut.Find(".bc-hidden-filter").TextContent.Should().Be("1 hidden by the filter · Show them");

        cut.Find(".bc-hidden-filter .text-button").Click();

        cut.WaitForAssertion(() => CardNames(cut).Should().Equal("Model 1", "Model 2", "Model 3"));
        cut.FindAll(".bc-hidden-filter").Should().BeEmpty();
        _queries.Should().ContainSingle("the ticks only hide what was loaded");
    }

    [Fact]
    public void SfwMode_HidesAndCounts()
    {
        _answer = _ => Task.FromResult(Page(Model(1), Model(2, nsfw: true), Model(3)));
        var cut = RenderWithCards();

        cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => CardNames(cut).Should().Equal("Model 1", "Model 3"));
        cut.Find(".bc-hidden-sfw").TextContent.Should().Be("1 hidden by SFW mode");
        cut.FindAll(".bc-card img").Should().OnlyContain(i => !i.GetAttribute("src")!.Contains("/2."));
        _queries.Should().ContainSingle();
    }

    [Fact]
    public void SaveFilter_IsOffWhenNothingChanged_AndSaves()
    {
        var cut = RenderWithCards();
        cut.Find(".bc-save").HasAttribute("disabled").Should().BeTrue();

        cut.Find("select.bc-sort").Change("HighestRated");
        cut.Find(".bc-save").HasAttribute("disabled").Should().BeFalse();
        cut.Find(".bc-save").Click();

        cut.WaitForAssertion(() => _settings.SavedBrowseFilters.Should().ContainSingle());
        _settings.SavedBrowseFilters[0].Sort.Should().Be("HighestRated");
        cut.WaitForAssertion(() => cut.Find(".bc-save").HasAttribute("disabled").Should().BeTrue());
        cut.Find(".bc-saved").TextContent.Should().Be("Saved");
    }

    [Fact]
    public void TheSavedFilter_IsUsedOnTheFirstVisit_WithANameCivitaiNoLongerLists()
    {
        _settings.Settings = _settings.Settings with
        {
            BrowseCivitaiFilter = new BrowseFilterSetting("AllLoras", ["Gone 1.0"], "MostDownloaded", "AllTime", true, true, true),
        };

        var cut = RenderWithCards();

        _queries[0].Sort.Should().Be("Most Downloaded");
        _queries[0].BaseModels.Should().Equal("Gone 1.0");
        cut.Find(".bc-tools .bmf-btn").Click();
        var gone = cut.FindAll(".bmf-item").Single(i => i.TextContent.Trim() == "Gone 1.0");
        gone.ClassList.Should().Contain("on", "a saved name is kept and shown as chosen");
    }

    [Fact]
    public void Reset_GoesToTheDefaults_NotTheSavedOnes()
    {
        _settings.Settings = _settings.Settings with
        {
            BrowseCivitaiFilter = new BrowseFilterSetting("LoCon", [], "MostDownloaded", "AllTime", true, true, true),
        };
        var cut = RenderWithCards();
        cut.Find("select.bc-sort").GetAttribute("value").Should().Be("MostDownloaded");

        cut.Find(".bc-reset").Click();

        cut.WaitForAssertion(() => _queries.Should().HaveCount(2));
        _queries[1].Sort.Should().Be("Newest");
        _queries[1].Types.Should().HaveCount(3);
        _settings.SavedBrowseFilters.Should().BeEmpty("the saved filter is untouched");
        cut.Find(".bc-save").HasAttribute("disabled").Should().BeFalse("the defaults are not what was saved");
        cut.Find(".bc-reset").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void ALink_ShowsItsCard_AndTheNote()
    {
        _civitai.Setup(c => c.GetModelAsync(5, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Model(5));
        var cut = RenderWithCards();

        cut.InvokeAsync(() => Search.SetText("https://civitai.com/models/5"));

        cut.WaitForAssertion(() => CardNames(cut).Should().Equal("Model 5"));
        cut.Find(".bc-badges .chip").TextContent.Trim().Should().Be("Your link");
        cut.Find(".bc-link-note").TextContent.Should().Be("Showing the model from your link. Filters do not apply. · Back to browsing");

        cut.Find(".bc-link-note .text-button").Click();

        Search.Text.Should().BeEmpty();
        cut.WaitForAssertion(() => CardNames(cut).Should().Equal("Model 1", "Model 2", "Model 3"));
    }

    // ---------- a pasted link's NSFW model in SFW mode (#63) ----------

    private const string LinkedNsfwSentence =
        "This model is marked NSFW on Civitai. It is shown because you pasted its link; in SFW mode its picture is a safe one or blurred.";

    /// <summary>An NSFW model, its NSFW picture first; with <paramref name="safe"/> a safe picture after it.</summary>
    private static CivitaiModel NsfwModel(int id, bool safe)
    {
        var model = Model(id, nsfw: true);
        var version = model.ModelVersions[0];
        return model with
        {
            ModelVersions =
            [
                version with
                {
                    Images =
                    [
                        .. version.Images,
                        .. safe ? [new CivitaiModelImage { Id = id + 1000, Url = $"https://image.civitai.com/x/{id}-safe.jpeg", NsfwLevel = 1, Width = 512, Height = 512 }] : Array.Empty<CivitaiModelImage>(),
                    ],
                },
            ],
        };
    }

    private async Task<IRenderedComponent<IComponent>> PasteInSfwAsync(params CivitaiModel[] linked)
    {
        _mode.Mode = ContentMode.Sfw;
        foreach (var model in linked)
            _civitai.Setup(c => c.GetModelAsync(model.Id, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(model);
        var cut = RenderWithCards();

        await cut.InvokeAsync(() => Search.SetText($"https://civitai.com/models/{linked[0].Id}"));
        cut.WaitForAssertion(() => CardNames(cut).Should().Equal(linked[0].Name), Patience);
        return cut;
    }

    private static IReadOnlyList<string> Badges(IRenderedComponent<IComponent> cut) =>
        [.. cut.FindAll(".bc-badges .chip").Select(c => c.TextContent.Trim())];

    /// <summary>Review Focus 1: in SFW mode no NSFW picture is ever sharp on a card.</summary>
    private static void NoSharpNsfwPicture(IRenderedComponent<IComponent> cut, string nsfwPicture) =>
        cut.FindAll(".bc-card img").Where(i => i.GetAttribute("src")!.Contains(nsfwPicture, StringComparison.Ordinal))
            .Should().OnlyContain(i => i.ParentElement!.ClassList.Contains("bc-blur"));

    [Fact]
    public async Task ALinkedNsfwModel_InSfwMode_IsShown_Blurred_WithItsBadgeAndTheLine()
    {
        var cut = await PasteInSfwAsync(NsfwModel(5, safe: false));

        Badges(cut).Should().Equal("NSFW", "Your link");
        var pic = cut.Find(".bc-pic");
        pic.ClassList.Should().Contain("bc-blur");
        pic.QuerySelector("img")!.GetAttribute("src").Should().Contain("/5.");
        NoSharpNsfwPicture(cut, "/5.");
        cut.Find(".bc-link-nsfw").TextContent.Should().Be(LinkedNsfwSentence);
        cut.FindAll(".bc-hidden-sfw").Should().BeEmpty("nothing is hidden");
        Notes(cut).Should().NotContain("hidden by SFW mode");

        // NSFW mode: the plain card, sharp.
        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));
        cut.WaitForAssertion(() => Badges(cut).Should().Equal("Your link"), Patience);
        cut.Find(".bc-pic").ClassList.Should().NotContain("bc-blur");
        cut.Find(".bc-pic img").GetAttribute("src").Should().Contain("/5.");
        cut.FindAll(".bc-link-nsfw").Should().BeEmpty();

        // And back: blurred again, never sharp in SFW mode.
        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));
        cut.WaitForAssertion(() => cut.Find(".bc-pic").ClassList.Should().Contain("bc-blur"), Patience);
        NoSharpNsfwPicture(cut, "/5.");
        Badges(cut).Should().Equal("NSFW", "Your link");
    }

    [Fact]
    public async Task ALinkedNsfwModel_WithASafePicture_ShowsItSharp_InSfwMode()
    {
        var cut = await PasteInSfwAsync(NsfwModel(5, safe: true));

        Badges(cut).Should().Equal("NSFW", "Your link");
        cut.Find(".bc-pic").ClassList.Should().NotContain("bc-blur");
        cut.Find(".bc-pic img").GetAttribute("src").Should().Contain("5-safe");
        cut.FindAll(".bc-card img").Should().OnlyContain(i => !i.GetAttribute("src")!.Contains("/5."), "the NSFW picture is not used at all");
        cut.Find(".bc-link-nsfw").TextContent.Should().Be(LinkedNsfwSentence);

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));
        cut.WaitForAssertion(() => cut.Find(".bc-pic img").GetAttribute("src").Should().NotContain("5-safe"), Patience);
    }

    [Fact]
    public async Task ALinkedSafeModel_InSfwMode_HasNoNsfwBadgeOrLine()
    {
        var cut = await PasteInSfwAsync(Model(5));

        Badges(cut).Should().Equal("Your link");
        cut.FindAll(".bc-link-nsfw").Should().BeEmpty();
        cut.FindAll(".bc-blur").Should().BeEmpty();
    }

    [Fact]
    public async Task ALinkedNsfwModel_InSfwMode_DownloadsWithOneClick()
    {
        var cut = await PasteInSfwAsync(NsfwModel(5, safe: false));

        cut.Find(".bc-go").Click();

        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle(), Patience);
        _downloads.Added[0].Should().ContainSingle().Which.Key.Should().Be("civitai:file:500");
    }

    [Fact]
    public async Task ALinkedNsfwModel_InSfwMode_DownloadN_AsksToShowNsfw_ATextSearchDoesNot()
    {
        var cut = await PasteInSfwAsync(NsfwModel(5, safe: false));

        CardOf(cut, "Model 5").Click();
        cut.Find(".bc-download-n").TextContent.Trim().Should().Be("Download 1");
        cut.Find(".bc-download-n").Click();

        Prompt.Current!.Several!.Select(o => o.ModelId).Should().Equal(5);
        Prompt.Current.ShowNsfw.Should().BeTrue("the dialog of several would leave it out");

        // The card's own dialog keeps its own rule (the head's safe picture or none): handed the offer as it is.
        Prompt.Close();
        CardOf(cut, "Model 5").QuerySelector(".bc-more")!.Click();
        Prompt.Current!.Offer!.ModelId.Should().Be(5);
        Prompt.Current.ShowNsfw.Should().BeFalse();

        // A text search: never.
        Prompt.Close();
        await cut.InvokeAsync(() => Search.Clear());
        cut.WaitForAssertion(() => CardNames(cut).Should().Equal("Model 1", "Model 2", "Model 3"), Patience);
        CardOf(cut, "Model 1").Click();
        cut.Find(".bc-download-n").Click();
        Prompt.Current!.ShowNsfw.Should().BeFalse();
    }

    [Fact]
    public async Task ATextSearch_InSfwMode_StillHidesAndCountsNsfwModels()
    {
        // Review Focus 5: the link's exception never reaches a text search.
        _mode.Mode = ContentMode.Sfw;
        _answer = q => Task.FromResult(q.Query == "cat" ? Page(Model(1), NsfwModel(2, safe: false), NsfwModel(3, safe: true)) : Page(Model(1), Model(2), Model(3)));
        var cut = RenderWithCards();

        await cut.InvokeAsync(() => Search.SetText("cat"));

        cut.WaitForAssertion(() => CardNames(cut).Should().Equal("Model 1"), Patience);
        cut.Find(".bc-hidden-sfw").TextContent.Should().Be("2 hidden by SFW mode");
        cut.FindAll(".bc-link-nsfw").Should().BeEmpty();
        Badges(cut).Should().NotContain("NSFW");
    }

    [Fact]
    public async Task ABareNumber_InSfwMode_HidesItsNsfwModel_AndCountsIt()
    {
        // Review round 2 of #63 (G2): the exception is for a pasted address, never for a typed number. "7" is model 7 and also
        // a version of model 8 (an unrelated model nobody pasted): the NSFW one is hidden and counted, as before #63.
        _mode.Mode = ContentMode.Sfw;
        _civitai.Setup(c => c.GetModelAsync(7, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Model(7));
        _civitai.Setup(c => c.GetModelAsync(8, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(NsfwModel(8, safe: false));
        _civitai.Setup(c => c.GetModelVersionAsync(7, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CivitaiModelVersion { Id = 7, ModelId = 8, Name = "v7" });
        var cut = RenderWithCards();

        await cut.InvokeAsync(() => Search.SetText("7"));

        cut.WaitForAssertion(() => CardNames(cut).Should().Equal("Model 7"), Patience);
        cut.WaitForAssertion(() => cut.Find(".bc-hidden-sfw").TextContent.Should().Be("1 hidden by SFW mode"), Patience);
        Badges(cut).Should().Equal("Your link");
        cut.FindAll(".bc-link-nsfw").Should().BeEmpty();
        cut.FindAll(".bc-card img").Should().OnlyContain(i => !i.GetAttribute("src")!.Contains("/8."));

        // "Download 1" of a bare number asks the dialog of several to hide NSFW as usual.
        CardOf(cut, "Model 7").Click();
        cut.Find(".bc-download-n").Click();
        Prompt.Current!.ShowNsfw.Should().BeFalse();

        // In NSFW mode both show, as for any search.
        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));
        cut.WaitForAssertion(() => CardNames(cut).Should().BeEquivalentTo("Model 7", "Model 8"), Patience);
    }

    // ---------- review round 2: the card's picture is never dragged, and its box follows the blur (G1, G3) ----------

    private IRenderedComponent<CivitaiCard> CardComponent(IRenderedComponent<IComponent> cut, string name) =>
        cut.FindComponents<CivitaiCard>().Single(c => c.Instance.Card.Name == name);

    [Fact]
    public async Task ACardsPicture_IsNeverDraggable_BlurredOrNot_InEitherMode()
    {
        var cut = await PasteInSfwAsync(NsfwModel(5, safe: false));

        // Blurred in SFW mode: a drag picture is made from the image's own bitmap, without the CSS blur.
        cut.Find(".bc-pic").ClassList.Should().Contain("bc-blur");
        cut.Find(".bc-pic img").GetAttribute("draggable").Should().Be("false");

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));
        cut.WaitForAssertion(() => cut.Find(".bc-pic").ClassList.Should().NotContain("bc-blur"), Patience);
        cut.Find(".bc-pic img").GetAttribute("draggable").Should().Be("false");

        // A plain search's cards too.
        await cut.InvokeAsync(() => Search.Clear());
        cut.WaitForAssertion(() => CardNames(cut).Should().Equal("Model 1", "Model 2", "Model 3"), Patience);
        cut.FindAll(".bc-pic img").Should().HaveCount(3).And.OnlyContain(i => i.GetAttribute("draggable") == "false");
    }

    [Fact]
    public async Task ABlurredCard_AfterAModeSwitch_GetsANewPictureBox()
    {
        // G3: the address is the same in both modes; keyed by it alone the box was rewritten in place and lost the "no-pic"
        // a failed load had added in the browser.
        var cut = await PasteInSfwAsync(NsfwModel(5, safe: false));
        var card = CardComponent(cut, "Model 5");
        var blurredKey = RenderedKeys.Of(Renderer, card.ComponentId, "div", "bc-pic").Single();

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));
        cut.WaitForAssertion(() => cut.Find(".bc-pic").ClassList.Should().NotContain("bc-blur"), Patience);

        var sharpKey = RenderedKeys.Of(Renderer, CardComponent(cut, "Model 5").ComponentId, "div", "bc-pic").Single();
        sharpKey.Should().NotBe(blurredKey, "a new element, without what the browser added to the old one");
    }

    /// <summary>
    /// A model that is not NSFW whose only picture with an address is not safe (its safe one has none): the offer has a
    /// picture and no safe picture (review round 1, F3).
    /// </summary>
    private static CivitaiModel SafeModelWithoutASafePicture(int id)
    {
        var model = Model(id);
        var version = model.ModelVersions[0];
        return model with
        {
            ModelVersions =
            [
                version with
                {
                    Images =
                    [
                        new CivitaiModelImage { Id = id + 2000, Url = "", NsfwLevel = 1, Width = 512, Height = 512 },
                        new CivitaiModelImage { Id = id, Url = $"https://image.civitai.com/x/{id}.jpeg", NsfwLevel = 8, Width = 512, Height = 512 },
                    ],
                },
            ],
        };
    }

    [Fact]
    public void ACardWithoutASafePicture_ShowsNoPicture_InSfwMode()
    {
        _mode.Mode = ContentMode.Sfw;
        _answer = _ => Task.FromResult(Page(SafeModelWithoutASafePicture(1), Model(2)));
        var cut = RenderWithCards(2);

        var pic = CardOf(cut, "Model 1").QuerySelector(".bc-pic")!;
        pic.QuerySelector("img").Should().BeNull("SFW mode never falls back to the page's picture");
        pic.ClassList.Should().Contain("no-pic").And.NotContain("bc-blur");
    }

    [Fact]
    public async Task ALinkedCardWithoutASafePicture_ThatIsNotNsfw_ShowsNoPicture_InSfwMode()
    {
        var cut = await PasteInSfwAsync(SafeModelWithoutASafePicture(5));

        Badges(cut).Should().Equal("Your link");
        cut.FindAll(".bc-card img").Should().BeEmpty();
        cut.Find(".bc-pic").ClassList.Should().Contain("no-pic").And.NotContain("bc-blur");
    }

    // ---------- answers the first build did not survive (review round 1) ----------

    private sealed class JsonHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
            });
    }

    [Fact]
    public void AModelWithNullImages_RendersThePage_WithItsCards()
    {
        // Through the real client: it makes the model whole before anybody sees it.
        const string page = """
            {"items":[
              {"id":1,"name":"Model 1","type":"LORA","modelVersions":[{"id":10,"modelId":1,"name":"v1","baseModel":"SDXL 1.0","images":[],"files":[{"id":100,"name":"a.safetensors","sizeKB":2048,"primary":true,"downloadUrl":"https://civitai.com/api/download/models/10"}]}]},
              {"id":2,"name":"Model 2","type":"LORA","modelVersions":[{"id":20,"modelId":2,"name":"v1","baseModel":"SDXL 1.0","images":null,"files":[{"id":200,"name":"b.safetensors","sizeKB":2048,"primary":true,"downloadUrl":"https://civitai.com/api/download/models/20"}]}]}
            ]}
            """;
        var real = new CivitaiClient(new HttpClient(new JsonHandler(page)), disposeHttpClient: true);
        _answer = q => real.GetModelsAsync(q);

        var cut = RenderWithCards(2);

        CardNames(cut).Should().Equal("Model 1", "Model 2");
        cut.FindAll(".bc-problem").Should().BeEmpty();
        real.Dispose();
    }

    [Fact]
    public void AModelThatCannotBeJudged_PastTheClient_IsCounted_NotACrash()
    {
        var broken = Model(2) with { ModelVersions = [Model(2).ModelVersions[0] with { Images = null! }] };
        _answer = _ => Task.FromResult(Page(Model(1), broken, Model(3)));

        var cut = RenderWithCards(2);

        CardNames(cut).Should().Equal("Model 1", "Model 3");
        cut.Find(".bc-unreadable").TextContent.Should().Be("1 model could not be read");
    }

    [Fact]
    public void ABrokenModelFromALink_IsCounted_NotACrash()
    {
        var broken = Model(5) with { ModelVersions = [Model(5).ModelVersions[0] with { Images = null! }] };
        _civitai.Setup(c => c.GetModelAsync(5, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(broken);
        var cut = RenderWithCards();

        cut.InvokeAsync(() => Search.SetText("https://civitai.com/models/5"));

        cut.WaitForAssertion(() => cut.Find(".bc-unreadable").TextContent.Should().Be("1 model could not be read"));
        cut.FindAll(".bc-card").Should().BeEmpty();
    }

    // ---------- review round 1, part two: what the page offers ----------

    // A type Studio does not download (#46 took checkpoints and VAEs in).
    private static CivitaiModel Embedding(int id) => Model(id) with { Type = CivitaiModelType.TextualInversion };

    [Fact]
    public void AnEmbeddingLink_OneClick_OffersNoDownload()
    {
        _civitai.Setup(c => c.GetModelAsync(5, It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Embedding(5));
        var cut = RenderWithCards();

        cut.InvokeAsync(() => Search.SetText("https://civitai.com/models/5"));
        cut.WaitForAssertion(() => CardNames(cut).Should().Equal("Model 5"));

        var go = cut.Find(".bc-go");
        go.TextContent.Trim().Should().Be("Not a LoRA");
        go.HasAttribute("disabled").Should().BeTrue();
        _downloads.Added.Should().BeEmpty();

        cut.Find(".bc-more").Click();
        Prompt.Current!.Offer!.IsLora.Should().BeFalse("the dialog says why");
    }

    [Fact]
    public void AnEmbeddingCard_OffersNoDownload_AndIsNotCounted()
    {
        _answer = _ => Task.FromResult(Page(Model(1), Embedding(2)));
        var cut = RenderWithCards(2);

        CardOf(cut, "Model 1").Click();
        CardOf(cut, "Model 2").Click(new MouseEventArgs { CtrlKey = true });

        cut.Find(".bc-download-n").TextContent.Trim().Should().Be("Download 1");
        cut.Find(".bc-cannot").TextContent.Trim().Should().Be("1 of them cannot be downloaded now");
        cut.Find(".bc-download-n").Click();
        Prompt.Current!.Several!.Select(o => o.ModelId).Should().Equal(1);
    }

    [Fact]
    public void WhileTheLibraryOpens_TheCardsSayCheckingYourLibrary_AndOfferNoDownload()
    {
        _database.Status = DatabaseStatus.Opening;
        _library.InstalledError = new LibraryNotOpenException("Studio's library is still opening.");

        var cut = RenderWithCards();

        cut.FindAll(".bc-go").Should().OnlyContain(b => b.TextContent.Trim() == "Checking your library" && b.HasAttribute("disabled"));
        cut.FindAll(".bc-go .lv-waiting-dots").Should().HaveCount(3);
        CardOf(cut, "Model 1").Click();
        cut.Find(".bc-download-n").HasAttribute("disabled").Should().BeTrue();
        _downloads.Added.Should().BeEmpty();
    }

    [Fact]
    public void WhileTheLibraryOpens_TheInstalledTick_HidesNothing_AndSaysWhy()
    {
        _database.Status = DatabaseStatus.Opening;
        _library.InstalledError = new LibraryNotOpenException("Studio's library is still opening.");
        var cut = RenderWithCards();

        cut.Find(".bc-show-btn").Click();
        cut.FindAll(".bc-show-panel input")[0].Change(false);

        cut.WaitForAssertion(() => cut.Find(".bc-installed-unknown").TextContent.Should().Be("Your library is still opening: installed LoRAs are not hidden yet."));
        cut.FindAll(".bc-hidden-filter").Should().BeEmpty();
        cut.FindAll(".bc-card").Should().HaveCount(3);
    }

    [Fact]
    public void WhenTheLibraryBecomesReady_TheCardsShowWhatIsInstalled_WithoutAskingCivitai()
    {
        _database.Status = DatabaseStatus.Opening;
        _library.InstalledError = new LibraryNotOpenException("Studio's library is still opening.");
        var cut = RenderWithCards();

        _library.InstalledError = null;
        _library.Installed = Installed(20);
        cut.InvokeAsync(() => _database.SetStatus(DatabaseStatus.Ready));

        cut.WaitForAssertion(() => CardOf(cut, "Model 2").QuerySelector(".bc-go")!.TextContent.Trim().Should().Be("Installed"));
        CardOf(cut, "Model 1").QuerySelector(".bc-go")!.TextContent.Trim().Should().StartWith("Download v1");
        _queries.Should().ContainSingle();
    }

    [Fact]
    public void ALibraryThatCannotBeOpened_SaysSo_AndOffersNoDownload()
    {
        _database.Status = DatabaseStatus.Unavailable;
        _database.Error = "the disk is gone";
        _library.InstalledError = new LibraryNotOpenException("Studio's library could not be opened: the disk is gone");

        var cut = RenderWithCards();

        cut.Find(".bc-library").TextContent.Should().Be("Studio's library could not be opened: the disk is gone");
        cut.FindAll(".bc-go").Should().OnlyContain(b => b.HasAttribute("disabled"));
        CardOf(cut, "Model 1").Click();
        cut.Find(".bc-download-n").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void TheArrowsDialog_KeepsTheSelection()
    {
        var cut = RenderWithCards();
        CardOf(cut, "Model 1").Click();
        CardOf(cut, "Model 2").Click(new MouseEventArgs { CtrlKey = true });

        // The "▾" of a third card, not "Download 2": its dialog adds one version.
        CardOf(cut, "Model 3").QuerySelector(".bc-more")!.Click();
        cut.InvokeAsync(() => Prompt.ReportAdded(Prompt.Current!, new DownloadsAdded(1, [])));

        cut.Find(".sbar-count").TextContent.Should().Be("2 selected");
    }

    [Fact]
    public async Task AHandedOverText_DuringTheFirstStart_IsSearched()
    {
        var installed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _library.InstalledGate = installed.Task;
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("browse-civitai");

        // First visit: the start reads what is installed (slow), the user leaves at once.
        RenderPage();
        await DisposeComponentsAsync();
        nav.NavigateTo("lora-viewer");

        // On the LoRA Viewer: "Search Civitai for "dog"".
        Search.Open("browse-civitai", "dog");
        var cut = RenderPage();
        Search.Text.Should().Be("dog");

        installed.SetResult();

        cut.WaitForAssertion(() => _queries.Where(q => q.Tag is null).Select(q => q.Query).Should().Equal("dog"));
        Services.GetRequiredService<BrowseSession>().Search!.Text.Should().Be("dog", "the box and the results never disagree");
    }

    [Fact]
    public void TheScrollPlace_BelongsToOneSearch()
    {
        _answer = q => Task.FromResult(q.Cursor is null ? PageWith("c2", [.. Enumerable.Range(1, 60).Select(i => Model(i))]) : Page(Model(100)));
        var cut = RenderWithCards(60);
        cut.WaitForAssertion(() => KeepScrollCalls().Should().HaveCount(1));
        var first = KeepScrollCalls()[0];

        cut.Find(".bc-load-more").Click();
        cut.WaitForAssertion(() => cut.FindAll(".bc-card").Should().HaveCount(61));
        KeepScrollCalls().Should().HaveCount(1, "\"Load more\" keeps the list");

        cut.Find("select.bc-sort").Change("MostDownloaded");
        cut.WaitForAssertion(() => KeepScrollCalls().Should().HaveCount(2));
        KeepScrollCalls()[1].Should().NotBe(first, "a new search is a new list");
    }

    private IReadOnlyList<string> KeepScrollCalls() =>
        [.. JSInterop.Invocations.Where(i => i.Identifier == "dnShell.keepScroll").Select(i => System.Text.Json.JsonSerializer.Serialize(i.Arguments.Skip(1)))];

    [Fact]
    public void AProblem_ShowsTryAgain()
    {
        var calls = 0;
        _answer = _ => ++calls == 1 ? Task.FromException<CivitaiPagedResponse<CivitaiModel>>(new HttpRequestException("down")) : Task.FromResult(Page(Model(1)));
        var cut = RenderPage();

        cut.WaitForAssertion(() => cut.Find(".bc-problem").TextContent.Should().Be("Civitai could not be reached. Try again"));
        cut.Find(".bc-problem .text-button").Click();

        cut.WaitForAssertion(() => CardNames(cut).Should().Equal("Model 1"));
        cut.FindAll(".bc-problem").Should().BeEmpty();
    }

    [Fact]
    public void LoadMore_AddsCards_AndKeepsTheOnesThere()
    {
        _answer = q => Task.FromResult(q.Cursor is null
            ? PageWith("c2", [.. Enumerable.Range(1, 60).Select(i => Model(i))])
            : Page(Model(100)));
        var cut = RenderWithCards(60);
        var before = cut.FindComponents<CivitaiCard>().Select(c => (c.Instance, c.Instance.Renders)).ToList();

        cut.Find(".bc-load-more").Click();

        cut.WaitForAssertion(() => cut.FindAll(".bc-card").Should().HaveCount(61));
        before.Should().OnlyContain(b => b.Instance.Renders == b.Renders, "the cards that were there are not drawn again");
        cut.FindAll(".bc-load-more").Should().BeEmpty("the last page named no next one");
    }

    // ---------- review round 2 ----------

    private BrowseSession Session => Services.GetRequiredService<BrowseSession>();

    [Fact]
    public async Task ALoraInstalledMeanwhile_IsNotDownloadedAgain()
    {
        // First visit: nothing installed, known.
        RenderWithCards();
        await DisposeComponentsAsync();

        // Meanwhile (elsewhere in the app) version 20 became installed; the read on coming back is slow, so the cards are
        // built from the session's old snapshot.
        _library.Installed = Installed(20);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _library.InstalledGate = gate.Task;

        var cut = RenderPage();
        cut.WaitForAssertion(() => cut.FindAll(".bc-card").Should().HaveCount(3));
        CardOf(cut, "Model 2").QuerySelector(".bc-go")!.Click();
        gate.SetResult();

        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("Model 2 v1 is already in your library."));
        cut.WaitForAssertion(() => CardOf(cut, "Model 2").QuerySelector(".bc-go")!.TextContent.Trim().Should().Be("Installed"));
        _downloads.Added.Should().BeEmpty("the one way in judges with the library as it is now");
        Prompt.Current.Should().BeNull();
    }

    [Fact]
    public void ALibraryThatCannotBeOpened_NeverSaysItIsStillOpening()
    {
        _database.Status = DatabaseStatus.Unavailable;
        _database.Error = "the disk is gone";
        _library.InstalledError = new LibraryNotOpenException("Studio's library could not be opened: the disk is gone");
        var cut = RenderWithCards();

        cut.Find(".bc-show-btn").Click();
        cut.FindAll(".bc-show-panel input")[0].Change(false);

        cut.WaitForAssertion(() => cut.Find(".bc-library").TextContent.Should().Be("Studio's library could not be opened: the disk is gone"));
        cut.FindAll(".bc-installed-unknown").Should().BeEmpty("the library is not opening, it failed: its own sentence is enough");
    }

    [Fact]
    public void AFailedReadWithTheLibraryOpen_IsTriedAgainByItself()
    {
        Session.RetryWait = (_, _) => Task.CompletedTask;
        _database.Status = DatabaseStatus.Ready;
        _library.InstalledErrorsFirst.Enqueue(new IOException("database is locked"));

        var cut = RenderWithCards();

        cut.WaitForAssertion(() => CardOf(cut, "Model 1").QuerySelector(".bc-go")!.TextContent.Trim().Should().StartWith("Download v1"));
        cut.FindAll(".bc-installed-unknown").Should().BeEmpty();
        cut.FindAll(".bc-installed-unreadable").Should().BeEmpty();
        _library.InstalledReads.Should().Be(2, "the failed read and the one tried again");
    }

    [Fact]
    public void AReadThatKeepsFailing_SaysSo_AndTryAgainReadsAgain()
    {
        var waits = new List<TimeSpan>();
        Session.RetryWait = (wait, _) =>
        {
            lock (waits) waits.Add(wait);
            return Task.CompletedTask;
        };
        _database.Status = DatabaseStatus.Ready;
        _library.InstalledError = new IOException("database is locked");

        var cut = RenderWithCards();

        cut.WaitForAssertion(() => cut.Find(".bc-installed-unreadable").TextContent.Should().Be("What is installed could not be read: database is locked Try again"));
        cut.FindAll(".bc-go").Should().OnlyContain(b => b.HasAttribute("disabled"), "nothing is offered on a guess");
        cut.FindAll(".bc-installed-unknown").Should().BeEmpty("nothing is opening");
        waits.Should().HaveCountGreaterThan(1).And.BeInAscendingOrder("the wait grows");
        var reads = _library.InstalledReads;

        _library.InstalledError = null;
        _library.Installed = Installed(20);
        cut.Find(".bc-installed-unreadable .text-button").Click();

        cut.WaitForAssertion(() => CardOf(cut, "Model 2").QuerySelector(".bc-go")!.TextContent.Trim().Should().Be("Installed"));
        CardOf(cut, "Model 1").QuerySelector(".bc-go")!.TextContent.Trim().Should().StartWith("Download v1");
        cut.FindAll(".bc-installed-unreadable").Should().BeEmpty();
        _library.InstalledReads.Should().Be(reads + 1);
        _queries.Should().ContainSingle("reading the library asks Civitai nothing");
    }

    [Fact]
    public async Task TheBoxAndTheResults_NeverDisagree_WhenTheTextChangesDuringTheStart()
    {
        // The first start is held while it reads what is installed. In that gap "dog" is typed (its search waits for the
        // start), the page is left (another page empties the box) and opened again with the empty box.
        var installed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _library.InstalledGate = installed.Task;
        var first = RenderPage();
        await first.InvokeAsync(() => Search.SetText("dog"));
        await DisposeComponentsAsync();
        Search.Clear();

        var cut = RenderPage();
        installed.SetResult();

        cut.WaitForAssertion(() => cut.FindAll(".bc-card").Should().HaveCount(3));
        await Wait.Until(() => Session.Search is { IsLoading: false }, "the last search");
        await cut.InvokeAsync(() => { });
        Session.Search!.Text.Should().Be(Search.Text, "the box and the results never disagree");
        Search.Text.Should().BeEmpty();
    }

    // ---------- "LoRAs | Models" (#46) ----------

    private const string Models = @"X:\Fixture\Models";

    private static CivitaiModel CheckpointModel(int id) => Model(id) with { Type = CivitaiModelType.Checkpoint };

    private void WithModelFolder() =>
        _settings.Settings = _settings.Settings with { Imported = _settings.Settings.Imported with { BaseModelFolders = [new(Models, true, true)] } };

    private static IReadOnlyList<string> TypeOptions(IRenderedComponent<IComponent> cut) =>
        [.. cut.FindAll("select.bc-type option").Select(o => o.TextContent)];

    private static AngleSharp.Dom.IElement Side(IRenderedComponent<IComponent> cut, string name) =>
        cut.FindAll(".bc-tools .bc-side button").Single(b => b.TextContent == name);

    [Fact]
    public void TheSwitch_ToModels_SearchesModelTypes_AndClearsTheSelection()
    {
        var cut = RenderWithCards();
        cut.Find("select.bc-sort").Change("MostDownloaded");
        cut.WaitForAssertion(() => _queries.Should().HaveCount(2));
        cut.WaitForAssertion(() => cut.FindAll(".bc-card").Should().HaveCount(3));
        CardOf(cut, "Model 1").Click();
        cut.Find(".sbar-count").TextContent.Should().Be("1 selected");
        cut.Find(".bc-tools > *").ClassList.Should().Contain("bc-side", "the switch is the first control of the toolbar");
        Side(cut, "LoRAs").ClassList.Should().Contain("on");

        _answer = _ => Task.FromResult(Page(CheckpointModel(4)));
        Side(cut, "Models").Click();

        cut.WaitForAssertion(() => _queries.Should().HaveCount(3));
        _queries[2].Types.Should().Equal(CivitaiModelType.Checkpoint, CivitaiModelType.VAE);
        _queries[2].Sort.Should().Be("Most Downloaded", "the other filters stay");
        Side(cut, "Models").ClassList.Should().Contain("on");
        cut.Find("select.bc-type").GetAttribute("value").Should().Be("AllModels");
        cut.WaitForAssertion(() => CardNames(cut).Should().Equal("Model 4"));
        cut.FindAll(".sgrid-tile.sel").Should().BeEmpty();
        cut.Find(".bc-count").TextContent.Should().Be("1 result");

        Side(cut, "LoRAs").Click();
        cut.WaitForAssertion(() => _queries.Should().HaveCount(4));
        _queries[3].Types.Should().Equal(CivitaiModelType.LORA, CivitaiModelType.LoCon, CivitaiModelType.DoRA);
    }

    [Fact]
    public void TheTypeSelect_ListsThatSidesTypes()
    {
        var cut = RenderWithCards();
        TypeOptions(cut).Should().Equal("All LoRA types", "LoRA", "LoCon", "DoRA");

        Side(cut, "Models").Click();

        cut.WaitForAssertion(() => TypeOptions(cut).Should().Equal("All model types", "Checkpoint", "VAE"));
        cut.Find("select.bc-type").Change("Vae");
        cut.WaitForAssertion(() => _queries.Last().Types.Should().Equal(CivitaiModelType.VAE));
    }

    [Fact]
    public void OneClickOnAModel_AddsThePrimaryFile_ToTheKindsFolder_AndToasts()
    {
        WithModelFolder();
        _answer = _ => Task.FromResult(Page(Model(1), CheckpointModel(5)));
        var cut = RenderWithCards(2);
        CardOf(cut, "Model 5").QuerySelector(".bc-go")!.GetAttribute("title").Should().Be("v1 into your folder for models");

        CardOf(cut, "Model 5").QuerySelector(".bc-go")!.Click();

        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle());
        var request = _downloads.Added[0].Should().ContainSingle().Subject;
        request.Key.Should().Be("civitai:file:500");
        request.Kind.Should().Be(DownloadKind.Checkpoint);
        request.Payload.Should().BeNull();
        request.TargetDirectory.Should().Be(Models + @"\checkpoints");
        request.AskedBy.Should().Be("Browse");
        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain(@"Model 5 v1 is downloading to Models\checkpoints"));
        Prompt.Current.Should().BeNull();
    }

    [Fact]
    public void OneClickOnAModel_WithoutAModelFolder_OpensTheDialog()
    {
        _answer = _ => Task.FromResult(Page(CheckpointModel(5)));
        var cut = RenderWithCards(1);

        CardOf(cut, "Model 5").QuerySelector(".bc-go")!.Click();

        cut.WaitForAssertion(() => Prompt.Current.Should().NotBeNull());
        Prompt.Current!.Offer!.ModelId.Should().Be(5);
        Prompt.Current.Offer.IsModel.Should().BeTrue();
        _downloads.Added.Should().BeEmpty();
    }

    [Fact]
    public void AFinishedModelDownload_TurnsItsCardToInstalled()
    {
        WithModelFolder();
        _answer = _ => Task.FromResult(Page(CheckpointModel(5)));
        var job = FakeDownloads.Job(FakeDownloads.Request(key: "civitai:file:500") with { CivitaiModelId = 5, Kind = DownloadKind.Checkpoint }, DownloadState.Running, done: 1, total: 4);
        _downloads.Current = new DownloadsSnapshot([job], false);
        var cut = RenderWithCards(1);
        CardOf(cut, "Model 5").QuerySelector(".bc-go")!.TextContent.Trim().Should().Be("Downloading…");
        _downloads.Current = new DownloadsSnapshot([job with { State = DownloadState.Done }], false);
        cut.InvokeAsync(_downloads.RaiseChanged);

        cut.WaitForAssertion(() => CardOf(cut, "Model 5").QuerySelector(".bc-go")!.TextContent.Trim().Should().Be("Installed"));
        CardOf(cut, "Model 5").QuerySelector(".bc-go")!.HasAttribute("disabled").Should().BeTrue();
        _queries.Should().ContainSingle("Civitai is asked nothing");

        // "Clear finished": the card offers the download again.
        _downloads.Current = DownloadsSnapshot.Empty;
        cut.InvokeAsync(_downloads.RaiseChanged);
        cut.WaitForAssertion(() => CardOf(cut, "Model 5").QuerySelector(".bc-go")!.TextContent.Trim().Should().StartWith("Download v1"));
    }

    [Fact]
    public void SelectingModels_ThenDownloadN_OpensTheDialogForSeveral()
    {
        WithModelFolder();
        _answer = _ => Task.FromResult(Page(CheckpointModel(5), CheckpointModel(6), CheckpointModel(7) with { ModelVersions = [.. CheckpointModel(7).ModelVersions.Select(v => v with { PaidAccess = new CivitaiPaidAccess { Permanent = true } })] }));
        var cut = RenderWithCards();

        CardOf(cut, "Model 5").Click();
        CardOf(cut, "Model 6").Click(new MouseEventArgs { CtrlKey = true });
        CardOf(cut, "Model 7").Click(new MouseEventArgs { CtrlKey = true });

        cut.Find(".bc-download-n").TextContent.Trim().Should().Be("Download 2");
        cut.Find(".bc-download-n").Click();

        Prompt.Current!.Several!.Select(o => o.ModelId).Should().Equal(5, 6);
        Prompt.Current.Several!.Should().OnlyContain(o => o.IsModel);
        _downloads.Added.Should().BeEmpty();
    }

    [Fact]
    public void WhileTheLibraryOpens_AModelCard_StillOffersItsDownload()
    {
        // Review Focus 2: a model never waits for the library; a LoRA still does.
        WithModelFolder();
        _database.Status = DatabaseStatus.Opening;
        _library.InstalledError = new LibraryNotOpenException("Studio's library is still opening.");
        _answer = _ => Task.FromResult(Page(Model(1), CheckpointModel(5)));
        var cut = RenderWithCards(2);

        CardOf(cut, "Model 1").QuerySelector(".bc-go")!.TextContent.Trim().Should().Be("Checking your library");
        var go = CardOf(cut, "Model 5").QuerySelector(".bc-go")!;
        go.TextContent.Trim().Should().StartWith("Download v1");
        go.HasAttribute("disabled").Should().BeFalse();

        go.Click();

        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle());
        _downloads.Added[0].Single().TargetDirectory.Should().Be(Models + @"\checkpoints");
    }

    [Fact]
    public void TheModelsSide_WhileTheLibraryOpens_SaysNothingAboutInstalledLoras()
    {
        // Review round 1 of #46 (S7), from the reviewer's scratch test turned around.
        WithModelFolder();
        _settings.Settings = _settings.Settings with
        {
            BrowseCivitaiFilter = new BrowseFilterSetting("AllModels", [], "Newest", "AllTime", false, true, true),
        };
        _database.Status = DatabaseStatus.Opening;
        _library.InstalledError = new LibraryNotOpenException("Studio's library is still opening.");
        _answer = _ => Task.FromResult(Page(CheckpointModel(5), CheckpointModel(6)));

        var cut = RenderWithCards(2);

        Side(cut, "Models").ClassList.Should().Contain("on");
        cut.FindAll(".bc-installed-unknown").Should().BeEmpty();

        Side(cut, "LoRAs").Click();
        cut.WaitForAssertion(() => cut.Find(".bc-installed-unknown").TextContent.Should().Be("Your library is still opening: installed LoRAs are not hidden yet."));
    }

    // ---------- review round 2 of #46 (BIG 1): a library read that fails while the library is open ----------

    [Fact]
    public void OneClickOnAModel_WhileTheLibraryCannotBeRead_Downloads()
    {
        WithModelFolder();
        _answer = _ => Task.FromResult(Page(Model(1), CheckpointModel(5)));
        var cut = RenderWithCards(2);
        _library.InstalledError = new Microsoft.Data.Sqlite.SqliteException("database is locked", 5);

        CardOf(cut, "Model 5").QuerySelector(".bc-go")!.Click();

        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle());
        _downloads.Added[0].Single().TargetDirectory.Should().Be(Models + @"\checkpoints");
    }

    [Fact]
    public void OneClickOnALora_WhileTheLibraryCannotBeRead_SaysSo_AndAddsNothing()
    {
        var cut = RenderWithCards();
        _library.InstalledError = new Microsoft.Data.Sqlite.SqliteException("database is locked", 5);

        CardOf(cut, "Model 2").QuerySelector(".bc-go")!.Click();

        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("Your library could not be read right now. Try again in a moment."));
        _downloads.Added.Should().BeEmpty();
    }

    // ---------- review round 4 of #46 (BIG 1): a checkpoint of a family whose checkpoints are split ----------

    [Fact]
    public void OneClickOnAModelWithoutAProposal_OpensTheDialog()
    {
        WithModelFolder();
        var flux = CheckpointModel(8) with
        {
            ModelVersions = [.. CheckpointModel(8).ModelVersions.Select(v => v with { BaseModel = "Flux.1 D" })],
        };
        _answer = _ => Task.FromResult(Page(flux));
        var cut = RenderWithCards(1);

        CardOf(cut, "Model 8").QuerySelector(".bc-go")!.Click();

        cut.WaitForAssertion(() => Prompt.Current.Should().NotBeNull());
        Prompt.Current!.Offer!.ProposedKind.Should().BeNull();
        _downloads.Added.Should().BeEmpty("nobody saw a proposal: the one click never guesses the checkpoints folder");
    }

    // ---------- #54: a page with versions of two families ----------

    /// <summary>A checkpoint page whose newest version is of <paramref name="newestBase"/> and an older one of <paramref name="olderBase"/>.</summary>
    private static CivitaiModel TwoFamilies(int id, string newestBase, string newestFile, string olderBase, string olderFile)
    {
        var newest = CheckpointModel(id).ModelVersions[0];
        return CheckpointModel(id) with
        {
            ModelVersions =
            [
                newest with { BaseModel = newestBase, Files = [newest.Files[0] with { Name = newestFile }] },
                newest with
                {
                    Id = id * 10 + 1,
                    Name = "v0",
                    BaseModel = olderBase,
                    PublishedAt = DateTimeOffset.Parse("2026-10-01T00:00:00Z"),
                    Files = [newest.Files[0] with { Id = id * 100 + 1, Name = olderFile }],
                },
            ],
        };
    }

    [Fact]
    public void OneClickOnAModel_WithAnOlderVersionOfAnotherFamily_TakesTheNewestVersionsKind()
    {
        WithModelFolder();
        _answer = _ => Task.FromResult(Page(TwoFamilies(9, "SDXL 1.0", "newXL.safetensors", "Flux.1 D", "fluxDev_fp8.safetensors")));
        var cut = RenderWithCards(1);

        CardOf(cut, "Model 9").QuerySelector(".bc-go")!.Click();

        cut.WaitForAssertion(() => _downloads.Added.Should().ContainSingle());
        var request = _downloads.Added[0].Should().ContainSingle().Subject;
        (request.FileName, request.Kind, request.TargetDirectory).Should().Be(("newXL.safetensors", DownloadKind.Checkpoint, Models + @"\checkpoints"));
        Prompt.Current.Should().BeNull();
    }

    [Fact]
    public void OneClickOnAModel_WhoseNewestVersionHasNoProposal_OpensTheDialog_ThoughAnOlderOneHasOne()
    {
        WithModelFolder();
        _answer = _ => Task.FromResult(Page(TwoFamilies(9, "Flux.1 D", "fluxDev_fp8.safetensors", "SDXL 1.0", "oldXL.safetensors")));
        var cut = RenderWithCards(1);

        CardOf(cut, "Model 9").QuerySelector(".bc-go")!.Click();

        cut.WaitForAssertion(() => Prompt.Current.Should().NotBeNull());
        _downloads.Added.Should().BeEmpty();
    }
}
