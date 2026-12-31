using DiffusionNexus.Studio.Electron.Services.Datasets;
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

    // A trainer would learn the missing part as black.
    [Theory]
    [InlineData(0), InlineData(3), InlineData(56)]
    public void NoWholePicture_IsRefused(int bytes) =>
        FluentActions.Invoking(() => Make(Bmp[..bytes])).Should().Throw<InvalidDataException>().Which.Message.Should().EndWith(".");
}
