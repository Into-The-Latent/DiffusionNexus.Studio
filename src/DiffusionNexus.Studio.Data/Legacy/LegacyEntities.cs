namespace DiffusionNexus.Studio.Data.Legacy;

// The old app's rows as the import reads them: only the columns the import needs, under the old column names.
// Separate small classes, never Studio's entities. Enums are plain text (the old app stored their names), so an
// unknown name reads as text and the import decides what it means. Dates are read tolerantly: a text that is not
// a date reads as null (LegacyDbContext.LegacyDateConverter).

/// <summary>A row of the old <c>Models</c> table.</summary>
internal sealed class LegacyModel
{
    public int Id { get; set; }

    public int? CivitaiId { get; set; }

    public int? CivitaiModelPageId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    /// <summary>The old <c>ModelType</c> name ("LORA", "VAE", …).</summary>
    public string? Type { get; set; }

    public bool IsNsfw { get; set; }

    public bool? UserNsfwRating { get; set; }

    public string? OriginalNsfwRating { get; set; }

    public bool IsPoi { get; set; }

    /// <summary>The old <c>ModelMode</c> name.</summary>
    public string? Mode { get; set; }

    /// <summary>The old <c>DataSource</c> name.</summary>
    public string? Source { get; set; }

    public DateTimeOffset? LastSyncedAt { get; set; }

    /// <summary>A <see cref="DateTime"/> in the old app, written without an offset; it was always UTC.</summary>
    public DateTimeOffset? LastCheckedForUpdatesUtc { get; set; }

    public int TotalVersionCount { get; set; }

    public bool IsUserEdited { get; set; }

    /// <summary>The old <c>CivitaiCategory</c> name; null means inferred from the tags.</summary>
    public string? UserCategory { get; set; }

    public bool AllowNoCredit { get; set; }

    /// <summary>The old <c>CommercialUse</c> name.</summary>
    public string? AllowCommercialUse { get; set; }

    public bool AllowDerivatives { get; set; }

    public bool AllowDifferentLicense { get; set; }

    public int? CreatorId { get; set; }

    public DateTimeOffset? CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public LegacyCreator? Creator { get; set; }

    public List<LegacyModelVersion> Versions { get; set; } = [];

    public List<LegacyModelTag> Tags { get; set; } = [];

    public LegacyModelSyncState? SyncState { get; set; }
}

/// <summary>A row of the old <c>ModelVersions</c> table. The dead <c>BaseModel</c> column is not read.</summary>
internal sealed class LegacyModelVersion
{
    public int Id { get; set; }

    public int? CivitaiId { get; set; }

    public int ModelId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public string? BaseModelRaw { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    public string? DownloadUrl { get; set; }

    public int EarlyAccessDays { get; set; }

    public bool IsUserEdited { get; set; }

    public int DownloadCount { get; set; }

    public int RatingCount { get; set; }

    public double Rating { get; set; }

    public int ThumbsUpCount { get; set; }

    public int ThumbsDownCount { get; set; }

    public DateTimeOffset? CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public List<LegacyModelFile> Files { get; set; } = [];

    public List<LegacyModelImage> Images { get; set; } = [];

    public List<LegacyTriggerWord> TriggerWords { get; set; } = [];
}

/// <summary>A row of the old <c>ModelFiles</c> table.</summary>
internal sealed class LegacyModelFile
{
    public int Id { get; set; }

    public int? CivitaiId { get; set; }

    public int ModelVersionId { get; set; }

    public string FileName { get; set; } = string.Empty;

    /// <summary>The size the old app showed; the import computes the bytes from it when <see cref="FileSizeBytes"/> is empty.</summary>
    public double SizeKB { get; set; }

    public long? FileSizeBytes { get; set; }

    public string FileType { get; set; } = string.Empty;

    public bool IsPrimary { get; set; }

    /// <summary>The old <c>FileFormat</c> name.</summary>
    public string? Format { get; set; }

    /// <summary>The old <c>FilePrecision</c> name.</summary>
    public string? Precision { get; set; }

    /// <summary>The old <c>FileSizeType</c> name.</summary>
    public string? SizeType { get; set; }

    public string? DownloadUrl { get; set; }

    /// <summary>The old <c>ScanResult</c> name.</summary>
    public string? PickleScanResult { get; set; }

    public string? PickleScanMessage { get; set; }

    /// <summary>The old <c>ScanResult</c> name.</summary>
    public string? VirusScanResult { get; set; }

    public DateTimeOffset? ScannedAt { get; set; }

    public string? HashAutoV1 { get; set; }

    public string? HashAutoV2 { get; set; }

    /// <summary>Upper case in the old app; the import lower-cases it.</summary>
    public string? HashSHA256 { get; set; }

    public string? HashCRC32 { get; set; }

    public string? HashBLAKE3 { get; set; }

    public string? LocalPath { get; set; }

    public bool IsLocalFileValid { get; set; }

    public DateTimeOffset? LocalFileVerifiedAt { get; set; }
}

/// <summary>
/// A row of the old <c>ModelImages</c> table, without its thumbnail bytes: those are in
/// <see cref="LegacyImageThumbnail"/>, read only when asked for. The dead <c>IsNsfw</c>, text <c>NsfwLevel</c> and
/// cache columns are not read.
/// </summary>
internal sealed class LegacyModelImage
{
    public int Id { get; set; }

    public long? CivitaiId { get; set; }

    public int ModelVersionId { get; set; }

    public string Url { get; set; } = string.Empty;

    public string? MediaType { get; set; }

    /// <summary>The int column <c>NsfwRating</c> (the old C# property <c>NsfwLevel</c>): Civitai's bitmask.</summary>
    public int NsfwRating { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }

    public string? BlurHash { get; set; }

    public int SortOrder { get; set; }

    public DateTimeOffset? CreatedAt { get; set; }

    public int? PostId { get; set; }

    public string? Username { get; set; }

    /// <summary>"image/jpeg", "image/webp", …; chooses the thumbnail file's extension.</summary>
    public string? ThumbnailMimeType { get; set; }

    public int? ThumbnailWidth { get; set; }

    public int? ThumbnailHeight { get; set; }

    public DateTimeOffset? ThumbnailAttemptedAt { get; set; }

    public string? ThumbnailFailure { get; set; }

    public string? Prompt { get; set; }

    public string? NegativePrompt { get; set; }

    public long? Seed { get; set; }

    public int? Steps { get; set; }

    public string? Sampler { get; set; }

    public double? CfgScale { get; set; }

    public string? GenerationModel { get; set; }

    public double? DenoisingStrength { get; set; }

    public int LikeCount { get; set; }

    public int HeartCount { get; set; }

    public int CommentCount { get; set; }

    /// <summary>The thumbnail bytes. Loaded only through an explicit <c>Include</c> or the <c>ImageThumbnails</c> set.</summary>
    public LegacyImageThumbnail? Thumbnail { get; set; }
}

/// <summary>
/// The thumbnail bytes of an old <c>ModelImages</c> row: the same table and key, split off so a query for pictures
/// never loads them by accident. About 80% of the old file is these bytes.
/// </summary>
internal sealed class LegacyImageThumbnail
{
    /// <summary>The picture's <see cref="LegacyModelImage.Id"/>.</summary>
    public int Id { get; set; }

    /// <summary>Null or empty means the picture has no stored thumbnail.</summary>
    public byte[]? ThumbnailData { get; set; }
}

/// <summary>A row of the old <c>TriggerWords</c> table.</summary>
internal sealed class LegacyTriggerWord
{
    public int Id { get; set; }

    public int ModelVersionId { get; set; }

    public string Word { get; set; } = string.Empty;

    public int Order { get; set; }
}

/// <summary>A row of the old <c>Creators</c> table.</summary>
internal sealed class LegacyCreator
{
    public int Id { get; set; }

    public string Username { get; set; } = string.Empty;

    public string? AvatarUrl { get; set; }

    public DateTimeOffset? CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }
}

/// <summary>A row of the old <c>Tags</c> table.</summary>
internal sealed class LegacyTag
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string NormalizedName { get; set; } = string.Empty;
}

/// <summary>A row of the old <c>ModelTags</c> table.</summary>
internal sealed class LegacyModelTag
{
    public int ModelId { get; set; }

    public int TagId { get; set; }

    public LegacyTag? Tag { get; set; }
}

/// <summary>A row of the old <c>ModelSyncStates</c> table.</summary>
internal sealed class LegacyModelSyncState
{
    public int ModelId { get; set; }

    public DateTimeOffset? MetadataCheckedAt { get; set; }

    /// <summary>The old <c>SyncOutcome</c> name; Studio's <c>MetadataOutcome</c> has the same member names.</summary>
    public string? MetadataOutcome { get; set; }

    public int MetadataAttempts { get; set; }

    public string? LastError { get; set; }

    public DateTimeOffset? TagsCheckedAt { get; set; }

    public DateTimeOffset? ImagesCheckedAt { get; set; }

    public string? SidecarSignature { get; set; }

    public DateTimeOffset? HeaderCheckedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }
}

/// <summary>The old app's single settings row: the parts Studio brings over.</summary>
internal sealed class LegacyAppSettings
{
    public int Id { get; set; }

    public string? DatasetStoragePath { get; set; }

    /// <summary>DPAPI-encrypted for the current Windows user; copied as it is, never decrypted here.</summary>
    public string? EncryptedCivitaiApiKey { get; set; }

    /// <summary>DPAPI-encrypted for the current Windows user; copied as it is, never decrypted here.</summary>
    public string? EncryptedHuggingfaceApiKey { get; set; }
}

/// <summary>A row of the old <c>LoraSources</c> table: a LoRA folder.</summary>
internal sealed class LegacyLoraSource
{
    public int Id { get; set; }

    public string FolderPath { get; set; } = string.Empty;

    public bool IsEnabled { get; set; }

    public int Order { get; set; }
}

/// <summary>A row of the old <c>ImageGalleries</c> table: an image gallery folder.</summary>
internal sealed class LegacyImageGallery
{
    public int Id { get; set; }

    public string FolderPath { get; set; } = string.Empty;

    public bool IsEnabled { get; set; }

    public int Order { get; set; }
}

/// <summary>A row of the old <c>BaseModelFolders</c> table.</summary>
internal sealed class LegacyBaseModelFolder
{
    public int Id { get; set; }

    public string FolderPath { get; set; } = string.Empty;

    public bool IsEnabled { get; set; }

    public bool IsDefault { get; set; }

    public int Order { get; set; }
}

/// <summary>A row of the old <c>DatasetCategories</c> table.</summary>
internal sealed class LegacyDatasetCategory
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public bool IsDefault { get; set; }

    public int Order { get; set; }
}
