using DiffusionNexus.Studio.Electron.Services.Comparing;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Comparing;

/// <summary>The Image Comparer's sentences (#113).</summary>
public class ComparerWordsTests
{
    [Theory]
    [InlineData(0, "No pairs")]
    [InlineData(1, "1 pair")]
    [InlineData(2048, "2,048 pairs")]
    public void CountText(int pairs, string text) => ComparerWords.CountText(pairs).Should().Be(text);

    [Theory]
    [InlineData(0, 0, null)]
    [InlineData(5, 0, "5 pairs hidden by SFW mode")]
    [InlineData(0, 1, "1 picture hidden by SFW mode")]
    [InlineData(1, 2, "1 pair and 2 pictures hidden by SFW mode")]
    public void HiddenText(int pairs, int pictures, string? text) => ComparerWords.HiddenText(pairs, pictures).Should().Be(text);

    [Theory]
    [InlineData(0, 0, null)]
    [InlineData(3, 0, "3 pairs are blurred: nobody has checked them for NSFW yet.")]
    [InlineData(1, 0, "1 pair is blurred: nobody has checked it for NSFW yet.")]
    [InlineData(1, 1, "1 pair and 1 picture are blurred: nobody has checked them for NSFW yet.")]
    public void BlurredText(int pairs, int pictures, string? text) => ComparerWords.BlurredText(pairs, pictures).Should().Be(text);

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, "1 video left out")]
    [InlineData(2, "2 videos left out")]
    public void VideosText(int videos, string? text) => ComparerWords.VideosText(videos).Should().Be(text);

    [Theory]
    [InlineData(GalleryKnowledgeStatus.Opening, null, "Studio's library is still opening. Until then SFW mode cannot tell which pictures are NSFW.")]
    [InlineData(GalleryKnowledgeStatus.NotRead, null, "Studio's library is being read. Until then SFW mode cannot tell which pictures are NSFW.")]
    [InlineData(GalleryKnowledgeStatus.Unreadable, "It is damaged.", "Studio's library could not be read, so SFW mode cannot tell which pictures are NSFW: It is damaged.")]
    public void NotAnsweredText(GalleryKnowledgeStatus status, string? reason, string text) =>
        ComparerWords.NotAnsweredText(new GalleryKnowledgeState(status, reason)).Should().Be(text);

    [Theory]
    [InlineData(11, 48, 48, true, "Pair 12 of 48")]
    [InlineData(-1, 5, 48, true, "Not in this search")]
    [InlineData(-1, 48, 48, false, "Chosen by hand")]
    [InlineData(-1, 0, 0, false, "Chosen by hand")]
    public void PositionText(int index, int listed, int pairs, bool isPair, string text) =>
        ComparerWords.PositionText(index, listed, pairs, isPair, isOnStage: true).Should().Be(text);

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, "1 file cannot be found or read")]
    [InlineData(1200, "1,200 files cannot be found or read")]
    public void NotReadText(int files, string? text) => ComparerWords.NotReadText(files).Should().Be(text);

    [Fact]
    public void PositionText_WithNothingOnTheStage() => ComparerWords.PositionText(-1, 0, 0, false, isOnStage: false).Should().Be("No pair");
}
