using DiffusionNexus.Studio.Core.Library;
using DiffusionNexus.Studio.Data.Library;
using Microsoft.AspNetCore.Diagnostics;

namespace DiffusionNexus.Studio.Electron.Services.Library;

/// <summary>What the picture endpoint answers for one request.</summary>
public abstract record PictureAnswer;

/// <summary>Serve this file from disk.</summary>
/// <param name="Path">A full path named by the picture's database row, never by the request.</param>
/// <param name="ContentType">From the file's extension.</param>
/// <param name="CacheForever">
/// True for a thumbnail in the cache folder: its GUID name never changes. A local preview can change on disk.
/// </param>
public sealed record FileAnswer(string Path, string ContentType, bool CacheForever) : PictureAnswer;

/// <summary>Send the browser to this absolute http(s) URL (302).</summary>
public sealed record RedirectAnswer(string Url) : PictureAnswer;

/// <summary>Nothing to show: the page shows "No preview".</summary>
public sealed record NotFoundAnswer : PictureAnswer;

/// <summary>
/// <c>GET /library/images/{imageId}?size=thumb|full</c>: the one endpoint that serves library pictures to the pages.
/// It serves only pictures that exist in the database, by ID; nothing from the request is used as a path or a URL.
/// </summary>
public static class LibraryImageEndpoint
{
    public const string Route = "/library/images/{imageId:int}";

    private const string CacheForeverHeader = "public, max-age=31536000, immutable";

    /// <summary>
    /// Which source answers. <c>thumb</c> (anything but <c>full</c>): the thumbnail file, the local preview, the
    /// Civitai CDN thumbnail. <c>full</c>: the local preview, the web original (a poster for video), the thumbnail
    /// file. A file deleted by hand falls through to the next source.
    /// </summary>
    public static PictureAnswer Decide(PictureSource? source, string? size, Func<string, bool> fileExists)
    {
        ArgumentNullException.ThrowIfNull(fileExists);

        if (source is null)
            return new NotFoundAnswer();

        var answer = string.Equals(size, "full", StringComparison.OrdinalIgnoreCase)
            ? ExistingFile(source.LocalFilePath, cacheForever: false, fileExists)
              ?? WebRedirect(source, full: true)
              // Beyond the design's "else 404" on purpose: a picture that only has its imported thumbnail
              // must not show "No preview" in the viewer.
              ?? ExistingFile(source.ThumbnailFilePath, cacheForever: true, fileExists)
            : ExistingFile(source.ThumbnailFilePath, cacheForever: true, fileExists)
              ?? ExistingFile(source.LocalFilePath, cacheForever: false, fileExists)
              ?? WebRedirect(source, full: false);

        return answer ?? new NotFoundAnswer();
    }

    /// <summary>The content type of a served file, from its extension; unknown ones are <c>application/octet-stream</c>.</summary>
    public static string ContentTypeFor(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            ".avif" => "image/avif",
            ".mp4" => "video/mp4",
            ".webm" => "video/webm",
            _ => "application/octet-stream",
        };

    /// <summary>Maps the endpoint. Thin on purpose: every rule is in <see cref="Decide"/>.</summary>
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(Route, async (int imageId, string? size, HttpContext http, CancellationToken ct) =>
        {
            var library = http.RequestServices.GetRequiredService<ILoraLibrary>();

            PictureSource? source;
            try
            {
                source = await library.GetPictureSourceAsync(imageId, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // The page went away: nobody waits for an answer.
                return Results.Empty;
            }
            catch (Exception)
            {
                // A library that cannot be read (broken or locked file) shows "No preview", never an error page.
                // The app has no logging yet.
                source = null;
            }

            switch (Decide(source, size, File.Exists))
            {
                case FileAnswer file:
                    http.Response.Headers.CacheControl = file.CacheForever ? CacheForeverHeader : "no-cache";
                    http.Response.Headers.XContentTypeOptions = "nosniff";
                    return TypedResults.PhysicalFile(file.Path, file.ContentType, enableRangeProcessing: true);

                case RedirectAnswer redirect:
                    return Results.Redirect(redirect.Url);

                default:
                    // A missing picture is common (a grid of LoRAs without previews): skip the status-code page,
                    // which would render the whole not-found page for every <img>.
                    if (http.Features.Get<IStatusCodePagesFeature>() is { } statusPages)
                        statusPages.Enabled = false;
                    return Results.NotFound();
            }
        });
    }

    // A file named by the row, when it is a full path and still on disk.
    private static PictureAnswer? ExistingFile(string? path, bool cacheForever, Func<string, bool> fileExists) =>
        path is not null && Path.IsPathFullyQualified(path) && fileExists(path)
            ? new FileAnswer(path, ContentTypeFor(path), cacheForever)
            : null;

    // Civitai's 450 px thumbnail for a still, its poster for a video; a still on another host as it is. A video
    // without a poster, or any URL that is not absolute http(s), gives no answer: never a redirect to another scheme.
    private static PictureAnswer? WebRedirect(PictureSource source, bool full)
    {
        if (source.WebUrl is null)
            return null;

        var target = source.IsVideo
            ? CivitaiImageUrls.ToVideoPosterUrl(source.WebUrl)
            : full ? source.WebUrl : CivitaiImageUrls.ToThumbnailUrl(source.WebUrl);

        return Uri.TryCreate(target, UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? new RedirectAnswer(uri.AbsoluteUri)
            : null;
    }
}
