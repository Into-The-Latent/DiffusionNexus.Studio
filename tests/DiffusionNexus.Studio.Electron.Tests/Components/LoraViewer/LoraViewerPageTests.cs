using System.Globalization;
using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Legacy;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Components.Grid;
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Components.Pages.LoraViewer;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Library;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Sections;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static DiffusionNexus.Studio.Electron.Tests.Support.LoraFixtures;

namespace DiffusionNexus.Studio.Electron.Tests.Components.LoraViewer;

/// <summary>
/// The real LoRA Viewer: the painted import surface while Studio has no cards, then the grid with search, base-model
/// filter, sort, layouts and the card buttons. Fakes only; no database, no time.
/// </summary>
public class LoraViewerPageTests : BunitContext
{
    private const string OldDatabase = @"X:\Fixture\Old\Diffusion_Nexus-core.db";

    private static readonly string[] FoundLines =
    [
        "Bring over your library from DiffusionNexus",
        "3,190 LoRAs · 26,557 preview pictures found",
        "DiffusionNexus itself stays untouched.",
        "Click anywhere here to import",
    ];

    private readonly FakeLoraLibrary _library = new();
    private readonly FakeLegacyImportService _import = new();
    private readonly FakeStudioDatabase _database = new();
    private readonly FakeContentModeService _mode = new() { Mode = ContentMode.Nsfw };
    private readonly FakeClipboard _clipboard = new();
    private readonly FakeDesktopShell _shell = new();
    private readonly FakeStudioSettingsStore _settings = new();

    // The real shared list over the fakes; its reads run inline, so no test waits for the thread pool.
    private readonly LoraCardList _cardList;

    public LoraViewerPageTests()
    {
        _cardList = new LoraCardList(_library, _import, _database, new DiffusionNexus.Studio.Core.Settings.LoraFolderChanges(), read => read());
        JSInterop.Mode = JSRuntimeMode.Loose;

        Services.AddSingleton<ILoraLibrary>(_library);
        Services.AddSingleton(new DiffusionNexus.Studio.Electron.Services.Downloads.NewLoraMarks(new FakeDownloads()));
        Services.AddSingleton<ILoraCardList>(_cardList);
        Services.AddSingleton<ILegacyImportService>(_import);
        Services.AddSingleton<IStudioDatabase>(_database);
        Services.AddSingleton<IContentModeService>(_mode);
        Services.AddSingleton<IClipboard>(_clipboard);
        Services.AddSingleton<IDesktopShell>(_shell);
        Services.AddSingleton<IStudioSettingsStore>(_settings);

        // The header's search box narrows the page through it.
        Services.AddScoped<PageSearch>();

        // The detail panel's picture strip opens the image viewer.
        Services.AddScoped<DockedViewerHost>();
        Services.AddSingleton(new ViewerSessions());
        Services.AddSingleton<IViewerWindowHost>(new NullViewerWindowHost());

        // The detail panel's block "On Civitai" (#45): the fixture cards have no Civitai page, so it asks nothing.
        Services.AddSingleton<DiffusionNexus.Studio.Downloads.Civitai.ICivitaiOffers>(new FakeCivitaiOffers());
        Services.AddSingleton<DiffusionNexus.Studio.Downloads.IDownloads>(new FakeDownloads());
        Services.AddSingleton<DiffusionNexus.Studio.Downloads.Waitlist.IWaitlist>(new FakeWaitlist());
        Services.AddSingleton(TimeProvider.System);
        Services.AddScoped<DiffusionNexus.Studio.Electron.Services.Downloads.DownloadPrompt>();
        Services.AddScoped<DiffusionNexus.Studio.Electron.Services.Downloads.DownloadsPanelState>();

        // The page as the circuit renders it; the static prerender reads nothing (its own test). After the services:
        // this resolves the renderer.
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    // ---------- helpers ----------

    private static LoraCard Card(
        int id,
        string name,
        bool nsfw = false,
        string[]? baseModels = null,
        string[]? triggerWords = null,
        int? pictureId = null,
        double ratio = 1.0,
        int? pageId = null,
        int? versionId = null,
        int versions = 1,
        DateTimeOffset? addedAt = null,
        bool primaryIsSafe = true,
        int? safePictureId = null,
        double safeRatio = 1.0) =>
        LoraFixtures.Card(id, name, nsfw, baseModels, triggerWords, pictureId, ratio, pageId, versionId, versions, addedAt, primaryIsSafe, safePictureId, safeRatio);

    // As MainLayout does: the header outlet (search, sort, layout switch) and the page.
    private IRenderedComponent<IComponent> RenderPage() =>
        Render(b =>
        {
            b.OpenComponent<SectionOutlet>(0);
            b.AddAttribute(1, nameof(SectionOutlet.SectionName), MainLayout.HeaderSection);
            b.CloseComponent();
            b.OpenComponent<LoraViewerPage>(2);
            b.CloseComponent();
        });

    private PageSearch Search => Services.GetRequiredService<PageSearch>();

    /// <summary>What the search box does once its wait is over.</summary>
    private void SearchFor(IRenderedComponent<IComponent> cut, string text) => cut.InvokeAsync(() => Search.SetText(text));

    private static string Note(IRenderedComponent<IComponent> cut) => cut.Find(".search-note").TextContent.Trim();

    private static IReadOnlyList<string> SurfaceLines(IRenderedComponent<IComponent> cut) =>
        [.. cut.FindAll(".lv-surface p").Select(p => p.TextContent.Trim())];

    private static IReadOnlyList<string> TileNames(IRenderedComponent<IComponent> cut) =>
        [.. cut.FindAll(".sgrid-tile").Select(t => t.GetAttribute("aria-label")!)];

    private static AngleSharp.Dom.IElement Surface(IRenderedComponent<IComponent> cut) => cut.Find(".lv-surface");

    private static AngleSharp.Dom.IElement TileOf(IRenderedComponent<IComponent> cut, string name) =>
        cut.FindAll(".sgrid-tile").Single(t => t.GetAttribute("aria-label") == name);

    // ---------- the painted import surface: one test per state of the design's table ----------

    [Fact]
    public void Surface_Found_ShowsTheOfferWithExactCopy()
    {
        var cut = RenderPage();

        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(FoundLines));
        cut.FindAll(".sgrid").Should().BeEmpty();
        _import.ProbeCalls.Should().Be(1);
    }

    [Theory]
    [InlineData(ImportPhase.CopyingDatabase, 0, 0, "Importing…", "copying the database")]
    [InlineData(ImportPhase.ImportingLoras, 1200, 3190, "Importing… 1,200 of 3,190", "LoRAs")]
    [InlineData(ImportPhase.ImportingSettings, 0, 3190, "Importing… 0 of 3,190", "settings")]
    [InlineData(ImportPhase.ImportingGalleryRatings, 3000, 4120, "Bringing over the gallery's ratings · 3,000 of 4,120", "")]
    public void Surface_Importing_ShowsProgressPhaseAndCancel(ImportPhase phase, int done, int total, string count, string phaseText)
    {
        _import.Current = new ImportProgress(phase, done, total, null);

        var cut = RenderPage();

        cut.WaitForAssertion(() => cut.Find(".lv-surface .lv-progress-count").TextContent.Should().Be(count));
        cut.Find(".lv-surface .lv-progress-phase").TextContent.Should().Be(phaseText);
        Surface(cut).GetAttribute("data-state").Should().Be("importing");

        // Cancel only: the surface itself does nothing, and no probe runs during an import.
        Surface(cut).Click();
        _import.StartCalls.Should().Be(0);
        cut.Find(".lv-surface button.lv-cancel").Click();
        _import.CancelCalls.Should().Be(1);
        _import.ProbeCalls.Should().Be(0);
    }

    [Fact]
    public void Surface_NotFound_LinksToSettings_AndAClickDoesNothing()
    {
        _import.Probe = new LegacyProbe(LegacyProbeOutcome.NotFound, OldDatabase, 0, 0, null);

        var cut = RenderPage();

        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(
            $"No DiffusionNexus library found at {OldDatabase}.",
            "Choose its location in Settings."));
        cut.Find(".lv-surface a[href='settings']").TextContent.Should().Be("Settings");

        Surface(cut).Click();
        _import.ProbeCalls.Should().Be(1);
        _import.StartCalls.Should().Be(0);
    }

    [Fact]
    public void Surface_TooOld_ClickChecksAgain()
    {
        _import.Probe = new LegacyProbe(LegacyProbeOutcome.TooOld, OldDatabase, 0, 0, "Models.LoraViewerFilterJson");
        var cut = RenderPage();
        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal("Open DiffusionNexus once so it updates its database, then come back."));

        // The old app was opened meanwhile: the check now finds it.
        _import.Probe = new LegacyProbe(LegacyProbeOutcome.Found, OldDatabase, 3190, 26557, null);
        Surface(cut).Click();

        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(FoundLines));
        _import.ProbeCalls.Should().Be(2);
        _import.StartCalls.Should().Be(0);
    }

    [Fact]
    public void Surface_Unreadable_SaysWhy_LinksToSettings_AndAClickChecksAgain()
    {
        _import.Probe = new LegacyProbe(LegacyProbeOutcome.Unreadable, OldDatabase, 0, 0, "file is not a database");
        var cut = RenderPage();

        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(
            $"The DiffusionNexus library at {OldDatabase} could not be read: file is not a database",
            "Choose its location in Settings."));
        Surface(cut).GetAttribute("role").Should().Be("button");

        // The link is its own way out: it must not also run the surface's check. bunit throws when a click reaches
        // no handler at all; without the stopped propagation it would reach the surface's.
        var link = cut.Find(".lv-surface a[href='settings']");
        link.Invoking(l => l.Click()).Should().Throw<MissingEventHandlerException>();
        link.Invoking(l => l.KeyDown(new KeyboardEventArgs { Key = "Enter" })).Should().Throw<MissingEventHandlerException>();
        _import.ProbeCalls.Should().Be(1);

        Surface(cut).Click();
        cut.WaitForAssertion(() => _import.ProbeCalls.Should().Be(2));
    }

    [Fact]
    public void Surface_Failed_SaysWhy_AndAClickStartsTheImport()
    {
        _import.Current = new ImportProgress(ImportPhase.Failed, 10, 3190, "disk full");

        var cut = RenderPage();

        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal("The import stopped: disk full", "Click to try again"));
        Surface(cut).Click();
        _import.StartCalls.Should().Be(1);
    }

    [Fact]
    public void Surface_LibraryUnavailable_ShowsTheError_AndCallsNothing()
    {
        _database.Status = DatabaseStatus.Unavailable;
        _database.Error = "disk I/O error";

        var cut = RenderPage();

        SurfaceLines(cut).Should().Equal("Studio's library could not be opened: disk I/O error");
        Surface(cut).GetAttribute("role").Should().BeNull();
        _library.Calls.Should().Be(0);
        _import.ProbeCalls.Should().Be(0);

        Surface(cut).Click();
        _import.StartCalls.Should().Be(0);
    }

    // Final review E2: a full load (Ctrl+R) renders the page statically first and then again in the circuit. Only the
    // circuit reads: the prerender would hold the HTML back, and the reads (the old app's database too) would run twice.
    [Fact]
    public void Prerender_ShowsTheHeaderAndLoading_AndReadsNothing()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        _library.Cards = [Card(1, "Neon")];

        var cut = RenderPage();

        cut.Find(".crumb").TextContent.Should().Be("LoRA Viewer");
        cut.Find(".lora-page .lv-loading").TextContent.Should().Be("Loading");
        cut.FindAll(".sgrid, .lv-surface").Should().BeEmpty();
        _library.Calls.Should().Be(0);
        _library.MissingListReads.Should().Be(0);
        _import.ProbeCalls.Should().Be(0);
        _import.LastRunCalls.Should().Be(0);

        // An import event in the prerender reads nothing either.
        _import.RaiseBatchCommitted();
        _import.RaiseChanged();
        cut.Find(".lora-page .lv-loading").TextContent.Should().Be("Loading");
        _library.Calls.Should().Be(0);
        _import.ProbeCalls.Should().Be(0);
    }

    // ---------- owner's decision of 2026-12-11: the library opens in the background ----------

    [Theory]
    [InlineData(DatabaseStatus.NotInitialized)]
    [InlineData(DatabaseStatus.Opening)]
    public void WhileTheLibraryOpens_SaysSo_AndAsksTheLibraryNothing(DatabaseStatus status)
    {
        _database.Status = status;
        _library.Cards = [Card(1, "Neon")];

        var cut = RenderPage();

        var waiting = cut.Find(".lora-page .lv-opening");
        // The dots are the ellipsis on screen; the accessible name keeps it, and the dots are hidden from assistive tools.
        waiting.TextContent.Should().Be("Opening your library");
        waiting.GetAttribute("aria-label").Should().Be("Opening your library…");
        waiting.GetAttribute("role").Should().Be("status");
        waiting.QuerySelectorAll(".lv-waiting-dots > span").Should().HaveCount(3);
        waiting.QuerySelector(".lv-waiting-dots")!.GetAttribute("aria-hidden").Should().Be("true");
        cut.Find(".crumb").TextContent.Should().Be("LoRA Viewer");
        cut.FindAll(".sgrid, .lv-surface, .lv-loading").Should().BeEmpty();
        cut.Markup.Should().NotContain("could not be opened").And.NotContain("it has not been opened yet");
        _library.Calls.Should().Be(0);
        _library.MissingListReads.Should().Be(0);
        _import.ProbeCalls.Should().Be(0);
        _import.LastRunCalls.Should().Be(0);

        // An import event while it opens reads nothing either.
        _import.RaiseBatchCommitted();
        _import.RaiseChanged();
        _library.Calls.Should().Be(0);
    }

    [Fact]
    public void WhenTheLibraryIsReady_ThePageLoadsOnce_WithoutTheUserDoingAnything()
    {
        _database.Status = DatabaseStatus.Opening;
        _library.Cards = [Card(1, "Neon"), Card(2, "Forest")];
        _library.MissingFiles = LoraFixtures.ManyMissing(2);
        var cut = RenderPage();
        cut.Find(".lv-opening");

        _database.SetStatus(DatabaseStatus.Ready);

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Forest", "Neon"));
        cut.WaitForAssertion(() => cut.Find(".lv-missing-note").TextContent.Should().StartWith("2 files"));
        cut.FindAll(".lv-opening").Should().BeEmpty();

        // Another event for the same state reads nothing more.
        _database.RaiseChanged();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Forest", "Neon"));
        _library.CardReads.Should().Be(1);
        _library.MissingListReads.Should().Be(1);
    }

    [Fact]
    public void WhenTheLibraryIsReady_AnEmptyLibraryShowsTheOffer()
    {
        _database.Status = DatabaseStatus.NotInitialized;
        var cut = RenderPage();
        _database.SetStatus(DatabaseStatus.Opening);
        cut.Find(".lv-opening");

        _database.SetStatus(DatabaseStatus.Ready);

        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(FoundLines));
        _import.ProbeCalls.Should().Be(1);
        _library.CardReads.Should().Be(1);
    }

    [Fact]
    public void WhenTheLibraryCannotBeOpened_ShowsWhy_AndAsksNothing()
    {
        _database.Status = DatabaseStatus.Opening;
        var cut = RenderPage();
        cut.Find(".lv-opening");

        _database.SetStatus(DatabaseStatus.Unavailable, "disk I/O error");

        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal("Studio's library could not be opened: disk I/O error"));
        cut.FindAll(".lv-opening").Should().BeEmpty();
        _library.Calls.Should().Be(0);
        _import.ProbeCalls.Should().Be(0);
    }

    [Fact]
    public async Task ALateLibraryEvent_AfterThePageWent_TouchesNothing()
    {
        _database.Status = DatabaseStatus.Opening;
        _library.Cards = [Card(1, "Neon")];
        RenderPage();
        var handlers = _database.EverSubscribed.ToList();
        handlers.Should().ContainSingle();

        await DisposeComponentsAsync();
        _database.ChangedSubscribers.Should().Be(0);

        // The opening ends on its own thread, with an event already on its way.
        _database.Status = DatabaseStatus.Ready;
        var act = () => Task.Run(() => handlers.ForEach(h => h()));
        await act.Should().NotThrowAsync();
        await Renderer.Dispatcher.InvokeAsync(() => { });
        _library.Calls.Should().Be(0);
    }

    [Fact]
    public void Prerender_WhileTheLibraryOpens_SaysSo_AndReadsNothing()
    {
        SetRendererInfo(new RendererInfo("Static", isInteractive: false));
        _database.Status = DatabaseStatus.Opening;

        var cut = RenderPage();

        cut.Find(".lora-page .lv-opening").TextContent.Should().Be("Opening your library");
        _library.Calls.Should().Be(0);

        // A ready event in the prerender reads nothing either: the circuit's own instance does.
        _database.SetStatus(DatabaseStatus.Ready);
        cut.WaitForAssertion(() => cut.Find(".lora-page .lv-loading").TextContent.Should().Be("Loading"));
        _library.Calls.Should().Be(0);
    }

    [Fact]
    public void Surface_ACardReadThatThrows_IsShownAsUnavailable()
    {
        _library.CardsError = new InvalidOperationException("database is locked");

        var cut = RenderPage();

        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal("Studio's library could not be opened: database is locked"));
        _import.ProbeCalls.Should().Be(0);
    }

    [Fact]
    public void Surface_ACancelledRun_OffersTheImportAgain()
    {
        _import.Current = new ImportProgress(ImportPhase.ImportingLoras, 100, 3190, null);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Surface(cut).GetAttribute("data-state").Should().Be("importing"));

        _import.Publish(new ImportProgress(ImportPhase.Cancelled, 100, 3190, null));

        // The user stopped it; nothing failed. The probe runs now that no import runs.
        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(FoundLines));
        _import.ProbeCalls.Should().Be(1);
    }

    [Fact]
    public void Surface_ClickStartsImport()
    {
        var cut = RenderPage();
        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(FoundLines));

        Surface(cut).Click();

        _import.StartCalls.Should().Be(1);
        cut.WaitForAssertion(() => Surface(cut).GetAttribute("data-state").Should().Be("importing"));
        Surface(cut).GetAttribute("role").Should().BeNull();
    }

    [Theory]
    [InlineData("Enter")]
    [InlineData(" ")]
    public void Surface_EnterStartsImport(string key)
    {
        var cut = RenderPage();
        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(FoundLines));

        Surface(cut).KeyDown(new KeyboardEventArgs { Key = key });

        _import.StartCalls.Should().Be(1);
    }

    [Fact]
    public void Surface_OtherKeys_DoNothing()
    {
        var cut = RenderPage();
        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(FoundLines));

        Surface(cut).KeyDown(new KeyboardEventArgs { Key = "Tab" });
        Surface(cut).KeyDown(new KeyboardEventArgs { Key = "a" });

        _import.StartCalls.Should().Be(0);
    }

    [Fact]
    public void Surface_HasButtonRole()
    {
        var cut = RenderPage();
        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(FoundLines));

        var surface = Surface(cut);
        surface.GetAttribute("role").Should().Be("button");
        surface.GetAttribute("tabindex").Should().Be("0");

        // Painted on the page, never a dialog or an overlay.
        cut.FindAll("[role=dialog], [aria-modal]").Should().BeEmpty();
        cut.FindAll(".lv-surface").Should().ContainSingle();
    }

    public static TheoryData<string> InertStates => new() { "importing", "notfound", "unavailable" };

    [Theory]
    [MemberData(nameof(InertStates))]
    public void Surface_WithoutAClick_HasNoButtonRoleAndNoTabStop(string state)
    {
        switch (state)
        {
            case "importing":
                _import.Current = new ImportProgress(ImportPhase.ImportingLoras, 1, 2, null);
                break;
            case "notfound":
                _import.Probe = new LegacyProbe(LegacyProbeOutcome.NotFound, OldDatabase, 0, 0, null);
                break;
            case "unavailable":
                _database.Status = DatabaseStatus.Unavailable;
                _database.Error = "broken";
                break;
        }

        var cut = RenderPage();

        cut.WaitForAssertion(() => Surface(cut).GetAttribute("data-state").Should().Be(state));
        Surface(cut).GetAttribute("role").Should().BeNull();
        Surface(cut).GetAttribute("tabindex").Should().BeNull();
    }

    // Review focus: the import is a singleton; leaving the page does not stop it, and coming back shows it.
    [Fact]
    public async Task Surface_ShowsRunningImport_AfterReopen()
    {
        var cut = RenderPage();
        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(FoundLines));
        Surface(cut).Click();

        // The page is left; the import goes on without it.
        await DisposeComponentsAsync();
        _import.ChangedSubscribers.Should().Be(1, "only the shared list still listens");
        _import.Current = new ImportProgress(ImportPhase.ImportingLoras, 1200, 3190, null);

        var reopened = RenderPage();

        reopened.WaitForAssertion(() =>
            reopened.Find(".lv-surface .lv-progress-count").TextContent.Should().Be("Importing… 1,200 of 3,190"));
        reopened.Find(".lv-surface button.lv-cancel").Should().NotBeNull();
        _import.CancelCalls.Should().Be(0);
        _import.StartCalls.Should().Be(1);
        _import.ProbeCalls.Should().Be(1);

        // And it keeps following the run.
        _import.Publish(new ImportProgress(ImportPhase.ImportingLoras, 1300, 3190, null));
        reopened.WaitForAssertion(() =>
            reopened.Find(".lv-progress-count").TextContent.Should().Be("Importing… 1,300 of 3,190"));
    }

    [Fact]
    public void Progress_SitsAboveTheGrid_OnceCardsArrive()
    {
        _import.Current = new ImportProgress(ImportPhase.ImportingLoras, 0, 3190, null);
        var cut = RenderPage();
        cut.WaitForAssertion(() => Surface(cut).GetAttribute("data-state").Should().Be("importing"));

        _library.Cards = [Card(1, "Neon"), Card(2, "Forest")];
        _import.Current = new ImportProgress(ImportPhase.ImportingLoras, 100, 3190, null);
        _import.RaiseBatchCommitted();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Forest", "Neon"));
        cut.FindAll(".lv-surface").Should().BeEmpty();
        cut.Find(".lora-page > .lv-progress .lv-progress-count").TextContent.Should().Be("Importing… 100 of 3,190");

        cut.Find(".lv-progress button.lv-cancel").Click();
        _import.CancelCalls.Should().Be(1);

        // Once it ends, the grid stands alone: from now on the import lives in Settings.
        _import.Publish(new ImportProgress(ImportPhase.Completed, 3190, 3190, null));
        cut.WaitForAssertion(() => cut.FindAll(".lv-progress").Should().BeEmpty());
        _import.ProbeCalls.Should().Be(0);
    }

    [Fact]
    public void Sfw_AllCardsHidden_IsAnEmptyGridWithTheCount_NotTheOffer()
    {
        _mode.Mode = ContentMode.Sfw;
        _library.Cards = [Card(1, "A", nsfw: true), Card(2, "B", nsfw: true)];

        var cut = RenderPage();

        cut.WaitForAssertion(() => cut.Find("p.hidden-note").TextContent.Should().Be("2 hidden by SFW mode"));
        cut.Find(".sgrid").Should().NotBeNull();
        cut.FindAll(".sgrid-tile").Should().BeEmpty();
        cut.FindAll(".lv-surface").Should().BeEmpty();
        _import.ProbeCalls.Should().Be(0);
    }

    // ---------- the grid ----------

    [Fact]
    public void Cards_RenderInSelectableGrid()
    {
        _library.Cards = [Card(1, "Neon"), Card(2, "alpha"), Card(3, "Forest")];

        var cut = RenderPage();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("alpha", "Forest", "Neon"));
        cut.Find(".sgrid").ClassList.Should().Contain("sgrid-grid");
        cut.Find(".sbar-count").TextContent.Should().Be("Nothing selected");
        cut.FindAll(".mockup-banner").Should().BeEmpty();
        cut.FindAll(".lv-surface").Should().BeEmpty();
        cut.Find(".crumb").TextContent.Should().Be("LoRA Viewer");

        TileOf(cut, "Forest").Click();

        cut.Find(".sbar-count").TextContent.Should().Be("1 selected");
        TileOf(cut, "Forest").ClassList.Should().Contain("sel");
    }

    [Fact]
    public async Task Sfw_HidesNsfwCards_AndShowsCount()
    {
        _mode.Mode = ContentMode.Sfw;
        _library.Cards = [Card(1, "Safe one"), Card(2, "Spicy one", nsfw: true), Card(3, "Safe two")];

        var cut = RenderPage();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Safe one", "Safe two"));
        cut.Find("p.hidden-note").TextContent.Should().Be("1 hidden by SFW mode");
        cut.Markup.Should().NotContain("Spicy one");

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Safe one", "Safe two", "Spicy one"));
        cut.FindAll(".hidden-note").Should().BeEmpty();
    }

    [Fact]
    public void BaseModelFilter_ListsOnlyVisibleCards_UnknownLast_AndUnselectAllTurnsItOff()
    {
        _mode.Mode = ContentMode.Sfw;
        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
            Card(3, "C", nsfw: true, baseModels: ["Pony"]),
            Card(4, "D", baseModels: ["Unknown"]),
        ];

        var cut = RenderPage();

        // Pony only has a hidden card: SFW must not even name it. Nothing ticked is "all": no count on the button.
        cut.WaitForAssertion(() => FilterOptions(cut).Should().Equal("Flux.1 D", "SDXL 1.0", "Unknown"));
        FilterCount(cut).Should().BeNull();
        cut.Markup.Should().NotContain("Pony");

        ClickFilterRow(cut, "Flux.1 D");
        TileNames(cut).Should().Equal("B");
        FilterTicked(cut, "Flux.1 D").Should().BeTrue();
        FilterCount(cut).Should().Be("1");

        ClickFilterRow(cut, "SDXL 1.0");
        TileNames(cut).Should().Equal("A", "B");
        FilterCount(cut).Should().Be("2");

        ClickFilterRow(cut, "SDXL 1.0");
        TileNames(cut).Should().Equal("B");

        cut.Find(".bmf-clear").Click();
        TileNames(cut).Should().Equal("A", "B", "D");
        FilterCount(cut).Should().BeNull();
        FilterTicked(cut, "Flux.1 D").Should().BeFalse();
    }

    // The ticks are the user's in every mode (owner, review of 2026-12-12): SFW hides a tick it cannot show, it does not
    // drop it.
    [Fact]
    public async Task BaseModelFilter_ATickSfwHides_IsNotShownThere_AndIsTickedAgainInNsfw()
    {
        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "C", nsfw: true, baseModels: ["Pony"]),
        ];
        var cut = RenderPage();
        cut.WaitForAssertion(() => FilterOptions(cut).Should().Equal("Pony", "SDXL 1.0"));
        ClickFilterRow(cut, "Pony");
        TileNames(cut).Should().Equal("C");
        FilterCount(cut).Should().Be("1");

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        // Not listed, not counted, and it does not narrow the grid.
        cut.WaitForAssertion(() => FilterOptions(cut).Should().Equal("SDXL 1.0"));
        TileNames(cut).Should().Equal("A");
        FilterCount(cut).Should().BeNull();
        cut.Markup.Should().NotContain("Pony");

        // Back in NSFW the row is ticked again and filters again.
        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("C"));
        FilterTicked(cut, "Pony").Should().BeTrue();
        FilterCount(cut).Should().Be("1");
    }

    // The page hands the filter one set and changes it in place. "Show only selected" must go off when SFW takes
    // the last selected base model away, or the panel would show an empty list.
    [Fact]
    public async Task BaseModelFilter_ShowOnlySelected_GoesOff_WhenSfwTakesTheLastSelectedBaseModel()
    {
        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
            Card(3, "C", nsfw: true, baseModels: ["Pony"]),
        ];
        var cut = RenderPage();
        cut.WaitForAssertion(() => FilterOptions(cut).Should().Equal("Flux.1 D", "Pony", "SDXL 1.0"));
        ClickFilterRow(cut, "Pony");
        cut.Find(".bmf-only input").Change(true);
        FilterOptions(cut).Should().Equal("Pony");
        cut.Find(".bmf-sel").TextContent.Should().Be("1 of 3 selected");

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => FilterOptions(cut).Should().Equal("Flux.1 D", "SDXL 1.0"));
        cut.Find(".bmf-only input").HasAttribute("checked").Should().BeFalse();
        cut.Find(".bmf-only input").HasAttribute("disabled").Should().BeTrue();
        cut.Find(".bmf-sel").TextContent.Should().Be("0 of 2 selected");
        TileNames(cut).Should().Equal("A", "B");
    }

    // Final review E10: a click on a row SFW just removed can still arrive (Blazor keeps the removed element's handler
    // until the browser acknowledges the render). It must not add a filter nobody can see.
    [Fact]
    public async Task BaseModelFilter_AStaleClickOnARowSfwRemoved_AddsNoFilter()
    {
        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "C", nsfw: true, baseModels: ["Pony"]),
        ];
        var cut = RenderPage();
        cut.WaitForAssertion(() => FilterOptions(cut).Should().Equal("Pony", "SDXL 1.0"));
        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));
        cut.WaitForAssertion(() => FilterOptions(cut).Should().Equal("SDXL 1.0"));
        var page = cut.FindComponent<LoraViewerPage>();

        // What the removed "Pony" row's handler does.
        await cut.InvokeAsync(() => page.Instance.ToggleBaseModel("Pony"));
        page.Render();

        TileNames(cut).Should().Equal("A");
        FilterCount(cut).Should().BeNull();
    }

    // The button sits in the header, which the section outlet only re-renders: its count must follow a change the page
    // makes, not only one the panel's own click makes.
    [Fact]
    public async Task BaseModelFilter_TheButtonsCount_FollowsAToggleMadeThroughThePage()
    {
        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
        ];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "B"));
        FilterCount(cut).Should().BeNull();
        var page = cut.FindComponent<LoraViewerPage>();

        await cut.InvokeAsync(() => page.Instance.ToggleBaseModel("Flux.1 D"));
        page.Render();

        TileNames(cut).Should().Equal("B");
        FilterCount(cut).Should().Be("1");
        cut.Find("button.bmf-btn").ClassList.Should().Contain("on");
        FilterTicked(cut, "Flux.1 D").Should().BeTrue();

        await cut.InvokeAsync(() => page.Instance.ToggleBaseModel("SDXL 1.0"));
        page.Render();

        FilterCount(cut).Should().Be("2");
    }

    // ---------- the saved base-model filter (owner, 2026-12-12: "Save filter", as in the old app) ----------

    private void SaveBaseModels(params string[] names) =>
        _settings.Settings = new StudioSettings(UpdateChannel.Stable, LoraViewerBaseModels: names);

    [Fact]
    public void SavedFilter_TheViewerOpensWithIt_TicksBadgeAndOnlyItsTiles()
    {
        SaveBaseModels("Pony", "Flux.1 D");
        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
            Card(3, "C", baseModels: ["Pony"]),
        ];

        var cut = RenderPage();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("B", "C"));
        FilterCount(cut).Should().Be("2");
        cut.Find("button.bmf-btn").ClassList.Should().Contain("on");
        FilterTicked(cut, "Flux.1 D").Should().BeTrue();
        FilterTicked(cut, "Pony").Should().BeTrue();
        FilterTicked(cut, "SDXL 1.0").Should().BeFalse();
        SaveFilterNote(cut).Should().Be("Saved filter");
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();
        _settings.LoadCalls.Should().Be(1);
    }

    [Fact]
    public void SavedFilter_ANameNoVisibleCardHas_IsNotTicked_AndBreaksNothing()
    {
        SaveBaseModels("Hunyuan Video", "SDXL 1.0");
        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
        ];

        var cut = RenderPage();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A"));
        FilterOptions(cut).Should().Equal("Flux.1 D", "SDXL 1.0");
        FilterCount(cut).Should().Be("1");
        cut.Find(".bmf-sel").TextContent.Should().Be("1 of 2 selected");
        cut.Markup.Should().NotContain("Hunyuan");

        // What the saved filter gives here is what is ticked.
        SaveFilterNote(cut).Should().Be("Saved filter");
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void NothingSaved_TheViewerOpensUnfiltered_AndThereIsNothingToSave()
    {
        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
        ];

        var cut = RenderPage();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "B"));
        FilterCount(cut).Should().BeNull();
        SaveFilterNote(cut).Should().BeEmpty();
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();

        // A tick is something to save.
        ClickFilterRow(cut, "SDXL 1.0");
        SaveFilterNote(cut).Should().BeEmpty();
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeFalse();
    }

    // The settings store never throws for a bad file; should it throw anyway, the cards still load, unfiltered.
    [Fact]
    public void ASettingsReadThatFails_OpensUnfiltered()
    {
        _settings.LoadError = new InvalidOperationException("settings are locked");
        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
        ];

        var cut = RenderPage();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "B"));
        cut.Markup.Should().NotContain("could not be opened");
        FilterCount(cut).Should().BeNull();
    }

    [Fact]
    public async Task SaveFilter_WritesTheTicksInListOrder_AndTheNextVisitOpensWithThem()
    {
        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
            Card(3, "C", baseModels: ["Illustrious"]),
            Card(4, "D", baseModels: ["Unknown"]),
        ];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "B", "C", "D"));

        // Ticked out of the list's order.
        ClickFilterRow(cut, "Unknown");
        ClickFilterRow(cut, "SDXL 1.0");
        ClickFilterRow(cut, "Flux.1 D");
        SaveFilterButton(cut).Click();

        _settings.SavedBaseModels.Should().ContainSingle().Which.Should().Equal("Flux.1 D", "SDXL 1.0", "Unknown");
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();
        SaveFilterNote(cut).Should().Be("Saved filter");
        cut.FindAll(".bmf-panel").Should().ContainSingle();
        TileNames(cut).Should().Equal("A", "B", "D");

        // A new visit: a new page instance.
        await DisposeComponentsAsync();
        var again = RenderPage();

        again.WaitForAssertion(() => TileNames(again).Should().Equal("A", "B", "D"));
        FilterCount(again).Should().Be("3");
        FilterTicked(again, "Illustrious").Should().BeFalse();
        SaveFilterNote(again).Should().Be("Saved filter");
    }

    [Fact]
    public void SaveFilter_WithNothingTicked_RemovesTheSavedFilter()
    {
        SaveBaseModels("Flux.1 D");
        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
        ];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("B"));

        OpenFilter(cut);
        cut.Find(".bmf-clear").Click();

        // Unticked, but still saved: saving now removes it.
        TileNames(cut).Should().Equal("A", "B");
        SaveFilterNote(cut).Should().BeEmpty();
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeFalse();

        SaveFilterButton(cut).Click();

        _settings.SavedBaseModels.Should().ContainSingle().Which.Should().BeEmpty();
        _settings.Settings.LoraViewerBaseModels.Should().BeNull();
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();
        SaveFilterNote(cut).Should().BeEmpty();
    }

    // In SFW mode a base model only NSFW LoRAs have can be neither seen nor unticked, but it is still a tick of the
    // selection, so a save there writes it. A saved name no card has at all is not part of the selection and is
    // dropped by the save.
    [Fact]
    public void SaveFilter_InSfw_KeepsASavedNameOnlyNsfwCardsHave_AndDropsOneNoCardHas()
    {
        _mode.Mode = ContentMode.Sfw;
        SaveBaseModels("Pony", "SDXL 1.0", "Hunyuan Video");
        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
            Card(3, "C", nsfw: true, baseModels: ["Pony"]),
        ];

        var cut = RenderPage();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A"));
        FilterOptions(cut).Should().Equal("Flux.1 D", "SDXL 1.0");
        FilterTicked(cut, "SDXL 1.0").Should().BeTrue();

        // The selection is the saved filter (Pony is a hidden tick): "saved", and SFW does not even name Pony.
        SaveFilterNote(cut).Should().Be("Saved filter");
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();
        cut.Markup.Should().NotContain("Pony");

        ClickFilterRow(cut, "Flux.1 D");
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeFalse();
        SaveFilterButton(cut).Click();

        _settings.SavedBaseModels.Should().ContainSingle().Which.Should().Equal("Flux.1 D", "Pony", "SDXL 1.0");
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();
        SaveFilterNote(cut).Should().Be("Saved filter");
        cut.Markup.Should().NotContain("Pony");
    }

    // Ticks the user changed are never overwritten by the saved filter, also not by a reload.
    [Fact]
    public void SavedFilter_IsNotReapplied_AReloadKeepsWhatTheUserUnticked()
    {
        SaveBaseModels("Flux.1 D", "SDXL 1.0");
        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
            Card(3, "C", baseModels: ["Pony"]),
        ];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "B"));

        ClickFilterRow(cut, "SDXL 1.0");
        TileNames(cut).Should().Equal("B");

        // An import batch reloads the cards.
        _library.Cards = [.. _library.Cards, Card(4, "D", baseModels: ["SDXL 1.0"])];
        _import.RaiseBatchCommitted();

        cut.WaitForAssertion(() => _library.CardReads.Should().Be(2));
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("B"));
        FilterTicked(cut, "SDXL 1.0").Should().BeFalse();
        FilterCount(cut).Should().Be("1");
        _settings.LoadCalls.Should().Be(1);
    }

    [Fact]
    public void SaveFilter_ThatFails_SaysSo_KeepsTheButton_AndTheNextSaveClearsTheNote()
    {
        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
        ];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "B"));
        ClickFilterRow(cut, "Flux.1 D");

        _settings.SaveError = new IOException("The settings file is locked.");
        SaveFilterButton(cut).Click();

        SaveFilterNote(cut).Should().Be("Could not save the filter");
        cut.Find(".bmf-foot .bmf-saved").ClassList.Should().Contain("err");
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeFalse();
        _settings.SavedBaseModels.Should().BeEmpty();
        TileNames(cut).Should().Equal("B");

        // A tick is a new selection: the note about the old one goes.
        ClickFilterRow(cut, "SDXL 1.0");
        SaveFilterNote(cut).Should().BeEmpty();
        ClickFilterRow(cut, "SDXL 1.0");
        SaveFilterButton(cut).Click();
        SaveFilterNote(cut).Should().Be("Could not save the filter");

        _settings.SaveError = null;
        SaveFilterButton(cut).Click();

        SaveFilterNote(cut).Should().Be("Saved filter");
        cut.Find(".bmf-foot .bmf-saved").ClassList.Should().NotContain("err");
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();
        _settings.SavedBaseModels.Should().ContainSingle().Which.Should().Equal("Flux.1 D");
    }

    // ---------- the ticks are kept in every mode: SFW hides what it cannot show, it does not drop it ----------

    // Pony only has an NSFW card, so SFW can neither show nor untick it.
    private static LoraCard[] PonyOnlyNsfwCards() =>
    [
        Card(1, "A", baseModels: ["SDXL 1.0"]),
        Card(2, "B", baseModels: ["Flux.1 D"]),
        Card(3, "C", nsfw: true, baseModels: ["Pony"]),
    ];

    [Fact]
    public async Task SavedFilter_SfwAndBack_TicksTheSavedFilterAgain()
    {
        SaveBaseModels("Pony", "SDXL 1.0");
        _library.Cards = PonyOnlyNsfwCards();
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "C"));

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => FilterOptions(cut).Should().Equal("Flux.1 D", "SDXL 1.0"));
        FilterTicked(cut, "SDXL 1.0").Should().BeTrue();
        TileNames(cut).Should().Equal("A");
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();
        SaveFilterNote(cut).Should().Be("Saved filter");

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "C"));
        FilterTicked(cut, "Pony").Should().BeTrue();
        FilterTicked(cut, "SDXL 1.0").Should().BeTrue();
        FilterCount(cut).Should().Be("2");
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();
        _settings.SavedBaseModels.Should().BeEmpty();
    }

    [Fact]
    public async Task SavedFilter_OpenedInSfw_TicksAllOfItInNsfw()
    {
        _mode.Mode = ContentMode.Sfw;
        SaveBaseModels("Pony", "SDXL 1.0");
        _library.Cards = PonyOnlyNsfwCards();
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A"));

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "C"));
        FilterTicked(cut, "Pony").Should().BeTrue();
        FilterTicked(cut, "SDXL 1.0").Should().BeTrue();
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();
        SaveFilterNote(cut).Should().Be("Saved filter");
    }

    // The user unticked SDXL and never Pony: SFW shows no tick (Pony is hidden), and back in NSFW Pony is still ticked.
    [Fact]
    public async Task SavedFilter_TicksTheUserChanged_AreKeptThroughSfwAndBack()
    {
        SaveBaseModels("Pony", "SDXL 1.0");
        _library.Cards = PonyOnlyNsfwCards();
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "C"));

        ClickFilterRow(cut, "SDXL 1.0");
        TileNames(cut).Should().Equal("C");
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeFalse();

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        // No visible tick: every SFW tile. The selection ({Pony}) still differs from the saved filter.
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "B"));
        FilterCount(cut).Should().BeNull();
        FilterTicked(cut, "SDXL 1.0").Should().BeFalse();
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeFalse();

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("C"));
        FilterTicked(cut, "Pony").Should().BeTrue();
        FilterTicked(cut, "SDXL 1.0").Should().BeFalse();
        FilterCount(cut).Should().Be("1");
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeFalse();
        _settings.SavedBaseModels.Should().BeEmpty();
    }

    // An untick of a base model SFW hides is the user's: SFW and back never put it back. In SFW the selection
    // ({SDXL}) differs from the saved filter ({Pony, SDXL}), so the button is on there too.
    [Fact]
    public async Task SavedFilter_AnUntickSfwHides_IsNotPutBackInNsfw()
    {
        SaveBaseModels("Pony", "SDXL 1.0");
        _library.Cards = PonyOnlyNsfwCards();
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "C"));

        ClickFilterRow(cut, "Pony");
        TileNames(cut).Should().Equal("A");

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => FilterOptions(cut).Should().Equal("Flux.1 D", "SDXL 1.0"));
        FilterTicked(cut, "SDXL 1.0").Should().BeTrue();
        SaveFilterNote(cut).Should().BeEmpty();
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeFalse();

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));

        cut.WaitForAssertion(() => FilterOptions(cut).Should().Equal("Flux.1 D", "Pony", "SDXL 1.0"));
        FilterTicked(cut, "Pony").Should().BeFalse();
        FilterTicked(cut, "SDXL 1.0").Should().BeTrue();
        TileNames(cut).Should().Equal("A");
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeFalse();
        SaveFilterNote(cut).Should().BeEmpty();
        _settings.SavedBaseModels.Should().BeEmpty();
    }

    // The re-review's sequence: unticked Pony in NSFW, then in SFW SDXL unticked and ticked again. Back in NSFW Pony
    // is still unticked.
    [Fact]
    public async Task SavedFilter_AnUntickSfwHides_StaysAfterAnSfwUntickAndRetick()
    {
        SaveBaseModels("Pony", "SDXL 1.0");
        _library.Cards = PonyOnlyNsfwCards();
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "C"));
        ClickFilterRow(cut, "Pony");

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));
        cut.WaitForAssertion(() => FilterOptions(cut).Should().Equal("Flux.1 D", "SDXL 1.0"));
        ClickFilterRow(cut, "SDXL 1.0");
        ClickFilterRow(cut, "SDXL 1.0");
        FilterTicked(cut, "SDXL 1.0").Should().BeTrue();

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));

        cut.WaitForAssertion(() => FilterOptions(cut).Should().Equal("Flux.1 D", "Pony", "SDXL 1.0"));
        FilterTicked(cut, "Pony").Should().BeFalse();
        FilterTicked(cut, "SDXL 1.0").Should().BeTrue();
        TileNames(cut).Should().Equal("A");
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeFalse();
    }

    // Opened in SFW, the user unticks SDXL: Pony, which SFW hides, was never unticked and is ticked in NSFW. A save
    // there writes it.
    [Fact]
    public async Task SavedFilter_OpenedInSfw_AnUntickThere_KeepsTheHiddenTickForNsfw()
    {
        _mode.Mode = ContentMode.Sfw;
        SaveBaseModels("Pony", "SDXL 1.0");
        _library.Cards = PonyOnlyNsfwCards();
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A"));
        ClickFilterRow(cut, "SDXL 1.0");
        TileNames(cut).Should().Equal("A", "B");

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("C"));
        FilterTicked(cut, "Pony").Should().BeTrue();
        FilterTicked(cut, "SDXL 1.0").Should().BeFalse();

        SaveFilterButton(cut).Click();

        _settings.SavedBaseModels.Should().ContainSingle().Which.Should().Equal("Pony");
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();
    }

    // The selection is the same in every mode: a hidden untick made in NSFW makes it differ from the saved filter in SFW
    // too, and a save there writes what the user left ticked.
    [Fact]
    public async Task SaveFilter_InSfw_AfterUntickingAHiddenBaseModelInNsfw_WritesTheSelection()
    {
        SaveBaseModels("Pony", "SDXL 1.0");
        _library.Cards = PonyOnlyNsfwCards();
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "C"));
        ClickFilterRow(cut, "Pony");

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A"));

        SaveFilterButton(cut).HasAttribute("disabled").Should().BeFalse();
        SaveFilterButton(cut).Click();

        _settings.SavedBaseModels.Should().ContainSingle().Which.Should().Equal("SDXL 1.0");
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();
        SaveFilterNote(cut).Should().Be("Saved filter");
    }

    // A tick SFW hides must not empty the grid: Apply takes an empty set as "all", and the hidden tick is not counted.
    [Fact]
    public void SavedFilter_AHiddenOnlyTickInSfw_ShowsEverySfwTile()
    {
        _mode.Mode = ContentMode.Sfw;
        SaveBaseModels("Pony");
        _library.Cards = PonyOnlyNsfwCards();

        var cut = RenderPage();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "B"));
        FilterCount(cut).Should().BeNull();
        FilterOptions(cut).Should().Equal("Flux.1 D", "SDXL 1.0");
        cut.Find(".bmf-sel").TextContent.Should().Be("0 of 2 selected");
        cut.Markup.Should().NotContain("Pony");

        // The selection is the saved filter, but no tick the user can see: no note to name.
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();
        SaveFilterNote(cut).Should().BeEmpty();
    }

    // The names are taken before the write; a tick changed while it runs stays, and the button turns on again.
    [Fact]
    public void SaveFilter_ATickChangedWhileTheSaveRuns_StaysAndTurnsTheButtonOn()
    {
        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
        ];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "B"));
        ClickFilterRow(cut, "Flux.1 D");
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.SaveGate = gate;

        SaveFilterButton(cut).Click();
        ClickFilterRow(cut, "SDXL 1.0");

        // The write is still open while the tick changes.
        _settings.SavedBaseModels.Should().BeEmpty();
        cut.InvokeAsync(gate.SetResult);

        cut.WaitForAssertion(() => _settings.SavedBaseModels.Should().ContainSingle().Which.Should().Equal("Flux.1 D"));
        cut.WaitForAssertion(() => SaveFilterButton(cut).HasAttribute("disabled").Should().BeFalse());
        FilterTicked(cut, "Flux.1 D").Should().BeTrue();
        FilterTicked(cut, "SDXL 1.0").Should().BeTrue();
        TileNames(cut).Should().Equal("A", "B");
        SaveFilterNote(cut).Should().BeEmpty();
    }

    // Final review: a write that fails after the user changed a tick says nothing. The note would be about a selection
    // nobody tried to save; the button is on anyway.
    [Fact]
    public void SaveFilter_ThatFailsAfterATickChanged_ShowsNoFailureNote()
    {
        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
        ];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "B"));
        ClickFilterRow(cut, "Flux.1 D");
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.SaveGate = gate;

        SaveFilterButton(cut).Click();
        ClickFilterRow(cut, "SDXL 1.0");
        cut.InvokeAsync(() => gate.SetException(new IOException("the file is in use")));

        cut.WaitForAssertion(() => gate.Task.IsFaulted.Should().BeTrue());
        cut.WaitForAssertion(() => SaveFilterButton(cut).HasAttribute("disabled").Should().BeFalse());
        SaveFilterNote(cut).Should().BeEmpty();
        _settings.SavedBaseModels.Should().BeEmpty();
        FilterTicked(cut, "Flux.1 D").Should().BeTrue();
        FilterTicked(cut, "SDXL 1.0").Should().BeTrue();

        // The same failure with the ticks unchanged does say so.
        var again = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.SaveGate = again;
        SaveFilterButton(cut).Click();
        cut.InvokeAsync(() => again.SetException(new IOException("the file is in use")));
        cut.WaitForAssertion(() => SaveFilterNote(cut).Should().Be("Could not save the filter"));
    }

    // Final review: a saved name no card has yet (its LoRAs are imported later) is a tick nobody can see. "Unselect
    // all" takes it too, and a save drops it from the ticks as it drops it from the file: the card that brings the
    // name later is not filtered by it.
    [Fact]
    public void SavedFilter_ANameNoCardHasYet_GoesWithUnselectAll_AndDoesNotFilterWhenItsCardArrives()
    {
        SaveBaseModels("Pony", "SDXL 1.0");
        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
        ];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A"));

        OpenFilter(cut);
        cut.Find(".bmf-clear").Click();
        TileNames(cut).Should().Equal("A", "B");
        SaveFilterButton(cut).Click();
        cut.WaitForAssertion(() => _settings.Settings.LoraViewerBaseModels.Should().BeNull());

        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
            Card(3, "C", baseModels: ["Pony"]),
        ];
        _import.RaiseBatchCommitted();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "B", "C"));
        FilterTicked(cut, "Pony").Should().BeFalse();
        FilterCount(cut).Should().BeNull();
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void SaveFilter_DropsATickForANameNoCardHas_SoItsCardDoesNotFilterLater()
    {
        SaveBaseModels("Pony", "SDXL 1.0");
        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
        ];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A"));

        ClickFilterRow(cut, "Flux.1 D");
        SaveFilterButton(cut).Click();
        cut.WaitForAssertion(() => _settings.Settings.LoraViewerBaseModels.Should().Equal("Flux.1 D", "SDXL 1.0"));

        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
            Card(3, "C", baseModels: ["Pony"]),
        ];
        _import.RaiseBatchCommitted();

        cut.WaitForAssertion(() => FilterOptions(cut).Should().Contain("Pony"));
        TileNames(cut).Should().Equal("A", "B");
        FilterTicked(cut, "Pony").Should().BeFalse();
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();
        SaveFilterNote(cut).Should().Be("Saved filter");
    }

    // Unticked and ticked again: the selection is the saved filter again, and SFW and back keep it.
    [Fact]
    public async Task SavedFilter_UntickedAndTickedAgain_IsKeptThroughSfwAndBack()
    {
        SaveBaseModels("Pony", "SDXL 1.0");
        _library.Cards = PonyOnlyNsfwCards();
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "C"));

        ClickFilterRow(cut, "Pony");
        ClickFilterRow(cut, "Pony");
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A"));
        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "C"));
        FilterTicked(cut, "Pony").Should().BeTrue();
        FilterTicked(cut, "SDXL 1.0").Should().BeTrue();
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();
    }

    // After a save, SFW and back keep the ticks, and the selection stays the saved filter.
    [Fact]
    public async Task SaveFilter_AfterASave_SfwAndBack_KeepTheTicks()
    {
        _library.Cards = PonyOnlyNsfwCards();
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "B", "C"));
        ClickFilterRow(cut, "Pony");
        ClickFilterRow(cut, "SDXL 1.0");
        SaveFilterButton(cut).Click();

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A"));
        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A", "C"));
        FilterTicked(cut, "Pony").Should().BeTrue();
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();
    }

    // The first load found no card (an empty library, an import that has not brought any yet): the ticks keep the saved
    // names, and the cards that arrive later come filtered.
    [Fact]
    public void SavedFilter_AFirstLoadWithoutCards_AppliesItWhenTheCardsArrive()
    {
        SaveBaseModels("Flux.1 D");
        var cut = RenderPage();
        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(FoundLines));
        _settings.LoadCalls.Should().Be(1);

        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
        ];
        _import.RaiseBatchCommitted();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("B"));
        FilterTicked(cut, "Flux.1 D").Should().BeTrue();
        FilterCount(cut).Should().Be("1");
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();
        SaveFilterNote(cut).Should().Be("Saved filter");
        _settings.LoadCalls.Should().Be(1);
    }

    [Fact]
    public void SavedFilter_AFirstCardLoadThatFails_ThenOneThatWorks_AppliesIt()
    {
        SaveBaseModels("Flux.1 D");
        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
        ];
        _library.CardsError = new InvalidOperationException("database is locked");
        var cut = RenderPage();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("database is locked"));

        _library.CardsError = null;
        _import.RaiseBatchCommitted();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("B"));
        FilterTicked(cut, "Flux.1 D").Should().BeTrue();
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();
    }

    // Review round 1: "Unselect all" is a new selection too, so an old failure note goes with it.
    [Fact]
    public void SaveFilter_AFailureNote_GoesWithUnselectAll()
    {
        SaveBaseModels("SDXL 1.0");
        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
        ];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A"));
        ClickFilterRow(cut, "Flux.1 D");
        _settings.SaveError = new IOException("The settings file is locked.");
        SaveFilterButton(cut).Click();
        SaveFilterNote(cut).Should().Be("Could not save the filter");

        cut.Find(".bmf-clear").Click();

        // Nothing ticked differs from the saved SDXL, so the button stays on: the note is empty because the failure was
        // cleared, not because nothing is left to save.
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeFalse();
        SaveFilterNote(cut).Should().BeEmpty();
        cut.Find(".bmf-foot .bmf-saved").ClassList.Should().NotContain("err");
    }

    // "Unselect all" removes the ticks the user can see; Pony, which SFW hides, stays a tick, so the save writes it.
    [Fact]
    public void SaveFilter_InSfw_UnselectAll_KeepsOnlyTheSavedNamesSfwHides()
    {
        _mode.Mode = ContentMode.Sfw;
        SaveBaseModels("Pony", "SDXL 1.0");
        _library.Cards = PonyOnlyNsfwCards();
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("A"));

        OpenFilter(cut);
        cut.Find(".bmf-clear").Click();
        SaveFilterButton(cut).Click();

        _settings.SavedBaseModels.Should().ContainSingle().Which.Should().Equal("Pony");
        SaveFilterButton(cut).HasAttribute("disabled").Should().BeTrue();
        SaveFilterNote(cut).Should().BeEmpty();
        TileNames(cut).Should().Equal("A", "B");
        cut.Markup.Should().NotContain("Pony");
    }

    // ---------- review round 1: the settings read before the cards show ----------

    [Fact]
    public void SavedFilter_NoRenderShowsTheCardsUnfilteredFirst()
    {
        SaveBaseModels("Flux.1 D");
        _library.Cards =
        [
            Card(1, "A", baseModels: ["SDXL 1.0"]),
            Card(2, "B", baseModels: ["Flux.1 D"]),
        ];
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.LoadGate = gate;

        var cut = RenderPage();

        // The cards are read; the settings read waits: still "Loading", no tile.
        cut.WaitForAssertion(() => _settings.LoadCalls.Should().Be(1));
        _library.CardReads.Should().Be(1);
        cut.FindAll(".lv-loading").Should().ContainSingle();
        cut.FindAll(".sgrid-tile").Should().BeEmpty();

        gate.SetResult();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("B"));
        FilterCount(cut).Should().Be("1");
    }

    [Fact]
    public async Task SavedFilter_APageThatGoesWhileTheSettingsAreRead_ThrowsNothingAndSavesNothing()
    {
        SaveBaseModels("Flux.1 D");
        _library.Cards = [Card(1, "A", baseModels: ["Flux.1 D"])];
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.LoadGate = gate;
        var cut = RenderPage();
        cut.WaitForAssertion(() => _settings.LoadCalls.Should().Be(1));

        var dispose = () => DisposeComponentsAsync();
        await dispose.Should().NotThrowAsync();
        gate.SetResult();
        await Task.Yield();

        _settings.SavedBaseModels.Should().BeEmpty();
        _settings.LoadCalls.Should().Be(1);
        _library.MissingListReads.Should().Be(0);
    }

    [Fact]
    public void Search_Filter_Sort_ChangeTheGrid()
    {
        _library.Cards =
        [
            Card(1, "Neon Alley", baseModels: ["Flux.1 D"], addedAt: new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero)),
            Card(2, "Forest", triggerWords: ["neon moss"], baseModels: ["SDXL 1.0"], addedAt: new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero)),
            Card(3, "Desert", baseModels: ["Flux.1 D"], addedAt: new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)),
        ];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Desert", "Forest", "Neon Alley"));

        // Search: the name or a trigger word.
        SearchFor(cut, "NEON");
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Forest", "Neon Alley"));

        // Base model on top of the search.
        ClickFilterRow(cut, "Flux.1 D");
        TileNames(cut).Should().Equal("Neon Alley");

        SearchFor(cut, "");
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Desert", "Neon Alley"));

        // Sort.
        cut.Find("select.lv-sort").Change(nameof(LoraSort.RecentlyAdded));
        TileNames(cut).Should().Equal("Desert", "Neon Alley");
        OpenFilter(cut);
        cut.Find(".bmf-clear").Click();
        TileNames(cut).Should().Equal("Forest", "Desert", "Neon Alley");

        cut.Find("select.lv-sort").Change(nameof(LoraSort.NameAsc));
        TileNames(cut).Should().Equal("Desert", "Forest", "Neon Alley");
    }

    // ---------- the sort order is remembered (#30): every change saves itself ----------

    // By name: Desert, Forest, Neon. By the date added: Forest, Desert, Neon.
    private static LoraCard[] SortCards() =>
    [
        Card(1, "Neon", baseModels: ["Flux.1 D"], addedAt: new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero)),
        Card(2, "Forest", baseModels: ["SDXL 1.0"], addedAt: new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero)),
        Card(3, "Desert", baseModels: ["Flux.1 D"], addedAt: new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)),
    ];

    private static void SortBy(IRenderedComponent<IComponent> cut, LoraSort sort) =>
        cut.Find("select.lv-sort").Change(sort.ToString());

    private static string? SortMenu(IRenderedComponent<IComponent> cut) => cut.Find("select.lv-sort").GetAttribute("value");

    [Fact]
    public void SavedSort_TheViewerOpensWithIt_AndNoRenderShowsNameOrderFirst()
    {
        _settings.Settings = new StudioSettings(UpdateChannel.Stable, LoraViewerSort: LoraSort.RecentlyAdded);
        _library.Cards = SortCards();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.LoadGate = gate;

        var cut = RenderPage();

        cut.WaitForAssertion(() => _settings.LoadCalls.Should().Be(1));
        cut.FindAll(".sgrid-tile").Should().BeEmpty();

        gate.SetResult();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Forest", "Desert", "Neon"));
        SortMenu(cut).Should().Be(nameof(LoraSort.RecentlyAdded));
        _settings.LoadCalls.Should().Be(1);
        _settings.SavedSorts.Should().BeEmpty();
    }

    [Fact]
    public async Task Sort_AChange_IsSavedByItself_AndTheNextVisitOpensWithIt()
    {
        _library.Cards = SortCards();
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Desert", "Forest", "Neon"));

        SortBy(cut, LoraSort.RecentlyAdded);

        TileNames(cut).Should().Equal("Forest", "Desert", "Neon");
        _settings.SavedSorts.Should().Equal(LoraSort.RecentlyAdded);

        // A new visit: a new page instance.
        await DisposeComponentsAsync();
        var again = RenderPage();

        again.WaitForAssertion(() => TileNames(again).Should().Equal("Forest", "Desert", "Neon"));
        SortMenu(again).Should().Be(nameof(LoraSort.RecentlyAdded));
    }

    // The page's own token is cancelled when it goes; the save must not be.
    [Fact]
    public async Task Sort_ChangedJustBeforeLeaving_IsStillSaved()
    {
        _library.Cards = SortCards();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _settings.SaveGate = gate;
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(3));

        SortBy(cut, LoraSort.RecentlyPublished);
        var dispose = () => DisposeComponentsAsync();
        await dispose.Should().NotThrowAsync();
        _settings.SavedSorts.Should().BeEmpty();
        gate.SetResult();

        for (var i = 0; i < 100 && _settings.SavedSorts.Count == 0; i++)
            await Task.Delay(10);
        _settings.SavedSorts.Should().Equal(LoraSort.RecentlyPublished);
    }

    // Review round 1: the end of the write changes nothing on screen, so it must not render ~1,800 tiles' grid again.
    [Fact]
    public async Task Sort_AChange_RendersTheGridOnce_NotAgainWhenTheSaveEnds()
    {
        _library.Cards = SortCards();

        // A plain source on purpose: the save goes on inside SetResult, on the dispatcher.
        var gate = new TaskCompletionSource();
        _settings.SaveGate = gate;
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(3));
        var grid = cut.FindComponent<SelectableGrid<LoraCard>>();

        SortBy(cut, LoraSort.RecentlyAdded);
        TileNames(cut).Should().Equal("Forest", "Desert", "Neon");
        var rendered = grid.RenderCount;

        // On the page's dispatcher, where the save goes on: a render it asks for has run when this returns.
        await cut.InvokeAsync(gate.SetResult);
        await cut.InvokeAsync(() => { });

        _settings.SavedSorts.Should().Equal(LoraSort.RecentlyAdded);
        grid.RenderCount.Should().Be(rendered);
    }

    [Fact]
    public void Sort_ASaveThatFails_StillSorts()
    {
        _settings.SaveError = new IOException("The settings file is locked.");
        _library.Cards = SortCards();
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(3));

        SortBy(cut, LoraSort.RecentlyAdded);

        TileNames(cut).Should().Equal("Forest", "Desert", "Neon");
        SortMenu(cut).Should().Be(nameof(LoraSort.RecentlyAdded));
        cut.Markup.Should().NotContain("locked");
        _settings.SavedSorts.Should().BeEmpty();

        // The next change is tried again.
        _settings.SaveError = null;
        SortBy(cut, LoraSort.RecentlyPublished);
        _settings.SavedSorts.Should().Equal(LoraSort.RecentlyPublished);
    }

    [Fact]
    public void SavedSort_AFirstLoadWithoutCards_AppliesWhenTheCardsArrive()
    {
        _settings.Settings = new StudioSettings(UpdateChannel.Stable, LoraViewerSort: LoraSort.RecentlyAdded);
        var cut = RenderPage();
        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(FoundLines));

        _library.Cards = SortCards();
        _import.RaiseBatchCommitted();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Forest", "Desert", "Neon"));
        SortMenu(cut).Should().Be(nameof(LoraSort.RecentlyAdded));
        _settings.LoadCalls.Should().Be(1);
    }

    [Fact]
    public void SaveFilter_LeavesTheSavedSortAlone()
    {
        _settings.Settings = new StudioSettings(UpdateChannel.Stable, LoraViewerSort: LoraSort.RecentlyAdded);
        _library.Cards = SortCards();
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(3));

        // Both base models: the two orders differ for what is left.
        ClickFilterRow(cut, "Flux.1 D");
        ClickFilterRow(cut, "SDXL 1.0");
        SaveFilterButton(cut).Click();

        TileNames(cut).Should().Equal("Forest", "Desert", "Neon");
        SortMenu(cut).Should().Be(nameof(LoraSort.RecentlyAdded));
        _settings.SavedBaseModels.Should().ContainSingle();
        _settings.SavedSorts.Should().BeEmpty();
        _settings.Settings.LoraViewerSort.Should().Be(LoraSort.RecentlyAdded);
    }

    // Review round 1: a key or a selection click must not re-render ~1,800 tiles; only new card instances do.
    [Fact]
    public void Typing_AndSelecting_RenderNoTile_OnlyNewCardsDo()
    {
        _library.Cards = [Card(1, "Neon"), Card(2, "Forest"), Card(3, "Desert")];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(3));
        var tiles = cut.FindComponents<LoraTile>().ToDictionary(t => t.Instance.Card.Name);
        var tileRenders = tiles.ToDictionary(t => t.Key, t => t.Value.RenderCount);

        // A selection click renders the grid and the page, but no tile. Nor does it rebuild the header: the base-model
        // filter (its open panel, its own search, its focus) is the same one.
        var filter = cut.FindComponent<BaseModelFilter>().Instance;
        TileOf(cut, "Forest").Click();
        cut.Find(".sbar-count").TextContent.Should().Be("1 selected");
        tiles.Should().AllSatisfy(t => t.Value.RenderCount.Should().Be(tileRenders[t.Key]));
        cut.FindComponent<BaseModelFilter>().Instance.Should().BeSameAs(filter);

        // The search changes: the page renders once, the tiles that stay do not. Counted on the grid,
        // which gets a new list of cards in every page render. The page's own count does not say it: when a render
        // changes nothing in the page's own markup, bunit adds one to it for every child that rendered.
        var grid = cut.FindComponent<SelectableGrid<LoraCard>>();
        var gridRenders = grid.RenderCount;
        SearchFor(cut, "o");
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Forest", "Neon"));
        grid.RenderCount.Should().Be(gridRenders + 1);
        tiles["Forest"].RenderCount.Should().Be(tileRenders["Forest"]);
        tiles["Neon"].RenderCount.Should().Be(tileRenders["Neon"]);

        // Task 10: opening the detail panel, switching its version and closing it render no tile either.
        var forest = _library.Cards.Single(c => c.Name == "Forest");
        _library.Details[forest.Key] = LoraFixtures.Detail("Forest",
        [
            LoraFixtures.Version(20, "v2", triggerWords: ["moss"]),
            LoraFixtures.Version(10, "v1", installed: false, triggerWords: ["fern"]),
        ]);
        TileOf(cut, "Forest").DoubleClick();
        cut.WaitForAssertion(() => cut.Find("select.lv-version").Should().NotBeNull());
        cut.Find("select.lv-version").Change("10");
        cut.WaitForAssertion(() => cut.Find(".lv-trigger-words").TextContent.Should().Contain("fern"));
        cut.Find("button.lv-detail-close").Click();
        cut.WaitForAssertion(() => cut.FindAll(".lv-detail").Should().BeEmpty());
        tiles["Forest"].RenderCount.Should().Be(tileRenders["Forest"]);
        tiles["Neon"].RenderCount.Should().Be(tileRenders["Neon"]);

        // A reload brings new instances: those tiles render again. (bunit counts a tile's own render plus its
        // children's, so the count goes up by more than one.)
        _library.Cards = [Card(1, "Neon"), Card(2, "Forest"), Card(3, "Desert")];
        _import.RaiseBatchCommitted();
        cut.WaitForAssertion(() => tiles["Forest"].RenderCount.Should().BeGreaterThan(tileRenders["Forest"]));
        tiles["Neon"].RenderCount.Should().BeGreaterThan(tileRenders["Neon"]);
    }

    // ---------- review round 1: an import that shows nothing says so ----------

    private static readonly string[] ImportedNothingLines =
    [
        "Your DiffusionNexus library is imported.",
        "None of its LoRA files were found on this PC.",
        "You can import again in Settings.",
    ];

    [Fact]
    public void Surface_ImportedNothing_AfterACompletedRun_IsNotAnOffer()
    {
        _import.LastRun = FakeLegacyImportService.Run("Completed");
        _library.MissingFiles = LoraFixtures.ManyMissing(4);

        var cut = RenderPage();

        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(ImportedNothingLines));
        Surface(cut).GetAttribute("data-state").Should().Be("importednothing");
        Surface(cut).GetAttribute("role").Should().BeNull();
        Surface(cut).GetAttribute("tabindex").Should().BeNull();
        cut.Find(".lv-missing-note").TextContent.Should().StartWith("4 files no longer on disk");

        // Task 10: the way to import again is named and linked, as in Not found.
        cut.Find(".lv-surface a[href='settings']").TextContent.Should().Be("Settings");

        Surface(cut).Click();
        Surface(cut).KeyDown(new KeyboardEventArgs { Key = "Enter" });
        _import.StartCalls.Should().Be(0);
        _import.ProbeCalls.Should().Be(0);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Failed")]
    [InlineData("Cancelled")]
    public void Surface_WithoutACompletedLastRun_ShowsTheProbeAsBefore(string? outcome)
    {
        _import.LastRun = outcome is null ? null : FakeLegacyImportService.Run(outcome);

        var cut = RenderPage();

        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(FoundLines));
        _import.ProbeCalls.Should().Be(1);
    }

    [Fact]
    public void Surface_ALastRunThatCannotBeRead_CountsAsNone()
    {
        _import.LastRunError = new InvalidOperationException("database is locked");

        var cut = RenderPage();

        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(FoundLines));
    }

    [Fact]
    public async Task Surface_ImportedNothing_SurvivesAReopen_AndIsReadOncePerLoad()
    {
        _import.LastRun = FakeLegacyImportService.Run("Completed");
        var cut = RenderPage();
        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(ImportedNothingLines));

        // Renders do not read it again.
        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));
        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));
        _import.LastRunCalls.Should().Be(1);

        await DisposeComponentsAsync();
        var reopened = RenderPage();

        reopened.WaitForAssertion(() => SurfaceLines(reopened).Should().Equal(ImportedNothingLines));
        _import.LastRunCalls.Should().Be(2);
    }

    [Fact]
    public void Surface_ARunOfThisSessionThatCompletesWithNoCards_SaysImportedNothing()
    {
        var cut = RenderPage();
        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(FoundLines));
        Surface(cut).Click();

        _import.LastRun = FakeLegacyImportService.Run("Completed");
        _import.Publish(new ImportProgress(ImportPhase.Completed, 3190, 3190, null));

        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(ImportedNothingLines));
        _library.CardReads.Should().Be(2);
    }

    [Fact]
    public void Surface_ACancelledRunStartedHere_IsProbedAgain()
    {
        var cut = RenderPage();
        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(FoundLines));
        _import.ProbeCalls.Should().Be(1);
        Surface(cut).Click();

        // The counts on the surface must never be from before the run.
        _import.Probe = new LegacyProbe(LegacyProbeOutcome.Found, OldDatabase, 3200, 26600, null);
        _import.LastRun = FakeLegacyImportService.Run("Cancelled");
        _import.Publish(new ImportProgress(ImportPhase.Cancelled, 50, 3200, null));

        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Contain("3,200 LoRAs · 26,600 preview pictures found"));
        _import.ProbeCalls.Should().Be(2);
    }

    // Review round 1: a run the page started and that ended before the page saw it running still counts as ended.
    [Fact]
    public void ARunStartedHere_ThatGoesStraightToFailed_ReloadsAndShowsFailed()
    {
        var cut = RenderPage();
        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(FoundLines));
        Surface(cut).Click();

        _import.Publish(new ImportProgress(ImportPhase.Failed, 0, 0, "the old file is locked"));

        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal("The import stopped: the old file is locked", "Click to try again"));
        _library.CardReads.Should().Be(2);
    }

    [Fact]
    public void ARunStartedHere_ThatGoesStraightToCompleted_ReloadsAndProbesAgain()
    {
        var cut = RenderPage();
        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(FoundLines));
        Surface(cut).Click();

        // No log row (it could not be written): the probe states apply, with a fresh probe.
        _import.Publish(new ImportProgress(ImportPhase.Completed, 3190, 3190, null));

        cut.WaitForAssertion(() => _import.ProbeCalls.Should().Be(2));
        _library.CardReads.Should().Be(2);
        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(FoundLines));
    }

    // Review round 1 of task 12: a short run can end on the thread pool before Start() returns, so the page never sees it
    // running. Its end is a new end state all the same: one reload.
    [Fact]
    public void ARunThatEndsBeforeItsStartReturns_StillReloadsOnce()
    {
        var cut = RenderPage();
        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(FoundLines));
        _import.OnStart = () => _import.Current = new ImportProgress(ImportPhase.Completed, 3190, 3190, null);

        Surface(cut).Click();
        _library.Cards = [Card(1, "First")];
        _import.RaiseChanged();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("First"));
        _library.CardReads.Should().Be(2);

        // Another event for the same end reads nothing more.
        _import.RaiseChanged();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("First"));
        _library.CardReads.Should().Be(2);
    }

    // A run started elsewhere (another window) whose events all reach the page after it ended: one reload.
    [Fact]
    public void ARunStartedElsewhere_SeenOnlyAfterItsEnd_ReloadsOnce()
    {
        _library.Cards = [Card(1, "First")];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("First"));

        _import.Current = new ImportProgress(ImportPhase.ImportingLoras, 10, 3190, null);
        _import.Current = new ImportProgress(ImportPhase.Completed, 3190, 3190, null);
        _library.Cards = [Card(1, "First"), Card(2, "Second")];
        _import.RaiseChanged();
        _import.RaiseChanged();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("First", "Second"));
        _library.CardReads.Should().Be(2);
        _import.StartCalls.Should().Be(0);
    }

    [Fact]
    public void LayoutSwitch_GridAndShowcase()
    {
        _library.Cards = [Card(1, "Wide", ratio: 1.5, pictureId: 7), Card(2, "Tall", ratio: 0.5, pictureId: 8)];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(2));
        cut.FindAll(".seg button").Single(b => b.TextContent.Trim() == "Grid").ClassList.Should().Contain("on");

        TileOf(cut, "Wide").Click();
        cut.FindAll(".seg button").Single(b => b.TextContent.Trim() == "Showcase").Click();

        cut.Find(".sgrid").ClassList.Should().Contain("sgrid-showcase");
        TileOf(cut, "Wide").GetAttribute("style").Should().Be("width:270px;height:180px");
        TileOf(cut, "Tall").GetAttribute("style").Should().Be("width:90px;height:180px");
        cut.Find(".sbar-count").TextContent.Should().Be("1 selected");

        cut.FindAll(".seg button").Single(b => b.TextContent.Trim() == "Grid").Click();
        cut.Find(".sgrid").ClassList.Should().Contain("sgrid-grid");
    }

    [Fact]
    public void Tile_ShowsPictureNameChipsAndVersions_OrNoPreview()
    {
        _library.Cards =
        [
            Card(1, "With picture", pictureId: 42, baseModels: ["Flux.1 D", "Unknown"], versions: 3),
            Card(2, "Without picture"),
        ];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(2));

        var with = TileOf(cut, "With picture");
        var img = with.QuerySelector("img")!;
        img.GetAttribute("src").Should().Be("library/images/42?size=thumb&v=fx");
        img.GetAttribute("loading").Should().Be("lazy");
        // A picture that fails to load shows "No preview" too: a class swap in the markup, no script file.
        img.GetAttribute("onerror").Should().Contain("no-pic");
        with.QuerySelector(".lv-thumb")!.ClassList.Should().NotContain("no-pic");
        with.QuerySelector(".lv-name")!.TextContent.Should().Be("With picture");
        with.QuerySelectorAll(".lv-tile-chip").Select(c => c.TextContent).Should().Equal("Flux.1 D", "Unknown");
        with.QuerySelector(".lv-versions")!.TextContent.Should().Be("3 versions");

        var without = TileOf(cut, "Without picture");
        without.QuerySelector("img").Should().BeNull();
        without.QuerySelector(".lv-thumb")!.ClassList.Should().Contain("no-pic");
        without.QuerySelector(".lv-nopic")!.TextContent.Should().Be("No preview");
        without.QuerySelector(".lv-versions").Should().BeNull();
    }

    [Fact]
    public void CardButtons_AreTileTools()
    {
        _library.Cards = [Card(1, "Neon", triggerWords: ["neon"], pageId: 5)];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(1));

        var buttons = TileOf(cut, "Neon").QuerySelectorAll(".lv-tools button");
        buttons.Select(b => b.GetAttribute("aria-label")).Should().Equal(
            "Copy trigger words", "Copy filename", "Open folder", "Open on Civitai");
        foreach (var button in buttons)
        {
            button.ParentElement!.ClassList.Should().Contain("tile-tool");
            button.GetAttribute("title").Should().Be(button.GetAttribute("aria-label"));
        }

        // A tool acts on its card and never selects it.
        foreach (var label in new[] { "Copy trigger words", "Copy filename", "Open folder", "Open on Civitai" })
            cut.Find($".lv-tools button[aria-label='{label}']").Click();

        cut.FindAll(".sgrid-tile.sel").Should().BeEmpty();
        cut.Find(".sbar-count").TextContent.Should().Be("Nothing selected");
    }

    // ---------- owner's decision of 2026-12-11: in SFW mode a visible card never shows an NSFW picture ----------

    [Fact]
    public void Sfw_AVisibleCardWithAnNsfwPrimary_ShowsItsSafePicture()
    {
        _mode.Mode = ContentMode.Sfw;
        _library.Cards = [Card(1, "Rated safe", pictureId: 42, primaryIsSafe: false, safePictureId: 43)];

        var cut = RenderPage();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Rated safe"));
        TileOf(cut, "Rated safe").QuerySelector("img")!.GetAttribute("src").Should().Be("library/images/43?size=thumb&v=fx");
        cut.Markup.Should().NotContain("library/images/42");
    }

    [Fact]
    public void Sfw_AVisibleCardWithoutASafePicture_ShowsNoPreview()
    {
        _mode.Mode = ContentMode.Sfw;
        _library.Cards = [Card(1, "Rated safe", pictureId: 42, primaryIsSafe: false)];

        var cut = RenderPage();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Rated safe"));
        var tile = TileOf(cut, "Rated safe");
        tile.QuerySelector("img").Should().BeNull();
        tile.QuerySelector(".lv-thumb")!.ClassList.Should().Contain("no-pic");
        tile.QuerySelector(".lv-nopic")!.TextContent.Should().Be("No preview");
    }

    [Fact]
    public void Nsfw_ShowsThePrimaryPicture()
    {
        _library.Cards = [Card(1, "Rated safe", pictureId: 42, primaryIsSafe: false, safePictureId: 43)];

        var cut = RenderPage();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Rated safe"));
        TileOf(cut, "Rated safe").QuerySelector("img")!.GetAttribute("src").Should().Be("library/images/42?size=thumb&v=fx");
    }

    // The grid's render savings stay: a mode switch re-renders only the tiles whose two pictures differ.
    [Fact]
    public async Task AModeSwitch_RendersOnlyTheTilesWhosePicturesDiffer()
    {
        _library.Cards =
        [
            Card(1, "Two pictures", pictureId: 42, primaryIsSafe: false, safePictureId: 43),
            Card(2, "One picture", pictureId: 44),
            Card(3, "No picture"),
            Card(4, "Nothing safe", pictureId: 45, primaryIsSafe: false),
        ];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(4));
        var tiles = cut.FindComponents<LoraTile>().ToDictionary(t => t.Instance.Card.Name);
        var renders = tiles.ToDictionary(t => t.Key, t => t.Value.RenderCount);

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => TileOf(cut, "Two pictures").QuerySelector("img")!.GetAttribute("src").Should().Be("library/images/43?size=thumb&v=fx"));
        TileOf(cut, "Nothing safe").QuerySelector("img").Should().BeNull();
        tiles["Two pictures"].RenderCount.Should().BeGreaterThan(renders["Two pictures"]);
        tiles["Nothing safe"].RenderCount.Should().BeGreaterThan(renders["Nothing safe"]);
        tiles["One picture"].RenderCount.Should().Be(renders["One picture"]);
        tiles["No picture"].RenderCount.Should().Be(renders["No picture"]);
        TileOf(cut, "One picture").QuerySelector("img")!.GetAttribute("src").Should().Be("library/images/44?size=thumb&v=fx");

        renders = tiles.ToDictionary(t => t.Key, t => t.Value.RenderCount);
        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));

        cut.WaitForAssertion(() => TileOf(cut, "Two pictures").QuerySelector("img")!.GetAttribute("src").Should().Be("library/images/42?size=thumb&v=fx"));
        TileOf(cut, "Nothing safe").QuerySelector("img")!.GetAttribute("src").Should().Be("library/images/45?size=thumb&v=fx");
        tiles["One picture"].RenderCount.Should().Be(renders["One picture"]);
        tiles["No picture"].RenderCount.Should().Be(renders["No picture"]);
    }

    [Fact]
    public async Task Showcase_UsesTheRatioOfThePictureShownInTheMode()
    {
        _library.Cards = [Card(1, "Wide then tall", pictureId: 42, ratio: 1.5, primaryIsSafe: false, safePictureId: 43, safeRatio: 0.5)];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(1));
        cut.FindAll(".seg button").Single(b => b.TextContent.Trim() == "Showcase").Click();

        TileOf(cut, "Wide then tall").GetAttribute("style").Should().Be("width:270px;height:180px");

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => TileOf(cut, "Wide then tall").GetAttribute("style").Should().Be("width:90px;height:180px"));
    }

    // Final review, addition to E3: another picture behind the same id (a new version token) gets the new URL. The tile
    // keys its picture element by id and version, so the browser gets a new element without an earlier "no-pic" class;
    // the key itself lives only in the render tree, which the markup does not show.
    [Fact]
    public void Tile_AnotherPictureBehindTheSameId_GetsTheNewUrl()
    {
        var card = Card(1, "Neon", pictureId: 42);
        _library.Cards = [card];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(1));
        cut.Find(".lv-thumb img").GetAttribute("src").Should().Be("library/images/42?size=thumb&v=fx");

        _library.Cards = [new LoraCard { Key = card.Key, ModelIds = card.ModelIds, Name = card.Name, BaseModels = card.BaseModels,
            PictureId = 42, PictureVersion = "other", PictureAspectRatio = 1, TriggerWords = [], FileName = card.FileName,
            FilePath = card.FilePath, FolderPath = card.FolderPath, AddedAt = card.AddedAt, VersionCount = 1, Verdict = card.Verdict }];
        _import.RaiseBatchCommitted();

        cut.WaitForAssertion(() => cut.Find(".lv-thumb img").GetAttribute("src").Should().Be("library/images/42?size=thumb&v=other"));
    }

    // Review of the owner's decisions, point 8: the same in SFW mode, for the safe picture. The tile keys its picture
    // element by the shown picture and its token, so the browser gets a new element without an earlier "no-pic" class;
    // the key itself lives only in the render tree, which the markup does not show.
    [Fact]
    public void Sfw_AnotherSafePictureBehindTheSameId_GetsTheNewUrl()
    {
        _mode.Mode = ContentMode.Sfw;
        var card = Card(1, "Neon", pictureId: 42, primaryIsSafe: false, safePictureId: 43);
        _library.Cards = [card];
        var cut = RenderPage();
        cut.WaitForAssertion(() => cut.Find(".lv-thumb img").GetAttribute("src").Should().Be("library/images/43?size=thumb&v=fx"));

        _library.Cards = [new LoraCard { Key = card.Key, ModelIds = card.ModelIds, Name = card.Name, BaseModels = card.BaseModels,
            PictureId = 42, PictureVersion = LoraFixtures.FixtureVersion, PictureAspectRatio = 1,
            SafePictureId = 43, SafePictureVersion = "other", SafePictureAspectRatio = 1, TriggerWords = [], FileName = card.FileName,
            FilePath = card.FilePath, FolderPath = card.FolderPath, AddedAt = card.AddedAt, VersionCount = 1, Verdict = card.Verdict }];
        _import.RaiseBatchCommitted();

        cut.WaitForAssertion(() => cut.Find(".lv-thumb img").GetAttribute("src").Should().Be("library/images/43?size=thumb&v=other"));
        cut.Markup.Should().NotContain("library/images/42", "SFW mode never asks for the NSFW primary");
    }

    // Final review E3: one TileTool per card for its four buttons, not four (about 5,400 fewer components in the grid).
    [Fact]
    public void CardButtons_ShareOneTileTool()
    {
        _library.Cards = [Card(1, "Neon", triggerWords: ["neon"], pageId: 5), Card(2, "Forest")];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(2));

        foreach (var tile in cut.FindAll(".sgrid-tile"))
        {
            tile.QuerySelectorAll(".tile-tool").Should().ContainSingle();
            tile.QuerySelectorAll(".tile-tool button").Should().HaveCount(4);
        }

        cut.FindComponents<DiffusionNexus.Studio.Electron.Components.Grid.TileTool>().Should().HaveCount(2);
    }

    // Final review E3: a click re-renders the grid once and hands every untouched tile the handlers it had.
    [Fact]
    public void AClick_KeepsEveryTilesHandlers_AndRendersNoTile()
    {
        _library.Cards = [Card(1, "Neon"), Card(2, "Forest"), Card(3, "Desert")];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(3));
        IReadOnlyList<string?> Ids() =>
            [.. cut.FindAll(".sgrid-tile").SelectMany(t => new[] { t.GetAttribute("blazor:onclick"), t.GetAttribute("blazor:ondblclick") })];
        var before = Ids();
        var tiles = cut.FindComponents<LoraTile>().ToDictionary(t => t.Instance.Card.Name, t => t.RenderCount);

        TileOf(cut, "Forest").Click();
        TileOf(cut, "Neon").Click(new MouseEventArgs { CtrlKey = true });

        cut.Find(".sbar-count").TextContent.Should().Be("2 selected");
        Ids().Should().Equal(before);
        cut.FindComponents<LoraTile>().Should().AllSatisfy(t => t.RenderCount.Should().Be(tiles[t.Instance.Card.Name]));
    }

    [Fact]
    public void CopyTriggerWords_UsesClipboard_DisabledWhenNone()
    {
        _library.Cards = [Card(1, "With words", triggerWords: ["neon", "glowing eyes"]), Card(2, "No words")];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(2));

        TileOf(cut, "With words").QuerySelector("button[aria-label='Copy trigger words']")!.HasAttribute("disabled").Should().BeFalse();
        TileOf(cut, "No words").QuerySelector("button[aria-label='Copy trigger words']")!.HasAttribute("disabled").Should().BeTrue();

        cut.FindAll("button[aria-label='Copy trigger words']").First(b => !b.HasAttribute("disabled")).Click();

        _clipboard.Copied.Should().Equal("neon, glowing eyes");
    }

    [Fact]
    public void CopyFilename_UsesClipboard()
    {
        _library.Cards = [Card(1, "Neon Alley")];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(1));

        cut.Find("button[aria-label='Copy filename']").Click();

        _clipboard.Copied.Should().Equal("Neon_Alley");
    }

    [Fact]
    public void OpenFolder_CallsShell()
    {
        _library.Cards = [Card(1, "Neon Alley")];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(1));

        cut.Find("button[aria-label='Open folder']").Click();

        _shell.ShownItems.Should().Equal(@"X:\Fixture\Loras\Neon_Alley.safetensors");
    }

    [Fact]
    public void OpenOnCivitai_BuildsUrl_DisabledWithoutPage()
    {
        _library.Cards =
        [
            Card(1, "Both ids", pageId: 123, versionId: 456),
            Card(2, "Page only", pageId: 77),
            Card(3, "No page"),
        ];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(3));

        TileOf(cut, "Both ids").QuerySelector("button[aria-label='Open on Civitai']")!.Click();
        TileOf(cut, "Page only").QuerySelector("button[aria-label='Open on Civitai']")!.Click();

        _shell.OpenedUrls.Should().Equal("https://civitai.com/models/123?modelVersionId=456", "https://civitai.com/models/77");
        TileOf(cut, "No page").QuerySelector("button[aria-label='Open on Civitai']")!.HasAttribute("disabled").Should().BeTrue();
    }

    [Theory]
    [InlineData(123, 456, "https://civitai.com/models/123?modelVersionId=456")]
    [InlineData(123, null, "https://civitai.com/models/123")]
    [InlineData(null, 456, null)]
    [InlineData(null, null, null)]
    public void CivitaiUrl_IsThePageWithTheShownVersion(int? pageId, int? versionId, string? expected)
    {
        LoraTile.CivitaiUrl(Card(1, "x", pageId: pageId, versionId: versionId)).Should().Be(expected);
    }

    [Fact]
    public void MissingNote_ShowsCount_LinksToMissingPage()
    {
        _library.Cards = [Card(1, "Neon")];
        _library.MissingFiles = LoraFixtures.ManyMissing(3);

        var cut = RenderPage();

        cut.WaitForAssertion(() => cut.Find(".lv-missing-note").TextContent.Should().Be("3 files no longer on disk · Review and clean up"));
        cut.Find(".lv-missing-note a[href='lora-viewer/missing']").TextContent.Should().Be("Review and clean up");
    }

    [Fact]
    public void MissingNote_OneFile_IsSingular_AndNoneShowsNothing()
    {
        _library.Cards = [Card(1, "Neon")];
        _library.MissingFiles = LoraFixtures.ManyMissing(1);
        var cut = RenderPage();
        cut.WaitForAssertion(() => cut.Find(".lv-missing-note").TextContent.Should().Be("1 file no longer on disk · Review and clean up"));

        _library.MissingFiles = LoraFixtures.ManyMissing(0);
        _import.RaiseBatchCommitted();

        cut.WaitForAssertion(() => cut.FindAll(".lv-missing-note").Should().BeEmpty());
    }

    // Final review E6: one number for the missing files, the same as the missing-files page's heading and its "Remove
    // all" (MissingFilesPageTests.OneNumber_…): flagged missing, on a connected drive, visible in the mode.
    [Theory]
    [InlineData(ContentMode.Nsfw, "3 files no longer on disk · Review and clean up")]
    [InlineData(ContentMode.Sfw, "2 files no longer on disk · Review and clean up")]
    public void MissingNote_CountsOnlyVisibleRowsOnAConnectedDrive(ContentMode mode, string expected)
    {
        _mode.Mode = mode;
        _library.Cards = [Card(1, "Neon")];
        _library.MissingFiles = LoraFixtures.MixedMissing();

        var cut = RenderPage();

        cut.WaitForAssertion(() => cut.Find(".lv-missing-note").TextContent.Should().Be(expected));
    }

    [Fact]
    public async Task MissingNote_FollowsTheMode_AndIsGoneWhenNothingCounts()
    {
        _library.Cards = [Card(1, "Neon")];
        _library.MissingFiles = [LoraFixtures.Missing(3, "Spicy", nsfw: true), LoraFixtures.Missing(5, "Offline", unreachable: true)];
        var cut = RenderPage();
        cut.WaitForAssertion(() => cut.Find(".lv-missing-note").TextContent.Should().StartWith("1 file no longer on disk"));

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => cut.FindAll(".lv-missing-note").Should().BeEmpty());
        _library.MissingListReads.Should().Be(1, "a mode change counts the list it has");
    }

    [Fact]
    public void Numbers_UseInvariantThousands_UnderAGermanLocale()
    {
        var culture = CultureInfo.CurrentCulture;
        var uiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("de-DE");
        try
        {
            _library.MissingFiles = LoraFixtures.ManyMissing(1500);
            var cut = RenderPage();

            cut.WaitForAssertion(() => SurfaceLines(cut).Should().Contain("3,190 LoRAs · 26,557 preview pictures found"));
            cut.Find(".lv-missing-note").TextContent.Should().StartWith("1,500 files no longer on disk");

            _import.Publish(new ImportProgress(ImportPhase.ImportingLoras, 1200, 3190, null));
            cut.WaitForAssertion(() => cut.Find(".lv-progress-count").TextContent.Should().Be("Importing… 1,200 of 3,190"));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = uiCulture;
        }
    }

    // ---------- events ----------

    [Fact]
    public void BatchCommitted_ReloadsCards()
    {
        _library.Cards = [Card(1, "First")];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("First"));
        TileOf(cut, "First").Click();

        // New instances; the same key keeps the selection.
        _library.Cards = [Card(1, "First"), Card(2, "Second")];
        _library.MissingFiles = LoraFixtures.ManyMissing(2);
        _import.RaiseBatchCommitted();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("First", "Second"));
        cut.Find(".sbar-count").TextContent.Should().Be("1 selected");
        TileOf(cut, "First").ClassList.Should().Contain("sel");
        cut.Find(".lv-missing-note").TextContent.Should().StartWith("2 files");
    }

    // The importer brings the settings first, then the LoRAs. A run that ends reads the cards once more, so the grid
    // shows the last batch whatever events were missed; progress alone reads nothing.
    [Fact]
    public void ARunThatEnds_ReloadsTheCards_ButProgressAloneDoesNot()
    {
        _library.Cards = [Card(1, "First")];
        _import.Current = new ImportProgress(ImportPhase.ImportingSettings, 0, 3190, null);
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("First"));

        _import.Publish(new ImportProgress(ImportPhase.ImportingLoras, 1200, 3190, null));
        cut.WaitForAssertion(() => cut.Find(".lv-progress-phase").TextContent.Should().Be("LoRAs"));
        _library.CardReads.Should().Be(1);

        _library.Cards = [Card(1, "First"), Card(2, "From the last batch")];
        _import.Publish(new ImportProgress(ImportPhase.Completed, 3190, 3190, null));

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("First", "From the last batch"));
        _library.CardReads.Should().Be(2);
    }

    // Final re-review: the missing list asks the disk whether each file's drive is there, which takes about 20 seconds
    // for a network share that is off. The cards never wait for it; only the note does.
    [Fact]
    public void Cards_Show_BeforeTheMissingListAnswers()
    {
        _library.Cards = [Card(1, "First"), Card(2, "Second")];
        _library.MissingFiles = LoraFixtures.ManyMissing(3);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _library.MissingListGate = gate;

        var cut = RenderPage();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("First", "Second"));
        cut.FindAll(".lv-loading").Should().BeEmpty();
        cut.FindAll(".lv-missing-note").Should().BeEmpty();

        gate.SetResult();

        cut.WaitForAssertion(() => cut.Find(".lv-missing-note").TextContent.Should().StartWith("3 files no longer on disk"));
        _library.CardReads.Should().Be(1);
    }

    [Fact]
    public void AMissingListThatCannotBeRead_KeepsTheCards()
    {
        _library.Cards = [Card(1, "First")];
        _library.MissingListError = new InvalidOperationException("database is locked");

        var cut = RenderPage();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("First"));
        cut.Markup.Should().NotContain("could not be opened");
        cut.FindAll(".lv-missing-note").Should().BeEmpty();
    }

    // ---------- narrowed by the header's search box (#29) ----------

    private LoraCard[] SevenNeons(int flux) =>
    [
        .. Enumerable.Range(1, 7).Select(i => Card(i, $"Neon {i}", baseModels: [i <= flux ? "Flux.1 D" : "SDXL 1.0"])),
        Card(8, "Desert", baseModels: ["Flux.1 D"]),
        Card(9, "Forest", baseModels: ["SDXL 1.0"]),
    ];

    [Fact]
    public void TheNote_SaysWhatMatched_AndClears()
    {
        _library.Cards = SevenNeons(flux: 3);
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(9));
        cut.FindAll(".search-note").Should().BeEmpty();
        Search.Narrows.Should().Be(SearchKind.Loras);

        SearchFor(cut, "neon");

        TileNames(cut).Should().HaveCount(7);
        Note(cut).Should().Be("7 of 9 LoRAs match \"neon\" · Clear search");
        cut.Find(".lv-notes .search-note button").Click();
        TileNames(cut).Should().HaveCount(9);
        cut.FindAll(".search-note").Should().BeEmpty();
    }

    [Fact]
    public void NoMatch_SaysSo_InPlaceOfTheCards_AndEmptiesTheSelection()
    {
        _library.Cards = [Card(1, "Neon"), Card(2, "Forest")];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(2));
        TileOf(cut, "Neon").Click();

        SearchFor(cut, "xyz");

        TileNames(cut).Should().BeEmpty();
        cut.Find(".lv-nomatch .search-note").TextContent.Trim().Should().Be("None of the 2 LoRAs matches \"xyz\" · Clear search");
        cut.FindAll(".lv-notes .search-note").Should().BeEmpty();
        cut.Find(".sbar-count").TextContent.Should().Be("Nothing selected");
    }

    [Fact]
    public void TheFilterHidesMatches_TheNoteSaysHowMany_AndShowThemUnticks_NotTheSavedFilter()
    {
        SaveBaseModels("Flux.1 D");
        _library.Cards = SevenNeons(flux: 3);
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(4));
        cut.FindAll(".search-note").Should().BeEmpty("the filter alone needs no note");

        SearchFor(cut, "neon");
        TileNames(cut).Should().Equal("Neon 1", "Neon 2", "Neon 3");
        Note(cut).Should().Be("7 of 9 LoRAs match \"neon\" · 4 hidden by the base-model filter · Show them · Clear search");

        cut.Find(".search-note button.search-note-show").Click();

        TileNames(cut).Should().HaveCount(7);
        Note(cut).Should().Be("7 of 9 LoRAs match \"neon\" · Clear search");
        FilterTicked(cut, "Flux.1 D").Should().BeFalse();
        _settings.SavedBaseModels.Should().BeEmpty("nothing was written: the saved filter applies on the next visit");
    }

    [Fact]
    public void TheFilterHidesEveryMatch_TheLineStandsInPlaceOfTheCards()
    {
        SaveBaseModels("Flux.1 D");
        _library.Cards = SevenNeons(flux: 0);
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Desert"));

        SearchFor(cut, "neon");

        TileNames(cut).Should().BeEmpty();
        cut.Find(".lv-nomatch .search-note").TextContent.Trim()
            .Should().Be("7 of 9 LoRAs match \"neon\" · 7 hidden by the base-model filter · Show them · Clear search");
    }

    [Fact]
    public void AnImportSurface_CannotBeNarrowed()
    {
        var cut = RenderPage();

        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(FoundLines));

        Search.Narrows.Should().BeNull();
        _library.Cards = [Card(1, "Neon")];
        _import.RaiseBatchCommitted();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Neon"));
        Search.Narrows.Should().Be(SearchKind.Loras);
    }

    [Fact]
    public async Task ThePageThatWent_IsNarrowedNoLonger()
    {
        _library.Cards = [Card(1, "Neon")];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Neon"));

        await DisposeComponentsAsync();

        Search.Narrows.Should().BeNull();
    }

    // "Show all 7 LoRAs" on another page: the first grid is narrowed already, also while the cards are still read.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AHandedOverText_NarrowsTheFirstGrid(bool cardsAreReadLater)
    {
        _library.Cards = [Card(1, "Neon"), Card(2, "Forest")];
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (cardsAreReadLater)
            _library.Gate = gate.Task;
        Services.GetRequiredService<NavigationManager>().NavigateTo("settings");
        Search.Open("lora-viewer", "neon");

        var cut = RenderPage();
        gate.SetResult();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Neon"));
        cut.FindAll(".sgrid-tile").Should().ContainSingle();
        Note(cut).Should().Be("1 of 2 LoRAs matches \"neon\" · Clear search");
    }

    // The old page's search must not flash on the new page: the router renders it before the box hears of the navigation.
    [Fact]
    public void ASearchOfAnotherPage_NeverNarrowsThisOne()
    {
        _library.Cards = [Card(1, "Neon"), Card(2, "Forest")];
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("datasets");
        IRenderedComponent<IComponent>? cut = null;
        navigation.LocationChanged += (_, _) => cut = RenderPage();
        Search.SetText("neon");

        navigation.NavigateTo("lora-viewer");

        cut!.WaitForAssertion(() => TileNames(cut!).Should().Equal("Forest", "Neon"));
        cut!.FindAll(".search-note").Should().BeEmpty();
    }

    // ---------- a LoRA picked in the search box's list (#29) ----------

    private string KeyOf(string name) => _library.Cards.Single(c => c.Name == name).Key;

    private void PickHere(IRenderedComponent<IComponent> cut, string key) => cut.InvokeAsync(() => Search.Open("lora-viewer", pick: key));

    private static string? SelectedTile(IRenderedComponent<IComponent> cut) =>
        cut.FindAll(".sgrid-tile.sel").SingleOrDefault()?.GetAttribute("aria-label");

    private IReadOnlyList<int> ScrolledTo() =>
        [.. JSInterop.Invocations.Where(i => i.Identifier == "dnShell.scrollToTile").Select(i => (int)i.Arguments[1]!)];

    /// <summary>The page in front is the LoRA Viewer, as after a click in the sidebar.</summary>
    private IRenderedComponent<IComponent> RenderPageAtItsPath()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("lora-viewer");
        return RenderPage();
    }

    [Fact]
    public void APick_FromAnotherPage_SelectsTheCard_AndScrollsToIt()
    {
        _library.Cards = SevenNeons(flux: 3);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _library.Gate = gate.Task;
        Services.GetRequiredService<NavigationManager>().NavigateTo("settings");
        Search.Open("lora-viewer", pick: KeyOf("Neon 4"));

        var cut = RenderPage();
        ScrolledTo().Should().BeEmpty();
        gate.SetResult();

        // Desert, Forest, Neon 1 …: Neon 4 is the sixth tile.
        cut.WaitForAssertion(() => ScrolledTo().Should().Equal(5));
        SelectedTile(cut).Should().Be("Neon 4");
        TileNames(cut).Should().HaveCount(9);
        cut.FindAll(".search-note, .lv-picked-note").Should().BeEmpty();
        Search.Pick.Should().BeNull();
    }

    [Fact]
    public void APick_OnThePage_KeepsTheSearch()
    {
        _library.Cards = SevenNeons(flux: 3);
        var cut = RenderPageAtItsPath();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(9));
        SearchFor(cut, "neon");
        TileOf(cut, "Neon 1").Click();

        PickHere(cut, KeyOf("Neon 4"));

        cut.WaitForAssertion(() => SelectedTile(cut).Should().Be("Neon 4"));
        ScrolledTo().Should().Equal(3);
        TileNames(cut).Should().HaveCount(7);
        Note(cut).Should().Be("7 of 9 LoRAs match \"neon\" · Clear search");
    }

    [Fact]
    public void APick_TheFilterHides_IsShown_WithItsNote_AndTheTicksStay()
    {
        SaveBaseModels("Flux.1 D");
        _library.Cards = SevenNeons(flux: 3);
        var cut = RenderPageAtItsPath();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(4));
        SearchFor(cut, "neon");
        Note(cut).Should().Contain(" · 4 hidden by the base-model filter · ");

        PickHere(cut, KeyOf("Neon 5"));

        cut.WaitForAssertion(() => SelectedTile(cut).Should().Be("Neon 5"));
        TileNames(cut).Should().Equal("Neon 1", "Neon 2", "Neon 3", "Neon 5");
        Note(cut).Should().Contain("7 of 9 LoRAs match").And.Contain(" · 3 hidden by the base-model filter · ");
        cut.Find(".lv-picked-note").TextContent.Should().Be("\"Neon 5\" is shown although the base-model filter hides it");
        FilterTicked(cut, "Flux.1 D").Should().BeTrue();
        FilterTicked(cut, "SDXL 1.0").Should().BeFalse();
        _settings.SavedBaseModels.Should().BeEmpty();
    }

    [Theory]
    [InlineData("text")]
    [InlineData("tick")]
    [InlineData("pick")]
    public void ThePickedCard_LeavesAgain(string after)
    {
        SaveBaseModels("Flux.1 D");
        _library.Cards = [.. SevenNeons(flux: 3), Card(10, "Pony", baseModels: ["Pony"])];
        var cut = RenderPageAtItsPath();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(4));
        PickHere(cut, KeyOf("Neon 5"));
        cut.WaitForAssertion(() => TileNames(cut).Should().Contain("Neon 5"));

        switch (after)
        {
            case "text": SearchFor(cut, "neon"); break;
            case "tick": ClickFilterRow(cut, "Pony"); break;
            default: PickHere(cut, KeyOf("Neon 1")); break;
        }

        cut.WaitForAssertion(() => TileNames(cut).Should().NotContain("Neon 5"));
        cut.FindAll(".lv-picked-note").Should().BeEmpty();
    }

    [Fact]
    public void ThePickedCard_StaysThroughAReload()
    {
        SaveBaseModels("Flux.1 D");
        _library.Cards = SevenNeons(flux: 3);
        var cut = RenderPageAtItsPath();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(4));
        PickHere(cut, KeyOf("Neon 5"));
        cut.WaitForAssertion(() => SelectedTile(cut).Should().Be("Neon 5"));

        _library.Cards = [.. SevenNeons(flux: 3), Card(10, "New", baseModels: ["Flux.1 D"])];
        _import.RaiseBatchCommitted();

        cut.WaitForAssertion(() => TileNames(cut).Should().Contain("New").And.Contain("Neon 5"));
        SelectedTile(cut).Should().Be("Neon 5");
        ScrolledTo().Should().ContainSingle("a reload must not move the page under the user");
    }

    // Review focus: removed meanwhile, or hidden by a mode switch after it was listed.
    [Theory]
    [InlineData("gone", ContentMode.Nsfw)]
    [InlineData("Spicy", ContentMode.Sfw)]
    public void APick_OfACardThatIsGoneOrHidden_IsDropped(string picked, ContentMode mode)
    {
        _mode.Mode = mode;
        _library.Cards = [Card(1, "Neon"), Card(2, "Spicy", nsfw: true)];
        Services.GetRequiredService<NavigationManager>().NavigateTo("settings");
        Search.Open("lora-viewer", pick: picked == "gone" ? "gone" : KeyOf(picked));

        var cut = RenderPage();

        cut.WaitForAssertion(() => TileNames(cut).Should().Contain("Neon"));
        (SelectedTile(cut), Search.Pick).Should().Be(((string?)null, (string?)null));
        ScrolledTo().Should().BeEmpty();
        cut.FindAll(".lv-picked-note").Should().BeEmpty();
        if (mode == ContentMode.Sfw)
            cut.Markup.Should().NotContain("Spicy");
    }

    [Fact]
    public async Task SfwSwitchedOn_HidesThePickedCard_AndItsNote()
    {
        SaveBaseModels("Flux.1 D");
        _library.Cards = [Card(1, "Neon", baseModels: ["Flux.1 D"]), Card(2, "Spicy", nsfw: true, baseModels: ["SDXL 1.0"])];
        var cut = RenderPageAtItsPath();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Neon"));
        PickHere(cut, KeyOf("Spicy"));
        cut.WaitForAssertion(() => cut.FindAll(".lv-picked-note").Should().ContainSingle());

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Neon"));
        cut.Markup.Should().NotContain("Spicy");
    }

    // The owner's rule: the same unit and scope everywhere. The list, the note and the tiles count the same.
    [Theory]
    [InlineData(ContentMode.Sfw, 2)]
    [InlineData(ContentMode.Nsfw, 4)]
    public void TheListAndTheNote_CountTheSame(ContentMode mode, int expected)
    {
        _mode.Mode = mode;
        _library.Cards =
        [
            Card(1, "Neon"), Card(2, "Abby", triggerWords: ["neon moss"]), Card(3, "Neon Night", nsfw: true),
            Card(4, "Spicy", nsfw: true, triggerWords: ["neon"]), Card(5, "Forest"),
        ];
        var cut = RenderPage();
        var index = new SearchIndex([new PageSearchSource(), new LoraSearchSource(_cardList, _database)]);

        SearchFor(cut, " NEON ");

        var found = index.Find(" NEON ", mode);
        found.Groups.Single(g => g.Kind == SearchKind.Loras).Count.Should().Be(expected);
        found.HiddenCount.Should().Be(4 - expected);
        TileNames(cut).Should().HaveCount(expected);
        Note(cut).Should().StartWith($"{expected} of ");
    }

    // Review round 1: the search box's focus reads again after a failed read. The page in front recovers with it, or the
    // window says "LoRAs 2" and "could not be opened" at once, and neither "Show all" nor a pick does anything.
    [Fact]
    public void AFailedRead_ThatTheSearchRepairs_RepairsThePageToo()
    {
        _library.Cards = [Card(1, "Neon"), Card(2, "Forest")];
        _library.CardsError = new InvalidOperationException("database is locked");
        var cut = RenderPageAtItsPath();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("database is locked"));
        Search.Narrows.Should().BeNull();

        _library.CardsError = null;
        new LoraSearchSource(_cardList, _database).Prepare();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Forest", "Neon"));
        Search.Narrows.Should().Be(SearchKind.Loras);
        _library.CardReads.Should().Be(2);
    }

    // And a read that keeps failing is not asked again by the page itself.
    [Fact]
    public void AReadThatKeepsFailing_DoesNotLoop()
    {
        _library.CardsError = new InvalidOperationException("database is locked");
        var cut = RenderPageAtItsPath();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("database is locked"));

        new LoraSearchSource(_cardList, _database).Prepare();

        _library.CardReads.Should().Be(2);
        cut.Markup.Should().Contain("database is locked");
    }

    // Review round 1: the missing-files list can wait 20 s for a switched-off network drive. The cards of a batch that
    // lands meanwhile must not wait with it: the search lists them already.
    [Fact]
    public void TheMissingListThatWaits_DoesNotHoldBackTheNextCards()
    {
        _library.Cards = [Card(1, "Neon")];
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _library.MissingListGate = gate;
        var cut = RenderPageAtItsPath();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Neon"));

        _library.Cards = [Card(1, "Neon"), Card(2, "Neon Night")];
        _library.MissingFiles = LoraFixtures.ManyMissing(2);
        _import.RaiseBatchCommitted();

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Neon", "Neon Night"));
        PickHere(cut, KeyOf("Neon Night"));
        cut.WaitForAssertion(() => SelectedTile(cut).Should().Be("Neon Night"));
        _library.MissingListReads.Should().Be(1, "never two at once");

        // One more read after the one that waited: it began before the batch.
        gate.SetResult();
        cut.WaitForAssertion(() => cut.Find(".lv-missing-note").TextContent.Should().StartWith("2 files"));
        cut.WaitForAssertion(() => _library.MissingListReads.Should().Be(2));
    }

    // Review round 2: the read asked for while one waited still runs when that one fails.
    [Fact]
    public void AMissingListThatFails_DoesNotDropTheReadAskedForMeanwhile()
    {
        _library.Cards = [Card(1, "Neon")];
        _library.MissingFiles = LoraFixtures.ManyMissing(2);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _library.MissingListGate = gate;
        var cut = RenderPage();
        cut.WaitForAssertion(() => _library.MissingListReads.Should().Be(1));
        _import.RaiseBatchCommitted();

        // Only the read that waited fails.
        _library.MissingListGate = null;
        gate.SetException(new InvalidOperationException("database is locked"));

        cut.WaitForAssertion(() => cut.Find(".lv-missing-note").TextContent.Should().StartWith("2 files"));
        _library.MissingListReads.Should().Be(2);
    }

    // ---------- review round 1 of #45: the open panel follows the reloaded card ----------

    [Fact]
    public void AReload_HandsThePanelTheNewCardInstance()
    {
        var first = Card(1, "Neon");
        _library.Cards = [first, Card(2, "Forest")];
        _library.Details[first.Key] = LoraFixtures.Detail("Neon", [LoraFixtures.Version(12, "v2")]);
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(2));
        TileOf(cut, "Neon").DoubleClick();
        cut.WaitForAssertion(() => cut.FindComponent<LoraDetailPanel>().Instance.Card.Should().BeSameAs(first));

        // A reload brings the same card as a new instance, with another model row.
        var reloaded = LoraFixtures.Card(1, "Neon", modelIds: [1, 5]);
        _library.Cards = [reloaded, Card(2, "Forest")];
        _import.RaiseBatchCommitted();

        cut.WaitForAssertion(() => cut.FindComponent<LoraDetailPanel>().Instance.Card.Should().BeSameAs(reloaded));

        // A reload without it closes the panel, as before.
        _library.Cards = [Card(2, "Forest")];
        _import.RaiseBatchCommitted();
        cut.WaitForAssertion(() => cut.FindAll(".lv-detail").Should().BeEmpty());
    }

    // ---------- the shared card list (#29) ----------

    [Fact]
    public async Task ASecondVisit_ReadsNoCardsAgain()
    {
        _library.Cards = [Card(1, "First")];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("First"));
        await DisposeComponentsAsync();

        var again = RenderPage();

        again.WaitForAssertion(() => TileNames(again).Should().Equal("First"));
        _library.CardReads.Should().Be(1);
    }

    // The missing-files page removed LoRAs meanwhile: going back must not show them for a moment.
    [Fact]
    public async Task AVisit_AfterACleanup_WaitsForTheNewCards()
    {
        _library.Cards = [Card(1, "Kept"), Card(2, "Removed")];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().HaveCount(2));
        await DisposeComponentsAsync();

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _library.Gate = gate.Task;
        _library.Cards = [Card(1, "Kept")];
        _library.RaiseCardsChanged();
        var again = RenderPage();

        again.Find(".lv-loading").TextContent.Should().Be("Loading");
        again.Markup.Should().NotContain("Removed");
        gate.SetResult();
        again.WaitForAssertion(() => TileNames(again).Should().Equal("Kept"));
    }

    [Fact]
    public void BatchCommitted_DuringAReload_EndsInOneMoreReload_NeverTwoAtOnce()
    {
        _library.Cards = [Card(1, "First")];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("First"));
        _library.CardReads.Should().Be(1);

        var gate = new TaskCompletionSource();
        _library.Gate = gate.Task;
        _import.RaiseBatchCommitted();
        cut.WaitForAssertion(() => _library.CardReads.Should().Be(2));

        // Three more batches while that read is still open.
        _import.RaiseBatchCommitted();
        _import.RaiseBatchCommitted();
        _import.RaiseBatchCommitted();
        _library.CardReads.Should().Be(2);

        _library.Cards = [Card(1, "First"), Card(2, "Second")];
        _library.Gate = null;
        cut.InvokeAsync(gate.SetResult);

        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("First", "Second"));
        _library.CardReads.Should().Be(3);
        _library.MaxConcurrentCardReads.Should().Be(1);
    }

    [Fact]
    public async Task ALateEvent_AfterTheComponentWent_TouchesNothing()
    {
        _library.Cards = [Card(1, "First")];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("First"));
        // The page's own handler; the shared list keeps its two for the app's life.
        var handlers = _import.EverSubscribed.Where(h => h.Target is LoraViewerPage).ToList();
        handlers.Should().ContainSingle();
        var reads = _library.Calls;

        await DisposeComponentsAsync();

        _import.ChangedSubscribers.Should().Be(1);
        _import.BatchCommittedSubscribers.Should().Be(1);

        // A batch after the page went: the shared list reads for the next visit, the page asks for nothing.
        var missingReads = _library.MissingListReads;
        _import.RaiseBatchCommitted();
        _library.MissingListReads.Should().Be(missingReads);
        reads++;

        // An event already on its way when the page went, on the import's thread.
        var act = () => Task.Run(() => handlers.ForEach(h => h()));
        await act.Should().NotThrowAsync();
        await Task.Yield();
        _library.Calls.Should().Be(reads);
    }

    // Task 10, correction 1: a render already queued when the mode changed (its event still on the way from another
    // window) must not show the previous mode's cards.
    [Fact]
    public void ARender_BeforeTheModeEventArrives_AlreadyUsesTheNewMode()
    {
        _library.Cards = [Card(1, "Safe"), Card(2, "Spicy", nsfw: true)];
        var cut = RenderPage();
        cut.WaitForAssertion(() => TileNames(cut).Should().Equal("Safe", "Spicy"));

        // The service holds the new mode, but its Changed event has not reached the page yet.
        _mode.Mode = ContentMode.Sfw;
        cut.FindComponent<LoraViewerPage>().Render();

        TileNames(cut).Should().Equal("Safe");
        cut.Markup.Should().NotContain("Spicy");
        cut.Find("p.hidden-note").TextContent.Should().Be("1 hidden by SFW mode");
    }

    // Task 10, correction 2: a load that lands while the offer waits on the probe resets the last-run read; the offer
    // must read it again afterwards instead of staying on "Looking for your DiffusionNexus library…".
    [Fact]
    public void ALoad_WhileTheProbeIsOpen_IsFollowedByAFreshReadOfTheLastRun()
    {
        var probe = new TaskCompletionSource();
        _import.ProbeGate = probe.Task;
        var cut = RenderPage();
        cut.WaitForAssertion(() => _import.ProbeCalls.Should().Be(1));
        _import.LastRunCalls.Should().Be(1);

        // A run completes in another window meanwhile; its last batch reloads the page (still no cards).
        _import.LastRun = FakeLegacyImportService.Run("Completed");
        _import.RaiseBatchCommitted();
        cut.WaitForAssertion(() => _library.CardReads.Should().Be(2));

        _import.ProbeGate = null;
        cut.InvokeAsync(probe.SetResult);

        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(ImportedNothingLines));
        _import.LastRunCalls.Should().Be(2);
    }

    [Fact]
    public void ALastRunRead_ThatKeepsFailing_DoesNotLoop()
    {
        var probe = new TaskCompletionSource();
        _import.ProbeGate = probe.Task;
        _import.LastRunError = new InvalidOperationException("database is locked");
        var cut = RenderPage();
        cut.WaitForAssertion(() => _import.ProbeCalls.Should().Be(1));

        _import.RaiseBatchCommitted();
        cut.WaitForAssertion(() => _library.CardReads.Should().Be(2));
        _import.ProbeGate = null;
        cut.InvokeAsync(probe.SetResult);

        // One more read for the load that landed, then the probe's answer: no endless retry.
        cut.WaitForAssertion(() => SurfaceLines(cut).Should().Equal(FoundLines));
        _import.LastRunCalls.Should().Be(2);
    }
}
