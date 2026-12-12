using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Store.Entities;

namespace DiffusionNexus.Studio.Data.Legacy;

/// <summary>
/// Turns old rows into new Studio entities, column by column. It never fails on an odd value: an enum text no member
/// has becomes the enum's unknown or default member, and an unreadable required date stays default, so Studio's
/// context stamps the time of import. Creators, tags and thumbnail files are the importer's: they depend on what
/// Studio already has and on the disk.
/// </summary>
internal static class LegacyMapper
{
    /// <summary>
    /// The model with its versions, files, pictures, trigger words and sync state; no creator and no tags yet.
    /// <paramref name="thumbnailFiles"/> holds the file name written for a picture's thumbnail, by old picture id.
    /// </summary>
    public static Model ToModel(LegacyModel old, IReadOnlyDictionary<int, string> thumbnailFiles) => new()
    {
        LegacyId = old.Id,
        CivitaiId = old.CivitaiId,
        CivitaiModelPageId = old.CivitaiModelPageId,
        Name = old.Name,
        Description = old.Description,
        Type = Parse(old.Type, ModelType.Unknown),
        IsNsfw = old.IsNsfw,
        UserNsfwRating = old.UserNsfwRating,
        OriginalNsfwRating = old.OriginalNsfwRating,
        IsPoi = old.IsPoi,
        Mode = Parse(old.Mode, ModelMode.Available),
        Source = Parse(old.Source, DataSource.Unknown),
        LastSyncedAt = old.LastSyncedAt,
        LastCheckedForUpdatesUtc = old.LastCheckedForUpdatesUtc,
        TotalVersionCount = old.TotalVersionCount,
        IsUserEdited = old.IsUserEdited,
        // Null is the user's "inferred from the tags", so only a text that is there becomes a category.
        UserCategory = old.UserCategory is null ? null : Parse(old.UserCategory, CivitaiCategory.Unknown),
        AllowNoCredit = old.AllowNoCredit,
        AllowCommercialUse = Parse(old.AllowCommercialUse, CommercialUse.None),
        AllowDerivatives = old.AllowDerivatives,
        AllowDifferentLicense = old.AllowDifferentLicense,
        CreatedAt = old.CreatedAt ?? default,
        UpdatedAt = old.UpdatedAt,
        Versions = [.. old.Versions.OrderBy(v => v.Id).Select(v => ToVersion(v, thumbnailFiles))],
        SyncState = old.SyncState is null ? null : ToSyncState(old.SyncState),
    };

    public static Creator ToCreator(LegacyCreator old) => new()
    {
        Username = old.Username,
        AvatarUrl = old.AvatarUrl,
        CreatedAt = old.CreatedAt ?? default,
        UpdatedAt = old.UpdatedAt,
    };

    public static Tag ToTag(LegacyTag old) => new()
    {
        Name = old.Name,
        NormalizedName = old.NormalizedName,
    };

    /// <summary>"image/jpeg" is <c>jpg</c>, "image/webp" is <c>webp</c>; anything else, also none, is <c>bin</c>.</summary>
    public static string ThumbnailExtension(string? mimeType) =>
        string.Equals(mimeType, "image/jpeg", StringComparison.OrdinalIgnoreCase) ? "jpg"
        : string.Equals(mimeType, "image/webp", StringComparison.OrdinalIgnoreCase) ? "webp"
        : "bin";

    /// <summary>
    /// The member whose name matches <paramref name="text"/>, ignoring case; <paramref name="fallback"/> for an
    /// empty or unknown text. Names only: a number is no member name, and <see cref="Enum.TryParse{TEnum}(string, bool, out TEnum)"/>
    /// would turn "5" into a member the old app never wrote.
    /// </summary>
    public static TEnum Parse<TEnum>(string? text, TEnum fallback)
        where TEnum : struct, Enum
    {
        var name = text?.Trim();
        if (string.IsNullOrEmpty(name))
            return fallback;

        foreach (var member in Enum.GetValues<TEnum>())
        {
            if (string.Equals(member.ToString(), name, StringComparison.OrdinalIgnoreCase))
                return member;
        }

        return fallback;
    }

    /// <summary>
    /// The old bytes when there are any. Otherwise the size the old app showed, <c>round(SizeKB × 1024)</c>. A file
    /// of 0 bytes is no LoRA: 0 in both columns means the size was never known, so it stays null.
    /// </summary>
    public static long? FileSizeBytes(LegacyModelFile old)
    {
        if (old.FileSizeBytes is > 0)
            return old.FileSizeBytes;

        var bytes = Math.Round(old.SizeKB * 1024, MidpointRounding.AwayFromZero);
        return bytes is >= 1 and < long.MaxValue ? (long)bytes : null;
    }

    private static ModelVersion ToVersion(LegacyModelVersion old, IReadOnlyDictionary<int, string> thumbnailFiles) => new()
    {
        CivitaiId = old.CivitaiId,
        Name = old.Name,
        Description = old.Description,
        BaseModelRaw = old.BaseModelRaw,
        PublishedAt = old.PublishedAt,
        DownloadUrl = old.DownloadUrl,
        EarlyAccessDays = old.EarlyAccessDays,
        IsUserEdited = old.IsUserEdited,
        DownloadCount = old.DownloadCount,
        RatingCount = old.RatingCount,
        Rating = old.Rating,
        ThumbsUpCount = old.ThumbsUpCount,
        ThumbsDownCount = old.ThumbsDownCount,
        CreatedAt = old.CreatedAt ?? default,
        UpdatedAt = old.UpdatedAt,
        Files = [.. old.Files.OrderBy(f => f.Id).Select(ToFile)],
        Images = [.. old.Images.OrderBy(i => i.Id).Select(i => ToImage(i, thumbnailFiles.GetValueOrDefault(i.Id)))],
        TriggerWords = [.. old.TriggerWords.OrderBy(t => t.Id).Select(ToTriggerWord)],
    };

    private static ModelFile ToFile(LegacyModelFile old) => new()
    {
        CivitaiId = old.CivitaiId,
        FileName = old.FileName,
        FileSizeBytes = FileSizeBytes(old),
        FileType = old.FileType,
        IsPrimary = old.IsPrimary,
        Format = Parse(old.Format, FileFormat.Unknown),
        Precision = Parse(old.Precision, FilePrecision.Unknown),
        SizeType = Parse(old.SizeType, FileSizeType.Unknown),
        DownloadUrl = old.DownloadUrl,
        PickleScanResult = Parse(old.PickleScanResult, ScanResult.Pending),
        PickleScanMessage = old.PickleScanMessage,
        VirusScanResult = Parse(old.VirusScanResult, ScanResult.Pending),
        ScannedAt = old.ScannedAt,
        HashAutoV1 = old.HashAutoV1,
        HashAutoV2 = old.HashAutoV2,
        // The old app stored it upper case; the column's converter would lower it too, but the entity says what is stored.
        HashSHA256 = old.HashSHA256?.ToLowerInvariant(),
        HashCRC32 = old.HashCRC32,
        HashBLAKE3 = old.HashBLAKE3,
        LocalPath = old.LocalPath,
        IsLocalFileValid = old.IsLocalFileValid,
        LocalFileVerifiedAt = old.LocalFileVerifiedAt,
    };

    private static ModelImage ToImage(LegacyModelImage old, string? thumbnailFile) => new()
    {
        CivitaiId = old.CivitaiId,
        Url = old.Url,
        MediaType = old.MediaType,
        NsfwRating = (NsfwLevel)old.NsfwRating,
        Width = old.Width,
        Height = old.Height,
        BlurHash = old.BlurHash,
        SortOrder = old.SortOrder,
        CreatedAt = old.CreatedAt,
        PostId = old.PostId,
        Username = old.Username,
        ThumbnailFile = thumbnailFile,
        ThumbnailMimeType = old.ThumbnailMimeType,
        ThumbnailWidth = old.ThumbnailWidth,
        ThumbnailHeight = old.ThumbnailHeight,
        ThumbnailAttemptedAt = old.ThumbnailAttemptedAt,
        ThumbnailFailure = old.ThumbnailFailure,
        Prompt = old.Prompt,
        NegativePrompt = old.NegativePrompt,
        Seed = old.Seed,
        Steps = old.Steps,
        Sampler = old.Sampler,
        CfgScale = old.CfgScale,
        GenerationModel = old.GenerationModel,
        DenoisingStrength = old.DenoisingStrength,
        LikeCount = old.LikeCount,
        HeartCount = old.HeartCount,
        CommentCount = old.CommentCount,
    };

    private static TriggerWord ToTriggerWord(LegacyTriggerWord old) => new()
    {
        Word = old.Word,
        Order = old.Order,
    };

    private static ModelSyncState ToSyncState(LegacyModelSyncState old)
    {
        var state = new ModelSyncState
        {
            MetadataCheckedAt = old.MetadataCheckedAt,
            MetadataOutcome = Parse(old.MetadataOutcome, MetadataOutcome.None),
            MetadataAttempts = old.MetadataAttempts,
            LastError = old.LastError,
            TagsCheckedAt = old.TagsCheckedAt,
            ImagesCheckedAt = old.ImagesCheckedAt,
            SidecarSignature = old.SidecarSignature,
            HeaderCheckedAt = old.HeaderCheckedAt,
        };

        // Required in Studio. An unreadable old value keeps the entity's own default: the time of import.
        if (old.UpdatedAt is { } updated)
            state.UpdatedAt = updated;

        return state;
    }
}
