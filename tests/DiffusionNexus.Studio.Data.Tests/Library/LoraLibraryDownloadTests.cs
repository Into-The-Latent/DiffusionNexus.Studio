using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Library;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Data.Store.Entities;
using DiffusionNexus.Studio.Data.Tests.Support;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Data.Tests.Library;

/// <summary>
/// The library's write side for downloads (<see cref="ILoraLibrary.AddDownloadedAsync"/>) and what it counts as installed
/// (<see cref="ILoraLibrary.GetInstalledAsync"/>), against a temp Studio database. Paths are made up under
/// <c>X:\Fixture\</c>: nothing here reads the disk.
/// </summary>
public class LoraLibraryDownloadTests : IAsyncLifetime
{
    private const string Loras = @"X:\Fixture\Loras";

    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private const string Hash = "5B4CD3D7DB3E13E2E8BD8418921EFD8E11C1F5559B43DC0BE78522FEE3F5FC5B";

    private readonly TempDir _dir = new();
    private StudioTestDb _studio = null!;

    /// <summary>The <c>loraFolders</c> setting the library reads.</summary>
    private IReadOnlyList<FolderSetting>? _folders = [new(Loras, true)];

    /// <summary>The library's state as the opening left it.</summary>
    private DatabaseStatus _status = DatabaseStatus.Ready;

    public async Task InitializeAsync() => _studio = await StudioTestDb.CreateAsync(_dir.File("studio.db"));

    public Task DisposeAsync()
    {
        _dir.Dispose();
        return Task.CompletedTask;
    }

    private LoraLibrary Library()
    {
        var settings = new Mock<IStudioSettingsStore>(MockBehavior.Strict);
        settings.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new SettingsLoad(
                new StudioSettings(UpdateChannel.Stable, Imported: ImportedSettings.None with { LoraFolders = _folders }), WasReset: false));
        var database = new Mock<IStudioDatabase>();
        database.SetupGet(d => d.Status).Returns(() => _status);
        database.SetupGet(d => d.Error).Returns("the file is locked");
        return new LoraLibrary(
            _studio,
            new StudioDataOptions(_studio.File, _dir.File("thumbnails")),
            settings.Object,
            database.Object,
            new LibraryDisk { RootReachable = _ => false });
    }

    /// <summary>A LoRA as a download hands it over: page 100, version 1001, a file in the LoRA folder.</summary>
    private static LoraToAdd Download(
        int modelId = 100,
        int versionId = 1001,
        string fileName = "toy_world.safetensors",
        string? sha256 = Hash,
        string? folder = Loras,
        bool isNsfw = false,
        string modelName = "Plastic Toy World") => new(
        new LoraModelInfo
        {
            CivitaiModelId = modelId,
            Name = modelName,
            Type = "LORA",
            IsNsfw = isNsfw,
            DescriptionHtml = "<p>Everything made of plastic.</p>",
            Creator = new LoraCreatorInfo("kestinek", "https://image.civitai.com/avatar.jpeg"),
            Tags = ["style", "Toy"],
        },
        new LoraVersionInfo
        {
            CivitaiVersionId = versionId,
            Name = $"v{versionId}",
            BaseModel = "Krea 2",
            PublishedAt = T0.AddDays(versionId % 100),
            DownloadUrl = $"https://civitai.com/api/download/models/{versionId}",
            TriggerWords = ["plastoy", "toy world"],
            Pictures =
            [
                new LoraPictureInfo { Url = $"https://image.civitai.com/x/{versionId}-1.jpeg", Width = 768, Height = 1152, NsfwLevel = NsfwLevel.PG, CivitaiImageId = versionId * 10L },
                new LoraPictureInfo { Url = $"https://image.civitai.com/x/{versionId}-2.mp4", Width = 512, Height = 512, NsfwLevel = NsfwLevel.R, IsVideo = true },
            ],
        },
        new LoraFileInfo
        {
            CivitaiFileId = versionId + 5000,
            Name = fileName,
            SizeBytes = 228_588_904,
            Sha256 = sha256,
            LocalPath = folder is null ? null : Path.Combine(folder, fileName),
        });

    private async Task<T> ReadAsync<T>(Func<StudioDbContext, Task<T>> read)
    {
        await using var ctx = _studio.CreateDbContext();
        return await read(ctx);
    }

    private Task<int[]> CountsAsync() => ReadAsync(async ctx => new[]
    {
        await ctx.Models.CountAsync(), await ctx.ModelVersions.CountAsync(), await ctx.ModelFiles.CountAsync(),
        await ctx.ModelImages.CountAsync(), await ctx.TriggerWords.CountAsync(), await ctx.Tags.CountAsync(),
        await ctx.Set<ModelTag>().CountAsync(), await ctx.Creators.CountAsync(),
    });

    // ---- AddDownloadedAsync ----

    [Fact]
    public async Task Add_ANewModel_GivesACard_WithPictureTriggerWordsAndTags()
    {
        var library = Library();

        await library.AddDownloadedAsync(Download());

        var card = (await library.GetCardsAsync()).Should().ContainSingle().Subject;
        card.Name.Should().Be("Plastic Toy World");
        card.CivitaiPageId.Should().Be(100);
        card.CivitaiVersionId.Should().Be(1001);
        card.FilePath.Should().Be(Path.Combine(Loras, "toy_world.safetensors"));
        card.BaseModels.Should().Equal("Krea 2");
        card.TriggerWords.Should().Equal("plastoy", "toy world");
        card.PictureId.Should().NotBeNull("the first still is the card's picture");
        card.SafePictureId.Should().Be(card.PictureId, "it is rated PG");
        card.Verdict.IsHidden.Should().BeFalse();

        var detail = (await library.GetDetailAsync(card))!;
        detail.Creator.Should().Be("kestinek");
        detail.Type.Should().Be("LORA");
        detail.Tags.Should().Equal("style", "Toy");
        detail.Versions.Should().ContainSingle().Which.Pictures.Should().HaveCount(2);

        // The conventions of the import: lower-case hash, Civitai as the source, a valid file checked just now.
        var file = await ReadAsync(ctx => ctx.ModelFiles.Include(f => f.ModelVersion).ThenInclude(v => v!.Model).SingleAsync());
        file.HashSHA256.Should().Be(Hash.ToLowerInvariant());
        file.CivitaiId.Should().Be(6001);
        file.FileSizeBytes.Should().Be(228_588_904);
        file.IsLocalFileValid.Should().BeTrue();
        file.LocalFileVerifiedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        file.IsPrimary.Should().BeTrue();
        file.Format.Should().Be(FileFormat.SafeTensor);
        file.ModelVersion!.CivitaiId.Should().Be(1001);
        file.ModelVersion.DownloadUrl.Should().Be("https://civitai.com/api/download/models/1001");
        file.ModelVersion.Model!.CivitaiId.Should().Be(100);
        file.ModelVersion.Model.Source.Should().Be(DataSource.CivitaiApi);
        file.ModelVersion.Model.Description.Should().Be("<p>Everything made of plastic.</p>");
        file.ModelVersion.Model.UserNsfwRating.Should().BeNull();

        var pictures = await ReadAsync(ctx => ctx.ModelImages.OrderBy(i => i.SortOrder).ToListAsync());
        pictures.Select(p => (p.SortOrder, p.NsfwRating, p.MediaType)).Should().Equal((0, NsfwLevel.PG, "image"), (1, NsfwLevel.R, "video"));
        pictures[0].CivitaiId.Should().Be(10010);
    }

    [Fact]
    public async Task Add_ASecondVersion_OfTheSamePage_IsOneCardWithTwoVersions()
    {
        var library = Library();

        await library.AddDownloadedAsync(Download(versionId: 1001, fileName: "toy_v1.safetensors", sha256: "aa"));
        await library.AddDownloadedAsync(Download(versionId: 1002, fileName: "toy_v2.safetensors", sha256: "bb"));

        var card = (await library.GetCardsAsync()).Should().ContainSingle().Subject;
        card.ModelIds.Should().HaveCount(1);
        card.VersionCount.Should().Be(2);
        card.CivitaiVersionId.Should().Be(1002, "the newer version is the one the card shows");

        (await ReadAsync(ctx => ctx.Models.CountAsync())).Should().Be(1);
        (await ReadAsync(ctx => ctx.ModelVersions.CountAsync())).Should().Be(2);
        (await ReadAsync(ctx => ctx.Tags.CountAsync())).Should().Be(2, "the second version reuses the page's tags");
        (await ReadAsync(ctx => ctx.Creators.CountAsync())).Should().Be(1);
    }

    [Fact]
    public async Task Add_TheSameFileAgain_ChangesNothing()
    {
        var library = Library();
        await library.AddDownloadedAsync(Download());
        var counts = await CountsAsync();
        var card = (await library.GetCardsAsync()).Single();

        // Again, with the hash in another case: the same file, version and page.
        await library.AddDownloadedAsync(Download(sha256: Hash.ToLowerInvariant()));

        (await CountsAsync()).Should().Equal(counts);
        var again = (await library.GetCardsAsync()).Should().ContainSingle().Subject;
        again.Key.Should().Be(card.Key);
        again.ModelIds.Should().Equal(card.ModelIds);
        again.PictureId.Should().Be(card.PictureId);
        again.TriggerWords.Should().Equal(card.TriggerWords);
    }

    [Fact]
    public async Task Add_TheSameVersionIntoAnotherFolder_IsASecondFileOfThatVersion()
    {
        _folders = [new(@"X:\Fixture\Loras\A", true), new(@"X:\Fixture\Loras\B", true)];
        var library = Library();

        await library.AddDownloadedAsync(Download(folder: @"X:\Fixture\Loras\A"));
        await library.AddDownloadedAsync(Download(folder: @"X:\Fixture\Loras\B"));

        (await ReadAsync(ctx => ctx.ModelVersions.CountAsync())).Should().Be(1);
        (await ReadAsync(ctx => ctx.ModelFiles.CountAsync())).Should().Be(2);
        (await library.GetCardsAsync()).Select(c => c.FolderPath).Should().BeEquivalentTo(@"X:\Fixture\Loras\A", @"X:\Fixture\Loras\B");
    }

    [Fact]
    public async Task Add_AModelTheImportBroughtWithoutACivitaiId_IsAdoptedByHash()
    {
        // As a local file the old app never matched: no Civitai ids anywhere, but the same bytes (stored lower case).
        await using (var ctx = _studio.CreateDbContext())
        {
            ctx.Models.Add(new Model
            {
                Name = "toy_world",
                Type = ModelType.LORA,
                LegacyId = 7,
                Source = DataSource.LocalFile,
                CreatedAt = T0,
                Versions =
                [
                    new ModelVersion
                    {
                        Name = "toy_world",
                        CreatedAt = T0,
                        Files = [new ModelFile { FileName = "toy_world.safetensors", LocalPath = @"X:\Fixture\Loras\old\toy_world.safetensors", HashSHA256 = Hash.ToLowerInvariant(), IsPrimary = true }],
                    },
                ],
            });
            await ctx.SaveChangesAsync();
        }

        var library = Library();
        await library.AddDownloadedAsync(Download());

        var model = await ReadAsync(ctx => ctx.Models.Include(m => m.Versions).ThenInclude(v => v.Files).SingleAsync());
        model.LegacyId.Should().Be(7, "the imported row is the one that was kept");
        model.CivitaiId.Should().Be(100);
        model.CivitaiModelPageId.Should().Be(100);
        var version = model.Versions.Should().ContainSingle("the version with the same bytes is that version").Subject;
        version.CivitaiId.Should().Be(1001);
        version.Files.Select(f => f.LocalPath).Should().BeEquivalentTo(
            @"X:\Fixture\Loras\old\toy_world.safetensors", Path.Combine(Loras, "toy_world.safetensors"));
    }

    [Fact]
    public async Task Add_AVersionOnAnotherRowOfThePage_GetsTheFile_NotASecondVersion()
    {
        // The old app's duplicates: two rows of page 100, version 1002 on the row without the Civitai id.
        await using (var ctx = _studio.CreateDbContext())
        {
            ctx.Models.AddRange(
                new Model { Name = "Toy", Type = ModelType.LORA, CivitaiId = 100, CivitaiModelPageId = 100, CreatedAt = T0, Versions = [new ModelVersion { Name = "v1001", CivitaiId = 1001, CreatedAt = T0 }] },
                new Model { Name = "Toy", Type = ModelType.LORA, CivitaiModelPageId = 100, CreatedAt = T0, Versions = [new ModelVersion { Name = "v1002", CivitaiId = 1002, CreatedAt = T0 }] });
            await ctx.SaveChangesAsync();
        }

        await Library().AddDownloadedAsync(Download(versionId: 1002));

        (await ReadAsync(ctx => ctx.ModelVersions.CountAsync())).Should().Be(2);
        (await ReadAsync(ctx => ctx.ModelFiles.Select(f => f.ModelVersion!.CivitaiId).SingleAsync())).Should().Be(1002);
        (await ReadAsync(ctx => ctx.Models.CountAsync())).Should().Be(2);
    }

    [Fact]
    public async Task Add_TwoAtOnce_ForTheSamePage_IsOneModel()
    {
        // Two downloads of one page that finish together, each through its own context.
        var library = Library();

        await Task.WhenAll(
            Task.Run(() => library.AddDownloadedAsync(Download(versionId: 1001, fileName: "a.safetensors", sha256: "aa"))),
            Task.Run(() => library.AddDownloadedAsync(Download(versionId: 1002, fileName: "b.safetensors", sha256: "bb"))));

        (await ReadAsync(ctx => ctx.Models.CountAsync())).Should().Be(1);
        (await ReadAsync(ctx => ctx.ModelVersions.CountAsync())).Should().Be(2);
        (await ReadAsync(ctx => ctx.Tags.CountAsync())).Should().Be(2);
    }

    [Fact]
    public async Task Add_KeepsTheUsersNsfwRating()
    {
        await using (var ctx = _studio.CreateDbContext())
        {
            ctx.Models.Add(new Model
            {
                Name = "My own name for it",
                Type = ModelType.LORA,
                CivitaiId = 100,
                CivitaiModelPageId = 100,
                UserNsfwRating = false,
                IsUserEdited = true,
                CreatedAt = T0,
            });
            await ctx.SaveChangesAsync();
        }

        var library = Library();
        await library.AddDownloadedAsync(Download(isNsfw: true, modelName: "Civitai's name"));

        var model = await ReadAsync(ctx => ctx.Models.SingleAsync());
        model.UserNsfwRating.Should().BeFalse();
        model.Name.Should().Be("My own name for it", "the user edited the model");
        (await library.GetCardsAsync()).Single().Verdict.IsHidden.Should().BeFalse("the user rated it safe");
    }

    [Fact]
    public async Task Add_RaisesCardsChanged()
    {
        var library = Library();
        var raised = 0;
        var modelsWhenRaised = -1;
        library.CardsChanged += () =>
        {
            raised++;
            using var ctx = _studio.CreateDbContext();
            modelsWhenRaised = ctx.Models.Count();
        };

        await library.AddDownloadedAsync(Download());

        raised.Should().Be(1);
        modelsWhenRaised.Should().Be(1, "it is raised after the commit");
    }

    [Theory]
    [InlineData(DatabaseStatus.NotInitialized, "Studio's library is still opening.")]
    [InlineData(DatabaseStatus.Opening, "Studio's library is still opening.")]
    [InlineData(DatabaseStatus.Unavailable, "Studio's library could not be opened: the file is locked")]
    public async Task Add_WhileTheLibraryOpens_Throws_AndWritesNothing(DatabaseStatus status, string message)
    {
        _status = status;
        var library = Library();
        var raised = false;
        library.CardsChanged += () => raised = true;

        var act = () => library.AddDownloadedAsync(Download());

        // Review round 3 of #46: "not open" has its own type, so its text is the only one shown as the library's sentence.
        (await act.Should().ThrowExactlyAsync<LibraryNotOpenException>()).Which.Message.Should().Be(message);
        (await CountsAsync()).Should().OnlyContain(n => n == 0);
        raised.Should().BeFalse();
        await library.Invoking(l => l.GetInstalledAsync()).Should().ThrowExactlyAsync<LibraryNotOpenException>().WithMessage(message);
    }

    [Fact]
    public async Task Add_WithoutAPath_IsRefused()
    {
        var act = () => Library().AddDownloadedAsync(Download(folder: null));

        await act.Should().ThrowAsync<ArgumentException>();
        (await CountsAsync()).Should().OnlyContain(n => n == 0);
    }

    // ---- GetInstalledAsync ----

    [Fact]
    public async Task Installed_ListsVersionIdsAndHashes_OnlyOfEnabledFolders()
    {
        _folders = [new(@"X:\Fixture\Loras\On", true), new(@"X:\Fixture\Loras\Off", false)];
        var library = Library();
        await library.AddDownloadedAsync(Download(modelId: 100, versionId: 1001, sha256: "AA11", folder: @"X:\Fixture\Loras\On"));
        await library.AddDownloadedAsync(Download(modelId: 200, versionId: 2001, sha256: "BB22", folder: @"X:\Fixture\Loras\Off"));
        await library.AddDownloadedAsync(Download(modelId: 300, versionId: 3001, sha256: "CC33", folder: @"X:\Fixture\Elsewhere"));

        var installed = await library.GetInstalledAsync();

        installed.CivitaiVersionIds.Should().BeEquivalentTo([1001]);
        installed.Sha256.Should().BeEquivalentTo(["aa11"]);
    }

    [Fact]
    public async Task Installed_LeavesOutFilesVerifiedMissing()
    {
        var library = Library();
        await library.AddDownloadedAsync(Download(modelId: 100, versionId: 1001, sha256: "aa", fileName: "gone.safetensors"));
        await library.AddDownloadedAsync(Download(modelId: 200, versionId: 2001, sha256: "bb", fileName: "never_checked.safetensors"));
        await using (var ctx = _studio.CreateDbContext())
        {
            var gone = await ctx.ModelFiles.SingleAsync(f => f.FileName == "gone.safetensors");
            gone.IsLocalFileValid = false;
            var unchecked_ = await ctx.ModelFiles.SingleAsync(f => f.FileName == "never_checked.safetensors");
            unchecked_.IsLocalFileValid = false;
            unchecked_.LocalFileVerifiedAt = null;
            await ctx.SaveChangesAsync();
        }

        var installed = await library.GetInstalledAsync();

        // A file never checked counts, as on the cards; one checked and found gone does not.
        installed.CivitaiVersionIds.Should().BeEquivalentTo([2001]);
        installed.Sha256.Should().BeEquivalentTo(["bb"]);
    }
}
