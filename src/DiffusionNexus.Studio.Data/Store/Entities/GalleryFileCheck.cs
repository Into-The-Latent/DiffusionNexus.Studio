namespace DiffusionNexus.Studio.Data.Store.Entities;

/// <summary>
/// What a tagger found for one gallery picture (#75), and the file as it was then. Machine-made: it can be made again, unlike a
/// <see cref="GalleryFileMark"/>.
/// </summary>
internal sealed class GalleryFileCheck
{
    /// <summary>The <see cref="Source"/> of a rating the import brought over from the old app.</summary>
    public const string FromTheOldApp = "DiffusionNexus";

    /// <summary>The <see cref="Source"/> of a rating Studio's own tagger made (#82).</summary>
    public const string FromStudio = "Studio";

    public int Id { get; set; }

    /// <summary><see cref="GalleryPathKey.Of"/> of the path; unique.</summary>
    public string PathKey { get; set; } = string.Empty;

    /// <summary>The full path as it was spelled.</summary>
    public string FilePath { get; set; } = string.Empty;

    public long FileSize { get; set; }

    /// <summary>The file's last-write time, UTC.</summary>
    public long FileLastWriteUtcTicks { get; set; }

    /// <summary>The tagger's own word ("general", "explicit", …). What it means is decided when it is read, never here.</summary>
    public string RatingLabel { get; set; } = string.Empty;

    public double RatingScore { get; set; }

    /// <summary>
    /// Whether the file is a still picture (#101), found once for the file as this row has it. Null: nobody has looked. False: it moves, or it
    /// is no picture Studio can tell. What follows from it is <c>GalleryNsfwRules.Counts</c>' answer.
    /// </summary>
    public bool? IsStill { get; set; }

    public DateTimeOffset CheckedAt { get; set; }

    /// <summary>Who rated it.</summary>
    public string Source { get; set; } = string.Empty;

    public ICollection<GalleryFileCheckTag> Tags { get; set; } = new List<GalleryFileCheckTag>();
}

/// <summary>A file's identity in the gallery tables.</summary>
internal static class GalleryPathKey
{
    /// <summary>
    /// The full path in upper case, made here and never in SQL: SQLite folds ASCII only, so a path with an umlaut would be two
    /// files there.
    /// </summary>
    public static string Of(string path) => path.ToUpperInvariant();
}
