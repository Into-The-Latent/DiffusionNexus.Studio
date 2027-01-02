using DiffusionNexus.Studio.Core.Datasets.Checking;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Datasets.Checking;

/// <summary>Which findings a version has (#139): the tables of the design, both sides of each limit.</summary>
public class CheckRulesTests
{
    internal static readonly DateTime Time = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    internal static PictureMeasure Fine { get; } = new(100, Time, MeasureState.Measured, 1024, 1024, 0.7, 1.0, null, 2, 3, IsEmpty: false);

    internal static CheckedPicture Picture(int number, string? caption = null, PictureMeasure? measure = null, string extension = ".png") =>
        new($"{number:00}{extension}", 100, Time, caption ?? $"mychar, picture number {number} of the set.", measure ?? Fine);

    private static List<CheckedPicture> Set(int count = 12, Func<int, string>? caption = null) => [.. Enumerable.Range(1, count).Select(i => Picture(i, caption?.Invoke(i)))];

    private static readonly CheckSettings Decided = CheckSettings.Default with { Trigger = "mychar" };

    private static IReadOnlyList<CheckFinding> Judge(
        IReadOnlyList<CheckedPicture> pictures, CheckSettings? settings = null, LoraKind kind = LoraKind.Character, IReadOnlyList<SamePair>? pairs = null) =>
        CheckRules.Judge(pictures, pairs ?? [], settings ?? Decided, kind);

    [Fact]
    public void AGoodSet_HasNoFinding() => Judge(Set()).Should().BeEmpty();

    // The page works them out at every change. In processor cycles, because the PC does other things too: four times the pictures are 16 times the pairs.
    [Fact]
    public void ManyPicturesThatAreAllTheSame_AreNotSlow()
    {
        Work(20);
        Work(400).Should().BeLessThan(32 * Work(100));

        static long Work(int count)
        {
            var set = Set(count);
            List<SamePair> pairs = [.. set.SelectMany((a, i) => set.Skip(i + 1).Select(b => new SamePair(a.Name, b.Name, SameHow.Picture)))];
            IReadOnlyList<CheckFinding> found = [];
            var work = Enumerable.Range(0, 3).Min(_ => Logging.ThreadWork.Of(() => found = Judge(set, pairs: pairs)));
            found.Single(f => f.Kind == CheckKind.SamePicture).Pictures.Should().HaveCount(count);
            return work;
        }
    }

    [Fact]
    public void NoPicture_Works() => Judge([]).Should().BeEmpty();

    [Fact]
    public void OnePicture_Works() => Judge(Set(1)).Select(f => f.Kind).Should().Equal(CheckKind.FewPictures);

    [Theory]
    [InlineData(0.32, true)]
    [InlineData(0.33, false)]
    [InlineData(null, false)]
    public void ASoftPicture_IsNamed(double? sharpness, bool named) => One(Fine with { Sharpness = sharpness }, CheckKind.Soft, named, CheckWeight.Look);

    [Fact]
    public void AnUnreadablePicture_IsToFix_AndNothingElseIsSaidOfItsLook() =>
        One(Fine with { State = MeasureState.Unreadable, Width = 0, Height = 0, Sharpness = null }, CheckKind.Unreadable, true, CheckWeight.Fix);

    [Fact]
    public void AnEmptyPicture_IsOnlyEmpty() => One(Fine with { IsEmpty = true, Sharpness = 0, LightA = 200 }, CheckKind.Empty, true, CheckWeight.Look);

    [Fact]
    public void AMovingPicture_IsNotJudged()
    {
        var set = Set();
        set[0] = Picture(1, "", Fine with { State = MeasureState.Animated, Sharpness = 0 });

        Judge(set).Should().BeEmpty();
    }

    [Theory]
    [InlineData(CheckRules.JpegNoteGrid + 0.001, null, CheckWeight.Note)]
    [InlineData(CheckRules.JpegLookGrid + 0.001, null, CheckWeight.Look)]
    [InlineData(1.0, CheckRules.JpegNoteQuality, CheckWeight.Note)]
    [InlineData(1.0, CheckRules.JpegLookQuality, CheckWeight.Look)]
    public void JpegDamage_IsNamedByItsStrength(double grid, int? quality, CheckWeight weight) =>
        One(Fine with { Grid = grid, JpegQuality = quality }, CheckKind.JpegDamage, true, weight);

    [Fact]
    public void AGoodJpeg_IsNoFinding() => One(Fine with { Grid = CheckRules.JpegNoteGrid, JpegQuality = CheckRules.JpegNoteQuality + 1 }, CheckKind.JpegDamage, false, default);

    [Theory]
    [InlineData(TrainingModel.Newer, 819, 819, true)]
    [InlineData(TrainingModel.Newer, 820, 820, false)]
    [InlineData(TrainingModel.Sdxl, 512, 512, true)]
    [InlineData(TrainingModel.Sd15, 512, 512, false)]
    [InlineData(TrainingModel.Sd15, 400, 400, true)]
    public void ASmallPicture_IsMeasuredByTheModel(TrainingModel model, int width, int height, bool named) =>
        One(Fine with { Width = width, Height = height }, CheckKind.TooSmall, named, CheckWeight.Look, Decided with { Model = model });

    [Theory]
    [InlineData(2048, 1024, false)]
    [InlineData(2049, 1024, true)]
    [InlineData(1024, 3000, true)]
    public void ALongPicture_IsANote(int width, int height, bool named) => One(Fine with { Width = width, Height = height }, CheckKind.ExtremeShape, named, CheckWeight.Note);

    // ---------- the colour of the light ----------

    [Fact]
    public void OneOrangePictureOfTwelve_IsNamed()
    {
        var set = Set();
        set[4] = Picture(5, measure: Fine with { LightA = 30, LightB = -40 });

        var finding = Judge(set).Should().ContainSingle().Subject;
        (finding.Kind, finding.Weight, finding.Facts.Word).Should().Be((CheckKind.ColourCast, CheckWeight.Look, "orange"));
        finding.Pictures.Should().Equal("05.png");
    }

    [Fact]
    public void AnOrangeSet_HasNoFinding() => Judge([.. Set().Select(p => p with { Measure = Fine with { LightA = 40, LightB = -60 } })]).Should().BeEmpty();

    [Fact]
    public void AColourfulSet_AllowsMore()
    {
        // The pictures differ by about 20 among themselves: 60 is nothing special there.
        var set = Set().Select((p, i) => p with { Measure = Fine with { LightA = i % 2 * 40, LightB = 0 } }).ToList();
        set[0] = set[0] with { Measure = Fine with { LightA = 80, LightB = 0 } };

        Judge(set).Should().BeEmpty();
    }

    [Fact]
    public void ASmallSet_SaysNothingAboutColours()
    {
        var set = Set(9);
        set[0] = Picture(1, measure: Fine with { LightA = 90, LightB = -90 });

        Judge(set).Select(f => f.Kind).Should().Equal(CheckKind.FewPictures);
    }

    // ---------- twice ----------

    [Fact]
    public void ThreeOfTheSame_AreOneFinding()
    {
        var finding = Judge(Set(), pairs: [new("03.png", "01.png", SameHow.File), new("03.png", "07.png", SameHow.Crop)]).Should().ContainSingle().Subject;

        (finding.Kind, finding.Weight, finding.IsAboutSet, finding.Facts.CaptionsDiffer).Should().Be((CheckKind.SamePicture, CheckWeight.Look, false, true));
        finding.Pictures.Should().Equal("01.png", "03.png", "07.png");
    }

    [Fact]
    public void APair_SaysHow_AndForgetsWhatIsNotThere()
    {
        var set = Set();
        set[1] = Picture(2, set[0].Caption);

        var finding = Judge(set, pairs: [new("01.png", "02.png", SameHow.Mirrored), new("01.png", "gone.png", SameHow.File)]).Single(f => f.Kind == CheckKind.SamePicture);
        (finding.Facts.How, finding.Facts.CaptionsDiffer).Should().Be((SameHow.Mirrored, false));
        finding.Pictures.Should().Equal("01.png", "02.png");
    }

    // ---------- captions ----------

    [Fact]
    public void ACaptionOnlySomeLack_IsToFix()
    {
        var set = Set();
        set[0] = Picture(1, " \n");

        var finding = Judge(set).Should().ContainSingle().Subject;
        (finding.Kind, finding.Weight).Should().Be((CheckKind.NoCaption, CheckWeight.Fix));
    }

    [Fact]
    public void NoCaptionAtAll_IsOneFindingAboutTheSet()
    {
        var finding = Judge(Set(caption: _ => "")).Should().ContainSingle().Subject;
        (finding.Kind, finding.Weight, finding.IsAboutSet).Should().Be((CheckKind.NoCaptions, CheckWeight.Look, true));
    }

    [Fact]
    public void ACaptionThatCannotBeRead_IsNotMissing()
    {
        var set = Set();
        set[0] = set[0] with { Caption = null };

        Judge(set).Should().BeEmpty();
    }

    // The training puts it in front of the caption (#201).
    [Theory]
    [InlineData(LoraKind.Character)]
    [InlineData(LoraKind.Concept)]
    [InlineData(LoraKind.Style)]
    public void AMissingTrigger_IsSaid_AndNoFault(LoraKind kind)
    {
        var set = Set();
        set[0] = Picture(1, "mycharacter, a woman on a beach.");
        set[4] = Picture(5, "a woman in the woods.");

        var finding = Judge(set, kind: kind).Should().ContainSingle("200 captions without it are not 200 rows").Subject;
        (finding.Kind, finding.Weight, finding.IsAboutSet, finding.Facts.Word, finding.Facts.Count).Should().Be((CheckKind.TriggerMissing, CheckWeight.Note, true, "mychar", 2));
        finding.Pictures.Should().Equal("01.png", "05.png");
    }

    [Fact]
    public void HalfTheTagsBeginWithOneGirl_IsOnlyAQuestion()
    {
        var set = Set(caption: i => i % 2 == 0 ? $"1girl, red hair, smile, look {i}" : $"beach{i}, sea, sky, look {i}");

        var finding = Judge(set, CheckSettings.Default).Should().ContainSingle().Subject;
        (finding.Kind, finding.Weight, finding.IsAboutSet, finding.Facts.Word).Should().Be((CheckKind.TriggerQuestion, CheckWeight.Note, true, "1girl"));
    }

    [Fact]
    public void NoTriggerByChoice_IsNoQuestion() => Judge(Set(), CheckSettings.Default with { Trigger = "" }).Should().BeEmpty();

    [Fact]
    public void ATriggerThatStandsTwice_IsOneNoteForTheSet()
    {
        var set = Set(caption: i => i <= 3 ? $"mychar, mychar smiles on picture {i}." : $"mychar, a woman, number {i}.");

        var finding = Judge(set).Should().ContainSingle().Subject;
        (finding.Kind, finding.Weight, finding.IsAboutSet).Should().Be((CheckKind.TriggerTwice, CheckWeight.Note, true));
        finding.Pictures.Should().HaveCount(3);
    }

    [Fact]
    public void ARefusal_IsToFix_AndNothingElse()
    {
        var set = Set();
        set[0] = Picture(1, "I'm sorry, I can't help with that");

        var finding = Judge(set).Should().ContainSingle().Subject;
        (finding.Kind, finding.Weight).Should().Be((CheckKind.Refusal, CheckWeight.Fix));
    }

    [Fact]
    public void Boilerplate_IsOneNote()
    {
        var finding = Judge(Set(caption: i => $"mychar, the image shows a woman, number {i}.")).Should().ContainSingle().Subject;
        (finding.Kind, finding.Weight, finding.IsAboutSet).Should().Be((CheckKind.Boilerplate, CheckWeight.Note, true));
    }

    [Fact]
    public void ACaptionThatStopsInTheMiddle_IsANote_WhenTheOthersDoNot()
    {
        var set = Set(caption: i => $"mychar, a woman with red hair stands on the beach number {i}.");
        set[3] = Picture(4, "mychar, a woman with red hair stands on the beach and looks at the");

        var finding = Judge(set).Should().ContainSingle().Subject;
        (finding.Kind, finding.Weight).Should().Be((CheckKind.CutOff, CheckWeight.Note));

        Judge(Set(caption: i => $"mychar, a woman with red hair stands on the beach number {i}")).Should().BeEmpty("no caption of the set has a full stop");
    }

    [Fact]
    public void TheFewOfAnotherStyle_AreNotes()
    {
        var set = Set(caption: i => $"mychar, 1girl, red hair, smile, look {i}");
        set[5] = Picture(6, "mychar, a woman with red hair stands on the beach and looks at the sea.");

        var finding = Judge(set).Should().ContainSingle().Subject;
        (finding.Kind, finding.Weight).Should().Be((CheckKind.MixedStyle, CheckWeight.Note));
        finding.Pictures.Should().Equal("06.png");
    }

    [Fact]
    public void TheSameCaptionOnSome_IsOneFindingWithThem()
    {
        var set = Set();
        set[1] = Picture(2, "Mychar,  a dog.");
        set[8] = Picture(9, "mychar, a dog.");

        var finding = Judge(set).Should().ContainSingle().Subject;
        (finding.Kind, finding.Weight, finding.IsAboutSet).Should().Be((CheckKind.SameCaption, CheckWeight.Look, false));
        finding.Pictures.Should().Equal("02.png", "09.png");
    }

    [Fact]
    public void PicturesThatShareACaptionFile_AreNoSameCaption()
    {
        var set = Set();
        set.Add(Picture(1, set[0].Caption, extension: ".jpg"));

        Judge(set).Should().BeEmpty();
    }

    [Theory]
    [InlineData("mychar", CheckWeight.Note)]
    [InlineData("mychar, a woman.", CheckWeight.Look)]
    public void TheSameCaptionOnAll_IsAboutTheSet(string caption, CheckWeight weight)
    {
        var finding = Judge(Set(caption: _ => caption)).Should().ContainSingle().Subject;
        (finding.Kind, finding.Weight, finding.IsAboutSet).Should().Be((CheckKind.SameCaptionOnAll, weight, true));
    }

    // One that is missing is said by itself. That the others are only the word stays as deliberate as it was.
    [Fact]
    public void OnlyTheWordOnAllThatHaveACaption_IsNoFault()
    {
        var found = Judge(Set(caption: i => i == 4 ? "" : "mychar"));

        found.Select(f => (f.Kind, f.Weight)).Should().Equal((CheckKind.NoCaption, CheckWeight.Fix), (CheckKind.SameCaptionOnAll, CheckWeight.Note));
    }

    [Theory]
    [InlineData(TrainingModel.Sd15, true)]
    [InlineData(TrainingModel.Sdxl, true)]
    [InlineData(TrainingModel.Newer, false)]
    public void ALongCaption_IsANote_ForTheModelsThatReadLittle(TrainingModel model, bool named)
    {
        var set = Set();
        set[0] = Picture(1, "mychar, " + string.Join(" ", Enumerable.Repeat("word", 60)) + ".");

        Judge(set, Decided with { Model = model }).Any(f => f is { Kind: CheckKind.LongCaptions, Weight: CheckWeight.Note, IsAboutSet: true }).Should().Be(named);
    }

    // One picture of twelve has another measure.
    private static void One(PictureMeasure measure, CheckKind kind, bool named, CheckWeight weight, CheckSettings? settings = null)
    {
        var set = Set();
        set[2] = Picture(3, measure: measure);

        var findings = Judge(set, settings);
        if (!named)
        {
            findings.Should().BeEmpty();
            return;
        }

        var finding = findings.Should().ContainSingle().Subject;
        (finding.Kind, finding.Weight, finding.IsAboutSet).Should().Be((kind, weight, false));
        finding.Pictures.Should().Equal("03.png");
    }
}
