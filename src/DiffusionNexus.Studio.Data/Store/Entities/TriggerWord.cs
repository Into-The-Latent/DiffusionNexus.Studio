namespace DiffusionNexus.Studio.Data.Store.Entities;

/// <summary>A trigger word of a model version.</summary>
internal sealed class TriggerWord
{
    public int Id { get; set; }

    public int ModelVersionId { get; set; }

    public string Word { get; set; } = string.Empty;

    /// <summary>Position in the version's list.</summary>
    public int Order { get; set; }

    public ModelVersion? ModelVersion { get; set; }
}
