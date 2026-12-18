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

    internal const string NotAPictureAddressText = "The address is not one of Civitai's picture addresses.";
    internal const string PictureTimeoutText = "Civitai did not send the picture within 2 minutes.";

    private readonly HttpClient _site;
    private readonly HttpClient _pictures;

    /// <summary>One client for both calls (tests).</summary>
    public CivitaiSiteClient(HttpClient http) : this(http, http)
    {
    }

    /// <param name="site">For the page data: must not follow redirects (the key goes with it).</param>
    /// <param name="pictures">For the picture files: no key, redirects allowed, no overall timeout of its own.</param>
    public CivitaiSiteClient(HttpClient site, HttpClient pictures)
    {
        _site = site ?? throw new ArgumentNullException(nameof(site));
        _pictures = pictures ?? throw new ArgumentNullException(nameof(pictures));
    }

    /// <summary>The page data's client: no redirect, so the key never reaches another host.</summary>
    public static HttpMessageHandler NewSiteHandler() =>
        new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(2) };

    /// <summary>The pictures' client.</summary>
    public static HttpMessageHandler NewPictureHandler() =>
        new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) };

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
            using var response = await _pictures.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await response.Content.CopyToAsync(destination, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && timeout.IsCancellationRequested)
        {
            throw new TimeoutException(PictureTimeoutText);
        }
    }

    /// <summary>
    /// https on one of Civitai's hosts (<c>civitai.com</c>, <c>image.civitai.com</c>, <c>civitai.red</c>, …): the name
    /// before the top-level one is "civitai". Stricter than <see cref="CivitaiLinkQuery"/>'s rule for a pasted link, which
    /// also takes <c>civitai.example.com</c>: an address the client fetches by itself names Civitai's own domain.
    /// </summary>
    internal static bool IsPictureAddress(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return false;
        var labels = uri.Host.Split('.');
        return labels.Length >= 2 && labels[^2].Equals("civitai", StringComparison.OrdinalIgnoreCase);
    }
}
