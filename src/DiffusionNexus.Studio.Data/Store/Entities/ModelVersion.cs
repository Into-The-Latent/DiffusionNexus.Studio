namespace DiffusionNexus.Studio.Data.Store.Entities;

/// <summary>One version of a model, with its files, preview pictures and trigger words.</summary>
/// <remarks>The old app's dead <c>BaseModel</c> column (#553) is not copied: <see cref="BaseModelRaw"/> is the base model.</remarks>
internal sealed class ModelVersion : BaseEntity
{
    /// <summary>Civitai model version ID.</summary>
    public int? CivitaiId { get; set; }

    public int ModelId { get; set; }

    /// <summary>The version's name ("v1.0", "High Noise", …).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Description or changelog.</summary>
    public string? Description { get; set; }

    /// <summary>The base model as Civitai spells it.</summary>
    public string? BaseModelRaw { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    /// <summary>Download URL of the primary file.</summary>
    public string? DownloadUrl { get; set; }

    /// <summary>Early access period in days (0 = none).</summary>
    public int EarlyAccessDays { get; set; }

    /// <summary>The user edited the version (trigger words, …), so a Civitai sync must not overwrite it.</summary>
    public bool IsUserEdited { get; set; }

    public int DownloadCount { get; set; }

    public int RatingCount { get; set; }

    public double Rating { get; set; }

    public int ThumbsUpCount { get; set; }

    public int ThumbsDownCount { get; set; }

    public Model? Model { get; set; }

    public ICollection<ModelFile> Files { get; set; } = new List<ModelFile>();

    public ICollection<ModelImage> Images { get; set; } = new List<ModelImage>();

    public ICollection<TriggerWord> TriggerWords { get; set; } = new List<TriggerWord>();
}
