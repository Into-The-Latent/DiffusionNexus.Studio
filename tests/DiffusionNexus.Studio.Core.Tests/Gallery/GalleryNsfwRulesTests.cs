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

    private static GalleryCheck Rated(string label) => new(label, 0.9, 1000, Written, IsStill: true);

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

    // ---------- a rating is of the first frame alone (#101) ----------

    /// <summary>What a rating was made of, and the file as it is now.</summary>
    private static readonly (string What, DatasetMedia Media, bool Belongs)[] Files =
    [
        ("the same file", Picture(), true),
        ("another size", Picture(length: 1001), false),
        ("another time", Picture(written: Written.AddMinutes(1)), false),
        ("a video", Picture() with { Name = "a.mp4", IsVideo = true }, false),
    ];

    /// <summary>Every case there is, with the rule written out once more in words.</summary>
    [Fact]
    public void TheWholeTable()
    {
        (string Label, bool IsNsfw)[] labels = [("general", false), ("sensitive", false), ("questionable", true), ("explicit", true), ("garbage", true), ("", true)];
        foreach (var (label, isNsfw) in labels)
        foreach (bool? isStill in new bool?[] { null, true, false })
        foreach (var (what, media, belongs) in Files)
        foreach (bool? mark in new bool?[] { null, true, false })
        {
            var check = new GalleryCheck(label, 0.9, 1000, Written, isStill);
            var counts = belongs && (isNsfw || isStill is true);
            var because = $"\"{label}\", still: {isStill?.ToString() ?? "nobody looked"}, {what}, mark: {mark?.ToString() ?? "none"}";

            GalleryNsfwRules.Belongs(check, media).Should().Be(belongs, because);
            GalleryNsfwRules.Counts(check, media).Should().Be(counts, because);
            GalleryNsfwRules.Judge(media, check, mark).Should().Be(
                mark is { } said ? new GalleryVerdict(said, GalleryVerdictSource.Mark, null)
                : counts ? new GalleryVerdict(isNsfw, GalleryVerdictSource.Tagger, label)
                : new GalleryVerdict(false, GalleryVerdictSource.NotChecked, null), because);
        }
    }

    [Theory]
    [InlineData("general", null, false)]
    [InlineData("general", false, false)]
    [InlineData("general", true, true)]
    [InlineData("sensitive", null, false)]
    [InlineData("explicit", null, true)]
    [InlineData("explicit", false, true)]
    [InlineData("garbage", null, true)]
    public void SafeCounts_OnlyForAPictureKnownToBeStill_AndNsfwAlways(string label, bool? isStill, bool counts) =>
        GalleryNsfwRules.Counts(Rated(label) with { IsStill = isStill }, Picture()).Should().Be(counts);
}
