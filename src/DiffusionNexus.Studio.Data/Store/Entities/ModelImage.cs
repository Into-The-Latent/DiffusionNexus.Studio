using DiffusionNexus.Studio.Core.Library;

namespace DiffusionNexus.Studio.Data.Store.Entities;

/// <summary>A preview picture (or video) of a model version. Its thumbnail is a file in the thumbnail folder.</summary>
/// <remarks>
/// Not copied from the old app: the dead <c>IsNsfw</c> and text <c>NsfwLevel</c> columns (#631), the
/// <c>ThumbnailData</c> blob, and the never-filled full-image cache columns.
/// </remarks>
internal sealed class ModelImage
{
    public int Id { get; set; }

    /// <summary>Civitai image ID.</summary>
    public long? CivitaiId { get; set; }

    public int ModelVersionId { get; set; }

    /// <summary>The picture's URL on Civitai, where it can be downloaded again.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>"image" or "video" as Civitai sends it. Null for old entries.</summary>
    public string? MediaType { get; set; }

    /// <summary>Civitai's rating bitmask; <see cref="NsfwLevel.None"/> when unrated. Stored as its number.</summary>
    public NsfwLevel NsfwRating { get; set; } = NsfwLevel.None;

    public int Width { get; set; }

    public int Height { get; set; }

    public string? BlurHash { get; set; }

    /// <summary>Display order; 0 is the primary picture.</summary>
    public int SortOrder { get; set; }

    /// <summary>When the picture was created on Civitai.</summary>
    public DateTimeOffset? CreatedAt { get; set; }

    public int? PostId { get; set; }

    /// <summary>Who made the picture.</summary>
    public string? Username { get; set; }

    /// <summary>
    /// The thumbnail's file name inside the thumbnail folder (for example <c>3f2a….webp</c>). Null means
    /// there is no stored thumbnail.
    /// </summary>
    public string? ThumbnailFile { get; set; }

    public string? ThumbnailMimeType { get; set; }

    public int? ThumbnailWidth { get; set; }

    public int? ThumbnailHeight { get; set; }

    /// <summary>When the thumbnail pipeline last tried to make the thumbnail.</summary>
    public DateTimeOffset? ThumbnailAttemptedAt { get; set; }

    /// <summary>Why the last attempt failed; null after a success.</summary>
    public string? ThumbnailFailure { get; set; }

    public string? Prompt { get; set; }

    public string? NegativePrompt { get; set; }

    public long? Seed { get; set; }

    public int? Steps { get; set; }

    public string? Sampler { get; set; }

    public double? CfgScale { get; set; }

    /// <summary>The model the picture was generated with.</summary>
    public string? GenerationModel { get; set; }

    public double? DenoisingStrength { get; set; }

    public int LikeCount { get; set; }

    public int HeartCount { get; set; }

    public int CommentCount { get; set; }

    public ModelVersion? ModelVersion { get; set; }
}
