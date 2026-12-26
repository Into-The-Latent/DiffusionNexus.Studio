namespace DiffusionNexus.Studio.Civitai;

/// <summary>What came of asking for a preview picture.</summary>
public enum PreviewFetchOutcome
{
    /// <summary>The bytes are there. What they are is for the caller to look at.</summary>
    Fetched,

    /// <summary>Civitai does not have it any more (404, 410), and nothing else is said to be so.</summary>
    Gone,

    /// <summary>The small picture's address is not one of Civitai's picture server: nothing was asked.</summary>
    NotCivitai,

    /// <summary>More than <see cref="CivitaiPreviewPictures.MaxBytes"/>.</summary>
    TooLarge,

    /// <summary>
    /// An answer, but no picture: any other 4xx, sent on to another site, an empty file. It may be about the picture, or about what stands between
    /// this PC and Civitai (a filter, a proxy, a block page).
    /// </summary>
    Refused,

    /// <summary>A fault of the server, too slow, an answer that broke off, or something nobody thought of.</summary>
    Failed,

    /// <summary>Too many requests: the picture server asks to wait. The picture is noted all the same: it may be the only one that draws this.</summary>
    RateLimited,

    /// <summary>
    /// No answer that can be read: none at all, or one that ends before its headers are complete. The picture is noted all the same: a server may
    /// close the connection for one address alone, or send it on to a host that cannot be reached.
    /// </summary>
    NoConnection,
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
