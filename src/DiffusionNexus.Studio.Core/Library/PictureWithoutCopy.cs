namespace DiffusionNexus.Studio.Core.Library;

/// <summary>A picture a LoRA card shows that has no copy on this PC (#51).</summary>
/// <param name="PictureId">The picture's row.</param>
/// <param name="Url">
/// The row's address as it was when the list was read. It names the picture together with the id: a library started over counts its ids from 1 again.
/// </param>
/// <param name="FailedBefore">A failure was noted on the row before, whatever its word: that it fails again is no news.</param>
public sealed record PictureWithoutCopy(int PictureId, string Url, bool IsVideo, bool FailedBefore = false);

/// <summary>Why a picture has no copy: the words noted on its row (30 characters at most), and how long each keeps it from being asked for again.</summary>
public static class PictureCopyFailure
{
    /// <summary>Civitai does not have it any more.</summary>
    public const string Gone = "gone";

    /// <summary>Its address is not one of Civitai's picture server.</summary>
    public const string NotCivitai = "not-civitai";

    public const string TooLarge = "too-large";

    /// <summary>What came is no picture Studio can serve.</summary>
    public const string NotAPicture = "not-a-picture";

    /// <summary>There was an answer, but not this picture: not allowed, sent elsewhere, an empty file.</summary>
    public const string Refused = "refused";

    /// <summary>A fault of the server, no answer or one that broke off, too slow, or asked to wait.</summary>
    public const string NotNow = "not-now";

    /// <summary>It may be the surroundings and not the picture: a filter, a block page, a server that is ill.</summary>
    public static bool MayPass(string? word) => word is NotAPicture or Refused or NotNow;

    /// <summary>
    /// A day for what may pass, so that the surroundings cost no more than that; 30 days for every other word, the ones of the old app too, which
    /// noted its failures in the same column.
    /// </summary>
    public static TimeSpan RetryAfter(string? word) => TimeSpan.FromDays(MayPass(word) ? 1 : 30);
}
