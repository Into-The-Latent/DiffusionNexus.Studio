namespace DiffusionNexus.Studio.Data.Store.Entities;

/// <summary>A model's creator on Civitai.</summary>
internal sealed class Creator : BaseEntity
{
    /// <summary>The username on Civitai.</summary>
    public string Username { get; set; } = string.Empty;

    public string? AvatarUrl { get; set; }

    public ICollection<Model> Models { get; set; } = new List<Model>();
}
