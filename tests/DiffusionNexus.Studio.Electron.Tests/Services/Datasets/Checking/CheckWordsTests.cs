using DiffusionNexus.Studio.Core;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Services.Datasets.Checking;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets.Checking;

/// <summary>What the Check step says (#139).</summary>
public class CheckWordsTests
{
    private static CheckSummary Sum(CheckVerdict verdict, int fixes = 0, int look = 0, int judged = 37, int inOrder = 31) =>
        new(verdict, inOrder, judged, fixes, look, 0);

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

    // 75 is no limit of the model (#161): the text names the program that cuts, and its unit.
    [Fact]
    public void ALongCaption_SaysWhoCutsIt() =>
        CheckWords.Why(new CheckFinding(CheckKind.LongCaptions, CheckWeight.Note, [], true, "", new CheckFacts())).Should()
            .Be("AI-Toolkit takes only the first 75 tokens of a caption for this model, about 60 words, and leaves out the rest.");

    public static TheoryData<CheckKind> Kinds => [.. Enum.GetValues<CheckKind>()];

    [Theory]
    [MemberData(nameof(Kinds))]
    public void EveryKind_HasATitleAndAReason(CheckKind kind)
    {
        var finding = new CheckFinding(kind, CheckWeight.Look, ["a.png", "b.png"], false, "", new CheckFacts(640, 480, 3, "sks", SameHow.Picture, false, ["a", "b"], ["c"], [new SharedWord("indoors", 9)], 10, Trait: SetTraits.Hair));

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
    [InlineData(CheckPhase.Loading, "Starting the picture tagger")]
    [InlineData(CheckPhase.Reading, "The tagger looks at the pictures, 12 of 1,037")]
    public void TheProgress(CheckPhase phase, string text) =>
        CheckWords.Progress(new CheckRun(1, "f", phase, 12, 1037, CheckEnd.None, null, null)).Should().Be(text);

    [Fact]
    public void TheDownload_IsToldInMegabytes()
    {
        var run = new CheckRun(1, "f", CheckPhase.Fetching, 100_000_000, 380_000_000, CheckEnd.None, null, null);

        CheckWords.Progress(run).Should().Be($"Downloading the picture tagger, {SizeText.Of(100_000_000)} of {SizeText.Of(380_000_000)}");
        CheckWords.Elsewhere(run).Should().Be("Another dataset is being checked");
        CheckWords.Elsewhere(run with { Phase = CheckPhase.Reading, Done = 3, Total = 37 }).Should().Be("Another dataset is being checked, 3 of 37");
    }

    // ---------- captions against pictures (#141) ----------

    private static CheckFinding Seen(CheckKind kind, CheckFacts facts, CheckWeight weight = CheckWeight.Note) => new(kind, weight, ["a.png"], false, "", facts);

    [Fact]
    public void AWrongCaption_SaysWhatBothSee()
    {
        var both = Seen(CheckKind.WrongCaption, new CheckFacts(Says: ["beach", "straw_hat"], Sees: ["indoors", "standing"]), CheckWeight.Look);

        CheckWords.Title(both).Should().Be("The caption does not seem to be about this picture");
        CheckWords.Title(both with { Weight = CheckWeight.Note }).Should().Be("The caption may not fit this picture");
        CheckWords.Why(both).Should().Be("It says: beach, straw hat. The tagger sees: indoors, standing.");
        CheckWords.Why(both with { Facts = new CheckFacts(Says: [], Sees: ["indoors"]) }).Should().Be("The tagger sees: indoors.");
        CheckWords.Why(both with { Facts = new CheckFacts(Says: ["beach"], Sees: []) }).Should().Be("It says: beach, and the tagger does not see that.");
        CheckWords.Why(both with { Facts = new CheckFacts(Says: [], Sees: []) }).Should().Be("What it says fits other pictures of this version better.");
    }

    [Fact]
    public void AColour_Writing_AndWhatAllShare_AreSaid()
    {
        CheckWords.Why(Seen(CheckKind.WrongColour, new CheckFacts(Says: ["red hair"], Sees: ["blonde hair"]))).Should().Be("The caption says red hair, the tagger sees blonde hair.");
        CheckWords.Why(Seen(CheckKind.Writing, new CheckFacts(Word: "artist_name"))).Should().Be("The tagger sees: artist name. The LoRA may learn to draw it. When it belongs there, say so in the caption.");
        CheckWords.Why(Seen(CheckKind.Shared, new CheckFacts(Shared: [new("white_background", 36), new("looking_at_viewer", 35)], Of: 37)))
            .Should().Be("A white background (36 of 37), looking at the viewer (35 of 37). The LoRA learns that as part of its subject.");
    }

    // Review round 3 of #200: who follows "Bring some from nearer" with a part of his own picture has done nothing wrong.
    [Theory]
    [InlineData(2, "A picture and a part of it")]
    [InlineData(3, "A picture and 2 parts of it")]
    public void APartOfAPicture_IsNoDouble(int count, string title)
    {
        var finding = new CheckFinding(CheckKind.SamePicture, CheckWeight.Note, ["a", "b"], false, "", new CheckFacts(Count: count, How: SameHow.Crop));

        CheckWords.Title(finding).Should().Be(title);
        CheckWords.Why(finding).Should().Be("A close-up made that way is fine, as long as it is sharp.");
    }

    // A finding without a solution is not finished (#209).
    [Fact]
    public void EveryFinding_SaysWhoCanDoWhat()
    {
        foreach (var kind in Enum.GetValues<CheckKind>())
        {
            var finding = new CheckFinding(kind, CheckWeight.Look, ["a.png"], false, "", new CheckFacts(Word: "x", Count: 3, Of: 9, Aspect: VarietyAspect.Outfit, Trait: SetTraits.Hair));

            foreach (var solver in Enum.GetValues<Solver>())
            {
                var (who, what) = CheckWords.Solution(finding, solver)!.Value;

                who.Should().Be(solver == Solver.Studio ? "Studio can do it:" : "You:");
                what.Should().EndWith(".").And.MatchRegex("^([a-z]|Studio)");
                CheckWords.Solution(finding with { Weight = CheckWeight.Note }, solver).Should().BeNull();
            }
        }
    }
}
