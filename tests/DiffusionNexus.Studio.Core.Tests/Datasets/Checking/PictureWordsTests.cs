using DiffusionNexus.Studio.Core.Datasets.Checking;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets.Checking;

/// <summary>What the tagger's words say beside the fit of a caption (#141): a wrong colour, writing in the picture, and what all pictures share.</summary>
public class PictureWordsTests
{
    private static readonly CheckSettings Decided = CheckSettings.Default with { Trigger = "mychar" };

    // Twelve pictures the tagger sees the same in, unless "seen" says otherwise.
    private static IReadOnlyList<CheckFinding> Judge(Func<int, string> caption, Func<int, (string Word, double Score)[]> seen, int count = 12)
    {
        List<CheckedPicture> pictures = [.. Enumerable.Range(1, count).Select(i => CheckRulesTests.Picture(i, caption(i)))];
        string[] words = [.. Enumerable.Range(1, count).SelectMany(i => seen(i).Select(s => s.Word)).Distinct()];
        var scores = new WordScores(words, pictures.ToDictionary(p => p.Name, p => words.Select(w => (Half)seen(pictures.IndexOf(p) + 1).FirstOrDefault(s => s.Word == w).Score).ToArray()));
        // What repeats (#199) has tests of its own.
        return [.. CheckRules.JudgeAll(pictures, [], Decided, LoraKind.Character, scores).Findings.Where(f => f.Kind != CheckKind.Repeats)];
    }

    private static string Plain(int i) => $"mychar, picture number {i} of the set.";

    // ---------- a wrong colour ----------

    [Theory]
    [InlineData("red hair", 0.09, 0.61, true)]
    [InlineData("red hair", 0.11, 0.61, false)]
    [InlineData("red hair", 0.09, 0.59, false)]
    [InlineData("long red, wavy hair", 0, 0.9, false)]
    [InlineData("long red wavy hair", 0, 0.9, true)]
    [InlineData("red dress and hair", 0, 0.9, false)]
    [InlineData("red eyes with hair", 0, 0.9, false)]
    [InlineData("red hair, and a doll with blonde hair", 0, 0.9, false)]
    [InlineData("a red hair ribbon", 0, 0.9, false)]
    [InlineData("a red hair-band", 0, 0.9, false)]
    [InlineData("two red hair ties", 0, 0.9, false)]
    [InlineData("red hair, a tie and a bow", 0, 0.9, true)]
    [InlineData("red hair tied back", 0, 0.9, true)]
    public void AColourThePictureDoesNotHave_IsNamed(string says, double own, double other, bool named)
    {
        var found = Judge(i => i == 3 ? $"mychar, {says}." : Plain(i), i => i == 3 ? [("red_hair", own), ("blonde_hair", other)] : [("red_hair", 0), ("blonde_hair", 0)]).Where(f => f.Kind != CheckKind.MixedStyle).ToList();

        if (!named)
        {
            found.Should().BeEmpty();
            return;
        }

        var finding = found.Should().ContainSingle().Subject;
        (finding.Kind, finding.Weight, finding.Group, finding.Pictures.Single()).Should().Be((CheckKind.WrongColour, CheckWeight.Note, CheckGroup.Caption, "03.png"));
        (finding.Facts.Says!.Single(), finding.Facts.Sees!.Single()).Should().Be(("red hair", "blonde hair"));
    }

    // What the tagger calls one, people call the other: nearly all it named wrong on real sets.
    [Theory]
    [InlineData("red", "brown", false)]
    [InlineData("brown", "red", false)]
    [InlineData("brown", "black", false)]
    [InlineData("blond", "white", false)]
    [InlineData("gray", "silver", false)]
    [InlineData("blue", "brown", true)]
    [InlineData("black", "blonde", true)]
    public void ColoursThatPeopleMixUp_AreNoFault(string says, string sees, bool named) =>
        Judge(i => i == 3 ? $"mychar, {says} hair." : Plain(i), i => [($"{says.Replace("blond", "blonde").Replace("gray", "grey")}_hair", 0), ($"{sees}_hair", i == 3 ? 0.9 : 0)])
            .Any(f => f.Kind == CheckKind.WrongColour).Should().Be(named);

    // ---------- writing ----------

    [Theory]
    [InlineData("watermark", 0.5, "mychar, on a street.", true)]
    [InlineData("watermark", 0.49, "mychar, on a street.", false)]
    [InlineData("twitter_username", 0.9, "mychar, on a street.", true)]
    [InlineData("english_text", 0.9, "mychar beside a poster with letters.", false)]
    [InlineData("signature", 0.9, "mychar, signed by the artist.", false)]
    [InlineData("tree", 0.9, "mychar, on a street.", false)]
    public void WritingInAPicture_IsNamed_UnlessTheCaptionSaysIt(string word, double score, string caption, bool named)
    {
        var found = Judge(i => i == 3 ? caption : Plain(i), i => [(word, i == 3 ? score : 0)]);

        found.Select(f => (f.Kind, f.Weight, f.Group, f.Pictures.Single())).Should().Equal(named ? [(CheckKind.Writing, CheckWeight.Note, CheckGroup.Picture, "03.png")] : []);
    }

    // Writing is in the picture, whatever is said of it.
    [Fact]
    public void WritingIsNamed_WithoutACaption() =>
        Judge(i => i == 3 ? "" : Plain(i), i => [("logo", i == 3 ? 0.9 : 0)]).Select(f => f.Kind).Should().BeEquivalentTo([CheckKind.NoCaption, CheckKind.Writing]);

    // ---------- what all of them share ----------

    [Theory]
    [InlineData(17, 0.35, 0, true)]
    [InlineData(16, 0.35, 0, false)]
    [InlineData(17, 0.34, 0, false)]
    [InlineData(20, 0.9, 4, true)]
    [InlineData(20, 0.9, 5, false)]
    public void WhatNearlyAllShare_AndNoCaptionSays_IsNamed(int seen, double score, int said, bool named)
    {
        var found = Judge(i => i <= said ? $"mychar, looks at the camera in picture {i}." : Plain(i), i => [("looking_at_viewer", i <= seen ? score : 0)], count: 20);

        if (!named)
        {
            found.Should().BeEmpty();
            return;
        }

        var finding = found.Should().ContainSingle().Subject;
        (finding.Kind, finding.Weight, finding.IsAboutSet, finding.Group, finding.Facts.Of).Should().Be((CheckKind.Shared, CheckWeight.Note, true, CheckGroup.Caption, 20));
        finding.Facts.Shared.Should().Equal(new SharedWord("looking_at_viewer", seen));
    }

    [Fact]
    public void WhatIsShared_IsOneFinding_WithTheStrongestOfEachKind() =>
        Judge(Plain, i => [("simple_background", 0.8), ("white_background", i == 1 ? 0 : 0.8), ("smile", 0.9), ("1girl", 0.9)]).Should().ContainSingle()
            .Which.Facts.Shared.Should().Equal(new SharedWord("simple_background", 12), new SharedWord("smile", 12));

    // A character that is trained with its word alone, or a set nobody has written captions for yet: that is said already.
    [Theory]
    [InlineData("mychar", CheckKind.SameCaptionOnAll)]
    [InlineData("", CheckKind.NoCaptions)]
    public void WithoutCaptionsOfTheirOwn_NothingIsShared(string caption, CheckKind only) =>
        Judge(_ => caption, _ => [("smile", 0.9)]).Select(f => f.Kind).Should().Equal(only);

    [Fact]
    public void WithFewPictures_NothingIsShared() => Judge(Plain, _ => [("smile", 0.9)], count: 9).Select(f => f.Kind).Should().Equal(CheckKind.FewPictures);

    [Fact]
    public void WithoutScores_NothingIsSaid()
    {
        List<CheckedPicture> pictures = [.. Enumerable.Range(1, 12).Select(i => CheckRulesTests.Picture(i))];

        var judged = CheckRules.JudgeAll(pictures, [], Decided, LoraKind.Character, null);

        judged.Findings.Should().BeEmpty();
        judged.Captions.Should().BeEmpty();
    }
}
