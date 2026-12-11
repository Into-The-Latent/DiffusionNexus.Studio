using DiffusionNexus.Studio.Core.Library;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Library;

/// <summary>
/// The Civitai CDN transform rewriter, ported with the old app's tests: the picture endpoint asks it for the
/// 450 px still thumbnail and for a video's still-frame poster.
/// </summary>
public class CivitaiImageUrlsTests
{
    private const string Base = "https://image.civitai.com/xG1nkqKTMzGDvpLrqFT7WA/abc-123";

    [Theory]
    [InlineData($"{Base}/width=450/img.jpeg", $"{Base}/width=450/img.jpeg")]            // already right
    [InlineData($"{Base}/original=true/img.jpeg", $"{Base}/width=450/img.jpeg")]        // replaces existing transform
    [InlineData($"{Base}/img.jpeg", $"{Base}/width=450/img.jpeg")]                      // inserts when absent
    [InlineData($"{Base}/width=300/img.jpeg?token=x", $"{Base}/width=450/img.jpeg?token=x")] // query preserved
    public void ToThumbnailUrl_NormalisesTheTransformSegment(string input, string expected)
        => CivitaiImageUrls.ToThumbnailUrl(input).Should().Be(expected);

    [Fact]
    public void ToThumbnailUrl_LeavesNonCdnUrlsAlone()
        => CivitaiImageUrls.ToThumbnailUrl("https://example.com/a/b.png").Should().Be("https://example.com/a/b.png");

    [Theory]
    [InlineData($"{Base}/width=450/clip.mp4", $"{Base}/width=450,anim=false,transcode=true/clip.jpeg")]
    [InlineData($"{Base}/clip.webm", $"{Base}/width=450,anim=false,transcode=true/clip.jpeg")]
    [InlineData($"{Base}/transcode=true,width=320/clip.mp4", $"{Base}/width=450,anim=false,transcode=true/clip.jpeg")]
    public void ToVideoPosterUrl_RewritesTransformAndExtension(string input, string expected)
        => CivitaiImageUrls.ToVideoPosterUrl(input).Should().Be(expected);

    [Fact]
    public void ToVideoPosterUrl_ReturnsNullForNonCdnUrls()
        => CivitaiImageUrls.ToVideoPosterUrl("https://example.com/v.mp4").Should().BeNull();

    [Fact]
    public void ToThumbnailUrl_NullAndWhitespacePassThrough()
    {
        CivitaiImageUrls.ToThumbnailUrl(null).Should().BeNull();
        CivitaiImageUrls.ToThumbnailUrl("  ").Should().Be("  ");
    }
}
