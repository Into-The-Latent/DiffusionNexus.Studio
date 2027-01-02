using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Services.Engine;
using DiffusionNexus.Studio.Engine;
using FluentAssertions;
using SkiaSharp;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Engine;

public sealed class EnginePicturesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("dn-studio-engine-pictures ü ").FullName;
    private readonly EnginePictures _pictures = new();

    // A virus scanner looks at a picture that was just written.
    public void Dispose() => AtomicFile.Patiently(() => Directory.Delete(_folder, recursive: true), attempts: 100);

    [Fact]
    public async Task A_large_picture_gets_small_and_the_right_way_up()
    {
        // The camera was held upright: the pixels lie on their side. What is left in the file is at the top of the picture.
        var media = Jpeg(3000, 1000, orientation: 6);

        using var copy = await CopyAsync(media);

        (copy!.Width, copy.Height).Should().Be((427, 1280));
        copy.GetPixel(200, 100).Red.Should().BeGreaterThan(200);
        copy.GetPixel(200, 1180).Blue.Should().BeGreaterThan(200);
    }

    [Fact]
    public async Task A_small_one_keeps_its_size()
    {
        using var copy = await CopyAsync(Jpeg(640, 400));

        (copy!.Width, copy.Height).Should().Be((640, 400));
    }

    [Fact]
    public async Task What_is_see_through_is_white()
    {
        using var clear = new SKBitmap(new SKImageInfo(20, 20, SKImageInfo.PlatformColorType, SKAlphaType.Premul));
        clear.Erase(SKColors.Transparent);

        using var copy = await CopyAsync(Save(clear, "clear.png", SKEncodedImageFormat.Png));

        copy!.GetPixel(10, 10).Should().Be(SKColors.White);
    }

    [Fact]
    public async Task The_picture_itself_is_only_read()
    {
        var media = Jpeg(640, 400);
        var before = File.ReadAllBytes(media.Path);

        // The user may even delete it meanwhile, so nothing is locked.
        using (new FileStream(media.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete)) (await CopyAsync(media))!.Dispose();

        File.ReadAllBytes(media.Path).Should().Equal(before);
    }

    [Theory]
    [InlineData("")]
    [InlineData("no picture")]
    public async Task What_is_no_picture_is_said(string content)
    {
        var path = Path.Combine(_folder, "broken.png");
        File.WriteAllText(path, content);

        (await CopyAsync(Media(path))).Should().BeNull();
        File.Exists(Path.Combine(_folder, "copy.png")).Should().BeFalse();
    }

    // A full disk says the same: the picture is fine, and every other one would fail as well.
    [Fact]
    public async Task A_copy_that_cannot_be_written_is_no_fault_of_the_picture()
    {
        var copying = () => _pictures.CopyAsync(Jpeg(64, 40), Path.Combine(_folder, "not there", "copy.png"), 1280, default);

        var thrown = (await copying.Should().ThrowAsync<EngineProblemException>()).Which;
        thrown.Message.Should().Be("Studio cannot write into its own folder for the engine's pictures. Is the disk full?");
        thrown.Detail.Should().Contain("not there");
    }

    [Fact]
    public async Task A_name_with_an_emoji_is_no_problem()
    {
        var media = Jpeg(64, 40);
        var path = Path.Combine(_folder, "Kätzchen 🐱 👩‍🚀.jpg");
        File.Move(media.Path, path);

        using var copy = await CopyAsync(Media(path));

        copy.Should().NotBeNull();
    }

    [Fact]
    public async Task A_video_is_none() => (await CopyAsync(Jpeg(64, 40) with { IsVideo = true })).Should().BeNull();

    private async Task<SKBitmap?> CopyAsync(DatasetMedia media)
    {
        var target = Path.Combine(_folder, "copy.png");
        return await _pictures.CopyAsync(media, target, 1280, default) ? SKBitmap.Decode(target) : null;
    }

    private static DatasetMedia Media(string path) => new(Path.GetFileName(path), path, false, 1, DateTime.UtcNow, null);

    // Left half red, right half blue.
    private DatasetMedia Jpeg(int width, int height, byte orientation = 1)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        using (var blue = new SKPaint { Color = SKColors.Blue })
        {
            canvas.Clear(SKColors.Red);
            canvas.DrawRect(width / 2f, 0, width / 2f, height, blue);
        }

        var media = Save(bitmap, "photo.jpg", SKEncodedImageFormat.Jpeg);
        var jpeg = File.ReadAllBytes(media.Path);
        byte[] exif =
        [
            0xFF, 0xE1, 0x00, 0x22, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0, (byte)'I', (byte)'I', 0x2A, 0, 8, 0, 0, 0,
            1, 0, 0x12, 0x01, 3, 0, 1, 0, 0, 0, orientation, 0, 0, 0, 0, 0, 0, 0
        ];
        File.WriteAllBytes(media.Path, [.. jpeg[..2], .. exif, .. jpeg[2..]]);
        return media;
    }

    private DatasetMedia Save(SKBitmap bitmap, string name, SKEncodedImageFormat format)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 95);
        var path = Path.Combine(_folder, name);
        using (var file = File.Create(path)) data.SaveTo(file);
        return Media(path);
    }
}
