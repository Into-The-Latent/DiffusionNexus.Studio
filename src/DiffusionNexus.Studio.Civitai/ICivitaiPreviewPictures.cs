namespace DiffusionNexus.Studio.Civitai;

/// <summary>What came of asking for a preview picture.</summary>
public enum PreviewFetchOutcome
{
    /// <summary>The bytes are there. What they are is for the caller to look at.</summary>
    Fetched,

    /// <summary>Civitai does not have it, or does not hand it out: asking again soon is of no use.</summary>
    Gone,

    /// <summary>The address is not one of Civitai's: nothing was asked.</summary>
    NotCivitai,

    /// <summary>More than <see cref="CivitaiPreviewPictures.MaxBytes"/>.</summary>
    TooLarge,

    /// <summary>No connection, too slow, too many requests, or a fault of the server: it may work the next time.</summary>
    NotReachable,
}

/// <summary>A preview picture, or why there is none.</summary>
/// <param name="Bytes">Only for <see cref="PreviewFetchOutcome.Fetched"/>, and never empty then.</param>
/// <param name="Reason">One sentence for the log's detail, never for a page.</param>
public sealed record PreviewFetch(PreviewFetchOutcome Outcome, byte[]? Bytes = null, string? Reason = null);

/// <summary>
/// The one way to the files behind the LoRA cards' pictures (#51), for work nobody waits for: paced with everything else that asks Civitai.
/// </summary>
public interface ICivitaiPreviewPictures
{
    /// <summary>
    /// The small still of a picture, or of a video, as the LoRA Viewer shows it. Waits its turn first. Throws nothing but the caller's cancel.
    /// </summary>
    /// <param name="pictureUrl">The address as Civitai's API named it; the small one is made of it here.</param>
    Task<PreviewFetch> FetchAsync(string pictureUrl, bool isVideo, CancellationToken ct = default);
}
