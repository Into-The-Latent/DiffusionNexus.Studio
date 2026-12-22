using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Settings;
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
