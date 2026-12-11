namespace DiffusionNexus.Studio.Data.Store.Entities;

/// <summary>
/// What the old app's library sync already tried for one model, so "checked and empty" differs from
/// "never checked". One row per model (the key is the model's ID).
/// </summary>
internal sealed class ModelSyncState
{
    /// <summary>Primary key, and the foreign key to <see cref="Model"/>.</summary>
    public int ModelId { get; set; }

    public Model? Model { get; set; }

    /// <summary>The last identity attempt (hash lookup and its fallbacks).</summary>
    public DateTimeOffset? MetadataCheckedAt { get; set; }

    public MetadataOutcome MetadataOutcome { get; set; } = MetadataOutcome.None;

    /// <summary>Failed identity attempts in a row; 0 after any outcome that is not an error.</summary>
    public int MetadataAttempts { get; set; }

    /// <summary>One line on the last failure. Never a stack trace.</summary>
    public string? LastError { get; set; }

    /// <summary>Tags were fetched, even when there were none.</summary>
    public DateTimeOffset? TagsCheckedAt { get; set; }

    /// <summary>Image records were fetched, even when there were none.</summary>
    public DateTimeOffset? ImagesCheckedAt { get; set; }

    /// <summary>
    /// <c>{fullPath}|{lastWriteUtcTicks}|{length}</c> of the sidecar last looked at. <c>""</c> means
    /// "looked, and there is no sidecar"; <c>null</c> means "never recorded".
    /// </summary>
    public string? SidecarSignature { get; set; }

    /// <summary>The safetensors header was read.</summary>
    public DateTimeOffset? HeaderCheckedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
