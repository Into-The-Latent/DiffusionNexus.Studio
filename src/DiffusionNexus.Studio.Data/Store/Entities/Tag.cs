namespace DiffusionNexus.Studio.Data.Store.Entities;

/// <summary>A tag on models.</summary>
internal sealed class Tag
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>The name lower case and trimmed, for searching; unique.</summary>
    public string NormalizedName { get; set; } = string.Empty;

    public ICollection<ModelTag> Models { get; set; } = new List<ModelTag>();
}
