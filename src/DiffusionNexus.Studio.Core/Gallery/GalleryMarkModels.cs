using System.Collections.Frozen;

namespace DiffusionNexus.Studio.Core.Gallery;

/// <summary>What a tagger found for a picture, and the file as it was then (#75): the old app's, or Studio's own (#82).</summary>
/// <param name="RatingLabel">"general", "sensitive", "questionable", "explicit", or whatever the tagger's own list says.</param>
/// <param name="FileSize">The file's size when it was rated: a file that changed since is not checked any more.</param>
/// <param name="FileLastWriteUtc">The file's last-write time when it was rated.</param>
/// <param name="IsStill">
/// Whether that file is a still picture (#101): the rating is of its first frame alone. Null: nobody has looked. False: it moves, or it is no
/// picture Studio can tell. Without a default: whoever makes one says what he knows.
/// </param>
public sealed record GalleryCheck(string RatingLabel, double RatingScore, long FileSize, DateTime FileLastWriteUtc, bool? IsStill);

/// <summary>What Studio's own tagger found for one picture (#82), and the file as it was when it was read.</summary>
public sealed record PictureCheck(string Path, long FileSize, DateTime FileLastWriteUtc, PictureTags Said);

/// <summary>Whether a rated picture is still (#101), and which rating that was found for.</summary>
/// <param name="FileSize">As the rating has it (<see cref="GalleryCheck.FileSize"/>): what was found is said of that very rating.</param>
/// <param name="FileLastWriteUtc">
/// As the rating has it (<see cref="GalleryCheck.FileLastWriteUtc"/>), which may be a fraction of a second away from the file's own.
/// </param>
/// <param name="IsStill">False: it moves, or it is no picture Studio can tell.</param>
public sealed record StillFound(string Path, long FileSize, DateTime FileLastWriteUtc, bool IsStill);

/// <summary>
/// The ratings of which nobody has noted whether their picture is still (#101), in two numbers. The same two again are the same ratings: a new one has a
/// higher number than all before it, and one that was looked at, or replaced by Studio's tagger, makes the count smaller.
/// </summary>
/// <param name="Count">How many there are.</param>
/// <param name="LastCheckId">The highest number among them; 0 when there is none.</param>
public readonly record struct RatingsNotLookedAt(int Count, int LastCheckId);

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

/// <summary>The tags of one stored rating, by number (#83).</summary>
/// <param name="Path">The file it was made of, as it was spelled.</param>
/// <param name="FileSize">The file's size when it was rated, as in <see cref="GalleryCheck"/>.</param>
/// <param name="FileLastWriteUtc">The file's last-write time when it was rated, as in <see cref="GalleryCheck"/>.</param>
/// <param name="TagIds">Ascending; empty for a rating without tags.</param>
public sealed record GalleryTaggedFile(string Path, long FileSize, DateTime FileLastWriteUtc, int[] TagIds)
{
    /// <summary>
    /// They are the tags of this very rating. The ratings and the tags are read apart: when a picture was saved over and rated again, one of
    /// the two may still be the old one's.
    /// </summary>
    public bool AreOf(GalleryCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        return FileSize == check.FileSize && FileLastWriteUtc == check.FileLastWriteUtc;
    }
}

/// <summary>The tags of the ratings that were stored after a certain one, for all files at once (#83).</summary>
/// <param name="Files">In the order the ratings were stored.</param>
/// <param name="Names">Every tag's name by its number; empty when <paramref name="Files"/> is: then there is nothing to name.</param>
/// <param name="LastCheckId">The number of the newest rating that was read. Asked for with it, the next read brings only what came since.</param>
public sealed record GalleryTagsRead(IReadOnlyList<GalleryTaggedFile> Files, IReadOnlyDictionary<int, string> Names, int LastCheckId);

/// <summary>Who decided whether a gallery file is NSFW.</summary>
public enum GalleryVerdictSource
{
    /// <summary>The user's own mark. It wins over the tagger.</summary>
    Mark,

    /// <summary>A rating of the tagger that counts for the file as it is now (<see cref="GalleryNsfwRules.Counts"/>).</summary>
    Tagger,

    /// <summary>Nobody: <see cref="GalleryNsfwRules.UncheckedIsNsfw"/> counts.</summary>
    NotChecked
}

/// <summary>Whether a gallery file is NSFW, and why.</summary>
/// <param name="RatingLabel">The tagger's word when it decided; null otherwise.</param>
public sealed record GalleryVerdict(bool IsNsfw, GalleryVerdictSource Source, string? RatingLabel);
