using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Downloads.Recipes;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Gallery;

/// <summary>The Gallery's state in one window (#74): the items that stay while their files do, their sizes, the layout.</summary>
public sealed partial class GallerySessionTests : IDisposable
{
    private readonly GalleryFixture _fixture = new();
    private readonly FakeStudioSettingsStore _settings = new();
    private readonly FakeGalleryMarks _marks = new();
    private readonly FixtureBin _bin = new();
    private readonly FakeStudioDatabase _database = new();
    private readonly FakeContentModeService _mode = new() { Mode = ContentMode.Nsfw };
    private readonly ManualClock _clock = new(LocalNoon);
    private readonly GalleryTagIndex _index;
    private readonly FakeStillLook _stills = new();
    private readonly GalleryList _list;
    private readonly GallerySession _session;

    // 22 December 2026, noon, wherever the tests run.
    private static DateTimeOffset LocalNoon => new(new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Local));

    public GallerySessionTests()
    {
        _settings.Settings = GalleryFixture.SettingsWith(_fixture.Root);
        _list = new GalleryList(_settings, new GalleryFolderChanges(), _bin, _marks);
        _index = new GalleryTagIndex(_marks, _database, _log.For<GalleryTagIndex>());
        _session = NewSession(_list);
    }

    public void Dispose()
    {
        _session.Dispose();
        _index.Dispose();
        _fixture.Dispose();
    }

    private GallerySession NewSession(IGalleryList list) =>
        new(list, _settings, new DatasetMediaKeys(), new DatasetPreviews(_fixture.Previews), _marks, _index, _stills, _database, _mode, _clock, _log.For<GallerySession>());

    private readonly DiffusionNexus.Studio.Tests.Support.TestLog _log = new();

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
        var list = new GalleryList(_settings, new GalleryFolderChanges(), _bin, _marks, paths =>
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

        // The session reads it by itself after the look, which may be quicker than this test.
        using var hold = new ManualResetEventSlim();
        var read = _session.SizeOf;
        _session.SizeOf = media =>
        {
            hold.Wait(PatientWaits.Hold);
            return read(media);
        };
        _fixture.Picture("a.png", width: 10, height: 20);
        await _session.RefreshAsync();

        (item.SizeKnown, item.AspectRatio).Should().Be((false, 3), "a square in between would move every tile after it");
        item.Picture.Url.Should().NotBe(address);
        hold.Set();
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
        using var overlap = new ManualResetEventSlim();
        _session.SizeOf = media =>
        {
            reads.Add(media.Name);
            var at = Interlocked.Increment(ref now);
            InterlockedMax(ref most, at);

            // The first read lasts until a second one is at work: on a busy PC they came one after the other. When none comes in time, no
            // later read waits again, and the count below says 1.
            if (at > 1) overlap.Set();
            if (!overlap.Wait(PatientWaits.Guard)) overlap.Set();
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

    // ---------- how a picture was made (#78) ----------

    private static GenerationRead Made(string prompt) =>
        new(new ImageRecipeData { Prompt = prompt, Loras = [new RecipeLoraUse("ink", null, 0.8, null)] }, null, GenerationReadState.Read, null);

    private static GenerationRead Locked => new(new ImageRecipeData(), null, GenerationReadState.NotReadable, "It is in use.", IsFileFault: true);

    /// <summary>The viewer still shows it.</summary>
    private static readonly Func<bool> OnScreen = () => true;

    /// <summary>The names that were read, in their order. <paramref name="answer"/> is asked on the reading thread.</summary>
    private System.Collections.Concurrent.ConcurrentQueue<string> CountGenerationReads(Func<GenerationRead> answer)
    {
        var reads = new System.Collections.Concurrent.ConcurrentQueue<string>();
        _session.GenerationOf = (path, _) =>
        {
            reads.Enqueue(Path.GetFileName(path));
            return answer();
        };
        return reads;
    }

    [Fact]
    public async Task HowAPictureWasMade_IsReadForTheOneThatIsAskedFor_AndForNoOther()
    {
        for (var i = 0; i < 500; i++) _fixture.Video($"{i:000}.mp4", minutes: i);
        var reads = CountGenerationReads(() => Made("a fox"));
        await _session.StartAsync();
        var items = _session.View!.Items;
        await _session.PrepareAsync(items);
        await _session.RefreshAsync();
        items.Should().HaveCount(500).And.OnlyContain(i => i.Info == null);
        reads.Should().BeEmpty("the list needs none of it");

        await _session.LoadGenerationAsync(items[7], OnScreen);

        reads.Should().Equal(items[7].Title);
        items[7].Info!.Prompt.Should().Be("a fox");
        items.Count(i => i.Info is not null).Should().Be(1);
    }

    [Fact]
    public async Task CallersThatAskAtOnce_ShareOneRead_AndItIsNotReadAgain()
    {
        _fixture.Picture("a.png", width: 30, height: 10);
        await _session.StartAsync();
        var item = _session.View!.Items[0];
        using var hold = new ManualResetEventSlim();
        var reads = CountGenerationReads(() =>
        {
            hold.Wait(PatientWaits.Hold);
            return Made("a fox");
        });

        var asked = Enumerable.Range(0, 5).Select(_ => _session.LoadGenerationAsync(item, OnScreen)).ToArray();
        await Wait.Until(() => reads.Count == 1, "the first read");
        await Task.Delay(50);
        item.Info.Should().BeNull();
        hold.Set();
        await Task.WhenAll(asked);
        await _session.LoadGenerationAsync(item, OnScreen);

        reads.Should().HaveCount(1);
        item.Info!.Width.Should().BeNull("the size is read apart");
        await _session.PrepareAsync([item]);
        (item.Info!.Width, item.Info.Height).Should().Be((30, 10), "and it is the file's own");
        reads.Should().HaveCount(1);
    }

    // Five wait for a file that is locked: one answer is enough for all of them.
    [Fact]
    public async Task CallersThatAskAtOnce_ShareTheAnswerThatItCouldNotBeRead()
    {
        _fixture.Picture("a.png");
        await _session.StartAsync();
        var item = _session.View!.Items[0];
        using var hold = new ManualResetEventSlim();
        var reads = CountGenerationReads(() =>
        {
            hold.Wait(PatientWaits.Hold);
            return Locked;
        });

        var asked = Enumerable.Range(0, 5).Select(_ => _session.LoadGenerationAsync(item, OnScreen)).ToArray();
        await Wait.Until(() => reads.Count == 1, "the first read");
        hold.Set();
        await Task.WhenAll(asked);

        reads.Should().HaveCount(1);
        await _session.LoadGenerationAsync(item, OnScreen);
        reads.Should().HaveCount(2, "whoever asks after the answer reads again");
    }

    // Review round 1: stepping over 59 slow files had 58 reads running at once.
    [Fact]
    public async Task Reads_RunOneAfterTheOther_AndOnesNobodyWantsAnyMoreNeverStart()
    {
        for (var i = 0; i < 20; i++) _fixture.Picture($"{i:00}.png", minutes: 50 - i);
        await _session.StartAsync();
        var items = _session.View!.Items;
        using var hold = new ManualResetEventSlim();
        var (now, most) = (0, 0);
        var reads = CountGenerationReads(() =>
        {
            InterlockedMax(ref most, Interlocked.Increment(ref now));
            hold.Wait(PatientWaits.Hold);
            Interlocked.Decrement(ref now);
            return Made("a fox");
        });
        var onScreen = items[0];

        var asked = new List<Task> { _session.LoadGenerationAsync(items[0], () => ReferenceEquals(Volatile.Read(ref onScreen), items[0])) };
        await Wait.Until(() => reads.Count == 1, "the first read");
        foreach (var item in items.Skip(1))
        {
            Volatile.Write(ref onScreen, item);
            asked.Add(_session.LoadGenerationAsync(item, () => ReferenceEquals(Volatile.Read(ref onScreen), item)));
        }

        hold.Set();
        await Task.WhenAll(asked);

        reads.Should().Equal(["00.png", "19.png"], "the one that was running, and the one that ends on screen");
        most.Should().Be(1);
        items[19].Info!.Prompt.Should().Be("a fox");
    }

    // ---------- a read that takes longer than anyone waits (review round 3: its answer comes late) ----------

    private const string NotRead = "The generation data in this file could not be read.";

    private static readonly GenerationRead TookTooLong = new(new ImageRecipeData(), null, GenerationReadState.TookTooLong, "It took too long.");

    /// <summary>Every read takes too long. The files that were opened, and who waits for the answer of each.</summary>
    private List<(string Name, Action<GenerationRead> Late)> EveryReadTakesTooLong()
    {
        var reads = new List<(string, Action<GenerationRead>)>();
        _session.GenerationOf = (path, late) =>
        {
            lock (reads) reads.Add((Path.GetFileName(path), late));
            return TookTooLong;
        };
        return reads;
    }

    private async Task<GalleryItem> OneItemAsync()
    {
        _fixture.Picture("a.png");
        await _session.StartAsync();
        return _session.View!.Items[0];
    }

    [Fact]
    public async Task ALateAnswer_IsShownByItself_AndMeanwhileNothingIsReadAgain()
    {
        var item = await OneItemAsync();
        await _session.PrepareAsync([item]);
        var reads = EveryReadTakesTooLong();
        await _session.LoadGenerationAsync(item, OnScreen);
        item.Info!.Note.Should().Be(NotRead);
        await _session.LoadGenerationAsync(item, OnScreen);
        await _session.RefreshAsync();
        await _session.LoadGenerationAsync(item, OnScreen);
        var changes = 0;
        _session.Changed += () => changes++;

        reads.Should().ContainSingle().Which.Late(Made("a fox"));

        (item.Info!.Prompt, item.Info.Width, changes).Should().Be(("a fox", 4, 1));
        item.Info.Note.Should().BeNull();
        await _session.LoadGenerationAsync(item, OnScreen);
        reads.Should().HaveCount(1, "now it is known");
    }

    // A slow drive, and the program that made the picture writes it once more.
    [Fact]
    public async Task ALateAnswer_OfAFileThatIsAnotherByNow_IsDropped()
    {
        var item = await OneItemAsync();
        var reads = EveryReadTakesTooLong();
        await _session.LoadGenerationAsync(item, OnScreen);
        _fixture.Picture("a.png", width: 9, height: 9);
        await _session.RefreshAsync();
        var changes = 0;
        _session.Changed += () => changes++;

        reads[0].Late(Made("the file before"));
        item.Info.Should().BeNull();
        await _session.LoadGenerationAsync(item, OnScreen);
        reads.Should().HaveCount(2, "the new file has a read of its own");
        reads[0].Late(Made("the file before"));
        (item.Info!.Note, changes).Should().Be((NotRead, 0));

        reads[1].Late(Made("a fox"));
        (item.Info!.Prompt, changes).Should().Be(("a fox", 1));
    }

    [Fact]
    public async Task ASessionWhoseWindowWent_TakesNoLateAnswer()
    {
        var item = await OneItemAsync();
        var reads = EveryReadTakesTooLong();
        await _session.LoadGenerationAsync(item, OnScreen);
        _session.Dispose();

        reads[0].Late(Made("a fox"));

        item.Info!.Note.Should().Be(NotRead);
    }

    // The worker may end right after it was given up: its answer must not be lost under the sentence that is still on its way.
    [Fact]
    public async Task ALateAnswer_ThatIsThereBeforeTheSentence_Counts()
    {
        var item = await OneItemAsync();
        Thread? worker = null;
        _session.GenerationOf = (_, late) =>
        {
            worker = new Thread(() => late(Made("a fox"))) { IsBackground = true };
            worker.Start();
            SpinWait.SpinUntil(() => worker.ThreadState.HasFlag(ThreadState.WaitSleepJoin), TimeSpan.FromSeconds(10)).Should().BeTrue("it waits for the sentence");
            return TookTooLong;
        };

        await _session.LoadGenerationAsync(item, OnScreen);
        worker!.Join(TimeSpan.FromSeconds(10)).Should().BeTrue();

        item.Info!.Prompt.Should().Be("a fox");
    }

    // A server that is gone is looked for for some 20 seconds, and then there is a reason. The page asks again when it hears of it: with
    // another sentence for each new try the two would call each other for ever.
    [Fact]
    public async Task AReasonThatComesLate_StaysWhileItIsTriedAgain_AndTheSameOneIsNoNews()
    {
        var item = await OneItemAsync();
        var reads = EveryReadTakesTooLong();
        await _session.LoadGenerationAsync(item, OnScreen);
        var changes = 0;
        _session.Changed += () => changes++;
        reads[0].Late(Locked);
        var said = item.Info!;
        (said.Note, changes).Should().Be(("The file could not be read: It is in use.", 1));

        await _session.LoadGenerationAsync(item, OnScreen);
        reads.Should().HaveCount(2, "a file that could not be read is tried again");
        item.Info.Should().BeSameAs(said);
        reads[1].Late(Locked);
        item.Info.Should().BeSameAs(said);
        changes.Should().Be(1);

        await _session.LoadGenerationAsync(item, OnScreen);
        reads[2].Late(Made("a fox"));
        (item.Info!.Prompt, changes).Should().Be(("a fox", 2));
    }

    // The last round: with two reasons that take turns each one was news.
    [Fact]
    public async Task ReasonsThatComeLate_AreNewsOnce_ForTheFileAsItIs_AndDataAlways()
    {
        var item = await OneItemAsync();
        var reads = EveryReadTakesTooLong();
        var changes = 0;
        for (var i = 0; i < 4; i++)
        {
            await _session.LoadGenerationAsync(item, OnScreen);
            _session.Changed += Count;
            reads[i].Late(Locked with { Error = i % 2 == 0 ? "A" : "B" });
            _session.Changed -= Count;
            item.Info!.Note.Should().Be($"The file could not be read: {(i % 2 == 0 ? "A" : "B")}", "the newest reason is there for the next look");
        }

        changes.Should().Be(1);

        await _session.LoadGenerationAsync(item, OnScreen);
        _session.Changed += Count;
        reads[4].Late(Made("a fox"));
        changes.Should().Be(2);

        // Another file has its own first time.
        _fixture.Picture("a.png", width: 9, height: 9);
        await _session.RefreshAsync();
        await _session.LoadGenerationAsync(item, OnScreen);
        changes = 0;
        reads[5].Late(Locked);
        changes.Should().Be(1);

        void Count() => changes++;
    }

    // ---------- a file that is another one than the listed (#89, after review round 1) ----------

    /// <summary>How many looks at the folders began since.</summary>
    private Func<int> CountLooks()
    {
        var (looks, wasReading) = (0, false);
        _list.Changed += () =>
        {
            if (_list.IsReading && !wasReading) Interlocked.Increment(ref looks);
            wasReading = _list.IsReading;
        };
        return () => Volatile.Read(ref looks);
    }

    [Fact]
    public async Task AFileThatWasSavedOver_GivesNothing_AndTheFoldersAreLookedAt_WhichNobodyWaitsFor()
    {
        _fixture.PictureMadeWith("a.png", "a fox\nSteps: 20", width: 8, height: 4);
        await _session.StartAsync();
        var item = _session.View!.Items.Single();
        var looks = CountLooks();
        _fixture.PictureMadeWith("a.png", "a grey cat\nSteps: 8", width: 30, height: 10);

        await Task.WhenAll(_session.PrepareAsync([item]), _session.LoadGenerationAsync(item, OnScreen));
        item.Info.Should().BeNull();

        await Wait.Until(() => item.File.Media.Length == new FileInfo(item.Key).Length, "the look");
        item.Info.Should().BeNull("nobody has asked for the new file's");
        await _session.PrepareAsync([item]);
        await _session.LoadGenerationAsync(item, OnScreen);
        (item.Info!.Prompt, item.Info.Width, looks()).Should().Be(("a grey cat", 30, 1));
    }

    // The size stands in the same panel.
    [Fact]
    public async Task TheSizeOfAFileThatWasSavedOver_IsNotTaken()
    {
        var item = await OneItemAsync();
        _fixture.Picture("a.png", width: 30, height: 10);

        await _session.PrepareAsync([item]);
        (item.SizeKnown, item.AspectRatio).Should().Be((false, 1));

        await _session.RefreshAsync();
        await _session.PrepareAsync([item]);
        (item.SizeKnown, item.AspectRatio).Should().Be((true, 3));
    }

    // Review round 2 of #89: nobody asks for a drawn tile's size again, and a look that finds the new file changes no list.
    [Fact]
    public async Task ALookThatBringsAnotherFile_ReadsItsSizeByItself_AndNoOther()
    {
        _fixture.Picture("a.png", minutes: 3);
        _fixture.Picture("b.png", minutes: 2);
        _fixture.Picture("never drawn.png", minutes: 1);
        await _session.StartAsync();
        var items = _session.View!.Items;
        await _session.PrepareAsync([items[0], items[1]]);
        var reads = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var read = _session.SizeOf;
        _session.SizeOf = m =>
        {
            reads.Enqueue(m.Name);
            return read(m);
        };
        await _session.RefreshAsync();
        await Task.Delay(50);
        reads.Should().BeEmpty("nothing changed");

        _fixture.Picture("a.png", minutes: 3, width: 40, height: 10);
        _fixture.Picture("never drawn.png", minutes: 1, width: 40, height: 10);
        var ratioAtChange = 0.0;
        _session.Changed += () => ratioAtChange = items[0].AspectRatio;
        await _session.RefreshAsync();

        await Wait.Until(() => Volatile.Read(ref ratioAtChange) == 4, "the word that it has another shape");
        reads.Should().Equal(["a.png"], "a tile that was never drawn has nobody who waits for its size");
    }

    [Fact]
    public async Task ASizeThatWasRefused_IsReadByTheNextLook()
    {
        var item = await OneItemAsync();
        _fixture.Picture("a.png", width: 40, height: 10);
        await _session.PrepareAsync([item]);
        item.SizeKnown.Should().BeFalse();

        await _session.RefreshAsync();

        await Wait.Until(() => item.SizeKnown, "its size");
        item.AspectRatio.Should().Be(4);
    }

    // The look finds the file that was listed all the time: nothing changed, and its size is still owed.
    [Fact]
    public async Task ASizeThatWasRefused_IsReadByTheNextLook_AlsoWhenTheListedFileIsBack()
    {
        var path = _fixture.Picture("a.png", width: 30, height: 10);
        await _session.StartAsync();
        var item = _session.View!.Items.Single();
        var (bytes, time) = (File.ReadAllBytes(path), File.GetLastWriteTimeUtc(path));
        _fixture.Picture("a.png", width: 40, height: 10);
        await _session.PrepareAsync([item]);
        File.WriteAllBytes(path, bytes);
        File.SetLastWriteTimeUtc(path, time);

        await _session.RefreshAsync();

        await Wait.Until(() => item.SizeKnown, "its size");
        item.AspectRatio.Should().Be(3);
    }

    [Fact]
    public async Task AnUnchangedFile_IsReadAsBefore_WithoutALook()
    {
        _fixture.PictureMadeWith("a.png", "a fox\nSteps: 20", width: 8, height: 4);
        await _session.StartAsync();
        var (item, looks) = (_session.View!.Items.Single(), CountLooks());

        await Task.WhenAll(_session.PrepareAsync([item]), _session.LoadGenerationAsync(item, OnScreen));
        await Task.Delay(50);

        (item.Info!.Prompt, item.Info.Width, looks()).Should().Be(("a fox", 8, 0));
    }

    [Fact]
    public async Task AFileThatCannotBeOpened_IsSaidToBeSo_AlsoWhenItIsAnotherOne()
    {
        var item = await OneItemAsync();
        var looks = CountLooks();
        _session.GenerationOf = (_, _) => Locked;
        _fixture.Picture("a.png", width: 30, height: 10);

        await _session.LoadGenerationAsync(item, OnScreen);
        await Task.Delay(50);

        (item.Info!.Note, looks()).Should().Be(("The file could not be read: It is in use.", 0));
    }

    // A program that writes the picture anew all the time, and a page that asks again whenever it hears of anything: one look for the file
    // as it is listed, and the next one for another file not before some seconds are over.
    [Fact]
    public async Task AFileThatKeepsChanging_DoesNotKeepTheFoldersBusy()
    {
        var item = await OneItemAsync();
        var (looks, width) = (CountLooks(), 5);
        _session.GenerationOf = (_, _) =>
        {
            _fixture.Picture("a.png", width: Interlocked.Increment(ref width), height: 40);
            return Made("too late already");
        };
        _session.Changed += () => _ = _session.LoadGenerationAsync(item, OnScreen);

        await LoadedAndLookedAsync();
        (looks(), item.Info).Should().Be((1, null));

        _clock.Advance(GallerySession.NextLookForAnotherFile + TimeSpan.FromMilliseconds(1));
        await LoadedAndLookedAsync();
        (looks(), item.Info).Should().Be((2, null));

        // The wait at the end is for a look too many. On a slow PC the one that is wanted takes longer, so that one is waited for.
        async Task LoadedAndLookedAsync()
        {
            await _session.LoadGenerationAsync(item, OnScreen);
            await Wait.Until(() => !_session.IsLookingForAnother, "the look for the other file");
            await Task.Delay(300);
        }
    }

    // The bound is of one picture: the next one that was saved over gets its look at once.
    [Fact]
    public async Task AnotherPictureThatWasSavedOver_GetsItsOwnLook_AlsoWithinTheSameSeconds()
    {
        _fixture.Picture("a.png", minutes: 2);
        _fixture.Picture("b.png", minutes: 1);
        await _session.StartAsync();
        var (a, b) = (_session.View!.Items[0], _session.View.Items[1]);
        var looks = CountLooks();
        bool IsListedAnew(GalleryItem item) => item.File.Media.Length == new FileInfo(item.Key).Length;

        _fixture.Picture("a.png", minutes: 2, width: 30, height: 10);
        await _session.LoadGenerationAsync(a, OnScreen);
        await Wait.Until(() => IsListedAnew(a) && !_list.IsReading, "the look for the first");

        _fixture.Picture("b.png", minutes: 1, width: 30, height: 10);
        await _session.LoadGenerationAsync(b, OnScreen);
        await Wait.Until(() => IsListedAnew(b) && !_list.IsReading, "the look for the second");
        looks().Should().Be(2);
    }

    // Whatever makes the listing and the file disagree for good: the look brings nothing new, and is not asked for again.
    [Fact]
    public async Task AFileThatIsNeverAsListed_IsLookedForOnce()
    {
        var path = _fixture.Picture("a.png");
        var list = new CountedList(GalleryFiles.Read([_fixture.Root]));
        using var session = NewSession(list);
        await session.StartAsync();
        var (item, before) = (session.View!.Items.Single(), list.Looks);
        session.GenerationOf = (_, _) => Made("another file's");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-1));

        for (var i = 0; i < 5; i++)
        {
            await session.LoadGenerationAsync(item, OnScreen);
            _clock.Advance(TimeSpan.FromMinutes(1));
        }

        (list.Looks - before, item.Info).Should().Be((1, null));
    }

    /// <summary>Finds the same at every look.</summary>
    private sealed class CountedList(GalleryRead read) : IGalleryList
    {
        private int _looks;

        public int Looks => Volatile.Read(ref _looks);

        public GalleryListState Current { get; } = new(GalleryStatus.Ready, read.Files, read.Pictures, read.Videos, [], 0, null);

        public bool IsReading => false;

        public event Action? Changed { add { } remove { } }

        public Task SetFavoritesAsync(IReadOnlyCollection<string> paths, bool favorite, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> DeleteAsync(IReadOnlyList<string> paths, IProgress<int>? done = null, Action<string, bool>? toBin = null, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<GalleryListState> RefreshAsync(CancellationToken ct = default)
        {
            Interlocked.Increment(ref _looks);
            return Task.FromResult(Current);
        }
    }

    // The very work of the app: a file that takes for ever costs the next picture the limit, not more.
    [Fact]
    public async Task AFileThatTakesForEver_GivesItsTurnBack()
    {
        _fixture.Picture("a.png", minutes: 2);
        _fixture.Picture("b.png", minutes: 1);
        await _session.StartAsync();
        var items = _session.View!.Items;
        var timed = new TimedReads(4);
        using var never = new ManualResetEventSlim();
        _session.GenerationOf = (path, late) => timed.Run(() =>
        {
            if (path.EndsWith("a.png", StringComparison.Ordinal)) never.Wait(PatientWaits.Hold);
            return Made("a fox");
        }, TimeSpan.FromMilliseconds(path.EndsWith("a.png", StringComparison.Ordinal) ? 200 : 10_000), late);

        await Task.WhenAll(_session.LoadGenerationAsync(items[0], OnScreen), _session.LoadGenerationAsync(items[1], OnScreen)).WaitAsync(TimeSpan.FromSeconds(10));

        items[0].Info!.Note.Should().Be("The generation data in this file could not be read.");
        items[1].Info!.Prompt.Should().Be("a fox");
        timed.GivenUp.Should().Be(1);
        never.Set();
    }

    // What the window uses without a word from anyone: a pipe nobody writes to answers as little as a drive that is gone.
    [Fact]
    public async Task TheSessionsOwnRead_HasATimeLimit()
    {
        var name = $"dn-studio-{Guid.NewGuid():N}";
        using var pipe = new System.IO.Pipes.NamedPipeServerStream(name, System.IO.Pipes.PipeDirection.InOut, 1, System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);

        var read = await Task.Factory.StartNew(() => _session.GenerationOf($"//./pipe/{name}", _ => { }), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)
            .WaitAsync(GallerySession.GenerationLimit + TimeSpan.FromSeconds(8));

        read.State.Should().Be(GenerationReadState.TookTooLong);
    }

    [Fact]
    public async Task ASessionWhoseWindowWent_ReadsNoGenerationData_AndLeavesNobodyWaiting()
    {
        for (var i = 0; i < 5; i++) _fixture.Picture($"{i}.png", minutes: 9 - i);
        await _session.StartAsync();
        var items = _session.View!.Items;
        using var hold = new ManualResetEventSlim();
        var reads = CountGenerationReads(() =>
        {
            hold.Wait(PatientWaits.Hold);
            return Made("a fox");
        });
        var asked = items.Select(i => _session.LoadGenerationAsync(i, OnScreen)).ToArray();
        await Wait.Until(() => reads.Count == 1, "the first read");

        _session.Dispose();
        hold.Set();
        await Task.WhenAll(asked).WaitAsync(TimeSpan.FromSeconds(10));

        reads.Should().HaveCount(1);
    }

    // The size row must not show the file before.
    [Fact]
    public async Task AChangedFile_WhoseSizeCannotBeRead_ShowsNoSize()
    {
        _fixture.Picture("a.png", width: 30, height: 10);
        await _session.StartAsync();
        var item = _session.View!.Items[0];
        CountGenerationReads(() => Made("a fox"));
        await _session.PrepareAsync([item]);
        await _session.LoadGenerationAsync(item, OnScreen);
        item.Info!.Width.Should().Be(30);

        _fixture.Picture("a.png", width: 10, height: 20);
        _session.SizeOf = _ => new PictureSize(null, false);
        await _session.RefreshAsync();
        await _session.PrepareAsync([item]);
        await _session.LoadGenerationAsync(item, OnScreen);

        (item.Info!.Prompt, item.Info.Width, item.Info.Height).Should().Be(("a fox", null, null));
        item.AspectRatio.Should().Be(3, "the tile keeps its proportions until the new ones are known");
    }

    [Fact]
    public async Task AChangedFile_SaysNothingOfTheOneBefore_AndIsReadAgain()
    {
        _fixture.PictureMadeWith("a.png", "a fox\nSteps: 20", width: 30, height: 10);
        await _session.StartAsync();
        var item = _session.View!.Items[0];
        await _session.PrepareAsync([item]);
        await _session.LoadGenerationAsync(item, OnScreen);
        (item.Info!.Prompt, item.Info.Steps, item.Info.Width).Should().Be(("a fox", 20, 30));

        _fixture.PictureMadeWith("a.png", "a grey cat\nSteps: 8", width: 10, height: 20);
        await _session.RefreshAsync();

        item.Info.Should().BeNull();
        await _session.LoadGenerationAsync(item, OnScreen);
        await _session.PrepareAsync([item]);
        (item.Info!.Prompt, item.Info.Steps, item.Info.Width).Should().Be(("a grey cat", 8, 10));
    }

    [Fact]
    public async Task AFileThatChangesWhileItIsRead_IsReadAgain()
    {
        _fixture.Picture("a.png");
        await _session.StartAsync();
        var item = _session.View!.Items[0];
        _session.GenerationOf = (_, _) =>
        {
            item.Change(item.File with { CreatedUtc = DateTime.UtcNow });
            return Made("the file before");
        };

        await _session.LoadGenerationAsync(item, OnScreen);
        item.Info.Should().BeNull();

        _session.GenerationOf = (_, _) => Made("a fox");
        await _session.LoadGenerationAsync(item, OnScreen);
        item.Info!.Prompt.Should().Be("a fox");
    }

    // Whoever compares it by reference (the page) draws nothing for a file that stays locked.
    [Fact]
    public async Task AFileThatCannotBeRead_IsTriedAgain_AndTheSameAnswerIsTheSameInstance()
    {
        var path = _fixture.PictureMadeWith("a.png", "a fox\nSteps: 20");
        await _session.StartAsync();
        var item = _session.View!.Items[0];

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await _session.LoadGenerationAsync(item, OnScreen);
            var said = item.Info!;
            said.Note.Should().StartWith("The file could not be read: ").And.Contain("'a.png'").And.NotContain(_fixture.Root);

            await _session.LoadGenerationAsync(item, OnScreen);
            item.Info.Should().BeSameAs(said);
        }

        await _session.LoadGenerationAsync(item, OnScreen);
        (item.Info!.Prompt, item.Info.Note).Should().Be(("a fox", null));
    }

    // The row would be missing for good.
    [Fact]
    public async Task ASizeThatCouldNotBeRead_ComesLater_AndTheSameLorasKeepTheInstance()
    {
        _fixture.Picture("a.png");
        await _session.StartAsync();
        var item = _session.View!.Items[0];
        var reads = CountGenerationReads(() => Made("a fox"));
        _session.SizeOf = _ => new PictureSize(null, false);
        await _session.LoadGenerationAsync(item, OnScreen);
        var before = item.Info!;
        await _session.PrepareAsync([item]);
        item.Info.Should().BeSameAs(before);
        before.Width.Should().BeNull();

        _session.SizeOf = _ => new PictureSize((30, 10), true);
        await _session.PrepareAsync([item]);

        (item.Info!.Prompt, item.Info.Width, reads.Count).Should().Be(("a fox", 30, 1));
    }

    [Fact]
    public async Task AVideo_IsNotSaidToHaveItsPreviewsSize()
    {
        _fixture.Video("clip.mp4");
        _fixture.Picture(@".thumbnails\clip_thumb.webp", width: 40, height: 10);
        await _session.StartAsync();
        var item = _session.View!.Items[0];
        CountGenerationReads(() => Made("a fox"));

        await _session.PrepareAsync([item]);
        await _session.LoadGenerationAsync(item, OnScreen);

        item.AspectRatio.Should().Be(4);
        (item.Info!.Width, item.Info.Height).Should().Be((null, null));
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

        await _session.SetLayoutAsync(GalleryLayout.Masonry);
        (_session.Layout, _settings.Settings.GalleryLayout).Should().Be((GalleryLayout.Masonry, GalleryLayout.Masonry));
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

    // ---------- the toolbar and the search (#76) ----------

    /// <summary>Ten files over four folders and two years; three of them NSFW. Today is 22 December 2026.</summary>
    private void TenFiles()
    {
        _marks.Rate(_fixture.Created(_fixture.Picture("fox 1.png"), "2026-12-22 08:00"), "explicit");
        _fixture.Created(_fixture.Picture("fox 2.png"), "2026-12-22 09:00");
        _fixture.Created(_fixture.Picture(@"portraits\Fox 3.png"), "2026-12-21 23:59");
        _fixture.Created(_fixture.Picture(@"portraits\cat 1.png"), "2026-12-01 10:00");
        _fixture.Created(_fixture.Video(@"portraits\cat 2.mp4"), "2026-12-01 11:00");
        _marks.Rate(_fixture.Created(_fixture.Picture(@"portraits\old\cat 3.png"), "2026-05-01 10:00"), "questionable");
        _fixture.Created(_fixture.Picture(@"portraits\old\png.png"), "2025-05-01 10:00");
        _fixture.Created(_fixture.Video("fox 4.mp4"), "2025-05-02 10:00");
        _marks.Mark(_fixture.Created(_fixture.Video(@"clips\dog.mp4"), "2025-05-03 10:00"), true);
        _fixture.Created(_fixture.Picture(@"clips\dog.png"), "2024-12-31 23:59");
    }

    private static readonly GalleryViewSetting Default = GalleryViewSetting.Default;

    [Fact]
    public async Task TheChoices_AreReadAtTheStart_AndSavedOnEachChange()
    {
        TenFiles();
        _settings.Settings = _settings.Settings with { GalleryView = Default with { Sort = GallerySort.NameAToZ, Kinds = GalleryKinds.Videos, TileSize = 240 } };
        await StartedAsync();

        _session.Choices.TileSize.Should().Be(240);
        Shown.Should().Equal("cat 2.mp4", "dog.mp4", "fox 4.mp4");

        await _session.ChooseAsync(_session.Choices with { Sort = GallerySort.NameZToA });
        await _session.ChooseAsync(_session.Choices with { Sort = GallerySort.NameZToA });

        Shown.Should().Equal("fox 4.mp4", "dog.mp4", "cat 2.mp4");
        _settings.SavedGalleryViews.Should().Equal(Default with { Sort = GallerySort.NameZToA, Kinds = GalleryKinds.Videos, TileSize = 240 });
        _settings.SavedLayouts.Should().BeEmpty();
    }

    [Fact]
    public async Task ChoicesMadeBeforeTheSettingsWereRead_Count()
    {
        TenFiles();
        _settings.LoadGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var start = _session.StartAsync();

        var choose = _session.ChooseAsync(Default with { Group = GalleryGrouping.Year });
        _settings.Settings = _settings.Settings with { GalleryView = Default with { Group = GalleryGrouping.Day, TileSize = 300 } };
        _settings.LoadGate.SetResult();
        await Task.WhenAll(start, choose);

        var expected = Default with { Group = GalleryGrouping.Year, TileSize = 300 };
        _session.Choices.Should().Be(expected);
        _session.View!.Choices.Group.Should().Be(GalleryGrouping.Year);
        _settings.Settings.GalleryView.Should().Be(expected, "the other choices are the user's too");
    }

    private static readonly GalleryViewSetting SavedView = Default with { Date = GalleryDateRange.ThisYear, Group = GalleryGrouping.Folder, Kinds = GalleryKinds.Pictures, TileSize = 300 };

    /// <summary>The files are known, and the settings cannot be read when the window opens: as an error, or as the real store says it.</summary>
    private async Task StartWithoutTheSettingsAsync(bool throws)
    {
        TenFiles();
        _settings.Settings = _settings.Settings with { GalleryView = SavedView };
        await _list.RefreshAsync();
        (_settings.LoadError, _settings.IsUnread) = (throws ? new IOException("The file is in use.") : null, !throws);
        await StartedAsync();
        _session.Choices.Should().Be(Default);
        Shown.Should().HaveCount(10);
    }

    // Review round 1 of #76: one failed read at the start, and the next change wrote the first start's choices over all the others.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SettingsThatCouldNotBeReadAtTheStart_KeepTheOtherChoices(bool throws)
    {
        await StartWithoutTheSettingsAsync(throws);
        (_settings.LoadError, _settings.IsUnread) = (null, false);

        await _session.ChooseAsync(_session.Choices with { Sort = GallerySort.NameAToZ });

        var expected = SavedView with { Sort = GallerySort.NameAToZ };
        _settings.SavedGalleryViews.Should().Equal(expected);
        _session.Choices.Should().Be(expected);
        Shown.Should().Equal(["fox 1.png", "fox 2.png", "cat 1.png", "Fox 3.png", "cat 3.png"], "the view follows the saved choices");
        _session.View!.Groups.Should().HaveCount(3);
        _session.ChoicesProblem.Should().BeNull();

        // From here on what is chosen counts, also back to the first start's.
        await _session.ChooseAsync(Default);
        (_session.Choices, _settings.Settings.GalleryView).Should().Be((Default, Default));
    }

    [Theory]
    [InlineData(true, "The file is in use.")]
    [InlineData(false, "Studio's settings could not be read.")]
    public async Task AsLongAsTheSettingsCannotBeRead_NothingIsWrittenOverThem_AndItIsSaid(bool throws, string problem)
    {
        await StartWithoutTheSettingsAsync(throws);

        await _session.ChooseAsync(Default with { Sort = GallerySort.OldestFirst });
        _session.SetTileSize(240);
        await _session.SaveChoicesAsync();

        _session.ChoicesProblem.Should().Be(problem);
        _settings.SavedGalleryViews.Should().BeEmpty();
        _settings.Settings.GalleryView.Should().Be(SavedView);
        Shown.First().Should().Be("dog.png", "the choice counts in this window");

        (_settings.LoadError, _settings.IsUnread) = (null, false);
        await _session.SaveChoicesAsync();
        _settings.Settings.GalleryView.Should().Be(SavedView with { Sort = GallerySort.OldestFirst, TileSize = 240 });
        _session.ChoicesProblem.Should().BeNull();
        Shown.Should().Equal(["fox 1.png", "fox 2.png", "cat 1.png", "Fox 3.png", "cat 3.png"], "the view follows a save that no other choice came with");
    }

    [Fact]
    public async Task AnOlderSaveThatEndsLater_SaysNothingAboutTheNewerOne()
    {
        TenFiles();
        await StartedAsync();
        var gate = _settings.SaveGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var older = _session.ChooseAsync(Default with { Sort = GallerySort.NameAToZ });
        _settings.SaveError = new IOException("The disk is full.");
        await _session.ChooseAsync(Default with { Sort = GallerySort.NameZToA });
        _session.ChoicesProblem.Should().Be("The disk is full.");

        gate.SetResult();
        await older;

        _session.ChoicesProblem.Should().Be("The disk is full.", "what is on the screen is not in the file");
    }

    // Review round 1 of #76, over the real reading of the folders.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AGalleryFolderInsideAnother_KeepsItsOwnFiles_WithoutSubFolders(bool isInnerFirst)
    {
        TenFiles();
        string[] folders = [_fixture.Root, Path.Combine(_fixture.Root, "portraits")];
        if (isInnerFirst) Array.Reverse(folders);
        _settings.Settings = GalleryFixture.SettingsWith(folders);
        await StartedAsync();

        await _session.ChooseAsync(Default with { IncludeSubFolders = false, Group = GalleryGrouping.Folder, Sort = GallerySort.NameAToZ });

        Shown.Should().Equal("fox 1.png", "fox 2.png", "fox 4.mp4", "cat 1.png", "cat 2.mp4", "Fox 3.png");
        _session.View!.Groups.Values.Select(g => g.Heading).Should().BeEquivalentTo("gallery · 3", "portraits · 3");
        _session.View.Filtered.Should().Be(new GalleryFiltered(4, 0, 0, 0, 0, 0));
    }

    [Fact]
    public async Task ChoicesThatCannotBeSaved_AreUsedAllTheSame_AndItIsSaid()
    {
        TenFiles();
        await StartedAsync();
        var changes = 0;
        _session.Changed += () => Interlocked.Increment(ref changes);

        _settings.SaveError = new IOException("The disk is full.");
        await _session.ChooseAsync(Default with { Kinds = GalleryKinds.Videos });
        _session.ChoicesProblem.Should().Be("The disk is full.");
        Shown.Should().HaveCount(3);
        changes.Should().Be(2, "the list, and the sentence");

        _settings.SaveError = null;
        await _session.ChooseAsync(Default);
        _session.ChoicesProblem.Should().BeNull();
        _session.LayoutProblem.Should().BeNull();
    }

    [Fact]
    public async Task TheSlider_ChangesTheSizeAtOnce_AndSavesWhenItIsLetGo()
    {
        TenFiles();
        await StartedAsync();
        var (view, arrangements, changes) = (_session.View, _session.Arrangements, 0);
        _session.Changed += () => Interlocked.Increment(ref changes);

        foreach (var size in new[] { 200, 220, 220, 240 }) _session.SetTileSize(size);
        (_session.Choices.TileSize, changes).Should().Be((240, 3));
        _settings.SavedGalleryViews.Should().BeEmpty();
        await _session.SaveChoicesAsync();

        _settings.SavedGalleryViews.Should().Equal(Default with { TileSize = 240 });
        _session.View.Should().BeSameAs(view, "the same files in the same order");
        _session.Arrangements.Should().Be(arrangements);
    }

    // Every number the page shows comes from the view: all files are what SFW mode hides, what the filters hide and what is shown.
    [Theory]
    [InlineData(ContentMode.Nsfw)]
    [InlineData(ContentMode.Sfw)]
    public async Task TheNumbersAddUp_WhateverIsChosen(ContentMode mode)
    {
        TenFiles();
        _mode.Mode = mode;
        await StartedAsync();
        var nsfw = _session.View!.Items.Where(i => i.Verdict.IsNsfw).ToHashSet();
        nsfw.Should().HaveCount(3);
        await _session.FavoriteAsync([Item("fox 1.png"), Item("cat 1.png"), Item("dog.mp4"), nsfw.First()], true);
        var starred = _session.View.Items.Where(i => i.Favorite).ToHashSet();

        foreach (var date in Enum.GetValues<GalleryDateRange>())
        foreach (var kinds in Enum.GetValues<GalleryKinds>())
        foreach (var subFolders in new[] { true, false })
        foreach (var favorites in new[] { true, false })
        foreach (var search in new[] { "", "fox", "png", "zebra" })
        {
            await _session.ChooseAsync(Default with { Date = date, Kinds = kinds, IncludeSubFolders = subFolders, FavoritesOnly = favorites, Group = GalleryGrouping.Month });
            await _session.SearchAsync(search);

            var view = _session.View!;
            (view.HiddenBySfw + view.Filtered.Total + view.Shown.Count).Should().Be(10);
            view.HiddenBySfw.Should().Be(mode == ContentMode.Sfw ? 3 : 0, "SFW mode's number is of all files, whatever the filters hide");
            (view.Pictures + view.Videos).Should().Be(view.Shown.Count);
            view.Groups.Values.Sum(g => g.Count).Should().Be(view.Shown.Count);
            view.Favorites.Should().Be(view.Shown.Count(starred.Contains));
            if (favorites) view.Favorites.Should().Be(view.Shown.Count);
            if (mode == ContentMode.Sfw) view.Shown.Should().NotContain(i => nsfw.Contains(i));
        }
    }

    // The old number told nobody that some of the hidden ones are NSFW, and this one must not either.
    [Fact]
    public async Task InSfwMode_AFilterCountsNothingThatSfwModeHides()
    {
        TenFiles();
        _mode.Mode = ContentMode.Sfw;
        await StartedAsync();

        await _session.ChooseAsync(Default with { Kinds = GalleryKinds.Videos });
        _session.View!.Filtered.Should().Be(new GalleryFiltered(0, 5, 0, 0, 0, 0), "seven pictures, of which two are NSFW");
        await _session.ChooseAsync(Default with { Date = GalleryDateRange.ThisYear });
        _session.View!.Filtered.Should().Be(new GalleryFiltered(0, 0, 3, 0, 0, 0), "four, of which one is NSFW");
        await _session.ChooseAsync(Default);
        await _session.SearchAsync("dog");
        _session.View!.Filtered.Should().Be(new GalleryFiltered(0, 0, 0, 0, 0, 6));
        Shown.Should().Equal("dog.png");
    }

    [Fact]
    public async Task AGroup_HasItsHeadingAtItsFirstItem()
    {
        TenFiles();
        await StartedAsync();

        await _session.ChooseAsync(Default with { Group = GalleryGrouping.Folder, Sort = GallerySort.NameAToZ });

        var view = _session.View!;
        view.Shown.Where(view.Groups.ContainsKey).Select(i => (i.Title, view.Groups[i].Heading)).Should().Equal(
            ("fox 1.png", "gallery · 3"), ("dog.mp4", @"gallery\clips · 2"), ("cat 1.png", @"gallery\portraits · 3"), ("cat 3.png", @"gallery\portraits\old · 2"));
    }

    // The name without its extension, as the old app: "png" is no search for every picture.
    [Fact]
    public async Task TheSearch_ReadsNothing_AndIsNotSaved()
    {
        TenFiles();
        await StartedAsync();
        var (reads, loads) = (_marks.Reads, _settings.LoadCalls);

        await _session.SearchAsync("png");
        Shown.Should().Equal("png.png");
        await _session.SearchAsync("FOX");
        Shown.Should().Equal("fox 2.png", "fox 1.png", "Fox 3.png", "fox 4.mp4");
        _session.View!.Search.Should().Be("FOX");
        await _session.SearchAsync("");
        Shown.Should().HaveCount(10);

        (_marks.Reads, _settings.LoadCalls, _settings.SavedGalleryViews.Count).Should().Be((reads, loads, 0));
    }

    [Fact]
    public async Task ASearchFromBeforeTheStart_NarrowsTheFirstView()
    {
        TenFiles();
        await _session.SearchAsync("cat");
        _session.View.Should().BeNull();

        await _session.StartAsync();

        Shown.Should().Equal("cat 2.mp4", "cat 1.png", "cat 3.png");
    }

    [Fact]
    public async Task AMark_IsCountedBySfwMode_NotByTheFilters()
    {
        TenFiles();
        _mode.Mode = ContentMode.Sfw;
        await StartedAsync();
        await _session.ChooseAsync(Default with { Date = GalleryDateRange.Last10Days });
        Shown.Should().Equal("fox 2.png", "Fox 3.png");

        await _session.MarkAsync([Item("fox 2.png"), Item("cat 1.png")], true);

        var view = _session.View!;
        Shown.Should().Equal("Fox 3.png");
        (view.HiddenBySfw, view.Filtered.Total).Should().Be((5, 4));
    }

    // ---------- deleting (#79) ----------

    [Fact]
    public async Task ADeletion_TakesTheFilesOutOfTheView_AndAnswersWithWhatStayed()
    {
        TenFiles();
        await StartedAsync();
        var asked = new[] { Item("fox 1.png"), Item("dog.mp4"), Item("cat 1.png") };
        _bin.Refused.Add("dog.mp4");
        var progress = new List<FileProgress>();

        var left = await _session.DeleteAsync(asked, new Sync<FileProgress>(progress.Add));

        left.Should().Equal(asked[1]);
        _session.View!.Items.Should().HaveCount(8).And.Contain(asked[1]);
        Shown.Should().NotContain(["fox 1.png", "cat 1.png"]);
        progress.Should().Equal(new FileProgress(1, 3), new FileProgress(2, 3), new FileProgress(3, 3));
        asked.Select(_session.IsInRecycleBin).Should().Equal(true, false, true);
        await _session.RefreshAsync();
        Item("dog.mp4").Should().BeSameAs(asked[1]);
    }

    private sealed class Sync<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    // Selected in NSFW mode, and confirmed after the switch; and the same with a filter.
    [Fact]
    public async Task WhatSfwModeOrAFilterHidesMeanwhile_IsNeverDeleted()
    {
        TenFiles();
        await StartedAsync();
        var (fox, cat, clip) = (Item("fox 1.png"), Item("cat 1.png"), Item("fox 4.mp4"));
        IReadOnlyList<GalleryItem> asked = [fox, cat, clip];
        _session.OnlyShown(asked).Should().BeSameAs(asked);

        _mode.Mode = ContentMode.Sfw;
        _session.OnlyShown(asked).Should().Equal(cat, clip);
        await _session.ChooseAsync(Default with { Kinds = GalleryKinds.Pictures });
        _session.OnlyShown(asked).Should().Equal(cat);
        var progress = new List<FileProgress>();
        (await _session.DeleteAsync(asked, new Sync<FileProgress>(progress.Add))).Should().BeEmpty();

        _bin.Asked.Should().Equal(cat.Key);
        progress.Should().Equal(new FileProgress(1, 1));
        (File.Exists(fox.Key), File.Exists(clip.Key)).Should().Be((true, true));
        (await _session.DeleteAsync([fox])).Should().BeEmpty();
        _bin.Asked.Should().HaveCount(1);
    }

    // The library cannot be asked: SFW mode shows nothing, so nothing can be meant.
    [Fact]
    public async Task InSfwMode_WithoutTheLibrary_NothingIsDeleted()
    {
        TenFiles();
        await StartedAsync();
        var fox = Item("fox 1.png");
        _mode.Mode = ContentMode.Sfw;
        _database.Status = DatabaseStatus.Unavailable;
        _database.RaiseChanged();
        await Wait.Until(() => _session.View!.Shown.Count == 0, "the library to be gone");

        await _session.DeleteAsync([fox]);

        _bin.Asked.Should().BeEmpty();
    }

    // Review round 2: a file with a star leaves the list early and without a word. When it is the last one, that word must still come from
    // the deletion, not from the look after it.
    [Fact]
    public async Task AStarredFile_HasLeftTheView_WhenTheDeletionReports()
    {
        var a = _fixture.Picture("a.png", minutes: 1);
        _fixture.Picture("b.png");
        GalleryFavorites.Set(_fixture.Root, ["a.png"], favorite: true);
        using var looks = new SemaphoreSlim(1);
        var begun = 0;
        var list = new GalleryList(_settings, new GalleryFolderChanges(), _bin, _marks, paths =>
        {
            Interlocked.Increment(ref begun);
            looks.Wait(PatientWaits.Hold);
            return GalleryFiles.Read(paths);
        });
        using var session = NewSession(list);
        await session.StartAsync();
        await Wait.Until(() => session.View!.Knowledge.IsKnown, "what the library knows");
        var item = ItemOf(session, "a.png");
        item.Favorite.Should().BeTrue();

        // A look is under way, and stays so: the one the deletion asks for waits behind it, and not even its beginning is heard of.
        _ = list.RefreshAsync();
        await Wait.Until(() => Volatile.Read(ref begun) == 2, "the look that is held");

        (await session.DeleteAsync([item])).Should().BeEmpty();

        list.IsReading.Should().BeTrue();
        session.View!.Shown.Select(i => i.Title).Should().Equal("b.png");
        (session.IsListed(item), File.Exists(a)).Should().Be((false, false));
        looks.Release(10);
    }

    // Whoever hears that the file has left asks why at once, before the call that moved it returns.
    [Fact]
    public async Task ThatAFileIsInTheBin_IsKnownByTheTimeItLeaves()
    {
        TenFiles();
        await StartedAsync();
        var fox = Item("fox 1.png");
        var said = new List<bool>();
        _session.Changed += () => { if (!_session.IsListed(fox)) said.Add(_session.IsInRecycleBin(fox)); };

        await _session.DeleteAsync([fox]);

        said.Should().NotBeEmpty().And.OnlyContain(s => s);

        // A new file of that name is another picture, and nobody put it into the bin.
        _fixture.Picture("fox 1.png");
        await _session.RefreshAsync();
        Item("fox 1.png").Should().NotBeSameAs(fox);
        _session.IsInRecycleBin(Item("fox 1.png")).Should().BeFalse();
        File.Delete(Item("cat 1.png").Key);
        var cat = Item("cat 1.png");
        await _session.RefreshAsync();
        _session.IsInRecycleBin(cat).Should().BeFalse("somebody else deleted it");
    }

    // The same of a star: its write would bring it back.
    [Fact]
    public async Task ADeletion_WaitsForTheStarsThatWereAskedForBefore()
    {
        TenFiles();
        var list = new HeldList(_list) { Hold = new TaskCompletionSource() };
        using var session = NewSession(list);
        await session.StartAsync();
        var fox = ItemOf(session, "fox 1.png");
        var star = session.FavoriteAsync([fox], true);

        var delete = session.DeleteAsync([fox]);
        await Task.Delay(50);
        _bin.Asked.Should().BeEmpty();
        list.Hold.SetResult();
        await delete;

        (await star).Should().BeNull();
        (_bin.Taken.Count, list.Current.Favorites.Count).Should().Be((1, 0));
        GalleryFavorites.Load(_fixture.Root).Names.Should().BeEmpty();
    }

    // Review round 1: a stop had no effect as long as an earlier mark was being saved.
    [Fact]
    public async Task ADeletionThatIsStoppedWhileItWaitsForAnEarlierMark_TriesNothing()
    {
        TenFiles();
        await StartedAsync();
        var fox = Item("fox 1.png");
        var gate = new TaskCompletionSource();
        _marks.SaveGate = gate.Task;
        var mark = _session.MarkAsync([fox], false);
        using var stop = new CancellationTokenSource();

        var delete = _session.DeleteAsync([fox], null, stop.Token);
        stop.Cancel();

        (await delete.WaitAsync(PatientWaits.Guard)).Should().BeEmpty();
        gate.SetResult();
        (await mark).Should().BeNull();
        (_bin.Asked.Count, _session.IsInRecycleBin(fox)).Should().Be((0, false));
        Shown.Should().Contain("fox 1.png");
    }

    // A mark that is still being saved would come after the one the deletion takes back, and count for the next file of that name.
    [Fact]
    public async Task ADeletion_WaitsForTheMarksThatWereAskedForBefore()
    {
        TenFiles();
        await StartedAsync();
        var fox = Item("fox 1.png");
        var gate = new TaskCompletionSource();
        _marks.SaveGate = gate.Task;
        var mark = _session.MarkAsync([fox], false);

        var delete = _session.DeleteAsync([fox]);
        await Task.Delay(50);
        _bin.Asked.Should().BeEmpty();
        gate.SetResult();
        await delete;

        await mark;
        await Wait.Until(() => _marks.Saved.Count == 2, "both saves");
        _marks.Saved.Select(s => s.IsNsfw).Should().Equal(false, null);
    }

    // ---------- the favorites (#77) ----------

    /// <summary>The real list; its saves can be held, or fail.</summary>
    private sealed class HeldList(IGalleryList inner) : IGalleryList
    {
        public TaskCompletionSource? Hold { get; set; }

        public Exception? Error { get; set; }

        public List<string> Asked { get; } = [];

        public GalleryListState Current => inner.Current;

        public bool IsReading => inner.IsReading;

        public event Action? Changed
        {
            add => inner.Changed += value;
            remove => inner.Changed -= value;
        }

        public Task<GalleryListState> RefreshAsync(CancellationToken ct = default) => inner.RefreshAsync(ct);

        public async Task SetFavoritesAsync(IReadOnlyCollection<string> paths, bool favorite, CancellationToken ct = default)
        {
            Asked.Add($"{(favorite ? "★" : "☆")} {string.Join(", ", paths.Select(Path.GetFileName))}");
            if (Hold is { } hold) await hold.Task;
            if (Error is { } error) throw error;

            await inner.SetFavoritesAsync(paths, favorite, ct);
        }

        public Task<IReadOnlyList<string>> DeleteAsync(IReadOnlyList<string> paths, IProgress<int>? done = null, Action<string, bool>? toBin = null, CancellationToken ct = default) =>
            inner.DeleteAsync(paths, done, toBin, ct);
    }

    private static GalleryItem ItemOf(GallerySession session, string title) => session.View!.Items.Single(i => i.Title == title);

    [Fact]
    public async Task AStar_ShowsWhenItIsSaved_NotBefore()
    {
        TenFiles();
        var list = new HeldList(_list);
        using var session = NewSession(list);
        await session.StartAsync();
        var fox = ItemOf(session, "fox 1.png");
        list.Hold = new TaskCompletionSource();
        var drawn = new List<bool>();

        var save = session.FavoriteAsync([fox], true);
        await Wait.Until(() => list.Asked.Count == 1, "the save");
        session.Changed += () => drawn.Add(fox.Favorite);
        (save.IsCompleted, fox.Favorite, session.View!.Favorites).Should().Be((false, false, 0));

        list.Hold.SetResult();
        (await save).Should().BeNull();

        (fox.Favorite, session.View!.Favorites).Should().Be((true, 1));
        drawn.Should().Equal(true);
        session.View.State.Favorites.Should().BeEquivalentTo(fox.Key);
    }

    [Fact]
    public async Task Saves_RunInTheOrderAsked_AndTheLastOneCounts()
    {
        TenFiles();
        var list = new HeldList(_list) { Hold = new TaskCompletionSource() };
        using var session = NewSession(list);
        await session.StartAsync();
        var fox = ItemOf(session, "fox 1.png");

        var saves = new[] { session.FavoriteAsync([fox], true), session.FavoriteAsync([ItemOf(session, "dog.png")], true), session.FavoriteAsync([fox], false) };
        await Wait.Until(() => list.Asked.Count == 1, "the first save");
        await Task.Delay(30);
        list.Asked.Should().HaveCount(1, "one after the other");
        list.Hold.SetResult();
        await Task.WhenAll(saves);

        list.Asked.Should().Equal("★ fox 1.png", "★ dog.png", "☆ fox 1.png");
        session.View!.Items.Where(i => i.Favorite).Select(i => i.Title).Should().Equal("dog.png");
    }

    [Fact]
    public async Task FavoritesOnly_HidesTheRest_AndCountsThem()
    {
        TenFiles();
        await StartedAsync();
        await _session.FavoriteAsync([Item("fox 1.png"), Item("cat 1.png"), Item("dog.mp4")], true);

        await _session.ChooseAsync(Default with { FavoritesOnly = true, Sort = GallerySort.NameAToZ });

        Shown.Should().Equal("cat 1.png", "dog.mp4", "fox 1.png");
        (_session.View!.Filtered, _session.View.Favorites).Should().Be((new GalleryFiltered(0, 0, 0, 7, 0, 0), 3));
        _settings.SavedGalleryViews.Last().FavoritesOnly.Should().BeTrue();

        await _session.FavoriteAsync([Item("dog.mp4")], false);
        Shown.Should().Equal("cat 1.png", "fox 1.png");
        (_session.View!.Filtered.NotFavorites, _session.View.Favorites).Should().Be((8, 2));

        await _session.FavoriteAsync([Item("dog.png")], true);
        Shown.Should().Equal("cat 1.png", "dog.png", "fox 1.png");
    }

    // A favorite that SFW mode hides is counted by SFW mode alone, as with every filter.
    [Fact]
    public async Task InSfwMode_AFavoriteThatIsNsfw_IsNeitherShownNorNamedByTheFilter()
    {
        TenFiles();
        await StartedAsync();
        await _session.FavoriteAsync([.. _session.View!.Items], true);
        await _session.MarkAsync([Item("fox 1.png")], true);
        await _session.ChooseAsync(Default with { FavoritesOnly = true });
        _mode.Mode = ContentMode.Sfw;

        var view = _session.View!;
        Shown.Should().NotContain("fox 1.png");
        (view.HiddenBySfw + view.Shown.Count, view.Filtered.Total, view.Favorites).Should().Be((10, 0, view.Shown.Count));
    }

    [Fact]
    public async Task AStar_ArrangesNothing_UnlessOnlyFavoritesAreShown()
    {
        TenFiles();
        await StartedAsync();
        await _session.ChooseAsync(Default with { Group = GalleryGrouping.Day });
        var (view, arrangements) = (_session.View!, _session.Arrangements);

        await _session.FavoriteAsync([Item("fox 1.png"), Item("dog.png")], true);

        _session.Arrangements.Should().Be(arrangements);
        _session.View!.Should().NotBeSameAs(view);
        _session.View.Favorites.Should().Be(2);
        (ReferenceEquals(_session.View.Shown, view.Shown), ReferenceEquals(_session.View.Groups, view.Groups)).Should().Be((true, true));

        await _session.ChooseAsync(Default with { FavoritesOnly = true });
        _session.Arrangements.Should().Be(arrangements + 1);
        await _session.FavoriteAsync([Item("fox 1.png")], false);
        _session.Arrangements.Should().Be(arrangements + 2);
    }

    [Fact]
    public async Task AStarThatCannotBeSaved_SaysWhy_AndShowsNone_UntilTheNextCall()
    {
        TenFiles();
        await StartedAsync();
        var fox = Item("fox 1.png");
        var file = Path.Combine(_fixture.Root, GalleryFavorites.FileName);
        File.WriteAllText(file, "[]");

        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var said = await _session.FavoriteAsync([fox], true);
            said.Should().StartWith("The favorites could not be saved: ").And.Contain("being used by another process");
            (_session.FavoriteProblem, fox.Favorite, _session.View!.Favorites).Should().Be((said, false, 0));
        }

        File.ReadAllText(file).Should().Be("[]");
        var save = _session.FavoriteAsync([fox], true);
        _session.FavoriteProblem.Should().BeNull();
        (await save).Should().BeNull();
        fox.Favorite.Should().BeTrue();
    }

    // Review round 1: the sentence named a picture that SFW mode hides, or its folder.
    [Fact]
    public async Task WhyAStarFailed_NamesNoFileThatSfwModeHides()
    {
        TenFiles();
        await StartedAsync();
        File.Delete(Item("fox 1.png").Key); // rated explicit
        const string full = "The favorites could not be saved: fox 1.png is no longer there, so it was not made a favorite.";

        (await _session.FavoriteAsync([Item("fox 2.png"), Item("fox 1.png")], true)).Should().Be(full);
        _session.FavoriteProblem.Should().Be(full);

        _mode.Mode = ContentMode.Sfw;
        _session.FavoriteProblem.Should().Be("Some favorites could not be saved.");

        // The file has left the list by then: what was said of it last still counts.
        await _session.RefreshAsync();
        _session.View!.Items.Should().NotContain(i => i.Title == "fox 1.png");
        _session.FavoriteProblem.Should().Be("Some favorites could not be saved.");

        _mode.Mode = ContentMode.Nsfw;
        _session.FavoriteProblem.Should().Be(full);
    }

    [Fact]
    public async Task WhyAStarFailed_IsSaidInFull_WhileSfwModeHidesNoneOfItsFiles_AndFollowsAMark()
    {
        TenFiles();
        _mode.Mode = ContentMode.Sfw;
        await StartedAsync();
        var cat = Item("cat 1.png");
        File.WriteAllText(Path.Combine(_fixture.Root, "portraits", GalleryFavorites.FileName), "[]");
        using var held = new FileStream(
            Path.Combine(_fixture.Root, "portraits", GalleryFavorites.FileName), FileMode.Open, FileAccess.Read, FileShare.None);

        (await _session.FavoriteAsync([cat], true)).Should().Contain("being used by another process");
        _session.FavoriteProblem.Should().Contain("portraits");

        await _session.MarkAsync([cat], true);
        _session.FavoriteProblem.Should().Be("Some favorites could not be saved.");
        await _session.MarkAsync([cat], false);
        _session.FavoriteProblem.Should().Contain("portraits");

        // While nobody can tell what is NSFW, SFW mode hides them all.
        _database.SetStatus(DatabaseStatus.Unavailable);
        await Wait.Until(() => !_session.View!.Knowledge.IsKnown, "the library that went");
        _session.FavoriteProblem.Should().Be("Some favorites could not be saved.");
    }

    // Review round 2: nobody could say what it was while it was listed, and "not checked" counts as safe.
    [Fact]
    public async Task WhyAStarFailed_NamesNoFileThatLeftBeforeTheLibraryWasKnown()
    {
        TenFiles();
        _database.Status = DatabaseStatus.Opening;
        await _session.StartAsync();
        var fox = Item("fox 1.png");
        File.Delete(fox.Key);
        (await _session.FavoriteAsync([fox], true)).Should().Contain("fox 1.png");
        await _session.RefreshAsync();

        _database.SetStatus(DatabaseStatus.Ready);
        await Wait.Until(() => _session.View!.Knowledge.IsKnown, "what the library knows");

        (_session.IsListed(fox), fox.WhyNotKnown).Should().Be((false, "Studio's library is still opening."));
        _session.FavoriteProblem.Should().Contain("fox 1.png");
        _mode.Mode = ContentMode.Sfw;
        _session.FavoriteProblem.Should().Be("Some favorites could not be saved.");
    }

    // Review round 2: the page's first render waited for a whole arrangement.
    [Fact]
    public async Task ARefresh_DoesNotWaitForAnArrangement()
    {
        TenFiles();
        await StartedAsync();
        using var hold = new ManualResetEventSlim();
        _clock.Hold = hold;
        var search = _session.SearchAsync("fox");
        await Task.Delay(100); // it holds the lock by then

        var refresh = Task.Run(() => { _ = _session.RefreshAsync(); });

        (await Task.WhenAny(refresh, Task.Delay(PatientWaits.Guard))).Should().BeSameAs(refresh);
        hold.Set();
        await search;
    }

    // Review round 3: it asks the library again too, and that took the lock.
    [Fact]
    public async Task ARefreshOfAnUnreadableLibrary_DoesNotWaitForAnArrangement()
    {
        TenFiles();
        _session.RetryWait = (_, _) => Task.CompletedTask;
        _marks.ReadError = new IOException("The disk is asleep.");
        await _session.StartAsync();
        await Wait.Until(() => _session.View!.Knowledge.Status == GalleryKnowledgeStatus.Unreadable, "the last try");
        await Task.Delay(100);
        _marks.ReadError = null;
        using var hold = new ManualResetEventSlim();
        _clock.Hold = hold;
        var search = _session.SearchAsync("fox");
        await Task.Delay(100); // it holds the lock by then

        var refresh = Task.Run(() => { _ = _session.RefreshAsync(); });
        var first = await Task.WhenAny(refresh, Task.Delay(PatientWaits.Guard));
        hold.Set();
        await search;

        first.Should().BeSameAs(refresh);
        await Wait.Until(() => _session.View!.Knowledge.IsKnown, "the library that was asked again");
    }

    [Fact]
    public async Task ASaveThatFails_AfterTheSwitchToSfwMode_NamesNothing()
    {
        TenFiles();
        var list = new HeldList(_list) { Hold = new TaskCompletionSource(), Error = new GalleryFileException(@"The favorites could not be saved: fox 1.png …") };
        using var session = NewSession(list);
        await session.StartAsync();
        await Wait.Until(() => session.View!.Knowledge.IsKnown, "what the library knows");

        var save = session.FavoriteAsync([ItemOf(session, "fox 1.png")], true);
        _mode.Mode = ContentMode.Sfw;
        list.Hold.SetResult();

        (await save).Should().Be("Some favorites could not be saved.");
        session.FavoriteProblem.Should().Be("Some favorites could not be saved.");
    }

    // Review round 1: of the shown files, also when no arrangement counts them.
    [Fact]
    public async Task AStarInSfwMode_CountsNoHiddenFavorite()
    {
        TenFiles();
        _mode.Mode = ContentMode.Sfw;
        await StartedAsync();
        var arrangements = _session.Arrangements;

        await _session.FavoriteAsync(_session.View!.Items, true);

        _session.Arrangements.Should().Be(arrangements);
        (_session.View!.Favorites, _session.View.Shown.Count).Should().Be((7, 7));
    }

    // Review round 1: only the list knew that nothing but a star was new.
    [Fact]
    public async Task AStarOfAnotherProgram_ArrangesNothing()
    {
        TenFiles();
        await StartedAsync();
        var (shown, arrangements) = (_session.View!.Shown, _session.Arrangements);

        File.WriteAllText(Path.Combine(_fixture.Root, GalleryFavorites.FileName), """["fox 1.png"]""");
        await _session.RefreshAsync();

        (Item("fox 1.png").Favorite, _session.View!.Favorites).Should().Be((true, 1));
        _session.Arrangements.Should().Be(arrangements);
        _session.View.Shown.Should().BeSameAs(shown);
    }

    [Fact]
    public async Task AnotherWindow_ShowsTheSameStars()
    {
        TenFiles();
        await StartedAsync();
        using var other = NewSession(_list);
        await other.StartAsync();
        await Wait.Until(() => other.View!.Knowledge.IsKnown, "what the library knows");
        await other.ChooseAsync(Default with { FavoritesOnly = true });
        var changes = 0;
        other.Changed += () => changes++;

        await _session.FavoriteAsync([Item("dog.png")], true);

        other.View!.Shown.Select(i => (i.Title, i.Favorite)).Should().Equal(("dog.png", true));
        changes.Should().Be(1);
    }

    // The old app may have written the list: the star comes with the look, and so it does for a file that comes later.
    [Fact]
    public async Task ALook_BringsTheStarsOfTheDisk_AlsoForANewFile()
    {
        TenFiles();
        File.WriteAllText(Path.Combine(_fixture.Root, GalleryFavorites.FileName), """["fox 1.png","new.png"]""");
        await StartedAsync();
        _session.View!.Items.Where(i => i.Favorite).Select(i => i.Title).Should().Equal("fox 1.png");

        _fixture.Picture("new.png");
        await _session.RefreshAsync();

        _session.View!.Items.Where(i => i.Favorite).Select(i => i.Title).Should().BeEquivalentTo("fox 1.png", "new.png");
        _session.View.Favorites.Should().Be(2);
    }

    // ---------- when it is worked out ----------

    /// <summary>A clock whose reader waits: the arranging asks for the time, so it can be held in the middle.</summary>
    private sealed class HeldClock : TimeProvider
    {
        public ManualResetEventSlim? Hold { get; set; }

        public override DateTimeOffset GetUtcNow()
        {
            Hold?.Wait(PatientWaits.Hold);
            return LocalNoon.ToUniversalTime();
        }
    }

    [Fact]
    public async Task AChange_IsWorkedOutOffTheCallersThread()
    {
        TenFiles();
        var clock = new HeldClock();
        using var session = new GallerySession(
            _list, _settings, new DatasetMediaKeys(), new DatasetPreviews(_fixture.Previews), _marks, _index, _stills, _database, _mode, clock);
        await session.StartAsync();
        await Wait.Until(() => session.View!.Knowledge.IsKnown, "what the library knows");
        var before = session.View;
        using var hold = new ManualResetEventSlim();
        clock.Hold = hold;

        var choose = session.ChooseAsync(Default with { Kinds = GalleryKinds.Videos });
        var search = session.SearchAsync("fox");

        (choose.IsCompleted, search.IsCompleted).Should().Be((false, false), "the window goes on meanwhile");
        session.Choices.Kinds.Should().Be(GalleryKinds.Videos, "the toolbar shows it at once");
        session.View.Should().BeSameAs(before);
        hold.Set();
        await Task.WhenAll(choose, search);
        session.View!.Shown.Select(i => i.Title).Should().Equal("fox 4.mp4");
    }

    [Fact]
    public async Task NothingNew_IsNotWorkedOutAgain()
    {
        TenFiles();
        await StartedAsync();
        await _session.ChooseAsync(Default with { Group = GalleryGrouping.Day });
        var (view, arrangements) = (_session.View, _session.Arrangements);

        await _session.RefreshAsync();
        await _session.SearchAsync("");
        await _session.ChooseAsync(_session.Choices with { TileSize = 300 });
        await _session.MarkAsync([Item("fox 1.png")], null);
        _ = _session.View;

        _session.Arrangements.Should().Be(arrangements);
        _session.View.Should().BeSameAs(view);

        // The same files in the same groups: the grid is given the lists it has.
        _marks.Rate(Path.Combine(_fixture.Root, "fox 2.png"), "general");
        _marks.RaiseChanged();
        await Wait.Until(() => !ReferenceEquals(_session.View, view), "the new rating");
        _session.View!.Shown.Should().BeSameAs(view!.Shown);
        _session.View.Groups.Should().BeSameAs(view.Groups);
        _session.View.PicturesNotChecked.Should().Be(view.PicturesNotChecked - 1);
    }

    [Fact]
    public async Task ANewDay_RegroupsAndMovesTheDateRange()
    {
        TenFiles();
        await StartedAsync();
        await _session.ChooseAsync(Default with { Group = GalleryGrouping.Day, Date = GalleryDateRange.Last10Days, Sort = GallerySort.OldestFirst });
        IEnumerable<string> Headings() => _session.View!.Shown.Where(_session.View.Groups.ContainsKey).Select(i => _session.View.Groups[i].Heading);
        Headings().Should().Equal("Yesterday · 1", "Today · 2");
        var changes = 0;
        _session.Changed += () => Interlocked.Increment(ref changes);

        _clock.Advance(TimeSpan.FromHours(11.9));
        changes.Should().Be(0);
        _clock.Advance(TimeSpan.FromHours(0.2));
        changes.Should().Be(1);
        Headings().Should().Equal("Dec 21 · 1", "Yesterday · 2");

        // And the day after, and so on: on 1 January the range starts at 22 December, on 2 January after it.
        for (var day = 0; day < 9; day++) _clock.Advance(TimeSpan.FromDays(1));
        Headings().Should().Equal("Dec 22, 2026 · 2");
        _session.View!.Filtered.Older.Should().Be(8);
        _clock.Advance(TimeSpan.FromDays(1));
        Shown.Should().BeEmpty();
        _clock.Timers.Should().Be(1);

        _session.Dispose();
        _clock.Timers.Should().Be(0);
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

        public Task SetFavoritesAsync(IReadOnlyCollection<string> paths, bool favorite, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> DeleteAsync(IReadOnlyList<string> paths, IProgress<int>? done = null, Action<string, bool>? toBin = null, CancellationToken ct = default) =>
            throw new NotSupportedException();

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

    // ---------- blurred, because nobody has checked it (#89) ----------

    private IEnumerable<string> Blurred => _session.View!.Items.Where(i => i.IsBlurred).Select(i => i.Title);

    /// <summary>In SFW mode: two pictures and a video nobody has checked, one rated safe, one rated explicit, one marked safe.</summary>
    private async Task SfwWithUncheckedAsync()
    {
        FourFiles();
        _fixture.Picture("other.png", minutes: 0);
        _marks.Mark(_fixture.Picture("marked.png", minutes: 5), false);
        _mode.Mode = ContentMode.Sfw;
        await StartedAsync();
    }

    [Theory]
    [InlineData(ContentMode.Sfw, 3)]
    [InlineData(ContentMode.Nsfw, 0)]
    public async Task InSfwMode_WhatNobodyHasChecked_IsBlurred_AndNothingElse(ContentMode mode, int blurred)
    {
        await SfwWithUncheckedAsync();
        _mode.Mode = mode;

        _session.View!.Blurred.Should().Be(blurred);
        Blurred.Should().Equal(blurred == 0 ? [] : ["new.png", "clip.mp4", "other.png"]);
        (_session.View.PicturesNotChecked, _session.View.VideosNotChecked).Should().Be((2, 1));
        if (mode == ContentMode.Sfw) Shown.Should().Equal("marked.png", "sensitive.png", "new.png", "clip.mp4", "other.png");
    }

    // ---------- a rating of the first frame alone (#101) ----------

    /// <summary>One picture with this rating, one that says "dog" of it, and what is known of whether it is still.</summary>
    private async Task<GalleryItem> RatedAsync(string label, bool? isStill, ContentMode mode = ContentMode.Sfw)
    {
        var path = _fixture.Picture("a.png");
        _marks.RateWith(path, label, "dog");
        _marks.Rate(path, label, isStill);
        _mode.Mode = mode;
        await StartedAsync();
        return Item("a.png");
    }

    private async Task FoundAsync(GalleryItem item, bool isStill) =>
        await _marks.SetStillAsync([new StillFound(item.Key, item.File.Media.Length, item.File.Media.LastWriteUtc, isStill)]);

    [Theory]
    [InlineData("general", null)]
    [InlineData("general", false)]
    [InlineData("sensitive", null)]
    public async Task ASafeRating_OfAPictureNotKnownToBeStill_IsNone(string label, bool? isStill)
    {
        var item = await RatedAsync(label, isStill);

        item.Verdict.Should().Be(new GalleryVerdict(false, GalleryVerdictSource.NotChecked, null));
        (item.IsBlurred, item.Check, _session.View!.PicturesNotChecked, _session.View.Blurred).Should().Be((true, null, 1, 1));
        await _session.LoadTagsAsync(item);
        item.Tags.Should().BeEmpty("they are of its first frame");
        _marks.TagReads.Should().Be(0);
    }

    [Fact]
    public async Task ASafeRating_OfAStillPicture_CountsAsBefore()
    {
        var item = await RatedAsync("general", true);

        item.Verdict.Should().Be(new GalleryVerdict(false, GalleryVerdictSource.Tagger, "general"));
        (item.IsBlurred, _session.View!.PicturesNotChecked).Should().Be((false, 0));
        await _session.LoadTagsAsync(item);
        item.Tags!.Select(t => t.Name).Should().Equal("dog");
    }

    // One frame that is NSFW makes the file NSFW, whatever the others are, and from the first moment.
    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public async Task AnNsfwRating_CountsForEveryPicture(bool? isStill)
    {
        var item = await RatedAsync("explicit", isStill);

        (item.Verdict.IsNsfw, _session.View!.Shown.Count, _session.View.HiddenBySfw, _session.View.PicturesNotChecked).Should().Be((true, 0, 1, 0));
        await _session.LoadTagsAsync(item);
        item.Tags!.Select(t => t.Name).Should().Equal("dog");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheGrid_FollowsWhatTheLookFound(bool isStill)
    {
        var item = await RatedAsync("general", null);
        item.IsBlurred.Should().BeTrue();
        var reads = _marks.Reads;

        await FoundAsync(item, isStill);

        // The answer of the first read is there when the next one has begun: they run one after the other.
        await Wait.Until(() => _marks.Reads > reads, "the read");
        _marks.RaiseChanged();
        await Wait.Until(() => _marks.Reads > reads + 1, "the next read");
        (item.IsBlurred, _session.View!.PicturesNotChecked, _session.View.Blurred).Should().Be(isStill ? (false, 0, 0) : (true, 1, 1));
    }

    [Theory]
    [InlineData("general", null)]
    [InlineData("general", false)]
    [InlineData("general", true)]
    [InlineData("explicit", null)]
    [InlineData("explicit", false)]
    public async Task TheUsersMark_WinsWhateverIsKnownOfThePicture(string label, bool? isStill)
    {
        var item = await RatedAsync(label, isStill);

        await _session.MarkAsync([item], false);
        (item.Verdict, item.IsBlurred, _session.View!.Shown.Count).Should().Be((new GalleryVerdict(false, GalleryVerdictSource.Mark, null), false, 1));

        await _session.MarkAsync([item], true);
        (item.Verdict.IsNsfw, _session.View!.Shown.Count).Should().Be((true, 0));
    }

    // The pass over an imported library announces itself every 500 files: what counted before keeps its tags, and nothing is arranged anew.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThatAnNsfwPictureWasLookedAt_ChangesNothingAboutIt(bool isStill)
    {
        var item = await RatedAsync("explicit", null, ContentMode.Nsfw);
        await _session.LoadTagsAsync(item);
        var (tags, view, arrangements, reads) = (item.Tags, _session.View, _session.Arrangements, _marks.Reads);

        await FoundAsync(item, isStill);
        await Wait.Until(() => _marks.Reads > reads, "the read");
        _marks.RaiseChanged();
        await Wait.Until(() => _marks.Reads > reads + 1, "the next read, so the first one's answer was taken");

        (_marks.IsStill(item.Key), _session.Arrangements).Should().Be((isStill, arrangements));
        item.Tags.Should().BeSameAs(tags);
        _session.View.Should().BeSameAs(view);
        _marks.TagReads.Should().Be(1);
    }

    // SFW mode shows nothing then, and the viewer may still hold a picture: nobody can say that it is only not checked.
    [Fact]
    public async Task WhileTheLibraryCannotBeAsked_NothingIsBlurred_AndThenAtOnce()
    {
        FourFiles();
        _database.Status = DatabaseStatus.Opening;
        _mode.Mode = ContentMode.Sfw;
        await _session.StartAsync();
        (_session.View!.Shown.Count, _session.View.Blurred).Should().Be((0, 0));
        Blurred.Should().BeEmpty();

        _database.SetStatus(DatabaseStatus.Ready);
        await Wait.Until(() => _session.View!.Shown.Count == 3, "the library's answer");

        Blurred.Should().Equal("new.png", "clip.mp4");
    }

    [Fact]
    public async Task Unblur_ShowsThatOne_AndArrangesNothing_AndAsksNobody()
    {
        await SfwWithUncheckedAsync();
        var (arrangements, reads, settings, shown, heard) = (_session.Arrangements, _marks.Reads, _settings.Settings, _session.View!.Shown, 0);
        _session.Changed += () => heard++;

        _session.Unblur([Item("new.png")]);

        Blurred.Should().Equal("clip.mp4", "other.png");
        (_session.View!.Blurred, _session.View.PicturesNotChecked, heard).Should().Be((2, 2, 1));

        _session.Unblur([Item("new.png"), Item("sensitive.png")]);
        heard.Should().Be(1, "nothing is different");

        _session.Unblur(_session.View!.Shown);
        Blurred.Should().BeEmpty();
        (_session.View!.Blurred, _session.View.PicturesNotChecked, heard).Should().Be((0, 2, 2));

        _session.BlurAgain([Item("clip.mp4"), Item("sensitive.png")]);
        Blurred.Should().Equal("clip.mp4");
        _session.BlurAgain(_session.View!.Shown);
        Blurred.Should().Equal("new.png", "clip.mp4", "other.png");
        (_session.View!.Blurred, heard).Should().Be((3, 4));

        _session.View.Shown.Should().BeSameAs(shown);
        await Task.Delay(30);
        (_session.Arrangements, _marks.Reads).Should().Be((arrangements, reads));
        _settings.Settings.Should().BeSameAs(settings, "it is not saved");
    }

    [Fact]
    public async Task ANewUncheckedFile_IsBlurred_WhateverWasChosenBefore()
    {
        await SfwWithUncheckedAsync();
        _session.Unblur(_session.View!.Shown);
        _session.View!.Blurred.Should().Be(0);

        _fixture.Picture("later.png", minutes: 9);
        await _list.RefreshAsync();

        Blurred.Should().Equal("later.png");
        _session.View!.Blurred.Should().Be(1);
    }

    // Review round 1 of #89: one file was found by the search, "Show it" was clicked, and with the search gone all of them were sharp.
    [Fact]
    public async Task WhatTheSearchHides_IsNotShownWithTheOthers()
    {
        for (var i = 0; i < 50; i++) _fixture.Picture($"p{i:00}.png", minutes: i);
        _mode.Mode = ContentMode.Sfw;
        await StartedAsync();
        await _session.SearchAsync("p07");
        (_session.View!.PicturesNotChecked, _session.View.Blurred).Should().Be((1, 1));

        _session.Unblur(_session.View.Shown);
        _session.View!.Blurred.Should().Be(0);
        await _session.SearchAsync("");

        (_session.View!.PicturesNotChecked, _session.View.Blurred).Should().Be((50, 49));
        Item("p07.png").IsBlurred.Should().BeFalse();
    }

    [Fact]
    public async Task AMark_EndsTheBlur_SafeShowsIt_AndNsfwHidesIt()
    {
        await SfwWithUncheckedAsync();

        await _session.MarkAsync([Item("new.png")], false);
        (Item("new.png").IsBlurred, _session.View!.Blurred, _session.View.PicturesNotChecked).Should().Be((false, 2, 1));

        await _session.MarkAsync([Item("other.png")], true);
        Shown.Should().NotContain("other.png");
        (Item("other.png").IsBlurred, _session.View!.Blurred).Should().Be((true, 1), "the grid and the viewer draw it until they have the new list");
        _mode.Mode = ContentMode.Nsfw;
        (_session.View!.Shown.Count, Item("other.png").IsBlurred).Should().Be((6, false));
        _mode.Mode = ContentMode.Sfw;
        _session.View!.Blurred.Should().Be(1);

        await _session.MarkAsync([Item("new.png")], null);
        Item("new.png").IsBlurred.Should().BeTrue("without the mark nobody has checked it");
    }

    [Fact]
    public async Task NsfwModeAndBack_KeepsWhatWasUnblurred()
    {
        await SfwWithUncheckedAsync();
        _session.Unblur([Item("new.png")]);

        _mode.Mode = ContentMode.Nsfw;
        _session.View!.Blurred.Should().Be(0);
        _mode.Mode = ContentMode.Sfw;

        _session.View!.Blurred.Should().Be(2);
        Blurred.Should().Equal("clip.mp4", "other.png");
    }

    [Fact]
    public async Task Unblurring_IsOfThisWindow_AndNotSaved()
    {
        await SfwWithUncheckedAsync();
        using var other = NewSession(_list);
        await other.StartAsync();
        await Wait.Until(() => other.View!.Knowledge.IsKnown, "what the library knows");

        // A new file makes the other window decide anew.
        _session.Unblur([Item("new.png")]);
        _marks.Rate(_fixture.Picture("later.png", minutes: 9), "general");
        await _list.RefreshAsync();
        other.View!.Items.Should().HaveCount(7);
        other.View.Items.Single(i => i.Title == "new.png").IsBlurred.Should().BeTrue("another window decides for itself");

        _session.Unblur(_session.View!.Shown);
        _fixture.Picture("last.png", minutes: 10);
        await _list.RefreshAsync();
        other.View!.Items.Should().HaveCount(8);
        other.View.Items.Where(i => i.IsBlurred).Select(i => i.Title).Should().Contain(["last.png", "new.png", "clip.mp4", "other.png"]);

        // As after a restart: a new session on the same settings and the same library.
        using var later = NewSession(_list);
        await later.StartAsync();
        await Wait.Until(() => later.View!.Knowledge.IsKnown, "what the library knows");
        later.View!.Items.Where(i => i.IsBlurred).Select(i => i.Title).Should().Contain(["last.png", "new.png", "clip.mp4", "other.png"]);
        _marks.Saved.Should().BeEmpty();
    }

    [Fact]
    public async Task APictureThatLosesItsRating_BecomesBlurred()
    {
        await SfwWithUncheckedAsync();
        Item("sensitive.png").IsBlurred.Should().BeFalse();

        _fixture.Picture("sensitive.png", minutes: 3, width: 40, height: 30);
        await _list.RefreshAsync();

        Item("sensitive.png").IsBlurred.Should().BeTrue("it was saved over, and nobody has looked at it since");
        _session.View!.Blurred.Should().Be(4);
    }

    // Review round 1 of #89: ComfyUI gives the number of a deleted picture again, and the new one was sharp.
    [Fact]
    public async Task AnotherPictureUnderTheNameOfADeletedOne_IsBlurred()
    {
        await SfwWithUncheckedAsync();
        _session.Unblur([Item("new.png")]);
        File.Delete(Item("new.png").Key);
        await _list.RefreshAsync();
        _session.View!.Items.Should().HaveCount(5);

        _fixture.Picture("new.png", minutes: 9, width: 50, height: 60);
        await _list.RefreshAsync();

        Item("new.png").IsBlurred.Should().BeTrue();
        _session.View!.Blurred.Should().Be(3);
    }

    [Fact]
    public async Task AShownPictureThatChangesOnTheDisk_IsBlurredAgain()
    {
        await SfwWithUncheckedAsync();
        var item = Item("new.png");
        _session.Unblur([item, Item("other.png")]);

        _fixture.Picture("new.png", minutes: 2, width: 50, height: 60);
        await _list.RefreshAsync();

        Item("new.png").Should().BeSameAs(item);
        Blurred.Should().Equal("new.png", "clip.mp4");
    }

    // What he chose to see goes with the list. A folder that was away for a moment is asked for once more: nobody can say what
    // happened to its files meanwhile.
    [Fact]
    public async Task AShownPictureThatLeavesTheList_AndComesBackUnchanged_IsBlurredAgain()
    {
        await SfwWithUncheckedAsync();
        _session.Unblur([Item("new.png")]);
        var (path, away) = (Item("new.png").Key, _fixture.PathOf("away.png"));
        File.Move(path, away);
        await _list.RefreshAsync();

        File.Move(away, path);
        await _list.RefreshAsync();

        Item("new.png").IsBlurred.Should().BeTrue();
    }

    // Review round 1 of #89: the pictures are on screen until the grid and the viewer have the empty list.
    [Fact]
    public async Task WhenTheLibraryCannotBeReadAnyMore_WhatIsBlurredStaysSo()
    {
        await SfwWithUncheckedAsync();
        _session.RetryWait = (_, _) => Task.CompletedTask;
        var items = _session.View!.Shown;
        string[]? sharp = null;
        _session.Changed += () => sharp ??= [.. items.Where(i => !i.IsBlurred).Select(i => i.Title)];

        _marks.ReadError = new IOException("The database is locked.");
        _marks.RaiseChanged();
        await Wait.Until(() => _session.View!.Knowledge.Status == GalleryKnowledgeStatus.Unreadable, "the last try");

        _session.View!.Shown.Should().BeEmpty();
        // The view is new before the event is raised.
        await Wait.Until(() => sharp is not null, "the event");
        sharp.Should().Equal("marked.png", "sensitive.png");
        _marks.ReadError = null;
        _marks.RaiseChanged();
        await Wait.Until(() => _session.View!.Knowledge.IsKnown, "the library's answer");
        Blurred.Should().Equal("new.png", "clip.mp4", "other.png");
    }

    // Review round 1 of #89: shown, marked NSFW, the mark taken back; and "Show" that arrives when it is marked already.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMarkNsfw_ForgetsThatTheUserChoseToSeeIt(bool shownBefore)
    {
        await SfwWithUncheckedAsync();
        var item = Item("new.png");
        if (shownBefore) _session.Unblur([item]);
        await _session.MarkAsync([item], true);
        if (!shownBefore) _session.Unblur([item]);

        await _session.MarkAsync([item], null);

        item.Verdict.Source.Should().Be(GalleryVerdictSource.NotChecked);
        item.IsBlurred.Should().BeTrue();
    }

    // Review round 2 of #89: the choice was forgotten only by a mark of this very window.
    [Fact]
    public async Task AMarkNsfwOfAnotherWindow_ForgetsTheChoiceToo()
    {
        await SfwWithUncheckedAsync();
        using var other = NewSession(_list);
        await other.StartAsync();
        await Wait.Until(() => other.View!.Knowledge.IsKnown, "what the library knows");
        var there = other.View!.Items.Single(i => i.Title == "new.png");
        _session.Unblur([Item("new.png")]);

        await other.MarkAsync([there], true);
        await Wait.Until(() => _session.View!.Shown.Count == 4, "the other window's mark");
        await other.MarkAsync([there], null);
        await Wait.Until(() => _session.View!.Shown.Count == 5, "the mark taken back");

        Item("new.png").Verdict.Source.Should().Be(GalleryVerdictSource.NotChecked);
        Item("new.png").IsBlurred.Should().BeTrue();
    }

    [Fact]
    public async Task ARatingNsfw_ForgetsTheChoiceToo()
    {
        await SfwWithUncheckedAsync();
        var item = Item("new.png");
        _session.Unblur([item]);

        _marks.Rate(item.Key, "explicit");
        _marks.RaiseChanged();
        await Wait.Until(() => _session.View!.Shown.Count == 4, "the rating");
        _marks.Unrate(item.Key);
        _marks.RaiseChanged();
        await Wait.Until(() => _session.View!.Shown.Count == 5, "without the rating");

        item.IsBlurred.Should().BeTrue();
    }

    [Fact]
    public async Task AMarkSafe_TakenBack_KeepsTheChoice()
    {
        await SfwWithUncheckedAsync();
        var item = Item("new.png");
        _session.Unblur([item]);

        await _session.MarkAsync([item], false);
        await _session.MarkAsync([item], null);

        (item.Verdict.Source, item.IsBlurred).Should().Be((GalleryVerdictSource.NotChecked, false));
    }

    // The same rule for the tagger's word, which an import may bring while the picture is open.
    [Fact]
    public async Task ABlurredPictureThatIsRatedNsfw_StaysBlurredUntilItIsGone()
    {
        await SfwWithUncheckedAsync();
        var item = Item("new.png");

        _marks.Rate(item.Key, "explicit");
        _marks.RaiseChanged();
        await Wait.Until(() => _session.View!.Shown.Count == 4, "the rating");

        item.Verdict.Should().Be(new GalleryVerdict(true, GalleryVerdictSource.Tagger, "explicit"));
        item.IsBlurred.Should().BeTrue("the grid and the viewer draw it until they have the new list");
    }

    // "Show" for a file that is not blurred says nothing about later.
    [Fact]
    public async Task ShowingWhatIsNotBlurred_IsNotRemembered()
    {
        await SfwWithUncheckedAsync();
        _session.Unblur([Item("marked.png")]);

        await _session.MarkAsync([Item("marked.png")], null);

        Item("marked.png").IsBlurred.Should().BeTrue();
    }

    [Fact]
    public async Task UnderAFilter_TheNumberOfBlurredOnes_IsOfTheShownFiles()
    {
        await SfwWithUncheckedAsync();
        await _session.ChooseAsync(_session.Choices with { Kinds = GalleryKinds.Pictures });
        (_session.View!.Blurred, _session.View.PicturesNotChecked, _session.View.VideosNotChecked).Should().Be((2, 2, 0));

        _session.Unblur([Item("new.png")]);

        (_session.View!.Blurred, _session.View.PicturesNotChecked, _session.View.VideosNotChecked).Should().Be((1, 2, 0));
    }

    [Fact]
    public async Task AStar_LeavesTheNumberOfBlurredOnes()
    {
        await SfwWithUncheckedAsync();

        await _session.FavoriteAsync([Item("sensitive.png")], true);

        (_session.View!.Favorites, _session.View.Blurred).Should().Be((1, 3));
    }

    // Review round 1 of #89: a safe picture was saved over, and the new one was there without its blur for up to 22 ms.
    [Fact]
    public async Task ASafePictureThatIsSavedOver_IsNeverTheNewFileWithoutItsBlur()
    {
        _marks.Rate(_fixture.Picture("a.png"), "general");
        _mode.Mode = ContentMode.Sfw;
        var marks = new WatchedMarks(_marks);
        using var session = new GallerySession(
            _list, _settings, new DatasetMediaKeys(), new DatasetPreviews(_fixture.Previews), marks, _index, _stills, _database, _mode, _clock);
        await session.StartAsync();
        await Wait.Until(() => session.View!.Knowledge.IsKnown, "what the library knows");
        var item = session.View!.Items.Single();
        item.IsBlurred.Should().BeFalse();
        var (before, looks, sharp) = (item.File, 0, 0);

        // Asked for each file while it is judged: whoever draws the item at this moment sees the same.
        marks.Asked = () =>
        {
            if (ReferenceEquals(item.File, before)) return;
            looks++;
            if (!item.IsBlurred) sharp++;
        };
        _fixture.Picture("a.png", width: 40, height: 30);
        await _list.RefreshAsync();

        (looks > 0, sharp, item.IsBlurred).Should().Be((true, 0, true));
    }

    /// <summary>The marks as they are, and a word each time somebody looks up a file's rating.</summary>
    private sealed class WatchedMarks(IGalleryMarks inner) : IGalleryMarks
    {
        public Action? Asked { get; set; }

        public event Action? Changed { add => inner.Changed += value; remove => inner.Changed -= value; }

        public async Task<GalleryKnowledge> GetAsync(CancellationToken ct = default)
        {
            var known = await inner.GetAsync(ct);
            return known with { Checks = new Watched(known.Checks, () => Asked?.Invoke()) };
        }

        public Task SetMarkAsync(IReadOnlyCollection<string> paths, bool? isNsfw, CancellationToken ct = default) => inner.SetMarkAsync(paths, isNsfw, ct);

        public Task<IReadOnlyList<GalleryTag>> GetTagsAsync(string path, CancellationToken ct = default) => inner.GetTagsAsync(path, ct);

        public Task<GalleryTagsRead> GetTagsAfterAsync(int afterCheckId, CancellationToken ct = default) => inner.GetTagsAfterAsync(afterCheckId, ct);

        public Task SaveChecksAsync(IReadOnlyCollection<PictureCheck> checks, CancellationToken ct = default) => inner.SaveChecksAsync(checks, ct);

        public Task SetStillAsync(IReadOnlyCollection<StillFound> found, CancellationToken ct = default) => inner.SetStillAsync(found, ct);

        public Task<RatingsNotLookedAt> GetNotLookedAtAsync(CancellationToken ct = default) => inner.GetNotLookedAtAsync(ct);

        private sealed class Watched(IReadOnlyDictionary<string, GalleryCheck> inner, Action asked) : IReadOnlyDictionary<string, GalleryCheck>
        {
            public GalleryCheck this[string key] => inner[key];
            public IEnumerable<string> Keys => inner.Keys;
            public IEnumerable<GalleryCheck> Values => inner.Values;
            public int Count => inner.Count;
            public bool ContainsKey(string key) => inner.ContainsKey(key);

            public bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out GalleryCheck value)
            {
                asked();
                return inner.TryGetValue(key, out value);
            }

            public IEnumerator<KeyValuePair<string, GalleryCheck>> GetEnumerator() => inner.GetEnumerator();
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => inner.GetEnumerator();
        }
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

        public Task SetFavoritesAsync(IReadOnlyCollection<string> paths, bool favorite, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> DeleteAsync(IReadOnlyList<string> paths, IProgress<int>? done = null, Action<string, bool>? toBin = null, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public bool IsReading => false;

        public int Listeners => Changed?.GetInvocationList().Length ?? 0;

        public event Action? Changed;

        public Task<GalleryListState> RefreshAsync(CancellationToken ct = default) => Task.FromResult(Current);
    }

    // ---------- the originals of files that were moved into a dataset (#80) ----------

    private static readonly GalleryTarget Robot = new("Robot", 2, IsNsfw: false);

    // The viewer asks why its picture left in the moment it leaves, which is before the call returns.
    [Fact]
    public async Task OriginalsThatAreTakenAway_AreKnownToBeInTheDataset_FromTheMomentTheyLeave()
    {
        _fixture.Picture("a.png");
        _fixture.Picture("b.png");
        await _session.StartAsync();
        var (a, b) = (_session.View!.Items.Single(i => i.Title == "a.png"), _session.View.Items.Single(i => i.Title == "b.png"));
        _bin.Refused.Add("b.png");
        List<GalleryTarget?> asked = [];
        _session.Changed += () => { if (!_session.IsListed(a)) asked.Add(_session.MovedTo(a)); };

        var result = await _session.TakeOriginalsAwayAsync([a, b], Robot);

        (result.Moved, result.Refused.Single(), result.Left).Should().Be((1, b, 0));
        asked.Should().NotBeEmpty().And.OnlyContain(t => t == Robot);
        (_session.MovedTo(a), _session.MovedTo(b)).Should().Be((Robot, null));
        _session.IsInRecycleBin(a).Should().BeTrue();
        File.Exists(b.Key).Should().BeTrue();

        // #99: how many, and in the detail which.
        var line = _log.Line("The originals of a move into a dataset: 2 asked, 1 moved to the Recycle Bin, 1 refused, 0 left");
        line.Level.Should().Be(DiffusionNexus.Studio.Core.Logging.LineLevel.Warning);
        line.Detail.Should().Be($"Into: Robot\nRefused: {b.Key}");
        _log.NoMessageHolds("Robot", "a.png", "b.png");
    }

    [Fact]
    public async Task AnOriginalThatIsHidden_IsNotTakenAway()
    {
        _marks.Mark(_fixture.Picture("night.png"), true);
        _fixture.Picture("a.png");
        await _session.StartAsync();
        await Wait.Until(() => _session.View!.Knowledge.IsKnown, "the library's answer");
        var items = _session.View!.Items;
        _mode.Mode = ContentMode.Sfw;

        var result = await _session.TakeOriginalsAwayAsync(items, Robot);

        (result.Moved, result.Refused.Count, result.Left).Should().Be((1, 0, 1));
        _bin.Asked.Should().ContainSingle().Which.Should().EndWith("a.png");
        _session.MovedTo(items.Single(i => i.Title == "night.png")).Should().BeNull();
    }

    [Fact]
    public async Task ANewFileOfTheSameName_HasGoneNowhere()
    {
        var path = _fixture.Picture("a.png", minutes: 2);
        _fixture.Picture("b.png", minutes: 1);
        await _session.StartAsync();
        var (a, b) = (Item("a.png"), Item("b.png"));
        _bin.Gate = new SemaphoreSlim(0);
        var move = _session.TakeOriginalsAwayAsync([a, b], Robot);
        await Wait.Until(() => _bin.Asked.Count == 1, "the first file");
        _bin.Gate.Release();
        await Wait.Until(() => _bin.Asked.Count == 2, "the second file");
        File.WriteAllText(path, "another picture");
        await _session.RefreshAsync();
        _bin.Gate.Release(5);
        (await move).Moved.Should().Be(2);
        Item("a.png").Should().BeSameAs(a, "the path never left the list");

        await _session.DeleteAsync([a]);

        (_session.IsListed(a), _session.IsInRecycleBin(a), _session.MovedTo(a), _session.MovedTo(b)).Should().Be((false, true, null, Robot));
    }

    // Somebody else was quicker, in the moment the bin was asked, and a look has taken the file out by the time the bin says no.
    [Fact]
    public async Task AFileSomebodyElseDeletedInItsOwnTurn_IsNeitherInTheBin_NorInTheDataset()
    {
        var path = _fixture.Picture("a.png");
        await _session.StartAsync();
        var a = Item("a.png");
        _bin.Gate = new SemaphoreSlim(0);
        var move = _session.TakeOriginalsAwayAsync([a], Robot);
        await Wait.Until(() => _bin.Asked.Count == 1, "its turn");
        File.Delete(path);
        await _session.RefreshAsync();
        _session.IsListed(a).Should().BeFalse();
        _bin.Gate.Release();

        var result = await move;

        (result.Moved, result.Refused.Count, result.Left).Should().Be((0, 0, 0));
        (_session.IsInRecycleBin(a), _session.MovedTo(a)).Should().Be((false, null));
    }
}
