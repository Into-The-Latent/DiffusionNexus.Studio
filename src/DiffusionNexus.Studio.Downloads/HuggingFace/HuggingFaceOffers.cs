using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Downloads.Models;

namespace DiffusionNexus.Studio.Downloads.HuggingFace;

/// <summary>
/// A pasted Hugging Face file link turned into what the download dialog shows, and the dialog's choice into a request
/// (#46). Its one question is a HEAD on the file's resolve address, on a client that does not follow redirects: the answer
/// for an LFS file is a redirect to a CDN whose headers name the size and the hash, and the key must never go there.
/// </summary>
public sealed class HuggingFaceOffers(HttpClient http, IApiKeys keys, IStudioSettingsStore settings) : IHuggingFaceOffers
{
    public const string NotAFileText = "This link points to a whole repository. Paste the link of one file.";
    public const string NotFoundText = "Hugging Face has no file under this link.";
    public const string NeedsAgreementText =
        "This model needs a Hugging Face account that has accepted its terms. Open its page, accept them, and add your Hugging Face key in Settings.";
    public const string FailedText = "Hugging Face could not be reached.";

    /// <summary>The handler the app's client is built on: redirects are never followed, so the key never leaves huggingface.co.</summary>
    public static SocketsHttpHandler NewHandler() => new() { AllowAutoRedirect = false };

    /// <summary>The client the offers ask with: the container's never follows a redirect (Review Focus 4).</summary>
    internal HttpClient Client => http;

    public bool IsLink(string text) => HuggingFaceLink.KindOf(text) != HuggingFaceLinkKind.None;

    public string KeyOf(HuggingFaceFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        // Hugging Face reads a repository's name in any case; one file has one key whatever the link's spelling (review round
        // 2 of #46). A path's case is its own.
        return $"hf:{file.Repository.ToLowerInvariant()}@{file.Revision}:{file.Path}";
    }

    public async Task<HuggingFaceAnswer> FindAsync(string link, CancellationToken ct = default)
    {
        if (HuggingFaceLink.Parse(link) is not { } file)
        {
            // A dataset or a space has its own sentence (review round 1 of #46); anything else names no one file.
            var text = HuggingFaceLink.KindOf(link) == HuggingFaceLinkKind.Other ? HuggingFaceLink.OtherText : NotAFileText;
            return new HuggingFaceAnswer(null, HuggingFaceProblem.NotAFile, text);
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, file.ResolveUrl);

            // The address is built here from huggingface.co alone, and the client never follows a redirect: the key goes
            // to Hugging Face and nowhere else.
            if (await keys.GetAsync(ApiKeyKind.HuggingFace, ct).ConfigureAwait(false) is { } key && ApiKeys.IsPlausible(key))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);

            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            return response.StatusCode switch
            {
                HttpStatusCode.OK or HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.TemporaryRedirect
                    or HttpStatusCode.PermanentRedirect => new HuggingFaceAnswer(Offer(file, response), HuggingFaceProblem.None, null),
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                    new HuggingFaceAnswer(null, HuggingFaceProblem.NeedsAgreement, NeedsAgreementText, file.PageUrl),
                HttpStatusCode.NotFound => new HuggingFaceAnswer(null, HuggingFaceProblem.NotFound, NotFoundText),
                _ => Failed(),
            };
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException or IOException)
        {
            // No connection, a timeout (HttpClient's own ends as a cancel with the caller's token untouched).
            return Failed();
        }
    }

    private static HuggingFaceAnswer Failed() => new(null, HuggingFaceProblem.Failed, FailedText);

    /// <summary>
    /// The size from <c>X-Linked-Size</c> (an LFS file's redirect names it); else, for the file itself (200), its
    /// <c>Content-Length</c>. A redirect's own length is its body's, never the file's. The hash from <c>X-Linked-ETag</c>, else
    /// <c>ETag</c>, when it is a SHA-256 (64 hex characters without quotes).
    /// </summary>
    private static HuggingFaceOffer Offer(HuggingFaceFile file, HttpResponseMessage response)
    {
        long? size = Header(response, "X-Linked-Size") is { } linked
            && long.TryParse(linked, NumberStyles.None, CultureInfo.InvariantCulture, out var bytes) ? bytes
            : response.StatusCode == HttpStatusCode.OK ? response.Content.Headers.ContentLength
            : null;

        var etag = (Header(response, "X-Linked-ETag") ?? response.Headers.ETag?.Tag ?? Header(response, "ETag"))?.Trim();
        if (etag is not null && etag.StartsWith("W/", StringComparison.Ordinal))
            etag = etag[2..];
        etag = etag?.Trim('"');
        var sha256 = etag is { Length: 64 } && etag.All(char.IsAsciiHexDigit) ? etag : null;

        return new HuggingFaceOffer(file, size, sha256, ModelKindGuess.FromFile(file.Path, file.FileName, size));
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault()
        : response.Content.Headers.TryGetValues(name, out var content) ? content.FirstOrDefault()
        : null;

    public async Task<DownloadRequest> RequestAsync(HuggingFaceOffer offer, DownloadKind kind, TargetChoice target, string askedBy, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(offer);
        if (!ModelKinds.IsModel(kind))
            throw new ArgumentException($"{kind} is not a model: a Hugging Face file downloads as a model.", nameof(kind));

        var current = (await settings.LoadAsync(ct).ConfigureAwait(false)).Settings;
        var directory = ModelKinds.TargetDirectory(current, kind, target) ?? throw new InvalidOperationException("No model folder is set.");
        var file = offer.File;

        return new DownloadRequest
        {
            Key = KeyOf(file),
            Title = file.FileName,
            Detail = $"{file.Repository} · Hugging Face",
            Kind = kind,
            Url = file.ResolveUrl + "?download=true",
            Auth = DownloadAuth.HuggingFace,
            FileName = file.FileName,
            TargetDirectory = directory,
            SizeBytes = offer.SizeBytes,
            Sha256 = offer.Sha256,
            AskedBy = askedBy,
        };
    }
}
