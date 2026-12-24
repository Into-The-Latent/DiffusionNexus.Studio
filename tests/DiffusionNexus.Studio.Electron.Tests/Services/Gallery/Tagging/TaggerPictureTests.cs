using DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using SkiaSharp;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Gallery.Tagging;

/// <summary>What the tagger's model gets to see of a picture (#82): the old app's tests of <c>ResizeAndPadToSquare</c>, ported, and the two differences.</summary>
public sealed class TaggerPictureTests : IDisposable
{
    private readonly GalleryFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private string Save(string name, int width, int height, SKColor color, SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        var path = Path.Combine(_fixture.Root, name);
        File.WriteAllBytes(path, DatasetFixture.Encode(width, height, color, format));
        return path;
    }

    private static bool IsRed(SKColor p) => p.Red > 200 && p.Green < 64 && p.Blue < 64;

    private static bool IsBlue(SKColor p) => p.Blue > 200 && p.Green < 64 && p.Red < 64;

    private static bool IsWhite(SKColor p) => p is { Red: > 250, Green: > 250, Blue: > 250 };

    private static int RedRows(SKBitmap square, int x) => Enumerable.Range(0, square.Height).Count(y => IsRed(square.GetPixel(x, y)));

    [Theory]
    [InlineData(100, 50, 16)]
    [InlineData(64, 64, 32)]
    [InlineData(4000, 50, 1)]
    [InlineData(4000, 64, 1)]
    [InlineData(8, 4, 16)] // Smaller than the square: made larger.
    public void ThePicture_FillsTheLongSide_InTheMiddleOfWhite(int width, int height, int rows)
    {
        using var square = TaggerPicture.Square(Save("a.png", width, height, SKColors.Red), 32);

        (square.Width, square.Height).Should().Be((32, 32));
        RedRows(square, 16).Should().Be(rows);
        IsRed(square.GetPixel(16, rows == 1 ? 15 : 16)).Should().BeTrue("it lies in the middle");
        if (rows < 32) (IsWhite(square.GetPixel(16, 0)), IsWhite(square.GetPixel(16, 31))).Should().Be((true, true));
    }

    [Fact]
    public void TheNumbers_AreBlueGreenRed_From0To255_RowByRow()
    {
        var path = Save("a.png", 4, 2, new SKColor(10, 20, 200));
        var numbers = new float[4 * 4 * 3];

        TaggerPicture.Read(path, 4, numbers);

        numbers[..12].Should().OnlyContain(n => n == 255, "the first row is padding");
        numbers[12..36].Chunk(3).Should().OnlyContain(p => p[0] == 200 && p[1] == 20 && p[2] == 10);
        numbers[36..].Should().OnlyContain(n => n == 255);
    }

    [Fact]
    public void WhatIsTransparent_IsWhite_AndColoursNothingBesideIt()
    {
        var path = Path.Combine(_fixture.Root, "a.png");
        using (var bitmap = new SKBitmap(new SKImageInfo(400, 400, SKColorType.Rgba8888, SKAlphaType.Unpremul)))
        {
            bitmap.Erase(new SKColor(0, 0, 0, 0));
            for (var y = 0; y < 400; y++)
                for (var x = 200; x < 400; x++) bitmap.SetPixel(x, y, SKColors.Red);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, data.ToArray());
        }

        using var square = TaggerPicture.Square(path, 32);

        IsWhite(square.GetPixel(4, 16)).Should().BeTrue();
        IsRed(square.GetPixel(28, 16)).Should().BeTrue();
        Enumerable.Range(0, 32).Select(x => square.GetPixel(x, 16)).Should().OnlyContain(p => p.Red > 200, "the black of what is transparent never shows");
    }

    // The old app took the pixels as they lie. Orientation 6: the left side of the pixels is the top of the photo.
    [Fact]
    public void APhotoThatWasTurned_IsSeenTheRightWayUp()
    {
        var path = _fixture.TurnedPhoto("photo.jpg", 200, 100, SKColors.Red, SKColors.Blue);

        using var square = TaggerPicture.Square(path, 32);

        IsRed(square.GetPixel(16, 4)).Should().BeTrue();
        IsBlue(square.GetPixel(16, 28)).Should().BeTrue();
        (IsWhite(square.GetPixel(1, 16)), IsWhite(square.GetPixel(30, 16))).Should().Be((true, true), "it is higher than it is wide");
    }

    // A JPEG this large is decoded at a fraction of its size.
    [Fact]
    public void ALargeJpeg_IsSeenWhole()
    {
        using var square = TaggerPicture.Square(_fixture.TurnedPhoto("photo.jpg", 3000, 1500, SKColors.Red, SKColors.Blue, orientation: 1), 32);

        (IsRed(square.GetPixel(2, 16)), IsBlue(square.GetPixel(29, 16)), IsWhite(square.GetPixel(16, 2))).Should().Be((true, true, true));
    }

    // Review round 1: Skia answers with the nearest size it has. The first of these was decoded at 750 × 500, 1.7 times the square.
    [Theory]
    [InlineData(6000, 4000, SKEncodedImageFormat.Jpeg, 1500)]
    [InlineData(4779, 3186, SKEncodedImageFormat.Jpeg, 1195)]
    [InlineData(4000, 6000, SKEncodedImageFormat.Jpeg, 1500)]
    [InlineData(7168, 100, SKEncodedImageFormat.Jpeg, 896)] // An eighth is exactly twice the square.
    [InlineData(6000, 4000, SKEncodedImageFormat.Webp, 1500)]
    [InlineData(1100, 800, SKEncodedImageFormat.Webp, 963)]
    [InlineData(800, 600, SKEncodedImageFormat.Jpeg, 800)] // Smaller than twice the square: in full.
    [InlineData(800, 600, SKEncodedImageFormat.Webp, 800)]
    [InlineData(400, 300, SKEncodedImageFormat.Jpeg, 400)]
    [InlineData(3000, 2000, SKEncodedImageFormat.Png, 3000)] // Has no smaller size.
    public void APicture_IsDecodedSmaller_OnlyWhenThatIsTwiceTheSquare(int width, int height, SKEncodedImageFormat format, int longSide)
    {
        var path = Save("a", width, height, SKColors.Red, format);
        using (var codec = SKCodec.Create(new MemoryStream(File.ReadAllBytes(path))))
        {
            var size = TaggerPicture.SizeToDecode(codec, 448);
            Math.Max(size.Width, size.Height).Should().Be(longSide);
        }

        // And what is decoded at that size is the whole picture.
        using var square = TaggerPicture.Square(path, 448);
        IsRed(square.GetPixel(224, 224)).Should().BeTrue();
        var (across, down) = width > height ? (447, 224) : (224, 447);
        (IsRed(square.GetPixel(across == 447 ? 2 : 224, down == 447 ? 2 : 224)), IsRed(square.GetPixel(across - 2, down - 2))).Should().Be((true, true));
    }

    [Fact]
    public void AFileThatIsNoPicture_IsSaid()
    {
        var path = Path.Combine(_fixture.Root, "a.png");
        File.WriteAllText(path, "words");

        ((Action)(() => TaggerPicture.Square(path, 32))).Should().Throw<InvalidDataException>();
        ((Action)(() => TaggerPicture.Square(path + ".gone", 32))).Should().Throw<IOException>();
    }
}
