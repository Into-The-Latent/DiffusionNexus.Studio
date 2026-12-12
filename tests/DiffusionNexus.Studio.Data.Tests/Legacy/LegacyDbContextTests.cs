using DiffusionNexus.Studio.Data.Legacy;
using DiffusionNexus.Studio.Data.Tests.Support;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DiffusionNexus.Studio.Data.Tests.Legacy;

/// <summary>The legacy model reads the fixture (the old schema) as the importer will: every mapped column, tolerantly.</summary>
public class LegacyDbContextTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    // A rollback-journal fixture stands in for a snapshot copy: like the copy, it is one file and leaves nothing beside it.
    private LegacyDbContext Context(string path) => new(LegacyDbContext.SnapshotConnectionString(path));

    [Fact]
    public void RequiredColumns_AreWhatTheModelMaps()
    {
        var columns = LegacyDbContext.RequiredColumns;

        columns.Select(c => c.Table).Distinct().Should().BeEquivalentTo(
            "Models", "ModelVersions", "ModelFiles", "ModelImages", "TriggerWords", "Creators", "Tags", "ModelTags",
            "ModelSyncStates", "AppSettings", "LoraSources", "ImageGalleries", "BaseModelFolders", "DatasetCategories");

        columns.Should().Contain([
            ("Models", "UserNsfwRating"),
            ("Models", "LastCheckedForUpdatesUtc"),
            ("ModelFiles", "SizeKB"),
            ("ModelImages", "NsfwRating"),
            ("ModelImages", "ThumbnailData"),
            ("ModelImages", "ThumbnailMimeType"),
            ("AppSettings", "EncryptedCivitaiApiKey"),
            ("BaseModelFolders", "IsDefault"),
            ("DatasetCategories", "Order"),
        ]);

        // The dead columns Studio dropped are not read, so a database without them is not "too old".
        columns.Should().NotContain([
            ("ModelVersions", "BaseModel"),
            ("ModelImages", "IsNsfw"),
            ("ModelImages", "NsfwLevel"),
            ("ModelImages", "LocalCachePath"),
            ("ModelImages", "IsLocalCacheValid"),
            ("ModelImages", "CachedAt"),
            ("ModelImages", "CachedFileSize"),
        ]);

        columns.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task Reads_TheWholeGraph()
    {
        var created = new DateTimeOffset(2025, 12, 24, 18, 30, 15, 123, TimeSpan.FromHours(2)).AddTicks(4567);
        var checkedUtc = new DateTime(2026, 5, 6, 7, 8, 9, DateTimeKind.Utc);
        int modelId = 0, imageId = 0;

        var path = LegacyFixture.Create(_dir.Path, b =>
        {
            var creator = b.AddCreator(username: "fixture_artist", avatarUrl: "https://image.civitai.com/fixture/avatar.png");
            modelId = b.AddModel(name: "Fixture Style", type: "LORA", civitaiId: 101, civitaiModelPageId: 100, creatorId: creator,
                userNsfwRating: true, originalNsfwRating: "PG-13", isUserEdited: true, userCategory: "Style",
                mode: "Archived", source: "LocalFile", allowCommercialUse: "Sell", lastCheckedForUpdatesUtc: checkedUtc,
                createdAt: created, totalVersionCount: 2);
            b.TagModel(modelId, b.AddTag("Anime Style"));
            b.AddSyncState(modelId, metadataOutcome: "Sidecar", metadataAttempts: 2, sidecarSignature: "");

            var version = b.AddVersion(modelId, name: "v2", civitaiId: 201, baseModelRaw: "Illustrious", isUserEdited: true, rating: 4.5);
            b.AddFile(version, localPath: @"X:\Fixture\Loras\Style.safetensors", sizeKB: 1.5, hashSHA256: "ABCDEF", format: "SafeTensor");
            imageId = b.AddImage(version, nsfwRating: 4, thumbnailData: [9, 8, 7], thumbnailMimeType: "image/webp", sortOrder: 0);
            b.AddTriggerWord(version, "fixture_style", order: 1);

            b.AddSetting(datasetStoragePath: @"X:\Fixture\Datasets", encryptedCivitaiApiKey: "fixture-protected-civitai",
                encryptedHuggingfaceApiKey: "fixture-protected-hf");
            b.AddLoraSource(@"X:\Fixture\Loras", isEnabled: false, order: 2);
            b.AddGallery(@"X:\Fixture\Gallery", order: 1);
            b.AddBaseModelFolder(@"X:\Fixture\BaseModels", isDefault: true);
            b.AddDatasetCategory("Characters", "Fixture people", isDefault: true, order: 3);
        });

        await using var ctx = Context(path);
        var model = await ctx.Models
            .Include(m => m.Creator)
            .Include(m => m.Tags).ThenInclude(t => t.Tag)
            .Include(m => m.SyncState)
            .Include(m => m.Versions).ThenInclude(v => v.Files)
            .Include(m => m.Versions).ThenInclude(v => v.Images)
            .Include(m => m.Versions).ThenInclude(v => v.TriggerWords)
            .AsSplitQuery()
            .SingleAsync();

        model.Id.Should().Be(modelId);
        model.Name.Should().Be("Fixture Style");
        (model.Type, model.Mode, model.Source, model.AllowCommercialUse, model.UserCategory)
            .Should().Be(("LORA", "Archived", "LocalFile", "Sell", "Style"));
        (model.CivitaiId, model.CivitaiModelPageId, model.TotalVersionCount).Should().Be((101, 100, 2));
        (model.UserNsfwRating, model.OriginalNsfwRating, model.IsUserEdited).Should().Be((true, "PG-13", true));
        model.CreatedAt.Should().Be(created);
        model.CreatedAt!.Value.Offset.Should().Be(TimeSpan.FromHours(2), "the old offset is kept");
        model.LastCheckedForUpdatesUtc.Should().Be(new DateTimeOffset(checkedUtc), "a date without an offset was written as UTC");
        model.Creator!.Username.Should().Be("fixture_artist");
        model.Tags.Single().Tag!.NormalizedName.Should().Be("anime style");
        (model.SyncState!.MetadataOutcome, model.SyncState.MetadataAttempts, model.SyncState.SidecarSignature).Should().Be(("Sidecar", 2, ""));

        var version = model.Versions.Single();
        (version.Name, version.CivitaiId, version.BaseModelRaw, version.IsUserEdited, version.Rating).Should().Be(("v2", 201, "Illustrious", true, 4.5));

        var file = version.Files.Single();
        (file.LocalPath, file.SizeKB, file.FileSizeBytes, file.HashSHA256, file.Format)
            .Should().Be((@"X:\Fixture\Loras\Style.safetensors", 1.5, null, "ABCDEF", "SafeTensor"));

        var image = version.Images.Single();
        (image.NsfwRating, image.ThumbnailMimeType).Should().Be((4, "image/webp"));
        image.Thumbnail.Should().BeNull("the thumbnail bytes are only read when asked for");
        version.TriggerWords.Single().Word.Should().Be("fixture_style");

        (await ctx.ImageThumbnails.SingleAsync(t => t.Id == imageId)).ThumbnailData.Should().Equal(9, 8, 7);

        var settings = await ctx.AppSettings.SingleAsync();
        (settings.DatasetStoragePath, settings.EncryptedCivitaiApiKey, settings.EncryptedHuggingfaceApiKey)
            .Should().Be((@"X:\Fixture\Datasets", "fixture-protected-civitai", "fixture-protected-hf"));
        (await ctx.LoraSources.SingleAsync()).Should().BeEquivalentTo(new { FolderPath = @"X:\Fixture\Loras", IsEnabled = false, Order = 2 });
        (await ctx.ImageGalleries.SingleAsync()).Should().BeEquivalentTo(new { FolderPath = @"X:\Fixture\Gallery", IsEnabled = true, Order = 1 });
        (await ctx.BaseModelFolders.SingleAsync()).Should().BeEquivalentTo(new { FolderPath = @"X:\Fixture\BaseModels", IsDefault = true });
        (await ctx.DatasetCategories.SingleAsync()).Should().BeEquivalentTo(new { Name = "Characters", Description = "Fixture people", IsDefault = true, Order = 3 });
    }

    [Fact]
    public void Pictures_AreQueriedWithoutTheThumbnailBytes()
    {
        var path = LegacyFixture.Create(_dir.Path);
        using var ctx = Context(path);

        ctx.ModelImages.ToQueryString().Should().NotContain("ThumbnailData");
        ctx.ModelVersions.Include(v => v.Images).ToQueryString().Should().NotContain("ThumbnailData");
        ctx.ImageThumbnails.ToQueryString().Should().Contain("ThumbnailData");
    }

    [Fact]
    public async Task OddDateText_ReadsAsNull_AndTheRowStillReads()
    {
        var path = LegacyFixture.Create(_dir.Path, b =>
        {
            var model = b.AddModel(name: "Odd dates");
            b.AddVersion(model);
            b.Execute($"UPDATE \"Models\" SET \"CreatedAt\" = 'not a date', \"LastSyncedAt\" = '' WHERE \"Id\" = {model};");
            b.Execute($"UPDATE \"ModelVersions\" SET \"PublishedAt\" = 12345 WHERE \"ModelId\" = {model};");
        });

        await using var ctx = Context(path);
        var model = await ctx.Models.Include(m => m.Versions).SingleAsync();

        model.Name.Should().Be("Odd dates");
        model.CreatedAt.Should().BeNull();
        model.LastSyncedAt.Should().BeNull();
        model.Versions.Single().PublishedAt.Should().BeNull("a number is not a date text the old app wrote");
    }

    [Fact]
    public async Task UnknownEnumText_ReadsAsText()
    {
        var path = LegacyFixture.Create(_dir.Path, b =>
        {
            var model = b.AddModel(type: "SomethingNew", mode: "Gone", userCategory: "Unheard");
            b.AddSyncState(model, metadataOutcome: "Teleported");
        });

        await using var ctx = Context(path);
        var model = await ctx.Models.Include(m => m.SyncState).SingleAsync();

        (model.Type, model.Mode, model.UserCategory, model.SyncState!.MetadataOutcome)
            .Should().Be(("SomethingNew", "Gone", "Unheard", "Teleported"));
    }
}
