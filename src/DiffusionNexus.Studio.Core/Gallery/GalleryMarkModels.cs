using System.Collections.Frozen;

namespace DiffusionNexus.Studio.Core.Gallery;

/// <summary>What a tagger found for a picture, and the file as it was then (#75): the old app's, or Studio's own (#82).</summary>
/// <param name="RatingLabel">"general", "sensitive", "questionable", "explicit", or whatever the tagger's own list says.</param>
/// <param name="FileSize">The file's size when it was rated: a file that changed since is not checked any more.</param>
/// <param name="FileLastWriteUtc">The file's last-write time when it was rated.</param>
public sealed record GalleryCheck(string RatingLabel, double RatingScore, long FileSize, DateTime FileLastWriteUtc);

/// <summary>What Studio's own tagger found for one picture (#82), and the file as it was when it was read.</summary>
public sealed record PictureCheck(string Path, long FileSize, DateTime FileLastWriteUtc, PictureTags Said);

/// <summary>Everything Studio knows about the gallery's files, by full path, case ignored (#75).</summary>
/// <param name="Checks">The tagger's ratings.</param>
/// <param name="Marks">The user's own marks: true is NSFW, false is safe.</param>
public sealed record GalleryKnowledge(IReadOnlyDictionary<string, GalleryCheck> Checks, IReadOnlyDictionary<string, bool> Marks)
{
    /// <summary>Nothing is known.</summary>
    public static GalleryKnowledge None { get; } =
        new(FrozenDictionary<string, GalleryCheck>.Empty, FrozenDictionary<string, bool>.Empty);
}

/// <summary>One thing the tagger saw in a picture ("outdoor"), and how sure it was (0 to 1).</summary>
public sealed record GalleryTag(string Name, double Confidence);

/// <summary>Who decided whether a gallery file is NSFW.</summary>
public enum GalleryVerdictSource
{
    /// <summary>The user's own mark. It wins over the tagger.</summary>
    Mark,

    /// <summary>A rating of the tagger that belongs to the file as it is now.</summary>
    Tagger,

    /// <summary>Nobody: <see cref="GalleryNsfwRules.UncheckedIsNsfw"/> counts.</summary>
    NotChecked
}

/// <summary>Whether a gallery file is NSFW, and why.</summary>
/// <param name="RatingLabel">The tagger's word when it decided; null otherwise.</param>
public sealed record GalleryVerdict(bool IsNsfw, GalleryVerdictSource Source, string? RatingLabel);
