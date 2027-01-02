using DiffusionNexus.Studio.Core.Datasets.Checking;
using FluentAssertions;
using Xunit;
using static DiffusionNexus.Studio.Core.Datasets.Checking.VarietyAspect;

namespace DiffusionNexus.Studio.Core.Tests.Datasets.Checking;

/// <summary>What the tagger's words say of one picture (#199): each rule of the plan, next to its limit.</summary>
public class PictureTraitsTests
{
    private static string? Of(VarietyAspect aspect, params (string, double)[] seen) => PictureTraits.Of(aspect, MadeTraits.Name(0), MadeTraits.Of([("1girl", 0.9), .. seen]));

    [Theory]
    [InlineData("full_body", 0.11, "whole")]
    [InlineData("boots", 0.5, "whole")]
    [InlineData("boots", 0.1, null)]
    [InlineData("cowboy_shot", 0.08, "knees")]
    [InlineData("cowboy_shot", 0.06, null)]
    [InlineData("pants", 0.8, "knees")]
    [InlineData("upper_body", 0.11, "upper")]
    [InlineData("upper_body", 0.09, null)]
    [InlineData("portrait", 0.3, "face")]
    [InlineData("close-up", 0.3, "face")]
    public void HowClose_IsTheStrongestWord(string word, double score, string? is_) => Of(Distance, (word, score)).Should().Be(is_);

    [Fact]
    public void OfSeveralDistances_TheStrongestCounts()
    {
        Of(Distance, ("full_body", 0.3), ("pants", 0.9)).Should().Be("whole");
        Of(Distance, ("upper_body", 0.4), ("portrait", 0.5)).Should().Be("face");
        Of(Distance, ("cowboy_shot", 0.3), ("upper_body", 0.4)).Should().Be("knees");
    }

    [Theory]
    [InlineData("looking_at_viewer", 0.31, "front")]
    [InlineData("looking_at_viewer", 0.29, null)]
    [InlineData("straight-on", 0.4, "front")]
    [InlineData("from_behind", 0.36, "behind")]
    [InlineData("from_behind", 0.34, null)]
    [InlineData("from_side", 0.36, "side")]
    [InlineData("profile", 0.34, null)]
    public void FromWhere_IsSaidOnlyWhenItIsSeen(string word, double score, string? is_) => Of(View, (word, score)).Should().Be(is_);

    [Fact]
    public void SomebodyWhoLooksBack_IsSeenFromBehind_AndAHalfTurn_IsTheFront()
    {
        Of(View, ("from_behind", 0.6), ("looking_at_viewer", 0.9)).Should().Be("behind");
        Of(View, ("from_side", 0.3), ("profile", 0.1), ("looking_at_viewer", 0.8)).Should().Be("front");
        Of(View, ("from_side", 0.25), ("profile", 0.25), ("looking_at_viewer", 0.1)).Should().Be("side");
    }

    [Theory]
    [InlineData("white_background", "plain")]
    [InlineData("simple_background", "plain")]
    [InlineData("indoors", "inside")]
    [InlineData("outdoors", "outside")]
    public void TheBackground_IsOneOfThree(string word, string is_)
    {
        Of(Background, (word, 0.31)).Should().Be(is_);
        Of(Background, (word, 0.29)).Should().BeNull();
    }

    [Theory]
    [InlineData(Pose, "sitting", "sitting")]
    [InlineData(Pose, "on_back", "lying")]
    [InlineData(Expression, "grin", "smiling")]
    [InlineData(Expression, "closed_mouth", "calm")]
    [InlineData(Light, "sunset", "evening")]
    [InlineData(Light, "day", "day")]
    [InlineData(Subject, "1girl", "woman")]
    public void TheOthers_AreGroupsOfWords(VarietyAspect aspect, string word, string is_) => Of(aspect, (word, 0.95)).Should().Be(is_);

    // A word for a pose can also be one of a cat's.
    [Fact]
    public void WithoutAPerson_NothingIsSaidOfOne()
    {
        var scores = MadeTraits.Of([("no_humans", 0.9), ("upper_body", 0.9), ("looking_at_viewer", 0.9), ("sitting", 0.9), ("outdoors", 0.9), ("cat", 0.9)], [("1girl", 0.9), ("no_humans", 0.4)], [("1boy", 0.36), ("no_humans", 0.34)]);

        PictureTraits.HasPerson("00.png", scores).Should().BeFalse();
        PictureTraits.HasPerson("01.png", scores).Should().BeFalse();
        PictureTraits.HasPerson("02.png", scores).Should().BeTrue();
        PictureTraits.Of(Distance, "00.png", scores).Should().BeNull();
        PictureTraits.Of(View, "00.png", scores).Should().BeNull();
        PictureTraits.Of(Pose, "00.png", scores).Should().BeNull();
        PictureTraits.Of(Background, "00.png", scores).Should().Be("outside");
        PictureTraits.Of(Subject, "00.png", scores).Should().Be("animal");
    }

    [Fact]
    public void AnUnknownPicture_OrAnotherTagger_SaysNothing()
    {
        foreach (var aspect in Enum.GetValues<VarietyAspect>().Where(a => a != Outfit))
        {
            PictureTraits.Of(aspect, "gone.png", MadeTraits.Of(MadeTraits.Portrait)).Should().BeNull();
            PictureTraits.Of(aspect, "a.png", new WordScores(["other"], new Dictionary<string, Half[]> { ["a.png"] = [(Half)1] })).Should().BeNull();
        }
    }
}
