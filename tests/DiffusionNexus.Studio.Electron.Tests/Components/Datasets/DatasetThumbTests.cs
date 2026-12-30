using Bunit;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Components.Pages.Datasets;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using ErrorEventArgs = Microsoft.AspNetCore.Components.Web.ErrorEventArgs;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>What a tile shows of a video (#93): a preview picture, and only when there is none the video itself or its type.</summary>
public sealed class DatasetThumbTests : BunitContext
{
    private readonly DatasetFixture _fixture = new();
    private readonly FakeVideoPictures _windows = new();

    public DatasetThumbTests()
    {
        Services.AddSingleton<DatasetMediaKeys>();
        Services.AddSingleton(new DatasetPreviews(_fixture.Previews, videos: _windows));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _fixture.Dispose();
    }

    private DatasetMedia Media(string name) => _fixture.Content("set", 1).Items.Select(i => i.Media).Single(m => m.Name == name);

    private DatasetMedia Video(string name = "clip.mp4", string content = "x")
    {
        _fixture.Write(Path.Combine("set", "V1", name), content);
        return Media(name);
    }

    private IRenderedComponent<DatasetThumb> Show(DatasetMedia media) => Render<DatasetThumb>(p => p.Add(t => t.Media, media));

    /// <summary>The browser found nothing at the picture's address.</summary>
    private static void Fails(IRenderedComponent<DatasetThumb> cut) =>
        cut.InvokeAsync(() => { _ = cut.Find("img").TriggerEventAsync("onerror", new ErrorEventArgs()); }).GetAwaiter().GetResult();

    [Theory]
    [InlineData("clip.mp4", false)]
    [InlineData("clip.avi", false)]
    [InlineData("clip.mp4", true)]
    public void AVideo_ShowsAPicture_AndNoLiveVideo(string name, bool ofTheOldApp)
    {
        if (ofTheOldApp) _fixture.Picture(@"set\V1\.thumbnails\clip_thumb.webp");

        var cut = Show(Video(name));

        var img = cut.Find("img");
        img.GetAttribute("src").Should().StartWith("datasets-media/").And.EndWith("?size=thumb");
        img.GetAttribute("loading").Should().Be("lazy");
        img.GetAttribute("draggable").Should().Be("false");
        cut.FindAll("video, .ds-film").Should().BeEmpty();
        cut.Find(".ds-video-mark").TextContent.Should().Be("▶ video");
        _windows.Asked.Should().BeEmpty("only a tile near the view asks, and that is when its picture did not load");
    }

    [Fact]
    public void APictureThatIsNotThereYet_IsMade_AndShownThen()
    {
        using var hold = _windows.Hold = new ManualResetEventSlim();
        var cut = Show(Video());

        Fails(cut);

        cut.WaitForAssertion(() => cut.FindAll("img, video, .ds-film").Should().BeEmpty());
        cut.Find(".ds-video-mark");
        hold.Set();
        cut.WaitForAssertion(() => cut.Find("img").GetAttribute("src").Should().EndWith("?size=thumb&made", "another address, or the browser does not load again"));
        cut.Find("img").GetAttribute("draggable").Should().Be("false");
        _windows.Asked.Should().Equal("clip.mp4");
    }

    [Fact]
    public void WithoutAPicture_AVideoTheWindowPlays_ShowsItsFirstFrame()
    {
        _windows.Size = null;
        var cut = Show(Video());

        Fails(cut);

        cut.WaitForAssertion(() => cut.Find("video").GetAttribute("src").Should().StartWith("datasets-media/").And.EndWith("?size=full#t=0.1"));
        cut.FindAll("img").Should().BeEmpty();
        cut.Find(".ds-video-mark");
    }

    [Fact]
    public void WithoutAPicture_AVideoTheWindowCannotPlay_ShowsItsType()
    {
        _windows.Size = null;
        var cut = Show(Video("clip.flv"));

        Fails(cut);

        cut.WaitForAssertion(() => cut.Find(".ds-film").TextContent.Should().Be("FLV"));
        cut.FindAll("img, video").Should().BeEmpty();
    }

    // Its file is gone from the cache by then, for one. Never in circles.
    [Fact]
    public void AMadePictureThatDoesNotLoad_IsNotMadeAgain()
    {
        var cut = Show(Video());
        Fails(cut);
        cut.WaitForAssertion(() => cut.Find("img").GetAttribute("src").Should().EndWith("&made"));

        Fails(cut);

        cut.WaitForAssertion(() => cut.Find("video"));
        _windows.Asked.Should().ContainSingle();
    }

    // The same tile shows another file, or the same one after a change.
    [Fact]
    public async Task AnotherVideo_BeginsAnew_AndTheAnswerForTheOneBefore_IsNotShown()
    {
        using var hold = _windows.Hold = new ManualResetEventSlim();
        _windows.Size = null;
        var cut = Show(Video());
        Fails(cut);
        await Wait.Until(() => _windows.Running == 1, "the call to Windows");
        var before = cut.Instance.Media!;
        var answer = Services.GetRequiredService<DatasetPreviews>().GetAsync(before);

        cut.Render(p => p.Add(t => t.Media, Video(content: "another one")));
        hold.Set();
        await answer;
        await cut.InvokeAsync(() => { });

        cut.FindAll("video").Should().BeEmpty();
        cut.Find("img").GetAttribute("src").Should().EndWith("?size=thumb");
    }

    [Fact]
    public async Task ATileThatIsGone_LeavesTheQueue()
    {
        using var hold = _windows.Hold = new ManualResetEventSlim();
        var previews = Services.GetRequiredService<DatasetPreviews>();
        var busy = Enumerable.Range(0, VideoReads.AtOnce).Select(i => previews.GetAsync(Video($"busy{i}.mp4"))).ToArray();
        await Wait.Until(() => _windows.Running == VideoReads.AtOnce, "all turns to be taken");
        Fails(Show(Video("past.mp4")));

        await DisposeComponentsAsync();
        hold.Set();
        await Task.WhenAll(busy);
        (await previews.GetAsync(Video("after.mp4"))).Should().NotBeNull();

        _windows.Asked.Should().NotContain("past.mp4");
    }

    // One handler per tile and a round trip per failed picture would be too much for thousands of pictures.
    [Fact]
    public void APicture_KeepsTheClassSwap()
    {
        _fixture.Picture(@"set\V1\a.png");

        var cut = Show(Media("a.png"));

        cut.Find("img").GetAttribute("onerror").Should().Be("this.parentElement.classList.add('no-pic')");
        cut.FindAll(".ds-video-mark").Should().BeEmpty();
    }
}
