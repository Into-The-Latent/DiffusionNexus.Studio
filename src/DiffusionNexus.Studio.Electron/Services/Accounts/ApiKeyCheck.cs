using System.Net;
using System.Net.Http.Headers;
using DiffusionNexus.Studio.Core.Settings;

namespace DiffusionNexus.Studio.Electron.Services.Accounts;

/// <summary>What a site said about a key.</summary>
public enum KeyVerdict
{
    Works,
    Rejected,

    /// <summary>The site gave no answer about the key: no connection, a timeout, a server error.</summary>
    NotChecked,
}

/// <summary>A verdict and the sentence for the page. Neither ever holds the key.</summary>
public sealed record KeyCheck(KeyVerdict Verdict, string Text);

/// <summary>Asks Civitai or Hugging Face whether a key works, before the Settings page saves it (#42).</summary>
public interface IApiKeyCheck
{
    /// <summary>Never throws for what the site or the network does; the caller's cancel goes on as a cancel.</summary>
    Task<KeyCheck> CheckAsync(ApiKeyKind kind, string plain, CancellationToken ct = default);
}

/// <summary>
/// One small request per check, with the key as <c>Authorization: Bearer</c>, never in the URL (a URL lands in logs).
/// The old app's Civitai client sends <c>ApiKey &lt;key&gt;</c> instead; Civitai answered both the same. Its own HttpClient, with
/// a 15 s timeout, until #43 brings the shared gateway.
/// </summary>
public sealed class ApiKeyCheck(HttpClient http) : IApiKeyCheck
{
    // Measured on 2026-12-18: Civitai's public list (models?limit=1) answers 200 for a made-up key, so it cannot tell a
    // wrong key from none; /me answers 401 for a made-up key and for none, under Bearer and ApiKey alike. NOT measured:
    // that /me answers 200 for a real key, which could not be tried without one. So the page lets a rejected key be saved
    // all the same. Hugging Face's whoami answers 401 for a made-up token and for none.
    private static readonly Uri CivitaiProbe = new("https://civitai.com/api/v1/me");
    private static readonly Uri HuggingFaceProbe = new("https://huggingface.co/api/whoami-v2");

    public async Task<KeyCheck> CheckAsync(ApiKeyKind kind, string plain, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plain);
        var (site, probe) = kind switch
        {
            ApiKeyKind.Civitai => ("Civitai", CivitaiProbe),
            ApiKeyKind.HuggingFace => ("Hugging Face", HuggingFaceProbe),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        using var request = new HttpRequestMessage(HttpMethod.Get, probe);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", plain);

        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return new KeyCheck(KeyVerdict.Works, "Works");

            return response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                ? new KeyCheck(KeyVerdict.Rejected, $"{site} did not accept this key.")
                : NotChecked($"{site} answered with error {(int)response.StatusCode}.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // HttpClient's own timeout ends as a cancel with the caller's token untouched.
            return NotChecked($"{site} did not answer in time.");
        }
        catch (HttpRequestException)
        {
            // The exception's message is not used: what a handler puts in it is not ours to show.
            return NotChecked($"no connection to {site}.");
        }
    }

    private static KeyCheck NotChecked(string reason) => new(KeyVerdict.NotChecked, "It could not be tried: " + reason);
}
