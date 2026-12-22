namespace DiffusionNexus.Studio.Data.Store.Entities;

/// <summary>
/// The user's own word on a gallery file: NSFW or safe (#75). Its own table, so no rebuild of the taggers' data ever loses one:
/// only the user sets and removes marks, and the import adds the old app's where there is none.
/// </summary>
internal sealed class GalleryFileMark
{
    /// <summary><see cref="GalleryPathKey.Of"/> of the path; the key.</summary>
    public string PathKey { get; set; } = string.Empty;

    /// <summary>The full path as it was spelled.</summary>
    public string FilePath { get; set; } = string.Empty;

    public bool IsNsfw { get; set; }

    public DateTimeOffset MarkedAt { get; set; }
}
