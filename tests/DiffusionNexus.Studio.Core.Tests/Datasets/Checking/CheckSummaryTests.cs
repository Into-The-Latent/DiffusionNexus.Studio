using DiffusionNexus.Studio.Core.Datasets.Checking;
using FluentAssertions;
using Xunit;
using static DiffusionNexus.Studio.Core.Tests.Datasets.Checking.CheckRulesTests;

namespace DiffusionNexus.Studio.Core.Tests.Datasets.Checking;

/// <summary>The verdict and the number (#139): nothing serious may hide behind an average.</summary>
public class CheckSummaryTests
{
    private static readonly HashSet<string> None = [];
    private static readonly CheckSettings Decided = CheckSettings.Default with { Trigger = "mychar" };

    private static List<CheckedPicture> Set(int count = 100) => [.. Enumerable.Range(1, count).Select(i => Picture(i))];

    private static IReadOnlyList<CheckFinding> Judge(IReadOnlyList<CheckedPicture> set) => CheckRules.Judge(set, [], Decided, LoraKind.Character);

    private static CheckSummary Sum(IReadOnlyList<CheckedPicture> set, IReadOnlySet<string>? fine = null, bool all = true) => CheckSummary.Of(set, Judge(set), fine ?? None, all);

    [Fact]
    public void AGoodSet_IsReady_OrAsFarAsItWasChecked()
    {
        Sum(Set()).Should().BeEquivalentTo(new { Verdict = CheckVerdict.Ready, Number = 100, InOrder = 100, Judged = 100 });
        Sum(Set(), all: false).Verdict.Should().Be(CheckVerdict.ReadyAsFar);
    }

    [Fact]
    public void OneToLookAt_KeepsTheNumberAtMostAt89()
    {
        var set = Set();
        set[0] = Picture(1, measure: Fine with { Sharpness = 0.1 });

        Sum(set).Should().BeEquivalentTo(new { Verdict = CheckVerdict.LookFirst, Number = 89, InOrder = 99, PicturesToLookAt = 1 });
    }

    [Fact]
    public void OneToFix_KeepsItAtMostAt49()
    {
        var set = Set();
        set[0] = Picture(1, "");
        set[1] = Picture(2, measure: Fine with { Sharpness = 0.1 });

        Sum(set).Should().BeEquivalentTo(new { Verdict = CheckVerdict.NotReady, Number = 49, InOrder = 98, Fixes = 1 });
    }

    [Fact]
    public void ManyFaults_AreCounted_RoundedDown()
    {
        var set = Set(12);
        for (var i = 0; i < 5; i++) set[i] = Picture(i + 1, measure: Fine with { Sharpness = 0.1 });

        Sum(set).Should().BeEquivalentTo(new { Number = 58, InOrder = 7, PicturesToLookAt = 5 });
    }

    [Fact]
    public void Notes_ChangeNothing()
    {
        var set = Set();
        set[0] = Picture(1, measure: Fine with { Width = 3000 });

        Sum(set).Should().BeEquivalentTo(new { Verdict = CheckVerdict.Ready, Number = 100, Notes = 1 });
    }

    [Fact]
    public void AFindingAboutTheSet_LowersTheNumberOnlyByItsLimit()
    {
        var set = Set().Select(p => p with { Caption = "mychar, a woman." }).ToList();

        Sum(set).Should().BeEquivalentTo(new { Verdict = CheckVerdict.LookFirst, Number = 89, InOrder = 100, PicturesToLookAt = 0 });
    }

    [Fact]
    public void ItsFine_TakesAFindingOut_UntilThePictureOrItsCaptionChanges()
    {
        var set = Set();
        set[0] = Picture(1, "a woman without a trigger.", Fine with { Sharpness = 0.1 });
        var fine = Judge(set).Select(f => f.Fingerprint).ToHashSet();
        fine.Should().HaveCount(2);
        Sum(set, fine).Number.Should().Be(100);

        // Another caption: only the finding about the caption is new.
        set[0] = set[0] with { Caption = "another text without it." };
        Sum(set, fine).Should().BeEquivalentTo(new { Verdict = CheckVerdict.NotReady, Fixes = 1, PicturesToLookAt = 0 });

        // Another picture under the name.
        var later = Time.AddSeconds(1);
        set[0] = set[0] with { LastWriteUtc = later, Measure = set[0].Measure! with { LastWriteUtc = later } };
        Sum(set, fine).Should().BeEquivalentTo(new { Fixes = 1, PicturesToLookAt = 1 });
    }

    [Fact]
    public void WhatWasNotMeasured_IsInNoNumber()
    {
        var set = Set(10);
        set[0] = set[0] with { Measure = null };
        set[1] = Picture(2, measure: Fine with { State = MeasureState.Animated });

        Sum(set).Should().BeEquivalentTo(new { Judged = 8, InOrder = 8, Number = 100 });
    }

    [Fact]
    public void NothingJudged_HasNoNumber() => CheckSummary.Of([], [], None, true).Number.Should().BeNull();
}
