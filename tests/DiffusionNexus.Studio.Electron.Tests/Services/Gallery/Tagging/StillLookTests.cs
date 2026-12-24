using System.Collections;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Gallery.Tagging;

/// <summary>
/// The look for rated pictures that are still (#101): which files, when, and what is noted. The files are made up, but for the last test: what they
/// are, and their size and time, is what the test says.
/// </summary>
public sealed class StillLookTests : IDisposable
{
    private const string Name = "Looking which rated pictures are still";

    private static readonly DateTime Written = new(2026, 11, 5, 10, 20, 30, 123, DateTimeKind.Utc);

    private readonly FakeGalleryList _list = new() { Current = NotRead };
    private readonly FakeGalleryMarks _marks = new();
    private readonly FakeStudioDatabase _database = new();
    private readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero));
    private readonly TestLog _log = new();

    // When set, each look waits for one release of it.
    private SemaphoreSlim? _hold;

    // What the files are, and as what they are on the disk; without an entry: still, and as they are listed.
    private readonly Dictionary<string, PictureKind> _kinds = [];
    private readonly Dictionary<string, SeenFile> _onDisk = [];

    // Runs in the middle of a look at the path.
    private Action<string>? _during;

    private readonly Lock _gate = new();
    private readonly List<string> _asked = [];
    private int _running;
    private int _most;

    private readonly StillLook _look;

    private static GalleryListState NotRead => new(GalleryStatus.NotRead, [], 0, 0, [], 0, null);

    public StillLookTests() => _look = NewLook();

    public void Dispose()
    {
        _hold?.Release(10_000);
        _look.Dispose();
    }

    private StillLook NewLook() => new(_list, _marks, _database, _clock, _log.For<StillLook>(), KindOf, Seen);

    /// <summary>The guard only ends a test that would hang.</summary>
    private Task LookAsync() => _look.LookAsync().WaitAsync(PatientWaits.Guard);

    private string[] Asked
    {
        get { lock (_gate) return [.. _asked]; }
    }

    private PictureKind KindOf(string path)
    {
        lock (_gate)
        {
            _asked.Add(path);
            _most = Math.Max(_most, ++_running);
        }

        try
        {
            _hold?.Wait();
            _during?.Invoke(path);
            lock (_gate) return _kinds.GetValueOrDefault(path, PictureKind.Still);
        }
        finally
        {
            lock (_gate) _running--;
        }
    }

    private SeenFile Seen(string path)
    {
        lock (_gate) return _onDisk.GetValueOrDefault(path, new SeenFile(100, Written, true));
    }

    private void OnDisk(string path, long length, DateTime written, bool isOnThisPc = true)
    {
        lock (_gate) _onDisk[path] = new SeenFile(length, written, isOnThisPc);
    }

    private static string PathOf(string name) => @"X:\Fixture\Gallery\" + name;

    private static string[] Paths(int count) => [.. Enumerable.Range(0, count).Select(i => PathOf($"p{i:0000}.png"))];

    private static GalleryFile File(string path, bool isVideo = false) =>
        new(new DatasetMedia(Path.GetFileName(path), path, isVideo, 100, Written, null), Written, @"X:\Fixture\Gallery");

    /// <summary>Known to the list, which says nothing about it.</summary>
    private void List(params string[] paths) => _list.Current = FakeGalleryList.StateOf([.. paths.Select(p => File(p))]);

    private void Rate(string label, params string[] paths)
    {
        foreach (var path in paths) _marks.RateAs(path, new GalleryCheck(label, 0.9, 100, Written, null));
    }

    // ---------- when ----------

    [Fact]
    public async Task BeforeTheListIsRead_NothingIsAskedOfAnybody()
    {
        Rate("general", PathOf("a.png"));

        _marks.RaiseChanged();
        _database.RaiseChanged();
        await LookAsync();

        (_marks.NotLookedAtReads, _marks.Reads, Asked.Length).Should().Be((0, 0, 0));
        _log.Messages.Should().BeEmpty();
    }

    [Theory]
    [InlineData(DatabaseStatus.NotInitialized)]
    [InlineData(DatabaseStatus.Opening)]
    [InlineData(DatabaseStatus.Unavailable)]
    public async Task WhileTheLibraryIsNotReady_NothingHappens_AndWhenItIsItBeginsByItself(DatabaseStatus status)
    {
        var path = PathOf("a.png");
        Rate("general", path);
        _database.Status = status;
        List(path);
        _list.RaiseChanged();
        await LookAsync();
        (_marks.NotLookedAtReads, _marks.Reads, Asked.Length).Should().Be((0, 0, 0));

        _database.SetStatus(DatabaseStatus.Ready);

        await Wait.Until(() => _marks.IsStill(path) == true, "the look");
    }

    [Fact]
    public async Task ItFollowsTheList_AndTheRatings_ByItself()
    {
        var (a, b) = (PathOf("a.png"), PathOf("b.png"));
        Rate("general", a);
        _list.AfterRefresh = FakeGalleryList.StateOf(File(a), File(b));

        await _list.RefreshAsync();
        await Wait.Until(() => _marks.IsStill(a) == true, "the look after the list was read");

        Rate("general", b);
        _marks.RaiseChanged();
        await Wait.Until(() => _marks.IsStill(b) == true, "the look after an import");
    }

    // A window that is opened when the list is known already hears of nothing.
    [Fact]
    public async Task AListThatWasReadBefore_IsLookedAtAtOnce()
    {
        var path = PathOf("a.png");
        Rate("general", path);
        List(path);

        using var look = NewLook();

        await Wait.Until(() => _marks.IsStill(path) == true, "the look");
    }

    // ---------- which files ----------

    [Fact]
    public async Task OnlyListedPictures_WithARatingThatIsTheirs_AndThatNobodyLookedAt()
    {
        var (due, nsfw, other, older, video, still, animated, outside, unrated) =
            (PathOf("due.png"), PathOf("nsfw.png"), PathOf("another size.png"), PathOf("another time.png"), PathOf("clip.mp4"),
                PathOf("still.png"), PathOf("animated.gif"), @"X:\Elsewhere\a.png", PathOf("unrated.png"));
        Rate("general", due, video, outside);
        Rate("explicit", nsfw);
        _marks.RateAs(other, new GalleryCheck("general", 0.9, 99, Written, null));
        _marks.RateAs(older, new GalleryCheck("general", 0.9, 100, Written.AddMinutes(-1), null));
        _marks.RateAs(still, new GalleryCheck("general", 0.9, 100, Written, true));
        _marks.RateAs(animated, new GalleryCheck("general", 0.9, 100, Written, false));
        _list.Current = FakeGalleryList.StateOf(
            File(due), File(nsfw), File(other), File(older), File(video, isVideo: true), File(still), File(animated), File(unrated));

        await LookAsync();

        Asked.Should().BeEquivalentTo(due, nsfw);
        _log.Line(Name + ": started").Detail.Should().Be("2 pictures", "the others are not even counted");
        (_marks.IsStill(due), _marks.IsStill(nsfw)).Should().Be((true, true));
        (_marks.IsStill(other), _marks.IsStill(older), _marks.IsStill(video), _marks.IsStill(outside)).Should().Be((null, null, null, null));
        (_marks.IsStill(still), _marks.IsStill(animated)).Should().Be((true, false), "each file is looked at once");
    }

    [Fact]
    public async Task APath_IsTheSameInAnyCase()
    {
        Rate("general", PathOf("Küste.png").ToUpperInvariant());
        List(PathOf("Küste.png"));

        await LookAsync();

        _marks.IsStill(PathOf("küste.png")).Should().BeTrue();
    }

    [Theory]
    [InlineData((int)PictureKind.Still, true)]
    [InlineData((int)PictureKind.Animated, false)]
    [InlineData((int)PictureKind.NotAPicture, false)]
    public async Task OnlyAStillPicture_IsNotedAsStill(int kind, bool isStill)
    {
        var path = PathOf("a.png");
        Rate("general", path);
        List(path);
        _kinds[path] = (PictureKind)kind;

        await LookAsync();

        _marks.IsStill(path).Should().Be(isStill);
    }

    // The rating's time may be a fraction of a second away from the file's, and is the only one the library knows it by.
    [Fact]
    public async Task WhatWasFound_IsSaidOfTheRating_ByItsOwnSizeAndTime()
    {
        var path = PathOf("a.png");
        var rated = Written.AddMilliseconds(-400);
        _marks.RateAs(path, new GalleryCheck("general", 0.9, 100, rated, null));
        List(path);

        await LookAsync();

        _marks.StillBatches.Should().ContainSingle().Which.Should().Equal(new StillFound(path, 100, rated, true));
        _marks.IsStill(path).Should().BeTrue();
    }

    // ---------- a file that cannot be told ----------

    [Theory]
    [InlineData(101, 0)]
    [InlineData(100, 1)]
    public async Task AFileThatChangesDuringTheLook_IsNotNoted_AndIsLookedAtByTheNextPass(long length, int ticks)
    {
        var (path, other) = (PathOf("a.png"), PathOf("b.png"));
        Rate("general", path, other);
        List(path, other);
        _during = p =>
        {
            if (p == path) OnDisk(path, length, Written.AddTicks(ticks));
        };
        using var hold = _marks.StillHold = new SemaphoreSlim(0);

        // What is noted of the other one makes one more pass, which may already see this file as it was again.
        var look = LookAsync();
        await Wait.Until(() => _marks.StillBatches.Length == 1, "the end of the pass");
        _marks.StillBatches[0].Select(f => f.Path).Should().Equal(other);

        _during = null;
        OnDisk(path, 100, Written);
        hold.Release(10);
        await look;
        await LookAsync();
        _marks.IsStill(path).Should().BeTrue();
    }

    // The list is from before: what is in the file now was never rated.
    [Fact]
    public async Task AFileThatIsAnotherOneThanTheListed_IsNotEvenOpened()
    {
        var path = PathOf("a.png");
        Rate("general", path);
        List(path);
        OnDisk(path, 5, Written);

        await LookAsync();

        Asked.Should().BeEmpty();
        _marks.IsStill(path).Should().BeNull();
        _log.Line(Name + ": done in *").Detail.Should().Be($"{path}: it is another file than the one that was listed");
    }

    // Review round 1: whoever opens a file that a cloud folder keeps online only downloads it, and nobody asked for this look.
    [Fact]
    public async Task AFileThatIsNotOnThisPc_IsNeverOpened_AndIsLookedAtWhenItIs()
    {
        var (path, other) = (PathOf("in the cloud.png"), PathOf("here.png"));
        Rate("general", path, other);
        List(path, other);
        OnDisk(path, 100, Written, isOnThisPc: false);

        await LookAsync();
        await LookAsync();

        Asked.Should().Equal(other);
        _marks.StillBatches.SelectMany(b => b).Select(f => f.Path).Should().Equal(other);
        _marks.IsStill(path).Should().BeNull("a safe rating of it does not count");
        var end = _log.Log.Lines.First(l => l.Message.StartsWith(Name + ": done in", StringComparison.Ordinal));
        end.Message.Should().EndWith("(1 still, 0 not still, 1 could not be read)");
        end.Detail.Should().Be($"{path}: it is not on this PC");

        OnDisk(path, 100, Written);
        await LookAsync();
        (Asked.Length, _marks.IsStill(path)).Should().Be((2, true));
    }

    [Theory]
    [InlineData(0x00000020, true)]
    [InlineData(0x00000020 | 0x00000400, true)] // A link, or a cloud folder's file that is here.
    [InlineData(0x00000020 | 0x00080000, true)] // "Always keep on this device".
    [InlineData(0x00000020 | 0x00001000, false)] // Offline.
    [InlineData(0x00000020 | 0x00040000, false)] // Recall on open.
    [InlineData(0x00000020 | 0x00400000, false)] // Recall on data access.
    [InlineData(0x00000020 | 0x00000400 | 0x00001000 | 0x00100000 | 0x00400000, false)] // As a cloud folder has it.
    public void WhetherAFileIsOnThisPc_IsInItsAttributes(int attributes, bool isOnThisPc) =>
        SeenFile.IsHere((FileAttributes)attributes).Should().Be(isOnThisPc);

    [Fact]
    public async Task AFileThatCannotBeRead_CostsOnlyItself_AndIsTriedByTheNextPass()
    {
        var paths = Paths(3);
        Rate("general", paths);
        List(paths);
        _during = p =>
        {
            if (p == paths[1]) throw new IOException("the file is in use");
        };

        await LookAsync();
        paths.Select(_marks.IsStill).Should().Equal(true, null, true);

        _during = null;
        await LookAsync();
        _marks.IsStill(paths[1]).Should().BeTrue();
        Asked.Count(p => p == paths[0]).Should().Be(1);
    }

    // ---------- passes ----------

    // Every pass asks once which ratings nobody has looked at. Whatever else was owed would have been before the last one.
    [Fact]
    public async Task ChangesDuringAPass_MakeOneMore_AndNotTwo()
    {
        var path = PathOf("a.png");
        Rate("general", path);
        List(path);
        _hold = new SemaphoreSlim(0);
        _marks.RaiseChanged();
        await Wait.Until(() => Asked.Length == 1, "the first pass");

        _marks.RaiseChanged();
        _list.RaiseChanged();
        _database.RaiseChanged();
        var next = LookAsync();
        (_marks.NotLookedAtReads, next.IsCompleted).Should().Be((1, false), "one pass at a time");

        // What this one notes is a change too.
        _hold.Release();
        await next;
        _marks.NotLookedAtReads.Should().Be(2);
        await LookAsync();
        (_marks.NotLookedAtReads, Asked.Length).Should().Be((3, 1));
    }

    // ---------- nothing to do (review round 1) ----------

    /// <summary>
    /// One picture that was looked at, and a rating of a file that is not listed, which nobody ever looks at. The last pass found nothing to look at.
    /// </summary>
    private async Task<string> SettledAsync()
    {
        var path = PathOf("a.png");
        Rate("general", path, @"X:\Elsewhere\a.png");
        List(path);
        await LookAsync();
        await LookAsync();
        _marks.IsStill(path).Should().BeTrue();
        return path;
    }

    // Every focus, every star and every batch of the tagger makes one, and reading 50,000 ratings takes 200 ms.
    [Fact]
    public async Task AnIdlePass_AsksOneQuestion_AndReadsNoRating()
    {
        await SettledAsync();
        var (reads, questions, lines) = (_marks.Reads, _marks.NotLookedAtReads, _log.Log.Lines.Count);

        await LookAsync();
        _list.Current = _list.Current with { Favorites = new HashSet<string>() };
        await LookAsync();
        await _marks.SetMarkAsync([PathOf("a.png")], true);
        await LookAsync();

        _marks.Reads.Should().Be(reads);
        _marks.NotLookedAtReads.Should().BeInRange(questions + 3, questions + 4, "the mark announces itself");
        _log.Log.Lines.Should().HaveCount(lines);
    }

    [Fact]
    public async Task ANewRating_IsLookedAt_AfterAnIdlePass()
    {
        await SettledAsync();
        var path = PathOf("new.png");
        List(PathOf("a.png"), path);
        await LookAsync();
        var reads = _marks.Reads;
        await LookAsync();
        _marks.Reads.Should().Be(reads, "it is known again that there is nothing");

        Rate("general", path);
        await LookAsync();

        _marks.IsStill(path).Should().BeTrue();
    }

    // One goes and one comes: there are as many as before.
    [Fact]
    public async Task ANewRating_InThePlaceOfOneThatWasReplaced_IsLookedAt()
    {
        await SettledAsync();
        var path = PathOf("b.png");
        List(PathOf("a.png"), path);
        await LookAsync();

        _marks.RateAs(@"X:\Elsewhere\a.png", new GalleryCheck("general", 0.9, 100, Written, true));
        Rate("general", path);
        await LookAsync();

        _marks.IsStill(path).Should().BeTrue();
    }

    // The tagger replaced it: the highest number may stay the same.
    [Fact]
    public async Task ARatingThatIsLookedAtNow_MakesOneFullPass()
    {
        Rate("general", @"X:\Elsewhere\b.png");
        await SettledAsync();
        var reads = _marks.Reads;

        _marks.RateAs(@"X:\Elsewhere\b.png", new GalleryCheck("general", 0.9, 100, Written, true));
        await LookAsync();
        await LookAsync();

        _marks.Reads.Should().Be(reads + 1);
    }

    // A gallery folder that is switched on, or a file that is what it was when it was rated.
    [Fact]
    public async Task OtherFiles_AreLookedThrough_ThoughNoRatingChanged()
    {
        var path = await SettledAsync();

        _list.Current = FakeGalleryList.StateOf(File(path), File(@"X:\Elsewhere\a.png"));
        await LookAsync();

        _marks.IsStill(@"X:\Elsewhere\a.png").Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AfterAReadThatFailed_ThePassIsAFullOne(bool isTheQuestion)
    {
        await SettledAsync();
        var error = new IOException("Fixture: the disk is gone.");
        if (isTheQuestion)
        {
            _marks.NotLookedAtError = error;
        }
        else
        {
            _marks.ReadError = error;
            Rate("general", @"X:\Elsewhere\b.png");
        }

        await LookAsync();
        var reads = _marks.Reads;
        _marks.NotLookedAtError = _marks.ReadError = null;
        await LookAsync();

        _marks.Reads.Should().Be(reads + 1);
    }

    // Were the question asked after the ratings are read, this one's number would be in the answer, and nobody would ever look at it.
    [Fact]
    public async Task ARatingThatComesWhileTheRatingsAreRead_IsNotMissed()
    {
        var path = PathOf("a.png");
        List(path);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _marks.ReadGate = gate.Task;
        var look = LookAsync();
        await Wait.Until(() => _marks.Reads == 1, "the read, which has its answer already");
        Rate("general", path);
        gate.SetResult();
        await look;
        _marks.IsStill(path).Should().BeNull();

        await LookAsync();

        _marks.IsStill(path).Should().BeTrue();
    }

    [Fact]
    public async Task APassThatNotesNothing_MakesNoFurther()
    {
        var path = PathOf("a.png");
        Rate("general", path);
        List(path);
        _during = _ => throw new IOException("Fixture: never readable.");

        await LookAsync();
        await LookAsync();

        // Something was to be looked at, so each of them is a full one.
        (_marks.NotLookedAtReads, _marks.Reads, Asked.Length, _marks.StillBatches.Length).Should().Be((2, 2, 2, 0));
    }

    [Fact]
    public async Task WhoeverAsksDuringAPass_WaitsForTheOneThatKnowsWhatIsThereNow()
    {
        var (a, b) = (PathOf("a.png"), PathOf("b.png"));
        Rate("general", a);
        List(a);
        _hold = new SemaphoreSlim(0);
        var first = LookAsync();
        await Wait.Until(() => Asked.Length == 1, "the first pass");

        List(a, b);
        Rate("general", b);
        var second = LookAsync();

        _hold.Release();
        await first;
        await Wait.Until(() => Asked.Length == 2, "the second pass");
        second.IsCompleted.Should().BeFalse();
        _hold.Release();
        await second;
        (_marks.IsStill(a), _marks.IsStill(b)).Should().Be((true, true));
    }

    [Fact]
    public async Task WhoeverWaitsNoLonger_StopsOnlyHisWaiting()
    {
        var path = PathOf("a.png");
        Rate("general", path);
        List(path);
        _hold = new SemaphoreSlim(0);
        using var cancel = new CancellationTokenSource();
        var look = _look.LookAsync(cancel.Token);
        await Wait.Until(() => Asked.Length == 1, "the pass");

        await cancel.CancelAsync();

        await ((Func<Task>)(() => look)).Should().ThrowAsync<OperationCanceledException>();
        _hold.Release();
        await Wait.Until(() => _marks.IsStill(path) == true, "the pass, which goes on");
    }

    // ---------- how ----------

    // Held at the fourth: were there more at once, they would be here too, because nothing keeps them.
    [Fact]
    public async Task FourAtOnce_AndTheFirstOfTheListFirst()
    {
        var paths = Paths(20);
        Rate("general", [.. paths.Reverse()]);
        List(paths);
        _hold = new SemaphoreSlim(0);

        var look = LookAsync();
        await Wait.Until(() => Asked.Length == 4, "four looks");
        Asked.Should().BeEquivalentTo(paths[..4]);
        _hold.Release(20);
        await look;

        lock (_gate) _most.Should().Be(4);
        paths.Select(_marks.IsStill).Should().OnlyContain(s => s == true);
    }

    // The clock stands still, so only the number decides.
    [Fact]
    public async Task FiveHundredAreSavedAtOnce_AndTheRestAtTheEnd()
    {
        var paths = Paths(1100);
        Rate("general", paths);
        List(paths);

        await LookAsync();

        _marks.StillBatches.Select(b => b.Length).Should().Equal(500, 500, 100);
        paths.Select(_marks.IsStill).Should().OnlyContain(s => s == true);
    }

    [Fact]
    public async Task WhatIsThereTwoSecondsAfterTheLastSave_IsSaved_ThoughOthersAreStillLookedAt()
    {
        var paths = Paths(3);
        Rate("general", paths);
        List(paths);
        _hold = new SemaphoreSlim(0);
        var look = LookAsync();
        await Wait.Until(() => Asked.Length == 3, "three looks");

        _clock.Advance(TimeSpan.FromSeconds(2));
        _hold.Release();

        await Wait.Until(() => _marks.StillBatches.Length == 1, "the batch");
        look.IsCompleted.Should().BeFalse();
        _hold.Release(2);
        await look;
        paths.Select(_marks.IsStill).Should().OnlyContain(s => s == true);
    }

    // Review round 1: each of a slow drive's results would be a save, and a change for every window, once the first two seconds were over.
    [Fact]
    public async Task TheTwoSeconds_AreCountedFromTheLastSave_NotFromTheBeginning()
    {
        var paths = Paths(4);
        Rate("general", paths);
        List(paths);
        _hold = new SemaphoreSlim(0);
        var look = LookAsync();
        await Wait.Until(() => Asked.Length == 4, "four looks");
        _clock.Advance(TimeSpan.FromSeconds(2));
        _hold.Release();
        await Wait.Until(() => _marks.StillBatches.Length == 1, "the first batch");

        _hold.Release(3);
        await look;

        _marks.StillBatches.Select(b => b.Length).Should().Equal([1, 3], "the clock has not moved since the first one");
    }

    [Fact]
    public async Task BeforeTwoSeconds_NothingIsSavedButAtTheEnd()
    {
        var paths = Paths(3);
        Rate("general", paths);
        List(paths);
        _hold = new SemaphoreSlim(0);
        var look = LookAsync();
        await Wait.Until(() => Asked.Length == 3, "three looks");

        _clock.Advance(TimeSpan.FromSeconds(2) - TimeSpan.FromTicks(1));
        _hold.Release(3);
        await look;

        _marks.StillBatches.Should().ContainSingle().Which.Should().HaveCount(3);
    }

    /// <summary>Files that count how often one of them is asked for.</summary>
    private sealed class CountedFiles(GalleryFile[] files) : IReadOnlyList<GalleryFile>
    {
        public int Gets { get; private set; }

        public GalleryFile this[int index]
        {
            get
            {
                Gets++;
                return files[index];
            }
        }

        public int Count => files.Length;

        public IEnumerator<GalleryFile> GetEnumerator() => throw new NotSupportedException("one after the other by its number");

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // Every change of the library and every focus makes a pass, over a gallery of 30,000 files.
    [Fact]
    public async Task TheListIsGoneThroughOnce_AsLongAsItsFilesAreTheSame()
    {
        var paths = Paths(1000);
        var files = new CountedFiles([.. paths.Select(p => File(p))]);
        _list.Current = FakeGalleryList.StateOf() with { Files = files };
        await LookAsync();
        files.Gets.Should().Be(0, "there is nothing to look for");

        Rate("general", paths[7]);
        _during = _ => throw new IOException("Fixture: never readable.");
        await LookAsync();
        var first = files.Gets;
        first.Should().BeGreaterThanOrEqualTo(1000);

        _list.Current = _list.Current with { Favorites = new HashSet<string>() };
        await LookAsync();
        (files.Gets - first).Should().BeLessThan(10);

        _list.Current = _list.Current with { Files = new CountedFiles([.. paths[..7].Select(p => File(p))]) };
        await LookAsync();
        Asked.Should().HaveCount(2, "it is not listed any more");
    }

    // ---------- the library refuses ----------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALibraryThatCannotBeRead_IsSaidOnce_AndAskedAgain(bool isTheQuestion)
    {
        var path = PathOf("a.png");
        Rate("general", path);
        List(path);
        if (isTheQuestion) _marks.NotLookedAtError = new IOException("Fixture: the disk is gone.");
        else _marks.ReadError = new IOException("Fixture: the disk is gone.");

        await LookAsync();
        await LookAsync();
        _log.Line("Studio could not find out which rated pictures are still.*").Level.Should().Be(LineLevel.Warning);

        _marks.NotLookedAtError = _marks.ReadError = null;
        await LookAsync();
        _marks.IsStill(path).Should().BeTrue();
    }

    [Fact]
    public async Task WhatCannotBeSaved_IsSaidOnce_AndLookedAtAgain()
    {
        var path = PathOf("a.png");
        Rate("general", path);
        List(path);
        _marks.StillError = new IOException("Fixture: the disk is full.");

        await LookAsync();
        await LookAsync();
        _log.Line("Which rated pictures are still could not be saved.*").Level.Should().Be(LineLevel.Warning);
        Stopped().Should().Equal(LineLevel.Info, LineLevel.Debug);

        _marks.StillError = null;
        await LookAsync();
        _marks.IsStill(path).Should().BeTrue();

        // What was saved is a change, so one more pass is owed (review round 2): it must have ended before the next failure is set up, or it would
        // take that one for itself, whenever its thread comes late.
        await LookAsync();

        // After one that worked, the next failure is news.
        Rate("general", path);
        _marks.StillError = new IOException("Fixture: the disk is full.");
        await LookAsync();
        Stopped().Should().Equal(LineLevel.Info, LineLevel.Debug, LineLevel.Info);
        _log.Log.Lines.Count(l => l.Level == LineLevel.Warning).Should().Be(2);
    }

    private IEnumerable<LineLevel> Stopped() =>
        _log.Log.Lines.Where(l => l.Message.StartsWith(Name + ": stopped after", StringComparison.Ordinal)).Select(l => l.Level);

    // A pass that had nothing to save says nothing about saving.
    [Fact]
    public async Task APassThatSavedNothing_DoesNotMakeTheNextRefusalNews()
    {
        var path = PathOf("a.png");
        Rate("general", path);
        List(path);
        _marks.StillError = new IOException("Fixture: the disk is full.");
        await LookAsync();
        _during = _ => throw new IOException("the file is in use");
        await LookAsync();
        _during = null;

        await LookAsync();

        Stopped().Should().Equal(LineLevel.Info, LineLevel.Debug);
        _log.Log.Lines.Count(l => l.Level == LineLevel.Warning).Should().Be(1);
    }

    [Fact]
    public async Task ALibraryThatIsClosedMeanwhile_IsNoFault()
    {
        Rate("general", PathOf("a.png"));
        List(PathOf("a.png"));
        _marks.StillError = new LibraryNotOpenException("Fixture");
        await LookAsync();

        _marks.ReadError = new LibraryNotOpenException("Fixture");
        await LookAsync();

        _marks.NotLookedAtError = new LibraryNotOpenException("Fixture");
        await LookAsync();

        _log.Log.Lines.Should().NotContain(l => l.Level == LineLevel.Warning || l.Level == LineLevel.Error);
    }

    // ---------- the end ----------

    [Fact]
    public async Task Disposed_ItListensToNobody_AndAPassEndsWithoutANote()
    {
        var paths = Paths(10);
        Rate("general", paths);
        List(paths);
        (_list.Listeners, _marks.Listeners, _database.ChangedSubscribers).Should().Be((1, 1, 1));
        _hold = new SemaphoreSlim(0);
        var look = LookAsync();
        await Wait.Until(() => Asked.Length == 4, "the pass");

        _look.Dispose();
        (_list.Listeners, _marks.Listeners, _database.ChangedSubscribers).Should().Be((0, 0, 0));
        _hold.Release(100);
        await look;

        Asked.Should().HaveCount(4, "the others are not begun");
        _marks.StillBatches.Should().BeEmpty();
        _log.Line(Name + ": stopped after *");

        await LookAsync();
        _marks.Reads.Should().Be(1);
    }

    // ---------- the log ----------

    [Fact]
    public async Task TheLog_HasTheNumbers_AndTheFilesOnlyInTheDetail()
    {
        var paths = Paths(6);
        Rate("general", paths);
        List(paths);
        (_kinds[paths[0]], _kinds[paths[1]]) = (PictureKind.Animated, PictureKind.NotAPicture);
        _during = p =>
        {
            if (p == paths[5]) throw new IOException("the file is in use");
        };

        await LookAsync();

        // One more pass follows, because something was noted: it is about the one that could not be read.
        _log.Log.Lines.First(l => l.Message == Name + ": started").Detail.Should().Be("6 pictures");
        var end = _log.Log.Lines.First(l => l.Message.StartsWith(Name + ": done in", StringComparison.Ordinal));
        end.Message.Should().EndWith("(3 still, 2 not still, 1 could not be read)");
        (end.Level, end.Detail).Should().Be((LineLevel.Info, $"{paths[5]}: the file is in use"));
        _log.NoMessageHolds("p000", "general", "in use");
    }

    [Fact]
    public async Task APassWithNothingToLookAt_LogsNothing()
    {
        var path = PathOf("a.png");
        _marks.RateAs(path, new GalleryCheck("general", 0.9, 100, Written, true));
        List(path, PathOf("b.png"));

        await LookAsync();

        _marks.Reads.Should().Be(1);
        _log.Messages.Should().BeEmpty();
    }

    // Every focus of the window makes passes, and a file that is locked for hours would fill the console.
    [Fact]
    public async Task TheSameFileThatCannotBeReadAgain_IsOfUseOnlyToFindAFault()
    {
        var (a, b) = (PathOf("a.png"), PathOf("b.png"));
        Rate("general", a);
        List(a, b);
        _during = _ => throw new IOException("the file is in use");

        await LookAsync();
        await LookAsync();
        Rate("general", b);
        await LookAsync();

        _log.Log.Lines.Where(l => l.Message.Contains("done in")).Select(l => l.Level).Should().Equal(LineLevel.Info, LineLevel.Debug, LineLevel.Info);
    }

    // ---------- on real files ----------

    // Of the three signs of such a file Windows lets a program set this one.
    [Fact]
    public async Task ARealFileMarkedOffline_IsNotOpened()
    {
        _look.Dispose(); // It would answer for made-up files.
        using var fixture = new GalleryFixture();
        var path = fixture.Picture("a.png");
        System.IO.File.SetAttributes(path, FileAttributes.Offline);
        _marks.Rate(path, "general", isStill: null);
        _list.Current = FakeGalleryList.StateOf([.. GalleryFiles.Read([fixture.Root]).Files]);
        using var look = new StillLook(_list, _marks, _database, _clock, _log.For<StillLook>(), KindOf);

        await look.LookAsync().WaitAsync(PatientWaits.Guard);
        Asked.Should().BeEmpty();

        System.IO.File.SetAttributes(path, FileAttributes.Normal);
        await look.LookAsync().WaitAsync(PatientWaits.Guard);
        Asked.Should().Equal(path);
        _marks.IsStill(path).Should().BeTrue();
    }

    [Fact]
    public async Task RealFiles_AreToldApart()
    {
        _look.Dispose(); // It would answer for made-up files.
        using var fixture = new GalleryFixture();
        var still = fixture.Picture("still.png");
        var animated = Path.Combine(fixture.Root, "animated.gif");
        System.IO.File.WriteAllBytes(animated, AnimatedFiles.Gif(frames: 2));
        var gone = PathOf("gone.png");
        foreach (var path in new[] { still, animated }) _marks.Rate(path, "general", isStill: null);
        Rate("general", gone);
        _list.Current = FakeGalleryList.StateOf([.. GalleryFiles.Read([fixture.Root]).Files, File(gone)]);
        using var look = new StillLook(_list, _marks, _database, _clock, _log.For<StillLook>());

        // A virus scanner may hold a file that was just written: then the next pass reads it.
        await Wait.Until(() =>
        {
            _marks.RaiseChanged();
            return _marks.IsStill(still) is not null && _marks.IsStill(animated) is not null;
        }, "the look at both");

        (_marks.IsStill(still), _marks.IsStill(animated), _marks.IsStill(gone)).Should().Be((true, false, null));
    }
}
