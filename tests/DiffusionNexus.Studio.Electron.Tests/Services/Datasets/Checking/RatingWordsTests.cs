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

    private DatasetPictureItem Item(int i, string caption) => new(
        new DatasetItem(new DatasetMedia(Name(i), _fixture.PathOf("set", Name(i)), false, 100, Then, null), caption, ImageRating.None), new DatasetMediaKeys(), new DatasetPreviews(_fixture.Previews));

    /// <summary>What the tagger sees in picture i. Null: it was not asked.</summary>
    private CheckView View(int count, Func<int, string[]>? seen, LoraKind kind = LoraKind.Character, bool? belongs = null, int blurred = 0, int uncaptioned = 0, bool isReadable = true, string caption = "sks, number ")
    {
        List<DatasetPictureItem> items = [.. Enumerable.Range(0, count).Select(i => Item(i, i < uncaptioned ? "" : $"{caption}{i}"))];
        var record = CheckRecord.Empty with
        {
            Settings = CheckSettings.Default with { Trigger = "sks", ClothingBelongs = belongs },
            Pictures = items.Select((item, i) => (item.Key, i)).ToDictionary(p => p.Key, p => new PictureMeasure(100, Then, isReadable ? MeasureState.Measured : MeasureState.Unreadable, 1024, 1024, p.i < blurred ? 0.1 : 1, 1, null, 0, 0, false)),
            IsComplete = true, History = [new CheckedOnce(Then, null, 0, 0, 0)]
        };
        if (seen is null) return CheckView.Of(record, items, kind);

        string[] words = [.. Enumerable.Range(0, count).SelectMany(seen).Distinct()];
        return CheckView.Of(record, items, kind, new WordScores(words, Enumerable.Range(0, count).ToDictionary(Name, i => (Half[])[.. words.Select(w => (Half)(seen(i).Contains(w) ? 0.9 : 0.01))])));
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
        RatingWords.Says(Of(true)).Should().Be("Belongs to the character");
        RatingWords.Says(Of(false)).Should().Be("Nearly always: red jacket");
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

        RatingWords.Says(view.Variety.Axes.Single(a => a.Aspect == VarietyAspect.Distance)).Should().Be(text);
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
            foreach (var kind in Enum.GetValues<LoraKind>()) RatingWords.Bring(aspect, [], kind).Should().EndWith(".");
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
}
