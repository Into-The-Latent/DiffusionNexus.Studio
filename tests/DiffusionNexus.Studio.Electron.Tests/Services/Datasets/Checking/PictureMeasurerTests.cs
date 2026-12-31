using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Services.Datasets.Checking;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using SkiaSharp;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets.Checking;

/// <summary>What is measured of a file (#139), with the damages the limits were tried on.</summary>
public sealed class PictureMeasurerTests : IDisposable
{
    private readonly DatasetFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    [Fact]
    public void AnUndamagedPicture_PassesEveryLimit()
    {
        var m = Measure(MadePictures.Scene(1));

        (m.State, m.Width, m.Height, m.JpegQuality, m.IsEmpty).Should().Be((MeasureState.Measured, 768, 640, null, false));
        m.Sharpness.Should().BeGreaterThan(CheckRules.LeastSharpness * 1.5);
        m.Grid.Should().BeLessThan(1.02);
        double.Hypot(m.LightA, m.LightB).Should().BeLessThan(10);
    }

    [Fact]
    public void ABlurredPicture_IsSoft()
    {
        using var scene = MadePictures.Scene(1);
        Measure(MadePictures.Blurred(scene, 2)).Sharpness.Should().BeLessThan(CheckRules.LeastSharpness);
    }

    [Fact]
    public void AnEnlargedPicture_IsSoft()
    {
        using var scene = MadePictures.Scene(1);
        Measure(MadePictures.Enlarged(scene, 4)).Sharpness.Should().BeLessThan(CheckRules.LeastSharpness);
    }

    // Made pictures have more fine detail than most photos, and that hides the blocks: hence a quality below the ones the limit was tried on.
    [Fact]
    public void WhatAJpegDid_IsSeen_AlsoInAPng()
    {
        using var scene = MadePictures.Scene(1);
        Measure(MadePictures.ThroughJpeg(scene, 30)).Grid.Should().BeGreaterThan(CheckRules.JpegNoteGrid);
    }

    // Blocks too, but drawn that way: nothing at all changes inside them.
    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    public void PixelArt_IsNoJpegDamage(int times)
    {
        using var small = MadePictures.Scene(1, 96, 80);
        var large = small.Resize(small.Info.WithSize(96 * times, 80 * times), new SKSamplingOptions(SKFilterMode.Nearest));

        Measure(large).Grid.Should().BeLessThan(CheckRules.JpegNoteGrid);
    }

    // A quality that leaves whole blocks plain is damage all the same.
    [Fact]
    public void TheWorstJpeg_IsStillDamage()
    {
        using var scene = MadePictures.Scene(1);
        Measure(MadePictures.ThroughJpeg(scene, 8)).Grid.Should().BeGreaterThan(CheckRules.JpegLookGrid);
    }

    [Theory]
    [InlineData(50)]
    [InlineData(92)]
    public void AJpeg_SaysItsQuality(int quality)
    {
        var m = Of(MadePictures.Scene(1).Save(_fixture.PathOf("a.jpg"), SKEncodedImageFormat.Jpeg, quality)).Measure;
        m.JpegQuality.Should().BeInRange(quality - 3, quality + 3);
    }

    [Fact]
    public void AnOrangePicture_HasOrangeLight()
    {
        using var scene = MadePictures.Scene(1);
        var m = Measure(MadePictures.Tinted(scene, 1.25f, 1, 0.65f));

        m.LightA.Should().BeGreaterThan(10);
        m.LightB.Should().BeLessThan(-30);
    }

    [Fact]
    public void OneColour_IsEmpty() => Measure(MadePictures.Plain(SKColors.Teal)).IsEmpty.Should().BeTrue();

    // A trainer puts white behind it too.
    [Fact]
    public void WhatIsTransparent_CountsAsWhite()
    {
        var m = Measure(MadePictures.Plain(SKColors.Transparent));

        (m.IsEmpty, m.LightA, m.LightB).Should().Be((true, 0.0, 0.0));
    }

    [Fact]
    public void APictureTheCameraHeldSideways_IsMeasuredUpright()
    {
        // The orientation of a phone's picture: 6, a quarter turn.
        byte[] turn = [0xFF, 0xE1, 0, 34, .. "Exif\0\0"u8, .. "MM"u8, 0, 42, 0, 0, 0, 8, 0, 1, 1, 0x12, 0, 3, 0, 0, 0, 1, 0, 6, 0, 0, 0, 0, 0, 0];
        using var scene = MadePictures.Scene(1, 320, 200);
        var jpeg = MadePictures.Encoded(scene, SKEncodedImageFormat.Jpeg);
        var path = _fixture.PathOf("turned.jpg");
        File.WriteAllBytes(path, [.. jpeg[..2], .. turn, .. jpeg[2..]]);

        var measured = Of(path);

        (measured.Measure.Width, measured.Measure.Height).Should().Be((200, 320));
        (measured.Grey!.Width, measured.Grey.Height).Should().Be((120, 192));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3000, 2)]
    [InlineData(20, 20)]
    public void ATinyPicture_IsMeasured(int width, int height)
    {
        var m = Measure(MadePictures.Plain(SKColors.Red, width, height));
        (m.State, m.Width, m.Height, m.Sharpness).Should().Be((MeasureState.Measured, width, height, null));
    }

    [Fact]
    public void WhatIsNoPicture_IsUnreadable() =>
        Of(_fixture.Write("a.png", "this is no picture")).Measure.Should().Match<PictureMeasure>(m => m.State == MeasureState.Unreadable && m.Width == 0);

    [Fact]
    public void AnEmptyFile_IsUnreadable() => Of(_fixture.Write("a.png", "")).Measure.State.Should().Be(MeasureState.Unreadable);

    // A trainer refuses a file that is cut off, though a browser shows what is there.
    [Fact]
    public void AFileThatIsCutOff_IsUnreadable()
    {
        using var scene = MadePictures.Scene(1, 320, 200);
        var whole = MadePictures.Encoded(scene);
        File.WriteAllBytes(_fixture.PathOf("a.png"), whole[..(whole.Length / 2)]);

        Of(_fixture.PathOf("a.png")).Measure.State.Should().Be(MeasureState.Unreadable);
    }

    // The length of a chunk that leads behind the end of the file, or behind what a stream can hold.
    [Theory]
    [InlineData(0x1000u)]
    [InlineData(0x7FFFFFFFu)]
    [InlineData(0xC7C7C7C7u)]
    public void APngThatIsDamagedBehindItsHead_IsUnreadable(uint length)
    {
        using var scene = MadePictures.Scene(1, 320, 200);
        var file = MadePictures.Encoded(scene);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(33), length);
        file.AsSpan(37, 200).Fill(0xC7);
        File.WriteAllBytes(_fixture.PathOf("a.png"), file);

        Of(_fixture.PathOf("a.png")).Measure.State.Should().Be(MeasureState.Unreadable);
    }

    // It would take 14 GB. A trainer refuses it too.
    [Fact]
    public void APictureNoProgramCanHold_IsUnreadable()
    {
        using var scene = MadePictures.Scene(1, 320, 200);
        var file = MadePictures.Encoded(scene);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(16), 60_000);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(20), 60_000);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(29), Crc(file.AsSpan(12, 17)));
        File.WriteAllBytes(_fixture.PathOf("a.png"), file);

        Of(_fixture.PathOf("a.png")).Measure.State.Should().Be(MeasureState.Unreadable);
    }

    private static uint Crc(ReadOnlySpan<byte> bytes)
    {
        var crc = uint.MaxValue;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) == 1 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }

        return ~crc;
    }

    // An error is taken for a file that is in use: nobody would hear that it is damaged.
    [Theory]
    [InlineData(SKEncodedImageFormat.Png)]
    [InlineData(SKEncodedImageFormat.Jpeg)]
    [InlineData(SKEncodedImageFormat.Webp)]
    public void WhateverIsBrokenInAFile_IsNeverAnError(SKEncodedImageFormat format)
    {
        using var scene = MadePictures.Scene(1, 96, 80);
        var whole = File.ReadAllBytes(scene.Save(_fixture.PathOf("whole"), format, 90));
        var random = new Random(139);
        for (var i = 0; i < 400; i++)
        {
            var broken = whole.ToArray();
            var at = random.Next(i % 2 == 0 ? 80 : broken.Length);
            random.NextBytes(broken.AsSpan(at, Math.Min(random.Next(1, 32), broken.Length - at)));
            File.WriteAllBytes(_fixture.PathOf("a.png"), broken);

            var measure = () => Of(_fixture.PathOf("a.png"));

            measure.Should().NotThrow($"of number {i}, broken at {at}");
        }
    }

    [Fact]
    public void AMovingPicture_IsOnlySaidToMove()
    {
        // Two frames of one pixel.
        byte[] frame = [0x21, 0xF9, 4, 0, 10, 0, 0, 0, 0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x44, 1, 0];
        File.WriteAllBytes(_fixture.PathOf("a.gif"), [.. "GIF89a"u8, 1, 0, 1, 0, 0x80, 0, 0, 0, 0, 0, 255, 255, 255, .. frame, .. frame, 0x3B]);

        Of(_fixture.PathOf("a.gif")).Should().Match<Measured>(m => m.Measure.State == MeasureState.Animated && m.Grey == null);
    }

    [Fact]
    public void AFileInUse_IsNotCalledDamaged()
    {
        var path = MadePictures.Plain(SKColors.Red, 8, 8).Save(_fixture.PathOf("a.png"));
        var media = Media(path);
        using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);

        var measure = () => PictureMeasurer.Measure(media, default);
        measure.Should().Throw<IOException>();
    }

    private PictureMeasure Measure(SKBitmap picture) => Of(picture.Save(_fixture.PathOf("made.png"))).Measure;

    private static Measured Of(string path) => PictureMeasurer.Measure(Media(path), default);

    private static DatasetMedia Media(string path)
    {
        var file = new FileInfo(path);
        return new DatasetMedia(file.Name, path, false, file.Length, file.LastWriteTimeUtc, null);
    }
}
