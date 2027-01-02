using Bunit;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Components.Viewer;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Electron.Components.Grid;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Electron.Updates;
using DiffusionNexus.Studio.Core.Content;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using IndexPage = DiffusionNexus.Studio.Electron.Components.Pages.Index;

namespace DiffusionNexus.Studio.Electron.Tests.Components;

/// <summary>The shell: one header row, the hamburger sidebar, the footer, and the start route.</summary>
[Collection(SearchDelayCollection.Name)]
public class ShellTests : BunitContext
{
    private readonly FakeShellSettings _shell = new();
    private readonly FakeContentModeService _mode = new();
    private readonly UpdaterLog _log = new();
    private TimeProvider _clock = TimeProvider.System;
    private readonly FakeCivitaiOffers _offers = new();
    private readonly ClosingBench _closing = new();

    public ShellTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IShellSettings>(_shell);
        Services.AddSingleton<IContentModeService>(_mode);
        Services.AddScoped<DockedViewerHost>();
        Services.AddSingleton<IViewerWindowHost>(new NullViewerWindowHost());
        Services.AddSingleton<IClipboard>(new NullClipboard());
        Services.AddSingleton(_log);
        Services.AddSingleton(new SearchIndex([new PageSearchSource()]));
        Services.AddScoped<PageSearch>();
        Services.AddScoped<DiffusionNexus.Studio.Electron.Services.Downloads.DownloadPrompt>();
        Services.AddScoped<DiffusionNexus.Studio.Electron.Services.Downloads.DownloadsPanelState>();
        Services.AddScoped<DiffusionNexus.Studio.Electron.Services.Console.ConsolePanelState>();
        Services.AddScoped<DiffusionNexus.Studio.Electron.Services.Installs.ProgramEnding>();
        Services.AddSingleton(_closing.Sut);
        Services.AddSingleton<StudioLog>();
        Services.AddSingleton(NoInstallations.It);
        Services.AddSingleton<DiffusionNexus.Studio.Electron.Services.Training.ITrainingWatch>(new FakeTrainingWatch());
        Services.AddSingleton<DiffusionNexus.Studio.Engine.IEngine>(new DiffusionNexus.Studio.Engine.Tests.Support.FakeEngine());
        Services.AddSingleton<DiffusionNexus.Studio.Engine.Captions.ICaptionWriter>(new FakeCaptionWriter());
        Services.AddSingleton(sp => new LogFile(sp.GetRequiredService<StudioLog>(), new LogSecrets(), @"X:\Fixture\logs", TimeProvider.System));
        Services.AddSingleton<LoraFolderChanges>();
        Services.AddScoped<DiffusionNexus.Studio.Electron.Services.WindowFocus>();

        // The download dialog's (#43).
        Services.AddSingleton<DiffusionNexus.Studio.Downloads.Civitai.ICivitaiOffers>(_offers);
        Services.AddSingleton<DiffusionNexus.Studio.Downloads.HuggingFace.IHuggingFaceOffers>(new FakeHuggingFaceOffers());
        Services.AddSingleton<DiffusionNexus.Studio.Downloads.IDownloads>(new FakeDownloads());
        Services.AddSingleton<DiffusionNexus.Studio.Downloads.Waitlist.IWaitlist>(new FakeWaitlist());
        Services.AddSingleton(_ => _clock);
        Services.AddSingleton<IStudioSettingsStore>(new FakeStudioSettingsStore
        {
            Settings = new StudioSettings(UpdateChannel.Stable, Imported: ImportedSettings.None with { LoraFolders = [new(@"X:\Fixture\Loras", true)] }),
        });
        Services.AddSingleton<IDesktopShell>(new FakeDesktopShell());
        Services.AddSingleton<DiffusionNexus.Studio.Downloads.IFreeSpace>(new NoFreeSpaceAnswer());
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private IRenderedComponent<MainLayout> RenderLayout() =>
        Render<MainLayout>(p => p.Add(l => l.Body, (RenderFragment)(_ => { })));

    // #191: on every page, and only once it is asked.
    [Fact]
    public void The_question_before_Studio_closes_is_in_the_layout()
    {
        _closing.With(ClosingBench.Row("My Comfy", DiffusionNexus.Studio.Electron.Services.Installs.ProgramState.Installing));
        var cut = RenderLayout();
        cut.FindAll(".dlg").Should().BeEmpty();

        _closing.Sut.Pressed();

        cut.WaitForAssertion(() => cut.Find(".dlg h3").TextContent.Should().Be("Close Studio?"));
        cut.WaitForAssertion(() => _closing.Door.Told.Should().Equal("shown"));
    }

    // Somebody looks at the engine while captions are written, and wants to go on where they were (#164).
    [Fact]
    public void Sidebar_Datasets_LeadsBackToTheSetThatWasOpen()
    {
        var clock = new ManualClock(DateTimeOffset.UnixEpoch);
        _clock = clock;
        var navigation = Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("datasets/My%20robot?v=2&step=captions");
        var cut = Render<Sidebar>();
        string Href() => cut.FindAll("a.mod").Single(a => a.GetAttribute("title")!.StartsWith("Datasets")).GetAttribute("href")!;
        Href().Should().Be("datasets", "from inside a dataset it leads to the list");

        navigation.NavigateTo("engine");
        Href().Should().Be("datasets/My%20robot?v=2&step=captions");
        cut.FindAll("a.mod.on").Should().ContainSingle().Which.GetAttribute("href").Should().Be("engine");

        // The second click of a double-click is no wish for the list.
        navigation.NavigateTo("datasets/My%20robot?v=2&step=captions");
        Href().Should().Be("datasets/My%20robot?v=2&step=captions");
        clock.Advance(TimeSpan.FromMilliseconds(400));
        cut.WaitForAssertion(() => Href().Should().Be("datasets"), PatientWaits.Guard);
        cut.FindAll("a.mod.on").Should().ContainSingle().Which.GetAttribute("href").Should().Be("datasets");

        navigation.NavigateTo("datasets");
        navigation.NavigateTo("settings");
        Href().Should().Be("datasets", "the list was open last");
    }

    [Fact]
    public void Sidebar_ShowsTheGroups_InOrder()
    {
        var cut = Render<Sidebar>();

        // The headings are written in capitals by the style sheet.
        cut.FindAll(".grp").Select(e => e.TextContent.Trim()).Should().Equal("Train", "Models", "Images", "Create");
        cut.Find(".grp").ClassList.Should().Contain("first");
        cut.FindAll(".mod .lbl").Select(e => e.TextContent.Trim()).Should().Equal(
            "Datasets", "Training", "LoRA Viewer", "Browse Civitai", "Gallery", "Image Comparer",
            "Recipes", "Image Editor", "Workflows", "Engine", "Installer Manager", "Updates", "Settings");
    }

    [Fact]
    public void Entries_link_to_their_pages_with_the_name_as_tooltip()
    {
        var cut = Render<Sidebar>();

        var gallery = cut.Find("a.mod[href='gallery']");
        gallery.GetAttribute("title").Should().Be("Gallery");
        cut.FindAll("a.mod").Should().HaveCount(12);
    }

    [Fact]
    public void Training_is_dimmed_and_not_a_link()
    {
        var cut = Render<Sidebar>();

        var planned = cut.Find(".mod.planned");
        planned.TextContent.Should().Contain("Training").And.Contain("planned");
        planned.TagName.Should().NotBe("A");
        cut.FindAll("a.mod").Should().NotContain(a => a.TextContent.Contains("Training"));
    }

    [Fact]
    public void Updates_badge_follows_the_updater_log()
    {
        var cut = Render<Sidebar>();
        cut.FindAll(".badge").Should().BeEmpty();

        _log.MarkAvailable("0.2.0");

        cut.WaitForAssertion(() => cut.Find("a.mod[href='updates'] .badge").TextContent.Should().Be("1"));
    }

    [Fact]
    public void Collapsed_sidebar_shows_a_dot_not_the_number()
    {
        _log.MarkAvailable("0.2.0");

        var cut = Render<Sidebar>(p => p.Add(s => s.Collapsed, true));

        cut.FindAll("a.mod[href='updates'] .badge-dot").Should().HaveCount(1);
        cut.FindAll(".badge").Should().BeEmpty();
    }

    [Fact]
    public void Community_icons_are_placeholders()
    {
        var cut = Render<Sidebar>();

        var icons = cut.FindAll(".social span");
        icons.Should().HaveCount(4);
        icons.Should().OnlyContain(i => i.GetAttribute("title") == "Community links come in a later slice");
        cut.FindAll(".social a").Should().BeEmpty();
    }

    [Fact]
    public void Burger_toggles_collapse_and_saves_it()
    {
        var cut = RenderLayout();
        cut.Find(".app").ClassList.Should().NotContain("collapsed");

        cut.Find("button.burger").Click();

        cut.Find(".app").ClassList.Should().Contain("collapsed");
        _shell.SidebarCollapsed.Should().BeTrue();
        _shell.Saves.Should().Be(1);

        cut.Find("button.burger").Click();

        cut.Find(".app").ClassList.Should().NotContain("collapsed");
        _shell.SidebarCollapsed.Should().BeFalse();
    }

    [Fact]
    public void Layout_starts_collapsed_when_saved_so()
    {
        _shell.SidebarCollapsed = true;

        var cut = RenderLayout();

        cut.Find(".app").ClassList.Should().Contain("collapsed");
        _shell.Loads.Should().Be(1);
    }

    // Review of PR #9: the layout ignored IShellSettings.Changed.
    [Fact]
    public async Task Layout_follows_a_sidebar_change_made_elsewhere()
    {
        var cut = RenderLayout();

        await cut.InvokeAsync(() => _shell.SetSidebarCollapsedAsync(true));

        cut.WaitForAssertion(() => cut.Find(".app").ClassList.Should().Contain("collapsed"));
    }

    // Review of PR #9: an unknown route left the header's middle empty.
    [Fact]
    public void Not_found_page_names_itself_in_the_header()
    {
        var cut = Render(b =>
        {
            b.OpenComponent<Microsoft.AspNetCore.Components.Sections.SectionOutlet>(0);
            b.AddAttribute(1, "SectionName", MainLayout.HeaderSection);
            b.CloseComponent();
            b.OpenComponent<DiffusionNexus.Studio.Electron.Components.Pages.NotFound>(2);
            b.CloseComponent();
        });

        cut.Find(".crumb").TextContent.Should().Be("Not found");
    }

    [Fact]
    public void Header_has_the_burger_name_and_search_box()
    {
        var cut = RenderLayout();

        cut.Find("header.bar button.burger").GetAttribute("aria-label").Should().Be("Toggle sidebar");
        cut.Find("header.bar .name").TextContent.Should().Be("DiffusionNexus Studio");
        cut.Find("header.bar input.app-search-input").GetAttribute("placeholder").Should().Be("Search Studio…");
        cut.Find("header.bar .app-search .kbd").TextContent.Should().Be("Ctrl K");
    }

    [Fact]
    public void Header_shows_the_logo_between_the_burger_and_the_name()
    {
        var cut = RenderLayout();

        cut.Find("header.bar .lead").Children.Select(e => e.ClassName).Should().Equal("burger", "app-logo", "name");

        // Decorative: the name beside it is the text, so a screen reader is given nothing to read twice.
        var logo = cut.Find("header.bar img.app-logo");
        logo.GetAttribute("src").Should().Be(AppLogo.Source);
        logo.GetAttribute("alt").Should().BeEmpty();
    }

    [Fact]
    public void Viewer_window_header_shows_the_logo_before_its_name()
    {
        var cut = Render<ViewerLayout>(p => p.Add(l => l.Body, (RenderFragment)(_ => { })));

        cut.Find("header.bar .center").Children.Select(e => e.ClassName).Should().Equal("app-logo", "name");
        cut.Find("header.bar .name").TextContent.Should().Be("DiffusionNexus Studio · Viewer");
    }

    [Fact]
    public void Logo_file_exists_under_wwwroot()
    {
        // The page icon and both headers point at this one file; a rename must not leave them broken.
        var root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "DiffusionNexus.Studio.slnx")))
            root = Path.GetDirectoryName(root);

        root.Should().NotBeNull("the test runs from inside the repository");
        File.Exists(Path.Combine(root!, "src", "DiffusionNexus.Studio.Electron", "wwwroot", AppLogo.Source))
            .Should().BeTrue();
    }

    // A key renders the box alone: not the layout, and with it not the page and its tiles.
    [Fact]
    public void Typing_RendersNeitherTheLayoutNorThePage()
    {
        var renders = 0;
        var cut = Render<MainLayout>(p => p.Add(l => l.Body, (RenderFragment)(_ => renders++)));
        var before = renders;

        cut.Find("input.app-search-input").Focus();
        cut.Find("input.app-search-input").Input("gallery");

        cut.FindAll(".app-search-list").Should().HaveCount(1);
        renders.Should().Be(before);
    }

    // #36: pages that show the disk look again when the user comes back from Explorer.
    [Fact]
    public async Task Coming_back_to_the_window_reaches_the_pages()
    {
        var returned = 0;
        Services.GetRequiredService<DiffusionNexus.Studio.Electron.Services.WindowFocus>().Returned += () => returned++;
        var cut = Render<MainLayout>();

        await cut.Instance.WindowFocused();

        returned.Should().Be(1);
    }

    [Fact]
    public void Layout_registers_the_hotkey()
    {
        RenderLayout();

        JSInterop.VerifyInvoke("dnShell.registerHotkeys");
    }

    [Fact]
    public void Every_sidebar_entry_has_a_page()
    {
        var routes = typeof(MainLayout).Assembly.GetTypes()
            .SelectMany(t => t.GetCustomAttributes(typeof(RouteAttribute), inherit: false).Cast<RouteAttribute>())
            .Select(r => r.Template)
            .ToList();

        var expected = NavItems.All.Where(i => !i.Planned).Select(i => "/" + i.Href)
            .Append("/licenses")
            .Append("/datasets/{Name}");
        routes.Should().Contain(expected);
    }

    [Fact]
    public void Training_has_no_page()
    {
        typeof(MainLayout).Assembly.GetTypes()
            .SelectMany(t => t.GetCustomAttributes(typeof(RouteAttribute), inherit: false).Cast<RouteAttribute>())
            .Should().NotContain(r => r.Template.Contains("training", StringComparison.OrdinalIgnoreCase));
    }

    // Slice 3: the one SFW / NSFW switch.
    [Fact]
    public async Task ToggleContentMode_flips_the_mode()
    {
        var cut = RenderLayout();

        await cut.InvokeAsync(() => cut.Instance.ToggleContentMode());
        _mode.Mode.Should().Be(ContentMode.Nsfw);

        await cut.InvokeAsync(() => cut.Instance.ToggleContentMode());
        _mode.Mode.Should().Be(ContentMode.Sfw);
    }

    [Fact]
    public void Layout_loads_the_content_mode()
    {
        RenderLayout();

        _mode.Loads.Should().Be(1);
    }

    [Fact]
    public void Header_has_the_content_switch_before_the_search_box()
    {
        var parts = RenderLayout().Find("header.bar").Children.ToList();

        var pill = parts.FindIndex(b => b.ClassList.Contains("mode-wrap"));
        var search = parts.FindIndex(b => b.ClassList.Contains("app-search"));
        pill.Should().BeGreaterThan(-1);
        pill.Should().BeLessThan(search);
    }

    // Slice 5: the docked viewer covers page and sidebar; only the app-wide header controls stay usable.
    private static ViewerSession ViewerOn(int count = 3)
    {
        var items = Enumerable.Range(1, count).Select(i => (IViewerItem)new Tests.Services.Viewer.ViewerSessionTests.Item($"img_{i}")).ToList();
        return new ViewerSession(items, items[0], Destinations.SendTo);
    }

    [Fact]
    public async Task Docked_viewer_covers_the_page_and_closes()
    {
        var cut = RenderLayout();
        var host = Services.GetRequiredService<DockedViewerHost>();
        var session = ViewerOn();

        await cut.InvokeAsync(() => host.Open(session));

        cut.WaitForAssertion(() => cut.Find(".viewer-overlay").GetAttribute("role").Should().Be("dialog"));
        cut.Find(".app").ClassList.Should().Contain("viewer-open");
        session.Placement.Should().Be(ViewerPlacement.Docked);

        cut.Find(".viewer-close").Click();

        cut.WaitForAssertion(() => cut.FindAll(".viewer-overlay").Should().BeEmpty());
        session.IsClosed.Should().BeTrue();
        host.Session.Should().BeNull();
        cut.Find(".app").ClassList.Should().NotContain("viewer-open");
    }

    [Fact]
    public async Task Ctrl_K_does_nothing_while_the_viewer_is_open()
    {
        // shell.js puts the focus into the box unless it is disabled.
        var cut = RenderLayout();
        cut.Find("input.app-search-input").HasAttribute("disabled").Should().BeFalse();
        await cut.InvokeAsync(() => Services.GetRequiredService<DockedViewerHost>().Open(ViewerOn()));

        cut.WaitForAssertion(() => cut.Find("input.app-search-input").HasAttribute("disabled").Should().BeTrue());
    }

    [Fact]
    public async Task Content_mode_still_toggles_while_the_viewer_is_open()
    {
        var cut = RenderLayout();
        await cut.InvokeAsync(() => Services.GetRequiredService<DockedViewerHost>().Open(ViewerOn()));

        await cut.InvokeAsync(() => cut.Instance.ToggleContentMode());

        _mode.Mode.Should().Be(ContentMode.Nsfw);
    }

    [Fact]
    public void Opening_another_session_closes_the_first()
    {
        var host = new DockedViewerHost();
        var first = ViewerOn();
        var second = ViewerOn();

        host.Open(first);
        host.Open(second);

        first.IsClosed.Should().BeTrue();
        host.Session.Should().BeSameAs(second);
    }

    [Fact]
    public void Root_redirects_to_datasets()
    {
        Render<IndexPage>();

        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("/datasets");
    }

    [Fact]
    public async Task TheToast_NamesWhatWasLeftOut()
    {
        // Review round 3 of #46 (F3): a partly refused click closes the dialog; the notice says what was left out, each once.
        var cut = RenderLayout();
        var prompt = Services.GetRequiredService<DiffusionNexus.Studio.Electron.Services.Downloads.DownloadPrompt>();
        await cut.InvokeAsync(() => prompt.Ask(FakeCivitaiOffers.ModelSample(), "Browse"));
        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().NotBeEmpty());
        var dialog = cut.FindComponent<DiffusionNexus.Studio.Electron.Components.Downloads.DownloadDialog>();

        await cut.InvokeAsync(() => dialog.Instance.OnAdded.InvokeAsync(new DiffusionNexus.Studio.Electron.Services.Downloads.DownloadsAdded(
            2, ["ZImage Turbo v2 · a is already downloaded.", "ZImage Turbo v2 · b is already downloaded.", "ZImage Turbo v2 · a is already downloaded."])));

        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty());
        cut.Find(".toast").TextContent.Should().Contain(
            "2 downloads added. ZImage Turbo v2 · a is already downloaded. ZImage Turbo v2 · b is already downloaded.");

        await cut.InvokeAsync(() => prompt.Ask(FakeCivitaiOffers.ModelSample(), "Browse"));
        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().NotBeEmpty());
        dialog = cut.FindComponent<DiffusionNexus.Studio.Electron.Components.Downloads.DownloadDialog>();
        await cut.InvokeAsync(() => dialog.Instance.OnAdded.InvokeAsync(new DiffusionNexus.Studio.Electron.Services.Downloads.DownloadsAdded(1, ["X is already downloaded."])));
        cut.WaitForAssertion(() => cut.Find(".toast").TextContent.Should().Contain("1 download added. X is already downloaded."));
    }

    [Fact]
    public async Task A_download_prompt_opens_the_one_dialog_and_adding_closes_it_with_a_notice()
    {
        const string link = "https://civitai.com/models/2833924";
        _offers.Answers[link] = new DiffusionNexus.Studio.Downloads.Civitai.OfferAnswer(FakeCivitaiOffers.Sample(), DiffusionNexus.Studio.Downloads.Civitai.OfferProblem.None, null);
        var cut = RenderLayout();
        var prompt = Services.GetRequiredService<DiffusionNexus.Studio.Electron.Services.Downloads.DownloadPrompt>();
        var search = Services.GetRequiredService<PageSearch>();

        await cut.InvokeAsync(() => prompt.Ask(link));
        cut.WaitForAssertion(() => cut.FindAll(".dl-ver").Should().NotBeEmpty());
        await cut.InvokeAsync(() => search.SetText("cyber"));
        await cut.InvokeAsync(() => cut.Find(".dlg-go").Click());

        cut.WaitForAssertion(() => cut.FindAll(".dlg").Should().BeEmpty());
        cut.Find(".toast").TextContent.Should().Contain("1 download added");
        cut.Find(".toast").ClassList.Should().Contain("shell", "it sits above a page's own notice");
        prompt.Current.Should().BeNull();
        search.Text.Should().BeEmpty("the link is done: the search box empties");

        // "Show" opens the Downloads panel beside the page.
        cut.Find(".toast .text-button").TextContent.Should().Be("Show");
        cut.Find(".toast .text-button").Click();
        cut.WaitForAssertion(() => cut.Find(".body aside.dl").Should().NotBeNull());
        cut.FindAll(".toast").Should().BeEmpty();
    }

    // ---------- the Unified Console (#99) ----------

    [Fact]
    public void The_console_is_closed_at_first_and_its_footer_button_opens_and_closes_it_above_the_footer()
    {
        var cut = RenderLayout();
        cut.FindAll(".console").Should().BeEmpty();
        cut.Find(".app").ClassList.Should().NotContain("console-open");
        cut.Find("footer button.con-cell").GetAttribute("aria-expanded").Should().Be("false");

        cut.Find("footer button.con-cell").Click();

        cut.WaitForAssertion(() => cut.FindAll(".console").Should().HaveCount(1));
        cut.Find(".app").Children.Select(e => e.TagName.ToLowerInvariant() + "." + e.ClassName).Should().ContainInOrder("div.body", "section.console", "footer.footer");
        cut.Find(".app").ClassList.Should().Contain("console-open", "what is fixed to the lower edge ends above the drawer");
        cut.Find("footer button.con-cell").GetAttribute("aria-expanded").Should().Be("true");

        cut.Find("footer button.con-cell").Click();

        cut.WaitForAssertion(() => cut.FindAll(".console").Should().BeEmpty());
        cut.Find(".app").ClassList.Should().NotContain("console-open");
    }

    [Fact]
    public async Task The_docked_viewer_leaves_the_open_console_usable()
    {
        var cut = RenderLayout();
        cut.Find("footer button.con-cell").Click();
        await cut.InvokeAsync(() => Services.GetRequiredService<DockedViewerHost>().Open(ViewerOn()));

        cut.WaitForAssertion(() => cut.FindAll(".viewer-overlay").Should().HaveCount(1));
        cut.FindAll(".console").Should().HaveCount(1);
        cut.Find(".app").ClassList.Should().Contain("viewer-open").And.Contain("console-open");
    }

    // The levels are the drawer's business: the page and its tiles are not drawn for them, nor for a line.
    [Fact]
    public void Lines_and_levels_draw_neither_the_layout_nor_the_page()
    {
        var renders = 0;
        var cut = Render<MainLayout>(p => p.Add(l => l.Body, (RenderFragment)(_ => renders++)));
        cut.Find("footer button.con-cell").Click();
        cut.WaitForAssertion(() => cut.FindAll(".console").Should().HaveCount(1));
        var before = renders;

        cut.Find(".con-levels button").Click();
        Services.GetRequiredService<StudioLog>().Add(DateTimeOffset.UtcNow, LineLevel.Error, "A", "a new line");

        cut.WaitForAssertion(() => cut.Find(".con-msg").TextContent.Should().Be("a new line"));
        renders.Should().Be(before);
    }

    [Fact]
    public void The_undocked_viewers_window_has_no_console()
    {
        var cut = Render<ViewerLayout>(p => p.Add(l => l.Body, (RenderFragment)(_ => { })));

        cut.FindAll(".con-cell, .console").Should().BeEmpty();
    }

    private sealed class NoFreeSpaceAnswer : DiffusionNexus.Studio.Downloads.IFreeSpace
    {
        public long? FreeBytes(string folder) => null;
    }

    [Fact]
    public void Footer_shows_the_status_and_version()
    {
        var cut = Render<ShellFooter>();

        cut.Find(".footer > :first-child").TextContent.Trim().Should().Be("Engine: not installed");
        cut.Markup.Should().Contain("v" + AppVersion.Display);
    }
}
