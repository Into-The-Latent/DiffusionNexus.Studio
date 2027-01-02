using DiffusionNexus.Studio.Core.Datasets.Checking;
using FluentAssertions;
using Xunit;
using static DiffusionNexus.Studio.Core.Datasets.Checking.DatasetLevel;
using static DiffusionNexus.Studio.Core.Tests.Datasets.Checking.CheckRulesTests;

namespace DiffusionNexus.Studio.Core.Tests.Datasets.Checking;

/// <summary>The rating of a dataset (#200): its weakest part, and never kinder than what was looked at.</summary>
public class CheckRatingTests
{
    private static readonly HashSet<string> None = [];

    private static List<CheckedPicture> Set(int count = 30) => [.. Enumerable.Range(1, count).Select(i => Picture(i))];

    private static VarietyReport Variety(DatasetLevel? level) => new([.. new[] { VarietyAspect.Distance, VarietyAspect.View }.Select(a => new VarietyAxis(a, [new VarietyValue("one", ["01.png"])], [], level, [], false, false))]);

    private static CheckRating Rate(
        List<CheckedPicture> set, DatasetLevel? variety = Strong, SamePair[]? pairs = null, bool isFine = false, bool all = true, VarietyReport? report = null, string trigger = "mychar")
    {
        var findings = CheckRules.Judge(set, pairs ?? [], CheckSettings.Default with { Trigger = trigger }, LoraKind.Character);
        return CheckRating.Of(set, findings, pairs ?? [], isFine ? findings.Select(f => f.Fingerprint).ToHashSet() : None, report ?? Variety(variety), all);
    }

    private static DatasetLevel? Of(CheckRating rating, RatingPart part) => rating.Parts.Single(p => p.Part == part).Level;

    private static void Spoil(List<CheckedPicture> set, int count, Func<CheckedPicture, CheckedPicture> how)
    {
        for (var i = 0; i < count; i++) set[i] = how(set[i]);
    }

    private static CheckedPicture Blurred(CheckedPicture p) => p with { Measure = Fine with { Sharpness = 0.1 } };

    private static CheckedPicture Uncaptioned(CheckedPicture p) => p with { Caption = "" };

    [Fact]
    public void AGoodSet_IsGood_NeverStrong_WhileNobodyComparesWhatBelongs()
    {
        var rating = Rate(Set());

        rating.Level.Should().Be(Good);
        rating.Parts.Select(p => (p.Part, p.Level)).Should().Equal(
            (RatingPart.Amount, Strong), (RatingPart.Variety, Strong), (RatingPart.Belongs, null), (RatingPart.Captions, Strong), (RatingPart.Quality, Strong));
        rating.HeldBackBy.Should().BeNull();
    }

    // The fault the owner named: sharp pictures with right captions do not make up for it.
    [Fact]
    public void ThirtyPicturesThatLookAlike_AreWeak() => Rate(Set(), Weak).Should().BeEquivalentTo(new { Level = Weak, HeldBackBy = RatingPart.Variety });

    [Theory]
    [InlineData(20, Strong)]
    [InlineData(19, Good)]
    [InlineData(12, Good)]
    [InlineData(11, Fair)]
    [InlineData(6, Fair)]
    [InlineData(5, Weak)]
    public void TheAmount_IsOfDifferentPictures(int count, DatasetLevel level)
    {
        Of(Rate(Set(count)), RatingPart.Amount).Should().Be(level);

        // Three more that are all the first one again.
        var set = Set(count + 3);
        SamePair[] pairs = [.. Enumerable.Range(count + 1, 3).Select(i => new SamePair("01.png", $"{i:00}.png", SameHow.Picture)), new($"{count + 1:00}.png", $"{count + 2:00}.png", SameHow.Picture)];
        Rate(set, pairs: pairs).Should().BeEquivalentTo(new { Different = count });
        Of(Rate(set, pairs: pairs), RatingPart.Amount).Should().Be(level);
    }

    // Of 40 pictures.
    [Theory]
    [InlineData(0, Strong)]
    [InlineData(2, Good)]
    [InlineData(3, Fair)]
    [InlineData(5, Fair)]
    [InlineData(6, Weak)]
    public void TheShareOfFaults_IsTheLevel_OfItsOwnPart(int faults, DatasetLevel level)
    {
        var blurred = Set(40);
        Spoil(blurred, faults, Blurred);
        (Of(Rate(blurred), RatingPart.Quality), Of(Rate(blurred), RatingPart.Captions)).Should().Be((level, Strong));
        Rate(blurred, isFine: true).Level.Should().Be(Good);

        var missing = Set(40);
        Spoil(missing, faults, Uncaptioned);
        (Of(Rate(missing), RatingPart.Captions), Of(Rate(missing), RatingPart.Quality)).Should().Be((level == Good ? Fair : level, Strong));
    }

    [Fact]
    public void TheSamePictureTwice_IsAFaultOfThePictures()
    {
        var set = Set(40);
        SamePair[] pairs = [new("01.png", "02.png", SameHow.File), new("01.png", "03.png", SameHow.File), new("03.png", "04.png", SameHow.File)];

        // One of them may stay: two of 40 are too many, and then three.
        Of(Rate(set, pairs: pairs[..2]), RatingPart.Quality).Should().Be(Good);
        Of(Rate(set, pairs: pairs), RatingPart.Quality).Should().Be(Fair);
    }

    [Fact]
    public void AFileNobodyCanRead_IsFairAtMost()
    {
        var set = Set(100);
        Spoil(set, 1, p => p with { Measure = Fine with { State = MeasureState.Unreadable } });

        Rate(set).Should().BeEquivalentTo(new { Level = Fair, HeldBackBy = RatingPart.Quality });
    }

    [Theory]
    [InlineData("")]
    [InlineData("mychar, always the very same words.")]
    public void WithoutCaptions_OrWithOneForAll_ItIsFair(string caption)
    {
        var set = Set();
        Spoil(set, 30, p => p with { Caption = caption });

        Rate(set).Should().BeEquivalentTo(new { Level = Fair, HeldBackBy = RatingPart.Captions });
    }

    [Fact]
    public void CaptionsNobodyComparedOrCouldRead_AreNotStrong()
    {
        Of(Rate(Set(), all: false), RatingPart.Captions).Should().Be(Good);

        var set = Set();
        Spoil(set, 30, p => p with { Caption = null });
        Of(Rate(set), RatingPart.Captions).Should().BeNull();
    }

    // A word of praise for a set nobody has looked at is what the old rating did.
    [Fact]
    public void WithoutTheVariety_ThereIsNoWord_UnlessAnotherPartIsFairAlready()
    {
        Rate(Set(), variety: null).Should().BeEquivalentTo(new { Level = (DatasetLevel?)null, HeldBackBy = (RatingPart?)null });
        Rate(Set(8), variety: null).Should().BeEquivalentTo(new { Level = Fair, HeldBackBy = RatingPart.Amount });
    }

    [Fact]
    public void TheWeakestPart_Decides_AndOfTwoTheOneThatHelpsMost()
    {
        var set = Set(40);
        Spoil(set, 10, Blurred);
        Rate(set, Fair).HeldBackBy.Should().Be(RatingPart.Quality);

        Spoil(set, 10, Uncaptioned);
        Rate(set, Weak).HeldBackBy.Should().Be(RatingPart.Captions, "a wrong caption is put right with a click");
    }

    // It settles the row in the list, and the pictures are no different for it.
    [Fact]
    public void ItsFine_DoesNotMakeASetVaried()
    {
        var scores = MadeTraits.Of([.. Enumerable.Range(0, 30).Select(_ => MadeTraits.Portrait)]);
        var set = MadeTraits.Pictures(30);
        var judged = CheckRules.JudgeAll(set, [], CheckSettings.Default with { Trigger = "mychar" }, LoraKind.Character, scores);

        CheckRating.Of(set, judged.Findings, [], judged.Findings.Select(f => f.Fingerprint).ToHashSet(), judged.Variety, true).Level.Should().Be(Weak);
    }

    [Fact]
    public void WhatWasNotLookedAt_IsInNoPart()
    {
        var set = Set(20);
        Spoil(set, 5, p => p with { Measure = null, Caption = "" });

        Rate(set).Should().BeEquivalentTo(new { Different = 15 });
        Of(Rate(set), RatingPart.Captions).Should().Be(Strong);
    }

    [Fact]
    public void Nothing_IsNotRated()
    {
        var rating = Rate([], variety: null);

        rating.Level.Should().BeNull();
        rating.Parts.Should().HaveCount(5).And.OnlyContain(p => p.Level == null);
    }
}
