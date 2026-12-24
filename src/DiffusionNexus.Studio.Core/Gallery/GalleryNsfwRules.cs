using DiffusionNexus.Studio.Core.Datasets;

namespace DiffusionNexus.Studio.Core.Gallery;

/// <summary>
/// The single place that decides whether a gallery file is NSFW (#75). What a tagger's rating means is the old app's
/// <c>ContentRatingPolicy</c>, ported with its tests. Ratings are stored as the tagger's own word and judged here on every
/// read, so a change of the rule is one edit and needs no new look at any picture.
/// </summary>
public static class GalleryNsfwRules
{
    /// <summary>
    /// What a file counts as that nobody marked and no rating belongs to: safe. The owner's rule for the user's own content
    /// (content-mode design, 2026-12-07: "an unrated local or user item is safe"), and the old gallery's ("Hide NSFW must not
    /// hide unindexed files"). <b>This is the one place:</b> the owner has been asked whether to turn it round. The page always
    /// says how many files are not checked.
    /// </summary>
    public const bool UncheckedIsNsfw = false;

    /// <summary>
    /// The WD14/Danbooru rating labels that count as safe. "general" is the taxonomy's fully-safe bucket; "sensitive" is included
    /// deliberately: the tagger assigns it to a large share of completely ordinary character art (an early policy of the old app
    /// that treated anything non-"general" as NSFW badged obviously-safe images and hid most of a typical gallery behind Hide
    /// NSFW). NSFW is therefore "questionable" and "explicit", and, failing closed, anything unknown.
    /// </summary>
    private static readonly string[] SfwRatingLabels = ["general", "sensitive"];

    // The old index kept the time to a tenth of a microsecond; other file systems and copies keep less.
    private static readonly TimeSpan SameTime = TimeSpan.FromSeconds(1);

    /// <summary>
    /// True when <paramref name="label"/> is not one of the safe ratings. Null or empty (a corrupt row) counts as NSFW:
    /// content filtering fails closed.
    /// </summary>
    public static bool IsNsfwLabel(string? label) => label is null || !SfwRatingLabels.Contains(label, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The verdict for one file: the user's mark, else a rating that counts for the file (<see cref="Counts"/>), else
    /// <see cref="UncheckedIsNsfw"/>.
    /// </summary>
    public static GalleryVerdict Judge(DatasetMedia media, GalleryCheck? check, bool? mark)
    {
        ArgumentNullException.ThrowIfNull(media);

        if (mark is { } isNsfw) return new GalleryVerdict(isNsfw, GalleryVerdictSource.Mark, null);
        if (check is not null && Counts(check, media))
            return new GalleryVerdict(IsNsfwLabel(check.RatingLabel), GalleryVerdictSource.Tagger, check.RatingLabel);

        return new GalleryVerdict(UncheckedIsNsfw, GalleryVerdictSource.NotChecked, null);
    }

    /// <summary>
    /// Whether a rating is about the file as it is now: a picture saved over an old one was never looked at. Never about a video:
    /// the tagger only ever saw pictures. Whether the rating may be believed is <see cref="Counts"/>.
    /// </summary>
    public static bool Belongs(GalleryCheck check, DatasetMedia media) =>
        !media.IsVideo && check.FileSize == media.Length && (check.FileLastWriteUtc - media.LastWriteUtc).Duration() <= SameTime;

    /// <summary>
    /// Whether a rating says something about the whole file (#101). A tagger sees the first frame alone: "NSFW" of one frame is true of the
    /// file, "safe" is only when there is no other frame. So a safe rating counts for a picture that is known to be still, and for none that
    /// moves or that nobody has looked at: content filtering fails closed. <b>Whoever asks whether a file has a rating asks this.</b>
    /// </summary>
    public static bool Counts(GalleryCheck check, DatasetMedia media) =>
        Belongs(check, media) && (IsNsfwLabel(check.RatingLabel) || check.IsStill == true);
}
