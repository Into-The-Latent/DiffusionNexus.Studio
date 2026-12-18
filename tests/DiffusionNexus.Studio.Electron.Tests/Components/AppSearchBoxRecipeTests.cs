using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Downloads;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components;

/// <summary>
/// A Civitai picture link pasted into the one search box (#48): one row, "Open its recipe", that opens the recipe page.
/// Nothing is asked of Civitai while typing; the page asks when it opens.
/// </summary>
[Collection(SearchDelayCollection.Name)]
public sealed class AppSearchBoxRecipeTests : BunitContext
{
    private const string Picture = "https://civitai.com/images/143992601";

    private readonly FakeCivitaiOffers _offers = new();
    private readonly List<TimeSpan> _waits = [];

    private sealed class FakeLoras : ISearchSource
    {
        public SearchKind Kind => SearchKind.Loras;

        public string? HomeHref => "lora-viewer";

        public bool HasPictures => false;

        public SearchAnswer Find(string text, ContentMode mode) =>
            new([.. new[] { "Cyber 1", "Cyber 2" }.Where(t => t.Contains(text, StringComparison.OrdinalIgnoreCase)).Select(t => new SearchEntry(t, "lora-viewer", ItemKey: t))]);
    }

    public AppSearchBoxRecipeTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        AppSearchBox.Delay = _ => Task.CompletedTask;
        Services.AddSingleton<IContentModeService>(new FakeContentModeService());
        Services.AddSingleton(new SearchIndex([new PageSearchSource(), LinkSource(), new FakeLoras(), new CivitaiSearchSource()]));
        Services.AddScoped<PageSearch>();
        Services.AddScoped<DownloadPrompt>();
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    protected override void Dispose(bool disposing)
    {
        AppSearchBox.Delay = AppSearchBox.DefaultDelay;
        base.Dispose(disposing);
    }

    private CivitaiLinkSearchSource LinkSource() => new(_offers, TimeProvider.System, (wait, _) =>
    {
        lock (_waits) _waits.Add(wait);
        return Task.CompletedTask;
    });

    private PageSearch Search => Services.GetRequiredService<PageSearch>();

    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    private IRenderedComponent<AppSearchBox> RenderOnTheLoraViewer()
    {
        Navigation.NavigateTo("lora-viewer");
        var cut = Render<AppSearchBox>();
        cut.InvokeAsync(() => Search.Register(SearchKind.Loras));
        return cut;
    }

    private static void Type(IRenderedComponent<AppSearchBox> cut, string text)
    {
        cut.Find("input").Focus();
        cut.Find("input").Input(text);
    }

    [Fact]
    public void APictureLink_OffersToOpenItsRecipe()
    {
        var entry = LinkSource().Find(Picture, ContentMode.Sfw).Entries.Should().ContainSingle().Subject;
        entry.Title.Should().Be("Open its recipe");
        entry.Detail.Should().Be("Picture 143992601 on Civitai");
        entry.Href.Should().Be("recipe/143992601");
        entry.Model.Should().BeNull("it opens a page, not the download dialog");

        var cut = RenderOnTheLoraViewer();
        Type(cut, Picture);

        cut.FindAll(".sr-heading").Select(h => h.TextContent).Should().StartWith("Civitai link");
        var row = cut.Find(".sr-row[aria-selected='true']");
        row.QuerySelector(".sr-title")!.TextContent.Should().Be("Open its recipe");
        row.QuerySelector(".sr-detail")!.TextContent.Should().Be("Picture 143992601 on Civitai");
    }

    [Theory]
    [InlineData("https://civitai.red/images/143992601")]
    [InlineData("civitai.com/images/143992601")]
    [InlineData("  https://civitai.com/images/143992601/  ")]
    public void APictureLink_InOtherSpellings_OffersItToo(string text) =>
        LinkSource().Find(text, ContentMode.Nsfw).Entries.Should().ContainSingle().Which.Href.Should().Be("recipe/143992601");

    [Fact]
    public void ChoosingIt_OpensTheRecipePage()
    {
        var cut = RenderOnTheLoraViewer();
        Type(cut, "cyber");
        Type(cut, Picture);

        cut.Find("input").KeyDown(new KeyboardEventArgs { Key = "Enter" });

        Navigation.Uri.Should().EndWith("/recipe/143992601");
        cut.Find("input").GetAttribute("value").Should().BeEmpty("the link is done, as a model link's is after its dialog");
        Search.Text.Should().BeEmpty();
        cut.FindAll(".app-search-list").Should().BeEmpty();
    }

    [Fact]
    public void AClick_OnIt_OpensTheRecipePage()
    {
        var cut = RenderOnTheLoraViewer();
        Type(cut, Picture);

        cut.FindAll(".sr-row").First().Click();

        Navigation.Uri.Should().EndWith("/recipe/143992601");
        Services.GetRequiredService<DownloadPrompt>().Current.Should().BeNull();
    }

    [Fact]
    public void APictureLink_AsksCivitaiNothingWhileTyping()
    {
        var cut = RenderOnTheLoraViewer();

        foreach (var end in Enumerable.Range(10, Picture.Length - 9))
            Type(cut, Picture[..end]);

        _offers.Lookups.Should().BeEmpty();
        _offers.IdLookups.Should().BeEmpty();
        _waits.Should().BeEmpty("not even the wait before a lookup starts");
    }

    [Fact]
    public void APictureLink_GetsNoModelOrSearchRow()
    {
        var cut = RenderOnTheLoraViewer();
        Type(cut, Picture);

        cut.FindAll(".sr-heading").Select(h => h.TextContent).Should().Equal("Civitai link");
        cut.FindAll(".sr-row").Should().ContainSingle();
        new CivitaiSearchSource().Find(Picture, ContentMode.Nsfw).Entries.Should().BeEmpty();
    }

    [Fact]
    public void APictureLink_DoesNotNarrowThePage()
    {
        var cut = RenderOnTheLoraViewer();
        Type(cut, "cyber");

        Type(cut, Picture);

        Search.Text.Should().Be("cyber", "a link is not a search: the page keeps its list as it is");
    }

    [Theory]
    [InlineData("https://civitai.com/posts/24561212")]
    [InlineData("https://civitai.com/images")]
    [InlineData("https://civitai.com/images/abc")]
    [InlineData("https://example.com/images/143992601")]
    public void APostLink_GetsNoRecipeRow(string text)
    {
        LinkSource().Find(text, ContentMode.Nsfw).Entries.Should().NotContain(e => e.Href.StartsWith("recipe/"));

        var cut = RenderOnTheLoraViewer();
        Type(cut, text);

        cut.FindAll(".sr-title").Select(t => t.TextContent).Should().NotContain("Open its recipe");
    }

    [Fact]
    public void ABareNumber_IsNeverAPicture()
    {
        LinkSource().Find("143992601", ContentMode.Nsfw).Entries.Should().BeEmpty();
        CivitaiLinkSearchSource.PictureIdOf("143992601").Should().BeNull();
        CivitaiLinkSearchSource.PictureIdOf(Picture).Should().Be(143992601);
    }
}
