using Bunit;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Electron.Components.Layout;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Downloads;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Components;

/// <summary>"Search your gallery for …" in the one search box (#76): it opens the Gallery with the text.</summary>
[Collection(SearchDelayCollection.Name)]
public sealed class AppSearchBoxGalleryTests : BunitContext
{
    public AppSearchBoxGalleryTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        AppSearchBox.Delay = _ => Task.CompletedTask;
        Services.AddSingleton<IContentModeService>(new FakeContentModeService());
        Services.AddSingleton(new SearchIndex([new CivitaiSearchSource(), new GallerySearchSource(), new PageSearchSource()]));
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

    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    private IRenderedComponent<AppSearchBox> RenderOn(string page, SearchKind kind)
    {
        Navigation.NavigateTo(page);
        var cut = Render<AppSearchBox>();
        cut.InvokeAsync(() => Search.Register(kind));
        return cut;
    }

    private static void Type(IRenderedComponent<AppSearchBox> cut, string text)
    {
        cut.Find("input").Focus();
        cut.Find("input").Input(text);
    }

    [Fact]
    public void OnAnotherPage_ItOpensTheGallery_WithTheText()
    {
        var cut = RenderOn("lora-viewer", SearchKind.Loras);
        Type(cut, " ComfyUI_0042 ");

        var row = cut.FindAll(".sr-row").Single(r => r.TextContent.Contains("your gallery"));
        row.QuerySelector(".sr-title")!.TextContent.Should().Be("Search your gallery for \"ComfyUI_0042\"");
        cut.FindAll(".sr-heading").Select(h => h.TextContent).Should().Equal("Gallery", "Civitai");
        row.Click();

        Navigation.Uri.Should().EndWith("/gallery");
        Search.Text.Should().Be("ComfyUI_0042");
        cut.Find("input").GetAttribute("value").Should().Be("ComfyUI_0042");
    }

    [Fact]
    public void OnTheGallery_TheRowIsLeftOut_AndTheBoxSaysWhatItSearches()
    {
        var cut = RenderOn("gallery", SearchKind.Gallery);
        cut.Find("input").GetAttribute("placeholder").Should().Be("Search your gallery…");

        Type(cut, "ComfyUI");

        cut.FindAll(".sr-heading").Select(h => h.TextContent).Should().Equal("Civitai");
        Search.Text.Should().Be("ComfyUI");
        cut.Find("input").KeyDown(new KeyboardEventArgs { Key = "Enter" });
        Navigation.Uri.Should().EndWith("/gallery", "Enter keeps the narrowed page");
    }

    [Theory]
    [InlineData("https://civitai.com/models/2833924/mihaila-krea")]
    [InlineData("civitai.com/models/2833924")]
    [InlineData("https://civitai.com/images/143992601")]
    [InlineData("civitai.com/images/143992601")]
    [InlineData("https://huggingface.co/black-forest-labs/FLUX.1-dev/blob/main/ae.safetensors")]
    [InlineData("http://example.com/picture.png")]
    public void ALink_IsNoSearchOfTheGallery(string link) => new GallerySearchSource().Find(link, ContentMode.Sfw).Entries.Should().BeEmpty();

    // One row whatever the mode: nothing is looked up here, so there is nothing to hide or to count.
    [Theory]
    [InlineData(ContentMode.Sfw)]
    [InlineData(ContentMode.Nsfw)]
    public void ItIsOneRow_NeverOnePerFile(ContentMode mode)
    {
        var source = new GallerySearchSource();
        var entry = source.Find("pic", mode).Entries.Should().ContainSingle().Subject;

        entry.Should().Be(new SearchEntry("Search your gallery for \"pic\"", "gallery", HandOver: "pic"));
        (source.Kind, source.HomeHref, source.HasPictures).Should().Be((SearchKind.Gallery, null, false));
    }
}
