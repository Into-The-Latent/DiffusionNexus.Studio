using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using FluentAssertions;
using Xunit;
using static DiffusionNexus.Studio.Core.Tests.Datasets.Checking.MadeTraits;

namespace DiffusionNexus.Studio.Core.Tests.Datasets.Checking;

/// <summary>What has to be the same in all pictures, and the one that differs (#215).</summary>
public class BelongsRulesTests
{
    private const SetTraits Usual = SetTraits.Hair | SetTraits.Eyes | SetTraits.Skin | SetTraits.Body;

    private static readonly (string, double)[] Mo = [("1girl", 0.95), ("upper_body", 0.8), ("looking_at_viewer", 0.8), ("brown_hair", 0.9), ("blue_eyes", 0.9)];

    private static (string, double)[] With(string without, params (string, double)[] and) => [.. Mo.Where(w => w.Item1 != without), .. and];

    private static WordScores Set(int count, Func<int, (string, double)[]> picture) => Of([.. Enumerable.Range(0, count).Select(picture)]);

    private static CheckJudgement Judge(WordScores scores, SetTraits? always = Usual, LoraKind kind = LoraKind.Character, string? thing = null, string? trigger = null, ClothingAnswer? clothing = null) =>
        CheckRules.JudgeAll(Pictures(scores.Count), [], CheckSettings.Default with { Trigger = trigger, Clothing = clothing, Belongs = always is { } said ? new Belonging(kind, said, thing) : null }, kind, scores);

    private static BelongsTrait Trait(CheckJudgement judged, SetTraits trait) => judged.Belongs.Traits.Single(t => t.Trait == trait);

    private static List<CheckFinding> Differ(CheckJudgement judged) => [.. judged.Findings.Where(f => f.Group == CheckGroup.Belongs)];

    // The owner's own example (2027-01-02).
    [Fact]
    public void GreenEyesInOneOf26_AreNamed()
    {
        var judged = Judge(Set(26, i => i == 7 ? With("blue_eyes", ("green_eyes", 0.9)) : Mo));

        var finding = Differ(judged).Should().ContainSingle().Subject;
        (finding.Kind, finding.Weight, finding.IsAboutSet).Should().Be((CheckKind.Differs, CheckWeight.Look, false));
        finding.Pictures.Should().Equal(Name(7));
        (finding.Facts.Trait, finding.Facts.Count, finding.Facts.Of).Should().Be((SetTraits.Eyes, 25, 26));
        finding.Facts.Sees.Should().Equal("green");
        finding.Facts.Says.Should().Equal("blue");
        Trait(judged, SetTraits.Eyes).State.Should().Be(BelongsState.Differs);
        Trait(judged, SetTraits.Hair).State.Should().Be(BelongsState.Same);
    }

    // "In 9 out of 10 blue eyes are shown": that is one of ten, and it is still named.
    [Theory]
    [InlineData(10, 1, BelongsState.Differs)]
    [InlineData(10, 2, BelongsState.DiffersMuch)]
    [InlineData(40, 4, BelongsState.Differs)]
    [InlineData(40, 5, BelongsState.DiffersMuch)]
    [InlineData(9, 1, BelongsState.CannotTell)]
    public void WhenMany_ItIsNotThePictures(int count, int others, BelongsState state)
    {
        var judged = Judge(Set(count, i => i < others ? With("brown_hair", ("blue_hair", 0.9)) : Mo));

        Trait(judged, SetTraits.Hair).State.Should().Be(state);
        Differ(judged).Where(f => !f.IsAboutSet).Should().HaveCount(state == BelongsState.Differs ? others : 0);
        if (state == BelongsState.DiffersMuch) Differ(judged).Should().ContainSingle().Which.Should().BeEquivalentTo(new { Kind = CheckKind.DiffersMuch, Weight = CheckWeight.Look, IsAboutSet = true });
    }

    // The tagger called the eyes of one and the same person blue, green and brown, as the light was.
    [Fact]
    public void WhenTheEyesDifferInMany_ThatIsANoteAlone()
    {
        var judged = Judge(Set(20, i => i < 4 ? With("blue_eyes", ("green_eyes", 0.9)) : Mo));

        Differ(judged).Should().ContainSingle().Which.Should().BeEquivalentTo(new { Kind = CheckKind.DiffersMuch, Weight = CheckWeight.Note });
    }

    public static TheoryData<string, SetTraits, (string, double)[]> Silent => new()
    {
        { "from behind", SetTraits.Eyes, [("1girl", 0.95), ("full_body", 0.8), ("from_behind", 0.9), ("green_eyes", 0.9)] },
        { "nobody in it", SetTraits.Hair, [("no_humans", 0.95), ("red_hair", 0.9), ("upper_body", 0.8)] },
        { "the tagger is not sure", SetTraits.Hair, [("1girl", 0.95), ("upper_body", 0.8), ("red_hair", 0.45)] },
        { "a colour that is mixed up", SetTraits.Hair, [("1girl", 0.95), ("upper_body", 0.8), ("red_hair", 0.9)] },
        { "hardly surer", SetTraits.Hair, [("1girl", 0.95), ("upper_body", 0.8), ("blue_hair", 0.7), ("brown_hair", 0.5)] },
        { "half dark", SetTraits.Skin, [("1girl", 0.95), ("upper_body", 0.8), ("dark_skin", 0.3)] },
        { "a hat that may be one", SetTraits.Accessories, [("1girl", 0.95), ("upper_body", 0.8), ("hat", 0.3)] }
    };

    [Theory]
    [MemberData(nameof(Silent))]
    public void WhatCannotBeSeen_SaysNothing(string why, SetTraits trait, (string, double)[] picture)
    {
        var judged = Judge(Set(20, i => i == 3 ? picture : Mo), Usual | SetTraits.Accessories);

        Differ(judged).Should().BeEmpty(why);
        Trait(judged, trait).State.Should().Be(BelongsState.Same);
    }

    public static TheoryData<SetTraits, string, string, (string, double)[]> Seen => new()
    {
        { SetTraits.Skin, "light", "coloured", [("colored_skin", 0.9)] }, { SetTraits.Skin, "light", "dark", [("dark-skinned_female", 0.9)] },
        { SetTraits.Accessories, "none", "glasses", [("glasses", 0.9)] }, { SetTraits.Accessories, "none", "hat", [("hat", 0.9)] }, { SetTraits.Accessories, "none", "glasses_and_hat", [("glasses", 0.9), ("hat", 0.9)] }
    };

    [Theory]
    [MemberData(nameof(Seen))]
    public void OneThatIsDifferent_IsNamed(SetTraits trait, string most, string here, (string, double)[] more)
    {
        var finding = Differ(Judge(Set(20, i => i == 3 ? [.. Mo, .. more] : Mo), trait)).Should().ContainSingle().Subject;

        (finding.Facts.Trait, finding.Facts.Says![0], finding.Facts.Sees![0]).Should().Be((trait, most, here));
    }

    [Fact]
    public void AManAmongWomen_IsNamed() =>
        Differ(Judge(Set(20, i => i == 3 ? With("1girl", ("1boy", 0.9)) : Mo))).Should().ContainSingle().Which.Facts.Sees.Should().Equal("man");

    // A character with dark skin, one of whose pictures is in red light.
    [Fact]
    public void DarkAndColouredSkin_AreMixedUp() =>
        Differ(Judge(Set(20, i => [.. Mo, i == 3 ? ("red_skin", 0.9) : ("dark_skin", 0.9)]))).Should().BeEmpty();

    [Fact]
    public void WhatNobodyHasSaid_IsShownAndNotJudged()
    {
        var judged = Judge(Set(26, i => i == 7 ? With("blue_eyes", ("green_eyes", 0.9)) : Mo), always: null);

        Differ(judged).Should().BeEmpty();
        judged.Belongs.IsAnswered.Should().BeFalse();
        judged.Belongs.Traits.Select(t => t.Trait).Should().Equal(SetTraits.Hair, SetTraits.Eyes, SetTraits.Skin, SetTraits.Body, SetTraits.Clothing, SetTraits.Accessories);
        Trait(judged, SetTraits.Eyes).Should().BeEquivalentTo(new { State = BelongsState.MayChange, IsTicked = false });
        Trait(judged, SetTraits.Eyes).Values.Select(v => (v.Key, v.Pictures.Count)).Should().Equal(("blue", 25), ("green", 1));
    }

    [Fact]
    public void WhatIsNotTicked_MayChange()
    {
        var judged = Judge(Set(26, i => i == 7 ? With("brown_hair", ("blue_hair", 0.9)) : Mo), SetTraits.Eyes);

        Differ(judged).Should().BeEmpty();
        judged.Belongs.IsAnswered.Should().BeTrue();
    }

    // ---------- the clothes: one answer, and it is the one of the variety ----------

    [Theory]
    [InlineData("red_jacket")]
    [InlineData("")]
    public void OtherClothesThanTheCharacters_AreNamed(string outfit)
    {
        var judged = Judge(Set(20, i => [.. Mo, i == 3 ? ("blue_dress", 0.9) : ("red_jacket", 0.9)]), clothing: new ClothingAnswer(true, outfit));

        var finding = Differ(judged).Should().ContainSingle().Subject;
        (finding.Facts.Trait, finding.Facts.Says![0], finding.Facts.Sees![0]).Should().Be((SetTraits.Clothing, "red_jacket", "blue_dress"));
        judged.Variety.Axes.Single(a => a.Aspect == VarietyAspect.Outfit).IsSettled.Should().BeTrue();
    }

    [Fact]
    public void AJacketUnderACape_IsNoOtherOutfit() =>
        Differ(Judge(Set(20, i => i == 3 ? [.. Mo, ("cape", 0.9), ("red_jacket", 0.2)] : [.. Mo, ("red_jacket", 0.9)]), clothing: new ClothingAnswer(true, ""))).Should().BeEmpty();

    [Fact]
    public void ClothesThatMayChange_AreNotJudged() =>
        Differ(Judge(Set(20, i => [.. Mo, i == 3 ? ("blue_dress", 0.9) : ("red_jacket", 0.9)]), clothing: new ClothingAnswer(false, "red_jacket"))).Should().BeEmpty();

    // ---------- a style, a concept ----------

    [Fact]
    public void AStyle_HasOneLook_WithoutBeingAsked()
    {
        var judged = Judge(Set(20, i => i == 3 ? [("realistic", 0.9)] : i == 4 ? [("greyscale", 0.9)] : [("tree", 0.9)]), always: null, LoraKind.Style);

        judged.Belongs.Traits.Select(t => t.Trait).Should().Equal(SetTraits.DrawnAs, SetTraits.Colours);
        Differ(judged).Select(f => (f.Pictures[0], f.Facts.Trait, f.Facts.Sees![0])).Should().BeEquivalentTo([(Name(3), SetTraits.DrawnAs, "photo"), (Name(4), SetTraits.Colours, "black_and_white")]);
    }

    [Fact]
    public void AStyle_MayBeToldThatColoursChange() =>
        Differ(Judge(Set(20, i => i == 4 ? [("greyscale", 0.9)] : [("tree", 0.9)]), SetTraits.DrawnAs, LoraKind.Style)).Should().BeEmpty();

    private static (string, double)[] Lantern(int i) => [("1girl", 0.9), ("outdoors", 0.9), ("solo", 0.9), ("tree", 0.8), .. i == 3 ? Array.Empty<(string, double)>() : [("paper_lantern", 0.9)]];

    [Theory]
    [InlineData("paper lantern")]
    [InlineData("a Paper Lantern")]
    public void TheThingOfAConcept_IsProposedByItsTriggerWord(string trigger)
    {
        var judged = Judge(Set(18, Lantern), always: null, LoraKind.Concept, trigger: trigger);

        var finding = Differ(judged).Should().ContainSingle().Subject;
        (finding.Pictures[0], finding.Facts.Trait, finding.Facts.Word).Should().Be((Name(3), SetTraits.Thing, "paper_lantern"));
    }

    // Who is in it and where it is say nothing of the concept.
    [Fact]
    public void WhatNearlyAllShare_IsOffered_AndNotJudged()
    {
        var judged = Judge(Set(18, Lantern), always: null, LoraKind.Concept);

        judged.Belongs.Traits.Select(t => (t.Word, t.IsTicked)).Should().Equal(("tree", false), ("paper_lantern", false));
        Differ(judged).Should().BeEmpty();
    }

    [Fact]
    public void TheThingTheUserPicked_IsTheOne()
    {
        var judged = Judge(Set(18, Lantern), SetTraits.Thing, LoraKind.Concept, thing: "paper_lantern", trigger: "tree");

        judged.Belongs.Traits.Where(t => t.IsTicked).Select(t => t.Word).Should().Equal("paper_lantern");
        Differ(judged).Should().ContainSingle();
    }

    // One the tagger does not know any more, or that is in few of them: it stays there, to be taken back.
    [Fact]
    public void AThingThatIsInFew_StaysListed() =>
        Judge(Set(18, i => i == 3 ? Lantern(1) : Lantern(3)), SetTraits.Thing, LoraKind.Concept, thing: "paper_lantern").Belongs.Traits.Single(t => t.IsTicked).State.Should().Be(BelongsState.DiffersMuch);

    // ---------- "It's fine" ----------

    [Fact]
    public void ItsFine_IsAboutThisPictureAndThisTrait()
    {
        CheckFinding Of(string colour, string eyes = "green_eyes") => Differ(Judge(Set(26, i => i == 7 ? [("1girl", 0.95), ("upper_body", 0.8), (colour, 0.9), (eyes, 0.9)] : Mo))).Single(f => f.Facts.Trait == SetTraits.Eyes);

        Of("brown_hair").Fingerprint.Should().Be(Of("blue_hair").Fingerprint);
        Of("brown_hair").Fingerprint.Should().NotBe(Of("brown_hair", "red_eyes").Fingerprint);
        var two = Differ(Judge(Set(26, i => i == 7 ? [("1girl", 0.95), ("upper_body", 0.8), ("blue_hair", 0.9), ("green_eyes", 0.9)] : Mo)));
        two.Should().HaveCount(2);
        two.Select(f => f.Id).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void AnAnswerAboutACharacter_SaysNothingOfAStyle()
    {
        var settings = CheckSettings.Default with { Belongs = new Belonging(LoraKind.Character, SetTraits.Hair) };
        var judged = CheckRules.JudgeAll(Pictures(20), [], settings, LoraKind.Style, Set(20, i => i == 3 ? [("realistic", 0.9)] : [("tree", 0.9)]));

        Differ(judged).Should().ContainSingle().Which.Facts.Trait.Should().Be(SetTraits.DrawnAs);
    }

    // ---------- what the first review found ----------

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public void AThingThatIsInNoPicture_IsMissedInAll(int unclear)
    {
        var trait = Judge(Set(20, i => i < unclear ? [("tree", 0.9), ("paper_lantern", 0.2)] : [("tree", 0.9), ("paper_lantern", 0.01)]), SetTraits.Thing, LoraKind.Concept, thing: "paper_lantern").Belongs.Traits.Single(t => t.IsTicked);

        (trait.State, trait.Differ.Count).Should().Be((BelongsState.DiffersMuch, 20 - unclear));
    }

    // Its row goes from under the mouse else, and the next click is for another thing.
    [Fact]
    public void AThingThatIsUnticked_StaysInTheList()
    {
        string[] Things(SetTraits always) => [.. Judge(Set(20, _ => [("apple", 0.9), ("bench", 0.9), ("chair", 0.9), ("desk", 0.9), ("easel", 0.9)]), always, LoraKind.Concept, thing: "easel").Belongs.Traits.Select(t => t.Word!)];

        Things(SetTraits.Thing).Should().Equal("apple", "bench", "chair", "easel");
        Things(SetTraits.None).Should().Equal("apple", "bench", "chair", "easel");
    }

    // The right clothes would be the one fault.
    [Fact]
    public void AnAnswerAboutOtherClothes_DoesNotCount()
    {
        var judged = Judge(Set(20, i => [.. Mo, i == 3 ? ("red_jacket", 0.9) : ("blue_dress", 0.9)]), clothing: new ClothingAnswer(true, "red_jacket"));

        Trait(judged, SetTraits.Clothing).State.Should().Be(BelongsState.MayChange);
        Differ(judged).Should().BeEmpty();
    }

    // ---------- what the second review found ----------

    // The trigger names it, whatever else was clicked since.
    [Fact]
    public void WhatTheTriggerNames_StaysInTheList()
    {
        var judged = Judge(Set(20, _ => [("apple", 0.9), ("bench", 0.9), ("chair", 0.9), ("desk", 0.9), ("easel", 0.9)]), SetTraits.Thing, LoraKind.Concept, thing: "apple", trigger: "my easel");

        judged.Belongs.Traits.Select(t => t.Word).Should().Equal("apple", "bench", "chair", "easel");
        judged.Belongs.Traits.Where(t => t.IsTicked).Select(t => t.Word).Should().Equal("apple");
    }

    // Nobody has said that nothing belongs to it.
    [Fact]
    public void AnAnswerAboutOtherClothes_IsNoneAtAll()
    {
        Judge(Set(20, _ => [.. Mo, ("blue_dress", 0.9)]), always: null, clothing: new ClothingAnswer(true, "red_jacket")).Belongs.IsAnswered.Should().BeFalse();
        Judge(Set(20, _ => [.. Mo, ("red_jacket", 0.9)]), always: null, clothing: new ClothingAnswer(true, "red_jacket")).Belongs.IsAnswered.Should().BeTrue();
    }

    // The variety asked for an answer that counted here.
    [Theory]
    [InlineData(12, true)]
    [InlineData(6, false)]
    public void WhetherTheAnswerStillCounts_IsOneRule(int jackets, bool counts)
    {
        var judged = Judge(Set(20, i => i < jackets ? [.. Mo, ("blue_dress", 0.9), ("red_jacket", 0.9)] : [.. Mo, ("blue_dress", 0.9)]), clothing: new ClothingAnswer(true, "red_jacket"));

        (Trait(judged, SetTraits.Clothing).IsTicked, judged.Variety.Axes.Single(a => a.Aspect == VarietyAspect.Outfit).IsAsked).Should().Be((counts, !counts));
    }

    [Fact]
    public void WhatNobodyHasSaidAnythingOf_IsToldApart()
    {
        var settings = CheckSettings.Default with { Belongs = new Belonging(LoraKind.Character, SetTraits.Hair, MayChange: SetTraits.Eyes) };
        var judged = CheckRules.JudgeAll(Pictures(20), [], settings, LoraKind.Character, Set(20, _ => Mo));

        judged.Belongs.Traits.Where(t => t.IsSaid).Select(t => t.Trait).Should().Equal(SetTraits.Hair, SetTraits.Eyes);
    }

    // ---------- what the third review found ----------

    // Five of its six boxes are still open.
    [Fact]
    public void OneAnswer_IsNotAllOfThem()
    {
        BelongsReport Said(SetTraits may) => CheckRules.JudgeAll(Pictures(20), [], CheckSettings.Default with { Belongs = new Belonging(LoraKind.Character, SetTraits.None, MayChange: may) }, LoraKind.Character, Set(20, _ => Mo)).Belongs;

        Said(SetTraits.Hair).IsAnswered.Should().BeFalse();
        Said(Usual | SetTraits.Clothing | SetTraits.Accessories).IsAnswered.Should().BeTrue();
    }

    [Theory]
    [InlineData("red_jacket", false)]
    [InlineData("blue_dress", true)]
    public void ANoAboutOtherClothes_DoesNotCountEither(string outfit, bool counts)
    {
        var judged = Judge(Set(20, _ => [.. Mo, ("blue_dress", 0.9)]), clothing: new ClothingAnswer(false, outfit));

        (Trait(judged, SetTraits.Clothing).IsSaid, judged.Variety.Axes.Single(a => a.Aspect == VarietyAspect.Outfit).IsAsked).Should().Be((counts, !counts));
    }
}
