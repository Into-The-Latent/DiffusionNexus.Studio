using System.Data.Common;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Data.Store.Entities;
using DiffusionNexus.Studio.Data.Tests.Support;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Data.Tests.Library;

/// <summary>
/// The copies of the cards' pictures (#51): which pictures lack one (<see cref="ILoraLibrary.GetCardPicturesWithoutCopyAsync"/>), how one is kept
/// and how a failure is noted. Against a temp Studio database and a temp thumbnail folder; the LoRA files are made up under <c>X:\Fixture\</c>.
/// </summary>
public class LoraLibraryPictureCopyTests : IAsyncLifetime
{
    private const string Loras = @"X:\Fixture\Loras";

    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4];

    private static readonly PreviewPictureType JpegType = PreviewPictureType.Of(Jpeg)!;

    private readonly TempDir _dir = new();
    private StudioTestDb _studio = null!;

    private DatabaseStatus _status = DatabaseStatus.Ready;

    private string Thumbnails => _dir.File("thumbnails");

    public async Task InitializeAsync() => _studio = await StudioTestDb.CreateAsync(_dir.File("studio.db"));

    public Task DisposeAsync()
    {
        _dir.Dispose();
        return Task.CompletedTask;
    }

    /// <param name="db">Null: the test's database without anything between.</param>
    private LoraLibrary Library(StudioTestDb? db = null)
    {
        var settings = new Mock<IStudioSettingsStore>(MockBehavior.Strict);
        settings.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SettingsLoad(
                new StudioSettings(UpdateChannel.Stable, Imported: ImportedSettings.None with { LoraFolders = [new(Loras, true)] }), WasReset: false));
        var database = new Mock<IStudioDatabase>();
        database.SetupGet(d => d.Status).Returns(() => _status);
        database.SetupGet(d => d.Error).Returns("the file is locked");

        // Every LoRA file is gone from a drive that is there: what the missing-files cleanup removes.
        return new LoraLibrary(
            db ?? _studio,
            new StudioDataOptions(_studio.File, Thumbnails),
            settings.Object,
            database.Object,
            new LibraryDisk { RootReachable = _ => true, FileExists = _ => false, DirectoryExists = _ => true, IsBrokenLink = _ => false });
    }

    private static LoraPictureInfo Picture(string name, NsfwLevel level = NsfwLevel.PG, bool isVideo = false) =>
        new() { Url = $"https://image.civitai.com/x/{name}", Width = 768, Height = 1152, NsfwLevel = level, IsVideo = isVideo };

    /// <summary>A LoRA of its own page with one version, arrived in the LoRA folder.</summary>
    private static LoraToAdd Lora(int page, string folder, params LoraPictureInfo[] pictures) => Version(page, page * 10, folder, pictures);

    private static LoraToAdd Version(int page, int version, string folder, params LoraPictureInfo[] pictures) => new(
        new LoraModelInfo { CivitaiModelId = page, Name = $"LoRA {page}", Type = "LORA", Tags = [] },
        new LoraVersionInfo { CivitaiVersionId = version, Name = $"v{version}", PublishedAt = T0.AddDays(version), TriggerWords = [], Pictures = pictures },
        new LoraFileInfo { Name = $"{version}.safetensors", Sha256 = $"{version:x8}", LocalPath = Path.Combine(folder, $"{version}.safetensors") });

    private async Task<T> ReadAsync<T>(Func<StudioDbContext, Task<T>> read)
    {
        await using var ctx = _studio.CreateDbContext();
        return await read(ctx);
    }

    private Task<ModelImage> RowAsync(int pictureId) => ReadAsync(ctx => ctx.ModelImages.SingleAsync(i => i.Id == pictureId));

    private string[] StoredFiles() => Directory.Exists(Thumbnails) ? Directory.GetFiles(Thumbnails) : [];

    // ---- which pictures have no copy ----

    // Within one version only a video can be the safe picture beside another one the card shows: a safe still is the card's own picture too.
    [Fact]
    public async Task WithoutCopy_ListsTheCardsPictureAndItsSafePicture()
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(100, Loras, Picture("nsfw.jpeg", NsfwLevel.X), Picture("safe.mp4", isVideo: true)));

        var card = (await library.GetCardsAsync()).Single();
        card.SafePictureId.Should().NotBe(card.PictureId);
        (await library.GetCardPicturesWithoutCopyAsync()).Select(p => p.PictureId).Should().BeEquivalentTo([card.PictureId!.Value, card.SafePictureId!.Value]);
    }

    [Fact]
    public async Task WithoutCopy_ListsTheSafePictureOfAnOlderVersion()
    {
        var library = Library();
        await library.AddDownloadedAsync(Version(100, 1001, Loras, Picture("old-safe.jpeg")));
        await library.AddDownloadedAsync(Version(100, 1002, Loras, Picture("new-nsfw.jpeg", NsfwLevel.X)));

        (await library.GetCardPicturesWithoutCopyAsync()).Select(p => p.Url).Should().Equal(
            "https://image.civitai.com/x/new-nsfw.jpeg", "https://image.civitai.com/x/old-safe.jpeg");
    }

    [Fact]
    public async Task WithoutCopy_ListsAPictureThatIsBothOnce()
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(100, Loras, Picture("nsfw.jpeg", NsfwLevel.X), Picture("safe.jpeg")));

        var card = (await library.GetCardsAsync()).Single();
        card.SafePictureId.Should().Be(card.PictureId);
        (await library.GetCardPicturesWithoutCopyAsync()).Should().Equal(
            new PictureWithoutCopy(card.PictureId!.Value, "https://image.civitai.com/x/safe.jpeg", IsVideo: false));
    }

    [Fact]
    public async Task WithoutCopy_LeavesOutOtherPicturesOfTheVersion()
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(100, Loras, [.. Enumerable.Range(1, 5).Select(i => Picture($"{i}.jpeg"))]));

        (await library.GetCardPicturesWithoutCopyAsync()).Select(p => p.Url).Should().Equal("https://image.civitai.com/x/1.jpeg");
    }

    [Fact]
    public async Task WithoutCopy_LeavesOutAPictureThatHasACopy()
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(100, Loras, Picture("a.jpeg")));
        await library.AddDownloadedAsync(Lora(200, Loras, Picture("b.jpeg")));
        var both = await library.GetCardPicturesWithoutCopyAsync();

        (await library.SavePictureCopyAsync(both[0], Jpeg, JpegType)).Should().BeTrue();

        (await library.GetCardPicturesWithoutCopyAsync()).Should().Equal(both[1]);
    }

    [Fact]
    public async Task WithoutCopy_LeavesOutALoraOutsideTheEnabledFolders()
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(100, @"X:\Fixture\Elsewhere", Picture("a.jpeg")));

        (await library.GetCardPicturesWithoutCopyAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task WithoutCopy_LeavesOutAPictureWithoutAWebAddress()
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(100, Loras, new LoraPictureInfo { Url = "file:///X:/Fixture/Loras/a.preview.png", NsfwLevel = NsfwLevel.PG }));

        (await library.GetCardsAsync()).Single().PictureId.Should().NotBeNull();
        (await library.GetCardPicturesWithoutCopyAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task WithoutCopy_AreNewestFirst()
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(200, Loras, Picture("first.jpeg")));
        await library.AddDownloadedAsync(Lora(100, Loras, Picture("second.jpeg")));

        (await library.GetCardPicturesWithoutCopyAsync()).Select(p => p.Url).Should().Equal(
            "https://image.civitai.com/x/second.jpeg", "https://image.civitai.com/x/first.jpeg");
    }

    [Fact]
    public async Task WithoutCopy_LeavesOutAFailureOfTheLast30Days()
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(100, Loras, Picture("a.jpeg")));
        await library.NotePictureCopyFailedAsync((await library.GetCardPicturesWithoutCopyAsync()).Single(), PictureCopyFailure.Gone);

        (await library.GetCardPicturesWithoutCopyAsync()).Should().BeEmpty();

        await SetAttemptedAsync(DateTimeOffset.UtcNow.AddDays(-29));
        (await library.GetCardPicturesWithoutCopyAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task WithoutCopy_ListsAFailureOlderThan30DaysAgain()
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(100, Loras, Picture("a.jpeg")));
        var picture = (await library.GetCardPicturesWithoutCopyAsync()).Single();
        await library.NotePictureCopyFailedAsync(picture, PictureCopyFailure.Gone);

        await SetAttemptedAsync(DateTimeOffset.UtcNow.AddDays(-31));
        (await library.GetCardPicturesWithoutCopyAsync()).Should().Equal(picture with { FailedBefore = true });

        // A failure of the old app that carries no date.
        await SetAttemptedAsync(null);
        (await library.GetCardPicturesWithoutCopyAsync()).Should().Equal(picture with { FailedBefore = true });
    }

    // It may have been the surroundings: a filter, a block page, a server that is ill.
    [Theory]
    [InlineData(PictureCopyFailure.Refused)]
    [InlineData(PictureCopyFailure.NotNow)]
    [InlineData(PictureCopyFailure.NotAPicture)]
    public async Task WithoutCopy_ListsAFailureThatMayPassAgainAfterADay_NotBefore(string word)
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(100, Loras, Picture("a.jpeg")));
        var picture = (await library.GetCardPicturesWithoutCopyAsync()).Single();
        await library.NotePictureCopyFailedAsync(picture, word);

        await SetAttemptedAsync(DateTimeOffset.UtcNow.AddHours(-23));
        (await library.GetCardPicturesWithoutCopyAsync()).Should().BeEmpty();

        await SetAttemptedAsync(DateTimeOffset.UtcNow.AddHours(-25));
        (await library.GetCardPicturesWithoutCopyAsync()).Should().Equal(picture with { FailedBefore = true });
    }

    // The PC's clock was ahead when the failure was noted: the picture must not wait until that day has come and gone.
    [Fact]
    public async Task WithoutCopy_ListsADateInTheFutureAsDue()
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(100, Loras, Picture("a.jpeg")));
        await library.NotePictureCopyFailedAsync((await library.GetCardPicturesWithoutCopyAsync()).Single(), PictureCopyFailure.Gone);

        await SetAttemptedAsync(DateTimeOffset.UtcNow.AddYears(1));

        (await library.GetCardPicturesWithoutCopyAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task WithoutCopy_SaysWhatFailedBefore()
    {
        var library = Library();
        foreach (var page in new[] { 1, 2, 3 }) await library.AddDownloadedAsync(Lora(page, Loras, Picture($"{page}.jpeg")));
        await SetFailedAsync("2.jpeg", PictureCopyFailure.NotNow, DateTimeOffset.UtcNow.AddDays(-2));
        await SetFailedAsync("1.jpeg", "a word of the old app", DateTimeOffset.UtcNow.AddDays(-90));

        (await library.GetCardPicturesWithoutCopyAsync()).Select(p => (Path.GetFileName(p.Url), p.FailedBefore)).Should().Equal(
            ("3.jpeg", false), ("1.jpeg", true), ("2.jpeg", true));
    }

    // The mark says something about the list, not which row it is.
    [Fact]
    public async Task Save_AfterAFailure_FindsTheRow()
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(100, Loras, Picture("a.jpeg")));
        await SetFailedAsync("a.jpeg", PictureCopyFailure.NotNow, DateTimeOffset.UtcNow.AddDays(-2));
        var picture = (await library.GetCardPicturesWithoutCopyAsync()).Single();

        (await library.SavePictureCopyAsync(picture, Jpeg, JpegType)).Should().BeTrue();

        (await RowAsync(picture.PictureId)).ThumbnailFailure.Should().BeNull();
    }

    // A picture that fails every time is tried after all the others, so it keeps nothing behind it.
    [Fact]
    public async Task WithoutCopy_PutsTheOnesThatFailedLast_TheOldestTryFirst()
    {
        var library = Library();
        foreach (var page in new[] { 1, 2, 3, 4, 5, 6 }) await library.AddDownloadedAsync(Lora(page, Loras, Picture($"{page}.jpeg")));
        var now = DateTimeOffset.UtcNow;
        await SetFailedAsync("6.jpeg", PictureCopyFailure.Refused, now.AddDays(-2));
        await SetFailedAsync("5.jpeg", PictureCopyFailure.Gone, now.AddDays(-40));
        await SetFailedAsync("4.jpeg", PictureCopyFailure.NotNow, now.AddDays(-3));
        await SetFailedAsync("2.jpeg", "a word of the old app", null);

        (await library.GetCardPicturesWithoutCopyAsync()).Select(p => Path.GetFileName(p.Url)).Should().Equal(
            "3.jpeg", "1.jpeg", "2.jpeg", "5.jpeg", "4.jpeg", "6.jpeg");
    }

    private async Task SetFailedAsync(string name, string word, DateTimeOffset? at)
    {
        await using var ctx = _studio.CreateDbContext();
        var row = await ctx.ModelImages.SingleAsync(i => i.Url == $"https://image.civitai.com/x/{name}");
        (row.ThumbnailFailure, row.ThumbnailAttemptedAt) = (word, at);
        await ctx.SaveChangesAsync();
    }

    private async Task SetAttemptedAsync(DateTimeOffset? at)
    {
        await using var ctx = _studio.CreateDbContext();
        (await ctx.ModelImages.SingleAsync()).ThumbnailAttemptedAt = at;
        await ctx.SaveChangesAsync();
    }

    [Fact]
    public async Task WithoutCopy_SaysWhatIsAVideo()
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(100, Loras, Picture("still.jpeg")));
        await library.AddDownloadedAsync(Lora(200, Loras, Picture("clip.mp4", isVideo: true)));

        (await library.GetCardPicturesWithoutCopyAsync()).Select(p => (p.Url, p.IsVideo)).Should().Equal(
            ("https://image.civitai.com/x/clip.mp4", true), ("https://image.civitai.com/x/still.jpeg", false));
    }

    // ---- keeping one ----

    [Fact]
    public async Task Save_WritesTheFile_AndThePictureSourceNamesIt()
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(100, Loras, Picture("a.jpeg")));
        var picture = (await library.GetCardPicturesWithoutCopyAsync()).Single();

        (await library.SavePictureCopyAsync(picture, Jpeg, JpegType)).Should().BeTrue();

        var path = (await library.GetPictureSourceAsync(picture.PictureId))!.ThumbnailFilePath!;
        Path.GetDirectoryName(path).Should().Be(Thumbnails);
        Path.GetFileName(path).Should().MatchRegex("^[0-9a-f]{32}[.]jpg$");
        (await File.ReadAllBytesAsync(path)).Should().Equal(Jpeg);
        StoredFiles().Should().Equal(path);
        (await library.GetCardsAsync()).Single().PictureVersion.Should().Be(Path.GetFileNameWithoutExtension(path));

        var row = await RowAsync(picture.PictureId);
        row.ThumbnailMimeType.Should().Be("image/jpeg");
        row.ThumbnailAttemptedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        row.ThumbnailFailure.Should().BeNull();
    }

    [Fact]
    public async Task Save_ForARowThatChangedMeanwhile_StoresNothing_AndLeavesNoFile()
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(100, Loras, Picture("a.jpeg")));
        var picture = (await library.GetCardPicturesWithoutCopyAsync()).Single();

        // The row went.
        (await library.SavePictureCopyAsync(picture with { PictureId = picture.PictureId + 1 }, Jpeg, JpegType)).Should().BeFalse();
        StoredFiles().Should().BeEmpty();

        // Its id is another picture's by now.
        (await library.SavePictureCopyAsync(picture with { Url = "https://image.civitai.com/x/other.jpeg" }, Jpeg, JpegType)).Should().BeFalse();
        StoredFiles().Should().BeEmpty();
        (await RowAsync(picture.PictureId)).ThumbnailFile.Should().BeNull();

        // It has a copy already: that one stays.
        (await library.SavePictureCopyAsync(picture, Jpeg, JpegType)).Should().BeTrue();
        var first = StoredFiles().Single();
        (await library.SavePictureCopyAsync(picture, Jpeg, JpegType)).Should().BeFalse();
        StoredFiles().Should().Equal(first);
        (await RowAsync(picture.PictureId)).ThumbnailFile.Should().Be(Path.GetFileName(first));
    }

    [Fact]
    public async Task Save_ThatCannotWriteTheRow_LeavesNoFile()
    {
        await Library().AddDownloadedAsync(Lora(100, Loras, Picture("a.jpeg")));
        var picture = (await Library().GetCardPicturesWithoutCopyAsync()).Single();
        var broken = new NoUpdates(() => StoredFiles().Length);

        var act = () => Library(new StudioTestDb(_studio.File, broken)).SavePictureCopyAsync(picture, Jpeg, JpegType);

        await act.Should().ThrowAsync<TimeoutException>();
        broken.FilesThen.Should().Be(1, "the file is written before the row names it");
        StoredFiles().Should().BeEmpty();
        (await RowAsync(picture.PictureId)).ThumbnailFile.Should().BeNull();
    }

    private sealed class NoUpdates(Func<int> files) : DbCommandInterceptor
    {
        public int FilesThen { get; private set; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!command.CommandText.StartsWith("UPDATE", StringComparison.Ordinal)) return ValueTask.FromResult(result);

            FilesThen = files();
            throw new TimeoutException("the library is busy");
        }
    }

    [Fact]
    public async Task Save_ClearsAFailureNotedBefore()
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(100, Loras, Picture("a.jpeg")));
        var picture = (await library.GetCardPicturesWithoutCopyAsync()).Single();
        await library.NotePictureCopyFailedAsync(picture, PictureCopyFailure.TooLarge);

        (await library.SavePictureCopyAsync(picture, Jpeg, JpegType)).Should().BeTrue();

        (await RowAsync(picture.PictureId)).ThumbnailFailure.Should().BeNull();
    }

    // ---- noting a failure ----

    [Fact]
    public async Task NoteFailed_SetsTheWordAndTheDate()
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(100, Loras, Picture("a.jpeg")));
        var picture = (await library.GetCardPicturesWithoutCopyAsync()).Single();

        // Another picture's failure is not this one's.
        await library.NotePictureCopyFailedAsync(picture with { Url = "https://image.civitai.com/x/other.jpeg" }, PictureCopyFailure.Gone);
        (await RowAsync(picture.PictureId)).ThumbnailFailure.Should().BeNull();

        await library.NotePictureCopyFailedAsync(picture, PictureCopyFailure.NotAPicture);
        var row = await RowAsync(picture.PictureId);
        row.ThumbnailFailure.Should().Be("not-a-picture");
        row.ThumbnailAttemptedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        row.ThumbnailFile.Should().BeNull();

        // The column holds 30 characters.
        await library.NotePictureCopyFailedAsync(picture, new string('x', 31));
        (await RowAsync(picture.PictureId)).ThumbnailFailure.Should().Be(new string('x', 30));
    }

    [Fact]
    public async Task NoteFailed_OnARowWithACopy_ChangesNothing()
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(100, Loras, Picture("a.jpeg")));
        var picture = (await library.GetCardPicturesWithoutCopyAsync()).Single();
        await library.SavePictureCopyAsync(picture, Jpeg, JpegType);
        var before = await RowAsync(picture.PictureId);

        await library.NotePictureCopyFailedAsync(picture, PictureCopyFailure.Gone);

        (await RowAsync(picture.PictureId)).Should().BeEquivalentTo(before);
    }

    // ---- what all of them keep to ----

    // Raised, it would start the next pass for ever.
    [Fact]
    public async Task Save_RaisesNoCardsChanged()
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(100, Loras, Picture("a.jpeg")));
        var picture = (await library.GetCardPicturesWithoutCopyAsync()).Single();
        var raised = 0;
        library.CardsChanged += () => raised++;

        await library.SavePictureCopyAsync(picture, Jpeg, JpegType);

        raised.Should().Be(0);
    }

    [Fact]
    public async Task NoteFailed_RaisesNoCardsChanged()
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(100, Loras, Picture("a.jpeg")));
        var picture = (await library.GetCardPicturesWithoutCopyAsync()).Single();
        var raised = 0;
        library.CardsChanged += () => raised++;

        await library.NotePictureCopyFailedAsync(picture, PictureCopyFailure.Gone);

        raised.Should().Be(0);
    }

    [Theory]
    [InlineData(DatabaseStatus.NotInitialized)]
    [InlineData(DatabaseStatus.Opening)]
    [InlineData(DatabaseStatus.Unavailable)]
    public async Task WhileTheLibraryOpens_AllThreeThrowLibraryNotOpen(DatabaseStatus status)
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(100, Loras, Picture("a.jpeg")));
        var picture = (await library.GetCardPicturesWithoutCopyAsync()).Single();
        _status = status;

        await library.Invoking(l => l.GetCardPicturesWithoutCopyAsync()).Should().ThrowExactlyAsync<LibraryNotOpenException>();
        await library.Invoking(l => l.SavePictureCopyAsync(picture, Jpeg, JpegType)).Should().ThrowExactlyAsync<LibraryNotOpenException>();
        await library.Invoking(l => l.NotePictureCopyFailedAsync(picture, PictureCopyFailure.Gone)).Should().ThrowExactlyAsync<LibraryNotOpenException>();

        Directory.Exists(Thumbnails).Should().BeFalse();
        var row = await RowAsync(picture.PictureId);
        (row.ThumbnailFile, row.ThumbnailFailure).Should().Be((null, null));
    }

    [Fact]
    public async Task ACopy_GoesWithItsPicture_InTheMissingFilesCleanup()
    {
        var library = Library();
        await library.AddDownloadedAsync(Lora(100, Loras, Picture("a.jpeg")));
        await library.SavePictureCopyAsync((await library.GetCardPicturesWithoutCopyAsync()).Single(), Jpeg, JpegType);
        StoredFiles().Should().ContainSingle();

        var result = await library.RemoveMissingFilesAsync([await ReadAsync(ctx => ctx.ModelFiles.Select(f => f.Id).SingleAsync())]);

        result.Removed.Should().Be(1);
        StoredFiles().Should().BeEmpty();
    }
}
