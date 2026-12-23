using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Tests.Support;
using FluentAssertions;
using SkiaSharp;
using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Datasets;

/// <summary>The small previews: right way up, never bigger than the picture, and a broken file costs only itself.</summary>
public sealed class DatasetPreviewsTests : IDisposable
{
    private readonly DatasetFixture _fixture = new();
    private readonly DatasetPreviews _previews;

    public DatasetPreviewsTests() => _previews = new DatasetPreviews(_fixture.Previews);

    public void Dispose() => _fixture.Dispose();

    private DatasetMedia Media(string name) => _fixture.Content("set", 1).Items.Select(i => i.Media).Single(m => m.Name == name);

    private async Task<SKBitmap> Preview(string name)
    {
        var path = await _previews.GetAsync(Media(name));
        path.Should().NotBeNull();
        return SKBitmap.Decode(path);
    }

    [Theory]
    [InlineData(1200, 600, 480, 240)]
    [InlineData(300, 900, 160, 480)]
    [InlineData(100, 50, 100, 50)]
    [InlineData(5000, 2, 480, 1)]
    public async Task TheLongSideIs480_AndNothingIsEnlarged(int width, int height, int expectedWidth, int expectedHeight)
    {
        _fixture.Picture(@"set\V1\a.png", width, height);

        using var preview = await Preview("a.png");

        (preview.Width, preview.Height).Should().Be((expectedWidth, expectedHeight));
        _previews.Dimensions(Media("a.png")).Should().Be((width, height));
    }

    // Orientation 6: the camera was held upright, the pixels lie on their side. Left half red, right half blue.
    [Fact]
    public async Task APhotosStoredRotation_IsRespected()
    {
        using var bitmap = new SKBitmap(200, 100);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Red);
            using var blue = new SKPaint { Color = SKColors.Blue };
            canvas.DrawRect(100, 0, 100, 100, blue);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 95);
        var jpeg = data.ToArray();
        byte[] exif =
        [
            0xFF, 0xE1, 0x00, 0x22, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
            (byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, 6, 0, 0, 0, 0, 0, 0
        ];
        Directory.CreateDirectory(_fixture.PathOf("set", "V1"));
        File.WriteAllBytes(_fixture.PathOf("set", "V1", "photo.jpg"), [.. jpeg[..2], .. exif, .. jpeg[2..]]);

        using var preview = await Preview("photo.jpg");

        (preview.Width, preview.Height).Should().Be((100, 200));
        preview.GetPixel(50, 20).Red.Should().BeGreaterThan(200, "the left side of the pixels is the top of the photo");
        preview.GetPixel(50, 180).Blue.Should().BeGreaterThan(200);
        _previews.Dimensions(Media("photo.jpg")).Should().Be((100, 200));
    }

    // Rounds 2 and 3 of #74: Dimensions tries once, because the dataset viewer asks on every render; the Gallery's asks again.
    [Fact]
    public void AFailedRead_IsKeptForDimensions_AndTriedAgainByReadDimensions()
    {
        var path = _fixture.Picture(@"set\V1\a.png", 30, 10);
        var media = Media("a.png");

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            _previews.Dimensions(media).Should().BeNull();
            _previews.ReadDimensions(media).Should().Be(new PictureSize(null, WasRead: false));
        }

        _previews.Dimensions(media).Should().BeNull("one try per file");
        _previews.ReadDimensions(media).Should().Be(new PictureSize((30, 10), WasRead: true));
        _previews.Dimensions(media).Should().Be((30, 10), "an answer that came from the file is shared");
    }

    [Fact]
    public void AFileThatIsNoPicture_IsReadOnce()
    {
        var path = _fixture.Write(@"set\V1\words.png", "words");
        var media = Media("words.png");
        _previews.ReadDimensions(media).Should().Be(new PictureSize(null, WasRead: true));

        using var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);

        _previews.ReadDimensions(media).Should().Be(new PictureSize(null, WasRead: true), "the answer is kept");
    }

    [Fact]
    public async Task TransparencyStays()
    {
        _fixture.Picture(@"set\V1\a.png", 10, 10, SKColors.Transparent);

        using var preview = await Preview("a.png");

        preview.GetPixel(5, 5).Alpha.Should().Be(0);
    }

    [Fact]
    public async Task ABrokenFile_HasNoPreview()
    {
        _fixture.Write(@"set\V1\empty.png", "");
        _fixture.Write(@"set\V1\words.png", "this is no picture");

        (await _previews.GetAsync(Media("empty.png"))).Should().BeNull();
        (await _previews.GetAsync(Media("words.png"))).Should().BeNull();
        _previews.Dimensions(Media("words.png")).Should().BeNull();
    }

    [Fact]
    public async Task AFileThatIsGone_HasNoPreview()
    {
        _fixture.Picture(@"set\V1\a.png");
        var media = Media("a.png");
        File.Delete(media.Path);

        (await _previews.GetAsync(media)).Should().BeNull();
    }

    [Fact]
    public async Task AskedManyTimes_ItIsMadeOnce_AndAChangedFileGetsItsOwn()
    {
        var path = _fixture.Picture(@"set\V1\a.png", 20, 20);
        var media = Media("a.png");

        var paths = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => _previews.GetAsync(media)));
        paths.Distinct().Should().ContainSingle();
        _previews.Made.Should().Be(1);

        (await new DatasetPreviews(_fixture.Previews).GetAsync(media)).Should().Be(paths[0], "the file is still there after a restart");

        _fixture.Picture(@"set\V1\a.png", 40, 40);
        File.SetLastWriteTimeUtc(path, media.LastWriteUtc.AddSeconds(5));
        (await _previews.GetAsync(Media("a.png"))).Should().NotBe(paths[0]);
    }

    // It would be kept for good under the address of the file before it.
    [Fact]
    public async Task NoPreviewIsMade_OfAFileThatIsAnotherOneByNow()
    {
        _fixture.Picture(@"set\V1\a.png", 20, 20);
        var media = Media("a.png");
        _fixture.Picture(@"set\V1\a.png", 40, 40);

        (await _previews.GetAsync(media)).Should().BeNull();

        _previews.Made.Should().Be(0);
        (await _previews.GetAsync(Media("a.png"))).Should().NotBeNull();
    }

    [Fact]
    public async Task AVideo_ShowsTheOldAppsPreview()
    {
        _fixture.Write(@"set\V1\clip.mp4");
        (await _previews.GetAsync(Media("clip.mp4"))).Should().BeNull();

        _fixture.Picture(@"set\V1\.thumbnails\clip_thumb.webp", 8, 6);
        using var preview = await Preview("clip.mp4");
        (preview.Width, preview.Height).Should().Be((8, 6));
    }

    // #99: the start's line says "finished" either way.
    [Fact]
    public async Task Sweep_ThatFails_IsAWarningInTheLog()
    {
        var log = new DiffusionNexus.Studio.Tests.Support.TestLog();
        var held = Path.Combine(_fixture.Previews, "secret.webp");
        Directory.CreateDirectory(_fixture.Previews);
        File.WriteAllText(held, "x");
        File.SetLastWriteTimeUtc(held, DateTime.UtcNow.AddDays(-91));
        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None))
            await new DatasetPreviews(_fixture.Previews, log.For<DatasetPreviews>()).SweepAsync();

        log.Messages.Should().Equal("1 old preview could not be deleted.");
        log.Log.Lines[0].Detail.Should().StartWith(held + ": ");
        log.Log.Warnings.Should().Be(1);
        log.NoMessageHolds("secret");
    }

    [Fact]
    public async Task Sweep_OfAFolderThatCannotBeRead_IsAWarningInTheLog_AlsoForTheRecipes()
    {
        if (!OperatingSystem.IsWindows()) return;

        var log = new DiffusionNexus.Studio.Tests.Support.TestLog();
        var folder = Path.Combine(_fixture.Previews, "secret folder");
        Directory.CreateDirectory(folder);
        using var denied = DeniedFolder.Create(folder);
        if (denied is null) return;

        await new DatasetPreviews(folder, log.For<DatasetPreviews>()).SweepAsync();
        await new DiffusionNexus.Studio.Electron.Services.Recipes.RecipePreviews(new FakeRecipes(), folder, log.For<DiffusionNexus.Studio.Electron.Services.Recipes.RecipePreviews>()).SweepAsync();

        log.Log.Lines.Select(l => l.Source).Should().Equal(["DatasetPreviews", "RecipePreviews"], "whose folder it is");
        log.Messages.Should().Equal("The old previews could not be tidied.", "The old previews could not be tidied.");
        log.Log.Lines[0].Detail.Should().Contain("secret folder");
        log.NoMessageHolds("secret");
    }

    [Fact]
    public async Task Sweep_RemovesWhatNobodyUsed()
    {
        _fixture.Picture(@"set\V1\old.png");
        _fixture.Picture(@"set\V1\used.png", 5, 5);
        var old = await _previews.GetAsync(Media("old.png"));
        var used = await _previews.GetAsync(Media("used.png"));
        foreach (var file in new[] { old!, used! }) File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-91));
        await new DatasetPreviews(_fixture.Previews).GetAsync(Media("used.png"));

        await _previews.SweepAsync();

        (File.Exists(old), File.Exists(used)).Should().Be((false, true));
    }
}
