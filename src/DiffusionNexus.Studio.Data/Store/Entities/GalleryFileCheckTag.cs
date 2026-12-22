namespace DiffusionNexus.Studio.Data.Store.Entities;

/// <summary>One tag the tagger saw in one picture.</summary>
internal sealed class GalleryFileCheckTag
{
    public int CheckId { get; set; }

    public GalleryFileCheck? Check { get; set; }

    public int TagId { get; set; }

    public GalleryTagName? Tag { get; set; }

    /// <summary>How sure the tagger was, 0 to 1.</summary>
    public double Confidence { get; set; }
}
