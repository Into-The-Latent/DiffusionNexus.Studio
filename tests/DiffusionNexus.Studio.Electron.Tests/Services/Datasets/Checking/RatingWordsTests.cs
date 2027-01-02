using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets.Checking;

/// <summary>What the rating says (#199, #200), from made pictures.</summary>
public sealed class RatingWordsTests : IDisposable
{
    private static readonly DateTime Then = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private readonly DatasetFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private static string Name(int i) => $"{i:00}.png";

    private DatasetPictureItem Item(int i, string caption, bool isInUse = false) => new(
        new DatasetItem(new DatasetMedia(Name(i), _fixture.PathOf("set", Name(i)), false, 100, Then, null), caption, ImageRating.None, isInUse ? "It is in use." : null), new DatasetMediaKeys(), new DatasetPreviews(_fixture.Previews));

    /// <param name="seen">What the tagger sees in picture i. Null: it was not asked.</param>
    /// <param name="looked">So many it has looked at.</param>
    /// <param name="measured">So many anybody has looked at.</param>
    /// <param name="inUse">So many captions cannot be read.</param>
    private CheckView View(int count, Func<int, string[]>? seen, LoraKind kind = LoraKind.Character, bool? belongs = null, int blurred = 0, int uncaptioned = 0, MeasureState state = MeasureState.Measured, string caption = "sks, number ",
        int looked = int.MaxValue, int measured = int.MaxValue, bool isComplete = true, int inUse = 0, SamePair[]? pairs = null)
    {
        List<DatasetPictureItem> items = [.. Enumerable.Range(0, count).Select(i => Item(i, i < uncaptioned ? "" : $"{caption}{i}", i < inUse))];
        var record = CheckRecord.Empty with
        {
            Settings = CheckSettings.Default with { Trigger = "sks", Clothing = belongs is { } said ? new ClothingAnswer(said, "red_jacket") : null },
            Pictures = items.Take(measured).Select((item, i) => (item.Key, i)).ToDictionary(p => p.Key, p => new PictureMeasure(100, Then, state, 1024, 1024, p.i < blurred ? 0.1 : 1, 1, null, 0, 0, false)),
            Pairs = pairs ?? [], IsComplete = isComplete, History = [new CheckedOnce(Then, null, 0, 0, 0)]
        };
        if (seen is null) return CheckView.Of(record, items, kind);

        string[] words = [.. Enumerable.Range(0, count).SelectMany(seen).Distinct()];
        return CheckView.Of(record, items, kind, new WordScores(words, Enumerable.Range(0, Math.Min(count, looked)).ToDictionary(Name, i => (Half[])[.. words.Select(w => (Half)(seen(i).Contains(w) ? 0.9 : 0.01))])));
    }

    private static readonly string[] Alike = ["1girl", "upper_body", "looking_at_viewer", "indoors", "red_jacket", "standing"];

    private static string[] Varied(int i) => ["1girl", new[] { "upper_body", "full_body", "portrait" }[i % 3], new[] { "looking_at_viewer", "from_side", "from_behind" }[(i + i / 3) % 3], new[] { "indoors", "outdoors", "white_background" }[i % 3], new[] { "red_jacket", "armor", "blue_dress" }[i % 3]];

    [Fact]
    public void PicturesThatLookAlike_SayWhatRepeats_AndWhatHelps()
    {
        var view = View(22, _ => Alike, belongs: false);

        RatingWords.Word(view).Should().Be("Weak");
        RatingWords.Why(view).Should().Be(("Held back by: variety.", "22 of 22 show the upper body, 22 of 22 wear the same: red jacket."));
        RatingWords.Help(view).Should().Be("Bring some from nearer and from further away.");
    }

    [Fact]
    public void GapsAlone_AreSaidAsGaps()
    {
        // Varied in all but the distance, and there nothing repeats: 12 and 9 of 21.
        var view = View(21, i => [.. Varied(i).Where(w => w is not ("upper_body" or "full_body" or "portrait")), i < 12 ? "upper_body" : "cowboy_shot"]);

        RatingWords.Word(view).Should().Be("Fair");
        RatingWords.Why(view).What.Should().Be("12 of 21 show the upper body. None shows the face close up or the whole figure.");
        RatingWords.Help(view).Should().Be("Bring some from nearer and from further away.");
    }

    [Fact]
    public void WhatHoldsNothingBack_SaysWhatIsMissingForStrong()
    {
        var view = View(24, Varied);

        RatingWords.Word(view).Should().Be("Good");
        RatingWords.Why(view).Should().Be(("", "Nothing holds it back."));
        RatingWords.Help(view).Should().Be("“Strong” needs the pictures compared too: whether all show the same character. Studio cannot do that yet.");
    }

    [Fact]
    public void Captions_Pictures_AndTheAmount_HaveTheirOwnWords()
    {
        RatingWords.Why(View(24, Varied, uncaptioned: 6)).Should().Be(("Held back by: captions.", "6 of 24 are missing, or do not seem right."));
        RatingWords.Why(View(24, Varied, uncaptioned: 1)).What.Should().Be("1 of 24 is missing, or does not seem right.");
        RatingWords.Why(View(24, Varied, uncaptioned: 24)).Should().Be(("Held back by: captions.", "No picture has one."));
        RatingWords.Why(View(24, Varied, blurred: 6)).Should().Be(("Held back by: picture quality.", "6 of 24 pictures have a fault."));
        RatingWords.Why(View(8, null)).Should().Be(("Held back by: the amount.", "There are only 8 different pictures."));
        RatingWords.Help(View(8, null)).Should().Be("Most LoRAs need 15 to 40 different ones.");
    }

    [Fact]
    public void WithoutTheTagger_ThereIsNoWord_AndItSaysWhy()
    {
        var view = View(24, null);

        RatingWords.Word(view).Should().Be("Not rated yet");
        RatingWords.Why(view).What.Should().Be("Nobody has looked at what repeats in the pictures, and a word without that would say too much.");
        RatingWords.Small(view, RatingPart.Variety).Should().Be("Not looked at yet");
        RatingWords.Small(View(8, null), RatingPart.Variety).Should().Be("Too few pictures to tell");

        // It has looked, and knows nothing of it.
        var unknown = View(24, _ => ["something"]);
        RatingWords.Small(unknown, RatingPart.Variety).Should().Be("The tagger cannot tell");
        RatingWords.Why(unknown).What.Should().Be("The tagger cannot tell enough about these pictures, and a word without that would say too much.");
    }

    [Theory]
    [InlineData(RatingPart.Amount, "22 pictures")]
    [InlineData(RatingPart.Variety, "Too much is the same")]
    [InlineData(RatingPart.Belongs, "Studio cannot tell yet")]
    [InlineData(RatingPart.Captions, "20 of 22 in order")]
    [InlineData(RatingPart.Quality, "21 of 22 in order")]
    public void EachPart_SaysItsReason(RatingPart part, string text) => RatingWords.Small(View(22, _ => Alike, belongs: false, blurred: 1, uncaptioned: 2), part).Should().Be(text);

    [Fact]
    public void TheClothes_AreAskedAbout_AndThenSettled()
    {
        VarietyAxis Of(bool? belongs) => View(22, _ => Alike, belongs: belongs).Variety.Axes.Single(a => a.Aspect == VarietyAspect.Outfit);

        Of(null).IsAsked.Should().BeTrue();
        RatingWords.Says(Of(true), LoraKind.Character).Should().Be("Belongs to the character");
        RatingWords.Says(Of(false), LoraKind.Character).Should().Be("Nearly always: red jacket");
    }

    public static TheoryData<LoraKind, int, string> Said => new()
    {
        { LoraKind.Character, 20, "Nearly always: upper body" }, { LoraKind.Character, 15, "No face close up, no whole figure" }, { LoraKind.Style, 9, "Not known for most" }, { LoraKind.Style, 15, "Mostly: upper body" }
    };

    [Theory]
    [MemberData(nameof(Said))]
    public void AnAxis_IsSaidInAFewWords(LoraKind kind, int known, string text)
    {
        var view = View(20, i => i < known ? ["1girl", "upper_body"] : known == 9 ? ["1girl"] : ["1girl", kind == LoraKind.Style ? "portrait" : "cowboy_shot"], kind);

        RatingWords.Says(view.Variety.Axes.Single(a => a.Aspect == VarietyAspect.Distance), kind).Should().Be(text);
    }

    // Every key the rules can give has words: one that is new must not reach the screen as it is.
    [Fact]
    public void EveryKey_HasWords()
    {
        foreach (var (aspect, key) in PictureTraits.Keys)
        {
            var (value, sentence) = (RatingWords.Value(aspect, key), RatingWords.Does(aspect, key));
            value.Should().NotBeNullOrWhiteSpace().And.NotContain("_");
            char.IsUpper(value[0]).Should().BeTrue();
            sentence.Should().NotBeNullOrWhiteSpace().And.NotContain("_").And.NotEndWith(".");
        }

        foreach (var aspect in Enum.GetValues<VarietyAspect>())
        {
            RatingWords.Aspect(aspect, LoraKind.Character).Should().NotBeNullOrWhiteSpace();
            RatingWords.Bring(aspect, []).Should().EndWith(".");
        }
    }

    [Fact]
    public void WhatRepeats_IsARowWithASolution()
    {
        var finding = View(22, _ => Alike).Findings.Single(f => f.Kind == CheckKind.Repeats);

        CheckWords.Title(finding).Should().Be("22 of 22 pictures show the upper body");
        CheckWords.Why(finding).Should().Be("The LoRA takes what is always there for a part of its subject. Bring some from nearer and from further away.");
    }

    [Fact]
    public void TheFactsOfEachPart_AreThere()
    {
        var view = View(22, _ => Alike, blurred: 1, uncaptioned: 2);

        foreach (var part in new[] { RatingPart.Amount, RatingPart.Belongs, RatingPart.Captions, RatingPart.Quality })
            RatingWords.Facts(view, part).Should().NotBeEmpty().And.OnlyContain(f => f.EndsWith("."));
        RatingWords.Facts(view, RatingPart.Quality).Should().Contain("1 picture is blurred, or was enlarged.");
        RatingWords.Facts(view, RatingPart.Captions).Should().Contain("2 pictures have no caption.");
        RatingWords.Facts(View(22, _ => Alike), RatingPart.Quality).Should().Equal("No picture is blurred, damaged, empty or too small.", "No picture is there twice.");
    }

    // ---------- review round 1 ----------

    private static string[] InOneOutfit(int i) => [.. Varied(i).Where(w => w is not ("red_jacket" or "armor" or "blue_dress")), "red_jacket"];

    // Most sets of a character are like this, and the page said "Held back by: variety." and nothing more.
    [Fact]
    public void TheOpenQuestionAboutTheClothes_IsTheReason_WhenItHoldsTheSetBack()
    {
        var view = View(24, InOneOutfit);

        RatingWords.Word(view).Should().Be("Fair");
        RatingWords.Why(view).Should().Be(("Held back by: variety.", "24 of 24 wear the same: red jacket."));
        RatingWords.Help(view).Should().Be("Say in the step Check whether the clothes belong to the character.");

        // Another one that holds it back as much comes first, and the question is not forgotten.
        var two = View(24, i => [.. InOneOutfit(i).Where(w => w is not ("indoors" or "outdoors" or "white_background")), "indoors"]);
        RatingWords.Why(two).What.Should().Be("24 of 24 are inside, 24 of 24 wear the same: red jacket.");
        RatingWords.Help(two).Should().Be("Bring some from another place. 5 or 6 are enough. Say in the step Check whether the clothes belong to the character.");
    }

    [Fact]
    public void AStoppedCheck_SaysHowMuchWasLookedAt_NotThatThereIsTooLittle()
    {
        var view = View(40, Varied, looked: 8, measured: 8, isComplete: false);

        RatingWords.Word(view).Should().Be("Not rated yet");
        RatingWords.Why(view).Should().Be(("", "Only 8 of 40 pictures were looked at, and a word without the others would say too much."));
        RatingWords.Help(view).Should().Be("Check again: what was looked at already is not looked at twice.");
        RatingWords.Small(view, RatingPart.Amount).Should().Be("8 of 40 looked at");
        RatingWords.Facts(view, RatingPart.Amount).Should().Contain("32 were not looked at yet, and are not counted.");

        var compared = View(40, Varied, isComplete: false);
        RatingWords.Why(compared).What.Should().Be("The check was stopped before all pictures were compared with each other, and a word without that would say too much.");
        RatingWords.Facts(compared, RatingPart.Quality).Should().Contain("Not all pictures were compared with each other.").And.NotContain("No picture is there twice.");
    }

    [Fact]
    public void ATaggerThatHasSeenSome_IsNotSaidToHaveSeenNone()
    {
        var view = View(40, Varied, looked: 12);

        RatingWords.Word(view).Should().Be("Not rated yet");
        RatingWords.Why(view).What.Should().Be("The tagger has looked at 12 of 40 pictures, and a word without the others would say too much.");
        RatingWords.Small(view, RatingPart.Variety).Should().Be("12 of 40 looked at");

        // One it cannot open changes nothing.
        RatingWords.Word(View(24, Varied, looked: 23)).Should().Be("Good");
    }

    [Fact]
    public void CaptionsThatCannotBeRead_AreNotInOrder()
    {
        var all = View(24, Varied, inUse: 24);
        RatingWords.Word(all).Should().Be("Not rated yet");
        RatingWords.Why(all).What.Should().Be("24 of 24 captions cannot be read right now, and a word without them would say too much.");
        RatingWords.Small(all, RatingPart.Captions).Should().Be("None can be read");
        RatingWords.Facts(all, RatingPart.Captions).Should().Equal("24 captions cannot be read right now.");

        var most = View(24, Varied, inUse: 20);
        RatingWords.Word(most).Should().Be("Not rated yet");
        RatingWords.Small(most, RatingPart.Captions).Should().Be("4 of 4 in order");
        RatingWords.Facts(most, RatingPart.Captions).Should().Contain("20 captions cannot be read right now.");
    }

    [Fact]
    public void WithoutAStillPicture_NothingIsSaidToBeFine()
    {
        var view = View(12, null, state: MeasureState.Animated);

        RatingWords.Why(view).What.Should().Be("There is no still picture in it, and only these are rated.");
        RatingWords.Help(view).Should().BeEmpty();
        foreach (var part in new[] { RatingPart.Amount, RatingPart.Variety, RatingPart.Captions, RatingPart.Quality }) RatingWords.Small(view, part).Should().Be("No still picture");
        foreach (var part in new[] { RatingPart.Captions, RatingPart.Quality }) RatingWords.Facts(view, part).Should().Equal("There is no still picture in it.");
        RatingWords.Why(View(0, null)).What.Should().Be("There is no picture in it.");
    }

    [Fact]
    public void WhatTheUserCalledFine_IsNotSaidToBeAbsent()
    {
        var view = View(24, Varied, blurred: 2);
        var fine = view with { Record = view.Record with { Fine = view.Findings.Select(f => f.Fingerprint).ToHashSet() } };

        RatingWords.Facts(fine, RatingPart.Quality).Should().Equal("What was found at the pictures you called fine.", "No picture is there twice.");
    }

    [Fact]
    public void OfThePicturesThatCanBeTold_TheShareIsSaid()
    {
        string[] Seen(int i) => [.. Varied(i).Where(w => w is not ("looking_at_viewer" or "from_side" or "from_behind")), .. i < 12 ? new[] { "looking_at_viewer" } : []];
        var view = View(24, Seen);

        RatingWords.Why(view).What.Should().Be("12 of the 12 that can be told are from the front.");
        RatingWords.Says(view.Variety.Axes.Single(a => a.Aspect == VarietyAspect.View), LoraKind.Character).Should().Be("Mostly: front");
    }

    [Fact]
    public void AConceptItself_IsNoFault_AndSaysSo()
    {
        var view = View(24, i => ["car", "no_humans", new[] { "indoors", "outdoors", "white_background" }[i % 3], new[] { "day", "night", "sunset" }[i % 3]], LoraKind.Concept);

        RatingWords.Word(view).Should().Be("Good");
        RatingWords.Says(view.Variety.Axes.Single(a => a.Aspect == VarietyAspect.Subject), LoraKind.Concept).Should().Be("May be the concept itself");
    }

    [Fact]
    public void TheRow_AsksForWhatTheBoxAsksFor()
    {
        var view = View(24, i => [.. Varied(i).Where(w => w is not ("looking_at_viewer" or "from_side" or "from_behind")), i < 20 ? "looking_at_viewer" : "from_side"], belongs: true);

        RatingWords.Help(view).Should().Be("Bring some from behind.");
        CheckWords.Why(view.Findings.Single(f => f.Kind == CheckKind.Repeats)).Should().EndWith("Bring some from behind.");
    }

    [Fact]
    public void OnePictureThreeTimes_IsTwoTooMany()
    {
        var view = View(8, null, pairs: [new("00.png", "01.png", SameHow.File), new("01.png", "02.png", SameHow.File)]);

        RatingWords.Why(view).Should().Be(("Held back by: picture quality.", "2 of 8 pictures are there already."));
        RatingWords.Help(view).Should().Be("Take them out. The step Check lists each.");
        RatingWords.Small(view, RatingPart.Quality).Should().Be("6 of 8 in order");
        RatingWords.Facts(view, RatingPart.Amount).Should().Contain("2 more are copies of others, and are not counted.");
    }

    [Theory]
    [InlineData("nude", "are nude")]
    [InlineData("completely_nude", "are nude")]
    [InlineData("topless", "are topless")]
    [InlineData("red_jacket", "wear the same: red jacket")]
    public void WhoWearsNothing_WearsNotTheSame(string key, string text) => RatingWords.Does(VarietyAspect.Outfit, key).Should().Be(text);
}
