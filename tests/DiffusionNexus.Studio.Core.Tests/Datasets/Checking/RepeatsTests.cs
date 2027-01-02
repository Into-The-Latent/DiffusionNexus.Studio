using DiffusionNexus.Studio.Core.Datasets.Checking;
using FluentAssertions;
using Xunit;
using static DiffusionNexus.Studio.Core.Tests.Datasets.Checking.MadeTraits;

namespace DiffusionNexus.Studio.Core.Tests.Datasets.Checking;

/// <summary>What of the variety goes into the list of work (#199).</summary>
public class RepeatsTests
{
    private static List<CheckFinding> Judge(WordScores scores, CheckSettings? settings = null, LoraKind kind = LoraKind.Character) =>
        [.. CheckRules.JudgeAll(Pictures(scores.Count), [], settings ?? CheckSettings.Default with { Trigger = "mychar" }, kind, scores).Findings.Where(f => f.Kind == CheckKind.Repeats)];

    private static WordScores Alike(int count = 20) => Of([.. Enumerable.Range(0, count).Select(_ => Portrait)]);

    [Fact]
    public void WhatRepeats_IsToLookAt_TheWeakestOnly()
    {
        // All of it is the same, and only the distance can be Weak: the clothes are asked about.
        var finding = Judge(Alike()).Should().ContainSingle().Subject;

        finding.Should().BeEquivalentTo(new { Weight = CheckWeight.Look, IsAboutSet = true, Group = CheckGroup.Variety });
        finding.Pictures.Should().BeEmpty();
        finding.Facts.Should().BeEquivalentTo(new { Aspect = VarietyAspect.Distance, Word = "upper", Count = 20, Of = 20 });
    }

    [Fact]
    public void ClothesThatDoNotBelongToIt_AreNamedToo_EachByItself()
    {
        var found = Judge(Alike(), CheckSettings.Default with { Clothing = new ClothingAnswer(false, "red_jacket") });

        found.Select(f => f.Facts.Aspect).Should().BeEquivalentTo([VarietyAspect.Distance, VarietyAspect.Outfit]);
        found.Select(f => f.Id).Should().OnlyHaveUniqueItems();
        found.Select(f => f.Fingerprint).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void WhenNothingIsWeak_TheFairOnesAreNamed()
    {
        string[] distances = ["upper_body", "full_body", "portrait"];
        var found = Judge(Of([.. Enumerable.Range(0, 21).Select(i => Portrait.But(["upper_body", "red_jacket"], distances[i % 3]))]));

        found.Select(f => f.Facts.Aspect).Should().BeEquivalentTo([VarietyAspect.View, VarietyAspect.Background, VarietyAspect.Pose, VarietyAspect.Expression, VarietyAspect.Light]);
    }

    [Fact]
    public void AGapAlone_RepeatsNothing()
    {
        // Half from the front and half from the side would be Good. Of 20, 11 from the front are 0.55.
        string[] distances = ["upper_body", "full_body", "portrait"], places = ["indoors", "outdoors", "white_background"];
        Judge(Of([.. Enumerable.Range(0, 20).Select(i => new[] { ("1girl", 0.9), (distances[i % 3], 0.8), (places[i % 3], 0.8), (i < 11 ? "looking_at_viewer" : "from_side", 0.8) })])).Should().BeEmpty();
    }

    [Fact]
    public void ItsFine_HoldsAsLongAsTheSameRepeats()
    {
        var before = Judge(Alike()).Single();

        Judge(Alike(25)).Single().Fingerprint.Should().Be(before.Fingerprint);
        Judge(Of([.. Enumerable.Range(0, 20).Select(_ => Portrait.But(["upper_body"], "full_body"))])).Single().Fingerprint.Should().NotBe(before.Fingerprint);
    }

    [Fact]
    public void WithoutTheTagger_NothingIsKnown()
    {
        var judged = CheckRules.JudgeAll(Pictures(20), [], CheckSettings.Default, LoraKind.Character, null);

        judged.Variety.Should().BeSameAs(VarietyReport.None);
        judged.Findings.Should().NotContain(f => f.Kind == CheckKind.Repeats);
    }

    // 12 of 21 are 0.57, under the 0.6 from which on it is a row.
    [Theory]
    [InlineData(12, false)]
    [InlineData(13, true)]
    public void WhatHalfOfThemHave_IsNoRow(int inside, bool isRow)
    {
        // The rest cannot be told, so the known ones are all alike.
        var found = Judge(Of([.. Enumerable.Range(0, 21).Select(i => i < inside ? new[] { ("no_humans", 0.9), ("indoors", 0.9) } : [("no_humans", 0.9)])]), kind: LoraKind.Style);

        found.Any(f => f.Facts.Aspect == VarietyAspect.Background).Should().Be(isRow);
    }

    [Fact]
    public void WhatIsMissing_GoesWithIt()
    {
        // 16 from the front, 4 from the side, none from behind.
        string[] distances = ["upper_body", "full_body", "portrait"], places = ["indoors", "outdoors", "white_background"];
        var found = Judge(Of([.. Enumerable.Range(0, 20).Select(i => new[] { ("1girl", 0.9), (distances[i % 3], 0.8), (places[i % 3], 0.8), (i < 16 ? "looking_at_viewer" : "from_side", 0.8) })]));

        found.Should().ContainSingle().Which.Facts.Missing.Should().Equal("behind");
    }
}
