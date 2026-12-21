using System.Net.Http.Headers;

namespace DiffusionNexus.Studio.Civitai;

/// <summary>
/// <see cref="ICivitaiSiteClient"/> on two <see cref="HttpClient"/>s: one for the page data that never follows a redirect, so
/// the key goes to <c>civitai.com</c> only, and one for the picture files, which carry no key.
/// </summary>
public sealed class CivitaiSiteClient : ICivitaiSiteClient
{
    /// <summary>How long a picture file may take, from the request to its last byte.</summary>
    public static readonly TimeSpan PictureTimeout = TimeSpan.FromMinutes(2);

    /// <summary>The largest picture file taken (review round 1 of #48): 200 MB.</summary>
    public const long PictureLimit = 200L * 1024 * 1024;

    /// <summary>How many redirects of a picture address are followed (review round 1 of #48).</summary>
    public const int MaxRedirects = 5;

    internal const string NotAPictureAddressText = "The address is not one of Civitai's picture addresses.";
    internal const string PictureTimeoutText = "Civitai did not send the picture within 2 minutes.";
    internal const string OtherSiteText = "Civitai sent the picture's address on to another site.";
    internal const string TooManyRedirectsText = "Civitai sent the picture's address on too many times.";
    internal const string TooLargeText = "the picture is larger than 200 MB";

    private readonly HttpClient _site;
    private readonly HttpClient _pictures;
    private readonly long _pictureLimit;

    /// <summary>One client for both calls (tests).</summary>
    /// <param name="pictureLimit">The largest picture taken; tests pass a smaller one. Its sentence names 200 MB all the same.</param>
    public CivitaiSiteClient(HttpClient http, long pictureLimit = PictureLimit) : this(http, http, pictureLimit)
    {
    }

    /// <param name="site">For the page data: must not follow redirects (the key goes with it).</param>
    /// <param name="pictures">
    /// For the picture files: no key, no overall timeout of its own, and no redirect of its own (<see cref="NewPictureHandler"/>):
    /// the client follows them hop by hop, each to Civitai's own domains only.
    /// </param>
    public CivitaiSiteClient(HttpClient site, HttpClient pictures, long pictureLimit = PictureLimit)
    {
        _site = site ?? throw new ArgumentNullException(nameof(site));
        _pictures = pictures ?? throw new ArgumentNullException(nameof(pictures));
        _pictureLimit = pictureLimit;
    }

    /// <summary>The page data's client: no redirect, so the key never reaches another host.</summary>
    public static HttpMessageHandler NewSiteHandler() =>
        new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(2) };

    /// <summary>The pictures' client: no redirect of its own, so every hop is checked (<see cref="DownloadImageAsync"/>).</summary>
    public static HttpMessageHandler NewPictureHandler() =>
        new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(2) };

    public async Task<string?> GetGenerationDataJsonAsync(long imageId, string apiKey, CancellationToken ct = default)
    {
        // The old CivitaiSiteDataReader.GetAsync's request, exactly.
        var input = Uri.EscapeDataString($"{{\"json\":{{\"id\":{imageId}}}}}");
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://civitai.com/api/trpc/image.getGenerationData?input={input}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        try
        {
            using var response = await _site.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or IOException or OperationCanceledException)
        {
            return null;
        }
    }

    public async Task DownloadImageAsync(string url, Stream destination, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (!IsPictureAddress(url)) throw new InvalidOperationException(NotAPictureAddressText);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(PictureTimeout);
        try
        {
            // Civitai answers a picture's address with a redirect to its file store (blobs-b2.civitai.com, measured
            // 2026-12-18). Each hop is followed here, to Civitai's own domains only, at most MaxRedirects times.
            var address = new Uri(url);
            for (var redirects = 0; ; redirects++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, address);
                using var response = await _pictures.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
                if (IsRedirect(response.StatusCode) && response.Headers.Location is { } location)
                {
                    if (redirects >= MaxRedirects) throw new InvalidOperationException(TooManyRedirectsText);
                    var next = location.IsAbsoluteUri ? location : new Uri(address, location);
                    if (!IsPictureAddress(next.AbsoluteUri)) throw new InvalidOperationException(OtherSiteText);
                    address = next;
                    continue;
                }

                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > _pictureLimit) throw new InvalidOperationException(TooLargeText);
                await CopyLimitedAsync(response.Content, destination, timeout.Token).ConfigureAwait(false);
                return;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && timeout.IsCancellationRequested)
        {
            throw new TimeoutException(PictureTimeoutText);
        }
    }

    private static bool IsRedirect(System.Net.HttpStatusCode status) =>
        status is System.Net.HttpStatusCode.MovedPermanently or System.Net.HttpStatusCode.Found or System.Net.HttpStatusCode.SeeOther
            or System.Net.HttpStatusCode.TemporaryRedirect or System.Net.HttpStatusCode.PermanentRedirect;

    /// <summary>The body, up to the limit: a chunk that would pass it is not written, and the copy ends with the sentence.</summary>
    private async Task CopyLimitedAsync(HttpContent content, Stream destination, CancellationToken ct)
    {
        var buffer = new byte[81920];
        long total = 0;
        await using var body = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        int read;
        while ((read = await body.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > _pictureLimit) throw new InvalidOperationException(TooLargeText);
            await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// https on Civitai's own domains (review round 1 of #48): <c>civitai.com</c> or <c>civitai.red</c>, or a name under them
    /// (<c>image.civitai.com</c>, <c>blobs-b2.civitai.com</c>), case ignored. Never an IP address, a name with a trailing
    /// dot, a user part or a port other than the default. Stricter than <see cref="CivitaiLinkQuery"/>'s rule for a pasted
    /// link: an address the client fetches by itself names Civitai's own domain.
    /// </summary>
    internal static bool IsPictureAddress(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || uri.UserInfo.Length > 0
            || !uri.IsDefaultPort
            || uri.HostNameType != UriHostNameType.Dns)
        {
            return false;
        }

        var host = uri.IdnHost;
        if (host.EndsWith('.')) return false;
        return OwnDomains.Any(domain => host.Equals(domain, StringComparison.OrdinalIgnoreCase)
            || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase));
    }

    private static readonly string[] OwnDomains = ["civitai.com", "civitai.red"];
}
