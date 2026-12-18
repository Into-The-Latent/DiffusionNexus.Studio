using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Legacy;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Downloads.Civitai;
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
/// The read-only detail panel of the LoRA Viewer: opened by a double-click on a card, beside the grid, closed by ✕ or
/// Esc; its versions, files, trigger words, tags, description and picture strip, and the image viewer the strip opens.
/// Fakes only; every wait is held by the test.
/// </summary>
public class LoraDetailPanelTests : BunitContext
{
    private readonly FakeLoraLibrary _library = new();
    private readonly FakeLegacyImportService _import = new();
    private readonly FakeContentModeService _mode = new() { Mode = ContentMode.Nsfw };
    private readonly FakeClipboard _clipboard = new();
    private readonly FakeCivitaiOffers _offers = new();

    private readonly LoraCard _neon = Card(1, "Neon", triggerWords: ["neon"]);
    private readonly LoraCard _forest = Card(2, "Forest");

    public LoraDetailPanelTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;

        Services.AddSingleton<ILoraLibrary>(_library);
        Services.AddSingleton(new DiffusionNexus.Studio.Electron.Services.Downloads.NewLoraMarks(new FakeDownloads()));
        var database = new FakeStudioDatabase();
        Services.AddSingleton<ILoraCardList>(new LoraCardList(_library, _import, database, new DiffusionNexus.Studio.Core.Settings.LoraFolderChanges(), read => read()));
        Services.AddSingleton<ILegacyImportService>(_import);
        Services.AddSingleton<IStudioDatabase>(database);
        Services.AddSingleton<IContentModeService>(_mode);
        Services.AddSingleton<IClipboard>(_clipboard);
        Services.AddSingleton<IDesktopShell>(new FakeDesktopShell());
        Services.AddSingleton<IStudioSettingsStore>(new FakeStudioSettingsStore());
        Services.AddScoped<PageSearch>();
        Services.AddScoped<DockedViewerHost>();
        Services.AddSingleton(new ViewerSessions());
        Services.AddSingleton<IViewerWindowHost>(new NullViewerWindowHost());

        // The block "On Civitai" (#45): the fixture cards have no Civitai page, so it asks nothing.
        Services.AddSingleton<DiffusionNexus.Studio.Downloads.Civitai.ICivitaiOffers>(_offers);
        Services.AddSingleton<DiffusionNexus.Studio.Downloads.IDownloads>(new FakeDownloads());
        Services.AddSingleton<DiffusionNexus.Studio.Downloads.Waitlist.IWaitlist>(new FakeWaitlist());
        Services.AddSingleton(TimeProvider.System);
        Services.AddScoped<DiffusionNexus.Studio.Electron.Services.Downloads.DownloadPrompt>();
        Services.AddScoped<DiffusionNexus.Studio.Electron.Services.Downloads.DownloadsPanelState>();

        // The page as the circuit renders it (after the services: this resolves the renderer).
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));

        _library.Cards = [_neon, _forest];
        _library.Details[_neon.Key] = NeonDetail();
        _library.Details[_forest.Key] = Detail("Forest", [Version(30, "Forest v1", triggerWords: ["moss"])], creator: null);
    }

    // ---------- helpers ----------

    private const string FocusIdentifier = "Blazor._internal.domWrapper.focus";

    /// <summary>The element reference ID the last FocusAsync call went to.</summary>
    private string? LastFocused() =>
        JSInterop.Invocations[FocusIdentifier].LastOrDefault().Arguments is [ElementReference target, ..] ? target.Id : null;

    /// <summary>An element's reference ID; bunit writes it only in the render that created the element.</summary>
    private static string? RefOf(AngleSharp.Dom.IElement element) => element.GetAttribute("blazor:elementReference");

    private static LoraDetail NeonDetail() => Detail(
        "Neon Alley",
        [
            Version(12, "v2.0", installed: true,
                files: [new LoraFileDetail("neon_v2.safetensors", 228_480_000, @"X:\Fixture\Loras\neon_v2.safetensors", "a1b2c3d4e5")],
                triggerWords: ["neon", "glowing eyes"],
                description: "Bright city lights.\nWorks best at 0.8.",
                pictures:
                [
                    Picture(101, prompt: "a neon street", negative: "blurry", model: "SDXL 1.0", seed: 42, width: 832, height: 1216, ratio: 0.68),
                    Picture(102, nsfw: true, prompt: "a spicy street"),
                    Picture(103, prompt: "a rainy alley"),
                ]),
            Version(11, "v1.5", installed: true,
                files: [new LoraFileDetail("neon_v15.safetensors", null, null, null)],
                pictures: [Picture(111)]),
            Version(10, "v1.0", installed: false, triggerWords: []),
        ],
        creator: "Fixture Artist",
        type: "LoCon",
        baseModels: ["Flux.1 D", "SDXL 1.0"],
        tags: ["city", "neon"]);

    private IRenderedComponent<IComponent> RenderPage() =>
        Render(b =>
        {
            b.OpenComponent<SectionOutlet>(0);
            b.AddAttribute(1, nameof(SectionOutlet.SectionName), MainLayout.HeaderSection);
            b.CloseComponent();
            b.OpenComponent<LoraViewerPage>(2);
            b.CloseComponent();
        });

    private DockedViewerHost Docked => Services.GetRequiredService<DockedViewerHost>();

    // The cards' grid, not the picture strip's.
    private static IReadOnlyList<string> CardNames(IRenderedComponent<IComponent> cut) =>
        [.. cut.FindAll(".lv-main > .sgrid > .sgrid-tile").Select(t => t.GetAttribute("aria-label")!)];

    private static AngleSharp.Dom.IElement CardTile(IRenderedComponent<IComponent> cut, string name) =>
        cut.FindAll(".lv-main > .sgrid > .sgrid-tile").Single(t => t.GetAttribute("aria-label") == name);

    private static AngleSharp.Dom.IElement Panel(IRenderedComponent<IComponent> cut) => cut.Find("aside.lv-detail");

    private static IReadOnlyList<AngleSharp.Dom.IElement> PictureTiles(IRenderedComponent<IComponent> cut) =>
        cut.FindAll(".lv-detail .sgrid-tile");

    private static IReadOnlyList<string> PictureSources(IRenderedComponent<IComponent> cut) =>
        [.. cut.FindAll(".lv-detail .sgrid-tile img").Select(i => i.GetAttribute("src")!)];

    private IRenderedComponent<IComponent> OpenNeon()
    {
        var cut = RenderPage();
        cut.WaitForAssertion(() => CardNames(cut).Should().Equal("Forest", "Neon"));
        CardTile(cut, "Neon").DoubleClick();
        cut.WaitForAssertion(() => cut.Find(".lv-detail-name").TextContent.Should().Be("Neon Alley"));
        return cut;
    }

    private TaskCompletionSource Hold(LoraCard card)
    {
        var gate = new TaskCompletionSource();
        _library.DetailGates[card.Key] = gate;
        return gate;
    }

    // ---------- opening, switching, closing ----------

    [Fact]
    public void DoubleClick_OpensPanel_ForThatCard()
    {
        var gate = Hold(_neon);
        var cut = RenderPage();
        cut.WaitForAssertion(() => CardNames(cut).Should().Equal("Forest", "Neon"));
        cut.FindAll(".lv-detail").Should().BeEmpty();
        cut.Find(".lv-main").ClassList.Should().NotContain("with-detail");

        CardTile(cut, "Neon").DoubleClick();

        // While it loads: the card's name and the waiting line every library page uses ("Loading" and the dots).
        cut.Find(".lv-detail-name").TextContent.Should().Be("Neon");
        cut.Find(".lv-detail-status").TextContent.Should().Be("Loading");
        cut.Find(".lv-detail-status").ClassList.Should().Contain("lv-waiting");
        cut.Find(".lv-detail-status").GetAttribute("aria-label").Should().Be("Loading…");
        _library.DetailReads.Should().Equal(_neon.Key);

        cut.InvokeAsync(gate.SetResult);

        cut.WaitForAssertion(() => cut.Find(".lv-detail-name").TextContent.Should().Be("Neon Alley"));
        cut.FindAll(".lv-detail-status").Should().BeEmpty();
        cut.Find(".lv-detail-meta").TextContent.Should().Be("by Fixture Artist · LoCon");
        cut.FindAll(".lv-detail-base .lv-detail-chip").Select(c => c.TextContent).Should().Equal("Flux.1 D", "SDXL 1.0");
        cut.FindAll(".lv-tags .lv-detail-chip").Select(c => c.TextContent).Should().Equal("city", "neon");

        // A region beside the grid, never a dialog; the grid narrows and stays usable.
        var panel = Panel(cut);
        panel.GetAttribute("aria-label").Should().Be("Details of Neon Alley");
        cut.FindAll("[role=dialog], [aria-modal]").Should().BeEmpty();
        cut.Find(".lv-main").ClassList.Should().Contain("with-detail");
        CardTile(cut, "Forest").Click();
        cut.Find(".sbar-count").TextContent.Should().Be("1 selected");
        cut.FindAll("aside.lv-detail").Should().ContainSingle();
    }

    [Fact]
    public void Creator_IsLeftOut_WhenThereIsNone()
    {
        var cut = RenderPage();
        cut.WaitForAssertion(() => CardNames(cut).Should().HaveCount(2));

        CardTile(cut, "Forest").DoubleClick();

        cut.WaitForAssertion(() => cut.Find(".lv-detail-meta").TextContent.Should().Be("LORA"));
    }

    [Fact]
    public void DoubleClickOther_SwitchesPanel()
    {
        var cut = OpenNeon();

        CardTile(cut, "Forest").DoubleClick();

        cut.WaitForAssertion(() => cut.Find(".lv-detail-name").TextContent.Should().Be("Forest"));
        Panel(cut).GetAttribute("aria-label").Should().Be("Details of Forest");
        cut.Find(".lv-trigger-words").TextContent.Should().Contain("moss");
        cut.Markup.Should().NotContain("glowing eyes");
        _library.DetailReads.Should().Equal(_neon.Key, _forest.Key);
    }

    [Fact]
    public async Task TheLastOpenedCard_Wins_WhicheverLoadFinishesFirst()
    {
        var neon = Hold(_neon);
        var forest = Hold(_forest);
        var cut = RenderPage();
        cut.WaitForAssertion(() => CardNames(cut).Should().HaveCount(2));

        CardTile(cut, "Neon").DoubleClick();
        CardTile(cut, "Forest").DoubleClick();

        // The first load is given up on.
        _library.DetailTokens[_neon.Key].IsCancellationRequested.Should().BeTrue();
        _library.DetailTokens[_forest.Key].IsCancellationRequested.Should().BeFalse();

        // The given-up load finishes first: it changes nothing.
        await cut.InvokeAsync(neon.SetResult);
        cut.Find(".lv-detail-name").TextContent.Should().Be("Forest");
        cut.Find(".lv-detail-status").TextContent.Should().Be("Loading");

        await cut.InvokeAsync(forest.SetResult);
        cut.WaitForAssertion(() => cut.Find(".lv-trigger-words").TextContent.Should().Contain("moss"));
        cut.Find(".lv-detail-name").TextContent.Should().Be("Forest");
    }

    [Fact]
    public async Task TheLastOpenedCard_Wins_AlsoWhenTheGivenUpLoadFinishesLast()
    {
        var neon = Hold(_neon);
        var cut = RenderPage();
        cut.WaitForAssertion(() => CardNames(cut).Should().HaveCount(2));

        CardTile(cut, "Neon").DoubleClick();
        CardTile(cut, "Forest").DoubleClick();
        cut.WaitForAssertion(() => cut.Find(".lv-trigger-words").TextContent.Should().Contain("moss"));

        await cut.InvokeAsync(neon.SetResult);

        cut.Find(".lv-detail-name").TextContent.Should().Be("Forest");
        cut.Markup.Should().NotContain("Neon Alley");
    }

    [Fact]
    public void Close_ByButtonAndEsc()
    {
        var cut = OpenNeon();

        cut.Find("button.lv-detail-close").GetAttribute("aria-label").Should().Be("Close details");
        cut.Find("button.lv-detail-close").Click();
        cut.FindAll(".lv-detail").Should().BeEmpty();
        cut.Find(".lv-main").ClassList.Should().NotContain("with-detail");

        CardTile(cut, "Neon").DoubleClick();
        cut.WaitForAssertion(() => cut.Find(".lv-detail-name").TextContent.Should().Be("Neon Alley"));

        // Other keys do nothing; Esc with the focus in the panel closes it.
        Panel(cut).KeyDown(new KeyboardEventArgs { Key = "a" });
        cut.FindAll(".lv-detail").Should().ContainSingle();
        Panel(cut).KeyDown(new KeyboardEventArgs { Key = "Escape" });
        cut.FindAll(".lv-detail").Should().BeEmpty();
    }

    [Fact]
    public void Esc_InTheCardGrid_ClearsTheSelection_AndLeavesThePanelOpen()
    {
        var cut = OpenNeon();

        // Opening moved the focus into the panel (final review E9); a click on a tile brings it to the grid, where
        // this Esc is pressed.
        var inPanel = LastFocused();
        CardTile(cut, "Forest").Click();
        LastFocused().Should().NotBeNull().And.NotBe(inPanel);
        cut.Find(".sbar-count").TextContent.Should().Be("1 selected");

        cut.Find(".lv-main > .sgrid").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        cut.Find(".sbar-count").TextContent.Should().Be("Nothing selected");
        cut.FindAll(".lv-detail").Should().ContainSingle();
    }

    // Final review E9: Esc closes what just opened, and closing leaves the keyboard in the cards' grid.
    [Fact]
    public async Task Opening_FocusesThePanel_AndClosing_GivesTheFocusBackToTheGrid()
    {
        var gate = Hold(_neon);
        var cut = RenderPage();
        cut.WaitForAssertion(() => CardNames(cut).Should().HaveCount(2));
        CardTile(cut, "Forest").Click();
        var grid = LastFocused();
        grid.Should().NotBeNull();

        CardTile(cut, "Neon").DoubleClick();

        var panel = RefOf(Panel(cut));
        panel.Should().NotBeNullOrEmpty();
        LastFocused().Should().Be(panel);
        Panel(cut).GetAttribute("tabindex").Should().Be("-1");

        // The detail arriving is not a new card: no focus call.
        var focusCalls = JSInterop.Invocations[FocusIdentifier].Count;
        await cut.InvokeAsync(gate.SetResult);
        cut.WaitForAssertion(() => cut.Find(".lv-detail-name").TextContent.Should().Be("Neon Alley"));
        JSInterop.Invocations[FocusIdentifier].Should().HaveCount(focusCalls);

        cut.Find("button.lv-detail-close").Click();
        LastFocused().Should().Be(grid);
        JSInterop.Invocations[FocusIdentifier].Should().HaveCount(focusCalls + 1);

        // Esc too.
        CardTile(cut, "Forest").DoubleClick();
        cut.WaitForAssertion(() => cut.Find(".lv-detail-name").TextContent.Should().Be("Forest"));
        LastFocused().Should().NotBe(grid);
        Panel(cut).KeyDown(new KeyboardEventArgs { Key = "Escape" });
        cut.FindAll(".lv-detail").Should().BeEmpty();
        LastFocused().Should().Be(grid);
    }

    // Final review E7: the strip is a grid of its own; Esc there clears its selection only.
    [Fact]
    public void Esc_InThePictureStrip_ClearsItsSelection_AndLeavesThePanelOpen()
    {
        var cut = OpenNeon();
        PictureTiles(cut)[0].Click();
        cut.FindAll(".lv-detail .sgrid-tile.sel").Should().ContainSingle();

        cut.Find(".lv-detail .sgrid").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        cut.FindAll(".lv-detail .sgrid-tile.sel").Should().BeEmpty();
        cut.FindAll(".lv-detail").Should().ContainSingle();

        // Esc on the panel's own controls still closes it.
        cut.Find("select.lv-version").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        cut.FindAll(".lv-detail").Should().BeEmpty();
    }

    [Fact]
    public void Esc_WhileTheViewerIsOpen_BelongsToTheViewer()
    {
        var cut = OpenNeon();
        PictureTiles(cut)[0].DoubleClick();
        var session = Docked.Session!;

        // Focus left in the panel under the docked viewer: Esc must not also close the panel.
        Panel(cut).KeyDown(new KeyboardEventArgs { Key = "Escape" });
        cut.FindAll(".lv-detail").Should().ContainSingle();
        session.IsClosed.Should().BeFalse();

        // The viewer's own Esc closes the viewer only.
        cut.InvokeAsync(session.Close);
        cut.WaitForAssertion(() => Docked.Session.Should().BeNull());
        cut.FindAll(".lv-detail").Should().ContainSingle();

        Panel(cut).KeyDown(new KeyboardEventArgs { Key = "Escape" });
        cut.FindAll(".lv-detail").Should().BeEmpty();
    }

    [Fact]
    public async Task Panel_Closes_WhenSfwHidesItsCard()
    {
        var spicy = Card(3, "Spicy", nsfw: true);
        _library.Cards = [_neon, spicy];
        _library.Details[spicy.Key] = Detail("Spicy", [Version(40, "v1", triggerWords: ["hot"])]);
        var cut = RenderPage();
        cut.WaitForAssertion(() => CardNames(cut).Should().Equal("Neon", "Spicy"));
        CardTile(cut, "Spicy").DoubleClick();
        cut.WaitForAssertion(() => cut.Find(".lv-trigger-words").TextContent.Should().Contain("hot"));

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => cut.FindAll(".lv-detail").Should().BeEmpty());
        cut.Markup.Should().NotContain("Spicy");
        cut.Markup.Should().NotContain("hot");

        // Back in NSFW it does not come back by itself.
        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));
        cut.WaitForAssertion(() => CardNames(cut).Should().Equal("Neon", "Spicy"));
        cut.FindAll(".lv-detail").Should().BeEmpty();
    }

    // Final review E1: Blazor keeps a removed tile's handlers callable until the browser acknowledges the render that
    // removed it, so a double-click that races an SFW switch still reaches OnOpen with a card SFW now hides.
    [Fact]
    public async Task AStaleOpen_ForACardSfwHides_OpensNothing()
    {
        var spicy = Card(3, "Spicy", nsfw: true);
        _library.Cards = [_neon, spicy];
        _library.Details[spicy.Key] = Detail("Spicy", [Version(40, "v1", triggerWords: ["hot"])]);
        _mode.Mode = ContentMode.Sfw;
        var cut = RenderPage();
        cut.WaitForAssertion(() => CardNames(cut).Should().Equal("Neon"));
        var grid = cut.FindComponent<SelectableGrid<LoraCard>>();

        await cut.InvokeAsync(() => grid.Instance.OnOpen.InvokeAsync(spicy));

        cut.FindAll(".lv-detail").Should().BeEmpty();
        cut.Markup.Should().NotContain("Spicy");
        _library.DetailReads.Should().BeEmpty();
    }

    [Fact]
    public void AnOpenPanel_WhoseCardSfwHides_IsGone_InARenderBeforeTheModeEventArrives()
    {
        var spicy = Card(3, "Spicy", nsfw: true);
        _library.Cards = [_neon, spicy];
        _library.Details[spicy.Key] = Detail("Spicy", [Version(40, "v1", triggerWords: ["hot"])]);
        var cut = RenderPage();
        cut.WaitForAssertion(() => CardNames(cut).Should().Equal("Neon", "Spicy"));
        CardTile(cut, "Spicy").DoubleClick();
        cut.WaitForAssertion(() => cut.Find(".lv-trigger-words").TextContent.Should().Contain("hot"));

        // The service holds the new mode; its event has not reached the page yet.
        _mode.Mode = ContentMode.Sfw;
        cut.FindComponent<LoraViewerPage>().Render();

        cut.FindAll(".lv-detail").Should().BeEmpty();
        cut.Markup.Should().NotContain("hot");
    }

    [Fact]
    public void Panel_StaysOpen_WhenOnlyTheSearchOrTheBaseModelFilterHidesItsCard()
    {
        _library.Cards = [Card(1, "Neon", baseModels: ["SDXL 1.0"]), Card(2, "Forest", baseModels: ["Flux.1 D"])];
        var cut = OpenNeon();

        cut.InvokeAsync(() => Services.GetRequiredService<PageSearch>().SetText("Forest"));
        cut.WaitForAssertion(() => CardNames(cut).Should().Equal("Forest"));
        cut.Find(".lv-detail-name").TextContent.Should().Be("Neon Alley");

        cut.InvokeAsync(() => Services.GetRequiredService<PageSearch>().SetText(""));
        cut.WaitForAssertion(() => CardNames(cut).Should().HaveCount(2));
        ClickFilterRow(cut, "Flux.1 D");
        CardNames(cut).Should().Equal("Forest");
        cut.Find(".lv-detail-name").TextContent.Should().Be("Neon Alley");
        _library.DetailReads.Should().ContainSingle();
    }

    [Fact]
    public void AReload_KeepsThePanel_ForAnEqualCard_ReadingAgainOnlyQuietly_AndClosesItWhenTheCardIsGone()
    {
        var cut = OpenNeon();
        cut.Find("select.lv-version").Change("11");
        cut.WaitForAssertion(() => cut.Find(".lv-file-name").TextContent.Should().Be("neon_v15.safetensors"));

        // New instances, the same keys: the panel keeps its state; it reads its detail again quietly with the new instance
        // (review round 1 of #45: its model rows may have changed), never with the waiting line.
        _library.Cards = [Card(1, "Neon", triggerWords: ["neon"]), Card(2, "Forest")];
        _import.RaiseBatchCommitted();
        cut.WaitForAssertion(() => _library.CardReads.Should().Be(2));
        cut.WaitForAssertion(() => _library.DetailReads.Should().HaveCount(2));
        cut.Find(".lv-file-name").TextContent.Should().Be("neon_v15.safetensors");
        cut.FindAll(".lv-detail-status").Should().BeEmpty();

        // A reload that no longer returns the card closes the panel.
        _library.Cards = [Card(2, "Forest")];
        _import.RaiseBatchCommitted();
        cut.WaitForAssertion(() => CardNames(cut).Should().Equal("Forest"));
        cut.FindAll(".lv-detail").Should().BeEmpty();
    }

    [Fact]
    public void ALoadThatFails_SaysWhyInThePanel()
    {
        _library.DetailErrors[_neon.Key] = new InvalidOperationException("database is locked");
        var cut = RenderPage();
        cut.WaitForAssertion(() => CardNames(cut).Should().HaveCount(2));

        CardTile(cut, "Neon").DoubleClick();

        cut.WaitForAssertion(() => cut.Find(".lv-detail-status").TextContent.Should().Be("The details could not be loaded: database is locked"));
        cut.Find(".lv-detail-name").TextContent.Should().Be("Neon");

        // The circuit lives on: the grid still works, and another card opens.
        CardTile(cut, "Forest").DoubleClick();
        cut.WaitForAssertion(() => cut.Find(".lv-detail-name").TextContent.Should().Be("Forest"));
    }

    [Fact]
    public void ACardNoLongerInTheLibrary_SaysSo()
    {
        _library.Details.Remove(_neon.Key);
        var cut = RenderPage();
        cut.WaitForAssertion(() => CardNames(cut).Should().HaveCount(2));

        CardTile(cut, "Neon").DoubleClick();

        cut.WaitForAssertion(() => cut.Find(".lv-detail-status").TextContent.Should().Be("This LoRA is no longer in the library."));
    }

    // ---------- what the panel shows ----------

    [Fact]
    public void VersionSelector_InstalledFirst_Marked()
    {
        var cut = OpenNeon();

        var options = cut.FindAll("select.lv-version option");
        options.Select(o => o.TextContent).Should().Equal("v2.0 · installed", "v1.5 · installed", "v1.0");
        options.Select(o => o.GetAttribute("value")).Should().Equal("12", "11", "10");
        cut.Find("select.lv-version").GetAttribute("value").Should().Be("12");
        cut.Find("select.lv-version").GetAttribute("aria-label").Should().Be("Version");
        cut.Find(".lv-file-name").TextContent.Should().Be("neon_v2.safetensors");

        cut.Find("select.lv-version").Change("10");

        cut.Find("select.lv-version").GetAttribute("value").Should().Be("10");
        cut.FindAll(".lv-file").Should().BeEmpty();
        cut.Find(".lv-files-empty").TextContent.Should().Be("No files.");
        PictureTiles(cut).Should().BeEmpty();
    }

    [Fact]
    public void Files_ShowSizePathAndHashPrefix()
    {
        var cut = OpenNeon();

        var file = cut.Find(".lv-file");
        file.QuerySelector(".lv-file-name")!.TextContent.Should().Be("neon_v2.safetensors");
        file.QuerySelector(".lv-file-size")!.TextContent.Should().Be("217.9 MB");
        file.QuerySelector(".lv-file-path")!.TextContent.Should().Be(@"X:\Fixture\Loras\neon_v2.safetensors");
        file.QuerySelector(".lv-file-hash")!.TextContent.Should().Be("SHA-256 a1b2c3d4e5…");

        // Unknown size, no local path, no hash.
        cut.Find("select.lv-version").Change("11");
        file = cut.Find(".lv-file");
        file.QuerySelector(".lv-file-size")!.TextContent.Should().Be("–");
        file.QuerySelector(".lv-file-path").Should().BeNull();
        file.QuerySelector(".lv-file-hash").Should().BeNull();
    }

    [Fact]
    public void Description_RendersAsText()
    {
        _library.Details[_neon.Key] = Detail("Neon Alley",
            [Version(12, "v2.0", description: "First line\n<script>alert(1)</script>\n<b>bold</b> &amp; more")]);
        var cut = OpenNeon();

        var description = cut.Find(".lv-description");
        description.TextContent.Should().Be("First line\n<script>alert(1)</script>\n<b>bold</b> &amp; more");
        description.Children.Should().BeEmpty();
        cut.FindAll(".lv-detail script, .lv-detail b").Should().BeEmpty();
        cut.Markup.Should().Contain("&lt;script&gt;alert(1)&lt;/script&gt;");
    }

    [Fact]
    public void Description_Empty_SaysSo()
    {
        _library.Details[_neon.Key] = Detail("Neon Alley", [Version(12, "v2.0", description: "  ")]);
        var cut = OpenNeon();

        cut.Find(".lv-description-empty").TextContent.Should().Be("No description.");
        cut.FindAll(".lv-description").Should().BeEmpty();
    }

    [Fact]
    public void CopyTriggerWords_InPanel()
    {
        var cut = OpenNeon();
        cut.FindAll(".lv-trigger-words .lv-detail-chip").Select(c => c.TextContent).Should().Equal("neon", "glowing eyes");

        cut.Find("button.lv-copy-words").Click();

        _clipboard.Copied.Should().Equal("neon, glowing eyes");

        // A version without trigger words: the button stays, disabled.
        cut.Find("select.lv-version").Change("10");
        cut.Find("button.lv-copy-words").HasAttribute("disabled").Should().BeTrue();
        cut.Find(".lv-trigger-words").TextContent.Should().Contain("None");
        cut.Find("button.lv-copy-words").Click();
        _clipboard.Copied.Should().ContainSingle();
    }

    [Fact]
    public void Panel_IsReadOnly()
    {
        var cut = OpenNeon();

        // The only form control is the version selector; no text box, no checkbox of its own, no edit button.
        cut.FindAll(".lv-detail input, .lv-detail textarea, .lv-detail [contenteditable]").Should().BeEmpty();
        cut.FindAll(".lv-detail select").Should().ContainSingle();
        cut.FindAll(".lv-detail button").Select(b => b.ClassName).Should().BeEquivalentTo(["lv-detail-close", "lv-copy-words"]);
    }

    // ---------- the picture strip ----------

    [Fact]
    public async Task Pictures_SfwHidesNsfw_WithCount()
    {
        _mode.Mode = ContentMode.Sfw;
        var cut = OpenNeon();

        PictureSources(cut).Should().Equal("library/images/101?size=thumb&v=fx", "library/images/103?size=thumb&v=fx");
        cut.Find(".lv-strip p.hidden-note").TextContent.Should().Be("1 hidden by SFW mode");
        cut.Markup.Should().NotContain("library/images/102");

        var img = cut.Find(".lv-detail .sgrid-tile img");
        img.GetAttribute("loading").Should().Be("lazy");
        img.GetAttribute("onerror").Should().Be("this.parentElement.classList.add('no-pic')");
        cut.Find(".lv-detail .sgrid-tile .lv-nopic").TextContent.Should().Be("No preview");

        // NSFW: all three; a picture selected there leaves the selection when SFW comes back.
        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Nsfw));
        cut.WaitForAssertion(() => PictureSources(cut).Should().HaveCount(3));
        cut.FindAll(".lv-strip p.hidden-note").Should().BeEmpty();
        PictureTiles(cut)[1].Click();
        PictureTiles(cut)[1].ClassList.Should().Contain("sel");

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));
        cut.WaitForAssertion(() => PictureSources(cut).Should().HaveCount(2));
        cut.FindAll(".lv-detail .sgrid-tile.sel").Should().BeEmpty();
    }

    [Fact]
    public void Pictures_HaveTheirOwnSelection()
    {
        var cut = OpenNeon();
        CardTile(cut, "Forest").Click();

        PictureTiles(cut)[0].Click();

        PictureTiles(cut)[0].ClassList.Should().Contain("sel");
        CardTile(cut, "Forest").ClassList.Should().Contain("sel");
        cut.Find(".sbar-count").TextContent.Should().Be("1 selected");
    }

    [Fact]
    public void VideoPicture_ShowsItsPosterWithAVideoMark()
    {
        _library.Details[_neon.Key] = Detail("Neon Alley",
            [Version(12, "v2.0", pictures: [Picture(201), Picture(202, video: true)])]);
        var cut = OpenNeon();

        var tiles = PictureTiles(cut);
        tiles[0].QuerySelector(".lv-video-mark").Should().BeNull();
        tiles[1].QuerySelector(".lv-video-mark")!.TextContent.Should().Be("video");
        tiles[1].QuerySelector("img")!.GetAttribute("src").Should().Be("library/images/202?size=thumb&v=fx");
        cut.FindAll(".lv-detail video").Should().BeEmpty();
    }

    [Fact]
    public void PictureDoubleClick_OpensViewer()
    {
        _mode.Mode = ContentMode.Sfw;
        var cut = OpenNeon();

        PictureTiles(cut)[1].DoubleClick();

        var session = Docked.Session!;
        session.Items.Select(i => i.Key).Should().Equal("101", "103");
        var current = session.Current.Should().BeOfType<LoraPicture>().Subject;
        current.Key.Should().Be("103");
        current.Picture.Should().Be(new ViewerPicture("library/images/103?size=full&v=fx", null));
        current.Should().NotBeAssignableTo<IRateableItem>();
        current.Should().NotBeAssignableTo<IFavoriteItem>();
        current.Should().NotBeAssignableTo<ICaptionedItem>();
        session.Destinations.Should().BeEmpty();
        PictureTiles(cut)[1].ClassList.Should().Contain("sel");

        // The generation panel's data.
        var first = (LoraPicture)session.Items[0];
        first.Info.Should().BeEquivalentTo(new GenerationInfo("a neon street", "blurry", "SDXL 1.0", [], 42, 832, 1216));
        first.AspectRatio.Should().Be(0.68);
    }

    [Fact]
    public async Task Sfw_WhileTheViewerShowsAnNsfwPicture_TheViewerFollowsTheList()
    {
        var cut = OpenNeon();
        PictureTiles(cut)[1].DoubleClick();
        Docked.Session!.Current!.Key.Should().Be("102");

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() =>
        {
            var session = Docked.Session!;
            session.Items.Select(i => i.Key).Should().Equal("101", "103");
            session.Current!.Key.Should().Be("103");
            session.HiddenNote.Should().EndWith("is hidden by SFW mode");
        });
    }

    [Fact]
    public void SwitchingTheVersion_OrClosingThePanel_ClosesTheViewer()
    {
        var cut = OpenNeon();
        PictureTiles(cut)[0].DoubleClick();
        var first = Docked.Session!;

        cut.Find("select.lv-version").Change("11");

        cut.WaitForAssertion(() => first.IsClosed.Should().BeTrue());
        Docked.Session.Should().BeNull();
        PictureSources(cut).Should().Equal("library/images/111?size=thumb&v=fx");

        PictureTiles(cut)[0].DoubleClick();
        var second = Docked.Session!;
        second.Items.Select(i => i.Key).Should().Equal("111");

        cut.Find("button.lv-detail-close").Click();

        cut.WaitForAssertion(() => second.IsClosed.Should().BeTrue());
        Docked.Session.Should().BeNull();
    }

    // Final review E14: this test switched the card before it left, which already closed the viewer. Now the page goes
    // with the viewer still open; the late load is its own test below.
    [Fact]
    public async Task LeavingThePage_ClosesTheViewer()
    {
        var cut = OpenNeon();
        PictureTiles(cut)[0].DoubleClick();
        var session = Docked.Session!;
        session.IsClosed.Should().BeFalse();

        await DisposeComponentsAsync();

        session.IsClosed.Should().BeTrue();
        Docked.Session.Should().BeNull();
    }

    [Fact]
    public async Task LeavingThePage_ALateLoadTouchesNothing()
    {
        var cut = OpenNeon();
        var gate = Hold(_forest);
        CardTile(cut, "Forest").DoubleClick();

        await DisposeComponentsAsync();

        _library.DetailTokens[_forest.Key].IsCancellationRequested.Should().BeTrue();
        var act = () => cut.InvokeAsync(gate.SetResult);
        await act.Should().NotThrowAsync();
    }

    // Final review E14: open A, close it with ✕ while it loads, then A's load finishes: no panel comes back.
    [Fact]
    public async Task ClosingWhileItLoads_ALateLoadTouchesNothing()
    {
        var gate = Hold(_neon);
        var cut = RenderPage();
        cut.WaitForAssertion(() => CardNames(cut).Should().HaveCount(2));
        CardTile(cut, "Neon").DoubleClick();
        cut.Find(".lv-detail-status").TextContent.Should().Be("Loading");

        cut.Find("button.lv-detail-close").Click();
        cut.FindAll(".lv-detail").Should().BeEmpty();
        _library.DetailTokens[_neon.Key].IsCancellationRequested.Should().BeTrue();

        await cut.InvokeAsync(gate.SetResult);

        cut.FindAll(".lv-detail").Should().BeEmpty();
        cut.Markup.Should().NotContain("Neon Alley");
        cut.Find(".lv-main").ClassList.Should().NotContain("with-detail");
    }

    // ---------- #45: the block "On Civitai", and the library changing under an open panel ----------

    [Fact]
    public void TheLibraryChanged_ReadsAgain_KeepsTheSelectedVersion_AndTheFocus()
    {
        var cut = OpenNeon();
        cut.Find("select.lv-version").Change("11");
        cut.WaitForAssertion(() => cut.Find(".lv-file-name").TextContent.Should().Be("neon_v15.safetensors"));
        var strip = cut.FindComponent<LoraPictureStrip>().Instance;
        var focusCalls = JSInterop.Invocations[FocusIdentifier].Count;

        // A download put v1.0 into the library: the detail now says so.
        _library.Details[_neon.Key] = NeonDetail() with
        {
            Versions = [.. NeonDetail().Versions.Select(v => v.Id == 10 ? v with { IsInstalled = true } : v)],
        };
        _library.RaiseCardsChanged();

        cut.WaitForAssertion(() => cut.FindAll("select.lv-version option").Select(o => o.TextContent)
            .Should().Equal("v2.0 · installed", "v1.5 · installed", "v1.0 · installed"));
        _library.DetailReads.Should().Equal(_neon.Key, _neon.Key);
        cut.Find("select.lv-version").GetAttribute("value").Should().Be("11", "the version the user was looking at stays");
        cut.Find(".lv-file-name").TextContent.Should().Be("neon_v15.safetensors");
        cut.FindComponent<LoraPictureStrip>().Instance.Should().BeSameAs(strip, "the strip is not rebuilt");
        JSInterop.Invocations[FocusIdentifier].Should().HaveCount(focusCalls, "the focus does not jump");
        cut.FindAll(".lv-detail-status").Should().BeEmpty();
    }

    [Fact]
    public void TheLibraryChanged_ANewVersionBeforeTheSelectedOne_KeepsTheSelectionAndTheStrip()
    {
        // Review Focus 2 with an inserted version. The options' @key is what keeps the browser's selection; bunit's markup
        // cannot show a DOM selection, so this pins the value, the files and the strip, and the running app pinned the rest.
        var cut = OpenNeon();
        cut.Find("select.lv-version").GetAttribute("value").Should().Be("12");
        var strip = cut.FindComponent<LoraPictureStrip>().Instance;
        var focusCalls = JSInterop.Invocations[FocusIdentifier].Count;

        _library.Details[_neon.Key] = NeonDetail() with
        {
            Versions = [Version(13, "v3.0", installed: true, files: [new LoraFileDetail("neon_v3.safetensors", 1, null, null)]), .. NeonDetail().Versions],
        };
        _library.RaiseCardsChanged();

        cut.WaitForAssertion(() => cut.FindAll("select.lv-version option").Select(o => o.TextContent)
            .Should().Equal("v3.0 · installed", "v2.0 · installed", "v1.5 · installed", "v1.0"));
        cut.Find("select.lv-version").GetAttribute("value").Should().Be("12");
        cut.Find(".lv-file-name").TextContent.Should().Be("neon_v2.safetensors");
        cut.FindComponent<LoraPictureStrip>().Instance.Should().BeSameAs(strip);
        JSInterop.Invocations[FocusIdentifier].Should().HaveCount(focusCalls);
    }

    [Fact]
    public void ANewInstanceOfTheSameCard_ReadsAgainQuietly_WithItsModelIds()
    {
        // Review round 1: a download made a second model row for the same card (an old app's duplicate rows of one page).
        var cut = OpenNeon();
        cut.Find("select.lv-version").Change("11");
        var focusCalls = JSInterop.Invocations[FocusIdentifier].Count;
        _library.Details[_neon.Key] = NeonDetail() with
        {
            Versions = [.. NeonDetail().Versions.Select(v => v.Id == 10 ? v with { IsInstalled = true } : v)],
        };

        _library.Cards = [Card(1, "Neon", triggerWords: ["neon"], modelIds: [1, 5]), _forest];
        _import.RaiseBatchCommitted();

        cut.WaitForAssertion(() => _library.DetailModelIds.Should().HaveCount(2));
        _library.DetailModelIds[^1].Should().Equal(1, 5);
        cut.WaitForAssertion(() => cut.FindAll("select.lv-version option").Select(o => o.TextContent)
            .Should().Equal("v2.0 · installed", "v1.5 · installed", "v1.0 · installed"));
        cut.Find("select.lv-version").GetAttribute("value").Should().Be("11");
        cut.Find(".lv-file-name").TextContent.Should().Be("neon_v15.safetensors");
        cut.FindAll(".lv-detail-status").Should().BeEmpty();
        JSInterop.Invocations[FocusIdentifier].Should().HaveCount(focusCalls, "the focus does not move");
    }

    [Theory]
    [InlineData(OfferProblem.Failed, "Civitai could not be reached.")]
    [InlineData(OfferProblem.TryLater, "Civitai asks to wait a moment.")]
    public void CivitaiFailing_LeavesTheLocalPartWhole(OfferProblem problem, string sentence)
    {
        // Review Focus 4: the block says its sentence; name, versions, pictures, trigger words and files are all there.
        _library.Cards = [Card(1, "Neon", triggerWords: ["neon"], pageId: 77), _forest];
        _offers.ById[77] = new OfferAnswer(null, problem, sentence);

        var cut = OpenNeon();

        cut.WaitForAssertion(() => cut.Find(".lv-civitai").TextContent.Should().Contain(sentence).And.Contain("Try again"));
        _offers.IdLookups.Should().Equal(77);
        cut.Find(".lv-detail-name").TextContent.Should().Be("Neon Alley");
        cut.Find(".lv-detail-meta").TextContent.Should().Be("by Fixture Artist · LoCon");
        cut.FindAll("select.lv-version option").Select(o => o.TextContent).Should().Equal("v2.0 · installed", "v1.5 · installed", "v1.0");
        cut.Find("select.lv-version").GetAttribute("value").Should().Be("12");
        PictureSources(cut).Should().HaveCount(3);
        cut.FindAll(".lv-trigger-words .lv-detail-chip").Select(c => c.TextContent).Should().Equal("neon", "glowing eyes");
        cut.Find(".lv-file-name").TextContent.Should().Be("neon_v2.safetensors");
        cut.Find(".lv-file-path").TextContent.Should().Be(@"X:\Fixture\Loras\neon_v2.safetensors");
        cut.FindAll(".lv-detail-status").Should().BeEmpty();
        cut.FindAll(".lv-update").Should().BeEmpty();
    }

    [Fact]
    public void AQuietReadThatFails_KeepsWhatIsShown()
    {
        var cut = OpenNeon();
        cut.Find("select.lv-version").Change("11");

        _library.DetailErrors[_neon.Key] = new InvalidOperationException("database is locked");
        _library.RaiseCardsChanged();

        cut.WaitForAssertion(() => _library.DetailReads.Should().HaveCount(2));
        cut.Find(".lv-detail-name").TextContent.Should().Be("Neon Alley");
        cut.Find("select.lv-version").GetAttribute("value").Should().Be("11");
        cut.FindAll(".lv-detail-status").Should().BeEmpty();
        cut.Markup.Should().NotContain("database is locked");

        // Nor does one that finds no detail: the card list decides whether the card is gone.
        _library.DetailErrors.Remove(_neon.Key);
        _library.Details.Remove(_neon.Key);
        _library.RaiseCardsChanged();
        cut.WaitForAssertion(() => _library.DetailReads.Should().HaveCount(3));
        cut.Find(".lv-file-name").TextContent.Should().Be("neon_v15.safetensors");
        cut.FindAll(".lv-detail-status").Should().BeEmpty();
    }

    [Fact]
    public void TheBlock_IsNotShown_WhenTheLoraIsGone()
    {
        // Shown with the detail, under the base-model chips and above the version select.
        var cut = OpenNeon();
        var children = cut.Find(".lv-detail-body").Children.ToList();
        int IndexOf(string selector) => children.FindIndex(c => c.Matches(selector) || c.QuerySelector(selector) is not null);
        IndexOf(".lv-civitai").Should().Be(IndexOf(".lv-detail-base") + 1);
        IndexOf("select.lv-version").Should().Be(IndexOf(".lv-civitai") + 1);
        cut.Find(".lv-civitai").TextContent.Should().Contain("This LoRA is not on Civitai.");

        // Not while the local detail loads, not for a failed load, not for a LoRA no longer in the library.
        var gate = Hold(_forest);
        CardTile(cut, "Forest").DoubleClick();
        cut.Find(".lv-detail-status").TextContent.Should().Be("Loading");
        cut.FindAll(".lv-civitai").Should().BeEmpty();
        cut.InvokeAsync(gate.SetResult);

        _library.DetailGates.Clear();
        _library.Details.Remove(_neon.Key);
        CardTile(cut, "Neon").DoubleClick();
        cut.WaitForAssertion(() => cut.Find(".lv-detail-status").TextContent.Should().Be("This LoRA is no longer in the library."));
        cut.FindAll(".lv-civitai").Should().BeEmpty();

        _library.DetailErrors[_forest.Key] = new InvalidOperationException("database is locked");
        CardTile(cut, "Forest").DoubleClick();
        cut.WaitForAssertion(() => cut.Find(".lv-detail-status").TextContent.Should().StartWith("The details could not be loaded"));
        cut.FindAll(".lv-civitai").Should().BeEmpty();
        _offers.IdLookups.Should().BeEmpty("no fixture card has a Civitai page");
    }

    // ---------- LoraPicture ----------

    [Fact]
    public void LoraPicture_IsEqualByItsId()
    {
        var a = new LoraPicture(Picture(7, prompt: "x"), "v1, preview 1");
        var b = new LoraPicture(Picture(7, prompt: "y"), "v1, preview 1");
        var c = new LoraPicture(Picture(8), "v1, preview 2");

        a.Should().Be(b);
        a.GetHashCode().Should().Be(b.GetHashCode());
        a.Should().NotBe(c);
        c.Info.Prompt.Should().Be("");
        c.Info.Loras.Should().BeEmpty();
        c.Title.Should().Be("v1, preview 2");
    }
}
