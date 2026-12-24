using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Logging;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Gallery;

/// <summary>The tags of all files in memory (#83): read when somebody asks, then only what is new, one read at a time.</summary>
public sealed class GalleryTagIndexTests : IDisposable
{
    private const string A = @"X:\pictures\a.png";
    private const string B = @"X:\pictures\b.png";

    private readonly FakeGalleryMarks _marks = new();
    private readonly FakeStudioDatabase _database = new();
    private readonly TestLog _log = new();
    private readonly GalleryTagIndex _index;
    private int _heard;

    public GalleryTagIndexTests()
    {
        _index = new GalleryTagIndex(_marks, _database, _log.For<GalleryTagIndex>());
        _index.Changed += () => Interlocked.Increment(ref _heard);
    }

    public void Dispose() => _index.Dispose();

    /// <summary>A batch of the tagger, saved and announced as the real one is.</summary>
    private Task Checked(string path, params string[] tags) =>
        _marks.SaveChecksAsync([new PictureCheck(path, 1, DateTime.UnixEpoch, new PictureTags("general", 0.9, [.. tags.Select(t => new GalleryTag(t, 0.9))]))]);

    private IEnumerable<string> TagsOf(string path) => _index.Current.Files[path].TagIds.Select(t => _index.Current.Names[t]).Order(StringComparer.Ordinal);

    /// <summary>What is known is there first, and the word of it a moment later: whoever counts the words waits for them, not for what is known.</summary>
    private Task UntilHeard(int times) => Wait.Until(() => Volatile.Read(ref _heard) >= times, $"the {times}. word");

    private Task Until(GalleryTagsStatus status) => Wait.Until(() => _index.Current.Status == status, $"the state {status}");

    private static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact]
    public async Task NothingIsRead_UntilSomebodyAsks()
    {
        await Checked(A, "dog");
        (_marks.Listeners, _marks.AllTagsReads.Length, _index.Current).Should().Be((0, 0, GalleryTagsKnown.Nothing));

        _index.Ask();
        await Until(GalleryTagsStatus.Known);

        TagsOf(A.ToUpperInvariant()).Should().Equal(["dog"], "paths are compared as the list does it");
        _index.Current.Files.ContainsKey(B).Should().BeFalse();
        _index.Current.NumberOf("dog").Should().NotBeNull();
        (_index.Current.NumberOf("Dog"), _index.Current.NumberOf("cat")).Should().Be((null, null));
        _index.Current.Version.Should().Be(1);
        await UntilHeard(1);

        // It follows by itself: whoever asks again asks the library nothing.
        _index.Ask();
        _marks.AllTagsReads.Should().Equal(0);
    }

    [Fact]
    public async Task ALibraryWithoutChecks_IsKnownToHaveNone()
    {
        _index.Ask();
        await Until(GalleryTagsStatus.Known);

        (_index.Current.Version, _index.Current.Names.Count).Should().Be((0, 0));
    }

    [Fact]
    public async Task ABatch_IsReadAlone_AndAFileThatIsCheckedAgainHasItsNewTags()
    {
        await Checked(A, "dog", "cat");
        await Checked(B, "dog");
        _index.Ask();
        await Until(GalleryTagsStatus.Known);
        var before = _index.Current;

        await Checked(A.ToUpperInvariant(), "fox");
        await Wait.Until(() => _index.Current.Version == 2, "the batch");

        TagsOf(A).Should().Equal("fox");
        TagsOf(B).Should().Equal("dog");
        _index.Current.Files.Should().HaveCount(2);
        _marks.AllTagsReads.Should().Equal(0, 2);
        before.Files[A].TagIds.Should().HaveCount(2, "a view may be made of it right now");
    }

    // Review round 1: the ratings and the tags are read apart.
    [Fact]
    public async Task TagsAreThoseOfOneRating_NotOfThePath()
    {
        await Checked(A, "dog");
        _index.Ask();
        await Until(GalleryTagsStatus.Known);
        var check = new GalleryCheck("general", 0.9, 1, DateTime.UnixEpoch, true);

        _index.Current.TagsOf(A.ToUpperInvariant(), check).Length.Should().Be(1);
        _index.Current.TagsOf(A, check with { RatingLabel = "explicit" }).Length.Should().Be(1, "the file is the same");
        _index.Current.TagsOf(A, check with { FileSize = 2 }).Length.Should().Be(0);
        _index.Current.TagsOf(A, check with { FileLastWriteUtc = DateTime.UnixEpoch.AddTicks(1) }).Length.Should().Be(0);
        _index.Current.TagsOf(B, check).Length.Should().Be(0);
    }

    // A mark of the user raises the same event.
    [Fact]
    public async Task AChangeWithoutNewTags_IsNoNews()
    {
        await Checked(A, "dog");
        _index.Ask();
        await Until(GalleryTagsStatus.Known);
        var before = _index.Current;

        // One read after the other: when the second look has begun, the first one's answer is taken. Every piece of news is another instance.
        await _marks.SetMarkAsync([A], true);
        await Wait.Until(() => _marks.AllTagsReads.Length == 2, "the look");
        await _marks.SetMarkAsync([A], false);
        await Wait.Until(() => _marks.AllTagsReads.Length == 3, "the next look");
        _index.Current.Should().BeSameAs(before);

        await Checked(B, "cat");
        await UntilHeard(2);
        (_heard, _index.Current.Version).Should().Be((2, 2), "the first read and the batch");
    }

    [Fact]
    public async Task OneReadAtATime_AndOneMoreAfterIt_HoweverManyChangesCome()
    {
        await Checked(A, "dog");
        var gate = Gate();
        _marks.AllTagsGate = gate.Task;
        _index.Ask();
        await Wait.Until(() => _marks.AllTagsReads.Length == 1, "the first read");

        await Checked(A, "cat");
        await Checked(B, "fox");
        _marks.RaiseChanged();
        _index.Ask();
        _marks.AllTagsReads.Should().Equal([0], "they wait for the one that runs");
        _index.Current.Status.Should().Be(GalleryTagsStatus.Reading);

        _marks.AllTagsGate = null;
        gate.SetResult();
        await Wait.Until(() => _index.Current.Version == 2, "what came meanwhile");
        TagsOf(A).Should().Equal("cat");
        TagsOf(B).Should().Equal("fox");
        _marks.AllTagsReads.Should().Equal(0, 1);
    }

    // The batch is saved between the answer and its taking over: its event must not be taken for one of the read that ends.
    [Fact]
    public async Task ABatchThatComesWithTheAnswer_IsNotForgotten()
    {
        await Checked(A, "dog");
        _index.Changed += () =>
        {
            if (_index.Current.Version == 1) Checked(B, "cat").GetAwaiter().GetResult();
        };

        _index.Ask();

        await Wait.Until(() => _index.Current.Version == 2, "the batch");
        TagsOf(B).Should().Equal("cat");
    }

    [Fact]
    public async Task AListenerThatThrows_StopsNobody()
    {
        _index.Changed += () => throw new InvalidOperationException("Fixture: a window that went away.");
        var after = 0;
        _index.Changed += () => Interlocked.Increment(ref after);

        _index.Ask();

        await Wait.Until(() => Volatile.Read(ref after) == 1, "the listener after it");
        await Checked(A, "dog");
        await Wait.Until(() => _index.Current.Version == 1, "it still follows");
    }

    // ---------- when it cannot be read ----------

    [Fact]
    public async Task AReadThatFails_IsSaid_AndTriedAgainWithTheNextChange_OrWhenAsked()
    {
        await Checked(A, "dog");
        _marks.AllTagsError = new IOException("The disk is asleep.");

        _index.Ask();
        await Until(GalleryTagsStatus.Unreadable);
        var failed = _index.Current;
        await UntilHeard(1);
        _index.Ask();
        await Wait.Until(() => _marks.AllTagsReads.Length == 2, "the next try");
        _marks.RaiseChanged();
        await Wait.Until(() => _marks.AllTagsReads.Length == 3, "and the one after it");
        _index.Current.Should().BeSameAs(failed, "the same again is no news");

        // The try before may still be ending: then this one is not a new one.
        _marks.AllTagsError = null;
        await Wait.Until(() =>
        {
            _index.Ask();
            return _index.Current.Status == GalleryTagsStatus.Known;
        }, "the tags");
        TagsOf(A).Should().Equal("dog");
        _marks.AllTagsReads.Should().OnlyContain(after => after == 0, "nothing was read before");
        await UntilHeard(2);
        _heard.Should().Be(2, "that they cannot be read, and that they can");
    }

    [Fact]
    public async Task ALaterReadThatFails_KeepsWhatWasRead_AndGoesOnFromThere()
    {
        await Checked(A, "dog");
        _index.Ask();
        await Until(GalleryTagsStatus.Known);

        _marks.AllTagsError = new IOException("The disk is asleep.");
        await Checked(B, "cat");
        await Until(GalleryTagsStatus.Unreadable);
        _marks.AllTagsError = null;
        _marks.RaiseChanged();
        await Until(GalleryTagsStatus.Known);

        (TagsOf(A).Single(), TagsOf(B).Single(), _index.Current.Version).Should().Be(("dog", "cat", 2));
        _marks.AllTagsReads.Should().Equal(0, 1, 1);
    }

    [Theory]
    [InlineData(DatabaseStatus.Opening)]
    [InlineData(DatabaseStatus.Unavailable)]
    public async Task WhileTheLibraryIsNotOpen_NothingIsRead_AndThenByItself(DatabaseStatus status)
    {
        await Checked(A, "dog");
        _database.Status = status;

        _index.Ask();
        await Until(GalleryTagsStatus.LibraryNotOpen);
        _marks.AllTagsReads.Should().BeEmpty();
        _log.Messages.Should().BeEmpty("the library has said it");

        _database.SetStatus(DatabaseStatus.Ready);
        await Until(GalleryTagsStatus.Known);
        TagsOf(A).Should().Equal("dog");
    }

    // The library went between the question for its status and the read.
    [Fact]
    public async Task ALibraryThatCloses_IsNoFailure()
    {
        _marks.AllTagsError = new LibraryNotOpenException("Studio's library is still opening.");
        _index.Ask();

        await Until(GalleryTagsStatus.LibraryNotOpen);
        _log.Log.Lines.Should().OnlyContain(l => l.Level < LineLevel.Warning);
    }

    [Fact]
    public async Task AnIndexThatIsDisposed_LetsGo_AlsoInTheMiddleOfARead()
    {
        _marks.AllTagsGate = new TaskCompletionSource().Task;
        _index.Ask();
        await Wait.Until(() => _marks.AllTagsReads.Length == 1, "the read");
        (_marks.Listeners, _database.ChangedSubscribers).Should().Be((1, 1));

        _index.Dispose();

        (_marks.Listeners, _database.ChangedSubscribers).Should().Be((0, 0));
        _index.Ask();
        _marks.Listeners.Should().Be(0);
        _heard.Should().Be(0);
    }

    // ---------- the log (#99) ----------

    // Review round 1: "started" stood there without an end, as if it hung.
    [Fact]
    public async Task Log_AFirstReadThatFails_EndsItsStep_WithOneWarning_HoweverOftenItIsTriedAgain()
    {
        await Checked(A, "dog");
        _marks.AllTagsError = new IOException("Fixture: the disk is asleep.");
        _index.Ask();
        await Until(GalleryTagsStatus.Unreadable);
        _marks.RaiseChanged();
        await Wait.Until(() => _marks.AllTagsReads.Length == 2, "the next try");
        _marks.RaiseChanged();
        await Wait.Until(() => _marks.AllTagsReads.Length == 3, "and the one after it");

        _log.Line("Reading the gallery's tags: started").Level.Should().Be(LineLevel.Debug);
        _log.Line("Reading the gallery's tags: stopped after * (they could not be read)").Level.Should().Be(LineLevel.Info);
        _log.Log.Lines.Where(l => l.Level >= LineLevel.Warning).Should().ContainSingle().Which.Level.Should().Be(LineLevel.Warning);
        _log.Messages.Should().HaveCount(3);
    }

    [Fact]
    public async Task TheLog_SaysWhatWasRead_InNumbers_AndNamesNoTag()
    {
        await Checked(A, "dog", "cat");
        await Checked(B, "dog");
        _index.Ask();
        await Until(GalleryTagsStatus.Known);
        await Checked(B, "long_hair");
        await Wait.Until(() => _index.Current.Version == 2, "the batch");
        _marks.AllTagsError = new IOException($"Fixture: {A} is asleep, and so is the dog.");
        await _marks.SetMarkAsync([A], true);
        await Until(GalleryTagsStatus.Unreadable);
        await _marks.SetMarkAsync([A], false);
        await Wait.Until(() => _marks.AllTagsReads.Length == 4, "a second try that fails");
        _marks.AllTagsError = null;
        await Wait.Until(() =>
        {
            _marks.RaiseChanged();
            return _index.Current.Status == GalleryTagsStatus.Known;
        }, "the tags");

        _log.Line("Reading the gallery's tags: started").Level.Should().Be(LineLevel.Debug);
        _log.Line("Reading the gallery's tags: done in * (3 tags of 2 pictures, 2 words)").Level.Should().Be(LineLevel.Info);
        _log.Line("New tags in the gallery: 1 tag of 1 picture").Level.Should().Be(LineLevel.Debug);
        var warning = _log.Line("The gallery's tags could not be read. Studio tries again with the next change.");
        (warning.Level, warning.Detail).Should().Match<(LineLevel Level, string? Detail)>(w => w.Level == LineLevel.Warning && w.Detail!.Contains("so is the dog"));
        _log.Line("The gallery's tags can be read again: *").Level.Should().Be(LineLevel.Info);
        _log.Messages.Should().HaveCount(5, "a change without new tags is not worth a line, nor is a failure that was said");
        _log.NoMessageHolds("dog", "cat", "long_hair", "a.png");
    }
}
