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
        int looked = int.MaxValue, int measured = int.MaxValue, bool isComplete = true, int inUse = 0, SamePair[]? pairs = null, IReadOnlySet<string>? fine = null)
    {
        List<DatasetPictureItem> items = [.. Enumerable.Range(0, count).Select(i => Item(i, i < uncaptioned ? "" : $"{caption}{i}", i < inUse))];
        var record = CheckRecord.Empty with
        {
            Settings = CheckSettings.Default with { Trigger = "sks", Clothing = belongs is { } said ? new ClothingAnswer(said, "red_jacket") : null },
            Pictures = items.Take(measured).Select((item, i) => (item.Key, i)).ToDictionary(p => p.Key, p => new PictureMeasure(100, Then, state, 1024, 1024, p.i < blurred ? 0.1 : 1, 1, null, 0, 0, false)),
            Pairs = pairs ?? [], Fine = fine ?? new HashSet<string>(), IsComplete = isComplete, History = [new CheckedOnce(Then, null, 0, 0, 0)]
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

        // What it says once that was ticked: BelongsWordsTests.
        RatingWords.Word(view).Should().Be("Good");
        RatingWords.Why(view).Should().Be(("", "Nothing holds it back."));
        RatingWords.Help(view).Should().Be("Nobody has said yet what always belongs to it. Tick it under “Belongs together”, and Studio looks for the picture that differs.");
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
    [InlineData(RatingPart.Belongs, "Say what belongs to it")]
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
            RatingWords.Bring(aspect, "", []).Should().EndWith(".");
        }
    }

    [Fact]
    public void WhatRepeats_IsARowWithASolution()
    {
        var finding = View(22, _ => Alike).Findings.Single(f => f.Kind == CheckKind.Repeats);

        CheckWords.Title(finding).Should().Be("22 of 22 pictures show the upper body");
        CheckWords.Why(finding).Should().Be("The LoRA takes what is always there for a part of its subject.");
        CheckWords.Solution(finding, Solver.You).Should().Be(("You:", "bring some from nearer and from further away."));
    }

    [Fact]
    public void TheFactsOfEachPart_AreThere()
    {
        var view = View(22, _ => Alike, blurred: 1, uncaptioned: 2);

        foreach (var part in new[] { RatingPart.Amount, RatingPart.Captions, RatingPart.Quality })
            RatingWords.Facts(view, part).Should().NotBeEmpty().And.OnlyContain(f => f.EndsWith("."));
        RatingWords.Facts(view, RatingPart.Quality).Should().Contain("1 picture is blurred, or was enlarged.");
        RatingWords.Facts(view, RatingPart.Captions).Should().Contain("2 pictures have no caption.");
        RatingWords.Facts(View(22, _ => Alike), RatingPart.Quality).Should().Equal("No picture is blurred, badly damaged, empty or too small.", "No picture is there twice.");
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
        var fine = View(24, Varied, blurred: 2, fine: view.Findings.Select(f => f.Fingerprint).ToHashSet());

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
        var view = View(24, i => [.. Varied(i).Where(w => w is not ("looking_at_viewer" or "from_side" or "from_behind")), i < 20 ? "looking_at_viewer" : "from_side"], belongs: false);

        RatingWords.Help(view).Should().Be("Bring some from behind.");
        CheckWords.Solution(view.Findings.Single(f => f.Kind == CheckKind.Repeats), Solver.You)!.Value.What.Should().Be("bring some from behind.");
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

    // ---------- what the second review found ----------

    // Nothing is nearer than a face.
    [Theory]
    [InlineData("portrait", "Bring some from further away.")]
    [InlineData("full_body", "Bring some from nearer.")]
    [InlineData("upper_body", "Bring some from nearer and from further away.")]
    public void TheHelpForTheDistance_AsksForWhatIsThereToBring(string distance, string help)
    {
        var view = View(24, i => [.. Varied(i).Where(w => w is not ("upper_body" or "full_body" or "portrait")), distance]);

        RatingWords.Help(view).Should().Be(help);
        CheckWords.Solution(view.Findings.Single(f => f.Kind == CheckKind.Repeats), Solver.You)!.Value.What.Should().Be($"b{help[1..]}");
    }

    [Theory]
    [InlineData("from_behind", "Bring some from the front and from the side.")]
    [InlineData("from_side", "Bring some from the front and from behind.")]
    [InlineData("looking_at_viewer", "Bring some from the side and from behind.")]
    public void TheHelpForTheView_NeverAsksForWhatRepeats(string seen, string help) =>
        RatingWords.Help(View(24, i => [.. Varied(i).Where(w => w is not ("looking_at_viewer" or "from_side" or "from_behind")), .. i < 4 ? Array.Empty<string>() : [seen]])).Should().Be(help);

    // He was told to bring more, and did.
    [Fact]
    public void AddedPictures_AreNoReasonToSayTooFew()
    {
        var view = View(11, null, measured: 5);

        RatingWords.Word(view).Should().Be("Not rated yet");
        RatingWords.Why(view).What.Should().StartWith("Only 5 of 11 pictures were looked at");
        RatingWords.Help(view).Should().StartWith("Check again");
    }

    [Fact]
    public void WhatNobodyLookedAt_IsSaidInEachPart()
    {
        var none = View(24, null, measured: 0);
        foreach (var part in new[] { RatingPart.Captions, RatingPart.Quality })
        {
            RatingWords.Small(none, part).Should().Be("Not looked at yet");
            RatingWords.Facts(none, part).Should().Equal("Nobody has looked at these pictures as they are now.");
        }

        var half = View(24, null, measured: 12);
        foreach (var part in new[] { RatingPart.Captions, RatingPart.Quality })
            RatingWords.Facts(half, part).Should().Contain("12 pictures were not looked at yet.").And.NotContain("No picture is there twice.");
    }

    [Fact]
    public void AStoppedCheck_IsTheReasonInEachPart()
    {
        var view = View(24, Varied, isComplete: false);

        foreach (var part in new[] { RatingPart.Amount, RatingPart.Variety, RatingPart.Captions, RatingPart.Quality }) RatingWords.Small(view, part).Should().Be("The check was stopped");
    }

    [Fact]
    public void AVideoDataset_IsNotRatedByItsFewPictures()
    {
        List<DatasetPictureItem> items = [Item(0, "sks, a robot"), .. Enumerable.Range(1, 9).Select(i => new DatasetPictureItem(
            new DatasetItem(new DatasetMedia($"{i}.mp4", _fixture.PathOf("set", $"{i}.mp4"), true, 100, Then, null), "", ImageRating.None, null), new DatasetMediaKeys(), new DatasetPreviews(_fixture.Previews)))];
        var record = CheckRecord.Empty with { Pictures = items.Take(1).ToDictionary(p => p.Key, _ => new PictureMeasure(100, Then, MeasureState.Measured, 1024, 1024, 1, 1, null, 0, 0, false)), IsComplete = true, History = [new CheckedOnce(Then, null, 0, 0, 0)] };

        var view = CheckView.Of(record, items, LoraKind.Character);

        RatingWords.Word(view).Should().Be("Not rated yet");
        RatingWords.Why(view).What.Should().Be("Most of them are videos, and only still pictures are rated.");

        RatingWords.Why(CheckView.Of(record, [.. items.Skip(1)], LoraKind.Character)).What.Should().Be("There are only videos in it, and only still pictures are rated.");
        items[0].Rating = ImageRating.Trash;
        RatingWords.Why(CheckView.Of(record, [items[0]], LoraKind.Character)).What.Should().Be("All its pictures are rated Trash.");
    }

    [Fact]
    public void One_IsSaidAsOne()
    {
        SamePair[] copies = [.. Enumerable.Range(1, 4).Select(i => new SamePair(Name(0), Name(i), SameHow.File))];
        var view = View(5, null, pairs: copies, belongs: null);
        RatingWords.Small(view, RatingPart.Amount).Should().Be("1 different one of 5");

        var unreadable = View(24, null, state: MeasureState.Unreadable);
        RatingWords.Small(unreadable, RatingPart.Amount).Should().Be("None can be read");
    }

    [Fact]
    public void CaptionsNobodyCompared_WereNotCompared() =>
        RatingWords.Facts(View(24, null), RatingPart.Captions).Should().Contain("24 captions were not compared with their pictures.");

    [Theory]
    [InlineData(10, 5, "Too few to tell")]
    [InlineData(30, 12, "Not known for most")]
    public void WhyAnAxisHasNoWord_IsRight(int count, int known, string says)
    {
        var view = View(count, i => i < known ? ["1girl", "upper_body"] : ["1girl"]);

        RatingWords.Says(view.Variety.Axes.Single(a => a.Aspect == VarietyAspect.Distance), LoraKind.Character).Should().Be(says);
    }

    [Fact]
    public void WhereNobodyIsInMostOfThem_ThatIsSaid()
    {
        var view = View(40, i => i < 12 ? Varied(i) : ["outdoors"]);

        RatingWords.Says(view.Variety.Axes.Single(a => a.Aspect == VarietyAspect.Distance), LoraKind.Character).Should().Be("Nobody is in most of them");
    }

    [Fact]
    public void OneCaptionForAll_LeadsToWhereTheyAreWritten() =>
        RatingWords.Help(Same()).Should().Be("Studio can write one for each, in the step Captions.");

    private CheckView Same()
    {
        List<DatasetPictureItem> items = [.. Enumerable.Range(0, 24).Select(i => Item(i, "sks, a robot on a hill"))];
        return CheckView.Of(CheckRecord.Empty with { Settings = CheckSettings.Default with { Trigger = "sks" }, Pictures = items.ToDictionary(p => p.Key, _ => new PictureMeasure(100, Then, MeasureState.Measured, 1024, 1024, 1, 1, null, 0, 0, false)), IsComplete = true, History = [new CheckedOnce(Then, null, 0, 0, 0)] }, items, LoraKind.Character);
    }

    // Distance and place both repeat in 20 of 24. Then two of the others are taken out: the distance is worse than the place, which repeats as before.
    [Fact]
    public void ARowThatStillRepeats_IsNotInOrder()
    {
        List<DatasetPictureItem> items = [.. Enumerable.Range(0, 24).Select(i => Item(i, $"sks, number {i}"))];
        string[] words = ["1girl", "upper_body", "portrait", "indoors", "outdoors"];
        var scores = new WordScores(words, items.Select((item, i) => (item, i)).ToDictionary(p => p.item.Key, p => (Half[])[(Half)0.9, (Half)(p.i < 20 ? 0.9 : 0), (Half)(p.i < 20 ? 0 : 0.9), (Half)(p.i is < 18 or > 21 ? 0.9 : 0), (Half)(p.i is < 18 or > 21 ? 0 : 0.9)]));
        var record = CheckRecord.Empty with { Settings = CheckSettings.Default with { Trigger = "sks" }, Pictures = items.ToDictionary(p => p.Key, _ => new PictureMeasure(100, Then, MeasureState.Measured, 1024, 1024, 1, 1, null, 0, 0, false)), IsComplete = true, History = [new CheckedOnce(Then, null, 0, 0, 0)] };
        var view = CheckView.Of(record, items, LoraKind.Character, scores);
        view.Findings.Count(f => f.Kind == CheckKind.Repeats).Should().Be(2);
        var rows = CheckRows.Of(view, CheckFilter.All);

        foreach (var i in new[] { 22, 23 }) items[i].Rating = ImageRating.Trash;
        view = CheckView.Of(record, items, LoraKind.Character, scores);
        view.Findings.Single(f => f.Kind == CheckKind.Repeats).Facts.Aspect.Should().Be(VarietyAspect.Distance);

        var place = CheckRows.Merge(rows, view, items, CheckFilter.All).Single(r => r.Findings[0].Finding.Facts.Aspect == VarietyAspect.Background);
        place.State.Should().Be(CheckRowState.StillRepeats);
        CheckWords.State(place.State).Should().Be("Still so, and something else matters more now");
    }

    [Fact]
    public void BareTriggerWords_AreANote_ThatSaysWhy()
    {
        var finding = new CheckFinding(CheckKind.SameCaption, CheckWeight.Note, ["a.png", "b.png"], true, "", new CheckFacts(Word: "sks", Count: 2));

        CheckWords.Title(finding).Should().Be("2 captions are only “sks”");
        CheckWords.Why(finding).Should().Be("Some train like that on purpose: everything in the pictures then belongs to that word.");
    }

    // It holds nothing back, but it is told (#201).
    [Fact]
    public void CaptionsWithoutTheTriggerWord_AreToldAsAFact()
    {
        var view = View(24, null, caption: "a robot, number ");

        RatingWords.Small(view, RatingPart.Captions).Should().Be("24 of 24 in order");
        RatingWords.Facts(view, RatingPart.Captions).Should().Contain("24 captions do not hold the trigger word. AI-Toolkit adds it by itself, unless it is a part of a longer word there.");
        RatingWords.Facts(View(24, null), RatingPart.Captions).Should().NotContain(f => f.Contains("trigger"));
    }

    // ---------- what the third review found ----------

    [Fact]
    public void WhereNoPictureIsAtFault_TheListDoesNotSayReady()
    {
        var asked = View(30, i => [.. Varied(i).Where(w => w is not ("red_jacket" or "armor" or "blue_dress")), "red_jacket"]);
        RatingWords.Word(asked).Should().Be("Fair");
        CheckWords.Verdict(asked).Should().Be("No single picture needs work");
        CheckWords.Empty(asked, CheckFilter.All).Should().Be("Nothing to fix here. What holds the set back is said above.");

        var good = View(24, Varied);
        CheckWords.Verdict(good).Should().Be("Ready, as far as it was checked");
        CheckWords.Empty(good, CheckFilter.All).Should().Be("Nothing to fix and nothing to look at.");
        CheckWords.Verdict(View(24, i => ["1girl", "upper_body", "looking_at_viewer", "indoors", "standing"], belongs: false)).Should().Be("Look at this first");
        CheckWords.Verdict(View(24, i => [.. Varied(i).Where(w => w is not ("looking_at_viewer" or "from_side" or "from_behind" or "indoors" or "outdoors" or "white_background")), "looking_at_viewer", "indoors"])).Should().Be("Look at these first");
        CheckWords.Empty(good, CheckFilter.Notes).Should().Be("Nothing here.");
    }

    [Fact]
    public void WhatRepeats_IsFineForTheListAlone()
    {
        var finding = View(22, _ => Alike).Findings.Single(f => f.Kind == CheckKind.Repeats);

        CheckWords.FineTip(finding).Should().Be("It leaves this list. The rating stays: the pictures are no different for it");
        CheckWords.FineTip(finding with { Kind = CheckKind.Soft }).Should().Be("It does not count any more, until the picture or its caption changes");
    }

    // 15 of 24 show the upper body, then 13 of 22: too few for a row, and still what holds it back.
    [Fact]
    public void ARepeatThatIsNoRowAnyMore_AndStillTheWorst_SaysThat()
    {
        List<DatasetPictureItem> items = [.. Enumerable.Range(0, 24).Select(i => Item(i, $"sks, number {i}"))];
        string[] words = ["1girl", "upper_body", "cowboy_shot"];
        var scores = new WordScores(words, items.Select((item, i) => (item, i)).ToDictionary(p => p.item.Key, p => (Half[])[(Half)0.9, (Half)(p.i < 15 ? 0.9 : 0), (Half)(p.i < 15 ? 0 : 0.9)]));
        var record = CheckRecord.Empty with { Pictures = items.ToDictionary(p => p.Key, _ => new PictureMeasure(100, Then, MeasureState.Measured, 1024, 1024, 1, 1, null, 0, 0, false)), IsComplete = true, History = [new CheckedOnce(Then, null, 0, 0, 0)] };
        var rows = CheckRows.Of(CheckView.Of(record, items, LoraKind.Character, scores), CheckFilter.Variety);
        rows.Should().ContainSingle();

        foreach (var i in new[] { 0, 1 }) items[i].Rating = ImageRating.Trash;
        var view = CheckView.Of(record, items, LoraKind.Character, scores);
        view.Findings.Should().NotContain(f => f.Kind == CheckKind.Repeats);

        var row = CheckRows.Merge(rows, view, items, CheckFilter.Variety).Single();
        CheckWords.State(row.State).Should().Be("Better, and still what holds it back");
    }

    [Fact]
    public void WhileTheTaggerLooks_ThatIsSaid()
    {
        var view = View(24, null);
        var run = new CheckRun(1, "x", CheckPhase.Reading, 3, 24, CheckEnd.None, null, null);

        RatingWords.Why(view, run).Should().Be(("", "The tagger is looking at what repeats in the pictures."));
        RatingWords.Help(view, run).Should().Be("The word comes when it is done.");
        RatingWords.Why(view, run with { End = CheckEnd.Stopped }).What.Should().StartWith("Nobody has looked");
    }

    [Fact]
    public void WhoSaidNoToTheClothes_IsNotAskedToSayYes() =>
        RatingWords.Help(View(24, i => [.. Varied(i).Where(w => w is not ("red_jacket" or "armor" or "blue_dress")), "red_jacket"], belongs: false)).Should().Be("Bring some with other clothes.");

    [Fact]
    public void AnAnswerAboutOtherClothes_IsNotThereToBeChanged()
    {
        VarietyAxis Outfit(CheckView view) => view.Variety.Axes.Single(a => a.Aspect == VarietyAspect.Outfit);

        var varied = View(24, Varied, belongs: true);
        RatingWords.HasAnswer(varied, Outfit(varied)).Should().Be(Outfit(varied).Top!.Key == "red_jacket");
        var other = View(24, i => [.. Varied(i).Where(w => w is not ("red_jacket" or "armor" or "blue_dress")), i < 14 ? "armor" : "blue_dress"], belongs: true);
        RatingWords.HasAnswer(other, Outfit(other)).Should().BeFalse();
        var said = View(24, _ => Alike, belongs: false);
        RatingWords.HasAnswer(said, Outfit(said)).Should().BeTrue();
    }

    [Fact]
    public void WhatCannotBeRead_IsNoDouble()
    {
        List<DatasetPictureItem> items = [.. Enumerable.Range(0, 24).Select(i => Item(i, $"sks, number {i}"))];
        var record = CheckRecord.Empty with { Pictures = items.Select((item, i) => (item, i)).ToDictionary(p => p.item.Key, p => new PictureMeasure(100, Then, p.i < 3 ? MeasureState.Unreadable : MeasureState.Measured, 1024, 1024, 1, 1, null, 0, 0, false)), IsComplete = true, History = [new CheckedOnce(Then, null, 0, 0, 0)] };

        RatingWords.Small(CheckView.Of(record, items, LoraKind.Character), RatingPart.Amount).Should().Be("21 of 24 can be read");
    }

    [Fact]
    public void TheNotesAndTheBox_NameOneNumber()
    {
        CheckWords.Why(View(9, null).Findings.Single(f => f.Kind == CheckKind.FewPictures)).Should().Be("Most LoRAs need 15 to 40, to learn what stays the same and what changes.");
        CheckWords.Why(new CheckFinding(CheckKind.NoCaption, CheckWeight.Fix, ["a.png"], false, "", new CheckFacts())).Should().Be("Without one the LoRA cannot tell what in this picture belongs to its subject.");
        RatingWords.Does(VarietyAspect.Subject, "thing").Should().Be("show things");
    }

    // 8 were checked, and 4 came after that.
    [Fact]
    public void TooFewWereLookedAt_IsNotTooFewPictures() =>
        CheckWords.LeftOut(View(12, null, measured: 8))[0].Should().Be("Captions can be compared as soon as 10 pictures were looked at.");

    // "Nothing was found" would not be true (#201).
    [Fact]
    public void ALackingTriggerWordTheUserCalledFine_IsNotNothing()
    {
        var view = View(24, null, caption: "a robot, number ");
        var fine = View(24, null, caption: "a robot, number ", fine: view.Findings.Select(f => f.Fingerprint).ToHashSet());

        RatingWords.Facts(fine, RatingPart.Captions).Should().Contain("What was found at the captions you called fine.").And.NotContain("Nothing was found at the captions.");
    }
}
