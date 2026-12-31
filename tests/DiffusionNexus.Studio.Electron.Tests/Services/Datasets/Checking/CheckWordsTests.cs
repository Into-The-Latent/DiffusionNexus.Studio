using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Services.Datasets.Checking;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets.Checking;

/// <summary>What the Check step says (#139).</summary>
public class CheckWordsTests
{
    private static CheckSummary Sum(CheckVerdict verdict, int fixes = 0, int look = 0, int judged = 37, int inOrder = 31) =>
        new(verdict, judged == 0 ? null : 84, inOrder, judged, fixes, look, 0);

    [Theory]
    [InlineData(CheckVerdict.NotReady, 1, 0, "Not ready: 1 thing to fix")]
    [InlineData(CheckVerdict.NotReady, 2, 5, "Not ready: 2 things to fix")]
    [InlineData(CheckVerdict.LookFirst, 0, 0, "Look at this first")]
    [InlineData(CheckVerdict.LookFirst, 0, 1, "Look at this picture first")]
    [InlineData(CheckVerdict.LookFirst, 0, 6, "Look at these 6 pictures first")]
    [InlineData(CheckVerdict.ReadyAsFar, 0, 0, "Ready, as far as it was checked")]
    [InlineData(CheckVerdict.Ready, 0, 0, "Ready")]
    public void TheVerdict(CheckVerdict verdict, int fixes, int look, string text) => CheckWords.Verdict(Sum(verdict, fixes, look)).Should().Be(text);

    // Every picture is in the Trash, or was replaced: nothing was found because nothing was looked at.
    [Fact]
    public void WithoutAJudgedPicture_NothingIsReady() => CheckWords.Verdict(Sum(CheckVerdict.ReadyAsFar, judged: 0, inOrder: 0)).Should().Be("Nothing was checked");

    [Theory]
    [InlineData("2026-12-30 14:02", "31 of 37 pictures are in order · checked today at 14:02")]
    [InlineData("2026-12-29 09:05", "31 of 37 pictures are in order · checked yesterday at 09:05")]
    [InlineData("2026-12-01 09:05", "31 of 37 pictures are in order · checked 2026-12-01 09:05")]
    public void TheLine_SaysWhen(string at, string text) =>
        CheckWords.Line(Sum(CheckVerdict.LookFirst), 0, At(at), At("2026-12-30 23:00")).Should().Be(text);

    [Fact]
    public void TheLine_OfOnePicture()
    {
        CheckWords.Line(Sum(CheckVerdict.ReadyAsFar, judged: 1, inOrder: 1), 0, At("2026-12-30 14:02"), At("2026-12-30 23:00")).Should().StartWith("1 of 1 picture is in order");
        CheckWords.Line(Sum(CheckVerdict.ReadyAsFar, judged: 1, inOrder: 1), 2, At("2026-12-30 14:02"), At("2026-12-30 23:00")).Should().Be("1 of 1 picture is in order, 2 rated Trash are left out · checked today at 14:02");
    }

    private static DateTime At(string text) => DateTime.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    public static TheoryData<CheckKind> Kinds => [.. Enum.GetValues<CheckKind>()];

    [Theory]
    [MemberData(nameof(Kinds))]
    public void EveryKind_HasATitleAndAReason(CheckKind kind)
    {
        var finding = new CheckFinding(kind, CheckWeight.Look, ["a.png", "b.png"], false, "", new CheckFacts(640, 480, 3, "sks", SameHow.Picture));

        foreach (var text in new[] { CheckWords.Title(finding), CheckWords.Why(finding) }) text.Should().NotBeNullOrWhiteSpace().And.NotContain("  ");
        CheckWords.Title(finding).Should().NotEndWith(".");
        CheckWords.Why(finding).Should().EndWith(".");
    }

    [Theory]
    [InlineData(SameHow.File, false, "The files are equal. In a training the picture counts more than the others.")]
    [InlineData(SameHow.Crop, true, "One is a part of the other. In a training the picture counts more than the others. Their captions differ.")]
    public void TheSamePictureTwice_SaysHow(SameHow how, bool differ, string text)
    {
        var finding = new CheckFinding(CheckKind.SamePicture, CheckWeight.Look, ["a", "b"], false, "", new CheckFacts(Count: 2, How: how, CaptionsDiffer: differ));

        CheckWords.Title(finding).Should().Be("The same picture twice");
        CheckWords.Why(finding).Should().Be(text);
        CheckWords.Title(finding with { Facts = finding.Facts with { Count = 3 } }).Should().Be("The same picture 3 times");
    }

    [Theory]
    [InlineData(CheckPhase.Looking, "Looking at the pictures, 12 of 1,037")]
    [InlineData(CheckPhase.Comparing, "Comparing them with each other, 12 of 1,037")]
    public void TheProgress(CheckPhase phase, string text) =>
        CheckWords.Progress(new CheckRun(1, "f", phase, 12, 1037, CheckEnd.None, null, null)).Should().Be(text);
}
