using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Downloads.Civitai;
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

/// <summary>A Civitai link pasted into the one search box (#43): it is a download, not a search.</summary>
[Collection(SearchDelayCollection.Name)]
public sealed class AppSearchBoxLinkTests : BunitContext
{
    private const string Link = "https://civitai.com/models/2833924/mihaila-krea";

    private sealed class FakeLinks : ISearchSource
    {
        public SearchKind Kind => SearchKind.CivitaiLink;

        public string? HomeHref => null;

        public bool HasPictures => true;

        public SearchAnswer Find(string text, ContentMode mode) => CivitaiOffers.IsModelLinkText(text)
            ? new SearchAnswer([new SearchEntry("Mihaila Krea · LORA by kestinek", "", ItemKey: text, Model: new CivitaiModelRef(text))])
            : new SearchAnswer([]);
    }

    private sealed class FakeLoras : ISearchSource
    {
        public SearchKind Kind => SearchKind.Loras;

        public string? HomeHref => "lora-viewer";

        public bool HasPictures => false;

        public SearchAnswer Find(string text, ContentMode mode) =>
            new([.. new[] { "Cyber 1", "Cyber 2" }.Where(t => t.Contains(text, StringComparison.OrdinalIgnoreCase)).Select(t => new SearchEntry(t, "lora-viewer", ItemKey: t))]);
    }

    public AppSearchBoxLinkTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        AppSearchBox.Delay = _ => Task.CompletedTask;
        Services.AddSingleton<IContentModeService>(new FakeContentModeService());
        Services.AddSingleton(new SearchIndex([new PageSearchSource(), new FakeLinks(), new FakeLoras(), new Civitai()]));
        Services.AddScoped<PageSearch>();
        Services.AddScoped<DownloadPrompt>();
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    protected override void Dispose(bool disposing)
    {
        AppSearchBox.Delay = AppSearchBox.DefaultDelay;
        base.Dispose(disposing);
    }

    private PageSearch Search => Services.GetRequiredService<PageSearch>();

    private DownloadPrompt Prompt => Services.GetRequiredService<DownloadPrompt>();

    private IRenderedComponent<AppSearchBox> RenderOnTheLoraViewer()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("lora-viewer");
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
    public void AModelLink_DoesNotNarrowThePage()
    {
        var cut = RenderOnTheLoraViewer();
        Type(cut, "cyber");
        Search.Text.Should().Be("cyber");

        Type(cut, Link);

        Search.Text.Should().Be("cyber", "a link is not a search: the page keeps its list as it is");
        cut.FindAll(".sr-heading").Select(h => h.TextContent).Should().StartWith("Civitai link");
    }

    [Fact]
    public void Enter_OnTheLinkRow_OpensTheDialog_AndClosesTheList()
    {
        var cut = RenderOnTheLoraViewer();
        Type(cut, Link);

        // On a page with a list the link's row is marked all the same: it is what the text is for.
        cut.Find(".sr-row[aria-selected='true']").TextContent.Should().Contain("Mihaila Krea");
        cut.Find("input").KeyDown(new KeyboardEventArgs { Key = "Enter" });

        Prompt.Current.Should().Be(new DownloadAsk(Link, null, "a link"));
        cut.FindAll(".app-search-list").Should().BeEmpty();
        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("/lora-viewer", "the row does not navigate");
    }

    // ---------- Civitai in the box (#44) ----------

    private sealed class Civitai : ISearchSource
    {
        private readonly DiffusionNexus.Studio.Electron.Services.Downloads.CivitaiSearchSource _real = new();

        public SearchKind Kind => _real.Kind;

        public string? HomeHref => _real.HomeHref;

        public bool HasPictures => _real.HasPictures;

        public SearchAnswer Find(string text, ContentMode mode) => _real.Find(text, mode);
    }

    [Fact]
    public void ThatRow_OpensBrowse_WithTheText()
    {
        var cut = RenderOnTheLoraViewer();
        Type(cut, "cyber");

        var row = cut.FindAll(".sr-row").Last();
        row.TextContent.Should().Contain("Search Civitai for \"cyber\"");
        row.Click();

        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("/browse-civitai");
        Search.Text.Should().Be("cyber", "the text is handed to Browse Civitai");
    }

    [Fact]
    public void ALink_OffersTheDialog_AndBrowse()
    {
        var cut = RenderOnTheLoraViewer();
        Type(cut, Link);

        cut.FindAll(".sr-heading").Select(h => h.TextContent).Should().Equal("Civitai link", "Civitai");
        cut.FindAll(".sr-row").Last().Click();

        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("/browse-civitai");
        Search.Text.Should().Be(Link);
        Prompt.Current.Should().BeNull();
    }

    [Fact]
    public void AClick_OnTheLinkRow_OpensTheDialog()
    {
        var cut = RenderOnTheLoraViewer();
        Type(cut, Link);

        cut.FindAll(".sr-row").First().Click();

        Prompt.Current!.Link.Should().Be(Link);
    }
}
