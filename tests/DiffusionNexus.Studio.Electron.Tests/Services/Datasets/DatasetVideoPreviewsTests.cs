using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using SkiaSharp;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets;

/// <summary>The previews of videos (#93): the old app's picture, else the one Windows has, kept as every other preview.</summary>
public sealed class DatasetVideoPreviewsTests : IDisposable
{
    private readonly DatasetFixture _fixture = new();
    private readonly FakeVideoPictures _windows = new();
    private readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero));
    private readonly TestLog _log = new();
    private readonly DatasetPreviews _previews;

    public DatasetVideoPreviewsTests() => _previews = Previews();

    public void Dispose() => _fixture.Dispose();

    private DatasetPreviews Previews() => new(_fixture.Previews, _log.For<DatasetPreviews>(), _windows, _clock);

    private DatasetMedia Media(string name) => _fixture.Content("set", 1).Items.Select(i => i.Media).Single(m => m.Name == name);

    private DatasetMedia Video(string name = "clip.mp4")
    {
        _fixture.Write($@"set\V1\{name}", name);
        return Media(name);
    }

    [Theory]
    [InlineData("clip.mp4")]
    [InlineData("clip.avi")]
    public async Task AVideo_GetsThePictureWindowsHas_AndKeepsIt(string name)
    {
        var media = Video(name);

        var path = await _previews.GetAsync(media);

        path.Should().StartWith(_fixture.Previews).And.EndWith(".webp");
        using (var preview = SKBitmap.Decode(path))
        {
            (preview.Width, preview.Height).Should().Be((480, 270));
            preview.GetPixel(200, 100).Red.Should().BeGreaterThan(200);
        }

        (await _previews.GetAsync(media)).Should().Be(path);
        (await Previews().GetAsync(media)).Should().Be(path, "it is still there after a restart");
        _windows.Asked.Should().Equal(name);
        Directory.GetFiles(Path.GetDirectoryName(media.Path)!).Should().Equal([media.Path], "nothing is written beside the video");
    }

    [Fact]
    public async Task TheOldAppsPicture_IsTaken_AndWindowsIsNotAsked()
    {
        _fixture.Write(@"set\V1\clip.mp4");
        _fixture.Picture(@"set\V1\.thumbnails\clip_thumb.webp", 8, 6);

        using var preview = SKBitmap.Decode(await _previews.GetAsync(Media("clip.mp4")));

        (preview.Width, preview.Height).Should().Be((8, 6));
        _windows.Asked.Should().BeEmpty();
    }

    // Windows may answer with the bigger picture it has.
    [Theory]
    [InlineData(1024, 576, 480, 270)]
    [InlineData(576, 1024, 270, 480)]
    [InlineData(64, 48, 64, 48)]
    public async Task TheLongSideIs480_AndNothingIsEnlarged(int width, int height, int expectedWidth, int expectedHeight)
    {
        _windows.Size = (width, height);

        using var preview = SKBitmap.Decode(await _previews.GetAsync(Video()));

        (preview.Width, preview.Height).Should().Be((expectedWidth, expectedHeight));
    }

    [Fact]
    public async Task AVideoWindowsHasNoPictureOf_HasNoPreview_AndIsAskedForAgain()
    {
        var media = Video();
        _windows.Size = null;
        (await _previews.GetAsync(media)).Should().BeNull();
        _windows.Asked.Should().HaveCount(2, "it is asked twice each time");

        _windows.Size = (480, 270);

        (await _previews.GetAsync(media)).Should().NotBeNull("the codec may be there by now");
        _log.Log.Warnings.Should().Be(0, "that there is none is no fault");
    }

    // It would be kept for good under the address of the file before it.
    [Fact]
    public async Task NoPreviewIsKept_OfAVideoThatIsAnotherOneByNow()
    {
        var media = Video();
        _windows.Meanwhile = path => File.WriteAllText(path, "a longer video than before");

        (await _previews.GetAsync(media)).Should().BeNull();

        _previews.Made.Should().Be(0);
    }

    [Fact]
    public async Task AVideoThatIsGone_IsNotAskedFor()
    {
        var media = Video();
        File.Delete(media.Path);

        (await _previews.GetAsync(media)).Should().BeNull();

        _windows.Asked.Should().BeEmpty();
    }

    [Fact]
    public async Task AskedManyTimes_ItIsMadeOnce()
    {
        var media = Video();

        var paths = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => _previews.GetAsync(media)));

        paths.Distinct().Should().ContainSingle();
        _windows.Asked.Should().ContainSingle();
    }

    // Review round 1: with Explorer open on a folder of videos, Windows said of good ones that it has no picture.
    [Fact]
    public async Task AShortFailureOfWindows_IsTriedAgain()
    {
        _windows.Failures = 1;

        (await _previews.GetAsync(Video())).Should().NotBeNull();

        _windows.Asked.Should().HaveCount(2);
    }

    // Review round 1: a damaged or deleted picture of the old app said "No preview" for good.
    [Theory]
    [InlineData("no picture")]
    [InlineData(null)]
    public async Task APictureOfTheOldApp_ThatIsBrokenOrGone_IsMadeByWindows(string? content)
    {
        _fixture.Write(@"set\V1\clip.mp4");
        var old = _fixture.Write(@"set\V1\.thumbnails\clip_thumb.webp", "no picture");
        var media = Media("clip.mp4");
        media.VideoPreviewPath.Should().Be(old);
        if (content is null) File.Delete(old);

        using var preview = SKBitmap.Decode(await _previews.GetAsync(media));

        (preview.Width, preview.Height).Should().Be((480, 270));
    }

    // Review round 2: it threw, and out of a tile's event handler that ends the whole window.
    [Fact]
    public async Task APictureNoMemoryIsEnoughFor_CostsOnlyItsOwnPreview()
    {
        _fixture.Write(@"set\V1\clip.mp4");
        File.WriteAllBytes(_fixture.Picture(@"set\V1\.thumbnails\clip_thumb.webp"), DatasetFixture.HugePicture());
        File.WriteAllBytes(_fixture.Picture(@"set\V1\a.png"), DatasetFixture.HugePicture());

        (await _previews.GetAsync(Media("clip.mp4"))).Should().NotBeNull("Windows makes one");
        (await _previews.GetAsync(Media("a.png"))).Should().BeNull();

        _log.Messages.Should().Equal("The preview of a picture could not be made.");
        _log.Log.Lines[0].Detail.Should().Contain("clip_thumb.webp");
    }

    /// <summary>Breaks the step between the start of a read and the wait for it.</summary>
    private sealed class BrokenClock : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => throw new OutOfMemoryException();
    }

    // Each ask begins a read of its own: the entry of the one before is gone, and its turn is free again. The reads that began are held and
    // bring nothing, or they would all write the same preview at once.
    [Fact]
    public async Task AFaultOfTheQueueItself_IsForgotten_WithItsTurnGivenBack()
    {
        using var hold = _windows.Hold = new ManualResetEventSlim();
        _windows.Size = null;
        var previews = new DatasetPreviews(_fixture.Previews, _log.For<DatasetPreviews>(), _windows, new BrokenClock());
        var media = Video();

        for (var i = 1; i <= VideoReads.AtOnce + 1; i++)
        {
            (await previews.GetAsync(media)).Should().BeNull();
            await Wait.Until(() => _windows.Asked.Count == i, $"read {i}");
        }

        _log.Messages.Should().Equal("The preview picture of a video could not be made.");
        hold.Set();
        await Wait.Until(() => _windows.Running == 0, "the held reads");
    }

    [Fact]
    public async Task AtOnce_IsOnlyWhatIsThere_AndNeverAsksWindows()
    {
        var media = Video();
        (await _previews.GetAtOnceAsync(media)).Should().BeNull();
        _windows.Asked.Should().BeEmpty();

        var made = await _previews.GetAsync(media);

        (await _previews.GetAtOnceAsync(media)).Should().Be(made).And.NotBeNull();
    }

    [Fact]
    public async Task OneThatTakesTooLong_IsGivenUp_AndThereForALaterLook()
    {
        using var hold = _windows.Hold = new ManualResetEventSlim();
        var media = Video();
        var first = _previews.GetAsync(media);
        await Wait.Until(() => _windows.Running == 1 && _clock.Timers == 1, "the call to Windows");
        first.IsCompleted.Should().BeFalse();

        _clock.Advance(VideoReads.Limit);

        (await first).Should().BeNull();
        (await _previews.GetAsync(media)).Should().BeNull("the first call is still at work: nothing to wait for");
        _windows.Asked.Should().ContainSingle();

        hold.Set();
        await Wait.Until(() => _previews.Made == 1, "the late picture");

        (await _previews.GetAsync(media)).Should().NotBeNull();
        _windows.Asked.Should().ContainSingle();
        _log.Messages.Should().Equal("Making the preview picture of a video takes too long.");
        _log.Log.Lines[0].Detail.Should().Contain("clip.mp4");
    }

    // Each gives its turn to the next, until as many hang as may: then no other tile waits for nothing.
    [Fact]
    public async Task VideosThatHang_KeepNobodyWaitingForLong_AndAreSaidOnce()
    {
        using var hold = _windows.Hold = new ManualResetEventSlim();
        var asked = Enumerable.Range(0, 12).Select(i => _previews.GetAsync(Video($"clip{i}.mp4"))).ToArray();
        await Wait.Until(() => _windows.Running == VideoReads.AtOnce && _clock.Timers == VideoReads.AtOnce, "the first calls");

        _clock.Advance(VideoReads.Limit);
        // Those that got their turn while the first were given up have a limit of their own.
        while (!Task.WhenAll(asked).IsCompleted)
        {
            await Task.Delay(20);
            _clock.Advance(VideoReads.Limit);
        }

        (await Task.WhenAll(asked)).Should().AllSatisfy(p => p.Should().BeNull());
        _windows.Asked.Count.Should().BeLessThan(2 * VideoReads.AtOnce, "a few more may have begun together");
        _log.Log.Warnings.Should().Be(1);

        hold.Set();
        await Wait.Until(() => _previews.Made == _windows.Asked.Count, "the late pictures");
        await Wait.Until(() => _previews.GetAsync(Media("clip11.mp4")).Result is not null, "a video that was not read before");
    }

    [Fact]
    public async Task WindowsIsAskedForAFewAtATime_AndPicturesDoNotWaitForVideos()
    {
        using var hold = _windows.Hold = new ManualResetEventSlim();
        var videos = Enumerable.Range(0, 8).Select(i => Video($"clip{i}.mp4")).ToArray();
        _fixture.Picture(@"set\V1\a.png");
        var asked = videos.Select(v => _previews.GetAsync(v)).ToArray();
        await Wait.Until(() => _windows.Running == VideoReads.AtOnce, "the first calls");

        (await _previews.GetAsync(Media("a.png"))).Should().NotBeNull();

        _windows.Asked.Should().HaveCount(VideoReads.AtOnce);
        hold.Set();
        (await Task.WhenAll(asked)).Should().NotContainNulls().And.OnlyHaveUniqueItems();
    }

    // Review round 1: a quick scroll left a queue of videos nobody looked at, and those on the screen came last.
    [Fact]
    public async Task VideosNobodyWaitsForAnyMore_AreNotRead()
    {
        using var hold = _windows.Hold = new ManualResetEventSlim();
        var busy = Enumerable.Range(0, VideoReads.AtOnce).Select(i => _previews.GetAsync(Video($"busy{i}.mp4"))).ToArray();
        await Wait.Until(() => _windows.Running == VideoReads.AtOnce, "all turns to be taken");
        using var gone = new CancellationTokenSource();
        var scrolledPast = Enumerable.Range(0, 5).Select(i => _previews.GetAsync(Video($"past{i}.mp4"), gone.Token)).ToArray();
        var shared = Video("shared.mp4");
        var (left, stayed) = (_previews.GetAsync(shared, gone.Token), _previews.GetAsync(shared));
        var onScreen = _previews.GetAsync(Video("seen.mp4"));

        gone.Cancel();
        foreach (var task in scrolledPast.Append(left)) await FluentActions.Awaiting(() => task).Should().ThrowAsync<OperationCanceledException>();
        hold.Set();

        (await Task.WhenAll([.. busy, stayed, onScreen])).Should().NotContainNulls();
        _windows.Asked.Should().BeEquivalentTo("busy0.mp4", "busy1.mp4", "busy2.mp4", "shared.mp4", "seen.mp4");
        (await _previews.GetAsync(Media("past0.mp4"))).Should().NotBeNull("it is read when somebody looks at it again");
    }

    // COM turns some answers of Windows into other exceptions than its own (review round 1).
    [Theory]
    [InlineData(typeof(System.Runtime.InteropServices.COMException))]
    [InlineData(typeof(OutOfMemoryException))]
    [InlineData(typeof(TimeoutException))]
    public async Task ACallThatThrows_CostsOnlyThisPreview(Type fault)
    {
        var media = Video();
        _windows.Meanwhile = _ => throw (Exception)Activator.CreateInstance(fault, "secret of Windows")!;

        (await _previews.GetAsync(media)).Should().BeNull();
        (await _previews.GetAsync(Video("other.mp4"))).Should().BeNull();

        _log.Messages.Should().Equal("The preview picture of a video could not be made.");
        _log.Log.Lines[0].Detail.Should().Contain("clip.mp4");
        _windows.Meanwhile = null;
        (await _previews.GetAsync(media)).Should().NotBeNull("its place is free again");
    }
}
