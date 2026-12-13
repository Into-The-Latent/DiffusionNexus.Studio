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
        Services.AddSingleton(new MockDatasetStore());
        Services.AddSingleton(new MockGalleryStore());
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
            typeof(GalleryPage), typeof(ImageComparerPage), typeof(ImageEditorPage),
            typeof(WorkflowsPage), typeof(InstallerManagerPage), typeof(SettingsPage), typeof(DatasetList), typeof(DatasetPage),
        ]);
    }

    private IRenderedComponent<IComponent> RenderPage(Type page) =>
        Render(b =>
        {
            b.OpenComponent(0, page);
            if (page == typeof(DatasetPage)) b.AddAttribute(1, nameof(DatasetPage.Id), "anime-girl");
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
        var cut = RenderPage(typeof(ImageComparerPage));

        cut.Find("h1").TextContent.Should().Be("Image Comparer");
        cut.Markup.Should().Contain("Comes in a later slice.");
    }

    // Slice 6: the LoRA Viewer is a real module now; its route must not be served by a mock page.
    [Fact]
    public void No_mock_page_serves_the_lora_viewer()
    {
        MockPageTypes()
            .SelectMany(t => t.GetCustomAttributes(typeof(RouteAttribute), false).Cast<RouteAttribute>())
            .Select(r => r.Template)
            .Should().NotContain("/lora-viewer");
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

    [Fact]
    public void Dataset_list_links_each_dataset()
    {
        var cut = Render<DatasetList>();

        var cards = cut.FindAll("a.dataset-card");
        cards.Should().HaveCount(4);
        cut.Find("a.dataset-card[href='datasets/anime-girl']").TextContent.Should()
            .Contain("Anime Girl").And.Contain("3 versions").And.Contain("48 images");
    }

    [Fact]
    public void New_dataset_card_shows_the_note()
    {
        var cut = Render<DatasetList>();

        cut.Find(".new-dataset").Click();

        cut.WaitForAssertion(() => cut.Find(".mock-note").TextContent.Should().Be("Mockup: this would create a new dataset"));
    }

    [Fact]
    public void Mock_datasets_are_searchable()
    {
        var index = new SearchIndex([new PageSearchSource(), new MockDatasetSearchSource(new MockDatasetStore())]);

        // With the cover the Datasets page shows: the first image of the newest version the mode shows.
        var store = new MockDatasetStore();
        var cover = new ViewerPicture(null, store.Find("anime-girl")!.Versions.Single(v => v.Number == 3).Images[0].Hue);
        foreach (var mode in new[] { ContentMode.Sfw, ContentMode.Nsfw })
        {
            var anime = index.Find("anime", mode).Groups.Should().ContainSingle().Subject;
            (anime.Kind, anime.HomeHref, anime.HasPictures, anime.Count).Should().Be((SearchKind.Datasets, "datasets", true, 1));
            anime.Shown.Should().Equal(new SearchEntry("Anime Girl", "datasets/anime-girl", Picture: cover));
        }

        var portraits = index.Find("portraits", ContentMode.Sfw);
        portraits.Groups.Should().BeEmpty();
        portraits.HiddenCount.Should().Be(1);
        index.Find("portraits", ContentMode.Nsfw).Groups.Single().Shown.Should().ContainSingle(e => e.Title == "Studio Portraits");
    }

    // ---------- #29: the header's search box narrows the Datasets page ----------

    private static IReadOnlyList<string> DatasetNames(IRenderedComponent<DatasetList> cut) =>
        [.. cut.FindAll("a.dataset-card .dc-name").Select(n => n.TextContent)];

    [Fact]
    public void Datasets_AreNarrowedByTheSearchBox_WithTheNote()
    {
        var search = Services.GetRequiredService<PageSearch>();
        var cut = Render<DatasetList>();
        search.Narrows.Should().Be(SearchKind.Datasets);
        cut.FindAll(".search-note").Should().BeEmpty();

        cut.InvokeAsync(() => search.SetText("CYBER"));

        DatasetNames(cut).Should().Equal("Cyberpunk City");
        cut.Find(".search-note").TextContent.Should().Be("1 of 4 datasets matches \"CYBER\" · Clear search");
        cut.FindAll(".new-dataset").Should().BeEmpty("it is no search result");

        cut.Find(".search-note button").Click();
        DatasetNames(cut).Should().HaveCount(4);
        cut.FindAll(".new-dataset").Should().ContainSingle();
    }

    [Fact]
    public void Datasets_NoMatch_SaysSo()
    {
        var cut = Render<DatasetList>();

        cut.InvokeAsync(() => Services.GetRequiredService<PageSearch>().SetText("xyz"));

        DatasetNames(cut).Should().BeEmpty();
        cut.Find(".search-note").TextContent.Should().Be("None of the 4 datasets matches \"xyz\" · Clear search");
    }

    [Theory]
    [InlineData(ContentMode.Sfw, 1, 1)]
    [InlineData(ContentMode.Nsfw, 2, 0)]
    public void Datasets_TheListAndTheNote_CountTheSame(ContentMode mode, int expected, int hidden)
    {
        _mode.Mode = mode;
        var cut = Render<DatasetList>();

        // "ts": Product Shots and Studio Portraits.
        cut.InvokeAsync(() => Services.GetRequiredService<PageSearch>().SetText("ts"));

        var found = new SearchIndex([new MockDatasetSearchSource(new MockDatasetStore())]).Find("ts", mode);
        found.Groups.Single().Count.Should().Be(expected);
        found.HiddenCount.Should().Be(hidden);
        DatasetNames(cut).Should().HaveCount(expected);
        cut.Find(".search-note").TextContent.Should().StartWith($"{expected} of ");
    }

    [Fact]
    public void Mock_note_hides_after_its_duration()
    {
        var notes = new MockNotes { Duration = TimeSpan.FromMilliseconds(50) };
        var cut = Render<MockNote>(p => p.Add(n => n.Notes, notes));

        cut.InvokeAsync(() => notes.Show("do a thing"));
        cut.WaitForAssertion(() => cut.Find(".mock-note").TextContent.Should().Be("Mockup: this would do a thing"));

        cut.WaitForAssertion(() => cut.FindAll(".mock-note").Should().BeEmpty(), TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task A_newer_note_replaces_the_older_one_and_keeps_its_own_time()
    {
        var notes = new MockNotes { Duration = TimeSpan.FromMilliseconds(300) };

        notes.Show("first");
        await Task.Delay(200);
        notes.Show("second");
        await Task.Delay(150);

        // The first note's timer has run out, but it must not hide the second.
        notes.Text.Should().Be("Mockup: this would second");
    }

    // Slice 3: the dataset list follows the content mode and says what it hid.
    [Fact]
    public void Sfw_hides_the_nsfw_only_dataset_and_says_so()
    {
        _mode.Mode = ContentMode.Sfw;

        var cut = Render<DatasetList>();

        cut.FindAll("a.dataset-card[href='datasets/studio-portraits']").Should().BeEmpty();
        cut.FindAll("a.dataset-card").Should().HaveCount(3);
        cut.Find("p.hidden-note").TextContent.Should().Be("1 dataset hidden by SFW mode");
    }

    [Fact]
    public void Sfw_card_says_how_many_versions_it_hides()
    {
        _mode.Mode = ContentMode.Sfw;

        var card = Render<DatasetList>().Find("a.dataset-card[href='datasets/anime-girl'] .dc-meta");

        card.TextContent.Should().Be("2 versions · 48 images · 1 hidden");
    }

    [Fact]
    public void Nsfw_shows_every_dataset()
    {
        var cut = Render<DatasetList>();

        cut.FindAll("a.dataset-card").Should().HaveCount(4);
        cut.FindAll(".hidden-note").Should().BeEmpty();
        cut.Find("a.dataset-card[href='datasets/anime-girl'] .dc-meta").TextContent.Should().Be("3 versions · 48 images");
    }

    [Fact]
    public async Task The_list_follows_a_switch()
    {
        var cut = Render<DatasetList>();

        await cut.InvokeAsync(() => _mode.SetModeAsync(ContentMode.Sfw));

        cut.WaitForAssertion(() => cut.FindAll("a.dataset-card").Should().HaveCount(3));
    }

    // Review round 2 of #10: the editor hand-off follows the mode like every other page.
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
