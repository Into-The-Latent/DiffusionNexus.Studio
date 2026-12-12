using DiffusionNexus.Studio.Core.Library;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Library;

/// <summary>
/// Whether a preview is a video, ported with the old app's tests (<c>ModelImageIsVideoLikeTests</c>). A
/// recorded media type is the answer; the URL's extension only counts when the row carries none.
/// </summary>
public class MediaKindsTests
{
    private const string CdnVideo = "https://image.civitai.com/abc/width=450/clip.mp4";

    [Fact]
    public void IsVideoLike_TrueForVideoMediaType()
        => MediaKinds.IsVideoLike("video", null).Should().BeTrue();

    [Fact]
    public void IsVideoLike_IsCaseInsensitive()
        => MediaKinds.IsVideoLike("VIDEO", null).Should().BeTrue();

    /// <summary>The extension fallback folds case too: "clip.MP4" is the same video as "clip.mp4".</summary>
    [Fact]
    public void IsVideoLike_UrlExtensionIsCaseInsensitive()
        => MediaKinds.IsVideoLike(null, "https://image.civitai.com/x/abc/width=450/clip.MP4").Should().BeTrue();

    /// <summary>A recorded media type is an answer, and the URL does not get to argue with it.</summary>
    [Fact]
    public void IsVideoLike_IgnoresUrlWhenMediaTypeSaysImage()
        => MediaKinds.IsVideoLike("image", CdnVideo).Should().BeFalse();

    [Fact]
    public void IsVideoLike_FalseForNullMediaType()
        => MediaKinds.IsVideoLike(null, null).Should().BeFalse();

    /// <summary>A legacy sidecar row: no media type, so only the URL is left to say what it is.</summary>
    [Theory]
    [InlineData("https://image.civitai.com/abc/width=450/clip.mp4")]
    [InlineData("https://image.civitai.com/abc/width=450/clip.webm")]
    [InlineData("https://example.com/a/clip.mov")]
    [InlineData("https://example.com/a/clip.avi")]
    [InlineData("https://example.com/a/clip.mkv")]
    public void IsVideoLike_TrueForAVideoExtensionWhenMediaTypeIsSilent(string url)
        => MediaKinds.IsVideoLike(null, url).Should().BeTrue();

    [Fact]
    public void IsVideoLike_FalseForAStillUrlWhenMediaTypeIsSilent()
        => MediaKinds.IsVideoLike(null, "https://image.civitai.com/abc/width=450/still.jpeg").Should().BeFalse();

    /// <summary>
    /// The database holds URLs nothing guarantees are parseable: a truncated download, a legacy relative
    /// path, a malformed bracket. Such a URL is simply not known to be a video.
    /// </summary>
    [Theory]
    [InlineData("https://")]
    [InlineData("images/preview.mp4")]
    [InlineData("https://[unclosed/a.mp4")]
    [InlineData("")]
    public void IsVideoLike_FalseForAUrlThatCannotBeParsed(string url)
    {
        var act = () => MediaKinds.IsVideoLike(null, url);

        act.Should().NotThrow();
        act().Should().BeFalse();
    }
}
