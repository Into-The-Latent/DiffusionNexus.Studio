using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Gallery;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Gallery;

/// <summary>Whether a gallery file is NSFW (#75): the old app's <c>ContentRatingPolicyTests</c> one to one, then Studio's own rules.</summary>
public class GalleryNsfwRulesTests
{
    private static readonly DateTime Written = new(2026, 11, 5, 10, 20, 30, 123, DateTimeKind.Utc);

    private static DatasetMedia Picture(long length = 1000, DateTime? written = null) =>
        new("a.png", @"X:\Fixture\a.png", false, length, written ?? Written, null);

    private static GalleryCheck Rated(string label) => new(label, 0.9, 1000, Written);

    // ---------- the old app's policy ----------

    [Theory]
    [InlineData("general")]
    [InlineData("sensitive")] // WD14 assigns this to much completely ordinary art: it must not badge or hide safe images
    [InlineData("General")]   // labels come from a CSV; casing must not matter
    [InlineData("SENSITIVE")]
    public void SafeRatings_AreNotNsfw(string label) => GalleryNsfwRules.IsNsfwLabel(label).Should().BeFalse();

    [Theory]
    [InlineData("questionable")]
    [InlineData("explicit")]
    [InlineData(null)]        // unrated or corrupt rows fail closed
    [InlineData("")]
    [InlineData("garbage")]
    public void EverythingElse_IsNsfw(string? label) => GalleryNsfwRules.IsNsfwLabel(label).Should().BeTrue();

    // ---------- the verdict ----------

    [Theory]
    [InlineData("explicit", true)]
    [InlineData("general", false)]
    public void ARatingOfTheFile_Decides(string label, bool isNsfw) =>
        GalleryNsfwRules.Judge(Picture(), Rated(label), null).Should().Be(new GalleryVerdict(isNsfw, GalleryVerdictSource.Tagger, label));

    [Theory]
    [InlineData("explicit", false)]
    [InlineData("general", true)]
    public void TheUsersMark_Wins(string label, bool mark) =>
        GalleryNsfwRules.Judge(Picture(), Rated(label), mark).Should().Be(new GalleryVerdict(mark, GalleryVerdictSource.Mark, null));

    [Fact]
    public void AMark_StaysWithAFileThatChanged() =>
        GalleryNsfwRules.Judge(Picture(length: 5), Rated("general"), true).IsNsfw.Should().BeTrue();

    [Fact]
    public void AFileNobodyChecked_CountsAsTheOneRuleSays()
    {
        GalleryNsfwRules.Judge(Picture(), null, null)
            .Should().Be(new GalleryVerdict(GalleryNsfwRules.UncheckedIsNsfw, GalleryVerdictSource.NotChecked, null));
        GalleryNsfwRules.UncheckedIsNsfw.Should().BeFalse("the owner's rule for the user's own files");
    }

    [Theory]
    [InlineData(999)]
    [InlineData(1001)]
    public void ARatingOfAnotherSize_IsNotUsed(long length) =>
        GalleryNsfwRules.Judge(Picture(length), Rated("explicit"), null).Source.Should().Be(GalleryVerdictSource.NotChecked);

    [Theory]
    [InlineData(-2000, false)]
    [InlineData(-1001, false)]
    [InlineData(-1000, true)]
    [InlineData(0, true)]
    [InlineData(1000, true)]
    [InlineData(1001, false)]
    [InlineData(2000, false)]
    public void ARating_BelongsToTheFile_WithinOneSecond(int milliseconds, bool isUsed) =>
        GalleryNsfwRules.Judge(Picture(written: Written.AddMilliseconds(milliseconds)), Rated("explicit"), null)
            .Source.Should().Be(isUsed ? GalleryVerdictSource.Tagger : GalleryVerdictSource.NotChecked);

    [Fact]
    public void AVideo_IsNeverJudgedByARating()
    {
        var video = Picture() with { Name = "a.mp4", IsVideo = true };

        GalleryNsfwRules.Judge(video, Rated("explicit"), null).Source.Should().Be(GalleryVerdictSource.NotChecked);
        GalleryNsfwRules.Judge(video, Rated("general"), true).IsNsfw.Should().BeTrue("a video can be marked");
    }
}
