namespace DiffusionNexus.Studio.Civitai;

/// <summary>
/// The two calls a picture's recipe (#48) makes beside Civitai's API: the data Civitai's own image page reads, and the
/// picture file. Both were plain <c>HttpClient</c> calls in the old app's <c>CivitaiImageRecipeService</c>; here they sit in
/// the Civitai project, the one door to Civitai's servers.
/// </summary>
public interface ICivitaiSiteClient
{
    /// <summary>
    /// Civitai's own data for a picture, as its page shows it: the raw JSON of <c>image.getGenerationData</c>. Needs a key
    /// (anonymous calls are refused); null for any failure or refusal. Not a public API: a changed shape is "nothing".
    /// </summary>
    Task<string?> GetGenerationDataJsonAsync(long imageId, string apiKey, CancellationToken ct = default);

    /// <summary>
    /// The picture file behind an address Civitai's API named, written to the stream. No key is sent. Throws
    /// <see cref="InvalidOperationException"/> for an address that is not https on one of Civitai's hosts.
    /// </summary>
    Task DownloadImageAsync(string url, Stream destination, CancellationToken ct = default);
}
