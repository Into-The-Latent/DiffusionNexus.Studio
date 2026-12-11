namespace DiffusionNexus.Studio.Core.Library;

/// <summary>What the rule needs to know about one preview picture of a version.</summary>
/// <param name="Rating">Civitai's rating; <see cref="NsfwLevel.None"/> is unrated.</param>
/// <param name="Url">The picture's URL: a web URL, a <c>file://</c> preview or a user thumbnail.</param>
/// <param name="IsVideo">Whether it is a video, from <see cref="MediaKinds.IsVideoLike"/>.</param>
public sealed record PictureFacts(NsfwLevel Rating, string? Url, bool IsVideo);

/// <summary>
/// The old app's NSFW rule (<c>NsfwPolicy</c>, #631 and #647), ported with the same outcomes and plain
/// inputs instead of entities. It says what NSFW means for a LoRA and for a picture; hiding is
/// <see cref="Content.ContentRules"/>' job.
/// </summary>
public static class LoraNsfwRules
{
    /// <summary>The URL scheme of a thumbnail the user uploaded. Copied from the old <c>ModelImage</c>.</summary>
    public const string UserThumbnailScheme = "user-thumbnail://";

    /// <summary>The levels SFW mode shows: PG and PG-13 (owner decision, 2026-10-23).</summary>
    private const NsfwLevel SafeLevels = NsfwLevel.PG | NsfwLevel.PG13;

    /// <summary>
    /// True when the rating carries only safe levels. Unrated (<see cref="NsfwLevel.None"/>) is not safe: a
    /// wrongly hidden safe picture is better than a wrongly shown adult one.
    /// </summary>
    public static bool IsSafe(NsfwLevel level) => level != NsfwLevel.None && (level & ~SafeLevels) == 0;

    /// <summary>Whether the picture lives on the web (a Civitai picture) rather than on this machine.</summary>
    public static bool IsWebImage(string? url) =>
        url is not null
        && (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Whether a picture must stay out of sight in SFW mode. A rated picture follows its rating. An unrated
    /// web picture is NSFW: its rating was never stored. A thumbnail the user uploaded is safe: they chose
    /// it. An unrated local preview depends on its version: beside Civitai pictures it is a copy a
    /// downloader saved from that gallery (often the X-rated cover), so it is not known to be safe; in a
    /// local-only version there is nothing to judge it by, and it stays shown.
    /// </summary>
    /// <param name="versionHasCivitaiImages">Whether any picture of the picture's version is a web picture
    /// (<see cref="IsWebImage"/>).</param>
    public static bool IsNsfwImage(NsfwLevel level, string? url, bool versionHasCivitaiImages)
    {
        if (level != NsfwLevel.None) return !IsSafe(level);
        if (IsWebImage(url)) return true;
        if (url?.StartsWith(UserThumbnailScheme, StringComparison.OrdinalIgnoreCase) == true) return false;
        return versionHasCivitaiImages;
    }

    /// <summary>
    /// The index of a version's primary picture, in the order of the old <c>ModelVersion.PrimaryImage</c>:
    /// the first non-NSFW still, then any still, then any non-NSFW picture, then the first. Null when there
    /// are no pictures. Pass them by ID, the order the old app walks them in (not their sort order).
    /// </summary>
    public static int? PrimaryPictureIndex(IReadOnlyList<PictureFacts> pictures)
    {
        ArgumentNullException.ThrowIfNull(pictures);
        if (pictures.Count == 0) return null;

        var hasCivitaiImages = HasCivitaiImages(pictures);
        bool IsNsfw(PictureFacts p) => IsNsfwImage(p.Rating, p.Url, hasCivitaiImages);

        var index = IndexOf(pictures, p => !IsNsfw(p) && !p.IsVideo);
        if (index < 0) index = IndexOf(pictures, p => !p.IsVideo);
        if (index < 0) index = IndexOf(pictures, p => !IsNsfw(p));
        return index < 0 ? 0 : index;
    }

    /// <summary>
    /// The index of the picture SFW mode may show of a version (owner's decision, 2026-12-11): the first non-NSFW still,
    /// then the first non-NSFW picture (a video shows its poster). Null when every picture is NSFW, or there are none:
    /// unlike <see cref="PrimaryPictureIndex"/> it never falls back to an NSFW picture. Each picture is judged in the
    /// context of this version alone (<see cref="IsNsfwImage"/>), as the detail's strip judges it. Pass them by ID.
    /// </summary>
    public static int? SafePictureIndex(IReadOnlyList<PictureFacts> pictures)
    {
        ArgumentNullException.ThrowIfNull(pictures);

        var hasCivitaiImages = HasCivitaiImages(pictures);
        bool IsSafePicture(PictureFacts p) => !IsNsfwImage(p.Rating, p.Url, hasCivitaiImages);

        var index = IndexOf(pictures, p => IsSafePicture(p) && !p.IsVideo);
        if (index < 0) index = IndexOf(pictures, IsSafePicture);
        return index < 0 ? null : index;
    }

    /// <summary>
    /// The LoRA's verdict, the one answer for the card grid and the missing-files list. The user's rating
    /// wins when they gave one; otherwise Civitai's: the creator's flag, then the picture the card shows. A
    /// LoRA neither rated is unrated, and hidden. A LoRA without pictures is not hidden (as in the old app).
    /// </summary>
    /// <remarks>
    /// The old <c>Judge(model, shownVersion, userRating)</c> and <c>JudgeCivitai</c> read entities. Their
    /// reads map to the parameters like this:
    /// <list type="bullet">
    /// <item><paramref name="userRating"/>: <c>Model.UserNsfwRating</c> of the card's own row (the shown version's);
    /// when that one has none, the first rated row among the card's other model rows.</item>
    /// <item><paramref name="creatorFlag"/>: <c>Model.IsNsfw</c> of the shown version's own model row
    /// (<c>shownVersion.Model</c>), which in a grouped card may be another row than the card's first. Without
    /// a shown version: the card's model row.</item>
    /// <item><paramref name="shownVersionPictures"/>: the shown version's pictures by ID; empty when
    /// there is no shown version.</item>
    /// <item><paramref name="shownVersionHasCivitaiId"/>: <c>ModelVersion.CivitaiId is not null</c> of the
    /// shown version.</item>
    /// <item><paramref name="imagesStepChecked"/>: <c>ModelSyncState.ImagesCheckedAt is not null</c> of the
    /// shown version's own model row; a row without a sync state counts as not checked.</item>
    /// </list>
    /// An unrated shown picture is <see cref="NsfwHideReason.NotRatedYet"/> only when a metadata run would
    /// fetch its rating: the version has a Civitai ID and the images step has not answered yet. Otherwise
    /// Civitai was asked already, or cannot be asked: <see cref="NsfwHideReason.NoRating"/>.
    /// </remarks>
    public static NsfwVerdict Judge(
        bool? userRating,
        bool creatorFlag,
        IReadOnlyList<PictureFacts> shownVersionPictures,
        bool shownVersionHasCivitaiId,
        bool imagesStepChecked)
    {
        ArgumentNullException.ThrowIfNull(shownVersionPictures);

        return userRating switch
        {
            false => new NsfwVerdict(NsfwHideReason.None),
            true => new NsfwVerdict(NsfwHideReason.RatedNsfwByYou),
            null => JudgeCivitai(creatorFlag, shownVersionPictures, shownVersionHasCivitaiId, imagesStepChecked),
        };
    }

    /// <summary>What Civitai says: the creator's flag, then the shown version's primary picture.</summary>
    private static NsfwVerdict JudgeCivitai(
        bool creatorFlag, IReadOnlyList<PictureFacts> pictures, bool hasCivitaiId, bool imagesStepChecked)
    {
        if (creatorFlag) return new NsfwVerdict(NsfwHideReason.FlaggedByCreator);

        if (PrimaryPictureIndex(pictures) is not { } index)
            return new NsfwVerdict(NsfwHideReason.None);

        var picture = pictures[index];
        if (!IsNsfwImage(picture.Rating, picture.Url, HasCivitaiImages(pictures)))
            return new NsfwVerdict(NsfwHideReason.None);

        if (picture.Rating != NsfwLevel.None)
            return new NsfwVerdict(NsfwHideReason.RatedOnCivitai, picture.Rating);

        var hasUnratedWebImages = pictures.Any(p => p.Rating == NsfwLevel.None && IsWebImage(p.Url));
        if (!hasUnratedWebImages)
        {
            // An unrated local preview beside a gallery whose pictures Civitai rated NSFW: the gallery's
            // mildest NSFW rating is the honest reason. Safe ratings (a PG video, say) are no reason to hide
            // anything, and with no NSFW rating at all the preview has none.
            var mildestNsfw = pictures
                .Where(p => p.Rating != NsfwLevel.None && !IsSafe(p.Rating))
                .Select(p => p.Rating)
                .DefaultIfEmpty(NsfwLevel.None)
                .Min();
            return mildestNsfw == NsfwLevel.None
                ? new NsfwVerdict(NsfwHideReason.NoRating)
                : new NsfwVerdict(NsfwHideReason.RatedOnCivitai, mildestNsfw);
        }

        var metadataRunWillFetch = hasCivitaiId && !imagesStepChecked;
        return new NsfwVerdict(metadataRunWillFetch ? NsfwHideReason.NotRatedYet : NsfwHideReason.NoRating);
    }

    /// <summary>Whether any picture of the version is a web picture: the context <see cref="IsNsfwImage"/> needs.</summary>
    private static bool HasCivitaiImages(IReadOnlyList<PictureFacts> pictures) => pictures.Any(p => IsWebImage(p.Url));

    private static int IndexOf(IReadOnlyList<PictureFacts> pictures, Func<PictureFacts, bool> match)
    {
        for (var i = 0; i < pictures.Count; i++)
        {
            if (match(pictures[i])) return i;
        }
        return -1;
    }
}
