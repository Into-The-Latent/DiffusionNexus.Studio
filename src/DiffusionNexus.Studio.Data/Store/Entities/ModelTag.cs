namespace DiffusionNexus.Studio.Data.Store.Entities;

/// <summary>Links a model to a tag (many to many).</summary>
internal sealed class ModelTag
{
    public int ModelId { get; set; }

    public Model? Model { get; set; }

    public int TagId { get; set; }

    public Tag? Tag { get; set; }
}
