using System.Security.Cryptography;
using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Data.Legacy;
using DiffusionNexus.Studio.Data.Store;
using DiffusionNexus.Studio.Data.Store.Entities;
using DiffusionNexus.Studio.Data.Tests.Support;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using Xunit;

namespace DiffusionNexus.Studio.Data.Tests.Legacy;

/// <summary>
/// One import run, against a made-up old database (<see cref="LegacyFixture"/>), a temp Studio database and a temp
/// thumbnail folder.
/// </summary>
public class LegacyImporterTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string ThumbnailFolder => _dir.File("thumbnails");

    private string SnapshotRoot => _dir.File("snapshots");

    private Task<StudioTestDb> StudioAsync(params IInterceptor[] interceptors) =>
        StudioTestDb.CreateAsync(_dir.File("studio.db"), interceptors);

    private string Fixture(Action<LegacyFixtureBuilder> seed, bool wal = false) =>
        LegacyFixture.Create(_dir.File("old"), seed, wal);

    private static Mock<IStudioSettingsStore> Settings(params string[] written)
    {
        var store = new Mock<IStudioSettingsStore>(MockBehavior.Strict);
        store.Setup(s => s.SaveImportedIfAbsentAsync(It.IsAny<ImportedSettings>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(written);
        return store;
    }

    private Task<ImportRunSummary> ImportAsync(
        StudioTestDb studio,
        string source,
        int batchSize = 100,
        IStudioSettingsStore? settings = null,
        Action? batchCommitted = null,
        IProgress<ImportProgress>? progress = null,
        CancellationToken ct = default)
    {
        var importer = new LegacyImporter(studio, new StudioDataOptions(studio.File, ThumbnailFolder), settings ?? Settings().Object, batchSize)
        {
            TempRoot = SnapshotRoot,
        };
        return importer.RunAsync(source, progress ?? new RecordingProgress(), batchCommitted ?? (() => { }), () => { }, ct);
    }

    private sealed record Counts(
        int Models, int Versions, int Files, int Images, int TriggerWords, int Creators, int Tags, int ModelTags, int SyncStates);

    private static async Task<Counts> CountsAsync(StudioTestDb studio)
    {
        await using var ctx = studio.CreateDbContext();
        return new Counts(
            await ctx.Models.CountAsync(),
            await ctx.ModelVersions.CountAsync(),
            await ctx.ModelFiles.CountAsync(),
            await ctx.ModelImages.CountAsync(),
            await ctx.TriggerWords.CountAsync(),
            await ctx.Creators.CountAsync(),
            await ctx.Tags.CountAsync(),
            await ctx.ModelTags.CountAsync(),
            await ctx.ModelSyncStates.CountAsync());
    }

    private static async Task SeedStudioAsync(StudioTestDb studio, Action<StudioDbContext> seed)
    {
        await using var ctx = studio.CreateDbContext();
        seed(ctx);
        await ctx.SaveChangesAsync();
    }

    private static async Task<List<Model>> ModelsAsync(StudioTestDb studio)
    {
        await using var ctx = studio.CreateDbContext();
        return await ctx.Models
            .Include(m => m.Creator)
            .Include(m => m.Tags).ThenInclude(t => t.Tag)
            .Include(m => m.SyncState)
            .Include(m => m.Versions).ThenInclude(v => v.Files)
            .Include(m => m.Versions).ThenInclude(v => v.Images)
            .Include(m => m.Versions).ThenInclude(v => v.TriggerWords)
            .AsSplitQuery()
            .OrderBy(m => m.Id)
            .ToListAsync();
    }

    private string[] ThumbnailFiles() =>
        Directory.Exists(ThumbnailFolder) ? [.. Directory.GetFiles(ThumbnailFolder).Select(f => Path.GetFileName(f)!).Order()] : [];

    private static async Task<string[]> ReferencedThumbnailsAsync(StudioTestDb studio)
    {
        await using var ctx = studio.CreateDbContext();
        return [.. (await ctx.ModelImages.Where(i => i.ThumbnailFile != null).Select(i => i.ThumbnailFile!).ToListAsync()).Order()];
    }

    /// <summary>Breaks the save of the <paramref name="batch"/>-th batch that adds models.</summary>
    private sealed class BreakBatch(int batch, Action<CancellationToken> breakIt) : SaveChangesInterceptor
    {
        private int _batches;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<Model>().Any(e => e.State == EntityState.Added) && ++_batches == batch)
                breakIt(cancellationToken);

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    internal sealed class RecordingProgress : IProgress<ImportProgress>
    {
        private readonly List<ImportProgress> _reports = [];

        public IReadOnlyList<ImportProgress> Reports
        {
            get
            {
                lock (_reports)
                    return [.. _reports];
            }
        }

        public void Report(ImportProgress value)
        {
            lock (_reports)
                _reports.Add(value);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public async Task Import_BringsTheWholeGraph(int batchSize)
    {
        var created = new DateTimeOffset(2025, 12, 24, 18, 30, 15, 123, TimeSpan.FromHours(2)).AddTicks(4567);
        var updated = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(-5));
        var synced = new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero);
        var checkedUtc = new DateTime(2026, 5, 6, 7, 8, 9, DateTimeKind.Utc);
        var other = new DateTimeOffset(2026, 7, 8, 9, 10, 11, TimeSpan.FromHours(1));

        var path = Fixture(b =>
        {
            var creator = b.AddCreator("Fixture_Artist", "https://image.civitai.com/fixture/avatar.png", createdAt: created, updatedAt: updated);
            var anime = b.AddTag("Anime Style");
            var portrait = b.AddTag("Portrait");

            var model = b.AddModel(name: "Fixture Style", type: "LORA", civitaiId: 101, civitaiModelPageId: 100,
                description: "<p>Fixture description</p>", isNsfw: true, userNsfwRating: false, originalNsfwRating: "X",
                isPoi: true, mode: "Archived", source: "LocalFile", lastSyncedAt: synced, lastCheckedForUpdatesUtc: checkedUtc,
                totalVersionCount: 3, isUserEdited: true, userCategory: "Character", allowNoCredit: false,
                allowCommercialUse: "Sell", allowDerivatives: false, allowDifferentLicense: true, creatorId: creator,
                createdAt: created, updatedAt: updated);
            b.TagModel(model, anime);
            b.TagModel(model, portrait);
            b.AddSyncState(model, metadataOutcome: "Sidecar", metadataCheckedAt: other, metadataAttempts: 2,
                lastError: "fixture error", tagsCheckedAt: synced, imagesCheckedAt: updated, sidecarSignature: "",
                headerCheckedAt: created, updatedAt: other);

            var version = b.AddVersion(model, name: "v2", civitaiId: 201, baseModelRaw: "Illustrious",
                description: "Fixture changelog", publishedAt: synced, downloadUrl: "https://civitai.com/api/download/models/201",
                earlyAccessDays: 3, isUserEdited: true, downloadCount: 10, ratingCount: 4, rating: 4.5, thumbsUpCount: 7,
                thumbsDownCount: 1, createdAt: created, updatedAt: updated);
            b.AddFile(version, fileName: "fixture_style.safetensors", localPath: @"X:\Fixture\Loras\fixture_style.safetensors",
                sizeKB: 1.5, fileSizeBytes: 1600, hashSHA256: "ABCDEF0123", hashAutoV1: "AUTOV1", hashAutoV2: "AUTOV2",
                hashCRC32: "CRC32", hashBLAKE3: "BLAKE3", civitaiId: 301, fileType: "Training Data", isPrimary: false,
                format: "PickleTensor", precision: "BF16", sizeType: "Full", downloadUrl: "https://civitai.com/api/download/models/301",
                pickleScanResult: "Danger", pickleScanMessage: "fixture scan", virusScanResult: "Error", scannedAt: synced,
                isLocalFileValid: false, localFileVerifiedAt: other);
            b.AddImage(version, url: "https://image.civitai.com/fixture/401.jpeg", civitaiId: 401L, mediaType: "video",
                nsfwRating: 4, width: 640, height: 960, blurHash: "LFIXTURE", sortOrder: 2, createdAt: created, postId: 501,
                username: "fixture_poster", thumbnailData: [1, 2, 3], thumbnailMimeType: "image/jpeg", thumbnailWidth: 64,
                thumbnailHeight: 96, thumbnailAttemptedAt: other, thumbnailFailure: "fixture-failure", prompt: "a fixture",
                negativePrompt: "no fixture", seed: 123456789012L, steps: 30, sampler: "Euler a", cfgScale: 6.5,
                generationModel: "fixture-model", denoisingStrength: 0.4, likeCount: 5, heartCount: 6, commentCount: 7);
            b.AddTriggerWord(version, "fixture_style", order: 1);
            b.AddTriggerWord(version, "fixture_second", order: 0);

            // A second model of the same creator and tag: both are reused, not copied.
            var second = b.AddModel(name: "Fixture Second", creatorId: creator);
            b.TagModel(second, anime);
            var secondVersion = b.AddVersion(second);
            b.AddFile(secondVersion);
            b.AddImage(secondVersion);

            b.AddModel(name: "Fixture Bare");
        });
        var studio = await StudioAsync();

        var summary = await ImportAsync(studio, path, batchSize);

        summary.Outcome.Should().Be("Completed", summary.Error);
        (summary.Added, summary.Skipped, summary.Pictures, summary.Thumbnails).Should().Be((3, 0, 2, 1));
        (await CountsAsync(studio)).Should().Be(new Counts(
            Models: 3, Versions: 2, Files: 2, Images: 2, TriggerWords: 2, Creators: 1, Tags: 2, ModelTags: 3, SyncStates: 1));

        var models = await ModelsAsync(studio);
        var model = models.Single(m => m.Name == "Fixture Style");
        models.Single(m => m.Name == "Fixture Second").CreatorId.Should().Be(model.CreatorId, "the creator is reused");
        models.Single(m => m.Name == "Fixture Second").UserCategory.Should().BeNull("no category means inferred from the tags");
        models.Single(m => m.Name == "Fixture Bare").Creator.Should().BeNull();

        (model.CivitaiId, model.CivitaiModelPageId, model.Description, model.Type, model.IsNsfw, model.UserNsfwRating, model.OriginalNsfwRating)
            .Should().Be((101, 100, "<p>Fixture description</p>", ModelType.LORA, true, false, "X"));
        (model.IsPoi, model.Mode, model.Source, model.TotalVersionCount, model.IsUserEdited, model.UserCategory)
            .Should().Be((true, ModelMode.Archived, DataSource.LocalFile, 3, true, CivitaiCategory.Character));
        (model.AllowNoCredit, model.AllowCommercialUse, model.AllowDerivatives, model.AllowDifferentLicense)
            .Should().Be((false, CommercialUse.Sell, false, true));
        (model.CreatedAt, model.UpdatedAt, model.LastSyncedAt, model.LastCheckedForUpdatesUtc)
            .Should().Be((created, updated, synced, new DateTimeOffset(checkedUtc)));
        model.LegacyId.Should().NotBeNull();

        (model.Creator!.Username, model.Creator.AvatarUrl, model.Creator.CreatedAt, model.Creator.UpdatedAt)
            .Should().Be(("Fixture_Artist", "https://image.civitai.com/fixture/avatar.png", created, updated));
        model.Tags.Select(t => (t.Tag!.Name, t.Tag.NormalizedName)).Should().BeEquivalentTo([("Anime Style", "anime style"), ("Portrait", "portrait")]);

        var state = model.SyncState!;
        (state.MetadataOutcome, state.MetadataAttempts, state.LastError, state.SidecarSignature)
            .Should().Be((MetadataOutcome.Sidecar, 2, "fixture error", ""));
        (state.MetadataCheckedAt, state.TagsCheckedAt, state.ImagesCheckedAt, state.HeaderCheckedAt, state.UpdatedAt)
            .Should().Be((other, synced, updated, created, other));

        var version = model.Versions.Single();
        (version.CivitaiId, version.Name, version.Description, version.BaseModelRaw, version.DownloadUrl, version.EarlyAccessDays)
            .Should().Be((201, "v2", "Fixture changelog", "Illustrious", "https://civitai.com/api/download/models/201", 3));
        (version.IsUserEdited, version.DownloadCount, version.RatingCount, version.Rating, version.ThumbsUpCount, version.ThumbsDownCount)
            .Should().Be((true, 10, 4, 4.5, 7, 1));
        (version.PublishedAt, version.CreatedAt, version.UpdatedAt).Should().Be((synced, created, updated));

        var file = version.Files.Single();
        (file.CivitaiId, file.FileName, file.FileSizeBytes, file.FileType, file.IsPrimary, file.DownloadUrl)
            .Should().Be((301, "fixture_style.safetensors", 1600L, "Training Data", false, "https://civitai.com/api/download/models/301"));
        (file.Format, file.Precision, file.SizeType, file.PickleScanResult, file.PickleScanMessage, file.VirusScanResult)
            .Should().Be((FileFormat.PickleTensor, FilePrecision.BF16, FileSizeType.Full, ScanResult.Danger, "fixture scan", ScanResult.Error));
        (file.HashSHA256, file.HashAutoV1, file.HashAutoV2, file.HashCRC32, file.HashBLAKE3)
            .Should().Be(("abcdef0123", "AUTOV1", "AUTOV2", "CRC32", "BLAKE3"));
        (file.LocalPath, file.IsLocalFileValid, file.ScannedAt, file.LocalFileVerifiedAt)
            .Should().Be((@"X:\Fixture\Loras\fixture_style.safetensors", false, synced, other));

        var image = version.Images.Single();
        (image.CivitaiId, image.Url, image.MediaType, image.NsfwRating, image.Width, image.Height, image.BlurHash, image.SortOrder)
            .Should().Be((401L, "https://image.civitai.com/fixture/401.jpeg", "video", NsfwLevel.R, 640, 960, "LFIXTURE", 2));
        (image.CreatedAt, image.PostId, image.Username, image.ThumbnailMimeType, image.ThumbnailWidth, image.ThumbnailHeight)
            .Should().Be((created, 501, "fixture_poster", "image/jpeg", 64, 96));
        (image.ThumbnailAttemptedAt, image.ThumbnailFailure, image.Prompt, image.NegativePrompt, image.Seed, image.Steps)
            .Should().Be((other, "fixture-failure", "a fixture", "no fixture", 123456789012L, 30));
        (image.Sampler, image.CfgScale, image.GenerationModel, image.DenoisingStrength, image.LikeCount, image.HeartCount, image.CommentCount)
            .Should().Be(("Euler a", 6.5, "fixture-model", 0.4, 5, 6, 7));
        image.ThumbnailFile.Should().EndWith(".jpg");

        version.TriggerWords.OrderBy(t => t.Order).Select(t => (t.Word, t.Order))
            .Should().Equal(("fixture_second", 0), ("fixture_style", 1));
    }

    [Fact]
    public async Task Import_LowerCasesHashes_AndFillsBytesFromKb()
    {
        var path = Fixture(b =>
        {
            var version = b.AddVersion(b.AddModel());
            b.AddFile(version, fileName: "from_kb.safetensors", sizeKB: 2.5, hashSHA256: "ABCDEF0123456789", hashAutoV2: "ABC123");
            b.AddFile(version, fileName: "has_bytes.safetensors", sizeKB: 5, fileSizeBytes: 999);
            b.AddFile(version, fileName: "rounded.safetensors", sizeKB: 1.0005);
        });
        var studio = await StudioAsync();

        (await ImportAsync(studio, path)).Outcome.Should().Be("Completed");

        await using var ctx = studio.CreateDbContext();
        var files = await ctx.ModelFiles.ToDictionaryAsync(f => f.FileName);
        (files["from_kb.safetensors"].FileSizeBytes, files["from_kb.safetensors"].HashSHA256, files["from_kb.safetensors"].HashAutoV2)
            .Should().Be((2560L, "abcdef0123456789", "ABC123"));
        files["has_bytes.safetensors"].FileSizeBytes.Should().Be(999, "the old bytes win over the shown size");
        files["rounded.safetensors"].FileSizeBytes.Should().Be(1025, "1.0005 KB is 1024.512 bytes");
    }

    [Fact]
    public async Task Import_WritesThumbnails()
    {
        var path = Fixture(b =>
        {
            var version = b.AddVersion(b.AddModel());
            b.AddImage(version, url: "https://fixture/jpeg", thumbnailData: [1, 2, 3], thumbnailMimeType: "image/jpeg");
            b.AddImage(version, url: "https://fixture/webp", thumbnailData: [4, 5], thumbnailMimeType: "IMAGE/WEBP");
            b.AddImage(version, url: "https://fixture/png", thumbnailData: [6], thumbnailMimeType: "image/png");
            b.AddImage(version, url: "https://fixture/none", thumbnailData: [7], thumbnailMimeType: null);
            b.AddImage(version, url: "https://fixture/empty", thumbnailData: [], thumbnailMimeType: "image/jpeg");
            b.AddImage(version, url: "https://fixture/null", thumbnailData: null, thumbnailMimeType: "image/webp");
        });
        var studio = await StudioAsync();

        var summary = await ImportAsync(studio, path);

        (summary.Outcome, summary.Pictures, summary.Thumbnails).Should().Be(("Completed", 6, 4));
        await using var ctx = studio.CreateDbContext();
        var images = await ctx.ModelImages.ToDictionaryAsync(i => i.Url);

        void Expect(string url, string extension, byte[] bytes)
        {
            var name = images[url].ThumbnailFile!;
            name.Should().MatchRegex($"^[0-9a-f]{{32}}\\.{extension}$");
            File.ReadAllBytes(Path.Combine(ThumbnailFolder, name)).Should().Equal(bytes);
        }

        Expect("https://fixture/jpeg", "jpg", [1, 2, 3]);
        Expect("https://fixture/webp", "webp", [4, 5]);
        Expect("https://fixture/png", "bin", [6]);
        Expect("https://fixture/none", "bin", [7]);
        images["https://fixture/empty"].ThumbnailFile.Should().BeNull();
        images["https://fixture/null"].ThumbnailFile.Should().BeNull();
        ThumbnailFiles().Should().HaveCount(4);
    }

    [Fact]
    public async Task Import_DropsDeadColumns()
    {
        var path = Fixture(b =>
        {
            var version = b.AddVersion(b.AddModel(), baseModelRaw: "SDXL 1.0", deadBaseModel: "Pony");
            b.AddImage(version, nsfwRating: 2);
            b.Execute("""
                UPDATE "ModelImages" SET "IsNsfw" = 'garbage', "NsfwLevel" = 'not-a-level', "CachedAt" = 'not a date',
                    "CachedFileSize" = 'huge', "LocalCachePath" = 'X:\Fixture\Cache\odd.jpeg', "IsLocalCacheValid" = 'odd';
                UPDATE "ModelVersions" SET "BaseModel" = 'NOT A BASE MODEL';
                """);
        });
        var studio = await StudioAsync();

        (await ImportAsync(studio, path)).Outcome.Should().Be("Completed");

        var version = (await ModelsAsync(studio)).Single().Versions.Single();
        version.BaseModelRaw.Should().Be("SDXL 1.0");
        version.Images.Single().NsfwRating.Should().Be(NsfwLevel.PG13, "the int column, not the dead text column");

        await using var ctx = studio.CreateDbContext();
        var imageColumns = await ctx.Database.SqlQuery<string>($"SELECT name AS Value FROM pragma_table_info('ModelImages')").ToListAsync();
        imageColumns.Should().NotContain(["IsNsfw", "NsfwLevel", "ThumbnailData", "LocalCachePath", "IsLocalCacheValid", "CachedAt", "CachedFileSize"]);
        var versionColumns = await ctx.Database.SqlQuery<string>($"SELECT name AS Value FROM pragma_table_info('ModelVersions')").ToListAsync();
        versionColumns.Should().NotContain("BaseModel");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public async Task Import_FirstRun_SkipsNothing(int batchSize)
    {
        var path = Fixture(b =>
        {
            // Two models sharing a path, two sharing a hash: the old database's own duplicates.
            b.AddFile(b.AddVersion(b.AddModel("Same path A")), localPath: @"X:\Fixture\Loras\shared.safetensors");
            b.AddFile(b.AddVersion(b.AddModel("Same path B")), localPath: @"x:\fixture\loras\SHARED.safetensors");
            b.AddFile(b.AddVersion(b.AddModel("Same hash A")), hashSHA256: "ABCDEF");
            b.AddFile(b.AddVersion(b.AddModel("Same hash B")), hashSHA256: "abcdef");
        });
        var studio = await StudioAsync();

        var summary = await ImportAsync(studio, path, batchSize);

        (summary.Outcome, summary.Added, summary.Skipped).Should().Be(("Completed", 4, 0));
        (await CountsAsync(studio)).Models.Should().Be(4);
    }

    [Fact]
    public async Task Import_Again_AddsNothing()
    {
        var path = Fixture(b =>
        {
            var creator = b.AddCreator("fixture_artist");
            var tag = b.AddTag("Style");
            for (var i = 0; i < 3; i++)
            {
                var model = b.AddModel(creatorId: creator, civitaiId: 10 + i);
                b.TagModel(model, tag);
                var version = b.AddVersion(model, civitaiId: 20 + i);
                b.AddFile(version);
                b.AddImage(version, thumbnailData: [1, 2], thumbnailMimeType: "image/webp");
            }
        });
        var studio = await StudioAsync();
        (await ImportAsync(studio, path, batchSize: 1)).Added.Should().Be(3);
        var counts = await CountsAsync(studio);
        var files = ThumbnailFiles();

        var again = await ImportAsync(studio, path, batchSize: 1);

        (again.Outcome, again.Added, again.Skipped, again.Pictures, again.Thumbnails).Should().Be(("Completed", 0, 3, 0, 0));
        (await CountsAsync(studio)).Should().Be(counts);
        ThumbnailFiles().Should().Equal(files);
    }

    [Fact]
    public async Task Import_Again_ReusesCreatorsAndTagsStudioHas()
    {
        var path = Fixture(b =>
        {
            var model = b.AddModel("First", creatorId: b.AddCreator("Fixture_Artist"));
            b.TagModel(model, b.AddTag("Style"));
        });
        var studio = await StudioAsync();
        (await ImportAsync(studio, path)).Added.Should().Be(1);

        // The old app gains a model whose creator differs only in case (its own index is case-sensitive).
        using (var writer = LegacyFixture.Open(path))
        {
            var b = new LegacyFixtureBuilder(writer);
            b.AddModel("Second", creatorId: b.AddCreator("fixture_ARTIST"));
            b.Execute("""INSERT INTO "ModelTags" ("ModelId", "TagId") SELECT "Id", (SELECT "Id" FROM "Tags" WHERE "NormalizedName" = 'style') FROM "Models" WHERE "Name" = 'Second';""");
        }

        var again = await ImportAsync(studio, path);

        (again.Outcome, again.Added, again.Skipped).Should().Be(("Completed", 1, 1));
        var counts = await CountsAsync(studio);
        (counts.Creators, counts.Tags, counts.ModelTags).Should().Be((1, 1, 2));
        var models = await ModelsAsync(studio);
        models.Select(m => m.CreatorId).Distinct().Should().ContainSingle();
    }

    [Fact]
    public async Task Import_SkipsByLegacyId()
    {
        int first = 0;
        var path = Fixture(b =>
        {
            first = b.AddModel("Old first");
            b.AddImage(b.AddVersion(first), thumbnailData: [1], thumbnailMimeType: "image/jpeg");
            b.AddModel("Old second");
        });
        var studio = await StudioAsync();
        await SeedStudioAsync(studio, ctx => ctx.Models.Add(new Model { Name = "Already here", LegacyId = first }));

        var summary = await ImportAsync(studio, path);

        (summary.Added, summary.Skipped, summary.Thumbnails).Should().Be((1, 1, 0));
        var models = await ModelsAsync(studio);
        models.Select(m => m.Name).Should().BeEquivalentTo("Already here", "Old second");
        models.Single(m => m.Name == "Already here").Versions.Should().BeEmpty("a skipped model is not changed");
        ThumbnailFiles().Should().BeEmpty("a skipped model's thumbnail is not written");
    }

    [Fact]
    public async Task Import_SkipsByPathIgnoringCase()
    {
        var path = Fixture(b =>
        {
            b.AddFile(b.AddVersion(b.AddModel("Old copy")), localPath: @"X:\Fixture\ÄRGER\Style.safetensors");
            b.AddFile(b.AddVersion(b.AddModel("Old other")), localPath: @"X:\Fixture\Ärger\Other.safetensors");
        });
        var studio = await StudioAsync();
        await SeedStudioAsync(studio, ctx => ctx.Models.Add(new Model
        {
            Name = "Studio copy",
            Versions = [new ModelVersion { Name = "v1", Files = [new ModelFile { FileName = "style.safetensors", LocalPath = @"x:\fixture\ärger\style.SAFETENSORS" }] }],
        }));

        var summary = await ImportAsync(studio, path);

        (summary.Added, summary.Skipped).Should().Be((1, 1));
        (await ModelsAsync(studio)).Select(m => m.Name).Should().BeEquivalentTo("Studio copy", "Old other");
    }

    [Fact]
    public async Task Import_SkipsByModelCivitaiId()
    {
        var path = Fixture(b =>
        {
            b.AddVersion(b.AddModel("Old same page", civitaiId: 555));
            b.AddModel("Old other", civitaiId: 556);
        });
        var studio = await StudioAsync();
        await SeedStudioAsync(studio, ctx => ctx.Models.Add(new Model { Name = "Studio model", CivitaiId = 555 }));

        var summary = await ImportAsync(studio, path);

        (summary.Outcome, summary.Added, summary.Skipped).Should().Be(("Completed", 1, 1));
        (await ModelsAsync(studio)).Select(m => m.Name).Should().BeEquivalentTo("Studio model", "Old other");
    }

    [Fact]
    public async Task Import_SkipsByVersionCivitaiId()
    {
        var path = Fixture(b =>
        {
            var model = b.AddModel("Old with known version");
            b.AddVersion(model, name: "new one", civitaiId: 900);
            b.AddVersion(model, name: "known one", civitaiId: 901);
            b.AddVersion(b.AddModel("Old other"), civitaiId: 902);
        });
        var studio = await StudioAsync();
        await SeedStudioAsync(studio, ctx => ctx.Models.Add(new Model
        {
            Name = "Studio model",
            Versions = [new ModelVersion { Name = "v1", CivitaiId = 901 }],
        }));

        var summary = await ImportAsync(studio, path);

        (summary.Outcome, summary.Added, summary.Skipped).Should().Be(("Completed", 1, 1));
        (await ModelsAsync(studio)).Select(m => m.Name).Should().BeEquivalentTo("Studio model", "Old other");
    }

    [Fact]
    public async Task Import_SkipsDismissedLegacyId()
    {
        int dismissed = 0;
        var path = Fixture(b =>
        {
            dismissed = b.AddModel("Removed by the cleanup");
            b.AddModel("Old other");
        });
        var studio = await StudioAsync();
        await SeedStudioAsync(studio, ctx => ctx.DismissedLegacyModels.Add(new DismissedLegacyModel { LegacyId = dismissed, DismissedAt = DateTimeOffset.UtcNow }));

        var summary = await ImportAsync(studio, path);

        (summary.Added, summary.Skipped).Should().Be((1, 1));
        (await ModelsAsync(studio)).Select(m => m.Name).Should().Equal("Old other");
    }

    [Fact]
    public async Task Import_DoesNotSkipByHashAlone()
    {
        var path = Fixture(b =>
            b.AddFile(b.AddVersion(b.AddModel("Old copy in another folder")), localPath: @"X:\Fixture\Second\style.safetensors", hashSHA256: "ABCDEF"));
        var studio = await StudioAsync();
        await SeedStudioAsync(studio, ctx => ctx.Models.Add(new Model
        {
            Name = "Studio model",
            Versions = [new ModelVersion { Name = "v1", Files = [new ModelFile { FileName = "style.safetensors", LocalPath = @"X:\Fixture\First\style.safetensors", HashSHA256 = "abcdef" }] }],
        }));

        var summary = await ImportAsync(studio, path);

        (summary.Added, summary.Skipped).Should().Be((1, 0));
        await using var ctx = studio.CreateDbContext();
        (await ctx.ModelFiles.CountAsync(f => f.HashSHA256 == "abcdef")).Should().Be(2);
    }

    [Fact]
    public async Task Import_SettingsOnlyWhereAbsent()
    {
        var path = Fixture(b =>
        {
            b.AddModel();
            b.AddSetting(datasetStoragePath: @"X:\Fixture\Datasets", encryptedCivitaiApiKey: "FIXTURE-PROTECTED-KEY", encryptedHuggingfaceApiKey: null);
            b.AddLoraSource(@"X:\Fixture\Loras\B", isEnabled: true, order: 2);
            b.AddLoraSource(@"X:\Fixture\Loras\A", isEnabled: false, order: 1);
            b.AddLoraSource(@"X:\Fixture\Loras\A2", isEnabled: true, order: 1);
            b.AddBaseModelFolder(@"X:\Fixture\BaseModels", isEnabled: true, isDefault: true);
            b.AddDatasetCategory("Characters", "Fixture people", isDefault: true, order: 1);
            b.AddDatasetCategory("Styles", null, order: 0);
        });
        var studio = await StudioAsync();
        var store = Settings("loraFolders", "civitaiApiKeyProtected");
        ImportedSettings? passed = null;
        store.Setup(s => s.SaveImportedIfAbsentAsync(It.IsAny<ImportedSettings>(), It.IsAny<CancellationToken>()))
            .Callback((ImportedSettings s, CancellationToken _) => passed = s)
            .ReturnsAsync(["loraFolders", "civitaiApiKeyProtected"]);

        var summary = await ImportAsync(studio, path, settings: store.Object);

        summary.Outcome.Should().Be("Completed");
        store.Verify(s => s.SaveImportedIfAbsentAsync(It.IsAny<ImportedSettings>(), It.IsAny<CancellationToken>()), Times.Once);
        passed!.LoraFolders.Should().Equal(
            new FolderSetting(@"X:\Fixture\Loras\A", false), new FolderSetting(@"X:\Fixture\Loras\A2", true), new FolderSetting(@"X:\Fixture\Loras\B", true));
        passed.GalleryFolders.Should().BeNull("an empty old list has nothing to bring over");
        passed.BaseModelFolders.Should().Equal(new BaseModelFolderSetting(@"X:\Fixture\BaseModels", true, true));
        passed.DatasetStoragePath.Should().Be(@"X:\Fixture\Datasets");
        passed.DatasetCategories.Should().Equal(
            new DatasetCategorySetting("Styles", null, false), new DatasetCategorySetting("Characters", "Fixture people", true));
        passed.CivitaiApiKeyProtected.Should().Be("FIXTURE-PROTECTED-KEY", "the protected text is copied unchanged");
        passed.HuggingfaceApiKeyProtected.Should().BeNull();

        summary.SettingsWritten.Should().Equal("loraFolders", "civitaiApiKeyProtected");
        await using var ctx = studio.CreateDbContext();
        (await ctx.LegacyImports.SingleAsync()).SettingsWritten.Should().Be("loraFolders,civitaiApiKeyProtected");
    }

    [Fact]
    public async Task Import_SettingsFailure_FailsBeforeAnyModel_RetryStartsAgain()
    {
        var path = Fixture(b =>
        {
            b.AddModel();
            b.AddSetting(encryptedCivitaiApiKey: "FIXTURE-PROTECTED-KEY");
        });
        var studio = await StudioAsync();
        var store = new Mock<IStudioSettingsStore>(MockBehavior.Strict);
        store.Setup(s => s.SaveImportedIfAbsentAsync(It.IsAny<ImportedSettings>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("The fixture settings file is locked."));

        var summary = await ImportAsync(studio, path, settings: store.Object);

        // The settings come first: a failing settings step fails the run before any model is brought over.
        (summary.Outcome, summary.Added, summary.Error).Should().Be((ImportOutcomes.Failed, 0, "The fixture settings file is locked."));
        summary.SettingsWritten.Should().BeEmpty();
        (await CountsAsync(studio)).Models.Should().Be(0);

        var retry = await ImportAsync(studio, path, settings: Settings("civitaiApiKeyProtected").Object);

        (retry.Outcome, retry.Added, retry.SettingsWritten).Should().BeEquivalentTo((ImportOutcomes.Completed, 1, new[] { "civitaiApiKeyProtected" }));
    }

    [Fact]
    public async Task Import_SettingsComeBeforeTheModels()
    {
        var path = Fixture(b =>
        {
            b.AddModel();
            b.AddLoraSource(@"X:\Fixture\Loras", isEnabled: true, order: 0);
        });
        var studio = await StudioAsync();
        int? modelsAtSave = null;
        var store = new Mock<IStudioSettingsStore>(MockBehavior.Strict);
        store.Setup(s => s.SaveImportedIfAbsentAsync(It.IsAny<ImportedSettings>(), It.IsAny<CancellationToken>()))
            .Returns((ImportedSettings _, CancellationToken _) =>
            {
                using var ctx = studio.CreateDbContext();
                modelsAtSave = ctx.Models.Count();
                return Task.FromResult<IReadOnlyList<string>>(["loraFolders"]);
            });

        var summary = await ImportAsync(studio, path, settings: store.Object);

        // The cards that fill in during a first import already follow the imported LoRA folders.
        modelsAtSave.Should().Be(0);
        (summary.Outcome, summary.Added).Should().Be((ImportOutcomes.Completed, 1));
        summary.SettingsWritten.Should().Equal("loraFolders");
    }

    [Fact]
    public async Task Import_BatchFailure_DeletesThatBatchsFiles_AndFails()
    {
        var path = Fixture(b =>
        {
            for (var i = 0; i < 3; i++)
                b.AddImage(b.AddVersion(b.AddModel()), thumbnailData: [(byte)i], thumbnailMimeType: "image/jpeg");
        });
        var studio = await StudioAsync(new BreakBatch(2, _ => throw new InvalidOperationException("Fixture failure in batch 2.")));

        var summary = await ImportAsync(studio, path, batchSize: 1);

        (summary.Outcome, summary.Added, summary.Thumbnails).Should().Be(("Failed", 1, 1));
        summary.Error.Should().Contain("Fixture failure in batch 2.");
        (await CountsAsync(studio)).Models.Should().Be(1, "batch 1 is kept");
        ThumbnailFiles().Should().Equal(await ReferencedThumbnailsAsync(studio), "batch 2's file is deleted, batch 1's stays");
        ThumbnailFiles().Should().ContainSingle();
        await using var ctx = studio.CreateDbContext();
        (await ctx.LegacyImports.SingleAsync()).Outcome.Should().Be("Failed");
    }

    [Fact]
    public async Task Import_CancelBeforeCommit_DeletesThatBatchsFiles()
    {
        var path = Fixture(b =>
        {
            for (var i = 0; i < 3; i++)
                b.AddImage(b.AddVersion(b.AddModel()), thumbnailData: [(byte)i], thumbnailMimeType: "image/webp");
        });
        using var cts = new CancellationTokenSource();
        var studio = await StudioAsync(new BreakBatch(2, ct =>
        {
            cts.Cancel();
            ct.ThrowIfCancellationRequested();
        }));

        var summary = await ImportAsync(studio, path, batchSize: 1, ct: cts.Token);

        (summary.Outcome, summary.Added, summary.Thumbnails, summary.Error).Should().Be(("Cancelled", 1, 1, null));
        ThumbnailFiles().Should().Equal(await ReferencedThumbnailsAsync(studio));
        ThumbnailFiles().Should().ContainSingle();
    }

    [Fact]
    public async Task Import_Cancel_KeepsSavedBatches()
    {
        var path = Fixture(b =>
        {
            b.AddSetting(encryptedCivitaiApiKey: "FIXTURE-PROTECTED-KEY");
            for (var i = 0; i < 3; i++)
                b.AddImage(b.AddVersion(b.AddModel()), thumbnailData: [(byte)i], thumbnailMimeType: "image/jpeg");
        });
        var studio = await StudioAsync();
        var store = Settings();
        using var cts = new CancellationTokenSource();

        var summary = await ImportAsync(studio, path, batchSize: 1, settings: store.Object, batchCommitted: cts.Cancel, ct: cts.Token);

        (summary.Outcome, summary.Added, summary.Skipped, summary.Pictures, summary.Thumbnails).Should().Be(("Cancelled", 1, 0, 1, 1));
        (await CountsAsync(studio)).Models.Should().Be(1);
        ThumbnailFiles().Should().Equal(await ReferencedThumbnailsAsync(studio));
        // The settings came before the first batch.
        store.Verify(s => s.SaveImportedIfAbsentAsync(It.IsAny<ImportedSettings>(), It.IsAny<CancellationToken>()), Times.Once);
        await using var ctx = studio.CreateDbContext();
        (await ctx.LegacyImports.SingleAsync()).Should().BeEquivalentTo(new { Outcome = "Cancelled", Added = 1, Error = (string?)null });

        // The next run adds the rest.
        (await ImportAsync(studio, path, batchSize: 1)).Should().BeEquivalentTo(new { Outcome = "Completed", Added = 2, Skipped = 1 });
    }

    [Fact]
    public async Task Import_TolerantOfOddOldValues()
    {
        var path = Fixture(b =>
        {
            var model = b.AddModel("Odd", type: "SomethingNew", mode: "Gone", source: "", userCategory: "Unheard",
                allowCommercialUse: "Lots", creatorId: 999);
            b.AddSyncState(model, metadataOutcome: "Teleported");
            var version = b.AddVersion(model, baseModelRaw: null);
            b.AddFile(version, fileName: "odd.safetensors", sizeKB: 0, fileSizeBytes: 0, format: "Weird", precision: "",
                sizeType: "Huge", pickleScanResult: "Maybe", virusScanResult: "1");
            // The old schema has Url NOT NULL, so an empty text is the oddest value it can hold.
            b.AddImage(version, url: "", thumbnailData: [], thumbnailMimeType: "image/jpeg", mediaType: null);
            b.AddImage(version, url: "file://::not a uri", thumbnailData: null);

            var oddCreator = b.AddCreator("odd_creator");
            b.AddModel("Odd creator date", creatorId: oddCreator);

            b.Execute($"""
                UPDATE "Models" SET "CreatedAt" = 'not a date', "LastSyncedAt" = '2026-01-02 03:04:05', "UpdatedAt" = '' WHERE "Id" = {model};
                UPDATE "ModelVersions" SET "CreatedAt" = 12345, "PublishedAt" = 'garbage';
                UPDATE "ModelSyncStates" SET "UpdatedAt" = 'nope', "MetadataCheckedAt" = '2026-01-02 03:04:05';
                UPDATE "ModelFiles" SET "LocalPath" = NULL, "HashSHA256" = NULL;
                UPDATE "Creators" SET "CreatedAt" = 'never';
                """);
        });
        var studio = await StudioAsync();
        var before = DateTimeOffset.UtcNow;

        var summary = await ImportAsync(studio, path);

        var after = DateTimeOffset.UtcNow;
        (summary.Outcome, summary.Added, summary.Pictures, summary.Thumbnails).Should().Be(("Completed", 2, 2, 0), summary.Error);
        var models = await ModelsAsync(studio);
        var model = models.Single(m => m.Name == "Odd");
        (model.Type, model.Mode, model.Source, model.UserCategory, model.AllowCommercialUse, model.CreatorId)
            .Should().Be((ModelType.Unknown, ModelMode.Available, DataSource.Unknown, CivitaiCategory.Unknown, CommercialUse.None, null));
        model.CreatedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(after, "an unreadable required date gets the time of import");
        model.LastSyncedAt.Should().Be(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), "a date without an offset is UTC");
        model.UpdatedAt.Should().BeNull();
        (model.SyncState!.MetadataOutcome, model.SyncState.MetadataCheckedAt)
            .Should().Be((MetadataOutcome.None, new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero)));
        model.SyncState.UpdatedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(after);

        var version = model.Versions.Single();
        version.CreatedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(after);
        (version.PublishedAt, version.BaseModelRaw).Should().Be((null, null));

        var file = version.Files.Single();
        (file.FileSizeBytes, file.Format, file.Precision, file.SizeType, file.PickleScanResult, file.VirusScanResult, file.LocalPath, file.HashSHA256)
            .Should().Be((null, FileFormat.Unknown, FilePrecision.Unknown, FileSizeType.Unknown, ScanResult.Pending, ScanResult.Pending, null, null));

        version.Images.Select(i => (i.Url, i.MediaType, i.ThumbnailFile)).Should().BeEquivalentTo(
            [("", (string?)null, (string?)null), ("file://::not a uri", "image", (string?)null)]);

        models.Single(m => m.Name == "Odd creator date").Creator!.CreatedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(after);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Import_LeavesTheSourceUnchanged(bool wal)
    {
        var path = Fixture(b =>
        {
            b.AddSetting(encryptedCivitaiApiKey: "FIXTURE-PROTECTED-KEY");
            b.AddLoraSource();
            for (var i = 0; i < 3; i++)
                b.AddImage(b.AddVersion(b.AddModel()), thumbnailData: [(byte)i], thumbnailMimeType: "image/jpeg");
        }, wal);
        var folder = Path.GetDirectoryName(path)!;
        var hash = SHA256.HashData(File.ReadAllBytes(path));
        string[] listing = [.. Directory.GetFiles(folder).Order()];
        var studio = await StudioAsync();

        var summary = await ImportAsync(studio, path, batchSize: 2);

        summary.Outcome.Should().Be("Completed", summary.Error);
        SHA256.HashData(File.ReadAllBytes(path)).Should().Equal(hash);
        Directory.GetFiles(folder).Order().Should().Equal(listing, "no side file is left beside the source");
    }

    [Fact]
    public async Task Import_DeletesTheSnapshot_AlsoOnFailureAndCancel()
    {
        var path = Fixture(b => b.AddModel());
        var studio = await StudioAsync();
        string[] Snapshots() => Directory.Exists(SnapshotRoot) ? Directory.GetFileSystemEntries(SnapshotRoot) : [];

        (await ImportAsync(studio, path)).Outcome.Should().Be("Completed");
        Snapshots().Should().BeEmpty();

        var failing = new Mock<IStudioSettingsStore>();
        failing.Setup(s => s.SaveImportedIfAbsentAsync(It.IsAny<ImportedSettings>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("fixture"));
        (await ImportAsync(studio, path, settings: failing.Object)).Outcome.Should().Be("Failed");
        Snapshots().Should().BeEmpty();

        using var cts = new CancellationTokenSource();
        var cancelling = new Mock<IStudioSettingsStore>();
        cancelling.Setup(s => s.SaveImportedIfAbsentAsync(It.IsAny<ImportedSettings>(), It.IsAny<CancellationToken>()))
            .Returns((ImportedSettings _, CancellationToken ct) =>
            {
                cts.Cancel();
                ct.ThrowIfCancellationRequested();
                return Task.FromResult<IReadOnlyList<string>>([]);
            });
        (await ImportAsync(studio, path, settings: cancelling.Object, ct: cts.Token)).Outcome.Should().Be("Cancelled");
        Snapshots().Should().BeEmpty();
    }

    [Fact]
    public async Task Import_ReportsProgress()
    {
        var path = Fixture(b =>
        {
            for (var i = 0; i < 3; i++)
                b.AddModel(civitaiId: 70 + i);
        });
        var studio = await StudioAsync();
        await SeedStudioAsync(studio, ctx => ctx.Models.Add(new Model { Name = "Studio model", CivitaiId = 71 }));
        var progress = new RecordingProgress();

        await ImportAsync(studio, path, batchSize: 2, progress: progress);

        progress.Reports.Should().Equal(
            new ImportProgress(ImportPhase.CopyingDatabase, 0, 0, null),
            new ImportProgress(ImportPhase.ImportingSettings, 0, 3, null),
            new ImportProgress(ImportPhase.ImportingLoras, 0, 3, null),
            new ImportProgress(ImportPhase.ImportingLoras, 2, 3, null),
            new ImportProgress(ImportPhase.ImportingLoras, 3, 3, null));
    }

    [Fact]
    public async Task Import_ReadsStudiosStateInOneSnapshot()
    {
        var path = Fixture(b => b.AddFile(b.AddVersion(b.AddModel("Old", civitaiId: 80)), localPath: @"X:\Fixture\Loras\old.safetensors"));
        var studio = await StudioAsync();
        // WAL, as startup sets it: a reader's snapshot never blocks a writer.
        await using (var ctx = studio.CreateDbContext())
            await ctx.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");

        // Between two statements of the state read, another writer adds a Studio row holding the old model's file. A read
        // without one snapshot would see it in the later statement (the paths) and skip the old model.
        var write = new BeforeFirst("FROM \"DismissedLegacyModels\"", () =>
        {
            using var other = studio.CreateDbContext();
            other.Models.Add(new Model
            {
                Name = "Written meanwhile",
                Versions = [new ModelVersion { Name = "v1", Files = [new ModelFile { FileName = "old.safetensors", LocalPath = @"X:\Fixture\Loras\old.safetensors" }] }],
            });
            other.SaveChanges();
        });

        var summary = await ImportAsync(new StudioTestDb(studio.File, write), path);

        write.Fired.Should().BeTrue();
        (summary.Outcome, summary.Added, summary.Skipped).Should().Be((ImportOutcomes.Completed, 1, 0), "the state is the snapshot its first statement saw");
    }

    /// <summary>Runs an action once, right before the first statement whose text holds <paramref name="marker"/>.</summary>
    private sealed class BeforeFirst(string marker, Action action) : DbCommandInterceptor
    {
        public bool Fired { get; private set; }

        public override ValueTask<InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(
            System.Data.Common.DbCommand command, CommandEventData eventData, InterceptionResult<System.Data.Common.DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (!Fired && command.CommandText.Contains(marker, StringComparison.Ordinal))
            {
                Fired = true;
                action();
            }

            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    [Fact]
    public async Task Import_SweepsStaleSnapshotFolders_AndNothingElse()
    {
        var path = Fixture(b => b.AddModel());
        var studio = await StudioAsync();
        Directory.CreateDirectory(SnapshotRoot);
        // Copies a killed run left behind, one with a file still open.
        var stale = Path.Combine(SnapshotRoot, "dn-studio-import-0123456789abcdef");
        var locked = Path.Combine(SnapshotRoot, "dn-studio-import-fedcba9876543210");
        foreach (var folder in new[] { stale, locked })
        {
            Directory.CreateDirectory(folder);
            await File.WriteAllBytesAsync(Path.Combine(folder, "Diffusion_Nexus-core.db"), [1, 2, 3]);
        }

        // Not the importer's: a longer prefix, another program's folder, a file with the prefix.
        var longer = Path.Combine(SnapshotRoot, "dn-studio-importer-keep");
        var other = Path.Combine(SnapshotRoot, "someone-else");
        var file = Path.Combine(SnapshotRoot, "dn-studio-import-a-file.txt");
        Directory.CreateDirectory(longer);
        Directory.CreateDirectory(other);
        await File.WriteAllTextAsync(file, "fixture");

        ImportRunSummary summary;
        using (new FileStream(Path.Combine(locked, "Diffusion_Nexus-core.db"), FileMode.Open, FileAccess.Read, FileShare.None))
            summary = await ImportAsync(studio, path);

        summary.Outcome.Should().Be(ImportOutcomes.Completed, "a folder that cannot be deleted is no reason to fail");
        Directory.Exists(stale).Should().BeFalse();
        Directory.Exists(longer).Should().BeTrue();
        Directory.Exists(other).Should().BeTrue();
        File.Exists(file).Should().BeTrue();
        Directory.GetDirectories(SnapshotRoot).Select(Path.GetFileName).Should().BeEquivalentTo(
            "dn-studio-importer-keep", "someone-else", "dn-studio-import-fedcba9876543210");
    }

    [Fact]
    public async Task Import_WritesALegacyImportsRow()
    {
        var path = Fixture(b => b.AddImage(b.AddVersion(b.AddModel()), thumbnailData: [1], thumbnailMimeType: "image/jpeg"));
        var studio = await StudioAsync();

        var summary = await ImportAsync(studio, path);
        var missing = await ImportAsync(studio, _dir.File("nowhere.db"));

        await using var ctx = studio.CreateDbContext();
        var rows = await ctx.LegacyImports.OrderBy(r => r.Id).ToListAsync();
        rows.Should().HaveCount(2);
        rows[0].Should().BeEquivalentTo(new
        {
            summary.StartedAt,
            summary.FinishedAt,
            SourcePath = path,
            Added = 1,
            Skipped = 0,
            Pictures = 1,
            Thumbnails = 1,
            Outcome = "Completed",
            Error = (string?)null,
            SettingsWritten = (string?)null,
        });
        (summary.FinishedAt >= summary.StartedAt).Should().BeTrue();

        (missing.Outcome, rows[1].Outcome, rows[1].SourcePath).Should().Be(("Failed", "Failed", _dir.File("nowhere.db")));
        rows[1].Error.Should().Be(missing.Error).And.Contain(_dir.File("nowhere.db"));
    }
}
