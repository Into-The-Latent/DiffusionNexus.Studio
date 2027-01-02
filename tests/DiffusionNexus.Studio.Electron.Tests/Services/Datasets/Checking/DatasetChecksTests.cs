using System.Globalization;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Tests.Support;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using SkiaSharp;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets.Checking;

/// <summary>The run that looks at a version's pictures (#139).</summary>
public sealed class DatasetChecksTests : IDisposable
{
    private readonly DatasetFixture _fixture = new();
    private readonly TestLog _log = new();
    private readonly DatasetChecks _checks;

    private readonly FakeTaggerFiles _files = new();
    private readonly FakePictureTagger _tagger = new();

    public DatasetChecksTests() => _checks = New();

    private DatasetChecks New() => new(new DatasetReader(), _files, _tagger, new TaggerScores(_fixture.PathOf("cache"), "0123456789"), _log.For<DatasetChecks>());

    public void Dispose()
    {
        _checks.Dispose();
        _fixture.Dispose();
    }

    private string Folder => _fixture.PathOf("set", "V1");

    private DatasetVersion Version => _fixture.Read("set").Versions.Single(v => v.Number == 1);

    private CheckRecord Record => CheckFile.Read(Folder).Record;

    private string Picture(string name, SKBitmap picture) => picture.Save(Path.Combine(Folder, name));

    private static SKBitmap Small(int seed) => MadePictures.Scene(seed, 256, 200);

    private async Task<CheckRun> RunAsync(bool withTagger = true)
    {
        _checks.Start(Version, LoraKind.Character, withTagger).Should().BeTrue();
        await Wait.Until(() => _checks.Current!.End != CheckEnd.None, "the end of the check");
        return _checks.Current!;
    }

    [Fact]
    public async Task ACheck_FindsWhatIsThere_AndKeepsIt()
    {
        using var scene = MadePictures.Scene(1);
        using var other = MadePictures.Scene(2);
        Picture("a.png", scene.Copy());
        Picture("b.png", MadePictures.Mirrored(scene));
        Picture("c.png", MadePictures.Cropped(other, 0.3));
        Picture("d.png", other.Copy());
        File.Copy(Path.Combine(Folder, "d.png"), Path.Combine(Folder, "e.png"));
        Picture("f.png", MadePictures.Blurred(MadePictures.Scene(3), 2));
        _fixture.Write(@"set\V1\g.png", "no picture");

        var run = await RunAsync();

        (run.End, run.Problem, run.Folder).Should().Be((CheckEnd.Done, null, Folder));
        run.Result.Should().BeEquivalentTo(Record);
        Record.IsComplete.Should().BeTrue();
        Record.Pictures.Keys.Should().BeEquivalentTo("a.png", "b.png", "c.png", "d.png", "e.png", "f.png", "g.png");
        Record.Pairs.Should().BeEquivalentTo(
            [new SamePair("a.png", "b.png", SameHow.Mirrored), new SamePair("c.png", "d.png", SameHow.Crop), new SamePair("c.png", "e.png", SameHow.Crop), new SamePair("d.png", "e.png", SameHow.File)]);
        Record.Pictures["f.png"].Sharpness.Should().BeLessThan(CheckRules.LeastSharpness);
        Record.Pictures["g.png"].State.Should().Be(MeasureState.Unreadable);
        Record.Last.Should().BeEquivalentTo(new { Fixes = 1, Number = (int?)null, Rating = DatasetLevel.Weak }, "every one of the seven is the same as another, soft or damaged");
    }

    [Fact]
    public async Task VideosAndTrash_AreLeftOut_AndMovingPicturesAreOnlyCounted()
    {
        Picture("a.png", Small(1));
        Picture("b.png", Small(2));
        _fixture.Write(@"set\V1\clip.mp4");
        _fixture.Write(@"set\V1\.ratings.json", """{ "version": 1, "ratings": { "b.png": "Rejected" } }""");
        byte[] frame = [0x21, 0xF9, 4, 0, 10, 0, 0, 0, 0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x44, 1, 0];
        File.WriteAllBytes(Path.Combine(Folder, "m.gif"), [.. "GIF89a"u8, 1, 0, 1, 0, 0x80, 0, 0, 0, 0, 0, 255, 255, 255, .. frame, .. frame, 0x3B]);

        await RunAsync();

        Record.Pictures.Select(p => (p.Key, p.Value.State)).Should().BeEquivalentTo([("a.png", MeasureState.Measured), ("m.gif", MeasureState.Animated)]);
    }

    [Fact]
    public async Task CheckedAgain_OnlyWhatChangedIsLookedAt()
    {
        using var scene = Small(1);
        Picture("a.png", scene.Copy());
        Picture("b.png", Small(2));
        Picture("c.png", Small(3));
        await RunAsync();
        _checks.Measures.Should().Be(3);

        Picture("c.png", MadePictures.Mirrored(scene));
        File.SetLastWriteTimeUtc(Path.Combine(Folder, "c.png"), DateTime.UtcNow.AddMinutes(1));
        File.Delete(Path.Combine(Folder, "b.png"));
        await RunAsync();

        _checks.Measures.Should().Be(4);
        Record.Pairs.Should().Equal(new SamePair("a.png", "c.png", SameHow.Mirrored));
        Record.Pictures.Keys.Should().BeEquivalentTo("a.png", "c.png");
        Record.History.Should().HaveCount(2);

        await RunAsync();
        _checks.Measures.Should().Be(4);
        Record.Pairs.Should().ContainSingle();
    }

    [Fact]
    public async Task WhatTheUserDecided_Stays()
    {
        Picture("a.png", Small(1));
        var settings = new CheckSettings(LoraKind.Style, TrainingModel.Sd15, "mychar");
        CheckFile.Change(Folder, r => r with { Settings = settings, Fine = new HashSet<string> { "abc" } });

        await RunAsync();

        Record.Settings.Should().Be(settings);
        Record.Fine.Should().Equal("abc");
    }

    [Fact]
    public async Task AStoppedCheck_KeepsWhatItSaw_AndWhatWasKnown()
    {
        for (var i = 1; i <= 4; i++) Picture($"{i}.png", Small(i));
        await RunAsync();
        var before = Record;

        // A new Studio: it knows only what is in the file. It is stopped at its first picture.
        using var again = New();
        again.BeforeLastLook = _ => again.Stop();
        again.Start(Version, LoraKind.Character, withTagger: true).Should().BeTrue();
        await Wait.Until(() => again.Current!.End != CheckEnd.None, "the end of the check");

        again.Current!.End.Should().Be(CheckEnd.Stopped);
        Record.IsComplete.Should().BeFalse();
        Record.Pictures.Should().BeEquivalentTo(before.Pictures);
    }

    // Its pictures count as compared only when they were.
    [Fact]
    public async Task ACheckStoppedWhileItCompares_LeavesNoDoubleUnseen()
    {
        Picture("a.png", Small(1));
        File.Copy(Path.Combine(Folder, "a.png"), Path.Combine(Folder, "b.png"));
        var isFirst = true;
        _checks.Changed += () =>
        {
            if (isFirst && _checks.Current is { Phase: CheckPhase.Comparing }) _checks.Stop();
        };
        await RunAsync();
        (_checks.Current!.End, Record.Pairs.Count).Should().Be((CheckEnd.Stopped, 0));

        isFirst = false;
        await RunAsync();
        Record.Pairs.Should().ContainSingle();
    }

    [Fact]
    public async Task OnlyOneRunsAtATime_AndEveryStepIsTold()
    {
        Picture("a.png", Small(1));
        Picture("b.png", Small(2));
        using var gate = new ManualResetEventSlim();
        _checks.BeforeLastLook = _ => gate.Wait(PatientWaits.Guard);
        var seen = new System.Collections.Concurrent.ConcurrentQueue<CheckRun>();
        _checks.Changed += () => seen.Enqueue(_checks.Current!);

        _checks.Start(Version, LoraKind.Character, withTagger: true).Should().BeTrue();
        _checks.Start(Version, LoraKind.Character, withTagger: true).Should().BeFalse();
        gate.Set();
        await Wait.Until(() => _checks.Current!.End == CheckEnd.Done, "the end of the check");

        seen.Should().Contain(r => r.Phase == CheckPhase.Looking && r.Done == 2 && r.Total == 2).And.Contain(r => r.Phase == CheckPhase.Comparing);
        _checks.Start(Version, LoraKind.Character, withTagger: true).Should().BeTrue();
    }

    [Fact]
    public async Task AFileThatIsReplacedMeanwhile_IsNotMeasured()
    {
        Picture("a.png", Small(1));
        Picture("b.png", Small(2));
        _checks.BeforeLastLook = media =>
        {
            if (media.Name == "b.png") File.SetLastWriteTimeUtc(media.Path, DateTime.UtcNow.AddMinutes(1));
        };

        (await RunAsync()).End.Should().Be(CheckEnd.Done);

        Record.Pictures.Keys.Should().Equal("a.png");
    }

    [Fact]
    public async Task AFileInUse_IsNoFaultOfIts_AndOneNoProgramCanHoldIs()
    {
        Picture("a.png", Small(1));
        var held = Picture("held.png", Small(2));
        File.WriteAllBytes(Path.Combine(Folder, "huge.png"), DatasetFixture.HugePicture());
        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None)) await RunAsync();

        Record.Pictures.Select(p => (p.Key, p.Value.State)).Should().BeEquivalentTo([("a.png", MeasureState.Measured), ("huge.png", MeasureState.Unreadable)]);
        _log.Line("1 picture could not be read*").Detail.Should().Contain("held.png").And.NotContain("huge.png");
        _log.NoMessageHolds("held", "huge", "V1");
    }

    // Review round 2: after a restart nothing is remembered. Its old measure stood for it, while it was compared with nothing: a set with a known double was "ready, 100".
    [Fact]
    public async Task APictureInUse_CountsAsNotLookedAt_AlsoWhenItWasSeenBefore()
    {
        Picture("a.png", Small(1));
        Picture("b.png", Small(2));
        File.Copy(Path.Combine(Folder, "a.png"), Path.Combine(Folder, "c.png"));
        await RunAsync();
        Record.Pairs.Should().ContainSingle();

        using var restarted = New();
        using (new FileStream(Path.Combine(Folder, "c.png"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            restarted.Start(Version, LoraKind.Character, withTagger: false).Should().BeTrue();
            await Wait.Until(() => restarted.Current!.End != CheckEnd.None, "the end of the check");
        }

        restarted.Current!.End.Should().Be(CheckEnd.Done);
        Record.Pictures.Keys.Should().BeEquivalentTo("a.png", "b.png");
        Record.Pairs.Should().BeEmpty();

        restarted.Start(Version, LoraKind.Character, withTagger: false).Should().BeTrue();
        await Wait.Until(() => restarted.Current!.End != CheckEnd.None, "the end of the next check");
        Record.Pictures.Should().HaveCount(3);
        Record.Pairs.Should().ContainSingle();
    }

    [Fact]
    public async Task AFolderThatGoesAway_EndsTheRunWithASentence()
    {
        Picture("a.png", Small(1));
        _checks.BeforeLastLook = _ => Directory.Move(_fixture.PathOf("set"), _fixture.PathOf("elsewhere"));

        var run = await RunAsync();

        (run.End, run.Result).Should().Be((CheckEnd.Failed, null));
        run.Problem.Should().NotBeNullOrEmpty();
        Directory.Exists(Folder).Should().BeFalse();
    }

    [Fact]
    public async Task AFolderThatIsGoneAlready_EndsItToo()
    {
        Picture("a.png", Small(1));
        var version = Version;
        Directory.Delete(_fixture.PathOf("set"), recursive: true);

        _checks.Start(version, LoraKind.Character, withTagger: true);
        await Wait.Until(() => _checks.Current!.End == CheckEnd.Failed, "the end of the check");
        _checks.Current!.Problem.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task AResultThatCannotBeKept_IsThereAllTheSame()
    {
        Picture("a.png", Small(1));
        File.WriteAllText(Path.Combine(Folder, CheckFile.FileName), """{ "version": 9 }""");

        var run = await RunAsync();

        run.End.Should().Be(CheckEnd.Done);
        run.Problem.Should().Contain("newer");
        run.Result!.Pictures.Keys.Should().Equal("a.png");
    }

    // Two pictures of nothing are no copy of each other: that they are empty is said of each.
    [Fact]
    public async Task EmptyPictures_AreNotTheSameOne()
    {
        Picture("a.png", MadePictures.Plain(SKColors.White, 200, 200));
        Picture("b.png", MadePictures.Plain(SKColors.Black, 200, 200));

        await RunAsync();

        Record.Pairs.Should().BeEmpty();
    }

    [Fact]
    public async Task AnEmptyVersion_IsChecked()
    {
        Directory.CreateDirectory(Folder);

        (await RunAsync()).End.Should().Be(CheckEnd.Done);
        Record.Last!.Rating.Should().BeNull();
    }

    [Fact]
    public async Task TheLog_HasTheStep_WithoutAName()
    {
        Picture("a.png", Small(1));
        await RunAsync();

        _log.Line("The check of a dataset: done in * (1 picture*").Should().NotBeNull();
        _log.NoMessageHolds("a.png", "V1");
    }

    // ---------- what the tagger sees (#141) ----------

    private void Captioned(int pictures)
    {
        for (var i = 1; i <= pictures; i++)
        {
            Picture($"{i}.png", Small(i));
            _fixture.Write($@"set\V1\{i}.txt", $"a caption {i}");
        }
    }

    private string[] Asked => [.. _tagger.Asked.Select(p => Path.GetFileName(p)!)];

    [Fact]
    public async Task TheTagger_IsAskedForEachPictureOnce()
    {
        Captioned(3);

        var run = await RunAsync();

        (run.End, run.Problem, run.NotCompared).Should().Be((CheckEnd.Done, null, null));
        run.Scores!.Count.Should().Be(3);
        run.Scores.Words.Should().Equal("outdoor");
        Asked.Should().BeEquivalentTo("1.png", "2.png", "3.png");
        _tagger.Unloads.Should().Be(1);
        _log.Line("The comparison of captions with their pictures: done in * (3 pictures)");
        _log.NoMessageHolds("1.png", "V1");

        // The second time only what is new, and nothing is loaded when nothing is.
        Captioned(4);
        using var restarted = New();
        restarted.Start(Version, LoraKind.Character, withTagger: true);
        await Wait.Until(() => restarted.Current!.End == CheckEnd.Done, "the end of the check");
        restarted.Current!.Scores!.Count.Should().Be(4);
        var loads = _tagger.Loads.Count;
        (await RunAsync()).Scores!.Count.Should().Be(4);
        _tagger.Loads.Count.Should().Be(loads);
    }

    // The quick part takes a second, the tagger a minute and its download more: nobody waits for that.
    [Fact]
    public async Task TheQuickResult_IsThereWhileTheTaggerWorks_AndItsLineGetsTheLastNumbers()
    {
        Captioned(3);
        var (fetched, hold) = (new TaskCompletionSource(), new SemaphoreSlim(0));
        (_files.Gate, _tagger.Hold) = (fetched.Task, hold);
        _checks.Start(Version, LoraKind.Character, withTagger: true).Should().BeTrue();

        await Wait.Until(() => _checks.Current!.Phase == CheckPhase.Fetching && _checks.Current.Done == 100, "the download");
        var quick = _checks.Current!;
        (quick.End, quick.Total, quick.Result!.IsComplete, quick.Result.Pictures.Count).Should().Be((CheckEnd.None, 380, true, 3));
        Record.Last.Should().Be(quick.Result.Last);

        fetched.SetResult();
        hold.Release(2);
        await Wait.Until(() => _checks.Current is { Phase: CheckPhase.Reading, Done: 2 }, "two pictures");
        _checks.Current!.Total.Should().Be(3);

        // Written meanwhile: what is counted at the end is what is there then.
        _fixture.Write(@"set\V1\1.txt", "");
        hold.Release();
        await Wait.Until(() => _checks.Current!.End == CheckEnd.Done, "the end of the check");

        var line = Record.History.Should().ContainSingle("it is one check").Subject;
        (line.AtUtc, line.Fixes).Should().Be((quick.Result.Last!.AtUtc, 1));
        _checks.Current!.Result!.Last.Should().Be(line);
    }

    [Fact]
    public async Task StoppedWhileTheTaggerLooks_WhatItSawIsKept_AndTheQuickPartIsWhole()
    {
        Captioned(4);
        var hold = new SemaphoreSlim(2);
        _tagger.Hold = hold;
        _checks.Start(Version, LoraKind.Character, withTagger: true);
        await Wait.Until(() => _checks.Current is { Phase: CheckPhase.Reading, Done: 2 }, "two pictures");
        _checks.Stop();
        await Wait.Until(() => _checks.Current!.End != CheckEnd.None, "the end of the check");

        var run = _checks.Current!;
        (run.End, run.Scores!.Count, run.Result!.IsComplete).Should().Be((CheckEnd.Stopped, 2, true));
        _tagger.Unloads.Should().Be(1);
        _log.Line("The comparison of captions with their pictures: stopped after *");
    }

    [Fact]
    public async Task WithoutTheUsersWord_TheTaggerIsNotTouched()
    {
        Captioned(3);

        var run = await RunAsync(withTagger: false);

        (run.End, run.Scores!.Count, run.NotCompared, _files.Calls, _tagger.Loads.Count).Should().Be((CheckEnd.Done, 0, null, 0, 0));
    }

    // What repeats in the pictures is seen without a caption (#199).
    [Theory]
    [InlineData(9, 0)]
    [InlineData(10, 10)]
    public async Task WithoutCaptions_TheTaggerIsAsked_FromTenPicturesOn(int count, int asked)
    {
        for (var i = 0; i < count; i++) Picture($"{i}.png", Small(i));

        (await RunAsync()).End.Should().Be(CheckEnd.Done);

        Asked.Should().HaveCount(asked);
    }

    [Fact]
    public async Task WithoutACaption_ThereIsNothingToCompare()
    {
        Picture("a.png", Small(1));
        _fixture.Write(@"set\V1\a.txt", "  ");

        (await RunAsync()).End.Should().Be(CheckEnd.Done);

        _files.Calls.Should().Be(0);
    }

    [Fact]
    public async Task ATaggerThatDoesNotArrive_CostsOnlyTheComparison()
    {
        Captioned(3);
        _files.Error = new TaggerNotThereException("The download is paused.");

        var run = await RunAsync();

        (run.End, run.Problem, run.NotCompared, run.Result!.IsComplete, _tagger.Loads.Count).Should().Be((CheckEnd.Done, null, "The download is paused.", true, 0));
    }

    [Fact]
    public async Task ATaggerThatCannotBeLoaded_CostsOnlyTheComparison()
    {
        Captioned(3);
        _tagger.LoadError = new InvalidDataException(@"X:\models\tagger.onnx is no model");

        var run = await RunAsync();

        (run.End, run.NotCompared, run.Result!.IsComplete).Should().Be((CheckEnd.Done, DatasetChecks.NotLoadedText, true));
        _log.Line("The comparison of captions with their pictures: failed after *").Detail.Should().Contain("is no model");
        _log.NoMessageHolds("tagger.onnx");
    }

    [Fact]
    public async Task APictureTheTaggerCannotRead_AndOneThatChanges_AreLeftOut()
    {
        Captioned(4);
        _tagger.Score = path =>
        {
            if (path.EndsWith("2.png")) throw new IOException("in use");
            if (path.EndsWith("3.png")) File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
            return [(Half)0.5];
        };

        var run = await RunAsync();

        run.End.Should().Be(CheckEnd.Done);
        new[] { "1.png", "2.png", "3.png", "4.png" }.Where(run.Scores!.Has).Should().Equal("1.png", "4.png");
        _log.Line("2 pictures could not be shown to the tagger.").Detail.Should().Contain("2.png").And.Contain("3.png");
        run.NotCompared.Should().Be(DatasetChecks.SomeNotShownText);
        CheckWords.Ended(run).Should().Be("The tagger has looked at the pictures");
    }

    [Fact]
    public async Task WhenTheTaggerCanReadNoPicture_ItIsNotSaidToHaveLooked()
    {
        Captioned(3);
        _tagger.Score = _ => throw new IOException("in use");

        var run = await RunAsync();

        (run.End, run.NotCompared).Should().Be((CheckEnd.Done, DatasetChecks.NoneShownText));
        CheckWords.Ended(run).Should().Be("The tagger did not look at the pictures");
        _tagger.Unloads.Should().Be(1);
    }

    // What moves, and what is no picture, is not judged by its first frame.
    [Fact]
    public async Task OnlyStillPictures_AreShownToTheTagger()
    {
        Captioned(1);
        _fixture.Write(@"set\V1\broken.png", "no picture");
        _fixture.Write(@"set\V1\clip.mp4");

        await RunAsync();

        Asked.Should().Equal("1.png");
    }

    // "It's fine", said while the tagger works, is the file's by then.
    [Fact]
    public async Task WhatTheUserSaysMeanwhile_IsNotWrittenOver()
    {
        Captioned(2);
        _tagger.Score = _ =>
        {
            CheckFile.Change(Folder, r => r with { Fine = new HashSet<string> { "abc" }, Settings = r.Settings with { Trigger = "sks" } });
            return [(Half)0.5];
        };

        var run = await RunAsync();

        (Record.Fine.Single(), Record.Settings.Trigger).Should().Be(("abc", "sks"));
        run.Result.Should().BeEquivalentTo(Record);
    }

    [Fact]
    public void TheQuestion_KnowsHowMuchThereIsToFetch_AndTheAnswerHoldsWhileStudioRuns()
    {
        _files.Bytes = 379;

        _checks.BytesToFetch().Should().Be(379);
        _checks.IsTaggerDeclined.Should().BeFalse();
        _checks.IsTaggerDeclined = true;
        _checks.IsTaggerDeclined.Should().BeTrue();
    }

    // Review round 2 of #200: the first whole check after a stopped one was counted as if it had been stopped as well.
    [Fact]
    public async Task TheLineOfAWholeCheck_IsNotThatOfTheStoppedOneBefore()
    {
        // A good set: nothing repeats, and the faults of these little pictures are called fine.
        Captioned(24);
        string[][] seen = [["upper_body", "indoors", "red_jacket", "standing"], ["full_body", "outdoors", "armor", "sitting"], ["portrait", "white_background", "blue_dress", "walking"]];
        string[] views = ["looking_at_viewer", "from_side", "from_behind"];
        _tagger.Words = ["1girl", .. seen.SelectMany(w => w), .. views];
        _tagger.Score = path => int.Parse(Path.GetFileNameWithoutExtension(path), CultureInfo.InvariantCulture) is var i
            ? [.. _tagger.Words.Select(w => (Half)(w == "1girl" || seen[i % 3].Contains(w) || views[(i + i / 3) % 3] == w ? 0.9 : 0.01))] : [];
        var first = await RunAsync();
        var view = CheckView.Of(Record, Items(), LoraKind.Character, first.Scores);
        CheckFile.Change(Folder, r => r with { IsComplete = false, Fine = view.Findings.Select(f => f.Fingerprint).ToHashSet() });

        // What the tagger saw is kept, so the line is counted once.
        await RunAsync();

        CheckView.Of(Record, Items(), LoraKind.Character, _checks.Current!.Scores).Rating.Level.Should().Be(DatasetLevel.Good);
        Record.Last!.Rating.Should().Be(DatasetLevel.Good);

        // Mostly videos: the page has no word then, and the history none either.
        for (var i = 0; i < 25; i++) _fixture.Write($@"set\V1\v{i}.mp4", "");
        await RunAsync();
        CheckView.Of(Record, Items(), LoraKind.Character, _checks.Current!.Scores).Rating.Level.Should().BeNull();
        Record.Last!.Rating.Should().BeNull();

        List<DatasetPictureItem> Items() => [.. new DatasetReader().ReadContent(Version, CancellationToken.None).Items.Select(i => new DatasetPictureItem(i, new DatasetMediaKeys(), new DatasetPreviews(_fixture.Previews)))];
    }
}
