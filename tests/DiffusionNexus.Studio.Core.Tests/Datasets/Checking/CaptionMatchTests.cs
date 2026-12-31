using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Tests.Logging;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets.Checking;

/// <summary>Whether a caption is about its picture (#141), from made scores: each picture has four words of its own that the tagger is sure of.</summary>
public class CaptionMatchTests
{
    private const int Own = 4;

    // Letters alone, and no plural: "aao", "abo", …
    private static string Word(int picture, int number) => $"{(char)('a' + picture / 26)}{(char)('a' + picture % 26)}{(char)('b' + number)}o";

    private static string CaptionOf(int picture) => string.Join(", ", Enumerable.Range(0, Own).Select(k => Word(picture, k)));

    private static List<CheckedPicture> Pictures(int count, Func<int, string?> caption) => [.. Enumerable.Range(0, count).Select(i => CheckRulesTests.Picture(i, caption(i)) with { Caption = caption(i) })];

    private static string Name(int picture) => $"{picture:00}.png";

    // What picture i shows is what "shows" says it is: the words of that number.
    private static WordScores Scores(int count, int of, Func<int, int> shows)
    {
        string[] words = [.. Enumerable.Range(0, of).SelectMany(i => Enumerable.Range(0, Own).Select(k => Word(i, k)))];
        return new WordScores(words, Enumerable.Range(0, count).ToDictionary(Name, i => words.Select((_, w) => (Half)(w / Own == shows(i) ? 0.9 : 0.02)).ToArray()));
    }

    private static WordScores Scores(int count) => Scores(count, count, i => i);

    private static IReadOnlyList<CaptionJudgement> Judge(IReadOnlyList<CheckedPicture> pictures, WordScores scores, params SamePair[] pairs) => CaptionMatch.Judge(pictures, scores, pairs, "mychar");

    [Fact]
    public void ACaptionOfItsOwnPicture_Fits() =>
        Judge(Pictures(12, CaptionOf), Scores(12)).Should().HaveCount(12).And.OnlyContain(j => j.Fit == CaptionFit.Fits);

    [Fact]
    public void TwoThatWereSwapped_AreWrong_AndSaidWhy()
    {
        var judged = Judge(Pictures(12, i => CaptionOf(i switch { 0 => 1, 1 => 0, _ => i })), Scores(12));

        judged.Where(j => j.Fit != CaptionFit.Fits).Select(j => (j.Picture, j.Fit)).Should().Equal((Name(0), CaptionFit.Wrong), (Name(1), CaptionFit.Wrong));
        judged[0].Says.Should().HaveCount(3).And.BeSubsetOf(Enumerable.Range(0, Own).Select(k => Word(1, k)));
        judged[0].Sees.Should().HaveCount(3).And.BeSubsetOf(Enumerable.Range(0, Own).Select(k => Word(0, k)));
    }

    // The old check said "Ready" to this one.
    [Fact]
    public void TenOf37OnTheWrongPicture_AreNotReady()
    {
        var pictures = Pictures(37, i => CaptionOf(i < 10 ? (i + 1) % 10 : i));

        var found = CheckRules.JudgeAll(pictures, [], CheckSettings.Default with { Trigger = "" }, LoraKind.Character, Scores(37)).Findings;

        found.Where(f => f.Kind == CheckKind.WrongCaption && f.Weight == CheckWeight.Look).Select(f => f.Pictures.Single()).Should().Equal(Enumerable.Range(0, 10).Select(Name));
        var summary = CheckSummary.Of(pictures, found, new HashSet<string>(), everythingWasChecked: true);
        (summary.Verdict, summary.Number).Should().Be((CheckVerdict.LookFirst, 72));
    }

    [Theory]
    [InlineData(9, 0)]
    [InlineData(10, 10)]
    public void WithFewPictures_NoCaptionIsJudged(int pictures, int judged) => Judge(Pictures(pictures, CaptionOf), Scores(pictures)).Should().HaveCount(judged);

    [Fact]
    public void WhatHasTooFewKnownWords_CannotBeJudged()
    {
        var judged = Judge(Pictures(12, i => i switch { 0 => "девушка в красном платье", 1 => $"{Word(1, 0)} and {Word(1, 1)}", 2 => "mychar", _ => CaptionOf(i) }), Scores(12));

        judged.Take(3).Select(j => j.Fit).Should().AllBeEquivalentTo(CaptionFit.CannotSay);
        judged.Skip(3).Should().OnlyContain(j => j.Fit == CaptionFit.Fits);
    }

    // The caption of quite another dataset: no picture here has any of its words, so there is nothing to compare, and it is wrong all the same.
    [Theory]
    [InlineData(4, 0.002, CaptionFit.Wrong)]
    [InlineData(4, 0.004, CaptionFit.Wrong)]
    [InlineData(4, 0.007, CaptionFit.CannotSay)]
    [InlineData(4, 0.05, CaptionFit.CannotSay)]
    [InlineData(3, 0.002, CaptionFit.CannotSay)]
    public void OneWhoseWordsAreInNoPicture_IsWrong_WhenThereAreEnoughOfThem(int words, double score, CaptionFit fit)
    {
        var known = Scores(12);
        string[] others = ["long_hair", "smile", "bed", "dress"];
        var scores = new WordScores([.. known.Words, .. others], Enumerable.Range(0, 12).ToDictionary(Name, i => (Half[])[.. known.Of(Name(i))!, .. others.Select(_ => (Half)score)]));

        var judged = Judge(Pictures(12, i => i != 3 ? CaptionOf(i) : words == 4 ? "a smile, long hair, on a bed, dress" : "a smile, long hair, on a bed"), scores);

        judged[3].Fit.Should().Be(fit);
        judged[3].Says.Should().Equal(fit == CaptionFit.Wrong ? ["long hair", "smile", "bed"] : []);
        judged[3].Sees.Should().HaveCount(fit == CaptionFit.Wrong ? 3 : 0);
        judged.Where((_, i) => i != 3).Should().OnlyContain(j => j.Fit == CaptionFit.Fits);
    }

    // Review round 2: what counts is what the caption says, not how many of the tagger's words are in it.
    [Theory]
    [InlineData("a girl", CaptionFit.CannotSay)]
    [InlineData("a girl with blue eyes and white hair", CaptionFit.CannotSay)]
    [InlineData("a girl with blue eyes and white hair on a bed", CaptionFit.Wrong)]
    [InlineData("1girl, blue eyes, white hair, holding a hat", CaptionFit.Wrong)]
    [InlineData("The hat is blue. Eyes of a girl; white, hair", CaptionFit.CannotSay)]
    public void OnlyWhatStandsTogether_IsOneThingSaid(string caption, CaptionFit fit)
    {
        var known = Scores(12);
        string[] others = ["1girl", "2girls", "3girls", "4girls", "5girls", "6+girls", "blue_eyes", "white_hair", "blue_hair", "white_eyes", "bed", "holding_hat"];
        var scores = new WordScores([.. known.Words, .. others], Enumerable.Range(0, 12).ToDictionary(Name, i => (Half[])[.. known.Of(Name(i))!, .. others.Select(_ => (Half)0.002)]));

        var judged = Judge(Pictures(12, i => i == 3 ? caption : CaptionOf(i)), scores)[3];

        judged.Fit.Should().Be(fit);
        judged.Says.Should().NotContain("blue hair").And.NotContain("white eyes").And.HaveCount(fit == CaptionFit.Wrong ? 3 : 0);
    }

    [Fact]
    public void ACaptionThatFitsOthersBetter_IsNotSaidToSayWhatItDoesNot()
    {
        var known = Scores(12);
        string[] others = ["blue_eyes", "white_hair", "blue_hair"];
        var scores = new WordScores([.. known.Words, .. others], Enumerable.Range(0, 12).ToDictionary(Name, i => (Half[])
            [.. known.Of(Name(i))!, (Half)(i == 0 ? 0.9 : 0.02), (Half)(i == 0 ? 0.9 : 0.02), (Half)(i == 0 ? 0.3 : 0.001)]));

        var judged = Judge(Pictures(12, i => i == 1 ? $"{Word(0, 0)}, {Word(0, 1)}, {Word(0, 2)}, blue eyes and white hair" : CaptionOf(i)), scores)[1];

        judged.Fit.Should().Be(CaptionFit.Wrong);
        judged.Says.Should().NotBeEmpty().And.NotContain("blue hair");
    }

    // One of them is in the picture: it may well be about it.
    [Fact]
    public void OneWithAWordThatIsInItsPicture_IsNotCalledWrongForTheOthers()
    {
        var known = Scores(12);
        string[] others = ["smile", "bed", "dress", "hat"];
        var scores = new WordScores([.. known.Words, .. others], Enumerable.Range(0, 12).ToDictionary(Name, i => (Half[])[.. known.Of(Name(i))!, .. others.Select(_ => (Half)0.002)]));

        Judge(Pictures(12, i => i == 3 ? $"{Word(3, 0)}, smile, bed, dress, hat" : CaptionOf(i)), scores)[3].Fit.Should().Be(CaptionFit.CannotSay);
    }

    [Fact]
    public void WhatIsNoCaption_OrHasNoScores_IsLeftOut()
    {
        var pictures = Pictures(16, i => i switch { 0 => "", 1 => null, 2 => "I'm sorry, I can't help with that.", _ => CaptionOf(i) });
        pictures[3] = pictures[3] with { Measure = null };
        var all = Scores(16);
        var scores = new WordScores(all.Words, Enumerable.Range(0, 15).ToDictionary(Name, i => all.Of(Name(i))!));

        Judge(pictures, scores).Select(j => j.Picture).Should().Equal(Enumerable.Range(4, 11).Select(Name));
    }

    // The caption of one of them fits the others just as well.
    [Fact]
    public void TheSamePictureAgain_IsNoneOfTheOthers()
    {
        var (pictures, scores) = (Pictures(12, i => CaptionOf(i < 4 ? 0 : i)), Scores(12, 12, i => i < 4 ? 0 : i));

        Judge(pictures, scores)[0].Fit.Should().NotBe(CaptionFit.Fits);
        Judge(pictures, scores, new(Name(0), Name(1), SameHow.File), new(Name(2), Name(0), SameHow.Mirrored), new(Name(3), Name(0), SameHow.Crop))[0].Fit.Should().Be(CaptionFit.Fits);
    }

    [Theory]
    [InlineData("Two dogs, near the bodies of ladies", "body dog lady near of the two")]
    [InlineData("A t-shirt and a dress.", "a and dress shirt t")]
    [InlineData("Blue_eyes; HATS", "blue eye hat")]
    public void TheWordsOfACaption_AreSingular_InSmallLetters(string caption, string words) => string.Join(' ', CaptionMatch.WordsOf(caption).Order(StringComparer.Ordinal)).Should().Be(words);

    // The page works it out at every change. In processor cycles: five times the pictures are 25 times the comparisons.
    [Fact]
    public void ManyPictures_AreNotSlow()
    {
        Work(20);
        Work(500).Should().BeLessThan(32 * Work(100));

        static long Work(int count)
        {
            var (pictures, scores) = (Pictures(count, i => CaptionOf(i % 10)), Scores(count, 200, i => i % 10));
            return Enumerable.Range(0, 3).Min(_ => ThreadWork.Of(() => CaptionMatch.Judge(pictures, scores, [], null)));
        }
    }

    // The page judges again at every caption that is left. What the pictures are is known by then.
    [Fact]
    public void OneMoreCaption_CostsAFewOfThem_AndIsJudgedAsIfNew()
    {
        const int count = 400;
        var (before, scores) = (Pictures(count, i => CaptionOf(i % 10)), Scores(count, 200, i => i % 10));
        List<CheckedPicture> after = [.. before.Select((p, i) => i == 7 ? p with { Caption = CaptionOf(3) } : p)];
        CaptionMatch.Judge(before, scores, [], null);

        var again = long.MaxValue;
        IReadOnlyList<CaptionJudgement> judged = [];
        for (var i = 0; i < 3; i++) again = Math.Min(again, ThreadWork.Of(() => judged = CaptionMatch.Judge(i % 2 == 0 ? after : before, scores, [], null)));
        var anew = Enumerable.Range(0, 3).Min(_ =>
        {
            var fresh = Scores(count, 200, i => i % 10);
            return ThreadWork.Of(() => CaptionMatch.Judge(after, fresh, [], null));
        });

        judged.Should().BeEquivalentTo(CaptionMatch.Judge(after, Scores(count, 200, i => i % 10), [], null), o => o.WithStrictOrdering());
        judged[7].Fit.Should().NotBe(CaptionFit.Fits);
        again.Should().BeLessThan(anew / 3);
    }

    // The same scores, and something else beside them.
    [Fact]
    public void OtherPicturesOrPairs_AreJudgedAnew()
    {
        var (pictures, scores) = (Pictures(12, i => CaptionOf(i < 4 ? 0 : i)), Scores(12, 12, i => i < 4 ? 0 : i));
        SamePair[] pairs = [new(Name(0), Name(1), SameHow.File), new(Name(2), Name(0), SameHow.Mirrored), new(Name(3), Name(0), SameHow.Crop)];

        Judge(pictures, scores)[0].Fit.Should().NotBe(CaptionFit.Fits);
        Judge(pictures, scores, pairs)[0].Fit.Should().Be(CaptionFit.Fits);
        Judge(pictures, scores)[0].Fit.Should().NotBe(CaptionFit.Fits);
        Judge([.. pictures.Where((_, i) => i is 0 or > 3)], scores).Should().BeEmpty("nine are too few");
        Judge([.. pictures.Where((_, i) => i is 0 or > 2)], scores).Should().HaveCount(10);
    }

    [Fact]
    public void ScoresThatDoNotFitTheWords_AreRefused() =>
        ((Func<WordScores>)(() => new WordScores(["one", "two"], new Dictionary<string, Half[]> { ["a.png"] = [Half.One] }))).Should().Throw<ArgumentException>();
}
