using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using SkiaSharp;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets;

/// <summary>A PNG in place of a picture trainers do not read (#142).</summary>
public sealed class SkiaPngMakerTests : IDisposable
{
    // One transparent pixel.
    private const string Gif = "R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7";

    // Two pixels, red and blue: the two headers, then the row as blue, green, red.
    private static readonly byte[] Bmp =
    [
        0x42, 0x4D, 62, 0, 0, 0, 0, 0, 0, 0, 54, 0, 0, 0, 40, 0, 0, 0, 2, 0, 0, 0, 1, 0, 0, 0, 1, 0, 24, 0, 0, 0, 0, 0, 8, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 255, 255, 0, 0, 0, 0
    ];

    private readonly string _file = Path.Combine(Path.GetTempPath(), "dn-studio-png-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => File.Delete(_file);

    private byte[] Make(byte[] picture)
    {
        File.WriteAllBytes(_file, picture);
        using var png = new MemoryStream();
        new SkiaPngMaker().Make(_file, png);
        return png.ToArray();
    }

    private static SKBitmap Read(byte[] png)
    {
        png.Take(4).Should().Equal(0x89, 0x50, 0x4E, 0x47);
        return SKBitmap.Decode(png);
    }

    [Fact]
    public void ABmp_KeepsItsPixels()
    {
        using var made = Read(Make(Bmp));

        (made.Width, made.Height).Should().Be((2, 1));
        made.GetPixel(0, 0).Should().Be(SKColors.Red);
        made.GetPixel(1, 0).Should().Be(SKColors.Blue);
    }

    [Fact]
    public void WhatIsTransparent_BecomesWhite()
    {
        using var made = Read(Make(Convert.FromBase64String(Gif)));

        made.GetPixel(0, 0).Should().Be(SKColors.White);
    }

    // A photo that somebody renamed. The PNG cannot say how to turn it.
    [Fact]
    public void APhotoUnderAnotherEnding_IsTurnedTheRightWayUp()
    {
        using var fixture = new GalleryFixture();

        using var made = Read(Make(File.ReadAllBytes(fixture.TurnedPhoto("photo.jpg", 40, 20, SKColors.Red, SKColors.Blue))));

        (made.Width, made.Height).Should().Be((20, 40));
        (made.GetPixel(10, 4).Red > 200, made.GetPixel(10, 36).Blue > 200).Should().Be((true, true));
    }

    // A tiny file that says 65,535 x 65,535: the bitmap for it cannot be had, and the window has to outlive that.
    [Fact]
    public void WhatThereIsNoMemoryFor_IsRefused()
    {
        var huge = Convert.FromBase64String(Gif);
        foreach (var at in new[] { 6, 7, 8, 9, 32, 33, 34, 35 }) huge[at] = 0xFF;

        FluentActions.Invoking(() => Make(huge)).Should().Throw<InvalidDataException>().Which.Message.Should().EndWith(".");
    }

    // Some programs write a header with transparency and leave it at 0 everywhere: what they mean is the picture.
    [Theory]
    [InlineData(0, 0, 255, 0, 0)]
    [InlineData(0, 255, 255, 255, 255)]
    [InlineData(255, 255, 255, 0, 0)]
    public void ABmpWithTransparency_IsWhiteOnlyWhereItIsMeant(byte alphaOfRed, byte alphaOfBlue, byte red, byte green, byte blue)
    {
        using var made = Read(Make(WithAlpha(alphaOfRed, alphaOfBlue)));

        made.GetPixel(0, 0).Should().Be(new SKColor(red, green, blue));
        made.GetPixel(1, 0).Should().Be(SKColors.Blue);
    }

    /// <summary>The same two pixels with the newer header (V4), whose masks name a byte of transparency.</summary>
    private static byte[] WithAlpha(byte red, byte blue)
    {
        var file = new byte[14 + 108 + 8];
        (file[0], file[1], file[2], file[10], file[14], file[18], file[22], file[26], file[28], file[30], file[34]) = (0x42, 0x4D, (byte)file.Length, 122, 108, 2, 1, 1, 32, 3, 8);
        (file[56], file[59], file[62], file[69]) = (0xFF, 0xFF, 0xFF, 0xFF);
        "BGRs"u8.CopyTo(file.AsSpan(70));
        new byte[] { 0, 0, 255, red, 255, 0, 0, blue }.CopyTo(file, 122);
        return file;
    }

    // A trainer would learn the missing part as black.
    [Theory]
    [InlineData(0), InlineData(3), InlineData(56)]
    public void NoWholePicture_IsRefused(int bytes) =>
        FluentActions.Invoking(() => Make(Bmp[..bytes])).Should().Throw<InvalidDataException>().Which.Message.Should().EndWith(".");
}
