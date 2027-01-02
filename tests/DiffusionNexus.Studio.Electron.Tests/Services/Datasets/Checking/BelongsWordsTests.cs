using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Selection;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets.Checking;

/// <summary>What the check says of the picture that does not belong (#215).</summary>
public sealed class BelongsWordsTests : IDisposable
{
    private const SetTraits Usual = SetTraits.Hair | SetTraits.Eyes | SetTraits.Skin | SetTraits.Body;

    private static readonly DateTime Then = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private readonly DatasetFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private static string Name(int i) => $"{i:00}.png";

    private static string[] Mo(int i) => ["1girl", "brown_hair", "blue_eyes", new[] { "upper_body", "portrait" }[i % 2], new[] { "looking_at_viewer", "from_side" }[i % 2], new[] { "indoors", "outdoors", "white_background" }[i % 3], new[] { "red_jacket", "armor", "blue_dress" }[i % 3]];

    private static string[] But(string[] picture, string without, params string[] with) => [.. picture.Where(w => w != without), .. with];

    private (List<DatasetPictureItem> Items, CheckRecord Record, WordScores Scores) Set(int count, Func<int, string[]> seen, Belonging? belongs, string? trigger = "", ClothingAnswer? clothing = null)
    {
        List<DatasetPictureItem> items = [.. Enumerable.Range(0, count).Select(i => new DatasetPictureItem(
            new DatasetItem(new DatasetMedia(Name(i), _fixture.PathOf("set", Name(i)), false, 100, Then, null), $"number {i}", ImageRating.None, null), new DatasetMediaKeys(), new DatasetPreviews(_fixture.Previews)))];
        string[] words = [.. Enumerable.Range(0, count).SelectMany(seen).Distinct()];
        return (items, CheckRecord.Empty with
        {
            Settings = CheckSettings.Default with { Trigger = trigger, Belongs = belongs, Clothing = clothing },
            Pictures = items.ToDictionary(p => p.Key, _ => new PictureMeasure(100, Then, MeasureState.Measured, 1024, 1024, 1, 1, null, 0, 0, false)), IsComplete = true, History = [new CheckedOnce(Then, null, 0, 0, 0)]
        }, new WordScores(words, Enumerable.Range(0, count).ToDictionary(Name, i => (Half[])[.. words.Select(w => (Half)(seen(i).Contains(w) ? 0.9 : 0.01))])));
    }

    private const SetTraits All = SetTraits.Hair | SetTraits.Eyes | SetTraits.Skin | SetTraits.Body | SetTraits.Clothing | SetTraits.Accessories;

    private CheckView View(int count, Func<int, string[]> seen, SetTraits? always = Usual, LoraKind kind = LoraKind.Character, string? thing = null, string? trigger = "", ClothingAnswer? clothing = null)
    {
        var (items, record, scores) = Set(count, seen, always is { } said ? new Belonging(kind, said, thing, kind == LoraKind.Character ? All & ~said : SetTraits.None) : null, trigger, clothing);
        return CheckView.Of(record, items, kind, scores);
    }

    private static BelongsTrait Trait(CheckView view, SetTraits trait) => view.Belongs.Traits.Single(t => t.Trait == trait);

    private static CheckFinding Found(CheckView view) => view.Findings.Single(f => f.Group == CheckGroup.Belongs);

    [Fact]
    public void GreenEyesInOneOf26_AreSaidAsTheOwnerSaidThem()
    {
        var view = View(26, i => i == 7 ? But(Mo(i), "blue_eyes", "green_eyes") : Mo(i));

        CheckWords.Title(Found(view)).Should().Be("Eyes: green here, blue in 25 of 26");
        CheckWords.Why(Found(view)).Should().Be("You said the eyes always belong to this character.");
        CheckWords.Solution(Found(view), Solver.You).Should().Be(("You:", "take the picture out, or say that it is fine when Studio has seen it wrong."));
        RatingWords.Word(view).Should().Be("Fair");
        RatingWords.Why(view).Should().Be(("Held back by: 1 picture that does not belong.", "Eyes: blue in 25 of 26, but green in this one."));
        RatingWords.Help(view).Should().Be("Take it out, or say that it is fine when Studio has seen it wrong.");
        RatingWords.Small(view, RatingPart.Belongs).Should().Be("1 picture differs");
        BelongsWords.Says(Trait(view, SetTraits.Eyes)).Should().Be("1 differs: green");
        BelongsWords.Says(Trait(view, SetTraits.Hair)).Should().Be("The same in all");
        CheckWords.Verdict(view).Should().Be("Look at this picture first");
    }

    [Fact]
    public void SeveralThatDiffer_AreCounted()
    {
        var view = View(30, i => i switch { 7 => But(Mo(i), "brown_hair", "blue_hair"), 8 => But(Mo(i), "brown_hair", "pink_hair"), 9 => But(Mo(i), "blue_eyes", "red_eyes"), _ => Mo(i) });

        RatingWords.Why(view).Should().Be(("Held back by: 3 pictures that do not belong.", "Hair: brown in 28 of 30, but not in 2."));
        RatingWords.Help(view).Should().Be("Take them out, or untick what may change.");
        RatingWords.Small(view, RatingPart.Belongs).Should().Be("3 pictures differ");
        BelongsWords.Says(Trait(view, SetTraits.Hair)).Should().Be("2 differ: not brown");
    }

    [Fact]
    public void WhenManyDiffer_ThatIsOneThingToSay()
    {
        var view = View(20, i => i < 6 ? But(Mo(i), "brown_hair", "blue_hair") : Mo(i));

        CheckWords.Title(Found(view)).Should().Be("Hair: 6 of 20 differ");
        CheckWords.Why(Found(view)).Should().Be("With so many it may not belong to this character at all.");
        CheckWords.Solution(Found(view), Solver.You).Should().Be(("You:", "untick it under “Belongs together”, and nothing is looked for there. Or take the others out."));
        RatingWords.Why(view).Should().Be(("Held back by: what does not belong together.", "Hair: 6 of 20 are not brown."));
        RatingWords.Help(view).Should().Be("Take them out, or untick what may change.");
        RatingWords.Small(view, RatingPart.Belongs).Should().Be("Hair: many differ");
    }

    // Their colour is read by the light, so this is no fault of the set.
    [Fact]
    public void EyesThatDifferInMany_HoldNothingBack()
    {
        var view = View(20, i => i < 6 ? But(Mo(i), "blue_eyes", "green_eyes") : Mo(i), SetTraits.Eyes);

        Found(view).Weight.Should().Be(CheckWeight.Note);
        CheckWords.Why(Found(view)).Should().Be("The tagger reads the colour of eyes by the light and is often wrong, so look yourself.");
        CheckWords.Solution(Found(view), Solver.You).Should().BeNull("it is only a note");
        RatingWords.Small(view, RatingPart.Belongs).Should().Be("The tagger cannot tell");
        RatingWords.Word(view).Should().Be("Good");
    }

    [Fact]
    public void WithoutAnAnswer_ItIsAskedFor()
    {
        var view = View(26, Mo, always: null);

        RatingWords.Small(view, RatingPart.Belongs).Should().Be("Say what belongs to it");
        BelongsWords.Origin(view).Should().Be("Tick what always belongs to the character, and Studio looks for the picture that differs.");
        BelongsWords.Says(Trait(view, SetTraits.Hair)).Should().Be("Not said yet");
        RatingWords.Word(view).Should().Be("Good");
        RatingWords.Help(view).Should().Be("Nobody has said yet what always belongs to it. Tick it under “Belongs together”, and Studio looks for the picture that differs.");
        RatingWords.Help(View(26, Mo)).Should().StartWith("“Strong” needs the pictures compared too");
        RatingWords.Small(View(26, Mo, SetTraits.None), RatingPart.Belongs).Should().Be("Nothing always belongs to it");
        BelongsWords.Origin(View(26, Mo)).Should().Be("This is what the character always has. Captions written for a character leave it out.");
    }

    [Fact]
    public void WhatIsTheSame_IsSaid() => RatingWords.Small(View(26, Mo), RatingPart.Belongs).Should().Be("Nothing differs");

    [Fact]
    public void WithFewPictures_NobodyCanTell()
    {
        var view = View(9, Mo);

        BelongsWords.Says(Trait(view, SetTraits.Hair)).Should().Be("Too few to tell");
        RatingWords.Small(view, RatingPart.Belongs).Should().Be("Too few pictures to tell");
    }

    [Fact]
    public void AStyle()
    {
        var view = View(24, i => i == 5 ? ["realistic", "tree"] : ["tree"], always: null, LoraKind.Style);

        CheckWords.Title(Found(view)).Should().Be("Drawn as: a photo here, drawn in 23 of 24");
        CheckWords.Why(Found(view)).Should().Be("A style has one look, and the LoRA would learn two.");
        CheckWords.Solution(Found(view), Solver.You).Should().Be(("You:", "take the picture out, or say that it is fine when Studio has seen it wrong."));
        BelongsWords.Origin(view).Should().Be("A style has one look: these have to be the same in every picture.");
        CheckWords.Title(Found(View(24, i => i == 5 ? ["monochrome", "tree"] : ["tree"], always: null, LoraKind.Style))).Should().Be("Colours: black and white here, in colour in 23 of 24");
    }

    [Fact]
    public void TheThingOfAConcept()
    {
        var view = View(24, i => i == 5 ? ["1girl", "tree"] : ["1girl", "tree", "paper_lantern"], SetTraits.Thing, LoraKind.Concept, "paper_lantern");

        CheckWords.Title(Found(view)).Should().Be("Paper lantern: not to be seen here, but in 23 of 24");
        CheckWords.Why(Found(view)).Should().Be("What the LoRA is to learn has to be in every picture.");
        CheckWords.Solution(Found(view), Solver.You).Should().Be(("You:", "take the picture out, or say that it is fine when Studio has seen it wrong."));
        RatingWords.Why(view).What.Should().Be("Paper lantern: in 23 of 24, but not in this one.");
        BelongsWords.Says(view.Belongs.Traits.Single(t => t.IsTicked)).Should().Be("Not in 1 picture");
        view.Belongs.Traits.Select(BelongsWords.Name).Should().BeEquivalentTo("Tree", "Paper lantern");
        BelongsWords.Origin(view).Should().Be("The thing itself has to be in every picture. All else should change.");
        BelongsWords.Origin(View(24, _ => ["1girl", "tree"], always: null, LoraKind.Concept)).Should().Be("Tick what the LoRA is to learn. Studio lists what the tagger sees in nearly all pictures.");
        BelongsWords.Origin(View(24, _ => ["1girl"], always: null, LoraKind.Concept)).Should().Be("The tagger knows no word for a thing that is in nearly all pictures, so look yourself whether it is in each of them.");
    }

    [Fact]
    public void EveryValue_HasWords()
    {
        foreach (var (trait, key, name) in new[]
        {
            (SetTraits.Skin, "coloured", "Unusual"), (SetTraits.Body, "woman", "Woman"), (SetTraits.Accessories, "none", "None"), (SetTraits.Accessories, "glasses_and_hat", "Glasses and hat"), (SetTraits.DrawnAs, "photo", "Photo"),
            (SetTraits.Colours, "black_and_white", "Black and white"), (SetTraits.Thing, "not_seen", "Not seen"), (SetTraits.Clothing, "red_jacket", "Red jacket")
        }) BelongsWords.Value(trait, key).Should().Be(name);

        CheckFinding Of(SetTraits trait, string most, string here) => new(CheckKind.Differs, CheckWeight.Look, ["a.png"], false, "", new CheckFacts(Trait: trait, Says: [most], Sees: [here], Count: 19, Of: 20));
        CheckWords.Title(Of(SetTraits.Accessories, "none", "hat")).Should().Be("Accessories: a hat here, none in 19 of 20");
        CheckWords.Title(Of(SetTraits.Accessories, "glasses", "none")).Should().Be("Accessories: none here, glasses in 19 of 20");
        CheckWords.Title(Of(SetTraits.Skin, "light", "coloured")).Should().Be("Skin: unusual here, light in 19 of 20");
        CheckWords.Title(Of(SetTraits.Body, "woman", "man")).Should().Be("Body: a man here, a woman in 19 of 20");
        CheckWords.Title(Of(SetTraits.Clothing, "red_jacket", "blue_dress")).Should().Be("Clothing: blue dress here, red jacket in 19 of 20");
    }

    // ---------- its rows ----------

    [Fact]
    public void ThePictureHasARow_AndAFilter_AndIsInOrderWhenItIsFine()
    {
        var (items, record, scores) = Set(26, i => i == 7 ? But(Mo(i), "blue_eyes", "green_eyes") : Mo(i), new Belonging(LoraKind.Character, Usual));
        var view = CheckView.Of(record, items, LoraKind.Character, scores);

        var row = CheckRows.Of(view, CheckFilter.Belongs).Should().ContainSingle().Subject;
        (row.IsOfOnePicture, row.Pictures[0], row.HasCaptionBox).Should().Be((true, Name(7), false));
        CheckWords.Filter(CheckFilter.Belongs).Should().Be("Belongs");

        var fine = CheckView.Of(record with { Fine = new HashSet<string> { Found(view).Fingerprint } }, items, LoraKind.Character, scores);
        fine.Rating.Parts.Single(p => p.Part == RatingPart.Belongs).Level.Should().Be(DatasetLevel.Good);
        RatingWords.Small(fine, RatingPart.Belongs).Should().Be("What differs is fine");
        BelongsWords.Says(Trait(fine, SetTraits.Eyes), fine).Should().Be("1 differs, and is fine");

        // Its eyes cannot be seen any more, as far as the tagger tells: that is not "in order".
        items[7].Rating = ImageRating.Trash;
        CheckRows.Merge([row], CheckView.Of(record, items, LoraKind.Character, scores), items, CheckFilter.Belongs).Single().State.Should().Be(CheckRowState.Trash);
    }

    // "6 of 24 are not seen", "are not none": what fits a colour does not fit the others.
    [Fact]
    public void WhatManyDifferIn_IsSaidOfEachKind()
    {
        var lamp = View(24, i => i < 6 ? ["1girl", "tree"] : ["1girl", "tree", "paper_lantern"], SetTraits.Thing, LoraKind.Concept, "paper_lantern");
        CheckWords.Title(Found(lamp)).Should().Be("Paper lantern: not to be seen in 6 of 24");
        RatingWords.Why(lamp).What.Should().Be("Paper lantern: not to be seen in 6 of 24.");

        var hats = View(24, i => i < 6 ? [.. Mo(i), "hat"] : Mo(i), SetTraits.Accessories);
        CheckWords.Title(Found(hats)).Should().Be("Accessories: 6 of 24 differ");
        RatingWords.Why(hats).What.Should().Be("Accessories: 6 of 24 differ from the others.");

        var two = View(24, i => i < 2 ? [.. Mo(i), "hat"] : Mo(i), SetTraits.Accessories);
        BelongsWords.Says(Trait(two, SetTraits.Accessories)).Should().Be("2 differ");
    }

    // "Nothing differs" beside a bar that says "7 differ".
    [Fact]
    public void EyesThatDifferInMany_AreNotCalledTheSame()
    {
        var view = View(26, i => i < 7 ? [.. Mo(i).Where(w => !w.EndsWith("_eyes", StringComparison.Ordinal)), "green_eyes"] : Mo(0), SetTraits.Hair | SetTraits.Eyes);

        RatingWords.Small(view, RatingPart.Belongs).Should().Be("Look at the eyes yourself");
    }
}
