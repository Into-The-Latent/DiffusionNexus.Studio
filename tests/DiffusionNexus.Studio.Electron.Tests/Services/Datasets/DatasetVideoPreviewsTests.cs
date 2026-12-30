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

    [Fact]
    public async Task OneThatTakesTooLong_IsGivenUp_AndThereForTheNextLook()
    {
        using var hold = _windows.Hold = new ManualResetEventSlim();
        var media = Video();
        var first = _previews.GetAsync(media);
        await Wait.Until(() => _windows.Running == 1 && _clock.Timers == 1, "the call to Windows");
        first.IsCompleted.Should().BeFalse();

        _clock.Advance(DatasetPreviews.VideoLimit);
        (await first).Should().BeNull();
        var second = _previews.GetAsync(media);
        await Wait.Until(() => _clock.Timers == 1, "the second look's limit");
        _clock.Advance(DatasetPreviews.VideoLimit);
        (await second).Should().BeNull();
        _windows.Asked.Should().ContainSingle("the first call is still at work");

        hold.Set();
        await Wait.Until(() => _previews.Made == 1, "the late picture");

        (await _previews.GetAsync(media)).Should().NotBeNull();
        _windows.Asked.Should().ContainSingle();
        _log.Log.Warnings.Should().Be(1, "a wall of slow videos is said once");
        _log.NoMessageHolds("clip");
    }

    [Fact]
    public async Task WindowsIsAskedForAFewAtATime_AndPicturesDoNotWaitForVideos()
    {
        using var hold = _windows.Hold = new ManualResetEventSlim();
        var videos = Enumerable.Range(0, 8).Select(i => Video($"clip{i}.mp4")).ToArray();
        _fixture.Picture(@"set\V1\a.png");
        var asked = videos.Select(_previews.GetAsync).ToArray();
        await Wait.Until(() => _windows.Running == DatasetPreviews.VideosAtOnce, "the first calls");

        (await _previews.GetAsync(Media("a.png"))).Should().NotBeNull();

        _windows.Asked.Should().HaveCount(DatasetPreviews.VideosAtOnce);
        hold.Set();
        (await Task.WhenAll(asked)).Should().NotContainNulls().And.OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task ACallThatThrows_CostsOnlyThisPreview()
    {
        var media = Video();
        _windows.Meanwhile = _ => throw new System.Runtime.InteropServices.COMException("secret of Windows");

        (await _previews.GetAsync(media)).Should().BeNull();
        (await _previews.GetAsync(Video("other.mp4"))).Should().BeNull();

        _log.Messages.Should().Equal("The preview picture of a video could not be made.");
        _log.Log.Lines[0].Detail.Should().Contain("clip.mp4");
        _windows.Meanwhile = null;
        (await _previews.GetAsync(media)).Should().NotBeNull("its place is free again");
    }
}
