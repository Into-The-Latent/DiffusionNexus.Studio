using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Gallery.Tagging;

/// <summary>A run of "Check my pictures" (#82) on a stand-in for the tagger: which pictures, in which order, and what is kept when it ends.</summary>
public sealed class PictureChecksTests : IDisposable
{
    private readonly GalleryFixture _fixture = new();
    private readonly FakeGalleryList _list = new();
    private readonly FakeGalleryMarks _marks = new();
    private readonly FakeStudioDatabase _database = new();
    private readonly FakeLegacyImportService _import = new();
    private readonly FakeStillLook _stills = new();
    private readonly FakeTaggerFiles _files = new();
    private readonly FakePictureTagger _tagger = new();
    private readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero));
    private readonly TestLog _log = new();
    private readonly PictureChecks _checks;

    // Every state the run went through, as a page would see them.
    private readonly List<PictureCheckProgress> _seen = [];

    public PictureChecksTests()
    {
        _checks = new PictureChecks(_list, _marks, _database, _import, _stills, _files, _tagger, _clock, _log.For<PictureChecks>());
        _checks.Changed += () =>
        {
            lock (_seen) _seen.Add(_checks.Current);
        };
    }

    public void Dispose() => _fixture.Dispose();

    private PictureCheckProgress[] Seen
    {
        get { lock (_seen) return [.. _seen]; }
    }

    private static GalleryFile Listed(string path, bool isVideo = false)
    {
        var file = new FileInfo(path);
        return new GalleryFile(
            new DatasetMedia(file.Name, path, isVideo, file.Length, file.LastWriteTimeUtc, null), file.CreationTimeUtc, Path.GetDirectoryName(path)!);
    }

    /// <summary>Small files with a picture's name, listed in this order.</summary>
    private string[] Pictures(int count)
    {
        var paths = Enumerable.Range(1, count).Select(i => Path.Combine(_fixture.Root, $"p{i:000}.png")).ToArray();
        foreach (var path in paths) File.WriteAllText(path, path);
        List(paths);
        return paths;
    }

    private void List(params string[] paths) => _list.Current = FakeGalleryList.StateOf([.. paths.Select(p => Listed(p))]);

    private async Task<PictureCheckProgress> RunAsync(bool allAgain = false)
    {
        _checks.Start(allAgain);
        return await EndAsync();
    }

    private async Task<PictureCheckProgress> EndAsync()
    {
        await Wait.Until(() => !_checks.Current.IsRunning, "the run to end");
        return _checks.Current;
    }

    // ---------- which pictures ----------

    [Fact]
    public async Task EveryPictureWithoutARating_IsChecked_NewestFirst_AndSaved()
    {
        var paths = Pictures(3);
        _tagger.Say = p => new PictureTags(p == paths[1] ? "explicit" : "general", 0.7, [new GalleryTag("dog", 0.6)]);

        var end = await RunAsync();

        (end.Phase, end.Done, end.Total, end.NotChecked, end.Message).Should().Be((PictureCheckPhase.Completed, 3, 3, 0, null));
        _tagger.Asked.Should().Equal(paths, "the list has the newest first");
        var known = await _marks.GetAsync();
        known.Checks.Keys.Should().BeEquivalentTo(paths);
        known.Checks[paths[1]].RatingLabel.Should().Be("explicit");
        known.Checks.Should().OnlyContain(c => _list.Current.Files.Any(f => f.Media.Path == c.Key && GalleryNsfwRules.Counts(c.Value, f.Media)));
        (await _marks.GetTagsAsync(paths[0])).Should().Equal(new GalleryTag("dog", 0.6));
    }

    [Fact]
    public async Task WhatIsCheckedAlready_IsLeftOut_UnlessTheFileIsAnotherOne()
    {
        var paths = Pictures(4);
        _marks.Rate(paths[0], "general");
        _marks.Rate(paths[1], "explicit");
        _marks.Rate(paths[2], "general");
        File.WriteAllText(paths[1], "saved over, and of another size");
        File.SetLastWriteTimeUtc(paths[2], DateTime.UtcNow.AddMinutes(5));
        List(paths);

        await RunAsync();

        _tagger.Asked.Should().Equal(paths[1], paths[2], paths[3]);
    }

    [Fact]
    public async Task AVideo_IsNeverLookedAt()
    {
        var picture = Pictures(1)[0];
        var video = _fixture.Video("clip.mp4");
        _list.Current = FakeGalleryList.StateOf(Listed(video, isVideo: true), Listed(picture));

        (await RunAsync(allAgain: true)).Total.Should().Be(1);

        _tagger.Asked.Should().Equal(picture);
    }

    // Its tags are wanted, and his mark wins all the same.
    [Fact]
    public async Task APictureTheUserMarked_IsCheckedToo()
    {
        var path = Pictures(1)[0];
        _marks.Mark(path, isNsfw: false);

        await RunAsync();

        _tagger.Asked.Should().Equal(path);
        (await _marks.GetAsync()).Marks[path].Should().BeFalse();
    }

    [Fact]
    public async Task CheckAllAgain_IsEveryPicture_AndTheOldRatingStaysUntilTheNewOneIsThere()
    {
        var paths = Pictures(2);
        foreach (var path in paths) _marks.Rate(path, "general");
        _tagger.Say = _ => new PictureTags("explicit", 0.9, []);
        _tagger.Hold = new SemaphoreSlim(0);

        _checks.Start(allAgain: true);
        await Wait.Until(() => _tagger.Asked.Length == 1, "the first picture");
        (await _marks.GetAsync()).Checks.Values.Should().OnlyContain(c => c.RatingLabel == "general").And.HaveCount(2);
        _tagger.Hold.Release(2);
        await EndAsync();

        _tagger.Asked.Should().Equal(paths);
        (await _marks.GetAsync()).Checks.Values.Should().OnlyContain(c => c.RatingLabel == "explicit").And.HaveCount(2);
    }

    // The tagger is 380 MB.
    [Fact]
    public async Task WhenNothingIsLeftToCheck_TheTaggerIsNotEvenAskedFor()
    {
        _marks.Rate(Pictures(1)[0], "general");

        var end = await RunAsync();

        (end.Phase, end.Total).Should().Be((PictureCheckPhase.Completed, 0));
        (_files.Calls, _tagger.Loads.Count).Should().Be((0, 0));
    }

    [Fact]
    public async Task AListNobodyHasReadYet_IsRead()
    {
        Pictures(2);
        _list.AfterRefresh = _list.Current;
        _list.Current = new GalleryListState(GalleryStatus.NotRead, [], 0, 0, [], 0, null);

        (await RunAsync()).Done.Should().Be(2);
    }

    [Fact]
    public async Task ThePlan_SaysTheNumbers()
    {
        var paths = Pictures(3);
        _marks.Rate(paths[0], "general");
        _files.Bytes = 380;

        (await _checks.PlanAsync()).Should().Be(new PictureCheckPlan(2, 3, 380));
        _tagger.Loads.Should().BeEmpty();
    }

    // The page counts these as judged, the run looks at them for their tags: the question has to say why its number is another one.
    [Fact]
    public async Task ThePlan_CountsWhatTheUserMarkedHimself()
    {
        var paths = Pictures(10);
        foreach (var path in paths) _marks.Mark(path, isNsfw: false);

        (await _checks.PlanAsync()).Should().Be(new PictureCheckPlan(10, 10, 0) { UncheckedMarked = 10, AllMarked = 10 });

        _marks.Rate(paths[0], "general");
        (await _checks.PlanAsync()).Should().Be(new PictureCheckPlan(9, 10, 0) { UncheckedMarked = 9, AllMarked = 10 });
        _marks.Mark(paths[0], isNsfw: true);
        (await RunAsync()).Total.Should().Be(9, "the run is about as many as the plan says");
    }

    // ---------- folders that could not be read ----------

    private const string Away = @"X:\Fixture\Renders";

    [Fact]
    public async Task FoldersThatCouldNotBeRead_AreInThePlanAndInTheEnd_AndNamedOnlyInTheLogsDetail()
    {
        var path = Pictures(1)[0];
        _list.Current = _list.Current with { NotReachable = [Away], FoldersNotRead = 2 };

        (await _checks.PlanAsync()).Unread.Should().Be(new UnreadFolders(1, 2));
        var end = await RunAsync();

        (end.Phase, end.Done, end.Unread).Should().Be((PictureCheckPhase.Completed, 1, new UnreadFolders(1, 2)));
        _log.Line("The pictures of folders that could not be read are not checked (1 gallery folder, 2 folders inside others).").Detail.Should().Be(Away);
        _log.NoMessageHolds("Renders");

        // Now there is nothing left to check, among those it could read.
        _marks.Rate(path, "general");
        end = await RunAsync();
        (end.Phase, end.Total, end.Unread, end.FoundNone).Should().Be((PictureCheckPhase.Completed, 0, new UnreadFolders(1, 2), false));
    }

    // Between the question and its answer the drive was unplugged.
    [Fact]
    public async Task WhenAllFoldersWentAwayMeanwhile_ItSaysThatItFoundNone()
    {
        Pictures(3);
        (await _checks.PlanAsync()).Unchecked.Should().Be(3);
        _list.Current = new GalleryListState(GalleryStatus.NoneReachable, [], 0, 0, [Away], 0, null);

        var end = await RunAsync();

        (end.Phase, end.Total, end.Unread, end.FoundNone).Should().Be((PictureCheckPhase.Completed, 0, new UnreadFolders(1, 0), true));
        GalleryWords.CheckedText(end).Should().Be("Studio found no picture to check. 1 of your gallery folders could not be read.");
        _files.Calls.Should().Be(0);
    }

    // ---------- a picture that cannot be checked ----------

    [Fact]
    public async Task AFileThatCannotBeRead_CostsOnlyItself_AndIsTriedByTheNextRun()
    {
        var paths = Pictures(3);
        _tagger.Say = p => p == paths[1] ? throw new InvalidDataException("no picture") : new PictureTags("general", 1, []);

        var end = await RunAsync();

        (end.Phase, end.Done, end.Total, end.NotChecked).Should().Be((PictureCheckPhase.Completed, 2, 3, 1));
        _marks.SavedCheckPaths.Should().Equal(paths[0], paths[2]);
        var line = _log.Line("Checking pictures: done in * (2 checked, 1 could not be checked)");
        line.Detail.Should().Be($"{paths[1]}: no picture");
        _log.NoMessageHolds("p002", "p001", "general", "no picture");

        _tagger.Say = null;
        await RunAsync();
        _tagger.Asked[3..].Should().Equal(paths[1]);
    }

    [Theory]
    [InlineData("saved over")]
    [InlineData("touched")]
    [InlineData("gone")]
    public async Task AFileThatChangesWhileItIsRead_IsNotSaved(string what)
    {
        var paths = Pictures(2);
        _tagger.Say = p =>
        {
            if (p == paths[0])
            {
                if (what == "saved over") File.WriteAllText(p, "another picture, and of another size");
                if (what == "touched") File.SetLastWriteTimeUtc(p, DateTime.UtcNow.AddHours(1));
                if (what == "gone") File.Delete(p);
            }

            return new PictureTags("general", 1, []);
        };

        var end = await RunAsync();

        (end.Done, end.NotChecked).Should().Be((1, 1));
        _marks.SavedCheckPaths.Should().Equal(paths[1]);
    }

    [Fact]
    public async Task AFileThatIsGoneBeforeItsTurn_IsNotEvenShownToTheTagger()
    {
        var paths = Pictures(2);
        File.Delete(paths[0]);

        var end = await RunAsync();

        (end.Done, end.NotChecked).Should().Be((1, 1));
        _tagger.Asked.Should().Equal(paths[1]);
        _marks.SavedCheckPaths.Should().Equal(paths[1]);
    }

    // A run takes hours: the file may be another one than when it was listed. What is saved is what was seen.
    [Fact]
    public async Task AFileThatChangedSinceItWasListed_IsSavedAsItIsNow()
    {
        var path = Pictures(1)[0];
        File.WriteAllText(path, "another picture, and of another size");

        await RunAsync();

        var check = (await _marks.GetAsync()).Checks[path];
        (check.FileSize, check.FileLastWriteUtc).Should().Be((new FileInfo(path).Length, new FileInfo(path).LastWriteTimeUtc));
        GalleryNsfwRules.Belongs(check, _list.Current.Files[0].Media).Should().BeFalse("until the folders are looked at again");
    }

    // ---------- pictures that move (review round 2) ----------

    // The tagger would see the first frame alone, and SFW mode show the others sharp.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAnimatedPicture_IsLeftOut_LikeAVideo(bool allAgain)
    {
        var paths = Pictures(3);
        File.WriteAllBytes(paths[1], AnimatedFiles.Gif(frames: 2));
        List(paths);

        var end = await RunAsync(allAgain);

        _tagger.Asked.Should().Equal(paths[0], paths[2]);
        _marks.SavedCheckPaths.Should().Equal(paths[0], paths[2]);
        (end.Phase, end.Done, end.Total, end.NotChecked, end.Animated).Should().Be((PictureCheckPhase.Completed, 2, 3, 0, 1));
        await Wait.Until(() => Seen[^1].IsEnd, "the last state");
        Seen.Where(s => s.Phase == PictureCheckPhase.Checking).Select(s => s.Done).Should().Equal([0, 1, 2, 3], "it had its turn");
        _log.Line("1 animated picture was left out: the tagger looks at still pictures only").Detail.Should().Be(paths[1]);
        _log.NoMessageHolds("p002");
        (await _checks.PlanAsync()).Unchecked.Should().Be(1, "it stays not checked, and so blurred in SFW mode");
    }

    // Review round 3: every click hashed 361 MB and loaded the model, or fetched it, to end like this.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAllPicturesAreAnimated_TheTaggerIsNotEvenAskedFor_AndTheEndSaysSo(bool allAgain)
    {
        var paths = Pictures(3);
        foreach (var path in paths) File.WriteAllBytes(path, AnimatedFiles.Gif(frames: 2));
        List(paths);

        var end = await RunAsync(allAgain);

        (end.Phase, end.Done, end.Total, end.NotChecked, end.Animated).Should().Be((PictureCheckPhase.Completed, 0, 3, 0, 3));
        GalleryWords.CheckedText(end).Should().Be("0 of 3 pictures checked. 3 are animated and were left out: Studio looks at still pictures only.");
        (_files.Calls, _tagger.Loads.Count, _tagger.Asked.Length, _marks.SavedChecks.Count).Should().Be((0, 0, 0, 0));
        _log.Line("3 animated pictures were left out: the tagger looks at still pictures only").Detail.Should().Be(string.Join('\n', paths));
        _log.NoMessageHolds("p001");
    }

    [Fact]
    public async Task OneThatMayBeStillAmongThem_IsReasonEnough()
    {
        var paths = Pictures(3);
        foreach (var path in paths[..2]) File.WriteAllBytes(path, AnimatedFiles.Gif(frames: 2));
        List(paths);

        var end = await RunAsync();

        (end.Done, end.Animated, _files.Calls, _tagger.Loads.Count).Should().Be((1, 2, 1, 1));
        _tagger.Asked.Should().Equal(paths[2]);
    }

    // It may be a still picture, so the run begins, and says that it could not be checked.
    [Fact]
    public async Task OneThatCannotBeReadAmongThem_IsReasonEnoughToo()
    {
        var paths = Pictures(2);
        File.WriteAllBytes(paths[0], AnimatedFiles.Gif(frames: 2));
        List(paths);
        using var held = new FileStream(paths[1], FileMode.Open, FileAccess.Read, FileShare.None);

        var end = await RunAsync();

        (end.Done, end.NotChecked, end.Animated, _files.Calls).Should().Be((0, 1, 1, 1));
    }

    [Fact]
    public async Task AnOldRatingOfAnAnimatedPicture_IsLeftAsItIs()
    {
        var path = Pictures(1)[0];
        File.WriteAllBytes(path, AnimatedFiles.Gif(frames: 2));
        List(path);
        _marks.Rate(path, "explicit");

        (await RunAsync(allAgain: true)).Animated.Should().Be(1);

        (await _marks.GetAsync()).Checks[path].RatingLabel.Should().Be("explicit");
    }

    // ---------- a rating of the first frame alone (#101) ----------

    // As the page counts them: a safe rating counts for a picture that is known to be still, an NSFW one always.
    [Theory]
    [InlineData("general", null, true)]
    [InlineData("general", false, true)]
    [InlineData("general", true, false)]
    [InlineData("explicit", null, false)]
    [InlineData("explicit", false, false)]
    [InlineData("explicit", true, false)]
    public async Task ARatingThatDoesNotCount_IsNone(string label, bool? isStill, bool isUnchecked)
    {
        var path = Pictures(1)[0];
        _marks.Rate(path, label, isStill);

        (await _checks.PlanAsync()).Unchecked.Should().Be(isUnchecked ? 1 : 0);
        (await RunAsync()).Total.Should().Be(isUnchecked ? 1 : 0);
        _tagger.Asked.Should().HaveCount(isUnchecked ? 1 : 0);
    }

    [Fact]
    public async Task ARun_WaitsForTheLook_AndLeavesOutWhatItFoundToBeStill()
    {
        var paths = Pictures(3);
        _marks.Rate(paths[0], "general", isStill: null);
        _marks.Rate(paths[1], "general", isStill: null);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _stills.Look = async () =>
        {
            await gate.Task;
            var found = (await _marks.GetAsync()).Checks[paths[0]];
            await _marks.SetStillAsync([new StillFound(paths[0], found.FileSize, found.FileLastWriteUtc, true)]);
        };

        _checks.Start(allAgain: false);
        await Wait.Until(() => _stills.Calls == 1, "the look");
        (_checks.Current.Phase, _marks.Reads, _files.Calls).Should().Be((PictureCheckPhase.Preparing, 0, 0));
        gate.SetResult();
        await EndAsync();

        _tagger.Asked.Should().Equal(paths[1..]);
    }

    // The question must come at once: its number may be higher than what the run then looks at.
    [Fact]
    public async Task TheQuestion_DoesNotWaitForTheLook()
    {
        _marks.Rate(Pictures(1)[0], "general", isStill: null);
        _stills.Look = () => new TaskCompletionSource().Task;

        (await _checks.PlanAsync().WaitAsync(PatientWaits.Guard)).Unchecked.Should().Be(1);

        _stills.Calls.Should().Be(0);
    }

    [Fact]
    public async Task CheckAllAgain_DoesNotWaitForTheLook()
    {
        var paths = Pictures(2);
        _marks.Rate(paths[0], "general", isStill: null);
        _stills.Look = () => new TaskCompletionSource().Task;

        (await RunAsync(allAgain: true)).Done.Should().Be(2);

        _stills.Calls.Should().Be(0);
    }

    // A drive that does not answer holds the look.
    [Fact]
    public async Task Stop_EndsTheWaitForTheLook()
    {
        Pictures(1);
        _stills.Look = () => new TaskCompletionSource().Task;
        _checks.Start(allAgain: false);
        await Wait.Until(() => _stills.Calls == 1, "the look");

        _checks.Stop();

        (await EndAsync()).Phase.Should().Be(PictureCheckPhase.Stopped);
        _files.Calls.Should().Be(0);
    }

    // The import from the old app, and then the button: with the look itself. No file is opened (review round 1): a virus scanner may hold one for up to a
    // second after somebody read it, and the look and the run read the same ones.
    [Fact]
    public async Task AfterAnImport_AStillPictureIsNotTaggedAgain_AndAnAnimatedOneIsLeftOut()
    {
        var paths = Pictures(4);
        var (still, animated, nsfw, unrated) = (paths[0], paths[1], paths[2], paths[3]);
        PictureKind KindOf(string path) => path == animated || path == nsfw ? PictureKind.Animated : PictureKind.Still;
        using var look = new StillLook(_list, _marks, _database, _clock, kindOf: KindOf);
        await look.LookAsync().WaitAsync(PatientWaits.Guard);

        // Nobody announces them: only the run asks for the look.
        _marks.Rate(still, "general", isStill: null);
        _marks.Rate(animated, "general", isStill: null);
        _marks.Rate(nsfw, "explicit", isStill: null);
        var checks = new PictureChecks(_list, _marks, _database, _import, look, _files, _tagger, _clock, _log.For<PictureChecks>())
        {
            Moves = path => KindOf(path) == PictureKind.Animated,
        };
        checks.Start(allAgain: false);
        await Wait.Until(() => !checks.Current.IsRunning, "the run to end");

        _tagger.Asked.Should().Equal(unrated);
        (checks.Current.Done, checks.Current.Total, checks.Current.Animated, checks.Current.NotChecked).Should().Be((1, 2, 1, 0));
        (_marks.IsStill(still), _marks.IsStill(animated), _marks.IsStill(nsfw)).Should().Be((true, false, false));
        (await _marks.GetAsync()).Checks[animated].RatingLabel.Should().Be("general", "it is left as it is");
    }

    // ---------- batches ----------

    [Fact]
    public async Task ABatch_IsSavedAt25Pictures_AndTheRestAtTheEnd()
    {
        var paths = Pictures(60);

        await RunAsync();

        _marks.SavedChecks.Select(b => b.Length).Should().Equal(25, 25, 10);
        _marks.SavedCheckPaths.Should().Equal(paths);
    }

    [Fact]
    public async Task ABatch_IsSavedAfterTenSeconds_HoweverSmall()
    {
        Pictures(7);
        _tagger.Say = _ =>
        {
            _clock.Advance(TimeSpan.FromSeconds(4));
            return new PictureTags("general", 1, []);
        };

        await RunAsync();

        // The first one of a batch is there when its picture is done: 0, 4, 8 and 12 seconds.
        _marks.SavedChecks.Select(b => b.Length).Should().Equal(4, 3);
    }

    // The library is busy for a moment: hours of work must not end for it.
    [Fact]
    public async Task ABatchThatCannotBeSaved_GoesWithTheNextOne()
    {
        Pictures(60);
        _marks.CheckSaveError = new IOException("database is locked");
        _tagger.Say = _ =>
        {
            if (_tagger.Asked.Length == 40) _marks.CheckSaveError = null;
            return new PictureTags("general", 1, []);
        };

        var end = await RunAsync();

        (end.Phase, end.Done).Should().Be((PictureCheckPhase.Completed, 60));
        _marks.SavedCheckPaths.Should().HaveCount(60);
        _log.Line("What was found could not be saved. Studio tries again.").Detail.Should().Contain("database is locked");
    }

    [Fact]
    public async Task ALibraryThatNeverSaves_EndsTheRun()
    {
        Pictures(200);
        _marks.CheckSaveError = new IOException(@"X:\library is read-only");

        var end = await RunAsync();

        (end.Phase, end.Done, end.Message).Should().Be((PictureCheckPhase.Failed, 0, PictureChecks.NotSavedText));
        _tagger.Asked.Length.Should().BeLessThan(100);
        _log.Line("Checking pictures: failed after * (0 checked, 0 could not be checked)").Detail.Should().Contain("read-only");
        _log.NoMessageHolds("read-only");
        _tagger.Unloads.Should().Be(1);
    }

    /// <summary>The run waits before it tries its last batch again; the clock is the test's.</summary>
    private async Task LetItTryAgain(int time)
    {
        await Wait.Until(() => _clock.Timers == 1, $"the wait before try {time + 1}");
        _log.Messages.Count(m => m == "What was found could not be saved. Studio tries again.").Should().Be(time);
        _clock.Advance(TimeSpan.FromSeconds(1));
    }

    // No other batch follows that could take it along.
    [Fact]
    public async Task ALastBatchThatCannotBeSaved_IsAFailure()
    {
        Pictures(28);
        _tagger.Say = _ =>
        {
            if (_tagger.Asked.Length == 26) _marks.CheckSaveError = new IOException("the disk is full");
            return new PictureTags("general", 1, []);
        };
        _checks.Start(allAgain: false);
        await LetItTryAgain(1);
        await LetItTryAgain(2);

        var end = await EndAsync();

        (end.Phase, end.Done, end.Total, end.Message).Should().Be((PictureCheckPhase.Failed, 25, 28, PictureChecks.NotSavedText));
        _marks.SavedCheckPaths.Should().HaveCount(25, "only what was saved counts as checked");
        _clock.Timers.Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALastBatchThatIsRefusedTwice_IsSavedAtTheThirdTry(bool isStopped)
    {
        var paths = Pictures(4);
        _marks.CheckSaveError = new IOException("database is locked");
        if (isStopped) _tagger.Hold = new SemaphoreSlim(3);
        _checks.Start(allAgain: false);
        if (isStopped)
        {
            await Wait.Until(() => _tagger.Asked.Length == 4, "the picture it is stopped at");
            _checks.Stop();
        }

        await LetItTryAgain(1);
        await Wait.Until(() => _clock.Timers == 1, "the second wait");
        _marks.CheckSaveError = null;
        await LetItTryAgain(2);
        var end = await EndAsync();

        var saved = isStopped ? 3 : 4;
        (end.Phase, end.Done, end.Message).Should().Be((isStopped ? PictureCheckPhase.Stopped : PictureCheckPhase.Completed, saved, null));
        _marks.SavedCheckPaths.Should().Equal(paths[..saved]);
    }

    [Fact]
    public async Task ALibraryThatIsClosedAtTheEnd_IsNotAskedAgain()
    {
        Pictures(1);
        _marks.CheckSaveError = new LibraryNotOpenException("closed");

        (await RunAsync()).Message.Should().Be(PictureChecks.LibraryNotOpenText);

        _clock.Timers.Should().Be(0);
    }

    [Fact]
    public async Task ALibraryThatIsClosedMeanwhile_EndsTheRunAtOnce()
    {
        Pictures(200);
        _marks.CheckSaveError = new LibraryNotOpenException(@"Studio's library could not be opened: X:\studio.db");

        var end = await RunAsync();

        (end.Phase, end.Message).Should().Be((PictureCheckPhase.Failed, PictureChecks.LibraryNotOpenText));
        _tagger.Asked.Should().HaveCount(25);
    }

    // ---------- stopping ----------

    [Fact]
    public async Task AStop_KeepsWhatWasDone_AndTheNextRunGoesOnThere()
    {
        var paths = Pictures(40);
        _tagger.Hold = new SemaphoreSlim(30);
        _checks.Start(allAgain: false);
        await Wait.Until(() => _tagger.Asked.Length == 31, "the picture it is stopped at");

        _checks.Stop();
        var end = await EndAsync();

        (end.Phase, end.Done, end.Total, end.Message).Should().Be((PictureCheckPhase.Stopped, 30, 40, null));
        _marks.SavedCheckPaths.Should().Equal(paths[..30]);
        _tagger.Unloads.Should().Be(1);
        _log.Line("Checking pictures: stopped after * (30 checked, 0 could not be checked)");

        _tagger.Hold = null;
        await RunAsync();
        _tagger.Asked[31..].Should().Equal(paths[30..]);
    }

    [Fact]
    public async Task AStopWhileTheTaggerIsDownloaded_EndsIt()
    {
        Pictures(1);
        _files.Gate = new TaskCompletionSource().Task;
        _checks.Start(allAgain: false);
        await Wait.Until(() => _checks.Current.Phase == PictureCheckPhase.Fetching, "the download");
        _checks.Current.Bytes.Should().Be((100, 380));

        _checks.Stop();

        (await EndAsync()).Phase.Should().Be(PictureCheckPhase.Stopped);
        _tagger.Loads.Should().BeEmpty();
    }

    // ---------- one at a time, and what is in the way ----------

    [Fact]
    public async Task ASecondStart_BeginsNothing()
    {
        Pictures(2);
        _tagger.Hold = new SemaphoreSlim(0);
        _checks.Start(allAgain: false);
        await Wait.Until(() => _tagger.Asked.Length == 1, "the first picture");

        _checks.Start(allAgain: true);
        _checks.Forget();
        _checks.Current.IsRunning.Should().BeTrue();
        _tagger.Hold.Release(2);

        (await EndAsync()).Done.Should().Be(2);
        (_tagger.Loads.Count, _files.Calls).Should().Be((1, 1));
        _log.Line("The pictures are being checked already: a second run was not begun.");
    }

    [Fact]
    public void AStart_IsSeenAtOnce()
    {
        Pictures(1);
        _files.Gate = new TaskCompletionSource().Task;

        _checks.Start(allAgain: false);

        _checks.Current.IsRunning.Should().BeTrue();
        _checks.Stop();
    }

    [Theory]
    [InlineData(ImportPhase.CopyingDatabase)]
    [InlineData(ImportPhase.ImportingGalleryRatings)]
    public async Task WhileTheImportRuns_NothingBegins(ImportPhase phase)
    {
        Pictures(1);
        _import.Current = new ImportProgress(phase, 1, 2, null);

        var end = await RunAsync();

        (end.Phase, end.Message).Should().Be((PictureCheckPhase.Failed, PictureChecks.ImportRunsText));
        (_files.Calls, _tagger.Loads.Count).Should().Be((0, 0));
        _log.Line("The pictures are not checked now.").Detail.Should().Be(PictureChecks.ImportRunsText);
    }

    [Theory]
    [InlineData(DatabaseStatus.NotInitialized, PictureChecks.LibraryOpeningText)]
    [InlineData(DatabaseStatus.Opening, PictureChecks.LibraryOpeningText)]
    [InlineData(DatabaseStatus.Unavailable, PictureChecks.LibraryNotOpenText)]
    public async Task WhileTheLibraryIsNotOpen_NothingBegins(DatabaseStatus status, string message)
    {
        Pictures(1);
        _database.SetStatus(status, @"X:\studio.db is locked");

        var end = await RunAsync();

        (end.Phase, end.Message).Should().Be((PictureCheckPhase.Failed, message));
        _files.Calls.Should().Be(0);
    }

    [Fact]
    public async Task ATaggerThatDoesNotArrive_IsSaid()
    {
        Pictures(1);
        _files.Error = new TaggerNotThereException("The download of the picture tagger was cancelled.");

        var end = await RunAsync();

        (end.Phase, end.Message).Should().Be((PictureCheckPhase.Failed, "The download of the picture tagger was cancelled."));
        _tagger.Loads.Should().BeEmpty();
    }

    [Fact]
    public async Task ATaggerThatCannotBeLoaded_IsSaid()
    {
        Pictures(1);
        _tagger.LoadError = new InvalidDataException(@"X:\models\tagger.onnx is no model");

        var end = await RunAsync();

        (end.Phase, end.Message).Should().Be((PictureCheckPhase.Failed, PictureChecks.NotLoadedText));
        _log.Line("Loading the tagger: failed after *").Detail.Should().Contain("is no model");
        _log.NoMessageHolds("tagger.onnx");
        _tagger.Asked.Should().BeEmpty();
    }

    [Fact]
    public async Task AnErrorNobodyExpected_EndsTheRun_AndTheNextOneCanBegin()
    {
        Pictures(1);
        _marks.ReadError = new IOException(@"X:\studio.db cannot be read");

        var end = await RunAsync();

        (end.Phase, end.Message).Should().Be((PictureCheckPhase.Failed, PictureChecks.BrokeOffText));
        _log.Line("The pictures were not checked.");
        _marks.ReadError = null;
        (await RunAsync()).Phase.Should().Be(PictureCheckPhase.Completed);
    }

    // ---------- what a page sees ----------

    [Fact]
    public async Task TheStates_GoFromTheDownloadToTheEnd()
    {
        Pictures(3);
        var gate = new TaskCompletionSource();
        _files.Gate = gate.Task;
        _checks.Start(allAgain: false);
        await Wait.Until(() => _checks.Current.Phase == PictureCheckPhase.Fetching, "the download");
        gate.SetResult();
        await EndAsync();
        await Wait.Until(() => Seen[^1].IsEnd, "the last state");

        Seen.Select(s => s.Phase).Distinct().Should().Equal(
            PictureCheckPhase.Preparing, PictureCheckPhase.Fetching, PictureCheckPhase.Loading, PictureCheckPhase.Checking, PictureCheckPhase.Completed);
        Seen.Where(s => s.Phase == PictureCheckPhase.Checking).Select(s => s.Done).Should().Equal(0, 1, 2, 3);
        _tagger.Loads.Single().Threads.Should().Be(PictureChecks.Threads(Environment.ProcessorCount));
        _tagger.Unloads.Should().Be(1);
    }

    [Fact]
    public async Task HowLongItWillTake_IsSaidFromTheTwentiethPictureOn_ByTheSpeedSoFar()
    {
        Pictures(50);
        _tagger.Say = _ =>
        {
            _clock.Advance(TimeSpan.FromSeconds(2));
            return new PictureTags("general", 1, []);
        };

        await RunAsync();
        await Wait.Until(() => Seen[^1].IsEnd, "the last state");

        var checking = Seen.Where(s => s.Phase == PictureCheckPhase.Checking).ToDictionary(s => s.Done, s => s.Left);
        checking[19].Should().BeNull();
        checking[20].Should().Be(TimeSpan.FromSeconds(60));
        checking[45].Should().Be(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 1)]
    [InlineData(32, 16)]
    public void TheModel_GetsHalfOfTheProcessor(int processors, int threads) => PictureChecks.Threads(processors).Should().Be(threads);

    [Fact]
    public async Task AnEndThatWasRead_IsGone_AndAPageThatThrowsStopsNothing()
    {
        Pictures(2);
        _checks.Changed += () => throw new InvalidOperationException("Fixture: a page that went away.");

        (await RunAsync()).Done.Should().Be(2);
        _checks.Forget();

        _checks.Current.Phase.Should().Be(PictureCheckPhase.Idle);
    }

    [Fact]
    public async Task ABatch_IsALineForWhoeverLooksForAFault_NotOneForTheUser()
    {
        Pictures(30);

        await RunAsync();

        _log.Log.Lines.Where(l => l.Message.Contains("saved in")).Should().HaveCount(2).And.OnlyContain(l => l.Level == DiffusionNexus.Studio.Core.Logging.LineLevel.Debug);
        _log.Log.Lines.Count(l => l.Level != DiffusionNexus.Studio.Core.Logging.LineLevel.Debug).Should().Be(3, "the tagger is loaded, the run begins, the run ends");
    }
}
