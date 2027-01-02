using DiffusionNexus.Studio.Core.Datasets.Checking;
using FluentAssertions;
using Xunit;
using static DiffusionNexus.Studio.Core.Datasets.Checking.DatasetLevel;
using static DiffusionNexus.Studio.Core.Datasets.Checking.VarietyAspect;
using static DiffusionNexus.Studio.Core.Tests.Datasets.Checking.MadeTraits;

namespace DiffusionNexus.Studio.Core.Tests.Datasets.Checking;

/// <summary>What repeats in the pictures of a version (#199).</summary>
public class VarietyRulesTests
{
    private static readonly string[] Distances = ["upper_body", "full_body", "portrait"], Views = ["looking_at_viewer", "from_side", "from_behind"], Places = ["indoors", "outdoors", "white_background"],
        Clothes = ["red_jacket", "blue_dress", "armor"], Poses = ["standing", "sitting", "walking"], Moods = ["closed_mouth", "smile", "open_mouth"], Lights = ["day", "night", "sunset"];

    private static (string, double)[] Varied(int i) =>
        [("1girl", 0.95), (Distances[i % 3], 0.8), (Views[(i + i / 3) % 3], 0.8), (Places[i % 3], 0.8), (Clothes[(i + 1) % 3], 0.8), (Poses[i % 3], 0.8), (Moods[i % 3], 0.8), (Lights[i % 3], 0.8)];

    private static WordScores Set(int count, Func<int, (string, double)[]> picture) => Of([.. Enumerable.Range(0, count).Select(picture)]);

    private static VarietyReport Judge(WordScores scores, LoraKind kind = LoraKind.Character, bool? belongs = null) => VarietyRules.Judge(Pictures(scores.Count), scores, kind, belongs is { } said ? new ClothingAnswer(said, "red_jacket") : null);

    private static VarietyAxis Axis(VarietyReport report, VarietyAspect aspect) => report.Axes.Single(a => a.Aspect == aspect);

    [Fact]
    public void ThirtyPortraitsThatLookAlike_AreWeak()
    {
        var report = Judge(Set(30, _ => Portrait), belongs: false);

        report.Level.Should().Be(Weak);
        Axis(report, Distance).Should().BeEquivalentTo(new { Level = Weak, Total = 30 });
        Axis(report, Distance).Values.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Key = "upper", Pictures = Enumerable.Range(0, 30).Select(Name) });
        Axis(report, Outfit).Level.Should().Be(Weak);
    }

    [Fact]
    public void AVariedSet_IsNotBlamed()
    {
        var report = Judge(Set(30, Varied));

        report.Level.Should().Be(Strong);
        report.Axes.Select(a => a.Aspect).Should().Equal(Distance, View, Background, Outfit, Pose, Expression, Light);
        report.Axes.Should().OnlyContain(a => a.Level == Strong && a.Missing.Count == 0 && !a.IsAsked);
    }

    public static TheoryData<VarietyAspect, string, string[]> OneThing => new()
    {
        { Distance, "upper", ["upper_body", "full_body", "portrait"] }, { Outfit, "red_jacket", ["red_jacket", "blue_dress", "armor"] }, { Background, "inside", ["indoors", "outdoors", "white_background"] },
        { Pose, "standing", ["standing", "sitting", "walking"] }
    };

    [Theory]
    [MemberData(nameof(OneThing))]
    public void OneThingThatIsTheSame_IsNamedAsThat(VarietyAspect aspect, string key, string[] words)
    {
        var report = Judge(Set(30, i => [.. Varied(i).Where(w => !words.Contains(w.Item1)), (words[0], 0.8)]), belongs: false);

        var axis = Axis(report, aspect);
        (axis.Top!.Key, axis.Top.Pictures.Count, axis.Level).Should().Be((key, 30, aspect is Distance or Outfit ? Weak : Fair));
        report.Level.Should().Be(axis.Level);
        report.Axes.Where(a => a.Aspect != aspect).Should().OnlyContain(a => a.Level == Strong);
    }

    // 20 pictures: how many show the upper body, and the rest the whole figure or the face.
    [Theory]
    [InlineData(18, Weak)]
    [InlineData(17, Fair)]
    [InlineData(14, Fair)]
    [InlineData(13, Good)]
    [InlineData(10, Good)]
    [InlineData(9, Strong)]
    public void TheShareOfTheMostFrequent_IsTheLevel(int same, DatasetLevel level) =>
        Axis(Judge(Set(20, i => [("1girl", 0.9), (i < same ? "upper_body" : Distances[1 + i % 2], 0.8)])), Distance).Level.Should().Be(level);

    [Fact]
    public void WhatIsNotKnown_IsShown_AndMakesItOneLevelMilder_NotMore()
    {
        // 12 of 13 known ones are the same, and 7 cannot be told: of all it is 0.6.
        var axis = Axis(Judge(Set(20, i => i < 12 ? [("1girl", 0.9), ("upper_body", 0.8)] : i == 12 ? [("1girl", 0.9), ("portrait", 0.8)] : [("1girl", 0.9)])), Distance);

        (axis.Level, axis.Total, axis.Unknown.Count, axis.Top!.Pictures.Count).Should().Be((Fair, 20, 7, 12));
        axis.Missing.Should().BeEmpty("a whole figure may be among those nobody can tell");
    }

    [Theory]
    [InlineData(20, 10, true)]
    [InlineData(20, 9, false)]
    [InlineData(10, 10, true)]
    [InlineData(9, 9, false)]
    [InlineData(10, 5, false)]
    [InlineData(12, 6, true)]
    public void WithTooFewKnown_NothingIsSaid(int count, int known, bool said) =>
        (Axis(Judge(Set(count, i => i < known ? [("1girl", 0.9), ("upper_body", 0.8)] : [("1girl", 0.9)])), Distance).Level is not null).Should().Be(said);

    [Fact]
    public void Gaps_AreNamed_ForACharacter()
    {
        // From the front and from the side, half and half, and never a face.
        var scores = Set(20, i => [("1girl", 0.9), (i % 2 == 0 ? "looking_at_viewer" : "from_side", 0.8), (i % 3 == 0 ? "full_body" : "upper_body", 0.8)]);
        var report = Judge(scores);

        (Axis(report, View).Level, Axis(report, Distance).Level).Should().Be((Good, Good));
        Axis(report, View).Missing.Should().Equal("behind");
        Axis(report, Distance).Missing.Should().Equal("face");
        Judge(scores, LoraKind.Style).Axes.Should().OnlyContain(a => a.Missing.Count == 0);
    }

    [Fact]
    public void TwoGaps_AreFair_AndToTheKnees_IsAlsoAnUpperBody()
    {
        var views = Axis(Judge(Set(20, _ => [("1girl", 0.9), ("looking_at_viewer", 0.8)])), View);
        (views.Level, string.Join(',', views.Missing)).Should().Be((Fair, "side,behind"));

        Axis(Judge(Set(21, i => [("1girl", 0.9), (i % 3 == 0 ? "cowboy_shot" : i % 3 == 1 ? "full_body" : "portrait", 0.8)])), Distance).Missing.Should().BeEmpty();
    }

    [Theory]
    [InlineData(View, "looking_at_viewer")]
    [InlineData(Background, "indoors")]
    [InlineData(Pose, "standing")]
    [InlineData(Expression, "closed_mouth")]
    [InlineData(Light, "day")]
    public void WhereTheTaggerSaysLittle_ItIsNeverWeak(VarietyAspect aspect, string word) => Axis(Judge(Set(20, _ => [("1girl", 0.9), (word, 0.9)])), aspect).Level.Should().Be(Fair);

    // ---------- the outfit ----------

    [Theory]
    [InlineData(null, Fair, true)]
    [InlineData(false, Weak, false)]
    [InlineData(true, Strong, false)]
    public void OneOutfit_MayBelongToTheCharacter(bool? belongs, DatasetLevel level, bool asked)
    {
        var axis = Axis(Judge(Set(20, _ => [("1girl", 0.9), ("red_jacket", 0.8)]), belongs: belongs), Outfit);

        (axis.Level, axis.IsAsked, axis.IsSettled).Should().Be((level, asked, belongs == true));
    }

    [Fact]
    public void ManyOutfits_AreNotAskedAbout()
    {
        // 13 of 20: under the 0.7.
        var axis = Axis(Judge(Set(20, i => [("1girl", 0.9), (i < 13 ? "red_jacket" : "armor", 0.8)])), Outfit);

        (axis.Level, axis.IsAsked).Should().Be((Good, false));
    }

    [Fact]
    public void AnOutfit_IsWhatMostWear_AndThenTheMostOfTheRest()
    {
        // Everybody in armor has a red jacket too, or a blue one.
        var axis = Axis(Judge(Set(20, i => i < 12 ? [("1girl", 0.9), ("armor", 0.8), (i < 6 ? "red_jacket" : "blue_jacket", 0.8)] : i < 17 ? [("1girl", 0.9), ("red_jacket", 0.8)] : [("1girl", 0.9), ("shirt", 0.9)])), Outfit);

        axis.Values.Select(v => (v.Key, v.Pictures.Count)).Should().Equal(("armor", 12), ("red_jacket", 5));
        axis.Unknown.Should().HaveCount(3, "a shirt alone can be any");
    }

    // ---------- the other kinds ----------

    [Fact]
    public void AStyle_ShouldShowDifferentThings()
    {
        var report = Judge(Set(20, i => [(i < 18 ? "boat" : "house", 0.8), ("no_humans", 0.9), (Places[i % 3], 0.8)]), LoraKind.Style);

        report.Axes.Select(a => a.Aspect).Should().Equal(Subject, Background, Distance, Light);
        (Axis(report, Subject).Top!.Key, Axis(report, Subject).Level, report.Level).Should().Be(("vehicle", Weak, Weak));
        Axis(report, Distance).Should().BeEquivalentTo(new { Total = 0, Level = (DatasetLevel?)null });
    }

    [Fact]
    public void PicturesWithoutAPerson_AreNotInTheAxesOfOne()
    {
        var report = Judge(Set(20, i => i < 15 ? Portrait : [("no_humans", 0.9), ("outdoors", 0.9)]));

        (Axis(report, Distance).Total, Axis(report, Distance).Unknown.Count, Axis(report, Background).Total).Should().Be((15, 0, 20));
    }

    [Fact]
    public void NothingKnown_HasNoLevel()
    {
        Judge(Set(20, _ => [("something", 0.9)])).Level.Should().BeNull();
        VarietyRules.Judge(Pictures(20), WordScores.None, LoraKind.Character, null).Level.Should().BeNull();
        VarietyRules.Judge([], WordScores.None, LoraKind.Style, null).Level.Should().BeNull();
    }

    // What moves, or was not looked at, is in nothing.
    [Fact]
    public void OnlyJudgedPictures_Count()
    {
        var pictures = Pictures(20).ToList();
        pictures[0] = pictures[0] with { Measure = null };

        VarietyRules.Judge(pictures, Set(20, _ => Portrait), LoraKind.Character, null).Axes[0].Total.Should().Be(19);
    }

    // Praise for the one thing of seven that could be told would be praise for what nobody has seen.
    [Theory]
    [InlineData(1, DatasetLevel.Strong, null)]
    [InlineData(1, DatasetLevel.Weak, DatasetLevel.Weak)]
    [InlineData(2, DatasetLevel.Strong, DatasetLevel.Good)]
    [InlineData(3, DatasetLevel.Strong, DatasetLevel.Good)]
    [InlineData(4, DatasetLevel.Strong, DatasetLevel.Strong)]
    [InlineData(3, DatasetLevel.Fair, DatasetLevel.Fair)]
    [InlineData(0, DatasetLevel.Strong, null)]
    public void WhatCannotBeTold_IsNotPraised(int known, DatasetLevel each, DatasetLevel? level) =>
        new VarietyReport([.. Enumerable.Range(0, 7).Select(i => new VarietyAxis((VarietyAspect)i, [new VarietyValue("one", ["a.png"])], [], i < known ? each : null, [], false, false))]).Level.Should().Be(level);

    // It is asked for again at every caption that is left, and 2,000 pictures took 0.3 s (#199).
    [Fact]
    public void ForTheSamePictures_ItIsWorkedOutOnce()
    {
        var scores = Of([.. Enumerable.Range(0, 20).Select(_ => Portrait)]);
        var pictures = Pictures(20);
        var first = VarietyRules.Judge(pictures, scores, LoraKind.Character, null);

        VarietyRules.Judge([.. pictures.Select(p => p with { Caption = "another" })], scores, LoraKind.Character, null).Should().BeSameAs(first);
        VarietyRules.Judge([.. pictures.Skip(1)], scores, LoraKind.Character, null).Axes[0].Total.Should().Be(19);
        VarietyRules.Judge(pictures, scores, LoraKind.Character, new ClothingAnswer(true, "red_jacket")).Axes.Single(a => a.Aspect == VarietyAspect.Outfit).IsSettled.Should().BeTrue();
        VarietyRules.Judge(pictures, scores, LoraKind.Style, null).Axes.Should().HaveCount(4);
    }

    // ---------- what was not looked at (#200, review round 1) ----------

    [Fact]
    public void PicturesTheTaggerHasNotSeen_AreNotKnown_NotLeftOut()
    {
        var report = VarietyRules.Judge(Pictures(40), Set(30, Varied), LoraKind.Character, null);

        (report.Seen, report.NotSeen).Should().Be((30, 10));
        report.Axes.Should().OnlyContain(a => a.Total == 40 && a.Unknown.Count == 10);

        // 10 of 200 that differ say nothing of the other 190.
        VarietyRules.Judge(Pictures(200), Set(10, Varied), LoraKind.Character, null).Should().Match<VarietyReport>(r => r.Level == null && r.NotSeen == 190);
    }

    [Fact]
    public void APictureNobodyCanRead_IsNotWaitedFor()
    {
        var pictures = Pictures(21).ToList();
        pictures[20] = pictures[20] with { Measure = CheckRulesTests.Fine with { State = MeasureState.Unreadable } };

        VarietyRules.Judge(pictures, Set(20, Varied), LoraKind.Character, null).Should().Match<VarietyReport>(r => r.Seen == 20 && r.NotSeen == 0 && r.Axes[0].Total == 20);
    }

    // A car in every picture of a car is the concept itself.
    [Fact]
    public void WhatAConceptShows_IsToldButNeverJudged()
    {
        var report = Judge(Set(20, i => [("car", 0.9), ("no_humans", 0.9), (Places[i % 3], 0.8), (Lights[i % 3], 0.8)]), LoraKind.Concept);

        Axis(report, Subject).Should().BeEquivalentTo(new { Level = (DatasetLevel?)null, Top = new { Key = "vehicle" } });
        report.Level.Should().Be(Strong);
    }

    // Background and light are not what makes the set of a character.
    [Fact]
    public void ACharacterNobodyCanSee_IsNotPraised()
    {
        Judge(Set(20, i => [("something", 0.9), (Places[i % 3], 0.8), (Lights[i % 3], 0.8)])).Level.Should().BeNull();
        Judge(Set(20, i => [("something", 0.9), (Places[i % 3], 0.8), (Lights[i % 3], 0.8)]), LoraKind.Style).Level.Should().Be(Strong);
        Judge(Set(20, i => [("something", 0.9), ("indoors", 0.8), (Lights[i % 3], 0.8)])).Level.Should().Be(Fair, "a fault is said all the same");
    }

    [Fact]
    public void TheAnswerAboutTheClothes_HoldsForThoseClothes()
    {
        var answer = new ClothingAnswer(true, "red_jacket");
        VarietyAxis With(params string[] clothes) => Axis(VarietyRules.Judge(Pictures(20), Set(20, _ => Portrait.But(["red_jacket"], clothes)), LoraKind.Character, answer), Outfit);

        With("red_jacket").IsSettled.Should().BeTrue();
        With("armor", "red_jacket").IsSettled.Should().BeTrue("it is there, whatever else is");
        With("armor").Should().BeEquivalentTo(new { IsSettled = false, IsAsked = true });
    }

    // ---------- what the second review found ----------

    private static (string, double)[] Jacket(int i) => [.. Varied(i).Where(w => !Clothes.Contains(w.Item1)), ("red_jacket", 0.8)];

    private static (string, double)[] Without(int i) => [.. Varied(i).Where(w => !Clothes.Contains(w.Item1))];

    // A face close up shows no clothes: the more of them, the better the set, and the question stays what it was.
    [Theory]
    [InlineData(30)]
    [InlineData(31)]
    [InlineData(40)]
    public void PicturesThatShowNoClothes_ChangeNothingAboutTheQuestion(int count)
    {
        var set = Set(count, i => i < 21 ? Jacket(i) : Without(i));

        Axis(Judge(set), Outfit).Should().BeEquivalentTo(new { IsAsked = true, Level = Fair });
        Axis(Judge(set, belongs: true), Outfit).Should().BeEquivalentTo(new { IsSettled = true, Level = Strong });
        Axis(Judge(set, belongs: false), Outfit).Should().BeEquivalentTo(new { IsSettled = false, IsAsked = false });
        Judge(set, belongs: true).Level.Should().Be(Strong);
    }

    // An animal that now and then is taken for a girl.
    [Theory]
    [InlineData(10)]
    [InlineData(19)]
    public void ACharacterThatIsSeenInFewPictures_IsNeitherPraisedNorBlamed(int seen)
    {
        var report = Judge(Set(40, i => i < seen ? Varied(i) : [(Places[i % 3], 0.8), (Lights[i % 3], 0.8)]));

        report.Level.Should().BeNull();
        Judge(Set(40, i => i < seen ? Portrait : [(Places[i % 3], 0.8), (Lights[i % 3], 0.8)])).Level.Should().BeNull("the few say nothing about the others");
    }

    // The tagger says "dress" of each, beside its colour.
    [Fact]
    public void DressesOfSeveralColours_AreNoSingleOutfit()
    {
        string[] dresses = ["red_dress", "blue_dress", "white_dress", "black_dress", "green_dress"];

        var axis = Axis(Judge(Set(30, i => [.. Without(i), ("dress", 0.9), (dresses[i % 5], 0.7)])), Outfit);

        (axis.Level, axis.IsAsked, axis.Values.Count).Should().Be((Strong, false, 5));
    }

    // The colour of a few it cannot tell: that is no other dress.
    [Fact]
    public void ADressWhoseColourIsNotAlwaysTold_StaysOneOutfit()
    {
        var axis = Axis(Judge(Set(30, i => i < 18 ? [.. Without(i), ("dress", 0.9), ("red_dress", 0.7)] : [.. Without(i), ("dress", 0.9)])), Outfit);

        (axis.Top!.Key, axis.Top.Pictures.Count, axis.IsAsked).Should().Be(("dress", 30, true));
    }

    [Fact]
    public void AThing_IsRatedByItsPlacesAlone_AndNeverBetterThanGood()
    {
        var thing = Set(30, i => [("car", 0.9), (Places[i % 3], 0.8)]);

        Judge(thing, LoraKind.Concept).Level.Should().Be(Good);
        Judge(Set(30, _ => [("car", 0.9), ("indoors", 0.8)]), LoraKind.Concept).Level.Should().Be(Fair);
        Judge(thing, LoraKind.Style).Level.Should().Be(Weak, "a style is to show different things");
        Judge(Set(30, i => [(Places[i % 3], 0.8)]), LoraKind.Style).Level.Should().BeNull();
    }

    // Neither a face nor a whole figure among 21, and a few more that nobody can tell: that is no reason for the best word.
    [Theory]
    [InlineData(0, Fair, 2)]
    [InlineData(3, Good, 0)]
    [InlineData(6, Good, 0)]
    public void TwoGaps_AreNotForgotten_BecauseAFewAreNotKnown(int unknown, DatasetLevel level, int named)
    {
        var axis = Axis(Judge(Set(21 + unknown, i => i < 11 ? [("1girl", 0.9), ("upper_body", 0.8)] : i < 21 ? [("1girl", 0.9), ("cowboy_shot", 0.8)] : [("1girl", 0.9)])), Distance);

        (axis.Level, axis.Missing.Count).Should().Be((level, named));
    }

    // ---------- what the third review found ----------

    // Ten people to the waist among trees, houses and animals say nothing of how close the others are.
    [Theory]
    [InlineData(LoraKind.Style, 9)]
    [InlineData(LoraKind.Style, 10)]
    [InlineData(LoraKind.Style, 20)]
    [InlineData(LoraKind.Concept, 10)]
    public void AFewPeople_DoNotDecideForAStyle(LoraKind kind, int people)
    {
        string[] shown = ["tree", "building", "dog", "car", "food"];
        var report = Judge(Set(60, i => i < people ? [("1girl", 0.9), ("upper_body", 0.8), (Places[i % 3], 0.8)] : [(shown[i % 5], 0.8), (Places[i % 3], 0.8)]), kind);

        Axis(report, Distance).Level.Should().BeNull();
        report.Level.Should().NotBe(Weak);
    }

    // Three that nobody can tell are usual. They took the word away from all others of a small set.
    [Theory]
    [InlineData(12, 9)]
    [InlineData(13, 10)]
    [InlineData(18, 9)]
    public void ASmallSet_FromTheFrontAlone_IsNotPraised(int count, int known)
    {
        var report = Judge(Set(count, i => [.. Varied(i).Where(w => !Views.Contains(w.Item1)), .. i < known ? new (string, double)[] { ("looking_at_viewer", 0.8) } : []]));

        Axis(report, View).Level.Should().Be(Fair);
        report.Level.Should().Be(Fair);
    }
}
