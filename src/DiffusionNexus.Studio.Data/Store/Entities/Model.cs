namespace DiffusionNexus.Studio.Data.Store.Entities;

/// <summary>A model from Civitai (a LoRA, a checkpoint, …) or found on disk. It has one or more versions.</summary>
internal sealed class Model : BaseEntity
{
    /// <summary>Civitai model ID. Null if the model was found locally without a Civitai match.</summary>
    public int? CivitaiId { get; set; }

    /// <summary>
    /// Civitai model page ID, used for grouping. Unlike <see cref="CivitaiId"/> (unique) it is set on
    /// every model of the same Civitai page, so they can be shown as one tile.
    /// </summary>
    public int? CivitaiModelPageId { get; set; }

    /// <summary>The old app's <c>Models.Id</c>, so the import recognises a row it already brought over.</summary>
    public int? LegacyId { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>The description (HTML from Civitai).</summary>
    public string? Description { get; set; }

    public ModelType Type { get; set; } = ModelType.Unknown;

    /// <summary>Whether the creator flagged the model as NSFW.</summary>
    public bool IsNsfw { get; set; }

    /// <summary>
    /// The user's rating: <c>false</c> = SFW, <c>true</c> = NSFW, <c>null</c> = never rated, so Civitai's
    /// ratings and the creator's flag decide. Once set, no metadata sync writes it.
    /// </summary>
    public bool? UserNsfwRating { get; set; }

    /// <summary>What Civitai said when the user first rated the model ("XXX", "PG-13", "unrated", …). Null while never rated.</summary>
    public string? OriginalNsfwRating { get; set; }

    /// <summary>Whether this is a person-of-interest model.</summary>
    public bool IsPoi { get; set; }

    public ModelMode Mode { get; set; } = ModelMode.Available;

    public DataSource Source { get; set; } = DataSource.Unknown;

    /// <summary>When the data was last synced from Civitai.</summary>
    public DateTimeOffset? LastSyncedAt { get; set; }

    /// <summary>When Civitai was last asked for other versions. Null = never, so no "more versions" badge.</summary>
    public DateTimeOffset? LastCheckedForUpdatesUtc { get; set; }

    /// <summary>How many versions Civitai has for this model page, as of the last check.</summary>
    public int TotalVersionCount { get; set; }

    /// <summary>The user edited the model (description, thumbnail, tags), so a Civitai sync must not overwrite it.</summary>
    public bool IsUserEdited { get; set; }

    /// <summary>The user's category. Null means the category is inferred from the tags.</summary>
    public CivitaiCategory? UserCategory { get; set; }

    public bool AllowNoCredit { get; set; }

    public CommercialUse AllowCommercialUse { get; set; } = CommercialUse.None;

    public bool AllowDerivatives { get; set; }

    public bool AllowDifferentLicense { get; set; }

    public int? CreatorId { get; set; }

    public Creator? Creator { get; set; }

    public ICollection<ModelVersion> Versions { get; set; } = new List<ModelVersion>();

    public ICollection<ModelTag> Tags { get; set; } = new List<ModelTag>();

    /// <summary>What the old app's library sync last tried for this model; null when it never recorded anything.</summary>
    public ModelSyncState? SyncState { get; set; }
}
