using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Gallery;

/// <summary>The Gallery's state in one window (#74): the items that stay while their files do, their sizes, the layout.</summary>
public sealed class GallerySessionTests : IDisposable
{
    private readonly GalleryFixture _fixture = new();
    private readonly FakeStudioSettingsStore _settings = new();
    private readonly FakeGalleryMarks _marks = new();
    private readonly FakeStudioDatabase _database = new();
    private readonly FakeContentModeService _mode = new() { Mode = ContentMode.Nsfw };
    private readonly GalleryList _list;
    private readonly GallerySession _session;

    public GallerySessionTests()
    {
        _settings.Settings = GalleryFixture.SettingsWith(_fixture.Root);
        _list = new GalleryList(_settings, new GalleryFolderChanges());
        _session = NewSession(_list);
    }

    public void Dispose()
    {
        _session.Dispose();
        _fixture.Dispose();
    }

    private GallerySession NewSession(IGalleryList list) =>
        new(list, _settings, new DatasetMediaKeys(), new DatasetPreviews(_fixture.Previews), _marks, _database, _mode);

    private IEnumerable<string> Titles => _session.View!.Items.Select(i => i.Title);

    [Fact]
    public async Task TheFirstVisit_ReadsTheLayoutAndTheFiles_Once()
    {
        _fixture.Picture("a.png");
        _settings.Settings = _settings.Settings with { GalleryLayout = GalleryLayout.Grid };
        _session.View.Should().BeNull();
        _settings.LoadCalls.Should().Be(0, "a session that nobody started reads nothing");

        await _session.StartAsync();
        var reads = _settings.LoadCalls;
        await _session.StartAsync();

        _session.Layout.Should().Be(GalleryLayout.Grid);
        Titles.Should().Equal("a.png");
        _settings.LoadCalls.Should().Be(reads);
    }

    // A second window, or the page loaded again (review round 1): the list may be old by then.
    [Fact]
    public async Task AListThatWasReadAlready_ShowsAtOnce_AndIsReadAgain()
    {
        using var hold = new SemaphoreSlim(1);
        var list = new GalleryList(_settings, new GalleryFolderChanges(), paths =>
        {
            hold.Wait();
            return GalleryFiles.Read(paths);
        });
        _fixture.Picture("a.png", minutes: 1);
        await list.RefreshAsync();
        _fixture.Picture("b.png", minutes: 2);
        using var session = NewSession(list);

        var start = session.StartAsync();
        await Wait.Until(() => session.View is not null, "what is known");
        session.View!.Items.Select(i => i.Title).Should().Equal("a.png");

        hold.Release();
        await start;
        session.View!.Items.Select(i => i.Title).Should().Equal("b.png", "a.png");
    }

    [Fact]
    public async Task AFile_KeepsItsItem_WhateverHappensToTheOthers()
    {
        var a = _fixture.Picture("a.png", minutes: 1);
        _fixture.Picture("b.png", minutes: 2);
        var c = _fixture.Picture("c.png", minutes: 3);
        await _session.StartAsync();
        var before = _session.View!;
        var items = before.Items.ToDictionary(i => i.Title);
        var files = before.Items.ToDictionary(i => i.Title, i => i.File);

        await _session.RefreshAsync();
        _session.View.Should().BeSameAs(before, "nothing is new");

        _fixture.Picture("d.png", minutes: 4);
        File.Delete(c);
        File.WriteAllText(a, "another content");
        await _session.RefreshAsync();

        Titles.Should().Equal("d.png", "b.png", "a.png");
        _session.View!.Items[1].Should().BeSameAs(items["b.png"]);
        _session.View.Items[1].File.Should().BeSameAs(files["b.png"], "a tile draws again when its file is another instance");
        _session.View.Items[2].Should().BeSameAs(items["a.png"]);
        _session.View.Items[2].File.Media.Length.Should().Be("another content".Length);
    }

    [Fact]
    public async Task AVideoWhosePreviewCame_KeepsItsItem_WithThePreview()
    {
        _fixture.Video("clip.mp4");
        await _session.StartAsync();
        var item = _session.View!.Items[0];

        var preview = _fixture.Picture(@".thumbnails\clip_thumb.webp", width: 30, height: 10);
        await _session.RefreshAsync();

        _session.View!.Items.Should().ContainSingle().Which.Should().BeSameAs(item);
        item.File.Media.VideoPreviewPath.Should().Be(preview);
    }

    [Fact]
    public async Task AChangedPicture_IsMeasuredAgain_AndKeepsItsProportionsUntilThen()
    {
        _fixture.Picture("a.png", width: 30, height: 10);
        await _session.StartAsync();
        var item = _session.View!.Items[0];
        await _session.PrepareAsync([item]);
        var address = item.Picture.Url;

        _fixture.Picture("a.png", width: 10, height: 20);
        await _session.RefreshAsync();

        (item.SizeKnown, item.AspectRatio).Should().Be((false, 3), "a square in between would move every tile after it");
        item.Picture.Url.Should().NotBe(address);
        await _session.PrepareAsync([item]);
        (item.SizeKnown, item.AspectRatio).Should().Be((true, 0.5));
    }

    // Review round 2: it stayed a square until Studio was started again.
    [Fact]
    public async Task APictureThatIsLockedAtItsFirstRead_GetsItsSizeOnceItIsFree()
    {
        var path = _fixture.Picture("a.png", width: 30, height: 10);
        await _session.StartAsync();
        var item = _session.View!.Items[0];

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            await _session.PrepareAsync([item]);
        (item.SizeKnown, item.AspectRatio).Should().Be((false, 1));

        await _session.PrepareAsync([item]);
        (item.SizeKnown, item.AspectRatio).Should().Be((true, 3));
    }

    [Fact]
    public async Task AFileThatIsNoPicture_IsAskedOnce()
    {
        File.WriteAllText(_fixture.Picture("a.png"), "words");
        await _session.StartAsync();
        var item = _session.View!.Items[0];
        var asks = 0;
        var read = _session.SizeOf;
        _session.SizeOf = media =>
        {
            asks++;
            return read(media);
        };

        await _session.PrepareAsync([item]);
        await _session.PrepareAsync([item]);

        (item.SizeKnown, asks).Should().Be((true, 1));
    }

    [Fact]
    public async Task AFileThatChangesWhileItIsMeasured_IsMeasuredAgain()
    {
        _fixture.Picture("a.png", width: 30, height: 10);
        await _session.StartAsync();
        var item = _session.View!.Items[0];

        item.ReadSize(_ =>
        {
            item.Change(item.File with { CreatedUtc = DateTime.UtcNow });
            return new PictureSize((30, 10), true);
        });

        item.SizeKnown.Should().BeFalse("that was the size of the file before");
    }

    // ---------- sizes ----------

    [Fact]
    public async Task TheSizes_AreReadWhenAsked_NeverBefore()
    {
        _fixture.Picture("wide.png", minutes: 5, width: 30, height: 10);
        _fixture.Picture("high.png", minutes: 4, width: 10, height: 20);
        _fixture.Video("plain.mp4", minutes: 3);
        _fixture.Video("clip.mp4", minutes: 2);
        _fixture.Picture(@".thumbnails\clip_thumb.webp", width: 40, height: 10);
        File.WriteAllText(_fixture.Picture("broken.png", minutes: 1), "no picture");
        await _session.StartAsync();
        var items = _session.View!.Items;

        items.Should().OnlyContain(i => !i.SizeKnown);
        items.Select(i => i.AspectRatio).Should().Equal(1, 1, 16.0 / 9, 16.0 / 9, 1);
        items.Should().OnlyContain(i => !i.SizeKnown, "asking for the ratio reads nothing");

        await _session.PrepareAsync(items);

        items.Should().OnlyContain(i => i.SizeKnown);
        items.Select(i => i.AspectRatio).Should().Equal(3, 0.5, 16.0 / 9, 4, 1);
    }

    [Fact]
    public async Task AKnownSize_IsNotReadAgain()
    {
        var path = _fixture.Picture("a.png", width: 30, height: 10);
        await _session.StartAsync();
        var item = _session.View!.Items[0];
        await _session.PrepareAsync([item]);

        File.Delete(path);
        await _session.PrepareAsync([item]);

        item.AspectRatio.Should().Be(3);
    }

    // Review round 1: a fast scroll read the header of nearly every picture it passed.
    [Fact]
    public async Task APrepareThatIsNotWantedAnyMore_StopsReading()
    {
        for (var i = 0; i < 100; i++) _fixture.Video($"{i:000}.mp4", minutes: i);
        for (var i = 0; i < 100; i++) _fixture.Picture($@".thumbnails\{i:000}_thumb.webp");
        await _session.StartAsync();
        using var hold = new SemaphoreSlim(0);
        using var cancelled = new CancellationTokenSource();
        var reads = 0;
        _session.SizeOf = _ =>
        {
            Interlocked.Increment(ref reads);
            hold.Wait();
            return new PictureSize((3, 1), true);
        };

        var prepare = _session.PrepareAsync(_session.View!.Items, cancelled.Token);
        await Wait.Until(() => Volatile.Read(ref reads) == 8, "the first reads");
        await Task.Delay(50);
        reads.Should().Be(8, "eight at a time");
        cancelled.Cancel();
        hold.Release(100);

        await ((Func<Task>)(() => prepare.WaitAsync(TimeSpan.FromSeconds(10)))).Should().ThrowAsync<OperationCanceledException>();
        reads.Should().Be(8);
        _session.View.Items.Count(i => i.SizeKnown).Should().Be(8, "what was read stays known");
    }

    [Fact]
    public async Task CallsThatOverlap_ReadEachPictureOnce_EightAtATime()
    {
        for (var i = 0; i < 60; i++) _fixture.Picture($"{i:000}.png", minutes: i);
        await _session.StartAsync();
        var items = _session.View!.Items;
        var reads = new System.Collections.Concurrent.ConcurrentBag<string>();
        var (now, most) = (0, 0);
        _session.SizeOf = media =>
        {
            reads.Add(media.Name);
            var at = Interlocked.Increment(ref now);
            InterlockedMax(ref most, at);
            Thread.Sleep(5);
            Interlocked.Decrement(ref now);
            return new PictureSize((3, 1), true);
        };

        await Task.WhenAll(_session.PrepareAsync(items), _session.PrepareAsync(items), _session.PrepareAsync([.. items.Reverse()]));

        reads.Should().OnlyHaveUniqueItems().And.HaveCount(60);
        most.Should().BeInRange(2, 8);
    }

    private static void InterlockedMax(ref int target, int value)
    {
        for (var seen = Volatile.Read(ref target); value > seen;)
        {
            var before = Interlocked.CompareExchange(ref target, value, seen);
            if (before == seen) return;
            seen = before;
        }
    }

    // ---------- what the viewer shows ----------

    [Fact]
    public async Task ThePicture_HasAnAddress_AVideoTheWindowCannotPlayHasNone()
    {
        _fixture.Picture("a.png", minutes: 3);
        _fixture.Video("b.mp4", minutes: 2);
        _fixture.Video("c.avi", minutes: 1);
        await _session.StartAsync();

        var pictures = _session.View!.Items.Select(i => i.Picture).ToList();

        pictures[0].Url.Should().StartWith("datasets-media/").And.EndWith("?size=full");
        pictures[1].Url.Should().NotBeNull();
        pictures[2].Url.Should().BeNull();
        pictures.Select(p => p.IsVideo).Should().Equal(false, true, true);
    }

    // ---------- the layout ----------

    [Fact]
    public async Task TheLayout_IsSaved_AndAFailedSaveKeepsTheChoice()
    {
        await _session.StartAsync();

        await _session.SetLayoutAsync(GalleryLayout.Grid);
        await _session.SetLayoutAsync(GalleryLayout.Grid);
        _settings.SavedLayouts.Should().Equal(GalleryLayout.Grid);
        _session.LayoutProblem.Should().BeNull();

        _settings.SaveError = new IOException("The disk is full.");
        await _session.SetLayoutAsync(GalleryLayout.Showcase);
        (_session.Layout, _session.LayoutProblem).Should().Be((GalleryLayout.Showcase, "The disk is full."));

        _settings.SaveError = null;
        await _session.SetLayoutAsync(GalleryLayout.Grid);
        _session.LayoutProblem.Should().BeNull();
    }

    [Fact]
    public async Task ALayoutChosenBeforeTheSettingsWereRead_Counts()
    {
        _settings.LoadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var start = _session.StartAsync();

        await _session.SetLayoutAsync(GalleryLayout.Grid);
        _settings.Settings = _settings.Settings with { GalleryLayout = GalleryLayout.Showcase };
        _settings.LoadGate.SetResult();
        await start;

        _session.Layout.Should().Be(GalleryLayout.Grid);
    }

    // ---------- what is NSFW (#75) ----------

    private IEnumerable<string> Shown => _session.View!.Shown.Select(i => i.Title);

    private GalleryItem Item(string title) => _session.View!.Items.Single(i => i.Title == title);

    /// <summary>Four files: explicit, sensitive, a picture nobody rated, a video.</summary>
    private void FourFiles()
    {
        _marks.Rate(_fixture.Picture("explicit.png", minutes: 4), "explicit");
        _marks.Rate(_fixture.Picture("sensitive.png", minutes: 3), "sensitive");
        _fixture.Picture("new.png", minutes: 2);
        _fixture.Video("clip.mp4", minutes: 1);
    }

    private async Task StartedAsync()
    {
        await _session.StartAsync();
        await Wait.Until(() => _session.View!.Knowledge.IsKnown, "what the library knows");
    }

    [Fact]
    public async Task SfwMode_ShowsWhatIsNotNsfw_AndTheCountsAgree()
    {
        FourFiles();
        _mode.Mode = ContentMode.Sfw;

        await StartedAsync();

        var view = _session.View!;
        Shown.Should().Equal("sensitive.png", "new.png", "clip.mp4");
        (view.HiddenBySfw, view.PicturesNotChecked, view.VideosNotChecked, view.Pictures, view.Videos, view.Items.Count).Should().Be((1, 1, 1, 2, 1, 4));
        Item("explicit.png").Verdict.Should().Be(new GalleryVerdict(true, GalleryVerdictSource.Tagger, "explicit"));
    }

    [Fact]
    public async Task ASwitchOfTheMode_IsWorkedOutFromMemory()
    {
        FourFiles();
        await StartedAsync();
        var (reads, loads, items) = (_marks.Reads, _settings.LoadCalls, _session.View!.Items);
        (_session.View.HiddenBySfw, _session.View.Shown.Count).Should().Be((0, 4));

        _mode.Mode = ContentMode.Sfw;
        Shown.Should().NotContain("explicit.png", "nobody has to hear of the switch first");
        _session.View!.Should().BeSameAs(_session.View, "once per change, not per question");
        _mode.Mode = ContentMode.Nsfw;
        Shown.Should().Contain("explicit.png");

        _session.View!.Items.Should().BeSameAs(items);
        (_marks.Reads, _settings.LoadCalls).Should().Be((reads, loads));
    }

    [Fact]
    public async Task TheUsersMark_WinsOverTheTagger_AlsoForAVideo()
    {
        FourFiles();
        _marks.Mark(Path.Combine(_fixture.Root, "explicit.png"), false);
        _marks.Mark(Path.Combine(_fixture.Root, "sensitive.png").ToUpperInvariant(), true);
        _marks.Mark(Path.Combine(_fixture.Root, "clip.mp4"), true);
        _mode.Mode = ContentMode.Sfw;

        await StartedAsync();

        Shown.Should().Equal("explicit.png", "new.png");
        _session.View!.HiddenBySfw.Should().Be(2);
    }

    [Theory]
    [InlineData(DatabaseStatus.NotInitialized)]
    [InlineData(DatabaseStatus.Opening)]
    public async Task WhileTheLibraryOpens_SfwModeShowsNothing_AndNsfwModeEverything(DatabaseStatus status)
    {
        FourFiles();
        _database.Status = status;
        _mode.Mode = ContentMode.Sfw;
        await _session.StartAsync();

        var view = _session.View!;
        (view.Knowledge, view.Shown.Count, view.HiddenBySfw, view.PicturesNotChecked, view.Pictures).Should().Be((new GalleryKnowledgeState(GalleryKnowledgeStatus.Opening), 0, 0, 0, 0));
        _mode.Mode = ContentMode.Nsfw;
        (_session.View!.Shown.Count, _session.View.PicturesNotChecked, _session.View.VideosNotChecked).Should().Be((4, 0, 0), "nobody knows yet what is not checked");
        _mode.Mode = ContentMode.Sfw;
        _marks.Reads.Should().Be(0);

        _database.SetStatus(DatabaseStatus.Ready);

        await Wait.Until(() => _session.View!.Shown.Count == 3, "the library's answer");
        _session.View!.HiddenBySfw.Should().Be(1);
    }

    // The library is open, and its first answer is on its way: nobody can tell what is NSFW yet.
    [Fact]
    public async Task UntilTheFirstAnswer_SfwModeShowsNothing()
    {
        FourFiles();
        _mode.Mode = ContentMode.Sfw;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _marks.ReadGate = gate.Task;

        await _session.StartAsync();
        (_session.View!.Knowledge.Status, _session.View.Items.Count, _session.View.Shown.Count).Should().Be((GalleryKnowledgeStatus.NotRead, 4, 0));

        gate.SetResult();
        await Wait.Until(() => _session.View!.Shown.Count == 3, "the library's answer");
    }

    [Fact]
    public async Task ALibraryThatCannotBeOpened_ShowsNothingInSfwMode_AndSaysWhy()
    {
        FourFiles();
        (_database.Status, _database.Error) = (DatabaseStatus.Unavailable, "the file is locked");
        _mode.Mode = ContentMode.Sfw;

        await _session.StartAsync();
        await Task.Delay(50);

        _session.View!.Shown.Should().BeEmpty();
        _session.View.Knowledge.Should().Be(new GalleryKnowledgeState(GalleryKnowledgeStatus.Unavailable, "the file is locked"));
        _marks.Reads.Should().Be(0);
    }

    [Fact]
    public async Task AReadThatFails_IsTriedAgain_AndThenSaid_AndARefreshAsksAgain()
    {
        FourFiles();
        _mode.Mode = ContentMode.Sfw;
        var waits = new List<TimeSpan>();
        _session.RetryWait = (wait, _) =>
        {
            waits.Add(wait);
            return Task.CompletedTask;
        };
        _marks.ReadError = new IOException("The disk is asleep.");

        await _session.StartAsync();
        await Wait.Until(() => _session.View!.Knowledge.Status == GalleryKnowledgeStatus.Unreadable, "the last try");
        _session.View!.Knowledge.Reason.Should().Be("The disk is asleep.");
        _session.View.Shown.Should().BeEmpty();
        waits.Should().Equal(GallerySession.RetryWaits);

        _marks.ReadError = null;
        await _session.RefreshAsync();
        await Wait.Until(() => _session.View!.Shown.Count == 3, "the library's answer");
    }

    [Fact]
    public async Task WhatWasKnown_Stands_WhileALaterReadIsTriedAgain()
    {
        FourFiles();
        _mode.Mode = ContentMode.Sfw;
        await StartedAsync();
        var retry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _session.RetryWait = (_, _) => retry.Task;
        _marks.ReadError = new IOException("The disk is asleep.");
        var reads = _marks.Reads;

        _marks.RaiseChanged();
        await Wait.Until(() => _marks.Reads == reads + 1, "the read that fails");
        await Task.Delay(30);
        Shown.Should().HaveCount(3);

        _marks.ReadError = null;
        _marks.Mark(Path.Combine(_fixture.Root, "new.png"), true);
        retry.SetResult();
        await Wait.Until(() => _session.View!.Shown.Count == 2, "the second try");
    }

    [Fact]
    public async Task ManyChanges_AreOneMoreRead_AndNothingNewIsSilent()
    {
        FourFiles();
        await StartedAsync();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _marks.ReadGate = gate.Task;
        var (reads, view, heard) = (_marks.Reads, _session.View, 0);
        _session.Changed += () => Interlocked.Increment(ref heard);

        for (var i = 0; i < 10; i++) _marks.RaiseChanged();
        await Wait.Until(() => _marks.Reads == reads + 1, "the first of the reads");
        gate.SetResult();
        await Wait.Until(() => _marks.Reads == reads + 2, "the one after it");
        await Task.Delay(50);

        _marks.Reads.Should().Be(reads + 2);
        _session.View.Should().BeSameAs(view);
        heard.Should().Be(0, "an import batch that says nothing new draws nothing");
    }

    // Each of these files is new to the session: until it is judged it would count as safe.
    [Fact]
    public async Task ANewNsfwFile_IsNeverShownInSfwMode_WhoeverMakesTheView()
    {
        var a = _fixture.Picture("a.png", minutes: 1);
        var list = new SwappedList(GalleryFiles.Read([_fixture.Root]));
        using var session = NewSession(list);
        await session.StartAsync();
        await Wait.Until(() => session.View!.Knowledge.IsKnown, "what the library knows");
        session.View!.Items.Should().HaveCount(1);

        var b = _fixture.Picture("b.png", minutes: 2);
        _marks.Mark(b, true);
        _marks.RaiseChanged();
        await Wait.Until(() => _marks.Reads == 2, "the mark");
        await Task.Delay(30);

        // The list has moved on and nobody has heard of it yet: the switch of the mode makes the view.
        list.Swap(GalleryFiles.Read([_fixture.Root]));
        _mode.Mode = ContentMode.Sfw;

        session.View!.Items.Select(i => i.Key).Should().Equal(b, a);
        session.View.Shown.Select(i => i.Key).Should().Equal(a);
    }

    private sealed class SwappedList : IGalleryList
    {
        public SwappedList(GalleryRead read) => Swap(read);

        public GalleryListState Current { get; private set; } = null!;

        public bool IsReading => false;

        public event Action? Changed { add { } remove { } }

        /// <summary>Without a word to anybody.</summary>
        public void Swap(GalleryRead read) => Current = new(GalleryStatus.Ready, read.Files, read.Pictures, read.Videos, [], 0, null);

        public Task<GalleryListState> RefreshAsync(CancellationToken ct = default) => Task.FromResult(Current);
    }

    [Fact]
    public async Task AFileThatChangedOnTheDisk_IsNotCheckedAgain()
    {
        var path = _fixture.Picture("a.png");
        _marks.Rate(path, "explicit");
        _mode.Mode = ContentMode.Sfw;
        await StartedAsync();
        _session.View!.Shown.Should().BeEmpty();

        File.WriteAllText(path, "another picture");
        await _session.RefreshAsync();

        var item = _session.View!.Shown.Should().ContainSingle().Subject;
        item.Verdict.Source.Should().Be(GalleryVerdictSource.NotChecked);
        (_session.View.PicturesNotChecked, _session.View.HiddenBySfw).Should().Be((1, 0));
    }

    // ---------- marking ----------

    [Fact]
    public async Task AMark_IsSaved_AndTheViewFollows()
    {
        FourFiles();
        _mode.Mode = ContentMode.Sfw;
        await StartedAsync();
        var marked = _session.View!.Shown.Take(2).ToList();

        (await _session.MarkAsync(marked, true)).Should().BeNull();

        _marks.Saved.Should().ContainSingle().Which.Should().BeEquivalentTo((marked.Select(i => i.Key).ToArray(), (bool?)true));
        await Wait.Until(() => _session.View!.Shown.Count == 1, "the marks");
        (_session.View!.HiddenBySfw, _session.View.PicturesNotChecked, _session.View.VideosNotChecked).Should().Be((3, 0, 1));

        await _session.MarkAsync(marked, null);
        await Wait.Until(() => _session.View!.Shown.Count == 3, "the marks taken back");
    }

    [Fact]
    public async Task AMarkThatCannotBeSaved_IsASentence_AndChangesNothing()
    {
        FourFiles();
        await StartedAsync();
        _marks.SaveError = new InvalidOperationException("Look at the inner one.", new IOException("The disk is full."));
        var verdicts = _session.View!.Items.Select(i => i.Verdict).ToList();

        (await _session.MarkAsync(_session.View!.Items, true)).Should().Be("The mark could not be saved: The disk is full.");
        _session.MarkProblem.Should().Be("The mark could not be saved: The disk is full.");
        _session.View.Items.Select(i => i.Verdict).Should().Equal(verdicts);

        _marks.SaveError = null;
        (await _session.MarkAsync([Item("new.png")], true)).Should().BeNull();
        _session.MarkProblem.Should().BeNull();
    }

    [Fact]
    public async Task Marks_AreSavedInTheOrderTheyWereAskedFor()
    {
        FourFiles();
        await StartedAsync();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _marks.SaveGate = gate.Task;
        GalleryItem[] items = [Item("new.png")];

        var first = _session.MarkAsync(items, true);
        var second = _session.MarkAsync(items, false);
        await Wait.Until(() => _marks.SavesStarted > 0, "the first one");
        await Task.Delay(50);
        _marks.SavesStarted.Should().Be(1, "the second waits for the first");
        gate.SetResult();
        await Task.WhenAll(first, second);

        _marks.Saved.Select(s => s.IsNsfw).Should().Equal(true, false);
    }

    // ---------- the marks of this window, laid over the library's answer (review round 1) ----------

    private bool IsShown(string title) => _session.View!.Shown.Any(i => i.Title == title);

    private static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task<GalleryItem> SfwAsync(string title = "new.png")
    {
        FourFiles();
        _mode.Mode = ContentMode.Sfw;
        await StartedAsync();
        await Wait.Until(() => !_list.IsReading, "the look");
        return Item(title);
    }

    /// <summary>A read of the library, as an import batch starts one, that answers what was known now when the gate opens.</summary>
    private async Task<TaskCompletionSource> ReadHeldAsync()
    {
        var gate = Gate();
        var reads = _marks.Reads;
        _marks.ReadGate = gate.Task;
        _marks.RaiseChanged();
        await Wait.Until(() => _marks.Reads == reads + 1, "the read");
        return gate;
    }

    // An import batch held the write lock for seconds, and the picture stayed on the screen as long.
    [Fact]
    public async Task InSfwMode_AMarkedPictureIsGone_BeforeItIsSaved()
    {
        var item = await SfwAsync();
        var save = Gate();
        _marks.SaveGate = save.Task;
        var heard = 0;
        _session.Changed += () => heard++;

        var saving = _session.MarkAsync([item], true);

        (IsShown("new.png"), heard, saving.IsCompleted).Should().Be((false, 1, false));
        item.Verdict.Should().Be(new GalleryVerdict(true, GalleryVerdictSource.Mark, null));
        (_session.View!.HiddenBySfw, _session.View.PicturesNotChecked).Should().Be((2, 0), "the counts follow at once");
        save.SetResult();
        (await saving).Should().BeNull();
    }

    [Fact]
    public async Task ALookAtTheFolders_AnImportBatch_AndTheMode_DoNotBringItBack_WhileItIsSaved()
    {
        var item = await SfwAsync();
        var save = Gate();
        _marks.SaveGate = save.Task;
        var saving = _session.MarkAsync([item], true);

        _fixture.Picture("another.png", minutes: 9);
        await _session.RefreshAsync();
        (IsShown("another.png"), IsShown("new.png")).Should().Be((true, false));

        _marks.Rate(Path.Combine(_fixture.Root, "another.png"), "explicit");
        _marks.RaiseChanged();
        await Wait.Until(() => !IsShown("another.png"), "the import batch");
        IsShown("new.png").Should().BeFalse();

        _mode.Mode = ContentMode.Nsfw;
        IsShown("new.png").Should().BeTrue();
        item.Verdict.IsNsfw.Should().BeTrue();
        _mode.Mode = ContentMode.Sfw;
        IsShown("new.png").Should().BeFalse();
        save.SetResult();
        await saving;
    }

    // The mark was lost, and the picture came back, for as long as the read after it took.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARead_ThatBeganBeforeTheSave_AndEndsAfterIt_ChangesNothing(bool isListNewMeanwhile)
    {
        var item = await SfwAsync();
        var first = await ReadHeldAsync();
        (await _session.MarkAsync([item], true)).Should().BeNull();
        if (isListNewMeanwhile)
        {
            _fixture.Picture("another.png", minutes: 9);
            await _session.RefreshAsync();
        }

        var second = Gate();
        _marks.ReadGate = second.Task;
        var reads = _marks.Reads;
        first.SetResult();
        await Wait.Until(() => _marks.Reads == reads + 1, "the read the save asked for");
        await Task.Delay(50);

        (IsShown("new.png"), item.Verdict.IsNsfw, item.Verdict.Source).Should().Be((false, true, GalleryVerdictSource.Mark));
        second.SetResult();
        await Task.Delay(50);
        IsShown("new.png").Should().BeFalse();
    }

    [Fact]
    public async Task TheLibrarysWordCountsAgain_OnlyWithAReadThatStartedAfterTheSave()
    {
        var item = await SfwAsync();
        var first = await ReadHeldAsync();
        await _session.MarkAsync([item], true);

        // Another window takes the mark back: the read that runs knows of neither.
        _marks.Mark(item.Key, false);
        var second = Gate();
        _marks.ReadGate = second.Task;
        var reads = _marks.Reads;
        first.SetResult();
        await Wait.Until(() => _marks.Reads == reads + 1, "the read after it");
        await Task.Delay(50);
        IsShown("new.png").Should().BeFalse();

        second.SetResult();
        await Wait.Until(() => IsShown("new.png"), "what the other window said");
        item.Verdict.Should().Be(new GalleryVerdict(false, GalleryVerdictSource.Mark, null));
    }

    // Settled by its value, the first save spoke for the third click. The old read may end at any moment.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Nsfw_TakenBack_Nsfw_ClickedQuickly_StaysNsfw(int savesBeforeTheReadEnds)
    {
        var item = await SfwAsync();
        var read = await ReadHeldAsync();
        using var saves = new SemaphoreSlim(0);
        _marks.SaveHold = saves;
        var shownAgain = 0;
        Task<string?>[] clicks = [_session.MarkAsync([item], true), _session.MarkAsync([item], null), _session.MarkAsync([item], true)];
        _session.Changed += () => { if (IsShown("new.png")) Interlocked.Increment(ref shownAgain); };

        for (var i = 0; i <= clicks.Length; i++)
        {
            if (i == savesBeforeTheReadEnds)
            {
                _marks.ReadGate = null;
                read.SetResult();
                await Task.Delay(30);
                IsShown("new.png").Should().BeFalse();
            }

            if (i == clicks.Length) break;
            saves.Release();
            await clicks[i].WaitAsync(TimeSpan.FromSeconds(10));
            await Task.Delay(30);
            IsShown("new.png").Should().BeFalse($"after save {i + 1}");
        }

        await Task.Delay(50);
        (IsShown("new.png"), shownAgain).Should().Be((false, 0));
        _marks.Saved.Select(s => s.IsNsfw).Should().Equal(true, null, true);
        (await _marks.GetAsync()).Marks[item.Key].Should().BeTrue();
    }

    [Fact]
    public async Task AMarkThatCannotBeSaved_ShowsThePictureAgain_AndSaysWhy()
    {
        var item = await SfwAsync();
        var save = Gate();
        (_marks.SaveGate, _marks.SaveError) = (save.Task, new IOException("The disk is full."));
        var saving = _session.MarkAsync([item], true);
        IsShown("new.png").Should().BeFalse();
        var heard = 0;
        _session.Changed += () => heard++;

        save.SetResult();

        (await saving).Should().Be("The mark could not be saved: The disk is full.");
        (IsShown("new.png"), item.Verdict.Source, heard).Should().Be((true, GalleryVerdictSource.NotChecked, 1));
        _session.MarkProblem.Should().Be("The mark could not be saved: The disk is full.");
    }

    [Fact]
    public async Task ASaveThatFails_LeavesALaterClickAlone()
    {
        var item = await SfwAsync();
        using var saves = new SemaphoreSlim(0);
        (_marks.SaveHold, _marks.SaveError) = (saves, new IOException("The disk is full."));
        var first = _session.MarkAsync([item], true);
        var second = _session.MarkAsync([item], true);

        saves.Release();
        (await first.WaitAsync(TimeSpan.FromSeconds(10))).Should().NotBeNull();
        IsShown("new.png").Should().BeFalse("the second click is not decided yet");

        _marks.SaveError = null;
        saves.Release();
        (await second.WaitAsync(TimeSpan.FromSeconds(10))).Should().BeNull();
        IsShown("new.png").Should().BeFalse();
        _session.MarkProblem.Should().BeNull();
    }

    /// <summary>A window's thread that is busy until the test lets it go on.</summary>
    private sealed class BusyWindow : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _posted = new();

        public override void Post(SendOrPostCallback d, object? state) => _posted.Enqueue(() => Run(() => d(state)));

        public void Run(Action action)
        {
            var before = Current;
            SetSynchronizationContext(this);
            try
            {
                action();
            }
            finally
            {
                SetSynchronizationContext(before);
            }
        }

        public void GoOn()
        {
            while (_posted.TryDequeue(out var action)) action();
        }
    }

    // Review round 2: the read of the other window's mark began before this window noted that its own was saved. The mark of this
    // window then stayed on top of the library's newer word for good. A mark that changed nothing (null here) raises no event at all.
    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public async Task AnotherWindowsLaterMark_Counts_AlsoWhenThisWindowWasBusyMeanwhile(bool? mine)
    {
        var item = await SfwAsync();
        var window = new BusyWindow();
        Task<string?> save = null!;
        window.Run(() => save = _session.MarkAsync([item], mine));
        await Wait.Until(() => _marks.Saved.Count == 1, "this window's save");
        await Task.Delay(30);

        var reads = _marks.Reads;
        await _marks.SetMarkAsync([item.Key], true);
        await Wait.Until(() => _marks.Reads > reads, "the read of the other window's mark");
        await Task.Delay(50);
        await Wait.Until(() =>
        {
            window.GoOn();
            return save.IsCompleted;
        }, "this window");

        await Wait.Until(() => !IsShown("new.png"), "the library's newest word");
        item.Verdict.Should().Be(new GalleryVerdict(true, GalleryVerdictSource.Mark, null));
    }

    // Review round 2: the picture came back, and the reason went with the next picture's save.
    [Fact]
    public async Task WhyAMarkFailed_Stands_WhenAnotherPictureThatWasQueuedIsSaved()
    {
        var item = await SfwAsync();
        using var saves = new SemaphoreSlim(0);
        (_marks.SaveHold, _marks.SaveError) = (saves, new IOException("The disk is full."));
        var failed = _session.MarkAsync([item], true);
        var queued = _session.MarkAsync([Item("sensitive.png")], true);
        saves.Release();
        (await failed.WaitAsync(TimeSpan.FromSeconds(10))).Should().NotBeNull();

        _marks.SaveError = null;
        saves.Release();
        (await queued.WaitAsync(TimeSpan.FromSeconds(10))).Should().BeNull();

        (IsShown("new.png"), IsShown("sensitive.png")).Should().Be((true, false));
        _session.MarkProblem.Should().Be("The mark could not be saved: The disk is full.");

        // Another mark is a new question: the old answer goes with the click.
        var next = _session.MarkAsync([Item("clip.mp4")], true);
        _session.MarkProblem.Should().BeNull();
        saves.Release();
        await next.WaitAsync(TimeSpan.FromSeconds(10));
        _session.MarkProblem.Should().BeNull();
    }

    // ---------- the tags ----------

    [Fact]
    public async Task TheTags_AreThoseOfTheRatingThatIsTheFiles_ReadOnce()
    {
        FourFiles();
        var path = Path.Combine(_fixture.Root, "explicit.png");
        _marks.Tags[path] = [new GalleryTag("dog", 0.5)];
        await StartedAsync();
        var item = Item("explicit.png");
        item.Tags.Should().BeNull("nobody asked for them");
        Item("new.png").Tags.Should().BeEmpty("the tagger never saw it");

        await _session.LoadTagsAsync(item);
        await _session.LoadTagsAsync(item);
        item.Tags.Should().Equal(new GalleryTag("dog", 0.5));
        _marks.TagReads.Should().Be(1);

        // An unchanged rating keeps them, another one has other tags, and a changed file has none.
        var reads = _marks.Reads;
        _marks.RaiseChanged();
        await Wait.Until(() => _marks.Reads == reads + 1, "the read");
        await Task.Delay(30);
        item.Tags.Should().NotBeNull();
        _marks.Rate(path, "general");
        _marks.RaiseChanged();
        await Wait.Until(() => item.Tags is null, "the new rating");
        File.WriteAllText(path, "another picture");
        await _session.RefreshAsync();
        item.Tags.Should().BeEmpty();
    }

    // The rating changes while its tags are read: they are another rating's by then.
    [Fact]
    public async Task TagsReadForAnOlderRating_DoNotLand()
    {
        FourFiles();
        var path = Path.Combine(_fixture.Root, "explicit.png");
        _marks.Tags[path] = [new GalleryTag("dog", 0.5)];
        await StartedAsync();
        var item = Item("explicit.png");
        var gate = Gate();
        _marks.TagGate = gate.Task;

        var load = _session.LoadTagsAsync(item);
        await Wait.Until(() => _marks.TagReads == 1, "the read of the tags");
        _marks.Rate(path, "general");
        _marks.RaiseChanged();
        await Wait.Until(() => !item.Verdict.IsNsfw, "the new rating");
        gate.SetResult();
        await load;

        item.Tags.Should().BeNull("nobody has read the new rating's tags");
        await _session.LoadTagsAsync(item);
        item.Tags.Should().Equal(new GalleryTag("dog", 0.5));
    }

    [Fact]
    public async Task TagsThatCannotBeRead_AreTriedAgain()
    {
        FourFiles();
        await StartedAsync();
        var item = Item("explicit.png");
        _marks.ReadError = new IOException("The disk is asleep.");

        await _session.LoadTagsAsync(item);
        item.Tags.Should().BeNull();

        _marks.ReadError = null;
        await _session.LoadTagsAsync(item);
        item.Tags.Should().BeEmpty();
    }

    // The library and its marks live as long as the app, as the list does.
    [Fact]
    public async Task ASessionWhoseWindowWent_LetsGoOfTheLibrary_AlsoInTheMiddleOfARead()
    {
        FourFiles();
        _marks.ReadGate = new TaskCompletionSource().Task;
        await _session.StartAsync();
        (_marks.Listeners, _database.ChangedSubscribers).Should().Be((1, 1));
        var heard = 0;
        _session.Changed += () => heard++;

        _session.Dispose();
        await Task.Delay(50);

        (_marks.Listeners, _database.ChangedSubscribers, heard).Should().Be((0, 0, 0));
        _database.EverSubscribed.Should().ContainSingle().Which.Should().NotThrow("an event may be on its way already");
    }

    [Fact]
    public async Task ASessionWhoseWindowWent_IsSilent()
    {
        await _session.StartAsync();
        var heard = 0;
        _session.Changed += () => heard++;

        _session.Dispose();
        _fixture.Picture("a.png");
        await _list.RefreshAsync();

        heard.Should().Be(0);
        _session.View!.Items.Should().BeEmpty();
    }

    // The list lives as long as the app: a session it still knew would never be freed.
    [Fact]
    public async Task ASessionWhoseWindowWent_LetsGoOfTheList()
    {
        var list = new CountingList();
        var session = NewSession(list);
        await session.StartAsync();
        list.Listeners.Should().Be(1);

        session.Dispose();

        list.Listeners.Should().Be(0);
    }

    private sealed class CountingList : IGalleryList
    {
        public GalleryListState Current { get; } = new(GalleryStatus.NoFolders, [], 0, 0, [], 0, null);

        public bool IsReading => false;

        public int Listeners => Changed?.GetInvocationList().Length ?? 0;

        public event Action? Changed;

        public Task<GalleryListState> RefreshAsync(CancellationToken ct = default) => Task.FromResult(Current);
    }
}
