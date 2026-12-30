using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using SkiaSharp;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets;

/// <summary>
/// The real call to Windows (#93). With a picture, not a video: Windows answers for both the same way, and which videos it can read depends on
/// what is installed on the PC the test runs on.
/// </summary>
public sealed class WindowsVideoPicturesTests : IDisposable
{
    private readonly DatasetFixture _fixture = new();
    private readonly WindowsVideoPictures _windows = new();

    public void Dispose() => _fixture.Dispose();

    // Red above blue, green in the right half of the red: a picture that is upside down, mirrored or has its colours mixed up is another one.
    [Fact]
    public void ThePicture_IsTheRightWayUp_InItsColours_AndSmall()
    {
        if (!OperatingSystem.IsWindows()) return;

        using var bitmap = new SKBitmap(1000, 500);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Blue);
            using var red = new SKPaint { Color = SKColors.Red };
            using var green = new SKPaint { Color = SKColors.Lime };
            canvas.DrawRect(0, 0, 1000, 250, red);
            canvas.DrawRect(500, 0, 500, 250, green);
        }

        var path = _fixture.PathOf("a picture #1 ä.jpg");
        using (var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 95)) File.WriteAllBytes(path, data.ToArray());

        using var small = _windows.Read(path, 480);

        small.Should().NotBeNull();
        (small!.Width, small.Height).Should().Be((480, 240));
        IsNear(small.GetPixel(100, 50), SKColors.Red).Should().BeTrue();
        IsNear(small.GetPixel(380, 50), SKColors.Lime).Should().BeTrue();
        IsNear(small.GetPixel(100, 190), SKColors.Blue).Should().BeTrue();
        small.GetPixel(100, 50).Alpha.Should().Be(255);
        Directory.GetFileSystemEntries(_fixture.Root).Should().Equal([path], "nothing is written beside the file");
    }

    [Theory]
    [InlineData("words.mp4", "this is no video")]
    [InlineData("empty.mp4", "")]
    [InlineData("gone.mp4", null)]
    public void AFileWithoutAPicture_HasNone(string name, string? content)
    {
        if (content is not null) _fixture.Write(name, content);

        _windows.Read(_fixture.PathOf(name), 480).Should().BeNull("an icon is no picture of the video");
    }

    private static bool IsNear(SKColor color, SKColor expected) =>
        Math.Abs(color.Red - expected.Red) < 40 && Math.Abs(color.Green - expected.Green) < 40 && Math.Abs(color.Blue - expected.Blue) < 40;
}
