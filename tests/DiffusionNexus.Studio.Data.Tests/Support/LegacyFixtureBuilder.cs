using Microsoft.Data.Sqlite;

namespace DiffusionNexus.Studio.Data.Tests.Support;

/// <summary>
/// Adds made-up rows to a <see cref="LegacyFixture"/> database. Every method takes the columns a test cares
/// about as optional named parameters and fills the rest with made-up values; each returns the new row's id.
/// Values are written through <see cref="SqliteParameter"/>s, which store dates as the same text the old app's
/// EF Core wrote (<c>yyyy-MM-dd HH:mm:ss.FFFFFFFzzz</c>, a <see cref="DateTime"/> without the offset).
/// </summary>
/// <remarks>
/// Enum columns take the old app's text (<c>"LORA"</c>, <c>"Matched"</c>, …) as plain strings, so a test can
/// also write text no enum knows. <see cref="Execute"/> writes anything else, such as odd date texts.
/// </remarks>
internal sealed class LegacyFixtureBuilder(SqliteConnection connection)
{
    /// <summary>The date a row gets when the test does not name one.</summary>
    public static readonly DateTimeOffset DefaultDate = new(2026, 3, 4, 5, 6, 7, TimeSpan.FromHours(1));

    private int _next;

    /// <summary>The old app's single settings row. Its id is what the folder and category rows point at.</summary>
    public int AddSetting(
        string? datasetStoragePath = null,
        string? encryptedCivitaiApiKey = null,
        string? encryptedHuggingfaceApiKey = null)
        => Insert("AppSettings",
            ("DatasetStoragePath", datasetStoragePath),
            ("EncryptedCivitaiApiKey", encryptedCivitaiApiKey),
            ("EncryptedHuggingfaceApiKey", encryptedHuggingfaceApiKey),
            // Columns Studio never reads.
            ("LoraViewerFilterJson", "{\"fixture\":true}"),
            ("FavoriteLoraSourcePath", @"X:\Fixture\Loras\Favorite"),
            ("AutoBackupIntervalDays", 1),
            ("AutoBackupIntervalHours", 0),
            ("BackupDatabaseEnabled", true),
            ("BackupDatasetImagesEnabled", false),
            ("DeleteEmptySourceFolders", false),
            ("GenerateVideoThumbnails", true),
            ("LoraUpdateCheckStalenessDays", 3),
            ("MaxBackups", 10),
            ("MergeLoraSources", false),
            ("ShowNsfw", false),
            ("ShowVideoPreview", true),
            ("SyncErrorRetryDays", 1),
            ("SyncNotIdentifiedRetryDays", 30),
            ("SyncThumbnailConcurrency", 4),
            ("UpdatedAt", DefaultDate),
            ("UseForgeStylePrompts", false));

    public int AddLoraSource(string? folderPath = null, bool isEnabled = true, int order = 0, int appSettingsId = 1)
        => Insert("LoraSources",
            ("AppSettingsId", appSettingsId),
            ("FolderPath", folderPath ?? $@"X:\Fixture\Loras\Source{Next()}"),
            ("IsEnabled", isEnabled),
            ("Order", order));

    public int AddGallery(string? folderPath = null, bool isEnabled = true, int order = 0, int appSettingsId = 1)
        => Insert("ImageGalleries",
            ("AppSettingsId", appSettingsId),
            ("CreatedAt", DefaultDate),
            ("FolderPath", folderPath ?? $@"X:\Fixture\Gallery{Next()}"),
            ("IsEnabled", isEnabled),
            ("Order", order));

    public int AddBaseModelFolder(string? folderPath = null, bool isEnabled = true, bool isDefault = false, int order = 0, int appSettingsId = 1)
        => Insert("BaseModelFolders",
            ("AppSettingsId", appSettingsId),
            ("CreatedAt", DefaultDate),
            ("FolderPath", folderPath ?? $@"X:\Fixture\BaseModels{Next()}"),
            ("IsDefault", isDefault),
            ("IsEnabled", isEnabled),
            ("Order", order));

    public int AddDatasetCategory(string? name = null, string? description = null, bool isDefault = false, int order = 0, int appSettingsId = 1)
        => Insert("DatasetCategories",
            ("AppSettingsId", appSettingsId),
            ("CreatedAt", DefaultDate),
            ("Description", description),
            ("IsDefault", isDefault),
            ("Name", name ?? $"Fixture category {Next()}"),
            ("Order", order));

    public int AddCreator(string? username = null, string? avatarUrl = null, DateTimeOffset? createdAt = null, DateTimeOffset? updatedAt = null)
        => Insert("Creators",
            ("AvatarUrl", avatarUrl),
            ("CreatedAt", createdAt ?? DefaultDate),
            ("UpdatedAt", updatedAt),
            ("Username", username ?? $"fixture_creator_{Next()}"));

    /// <summary>A tag; the normalized name defaults to the name lower case and trimmed, as the old app wrote it.</summary>
    public int AddTag(string? name = null, string? normalizedName = null)
    {
        name ??= $"Fixture Tag {Next()}";
        return Insert("Tags",
            ("Name", name),
            ("NormalizedName", normalizedName ?? name.Trim().ToLowerInvariant()));
    }

    /// <summary>Links a model to a tag. The link has no id of its own, so it returns the model's id.</summary>
    public int TagModel(int modelId, int tagId)
    {
        Insert("ModelTags", ("ModelId", modelId), ("TagId", tagId));
        return modelId;
    }

    public int AddModel(
        string? name = null,
        string type = "LORA",
        int? civitaiId = null,
        int? civitaiModelPageId = null,
        string? description = null,
        bool isNsfw = false,
        bool? userNsfwRating = null,
        string? originalNsfwRating = null,
        bool isPoi = false,
        string mode = "Available",
        string source = "CivitaiApi",
        DateTimeOffset? lastSyncedAt = null,
        DateTime? lastCheckedForUpdatesUtc = null,
        int totalVersionCount = 0,
        bool isUserEdited = false,
        string? userCategory = null,
        bool allowNoCredit = true,
        string allowCommercialUse = "None",
        bool allowDerivatives = true,
        bool allowDifferentLicense = false,
        int? creatorId = null,
        DateTimeOffset? createdAt = null,
        DateTimeOffset? updatedAt = null)
        => Insert("Models",
            ("AllowCommercialUse", allowCommercialUse),
            ("AllowDerivatives", allowDerivatives),
            ("AllowDifferentLicense", allowDifferentLicense),
            ("AllowNoCredit", allowNoCredit),
            ("CivitaiId", civitaiId),
            ("CivitaiModelPageId", civitaiModelPageId),
            ("CreatedAt", createdAt ?? DefaultDate),
            ("CreatorId", creatorId),
            ("Description", description),
            ("IsNsfw", isNsfw),
            ("IsPoi", isPoi),
            ("IsUserEdited", isUserEdited),
            ("LastCheckedForUpdatesUtc", lastCheckedForUpdatesUtc),
            ("LastSyncedAt", lastSyncedAt),
            ("Mode", mode),
            ("Name", name ?? $"Fixture LoRA {Next()}"),
            ("OriginalNsfwRating", originalNsfwRating),
            ("Source", source),
            ("TotalVersionCount", totalVersionCount),
            ("Type", type),
            ("UpdatedAt", updatedAt),
            ("UserCategory", userCategory),
            ("UserNsfwRating", userNsfwRating));

    public int AddVersion(
        int modelId,
        string name = "v1.0",
        int? civitaiId = null,
        string? baseModelRaw = "SDXL 1.0",
        string deadBaseModel = "SDXL",
        string? description = null,
        DateTimeOffset? publishedAt = null,
        string? downloadUrl = null,
        int earlyAccessDays = 0,
        bool isUserEdited = false,
        int downloadCount = 0,
        int ratingCount = 0,
        double rating = 0,
        int thumbsUpCount = 0,
        int thumbsDownCount = 0,
        DateTimeOffset? createdAt = null,
        DateTimeOffset? updatedAt = null)
        => Insert("ModelVersions",
            ("BaseModel", deadBaseModel),
            ("BaseModelRaw", baseModelRaw),
            ("CivitaiId", civitaiId),
            ("CreatedAt", createdAt ?? DefaultDate),
            ("Description", description),
            ("DownloadCount", downloadCount),
            ("DownloadUrl", downloadUrl),
            ("EarlyAccessDays", earlyAccessDays),
            ("IsUserEdited", isUserEdited),
            ("ModelId", modelId),
            ("Name", name),
            ("PublishedAt", publishedAt),
            ("Rating", rating),
            ("RatingCount", ratingCount),
            ("ThumbsDownCount", thumbsDownCount),
            ("ThumbsUpCount", thumbsUpCount),
            ("UpdatedAt", updatedAt));

    /// <summary>A file. The SHA-256 defaults to a made-up upper-case hash, as the old app stored them.</summary>
    public int AddFile(
        int versionId,
        string? fileName = null,
        string? localPath = null,
        double sizeKB = 2048.5,
        long? fileSizeBytes = null,
        string? hashSHA256 = null,
        string? hashAutoV1 = null,
        string? hashAutoV2 = null,
        string? hashCRC32 = null,
        string? hashBLAKE3 = null,
        int? civitaiId = null,
        string fileType = "Model",
        bool isPrimary = true,
        string format = "SafeTensor",
        string precision = "FP16",
        string sizeType = "Pruned",
        string? downloadUrl = null,
        string pickleScanResult = "Success",
        string? pickleScanMessage = null,
        string virusScanResult = "Success",
        DateTimeOffset? scannedAt = null,
        bool isLocalFileValid = true,
        DateTimeOffset? localFileVerifiedAt = null)
    {
        var n = Next();
        fileName ??= $"fixture_lora_{n}.safetensors";
        return Insert("ModelFiles",
            ("CivitaiId", civitaiId),
            ("DownloadUrl", downloadUrl),
            ("FileName", fileName),
            ("FileSizeBytes", fileSizeBytes),
            ("FileType", fileType),
            ("Format", format),
            ("HashAutoV1", hashAutoV1),
            ("HashAutoV2", hashAutoV2),
            ("HashBLAKE3", hashBLAKE3),
            ("HashCRC32", hashCRC32),
            ("HashSHA256", hashSHA256 ?? $"FA{n:X62}"),
            ("IsLocalFileValid", isLocalFileValid),
            ("IsPrimary", isPrimary),
            ("LocalFileVerifiedAt", localFileVerifiedAt),
            ("LocalPath", localPath ?? $@"X:\Fixture\Loras\{fileName}"),
            ("ModelVersionId", versionId),
            ("PickleScanMessage", pickleScanMessage),
            ("PickleScanResult", pickleScanResult),
            ("Precision", precision),
            ("ScannedAt", scannedAt),
            ("SizeKB", sizeKB),
            ("SizeType", sizeType),
            ("VirusScanResult", virusScanResult));
    }

    /// <summary>A preview picture. <paramref name="nsfwRating"/> is the int column (the old C# property <c>NsfwLevel</c>).</summary>
    public int AddImage(
        int versionId,
        string? url = null,
        long? civitaiId = null,
        string? mediaType = "image",
        int nsfwRating = 1,
        int width = 512,
        int height = 768,
        string? blurHash = null,
        int sortOrder = 0,
        DateTimeOffset? createdAt = null,
        int? postId = null,
        string? username = null,
        byte[]? thumbnailData = null,
        string? thumbnailMimeType = null,
        int? thumbnailWidth = null,
        int? thumbnailHeight = null,
        DateTimeOffset? thumbnailAttemptedAt = null,
        string? thumbnailFailure = null,
        string? prompt = null,
        string? negativePrompt = null,
        long? seed = null,
        int? steps = null,
        string? sampler = null,
        double? cfgScale = null,
        string? generationModel = null,
        double? denoisingStrength = null,
        int likeCount = 0,
        int heartCount = 0,
        int commentCount = 0)
        => Insert("ModelImages",
            ("BlurHash", blurHash),
            ("CfgScale", cfgScale),
            ("CivitaiId", civitaiId),
            ("CommentCount", commentCount),
            ("CreatedAt", createdAt),
            ("DenoisingStrength", denoisingStrength),
            ("GenerationModel", generationModel),
            ("HeartCount", heartCount),
            ("Height", height),
            ("LikeCount", likeCount),
            ("MediaType", mediaType),
            ("ModelVersionId", versionId),
            ("NegativePrompt", negativePrompt),
            ("NsfwRating", nsfwRating),
            ("PostId", postId),
            ("Prompt", prompt),
            ("Sampler", sampler),
            ("Seed", seed),
            ("SortOrder", sortOrder),
            ("Steps", steps),
            ("ThumbnailAttemptedAt", thumbnailAttemptedAt),
            ("ThumbnailData", thumbnailData),
            ("ThumbnailFailure", thumbnailFailure),
            ("ThumbnailHeight", thumbnailHeight),
            ("ThumbnailMimeType", thumbnailMimeType),
            ("ThumbnailWidth", thumbnailWidth),
            ("Url", url ?? $"https://image.civitai.com/fixture/{Next()}.jpeg"),
            ("Username", username),
            ("Width", width),
            // The dead columns Studio dropped, with values that must not leak into Studio.
            ("IsNsfw", true),
            ("NsfwLevel", "XXX"),
            ("IsLocalCacheValid", true),
            ("LocalCachePath", @"X:\Fixture\Cache\dead.jpeg"),
            ("CachedAt", DefaultDate),
            ("CachedFileSize", 12345L));

    public int AddTriggerWord(int versionId, string? word = null, int order = 0)
        => Insert("TriggerWords",
            ("ModelVersionId", versionId),
            ("Order", order),
            ("Word", word ?? $"fixture_trigger_{Next()}"));

    /// <summary>The model's sync state. Its key is the model's id, which it returns.</summary>
    public int AddSyncState(
        int modelId,
        string metadataOutcome = "Matched",
        DateTimeOffset? metadataCheckedAt = null,
        int metadataAttempts = 0,
        string? lastError = null,
        DateTimeOffset? tagsCheckedAt = null,
        DateTimeOffset? imagesCheckedAt = null,
        string? sidecarSignature = null,
        DateTimeOffset? headerCheckedAt = null,
        DateTimeOffset? updatedAt = null)
    {
        Insert("ModelSyncStates",
            ("ModelId", modelId),
            ("HeaderCheckedAt", headerCheckedAt),
            ("ImagesCheckedAt", imagesCheckedAt),
            ("LastError", lastError),
            ("MetadataAttempts", metadataAttempts),
            ("MetadataCheckedAt", metadataCheckedAt ?? DefaultDate),
            ("MetadataOutcome", metadataOutcome),
            ("SidecarSignature", sidecarSignature),
            ("TagsCheckedAt", tagsCheckedAt),
            ("UpdatedAt", updatedAt ?? DefaultDate));
        return modelId;
    }

    /// <summary>A word of the old tagger's vocabulary (not <see cref="AddTag"/>, which is a model's).</summary>
    public int AddGalleryTag(string? name = null)
        => Insert("ImageTags", ("CreatedAt", DefaultDate), ("Name", name ?? $"fixture_tag_{Next()}"));

    /// <summary>
    /// A gallery picture the old tagger rated. <paramref name="lastWriteUtc"/> must be UTC: the old app wrote no offset. The
    /// table's own <c>IsNsfw</c> says the opposite of the label: neither app may read it.
    /// </summary>
    public int AddGalleryRating(
        string? filePath = null,
        string ratingLabel = "general",
        double ratingScore = 0.9,
        long fileSizeBytes = 1000,
        DateTime? lastWriteUtc = null,
        DateTimeOffset? indexedAt = null,
        params (int TagId, double Confidence)[] tags)
    {
        var id = Insert("ImageMediaTagIndexes",
            ("CreatedAt", DefaultDate),
            ("FileLastWriteTimeUtc", lastWriteUtc ?? DefaultDate.UtcDateTime),
            ("FilePath", filePath ?? $@"X:\Fixture\Gallery\picture{Next()}.png"),
            ("FileSizeBytes", fileSizeBytes),
            ("IndexedAtUtc", indexedAt ?? DefaultDate),
            ("IsNsfw", ratingLabel is "general" or "sensitive"),
            ("RatingLabel", ratingLabel),
            ("RatingScore", ratingScore));
        foreach (var (tagId, confidence) in tags)
            Insert("ImageMediaTagAssignments", ("ImageMediaTagIndexId", id), ("ImageTagId", tagId), ("Confidence", confidence));

        return id;
    }

    /// <summary>The old user's own word on a gallery file.</summary>
    public int AddGalleryOverride(string filePath, bool isNsfw)
        => Insert("ImageRatingOverrides", ("CreatedAt", DefaultDate), ("FilePath", filePath), ("IsNsfw", isNsfw));

    /// <summary>An old app from before it had a tagger, or from before the user could overrule it.</summary>
    public void DropGalleryTables(bool onlyOverrides = false)
    {
        Execute("DROP TABLE \"ImageRatingOverrides\";");
        if (!onlyOverrides) Execute("DROP TABLE \"ImageMediaTagAssignments\"; DROP TABLE \"ImageTags\"; DROP TABLE \"ImageMediaTagIndexes\";");
    }

    /// <summary>Runs any SQL on the fixture, for values the methods above do not write (odd texts, dropped columns).</summary>
    public void Execute(string sql) => LegacyFixture.Execute(connection, sql);

    private int Next() => ++_next;

    private int Insert(string table, params (string Column, object? Value)[] values)
    {
        using var command = connection.CreateCommand();
        var columns = string.Join(", ", values.Select(v => $"\"{v.Column}\""));
        var parameters = string.Join(", ", values.Select((_, i) => $"$p{i}"));
        command.CommandText = $"INSERT INTO \"{table}\" ({columns}) VALUES ({parameters}); SELECT last_insert_rowid();";
        for (var i = 0; i < values.Length; i++)
            command.Parameters.AddWithValue($"$p{i}", values[i].Value ?? DBNull.Value);

        return Convert.ToInt32(command.ExecuteScalar());
    }
}
