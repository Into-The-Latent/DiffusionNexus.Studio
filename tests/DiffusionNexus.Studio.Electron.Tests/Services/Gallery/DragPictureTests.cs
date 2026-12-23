using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Services.Gallery;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using SkiaSharp;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Gallery;

/// <summary>The picture beside the mouse (#81), by its pixels. The previews are of one colour that nothing else in it has.</summary>
public sealed class DragPictureTests : IDisposable
{
    private static readonly DatasetMedia Media = new("a.png", @"C:\g\a.png", false, 1, default, null);

    private readonly GalleryFixture _fixture = new();
    private readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));

    public void Dispose() => _fixture.Dispose();

    private string Preview(int width = 480, int height = 480)
    {
        var path = _fixture.PathOf("preview.webp");
        File.WriteAllBytes(path, DatasetFixture.Encode(width, height, SKColors.Magenta, SKEncodedImageFormat.Webp));
        return path;
    }

    private DragPicture Pictures(Func<DatasetMedia, Task<string?>> previewOf) => new(previewOf, _clock);

    private static SKBitmap Decode(byte[] png)
    {
        png.Take(4).Should().Equal(0x89, 0x50, 0x4E, 0x47);
        var bitmap = SKBitmap.Decode(png);
        (bitmap.Width, bitmap.Height).Should().Be((96, 96));
        return bitmap;
    }

    // Lossy previews: nearly that colour counts.
    private static int Magenta(byte[] png)
    {
        using var bitmap = Decode(png);
        return bitmap.Pixels.Count(p => p is { Red: > 150, Green: < 100, Blue: > 150 });
    }

    [Theory]
    [InlineData(480, 480)]
    [InlineData(480, 100)]
    [InlineData(3, 300)]
    public async Task OneFile_IsItsPreview_FillsTheSquare_WithALightEdge(int width, int height)
    {
        var preview = Preview(width, height);
        DatasetMedia? asked = null;

        var png = await Pictures(m => { asked = m; return Task.FromResult<string?>(preview); }).MakeAsync(Media, isBlurred: false, 1);

        asked.Should().BeSameAs(Media);
        Magenta(png).Should().Be(94 * 94, "all but the edge, and no badge");
        using var bitmap = Decode(png);
        bitmap.GetPixel(0, 50).Green.Should().BeGreaterThan(100, "the edge is light");
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, null)]
    [InlineData(2, "2")]
    [InlineData(999, "999")]
    [InlineData(1000, "999+")]
    [InlineData(32000, "999+")]
    public void TheBadge_SaysHowMany(int files, string? text) => DragPicture.BadgeText(files).Should().Be(text);

    [Theory]
    [InlineData(2)]
    [InlineData(1000)]
    public async Task SeveralFiles_HaveABadge_BottomRight(int files)
    {
        var preview = Preview();
        var pictures = Pictures(_ => Task.FromResult<string?>(preview));

        using var one = Decode(await pictures.MakeAsync(Media, false, 1));
        using var several = Decode(await pictures.MakeAsync(Media, false, files));

        var changed = (from x in Enumerable.Range(0, 96) from y in Enumerable.Range(0, 96) where one.GetPixel(x, y) != several.GetPixel(x, y) select (x, y)).ToList();
        changed.Should().HaveCountGreaterThan(300);
        changed.Should().OnlyContain(p => p.y >= 60 && p.x >= 30);
    }

    // A blurred file is one nobody has checked: nothing of it may be seen beside the mouse.
    [Fact]
    public async Task ABlurredFile_IsThePlainSign_AndItsPreviewIsNotAskedFor()
    {
        var preview = Preview();
        var asked = 0;

        var png = await Pictures(_ => { asked++; return Task.FromResult<string?>(preview); }).MakeAsync(Media, isBlurred: true, 3);

        Magenta(png).Should().Be(0);
        asked.Should().Be(0);
        png.Should().Equal(await Pictures(_ => Task.FromResult<string?>(null)).MakeAsync(Media, false, 3), "it is the picture of a file without a preview");
    }

    [Fact]
    public async Task WithoutAUsablePreview_ItIsThePlainSign()
    {
        var broken = _fixture.PathOf("broken.webp");
        File.WriteAllText(broken, "no picture");
        var sign = await Pictures(_ => Task.FromResult<string?>(null)).MakeAsync(Media, false, 1);

        using (var bitmap = Decode(sign)) bitmap.Pixels.Should().Contain(SKColors.White, "the sign");
        (await Pictures(_ => Task.FromResult<string?>(broken)).MakeAsync(Media, false, 1)).Should().Equal(sign);
        (await Pictures(_ => Task.FromResult<string?>(_fixture.PathOf("gone.webp"))).MakeAsync(Media, false, 1)).Should().Equal(sign);
        (await Pictures(_ => throw new IOException("locked")).MakeAsync(Media, false, 1)).Should().Equal(sign);
    }

    [Fact]
    public async Task APreviewThatTakesLonger_IsNotWaitedFor()
    {
        var preview = Preview();
        var late = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);

        var making = Pictures(_ => late.Task).MakeAsync(Media, false, 1);
        await Wait.Until(() => _clock.Timers == 1, "the limit");
        _clock.Advance(TimeSpan.FromMilliseconds(149));
        await Task.Delay(50);
        making.IsCompleted.Should().BeFalse("there is a moment left");
        _clock.Advance(TimeSpan.FromMilliseconds(1));

        Magenta(await making.WaitAsync(TimeSpan.FromSeconds(5))).Should().Be(0);
        late.SetResult(preview);
    }

    [Fact]
    public async Task ItIsMadeOfTheSmallPreview_OfARealPicture()
    {
        var path = _fixture.Picture("a.png", width: 900, height: 600);
        var info = new FileInfo(path);
        var pictures = new DragPicture(new DatasetPreviews(_fixture.Previews), _clock);

        using var bitmap = Decode(await pictures.MakeAsync(Media with { Path = path, Length = info.Length, LastWriteUtc = info.LastWriteTimeUtc }, false, 1));

        var middle = bitmap.GetPixel(48, 48);
        (middle.Red, middle.Green, middle.Blue).Should().Match<(byte, byte, byte)>(c => c.Item1 < 20 && Math.Abs(c.Item2 - 128) < 10 && Math.Abs(c.Item3 - 128) < 10);
    }
}
