namespace DiffusionNexus.Studio.Core.Library;

/// <summary>A picture a LoRA card shows that has no copy on this PC (#51).</summary>
/// <param name="PictureId">The picture's row.</param>
/// <param name="Url">
/// The row's address as it was when the list was read. It names the picture together with the id: a library started over counts its ids from 1 again.
/// </param>
public sealed record PictureWithoutCopy(int PictureId, string Url, bool IsVideo);

/// <summary>Why a picture has no copy for good: the words noted on its row (30 characters at most).</summary>
public static class PictureCopyFailure
{
    /// <summary>Civitai does not have it any more, or does not hand it out.</summary>
    public const string Gone = "gone";

    /// <summary>Its address is not one of Civitai's.</summary>
    public const string NotCivitai = "not-civitai";

    public const string TooLarge = "too-large";

    /// <summary>What came is no picture Studio can serve.</summary>
    public const string NotAPicture = "not-a-picture";
}
