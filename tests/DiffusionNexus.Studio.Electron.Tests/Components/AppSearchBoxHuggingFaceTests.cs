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

/// <summary>A Hugging Face link pasted into the one search box (#46): a download row, never a search, and no request while typing.</summary>
[Collection(SearchDelayCollection.Name)]
public sealed class AppSearchBoxHuggingFaceTests : BunitContext
{
    private const string FileLink = "https://huggingface.co/Comfy-Org/z_image/blob/main/split_files/text_encoders/qwen_3_4b.safetensors";
    private const string RepositoryLink = "https://huggingface.co/Comfy-Org/z_image";

    private readonly FakeHuggingFaceOffers _hf = new();

    private sealed class FakeLoras : ISearchSource
    {
        public SearchKind Kind => SearchKind.Loras;

        public string? HomeHref => "lora-viewer";

        public bool HasPictures => false;

        public SearchAnswer Find(string text, ContentMode mode) => new([]);
    }

    public AppSearchBoxHuggingFaceTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        AppSearchBox.Delay = _ => Task.CompletedTask;
        Services.AddSingleton<IContentModeService>(new FakeContentModeService());
        Services.AddSingleton(new SearchIndex([new PageSearchSource(), new HuggingFaceLinkSearchSource(_hf), new FakeLoras()]));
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

    private IRenderedComponent<AppSearchBox> RenderOnTheLoraViewer(string text)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("lora-viewer");
        var cut = Render<AppSearchBox>();
        cut.InvokeAsync(() => Search.Register(SearchKind.Loras));
        cut.Find("input").Focus();
        cut.Find("input").Input(text);
        return cut;
    }

    [Fact]
    public void AHuggingFaceFileLink_OffersItsRow()
    {
        var cut = RenderOnTheLoraViewer(FileLink);

        cut.FindAll(".sr-heading").Select(h => h.TextContent).Should().Equal("Hugging Face link");
        cut.FindAll(".sr-row").Should().ContainSingle().Which.TextContent.Should().Contain("Download qwen_3_4b.safetensors from Hugging Face");
        Search.Text.Should().BeEmpty("a link is no search: the page keeps its list");

        cut.FindAll(".sr-row").Single().Click();

        Prompt.Current!.Link.Should().Be(FileLink);
        _hf.Lookups.Should().BeEmpty("the dialog asks, not the box");
    }

    [Fact]
    public void ARepositoryLink_SaysPasteAFile()
    {
        var source = new HuggingFaceLinkSearchSource(_hf);

        var answer = source.Find(RepositoryLink, ContentMode.Sfw);

        answer.Entries.Should().BeEmpty();
        answer.Message.Should().Be("This link points to a whole repository. Paste the link of one file.");

        var cut = RenderOnTheLoraViewer(RepositoryLink);
        cut.Markup.Should().Contain("This link points to a whole repository. Paste the link of one file.");
        cut.FindAll(".sr-row").Should().BeEmpty("the sentence does nothing");
    }

    [Fact]
    public void Typing_AsksHuggingFaceNothing()
    {
        var cut = RenderOnTheLoraViewer("h");
        foreach (var end in new[] { 10, 22, 40, FileLink.Length })
            cut.Find("input").Input(FileLink[..end]);

        var source = new HuggingFaceLinkSearchSource(_hf);
        source.Find(FileLink, ContentMode.Nsfw).Entries.Should().ContainSingle();
        source.Find("https://civitai.com/models/1", ContentMode.Nsfw).Entries.Should().BeEmpty();

        _hf.Lookups.Should().BeEmpty();
        _hf.RequestCalls.Should().BeEmpty();
    }

    [Fact]
    public void AHuggingFaceLink_IsNoCivitaiSearch()
    {
        // Found in the running app: the last group offered "Search Civitai for" the Hugging Face link.
        var index = new SearchIndex([new HuggingFaceLinkSearchSource(_hf), new CivitaiSearchSource()]);

        index.Find(FileLink, ContentMode.Sfw).Groups.Select(g => g.Kind).Should().Equal(SearchKind.HuggingFaceLink);
        index.Find(RepositoryLink, ContentMode.Sfw).Groups.Select(g => g.Kind).Should().Equal(SearchKind.HuggingFaceLink);
        index.Find("flux vae", ContentMode.Sfw).Groups.Select(g => g.Kind).Should().Equal(SearchKind.Civitai);
    }

    [Fact]
    public void ADatasetLink_SaysStudioDownloadsModelFiles()
    {
        // Review round 1 of #46 (S11).
        var answer = new HuggingFaceLinkSearchSource(_hf).Find("https://huggingface.co/datasets/owner/repo/resolve/main/data.parquet", ContentMode.Sfw);

        answer.Entries.Should().BeEmpty();
        answer.Message.Should().Be("This link is to a dataset or a space. Studio downloads model files.");
    }

    [Fact]
    public void AnHfCoFileLink_OffersItsRow()
    {
        var answer = new HuggingFaceLinkSearchSource(_hf).Find("https://hf.co/Comfy-Org/z_image/blob/main/split_files/text_encoders/qwen_3_4b.safetensors", ContentMode.Sfw);

        answer.Entries.Single().Title.Should().Be("Download qwen_3_4b.safetensors from Hugging Face");
    }
}
