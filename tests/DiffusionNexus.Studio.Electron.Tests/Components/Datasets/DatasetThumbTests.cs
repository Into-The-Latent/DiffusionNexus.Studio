using Bunit;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Components.Pages.Datasets;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using ErrorEventArgs = Microsoft.AspNetCore.Components.Web.ErrorEventArgs;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Datasets;

/// <summary>What a tile shows of a video (#93): a preview picture, and only when there is none the video itself or its type.</summary>
public sealed class DatasetThumbTests : BunitContext
{
    private static readonly DateTime Time = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

    public DatasetThumbTests() => Services.AddSingleton<DatasetMediaKeys>();

    private static DatasetMedia Video(string name, string? preview = null) =>
        new(name, $@"X:\set\V1\{name}", IsVideo: true, 10, Time, preview);

    private IRenderedComponent<DatasetThumb> Show(DatasetMedia media) => Render<DatasetThumb>(p => p.Add(t => t.Media, media));

    [Theory]
    [InlineData("clip.mp4", null)]
    [InlineData("clip.avi", null)]
    [InlineData("clip.mp4", @"X:\set\V1\.thumbnails\clip_thumb.webp")]
    public void AVideo_ShowsAPicture_AndNoLiveVideo(string name, string? preview)
    {
        var cut = Show(Video(name, preview));

        var img = cut.Find("img");
        img.GetAttribute("src").Should().StartWith("datasets-media/").And.EndWith("?size=thumb");
        img.GetAttribute("loading").Should().Be("lazy");
        img.GetAttribute("draggable").Should().Be("false");
        cut.FindAll("video, .ds-film").Should().BeEmpty();
        cut.Find(".ds-video-mark").TextContent.Should().Be("▶ video");
    }

    [Fact]
    public void WithoutAPicture_AVideoTheWindowPlays_ShowsItsFirstFrame()
    {
        var cut = Show(Video("clip.mp4"));

        cut.Find("img").TriggerEvent("onerror", new ErrorEventArgs());

        cut.FindAll("img").Should().BeEmpty();
        cut.Find("video").GetAttribute("src").Should().StartWith("datasets-media/").And.EndWith("?size=full#t=0.1");
        cut.Find(".ds-video-mark");
    }

    [Fact]
    public void WithoutAPicture_AVideoTheWindowCannotPlay_ShowsItsType()
    {
        var cut = Show(Video("clip.flv"));

        cut.Find("img").TriggerEvent("onerror", new ErrorEventArgs());

        cut.FindAll("img, video").Should().BeEmpty();
        cut.Find(".ds-film").TextContent.Should().Be("FLV");
    }

    // The same tile shows another file, or the same one after a change.
    [Fact]
    public void AnotherVideo_IsAskedForItsOwnPicture()
    {
        var cut = Show(Video("clip.mp4"));
        cut.Find("img").TriggerEvent("onerror", new ErrorEventArgs());

        cut.Render(p => p.Add(t => t.Media, Video("clip.mp4") with { Length = 11 }));

        cut.FindAll("video").Should().BeEmpty();
        cut.Find("img").GetAttribute("src").Should().EndWith("?size=thumb");
    }

    // One handler per tile and a round trip per failed picture would be too much for thousands of pictures.
    [Fact]
    public void APicture_KeepsTheClassSwap()
    {
        var cut = Show(new DatasetMedia("a.png", @"X:\set\V1\a.png", IsVideo: false, 10, Time, null));

        cut.Find("img").GetAttribute("onerror").Should().Be("this.parentElement.classList.add('no-pic')");
        cut.FindAll(".ds-video-mark").Should().BeEmpty();
    }
}
