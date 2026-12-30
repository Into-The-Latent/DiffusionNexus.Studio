using Bunit;
using DiffusionNexus.Studio.Electron.Components.Mockups;
using DiffusionNexus.Studio.Electron.Mockups;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Viewer;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Mockups;

/// <summary>Every mockup page says so, and the placeholders say what they will hold.</summary>
public class MockPagesTests : BunitContext
{
    // NSFW for the tests written before slice 3, where nothing is hidden; the SFW tests set it.
    private readonly FakeContentModeService _mode = new() { Mode = ContentMode.Nsfw };

    public MockPagesTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IContentModeService>(_mode);
        Services.AddScoped<PageSearch>();
        Services.AddScoped<DiffusionNexus.Studio.Electron.Services.Viewer.DockedViewerHost>();
        Services.AddSingleton(new DiffusionNexus.Studio.Electron.Services.Viewer.ViewerSessions());
        Services.AddSingleton<DiffusionNexus.Studio.Electron.Services.Viewer.IViewerWindowHost>(new DiffusionNexus.Studio.Electron.Services.Viewer.NullViewerWindowHost());

        // Slice 6: the Settings page carries the real "Data from DiffusionNexus" section.
        Services.AddSingleton<DiffusionNexus.Studio.Data.Legacy.ILegacyImportService>(new FakeLegacyImportService());
        Services.AddSingleton<DiffusionNexus.Studio.Data.Store.IStudioDatabase>(new FakeStudioDatabase());
        Services.AddSingleton<DiffusionNexus.Studio.Core.Settings.IStudioSettingsStore>(new FakeStudioSettingsStore());
        Services.AddSingleton<IDesktopShell>(new FakeDesktopShell());

        // #36: and the real "Datasets" section.
        Services.AddSingleton<DiffusionNexus.Studio.Core.Datasets.DatasetReader>();
        Services.AddSingleton<DiffusionNexus.Studio.Electron.Services.Datasets.IDatasetList, DiffusionNexus.Studio.Electron.Services.Datasets.DatasetList>();

        // #42: the folders and the keys.
        Services.AddSingleton(new DiffusionNexus.Studio.Core.Settings.LoraFolderChanges());
        Services.AddSingleton<DiffusionNexus.Studio.Core.Settings.IApiKeys>(
            new DiffusionNexus.Studio.Core.Settings.ApiKeys(new FakeStudioSettingsStore(), new Settings.SettingsSectionContext.ReversingProtector(), new DiffusionNexus.Studio.Core.Logging.LogSecrets()));
        Services.AddSingleton<DiffusionNexus.Studio.Electron.Services.Accounts.IApiKeyCheck>(new Settings.SettingsSectionContext.FakeApiKeyCheck());
        Services.AddScoped<WindowFocus>();
        Services.AddSingleton<IFolderReachability>(new FolderReachability());
        Services.AddSingleton(new DiffusionNexus.Studio.Core.Settings.ModelFolderChanges());
        Services.AddSingleton(new DiffusionNexus.Studio.Core.Settings.GalleryFolderChanges());
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private const string MockNamespace = "DiffusionNexus.Studio.Electron.Components.Mockups";

    private static IEnumerable<Type> RoutableTypes() =>
        typeof(MockupBanner).Assembly.GetTypes().Where(t => t.GetCustomAttributes(typeof(RouteAttribute), false).Length > 0);

    // By reflection, not a hand-written list (review round 2 of PR #9): a new mock page that forgets
    // the marker fails here.
    private static IEnumerable<Type> MockPageTypes() => RoutableTypes().Where(t => t.Namespace == MockNamespace);

    public static TheoryData<Type> MockPages()
    {
        var data = new TheoryData<Type>();
        foreach (var t in MockPageTypes()) data.Add(t);
        return data;
    }

    [Fact]
    public void The_known_mock_pages_are_all_found()
    {
        MockPageTypes().Should().Contain(
        [
            typeof(ImageEditorPage), typeof(WorkflowsPage), typeof(SettingsPage),
        ]);
    }

    private IRenderedComponent<IComponent> RenderPage(Type page) =>
        Render(b =>
        {
            b.OpenComponent(0, page);
            b.CloseComponent();
        });

    [Theory]
    [MemberData(nameof(MockPages))]
    public void Every_mock_page_shows_the_marker(Type page)
    {
        RenderPage(page).Find(".mockup-banner").TextContent.Should().Be("Mockup: sample data");
    }

    [Theory]
    [MemberData(nameof(MockPages))]
    public void Every_mock_page_lives_in_the_mockups_namespace(Type page)
    {
        page.Namespace.Should().Be("DiffusionNexus.Studio.Electron.Components.Mockups");
    }

    [Fact]
    public void Placeholder_says_it_comes_later()
    {
        var cut = RenderPage(typeof(WorkflowsPage));

        cut.Find("h1").TextContent.Should().Be("Workflows");
        cut.Markup.Should().Contain("Comes in a later slice.");
    }

    // Slice 6, #74, #113 and #25: the LoRA Viewer, the Gallery, the Image Comparer and the Installer Manager are real modules now; their routes must not be served by a mock page.
    [Fact]
    public void No_mock_page_serves_a_real_modules_route()
    {
        MockPageTypes()
            .SelectMany(t => t.GetCustomAttributes(typeof(RouteAttribute), false).Cast<RouteAttribute>())
            .Select(r => r.Template)
            .Should().NotContain(["/lora-viewer", "/gallery", "/image-comparer", "/installer-manager"]);
    }

    [Fact]
    public void Image_editor_names_the_image_from_the_query()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("image-editor?from=Anime%20Girl%2Fimg_001.png");

        var cut = Render<ImageEditorPage>();

        cut.Markup.Should().Contain("Would open Anime Girl/img_001.png");
    }

    [Fact]
    public void Image_editor_without_an_image_names_none()
    {
        var cut = Render<ImageEditorPage>();

        cut.Markup.Should().NotContain("Would open");
    }

    [Fact]
    public void Settings_links_to_the_licences()
    {
        Render<SettingsPage>().Find("a[href='licenses']").TextContent.Should().Be("Third-party licences");
    }

    // #42 and #73: the folders and the keys sit between the datasets and the import, and the placeholder no longer promises them.
    [Fact]
    public void Settings_shows_the_folders_and_the_keys()
    {
        var cut = Render<SettingsPage>();

        cut.WaitForAssertion(() => cut.FindAll(".li-heading").Select(h => h.TextContent).Should().Equal(
            "Datasets", "LoRA folders", "Model folders", "Gallery folders", "Accounts", "Downloads", "Data from DiffusionNexus"));
        cut.Markup.Should().Contain("The look of the app.").And.NotContain("the Civitai key");
        cut.Find("a[href='licenses']").TextContent.Should().Be("Third-party licences");
    }

    [Fact]
    public async Task Mock_note_hides_after_its_duration()
    {
        var notes = new MockNotes { Duration = TimeSpan.FromMilliseconds(50) };
        var cut = Render<MockNote>(p => p.Add(n => n.Notes, notes));

        // In one go on the renderer's thread, where the note also goes away: a slow PC could look after its 50 ms.
        await cut.InvokeAsync(() =>
        {
            notes.Show("do a thing");
            cut.Find(".mock-note").TextContent.Should().Be("Mockup: this would do a thing");
        });

        cut.WaitForAssertion(() => cut.FindAll(".mock-note").Should().BeEmpty(), PatientWaits.Guard);
    }

    [Fact]
    public async Task A_newer_note_replaces_the_older_one_and_keeps_its_own_time()
    {
        var notes = new MockNotes { Duration = TimeSpan.FromMilliseconds(300) };
        notes.Show("first");
        await Task.Delay(200);
        var gone = new TaskCompletionSource<TimeSpan>(TaskCreationOptions.RunContinuationsAsynchronously);
        var shown = System.Diagnostics.Stopwatch.StartNew();

        // Only the second note's going counts: the first one's may still come between these lines on a slow PC (#128).
        string? last = null;
        notes.Changed += () =>
        {
            if (notes.Text is { } text) last = text;
            else if (last == "Mockup: this would second") gone.TrySetResult(shown.Elapsed);
        };
        notes.Show("second");

        // The first note's timer runs out about 100 ms after the second note came. A slow PC only makes this longer.
        (await gone.Task.WaitAsync(PatientWaits.Guard)).Should().BeGreaterThan(TimeSpan.FromMilliseconds(250));
    }

    // Slice 3: the dataset list follows the content mode and says what it hid.
    [Fact]
    public void Image_editor_hides_an_nsfw_image_in_sfw_mode()
    {
        _mode.Mode = ContentMode.Sfw;
        Services.GetRequiredService<NavigationManager>().NavigateTo("image-editor?from=Studio%20Portraits%2Fimg_001.png&nsfw=1");

        var cut = Render<ImageEditorPage>();

        cut.Markup.Should().NotContain("Studio Portraits");
        cut.Find(".from").TextContent.Should().Be("The image to open is hidden by SFW mode.");
    }

    [Fact]
    public async Task Image_editor_follows_a_switch()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("image-editor?from=Studio%20Portraits%2Fimg_001.png&nsfw=1");
        var cut = Render<ImageEditorPage>();
        cut.Find(".from").TextContent.Should().Be("Would open Studio Portraits/img_001.png");

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => cut.Markup.Should().NotContain("Studio Portraits"));
    }
}
