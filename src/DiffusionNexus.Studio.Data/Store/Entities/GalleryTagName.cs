namespace DiffusionNexus.Studio.Data.Store.Entities;

/// <summary>
/// One word of the tagger's vocabulary ("outdoor"). Its own table and not <see cref="Tag"/>, which is what Civitai says about a
/// model.
/// </summary>
internal sealed class GalleryTagName
{
    public int Id { get; set; }

    /// <summary>As the tagger writes it; unique.</summary>
    public string Name { get; set; } = string.Empty;
}
